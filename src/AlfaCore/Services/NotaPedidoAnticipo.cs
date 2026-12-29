using System.Globalization;
using System.Net;
using System.Text;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

/// <summary>Una cobranza de anticipo de la nota de pedido y con qué se pagó.</summary>
public sealed record NotaPedidoAnticipoCobranza(
    string Comprobante,
    DateTime? Fecha,
    decimal Importe,
    IReadOnlyList<(string Medio, decimal Importe)> Medios);

public sealed record NotaPedidoAnticipoResumen(
    decimal TotalPedido,
    IReadOnlyList<NotaPedidoAnticipoCobranza> Cobranzas,
    DateTime? FechaEntrega,
    string Telefono,
    string Domicilio,
    string Localidad,
    string Observaciones)
{
    public decimal TotalAnticipos => Cobranzas.Sum(x => x.Importe);
    public decimal Saldo => Math.Max(TotalPedido - TotalAnticipos, 0m);
    public decimal AFavor => Math.Max(TotalAnticipos - TotalPedido, 0m);
}

/// <summary>
/// Anticipo de una nota de pedido tal como sale impreso en el mismo pedido: total, cada anticipo con su
/// medio de pago, saldo y datos de retiro o entrega. Lo usan todas las salidas de la nota de pedido, así
/// no depende de cómo esté armada la plantilla.
/// </summary>
public static class NotaPedidoAnticipo
{
    private static readonly CultureInfo Cultura = CultureInfo.GetCultureInfo("es-AR");

    /// <summary>
    /// Las cobranzas de una nota de pedido se buscan desde unos días antes de su fecha: PRVENTA y OBSERVACIONES no tienen
    /// índice y una cuenta como Consumidor Final acumula cientos de miles de cobranzas (sin este límite la consulta
    /// leía todas y tardaba más de 30 segundos).
    /// </summary>
    public const int DiasAtrasCobranzas = 90;

    /// <summary>Null si el pedido no tiene anticipos vigentes.</summary>
    public static async Task<NotaPedidoAnticipoResumen?> LeerAsync(SqlConnection cn, SqlTransaction? tx, string idComprobante, CancellationToken ct = default)
    {
        var filas = (await cn.QueryAsync<Fila>(new CommandDefinition("""
            SELECT
                CONVERT(decimal(18,2), ISNULL(n.IMPORTE, 0)) AS TotalPedido,
                n.FECHAENTREGA AS FechaEntrega,
                LTRIM(RTRIM(ISNULL(n.TELEFONO, ''))) AS Telefono,
                LTRIM(RTRIM(ISNULL(n.DOMICILIO, ''))) AS Domicilio,
                LTRIM(RTRIM(ISNULL(n.LOCALIDAD, ''))) AS Localidad,
                LTRIM(RTRIM(ISNULL(CONVERT(nvarchar(max), n.OBSERVACIONES), N''))) AS Observaciones,
                c.ID AS IdCobranza,
                LTRIM(RTRIM(c.TC)) + ' ' + LTRIM(RTRIM(c.IDCOMPROBANTE)) AS Cobranza,
                c.FECHA AS FechaCobranza,
                CONVERT(decimal(18,2), ISNULL(c.IMPORTE, 0)) AS ImporteCobranza,
                LTRIM(RTRIM(COALESCE(m.DESCRIPCION, a.CUENTA, ''))) AS Medio,
                CONVERT(decimal(18,2), ISNULL(a.IMPORTE, 0)) AS ImporteMedio
            FROM (SELECT TOP (1) * FROM dbo.V_MV_CPTE
                  WHERE TC = 'NP' AND IDCOMPROBANTE = @IdComprobante ORDER BY ID DESC) n
            INNER JOIN dbo.V_MV_CPTE c
                ON c.CUENTA = n.CUENTA
               AND c.TC IN ('CB', 'CBCT', 'CBFP')
               AND ISNULL(c.ANULADA, 0) = 0
               AND c.FECHA >= DATEADD(day, -@DiasAtras, n.FECHA)
               AND (c.PRVENTA = n.IDCOMPROBANTE
                    OR CONVERT(nvarchar(max), c.OBSERVACIONES) = N'Cob.NP ' + LTRIM(RTRIM(n.IDCOMPROBANTE)))
            LEFT JOIN dbo.MV_ASIENTOS a
                ON a.TC = c.TC AND a.SUCURSAL = c.SUCURSAL AND a.NUMERO = c.NUMERO AND a.LETRA = c.LETRA
               AND a.[DEBE-HABER] = 'D'
            LEFT JOIN dbo.MA_CUENTAS m ON m.CODIGO = a.CUENTA
            ORDER BY c.FECHA, c.ID;
            """, new { IdComprobante = (idComprobante ?? string.Empty).Trim(), DiasAtras = DiasAtrasCobranzas }, transaction: tx, cancellationToken: ct))).AsList();

        if (filas.Count == 0)
            return null;

        var cobranzas = filas.GroupBy(x => x.IdCobranza).Select(g => new NotaPedidoAnticipoCobranza(
            g.First().Cobranza,
            g.First().FechaCobranza,
            g.First().ImporteCobranza,
            g.Where(x => x.ImporteMedio != 0m).Select(x => (x.Medio, x.ImporteMedio)).ToList())).ToList();
        var pedido = filas[0];
        var resumen = new NotaPedidoAnticipoResumen(pedido.TotalPedido, cobranzas, pedido.FechaEntrega,
            pedido.Telefono, pedido.Domicilio, pedido.Localidad, pedido.Observaciones);
        return resumen.TotalAnticipos > 0m ? resumen : null;
    }

