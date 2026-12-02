using System.Globalization;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

/// <summary>
/// Numeración de los comprobantes de Stock (IR, VS, TR, AJP, SI, PE...): una sola rutina para Movimientos de stock
/// y para el PE de insumos que graba el stock de las ventas (ver <see cref="StockComprobanteService"/>).
/// </summary>
public static class StockNumeracion
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>
    /// Próximo número del talonario de Stock (Obtener_Nro_Comprobante_Contable): primero el de la unidad, después el general.
    /// El contador <L>_ULTIMO_NRO guarda el próximo número; se toma el mayor entre él y el último usado + 1.
    /// </summary>
    public static async Task<string> NumerarAsync(SqlConnection cn, bool hayControlComprobantes, string tc, string unidad, SqlTransaction tx, CancellationToken ct)
    {
        var talonario = await cn.QueryFirstOrDefaultAsync<FilaTalonario>(Cmd("""
            SELECT TOP(1) ISNULL(Talonario,0) Talonario, ISNULL(LETRAS,'') Letras FROM dbo.V_TA_CPTE WITH (UPDLOCK, HOLDLOCK)
            WHERE LTRIM(RTRIM(CODIGO))=@Tc AND UPPER(LTRIM(RTRIM(SISTEMA)))='STOCK' AND ISNULL(LTRIM(RTRIM(UNEGOCIO)),'') IN ('',@Unidad)
            ORDER BY CASE WHEN ISNULL(LTRIM(RTRIM(UNEGOCIO)),'')=@Unidad THEN 0 ELSE 1 END, Talonario;
            """, new { Tc = tc, Unidad = unidad }, tx, ct));
        if (talonario is null) throw new CargaComprobantesReglaException($"El comprobante {tc} no tiene talonario en Stock.");
        var letra = StockMovimientosCalculo.Letra(talonario.Letras);
        // Letra validada contra una lista fija: se puede armar el nombre de columna.
        var datos = await cn.QueryFirstAsync<FilaNumeracion>(Cmd($"""
            SELECT TOP(1) {letra}_SUC_DEFAULT Sucursal, {letra}_ULTIMO_NRO Ultimo FROM dbo.V_TA_CPTE WITH (UPDLOCK, HOLDLOCK)
            WHERE LTRIM(RTRIM(CODIGO))=@Tc AND UPPER(LTRIM(RTRIM(SISTEMA)))='STOCK' AND ISNULL(Talonario,0)=@Talonario;
            """, new { Tc = tc, talonario.Talonario }, tx, ct));
        var sucursal = Math.Max(datos.Sucursal ?? 1, 0);
        var prefijo = sucursal.ToString("0000", Inv);
        var usado = await cn.ExecuteScalarAsync<int?>(Cmd($"""
            SELECT MAX(n) FROM (
                SELECT MAX(CASE WHEN SUBSTRING(IDCOMPROBANTE,5,8) NOT LIKE '%[^0-9]%' THEN CONVERT(int,SUBSTRING(IDCOMPROBANTE,5,8)) END) n
                FROM dbo.V_MV_STOCK WHERE TC=@Tc AND IDCOMPROBANTE LIKE @Patron
                {(hayControlComprobantes ? "UNION ALL SELECT MAX(CASE WHEN LTRIM(RTRIM(NUMERO)) NOT LIKE '%[^0-9]%' AND LTRIM(RTRIM(NUMERO))<>'' THEN CONVERT(int,NUMERO) END) FROM dbo.V_MV_CTROL_CPTE WHERE LTRIM(RTRIM(TC))=@Tc AND SUCURSAL=@Sucursal AND LETRA=@Letra" : "")}
            ) x;
            """, new { Tc = tc, Patron = prefijo + "________" + letra, Sucursal = prefijo, Letra = letra }, tx, ct));
        var numero = StockMovimientosCalculo.ProximoNumero(datos.Ultimo, usado);
        await cn.ExecuteAsync(Cmd($"""
            UPDATE dbo.V_TA_CPTE SET {letra}_ULTIMO_NRO=@Siguiente
            WHERE LTRIM(RTRIM(CODIGO))=@Tc AND UPPER(LTRIM(RTRIM(SISTEMA)))='STOCK' AND ISNULL(Talonario,0)=@Talonario AND ISNULL({letra}_ULTIMO_NRO,0)<=@Siguiente;
            """, new { Tc = tc, talonario.Talonario, Siguiente = numero + 1 }, tx, ct));
        if (hayControlComprobantes)
            await cn.ExecuteAsync(Cmd("INSERT INTO dbo.V_MV_CTROL_CPTE (TC,SUCURSAL,NUMERO,LETRA) VALUES (@Tc,@Sucursal,@Numero,@Letra);",
                new { Tc = tc, Sucursal = prefijo, Numero = numero.ToString("00000000", Inv), Letra = letra }, tx, ct));
        return StockMovimientosCalculo.Comprobante(sucursal, numero, letra);
    }

    private static CommandDefinition Cmd(string sql, object? p, SqlTransaction? tx, CancellationToken ct)
        => new(sql, p, tx, commandTimeout: 60, cancellationToken: ct);

    private sealed class FilaTalonario { public int Talonario { get; set; } public string Letras { get; set; } = ""; }
    private sealed class FilaNumeracion { public int? Sucursal { get; set; } public int? Ultimo { get; set; } }
}
