using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

/// <summary>Resultado de evaluar si un comprobante grabado se puede modificar.</summary>
public sealed record CargaComprobantesEdicionEstado(bool Editable, string Motivo, int Id, string Tc, string Comprobante,
    string Sucursal, string Numero, string Letra);

/// <summary>
/// Modificación de un comprobante ya grabado (nota de pedido, remito o presupuesto). El comprobante se reescribe con el mismo
/// tipo y número en una sola transacción: se borran sus renglones y movimientos y se vuelven a grabar con los datos nuevos.
/// Solo se permite si no está anulado, no salió en un asiento (libro de IVA), no tiene CAE, no se aplicó a otro comprobante
/// y ningún otro comprobante lo tiene como origen (no está facturado ni remitido).
/// </summary>
public static class CargaComprobantesEdicion
{
    public static readonly IReadOnlyList<string> TiposEditables = ["PR", "NP", "RM"];

    public static bool TipoEditable(string? tc) => tc is not null && TiposEditables.Contains(tc.Trim());

    public static async Task<CargaComprobantesEdicionEstado> EvaluarAsync(SqlConnection cn, SqlTransaction? tx, int id,
        CancellationToken ct, bool bloquear = false)
    {
        var cab = await cn.QuerySingleOrDefaultAsync<CabeceraBase>(new CommandDefinition($"""
            SELECT LTRIM(RTRIM(TC)) Tc, LTRIM(RTRIM(IDCOMPROBANTE)) Comprobante, CONVERT(int,ISNULL(ANULADA,0)) Anulada
            FROM dbo.V_MV_CPTE {(bloquear ? "WITH(UPDLOCK,HOLDLOCK)" : "")} WHERE ID=@Id;
            """, new { Id = id }, tx, cancellationToken: ct));
        if (cab is null) return Rechazo("El comprobante ya no existe.", id);
        var c = cab;
        // SUCURSAL, NUMERO y LETRA pueden venir vacíos en comprobantes viejos: el IDCOMPROBANTE (sucursal 4 + número 8 + letra 1) es la fuente.
        if (c.Comprobante.Length < 13) return new(false, "El número del comprobante no tiene el formato esperado (sucursal, número y letra).", id, c.Tc, c.Comprobante, "", "", "");
        c.Sucursal = c.Comprobante[..4]; c.Numero = c.Comprobante.Substring(4, 8); c.Letra = c.Comprobante[^1..];
        CargaComprobantesEdicionEstado No(string motivo) => new(false, motivo, id, c.Tc, c.Comprobante, c.Sucursal, c.Numero, c.Letra);
        if (!TipoEditable(c.Tc)) return No($"Un comprobante {c.Tc} no se puede modificar: solo notas de pedido, remitos y presupuestos.");
        if (c.Anulada != 0) return No("El comprobante está anulado.");
        var p = new { c.Tc, C = c.Comprobante, c.Sucursal, c.Numero, c.Letra, Id = id };

        var derivado = await cn.QueryFirstOrDefaultAsync<string>(new CommandDefinition("""
            SELECT TOP 1 LTRIM(RTRIM(TC))+' '+LTRIM(RTRIM(IDCOMPROBANTE)) FROM dbo.V_MV_CPTE
            WHERE LTRIM(RTRIM(TCORIGEN))=@Tc AND LTRIM(RTRIM(COMPROBANTEORIGEN))=@C AND ISNULL(ANULADA,0)=0 AND ID<>@Id;
            """, p, tx, cancellationToken: ct));
        if (derivado is not null) return No($"Ya fue facturado o remitido en el comprobante {derivado}: no se puede modificar.");

        var usadoComoOrigen = await cn.ExecuteScalarAsync<int>(new CommandDefinition("""
            SELECT CASE WHEN OBJECT_ID('dbo.ALFACORE_VENTAS_CARGA_ORIGEN_LINEA') IS NULL THEN 0 ELSE
                (SELECT COUNT(*) FROM dbo.ALFACORE_VENTAS_CARGA_ORIGEN_LINEA WHERE OrigenId=@Id) END;
            """, p, tx, cancellationToken: ct));
        if (usadoComoOrigen > 0) return No("Ya se facturó desde la carga de comprobantes: no se puede modificar.");

        var aplicado = await cn.ExecuteScalarAsync<int>(new CommandDefinition("""
            SELECT COUNT(*) FROM dbo.MV_APLICACION
            WHERE (LTRIM(RTRIM(TC))=@Tc AND LTRIM(RTRIM(IDCOMPROBANTE))=@C)
               OR (LTRIM(RTRIM(TCO_ORIGEN))=@Tc AND LTRIM(RTRIM(IDCOMPROBANTE_ORIGEN))=@C);
            """, p, tx, cancellationToken: ct));
        if (aplicado > 0) return No("El comprobante está aplicado a otro (cobranza, factura o nota): no se puede modificar.");

        var asientos = await cn.ExecuteScalarAsync<int>(new CommandDefinition("""
            SELECT COUNT(*) FROM dbo.MV_ASIENTOS
            WHERE LTRIM(RTRIM(TC))=@Tc AND LTRIM(RTRIM(SUCURSAL))=@Sucursal AND LTRIM(RTRIM(NUMERO))=@Numero AND LTRIM(RTRIM(LETRA))=@Letra;
            """, p, tx, cancellationToken: ct));
        if (asientos > 0) return No("El comprobante tiene asiento contable o va al libro de IVA: no se puede modificar.");

        var electronico = await cn.ExecuteScalarAsync<int>(new CommandDefinition("""
            SELECT COUNT(*) FROM dbo.V_MV_CPTE_ELECTRONICOS WHERE LTRIM(RTRIM(TC))=@Tc AND LTRIM(RTRIM(IdComprobante))=@C;
            """, p, tx, cancellationToken: ct));
        if (electronico > 0) return No("El comprobante tiene CAE: no se puede modificar.");

        return new(true, "", id, c.Tc, c.Comprobante, c.Sucursal, c.Numero, c.Letra);

        static CargaComprobantesEdicionEstado Rechazo(string motivo, int id) => new(false, motivo, id, "", "", "", "", "");
    }