    /// <summary>
    /// Total de anticipos de varios pedidos (por ID de la NP) en una sola consulta, con las mismas reglas que
    /// <see cref="LeerAsync"/>. Para listados: pedirlos de a uno repite la lectura de cobranzas de cada cuenta.
    /// Los pedidos sin anticipos no figuran en el resultado.
    /// </summary>
    public static async Task<Dictionary<int, decimal>> TotalesAsync(SqlConnection cn, IReadOnlyCollection<int> idsPedido, CancellationToken ct = default)
    {
        if (idsPedido.Count == 0) return [];
        var filas = await cn.QueryAsync<(int Id, decimal Total)>(new CommandDefinition("""
            SELECT x.Id, CONVERT(decimal(18,2), SUM(x.Importe))
            FROM (
                SELECT n.ID AS Id, c.ID AS IdCobranza, ISNULL(c.IMPORTE, 0) AS Importe
                FROM dbo.V_MV_CPTE n
                INNER JOIN dbo.V_MV_CPTE c ON c.CUENTA = n.CUENTA AND c.PRVENTA = n.IDCOMPROBANTE
                WHERE n.ID IN @Ids AND c.TC IN ('CB', 'CBCT', 'CBFP') AND ISNULL(c.ANULADA, 0) = 0
                  AND c.FECHA >= DATEADD(day, -@DiasAtras, n.FECHA)
                UNION
                SELECT n.ID, c.ID, ISNULL(c.IMPORTE, 0)
                FROM dbo.V_MV_CPTE n
                INNER JOIN dbo.V_MV_CPTE c ON c.CUENTA = n.CUENTA
                    AND CONVERT(nvarchar(200), c.OBSERVACIONES) = N'Cob.NP ' + LTRIM(RTRIM(n.IDCOMPROBANTE))
                WHERE n.ID IN @Ids AND c.TC IN ('CB', 'CBCT', 'CBFP') AND ISNULL(c.ANULADA, 0) = 0
                  AND c.FECHA >= DATEADD(day, -@DiasAtras, n.FECHA)
            ) x
            GROUP BY x.Id;
            """, new { Ids = idsPedido, DiasAtras = DiasAtrasCobranzas }, commandTimeout: 60, cancellationToken: ct));
        return filas.ToDictionary(x => x.Id, x => x.Total);
    }

    /// <param name="incluirEntrega">false cuando la salida ya imprime retiro, domicilio y observaciones.</param>
    public static string Html(NotaPedidoAnticipoResumen r, bool incluirEntrega = true)
    {
        var sb = new StringBuilder();
        sb.Append("<section class=\"np-anticipo\" style=\"margin:3mm 0;padding:2mm 0;border-top:1px solid #222;border-bottom:1px solid #222;break-inside:avoid\">");
        Fila_(sb, "Total del pedido", Importe(r.TotalPedido), "font-weight:bold");
        foreach (var cobranza in r.Cobranzas)
        {
            var fecha = cobranza.Fecha is { } f ? " " + f.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) : string.Empty;
            Fila_(sb, "Anticipo" + fecha, Importe(cobranza.Importe), "margin-top:2mm");
            sb.Append("<div style=\"font-size:.85em\">").Append(E(cobranza.Comprobante)).Append("</div>");
            if (cobranza.Medios.Count == 0)
                Fila_(sb, "Medio de pago no informado", string.Empty, "padding-left:3mm");
            foreach (var (medio, importe) in cobranza.Medios)
                // Con un solo medio por el total del anticipo no se repite el importe.
                Fila_(sb, medio, MedioRepiteAnticipo(cobranza, importe) ? string.Empty : Importe(importe), "padding-left:3mm");
        }
        if (r.Cobranzas.Count > 1)
            Fila_(sb, "Total anticipos", Importe(r.TotalAnticipos), "margin-top:2mm");
        Fila_(sb, "SALDO", Importe(r.Saldo), "margin-top:2mm;font-weight:bold;font-size:1.25em");
        if (r.AFavor > 0m)
            Fila_(sb, "A favor del cliente", Importe(r.AFavor), "font-weight:bold");

