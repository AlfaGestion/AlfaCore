using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

/// <summary>
/// Lee de TA_CONFIGURACION las opciones de la pantalla de carga (las mismas claves que Alfa Gestión,
/// V_mv_vta.frm). Una sola rutina: el parseo es puro (<see cref="Parsear"/>) y se prueba sin base.
/// </summary>
public static class CargaComprobantesPantallaConfig
{
    /// <summary>Campos de cabecera cuyo orden se configura con Sec_&lt;campo&gt; (ObtieneTabIndex del legacy).</summary>
    public static readonly string[] CamposOrden =
        ["Cpte", "CUENTA", "Fecha", "IDLISTA", "CLASEPR", "IDDEPOSITO", "IdVendedor"];

    public static readonly string[] Claves =
    [
        "V_DescuentoPorArticulos", "VentasModificaDescuento", "VentasModificaPrecio", "UsaListasDePrecios",
        "ConfirmaPrecio", "CodPidePrecio", "TIPOEAN", "DECIMALESEAN",
        "VentasMuestraImagenArticulo",
        .. CamposOrden.Select(c => "Sec_" + c)
    ];

    public static async Task<CargaComprobantesPantalla> LeerAsync(SqlConnection cn, SqlTransaction? tx, CancellationToken ct)
    {
        var filas = await cn.QueryAsync<(string Clave, string Valor)>(new CommandDefinition("""
            SELECT UPPER(LTRIM(RTRIM(CLAVE))) Clave,
                COALESCE(NULLIF(LTRIM(RTRIM(VALOR)),''),CONVERT(nvarchar(max),VALORAUX),'') Valor
            FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) IN @Claves;
            """, new { Claves = Claves.Select(x => x.ToUpperInvariant()).ToArray() }, tx, cancellationToken: ct));
        return Parsear(filas.ToDictionary(x => x.Clave, x => x.Valor, StringComparer.OrdinalIgnoreCase));
    }

    public static CargaComprobantesPantalla Parsear(IReadOnlyDictionary<string, string> cfg)
    {
        string V(string clave) => cfg.TryGetValue(clave, out var v) ? v.Trim() : string.Empty;
        static bool Si(string v) => v.ToUpperInvariant() is "SI" or "SÍ" or "S" or "1" or "TRUE";
        var orden = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var campo in CamposOrden)
            if (int.TryParse(V("Sec_" + campo), out var n) && n > 0) orden[campo] = n;
        return new CargaComprobantesPantalla
        {
            DescuentoPorRenglon = Si(V("V_DescuentoPorArticulos")),
            // El legacy lo deja en NO si la clave falta; acá solo un NO explícito lo bloquea para no
            // quitar de golpe una edición que hoy gobierna el permiso del usuario (V_Descuentos).
            ModificaDescuento = !V("VentasModificaDescuento").Equals("NO", StringComparison.OrdinalIgnoreCase),
            ModificaPrecio = !V("VentasModificaPrecio").Equals("NO", StringComparison.OrdinalIgnoreCase),
            UsaListas = Si(V("UsaListasDePrecios")),
            ConfirmaPrecio = Si(V("ConfirmaPrecio")),
            CodigoPidePrecio = V("CodPidePrecio"),
            TipoEan = V("TIPOEAN"),
            DecimalesEan = int.TryParse(V("DECIMALESEAN"), out var d) ? Math.Clamp(d, 0, 4) : 0,
            MuestraImagen = Si(V("VentasMuestraImagenArticulo")),
            Orden = orden
        };
    }
}