    /// <summary>Borra el comprobante y todo lo que había escrito (renglones, conceptos, stock). Se llama dentro de la transacción de la regrabación.</summary>
    public static async Task EliminarAsync(SqlConnection cn, SqlTransaction tx, CargaComprobantesEdicionEstado e, CancellationToken ct)
    {
        var p = new { e.Tc, C = e.Comprobante, e.Id };
        await cn.ExecuteAsync(new CommandDefinition("""
            -- Insumos de fórmula (PE) que bajó este comprobante, y su propio movimiento de stock.
            DELETE FROM dbo.V_MV_STOCK WHERE TC='PE' AND LTRIM(RTRIM(TC_Origen))=@Tc AND LTRIM(RTRIM(IdComprobante_Origen))=@C;
            DELETE FROM dbo.V_MV_STOCK WHERE LTRIM(RTRIM(TC))=@Tc AND LTRIM(RTRIM(IDCOMPROBANTE))=@C;
            IF OBJECT_ID('dbo.ALFACORE_VENTAS_CARGA_ORIGEN_LINEA') IS NOT NULL
                DELETE FROM dbo.ALFACORE_VENTAS_CARGA_ORIGEN_LINEA WHERE DetalleDestinoId IN
                    (SELECT ID FROM dbo.V_MV_CPTEINSUMOS WHERE LTRIM(RTRIM(TC))=@Tc AND LTRIM(RTRIM(IDCOMPROBANTE))=@C);
            DELETE FROM dbo.V_MV_CPTEINSUMOS WHERE LTRIM(RTRIM(TC))=@Tc AND LTRIM(RTRIM(IDCOMPROBANTE))=@C;
            DELETE FROM dbo.V_MV_CPTE_OBSERV WHERE LTRIM(RTRIM(TC))=@Tc AND LTRIM(RTRIM(IDCOMPROBANTE))=@C;
            DELETE FROM dbo.V_MV_CPTE WHERE ID=@Id;
            """, p, tx, cancellationToken: ct));
    }