        if (incluirEntrega)
        {
            Fila_(sb, "Retiro / entrega", Entrega(r.FechaEntrega), "margin-top:2mm;font-weight:bold");
            if (r.Telefono.Length > 0)
                Fila_(sb, "Teléfono", r.Telefono, string.Empty);
            if (r.Domicilio.Length > 0)
                Fila_(sb, "Domicilio", r.Localidad.Length > 0 ? $"{r.Domicilio} · {r.Localidad}" : r.Domicilio, string.Empty);
            if (r.Observaciones.Length > 0)
                sb.Append("<div style=\"margin-top:1mm\">Observaciones: ").Append(E(r.Observaciones)).Append("</div>");
        }

        return sb.Append("</section>").ToString();
    }

    /// <summary>Mismo contenido para el mail: con tablas, porque muchos programas de correo ignoran flex.</summary>
    public static string HtmlEmail(NotaPedidoAnticipoResumen r)
    {
        var sb = new StringBuilder();
        sb.Append("<table style=\"width:100%;border-collapse:collapse;margin:0 0 18px;font-size:15px;color:#142133\">");
        void Fila(string rotulo, string valor, string estilo = "")
            => sb.Append("<tr style=\"").Append(estilo).Append("\"><td style=\"padding:6px 10px;border-bottom:1px solid #eef3f8\">").Append(E(rotulo))
                .Append("</td><td style=\"padding:6px 10px;border-bottom:1px solid #eef3f8;text-align:right\">").Append(E(valor)).Append("</td></tr>");

        Fila("Total del pedido", Importe(r.TotalPedido), "font-weight:bold");
        foreach (var cobranza in r.Cobranzas)
        {
            var fecha = cobranza.Fecha is { } f ? " " + f.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) : string.Empty;
            Fila($"Anticipo{fecha} ({cobranza.Comprobante})", Importe(cobranza.Importe));
            if (cobranza.Medios.Count == 0)
                Fila("   Medio de pago no informado", string.Empty);
            foreach (var (medio, importe) in cobranza.Medios)
                Fila("   " + medio, MedioRepiteAnticipo(cobranza, importe) ? string.Empty : Importe(importe), "color:#4b5d73");
        }
        if (r.Cobranzas.Count > 1)
            Fila("Total anticipos", Importe(r.TotalAnticipos));
        Fila("SALDO", Importe(r.Saldo), "font-weight:bold;font-size:18px");
        if (r.AFavor > 0m)
            Fila("A favor del cliente", Importe(r.AFavor), "font-weight:bold");
        Fila("Retiro / entrega", Entrega(r.FechaEntrega), "font-weight:bold");
        if (r.Telefono.Length > 0)
            Fila("Teléfono", r.Telefono);
        if (r.Domicilio.Length > 0)
            Fila("Domicilio", r.Localidad.Length > 0 ? $"{r.Domicilio} · {r.Localidad}" : r.Domicilio);
        if (r.Observaciones.Length > 0)
            Fila("Observaciones", r.Observaciones);
        return sb.Append("</table>").ToString();
    }

    private static bool MedioRepiteAnticipo(NotaPedidoAnticipoCobranza cobranza, decimal importeMedio)
        => cobranza.Medios.Count == 1 && decimal.Round(importeMedio, 2) == decimal.Round(cobranza.Importe, 2);

    private static string Entrega(DateTime? fecha) => fecha switch
    {
        null => "A coordinar",
        { TimeOfDay.Ticks: 0 } f => f.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
        { } f => f.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)
    };

    private static void Fila_(StringBuilder sb, string rotulo, string valor, string estilo)
        => sb.Append("<div style=\"display:flex;justify-content:space-between;gap:3mm;margin:.8mm 0;").Append(estilo)
            .Append("\"><span>").Append(E(rotulo)).Append("</span><span style=\"text-align:right\">").Append(E(valor)).Append("</span></div>");

    private static string Importe(decimal valor) => valor.ToString("$ #,##0.00", Cultura);

    private static string E(string? valor) => WebUtility.HtmlEncode(valor ?? string.Empty);

    private sealed class Fila
    {
        public decimal TotalPedido { get; init; }
        public DateTime? FechaEntrega { get; init; }
        public string Telefono { get; init; } = string.Empty;
        public string Domicilio { get; init; } = string.Empty;
        public string Localidad { get; init; } = string.Empty;
        public string Observaciones { get; init; } = string.Empty;
        public int IdCobranza { get; init; }
        public string Cobranza { get; init; } = string.Empty;
        public DateTime? FechaCobranza { get; init; }
        public decimal ImporteCobranza { get; init; }
        public string Medio { get; init; } = string.Empty;
        public decimal ImporteMedio { get; init; }
    }
}