    /// <summary>
    /// El comprobante regrabado recibe un ID nuevo: lo que otras pantallas guardan con el ID viejo (estado de preparación,
    /// órdenes de producción, comandas, logística) se pasa al nuevo para no perder el seguimiento. Solo tablas propias (PROD_*, ALFACORE_*).
    /// </summary>
    public static async Task RepuntearAsync(SqlConnection cn, SqlTransaction tx, int idViejo, int idNuevo, CancellationToken ct)
    {
        var columnas = (await cn.QueryAsync<(string Tabla, string Columna)>(new CommandDefinition("""
            SELECT c.TABLE_NAME, c.COLUMN_NAME FROM INFORMATION_SCHEMA.COLUMNS c
            JOIN INFORMATION_SCHEMA.TABLES t ON t.TABLE_NAME=c.TABLE_NAME AND t.TABLE_SCHEMA=c.TABLE_SCHEMA AND t.TABLE_TYPE='BASE TABLE'
            WHERE c.TABLE_SCHEMA='dbo' AND (c.TABLE_NAME LIKE 'PROD[_]%' OR c.TABLE_NAME LIKE 'ALFACORE[_]%')
              AND c.COLUMN_NAME IN ('IdCpte','Id_Cpte') AND c.DATA_TYPE IN ('int','bigint');
            """, transaction: tx, cancellationToken: ct))).ToList();
        foreach (var (tabla, columna) in columnas)
            await cn.ExecuteAsync(new CommandDefinition(
                $"UPDATE dbo.{Quote(tabla)} SET {Quote(columna)}=@Nuevo WHERE {Quote(columna)}=@Viejo;",
                new { Nuevo = idNuevo, Viejo = idViejo }, tx, cancellationToken: ct));
    }

    private static string Quote(string nombre) => "[" + nombre.Replace("]", "]]") + "]";

    /// <summary>Arma el borrador de la carga directa con lo grabado, para corregirlo y volver a grabar.</summary>
    public static async Task<CargaComprobantesDirecta> CargarBorradorAsync(SqlConnection cn, int id, CancellationToken ct)
    {
        var e = await EvaluarAsync(cn, null, id, ct);
        if (!e.Editable) throw new CargaComprobantesReglaException(e.Motivo);
        var cab = await cn.QuerySingleAsync<CabeceraEdicion>(new CommandDefinition("""
            SELECT LTRIM(RTRIM(CUENTA)) Cuenta, FECHA Fecha, LTRIM(RTRIM(ISNULL(UNEGOCIO,''))) Unidad, LTRIM(RTRIM(ISNULL(IdDeposito,''))) Deposito,
                   LTRIM(RTRIM(ISNULL(IdLista,''))) Lista, LTRIM(RTRIM(CONVERT(varchar(20),CLASEPRECIO))) Clase, LTRIM(RTRIM(ISNULL(IdVendedor,''))) Vendedor,
                   LTRIM(RTRIM(ISNULL(IDCOND_CPRA_VTA,''))) Condicion, LTRIM(RTRIM(ISNULL(IDMOTIVOCPRAVTA,''))) Motivo,
                   ISNULL(OBSERVACIONES,'') Observaciones, CONVERT(int,ISNULL(SucursalCuenta,0)) SucursalCuenta
            FROM dbo.V_MV_CPTE WHERE ID=@Id;
            """, new { Id = id }, cancellationToken: ct));
        var d = new CargaComprobantesDirecta
        {
            Tc = e.Tc, EditarId = id, Cliente = cab.Cuenta, Fecha = cab.Fecha, UnidadNegocio = cab.Unidad, Deposito = cab.Deposito,
            ListaPrecio = cab.Lista, ClasePrecio = int.TryParse(cab.Clase, out var clase) ? clase : null,
            Vendedor = cab.Vendedor.Length > 0 ? cab.Vendedor : null, CondicionVenta = cab.Condicion.Length > 0 ? cab.Condicion : null,
            MotivoVenta = cab.Motivo.Length > 0 ? cab.Motivo : null, Observaciones = cab.Observaciones, SucursalCuenta = cab.SucursalCuenta
        };
        // Columnas que no existen en todas las bases (lugar y fecha de entrega, reparto).
        var lugar1 = await LeerOpcionalAsync<string>(cn, id, "LTRIM(RTRIM(ISNULL(TRANSPORTE_NOMBRE,'')))", "TRANSPORTE_NOMBRE", ct) ?? "";
        var lugar2 = await LeerOpcionalAsync<string>(cn, id, "LTRIM(RTRIM(ISNULL(TRANSPORTE_DOMICILIO,'')))", "TRANSPORTE_DOMICILIO", ct) ?? "";
        // Mismo armado que la pantalla: 100 caracteres de lugar y 100 de domicilio.
        var lugar = (lugar1.PadRight(100) + lugar2).TrimEnd();
        d.LugarEntrega = lugar.Length > 0 ? lugar : null;
        d.FechaEntrega = await LeerOpcionalAsync<DateTime?>(cn, id, "FechaEntrega", "FechaEntrega", ct);
        var reparto = await LeerOpcionalAsync<int?>(cn, id, "CONVERT(int,ISNULL(IdReparto,0))", "IdReparto", ct);
        if (reparto is not null) d.IncluirEnReparto = reparto == -1;

        var detalle = await cn.QueryAsync<RenglonEdicion>(new CommandDefinition("""
            SELECT SECUENCIA Secuencia, LTRIM(RTRIM(IDARTICULO)) Articulo, CANTIDAD Cantidad, LTRIM(RTRIM(ISNULL(IDUNIDAD,''))) Unidad,
                   LTRIM(RTRIM(ISNULL(IDUNIDADBASE,''))) UnidadBase, IMPORTE_S_IVA Neto, ISNULL(PorcDto,0) Descuento, ISNULL(CANT_BL,0) Bultos
            FROM dbo.V_MV_CPTEINSUMOS WHERE LTRIM(RTRIM(TC))=@Tc AND LTRIM(RTRIM(IDCOMPROBANTE))=@C;
            """, new { e.Tc, C = e.Comprobante }, cancellationToken: ct));
        var conceptos = await cn.QueryAsync<ConceptoEdicion>(new CommandDefinition("""
            SELECT SECUENCIA Secuencia, ISNULL(OBSERVACION,'') Texto, IMPORTE_S_IVA Neto
            FROM dbo.V_MV_CPTE_OBSERV WHERE LTRIM(RTRIM(TC))=@Tc AND LTRIM(RTRIM(IDCOMPROBANTE))=@C AND TIPO_OBS='OC';
            """, new { e.Tc, C = e.Comprobante }, cancellationToken: ct));
        var renglones = detalle.Select(x => (x.Secuencia, Linea: new CargaComprobantesDirectaLinea
            {
                Articulo = x.Articulo, Cantidad = x.Cantidad, PrecioUnitarioNeto = x.Neto, Descuento = x.Descuento,
                Bultos = x.Bultos > 0 ? x.Bultos : null,
                Unidad = x.Unidad.Length > 0 && !string.Equals(x.Unidad, x.UnidadBase, StringComparison.OrdinalIgnoreCase) ? x.Unidad : null
            }))
            .Concat(conceptos.Select(x => (x.Secuencia, Linea: new CargaComprobantesDirectaLinea
            {
                Articulo = "", Concepto = x.Texto, Cantidad = 1, PrecioUnitarioNeto = x.Neto
            })))
            .OrderBy(x => x.Secuencia);
        d.Lineas.AddRange(renglones.Select(x => x.Linea));
        return d;
    }

    private static async Task<T?> LeerOpcionalAsync<T>(SqlConnection cn, int id, string expresion, string columna, CancellationToken ct)
        => await cn.ExecuteScalarAsync<T?>(new CommandDefinition($"""
            IF COL_LENGTH('dbo.V_MV_CPTE', @Columna) IS NULL SELECT NULL;
            ELSE EXEC sp_executesql N'SELECT {expresion.Replace("'", "''")} FROM dbo.V_MV_CPTE WHERE ID=@Id', N'@Id int', @Id=@Id;
            """, new { Columna = columna, Id = id }, cancellationToken: ct));

    private sealed class CabeceraBase
    {
        public string Tc { get; set; } = ""; public string Comprobante { get; set; } = ""; public string Sucursal { get; set; } = "";
        public string Numero { get; set; } = ""; public string Letra { get; set; } = ""; public int Anulada { get; set; }
    }

    private sealed class CabeceraEdicion
    {
        public string Cuenta { get; set; } = ""; public DateTime Fecha { get; set; } public string Unidad { get; set; } = "";
        public string Deposito { get; set; } = ""; public string Lista { get; set; } = ""; public string Clase { get; set; } = "";
        public string Vendedor { get; set; } = ""; public string Condicion { get; set; } = ""; public string Motivo { get; set; } = "";
        public string Observaciones { get; set; } = ""; public int SucursalCuenta { get; set; }
    }

    private sealed class RenglonEdicion
    {
        public int Secuencia { get; set; } public string Articulo { get; set; } = ""; public decimal Cantidad { get; set; }
        public string Unidad { get; set; } = ""; public string UnidadBase { get; set; } = ""; public decimal Neto { get; set; }
        public decimal Descuento { get; set; } public decimal Bultos { get; set; }
    }

    private sealed class ConceptoEdicion
    {
        public int Secuencia { get; set; } public string Texto { get; set; } = ""; public decimal Neto { get; set; }
    }
}
