using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;
using System.Globalization;
using System.Net;
using System.Text;

namespace AlfaCore.Services;

/// <summary>Adapta la versión de Cotización al contrato de documentos sin exponer tablas legacy al renderer.</summary>
public sealed class CotizacionDocumentService(
    IConfiguration configuration,
    ICotizacionesService cotizacionesService,
    IDocumentTemplateService templates,
    IDocumentRenderer renderer,
    IDocumentPdfService pdfService,
    IUsuariosService usuariosService,
    IPuntoVentaService puntoVenta,
    IAppEventService appEvents,
    ILogger<CotizacionDocumentService> logger,
    ISessionService sessionService) : ICotizacionDocumentService
{
    private string ConnectionString => sessionService.GetConnectionString().Length > 0
        ? sessionService.GetConnectionString()
        : configuration.GetConnectionString("AlfaGestion")
        ?? throw new InvalidOperationException("No se configuró la cadena de conexión 'ConnectionStrings:AlfaGestion'.");

    public async Task<DocumentRenderResult> RenderAsync(long idVersion, string? uNegocio, CancellationToken ct = default, DocumentTemplateDto? previewTemplate = null)
        => await RenderAsync(idVersion, uNegocio, TiposDocumentoCore.Cotizacion, ct, previewTemplate);

    public async Task<DocumentRenderResult> RenderAsync(long idVersion, string? uNegocio, string tipoDocumento, CancellationToken ct = default, DocumentTemplateDto? previewTemplate = null)
    {
        try
        {
            if (!TiposDocumentoCore.Todos.Contains(tipoDocumento) || TiposDocumentoCore.EsFactura(tipoDocumento))
                throw new InvalidOperationException("El tipo de documento no es compatible con este flujo.");

            var detail = await cotizacionesService.GetVersionDetailAsync(idVersion, ct)
                ?? throw new InvalidOperationException("La cotización indicada no existe.");
            var template = previewTemplate ?? await templates.ResolveAsync(tipoDocumento, uNegocio, ct);
            if (!string.Equals(template.TipoDocumento, tipoDocumento, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("La plantilla no corresponde al tipo de comprobante seleccionado.");
            var definition = templates.DeserializeAndValidate(template.TemplateJson, tipoDocumento);
            var data = await BuildDataAsync(detail, ct);
            data.IncluyePortada = detail.IncluyePortada;
            data.PortadaBytes = template.TienePortada ? await templates.GetPortadaImageBytesAsync(template.IdTemplate, ct) : null;
            var theme = await templates.GetGeneralThemeAsync(ct);
            var titulo = string.IsNullOrWhiteSpace(template.Nombre)
                ? (TiposDocumentoCore.EsNotaPedido(tipoDocumento) ? "Nota de pedido" : "Cotización")
                : template.Nombre;
            var html = renderer.RenderCotizacion(definition, data, template.CssCustom, theme, titulo);
            if (definition.TotalesAlPiePagina || definition.Paper.Size == "Ticket80") html = await pdfService.PrepareHtmlAsync(html, ct);
            var footer = BuildFooterOptions(definition, data.Empresa.Nombre);
            logger.LogInformation("Documentos: HTML de cotización {IdVersion}, plantilla {IdTemplate}, UNegocio {UNegocio}.", idVersion, template.IdTemplate, uNegocio ?? "GLOBAL");
            return new DocumentRenderResult { Html = html, IdTemplate = template.IdTemplate, TipoDocumento = template.TipoDocumento, UNegocio = template.UNegocio, Footer = footer };
        }
        catch (AppUserFacingException) { throw; }
        catch (Exception ex)
        {
            var incidentId = await appEvents.LogErrorAsync("Documentos", "RenderCotizacion", ex, "No se pudo generar la vista previa de la cotización.", new { IdVersion = idVersion, UNegocio = uNegocio }, ct: ct);
            throw new AppUserFacingException("No se pudo generar la vista previa de la cotización.", incidentId, ex);
        }
    }

    public async Task<byte[]> GeneratePdfAsync(long idVersion, string? uNegocio, CancellationToken ct = default, DocumentTemplateDto? previewTemplate = null)
        => await GeneratePdfAsync(idVersion, uNegocio, TiposDocumentoCore.Cotizacion, ct, previewTemplate);

    public async Task<byte[]> GeneratePdfAsync(long idVersion, string? uNegocio, string tipoDocumento, CancellationToken ct = default, DocumentTemplateDto? previewTemplate = null)
    {
        var result = await RenderAsync(idVersion, uNegocio, tipoDocumento, ct, previewTemplate);
        var pdf = await pdfService.GenerateAsync(result.Html, result.Footer, ct);
        logger.LogInformation("Documentos: PDF beta de cotización {IdVersion}, plantilla {IdTemplate}.", idVersion, result.IdTemplate);
        return pdf;
    }

    public async Task<IReadOnlyList<NotaPedidoResumenDto>> SearchNotasPedidoRecientesAsync(int top = 20, CancellationToken ct = default)
    {
        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct);
        var rows = await cn.QueryAsync<NotaPedidoResumenDto>(new CommandDefinition($"""
            SELECT TOP (@Top) ID AS IdComprobante, ISNULL(LTRIM(RTRIM(IDCOMPROBANTE)), '') AS IdComprobanteTexto,
                   FECHA AS Fecha, ISNULL(LTRIM(RTRIM(NOMBRE)), '') AS Cliente
            FROM dbo.V_MV_Cpte
            WHERE TC = N'NP'
            ORDER BY FECHA DESC, ID DESC;
            """, new { Top = Math.Clamp(top, 1, 100) }, cancellationToken: ct));
        return rows.AsList();
    }

    public async Task<DocumentRenderResult> RenderNotaPedidoAsync(int idComprobante, string? uNegocio, CancellationToken ct = default, DocumentTemplateDto? previewTemplate = null)
    {
        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct);
        var header = await cn.QuerySingleOrDefaultAsync<dynamic>(new CommandDefinition("""
            SELECT TOP (1) ID AS IdComprobante, ISNULL(IDCOMPLEMENTO, 0) AS IdComplemento,
                   IDCOMPROBANTE AS IdComprobanteTexto, FECHA AS Fecha,
                   CUENTA AS CodigoCliente, NOMBRE AS EmpresaProspecto,
                   LTRIM(RTRIM(ISNULL(TELEFONO, ''))) AS Telefono,
                   FECHAENTREGA AS FechaEntrega, IMPORTE AS Total
            FROM dbo.V_MV_Cpte WHERE ID = @Id AND UPPER(LTRIM(RTRIM(TC))) = N'NP';
            """, new { Id = idComprobante }, cancellationToken: ct));
        if (header is null) throw new InvalidOperationException("La nota de pedido indicada no existe.");

        var detail = new CotizacionVersionDetailDto
        {
            CodigoCliente = header.CodigoCliente,
            Fecha = header.Fecha,
            EmpresaProspecto = header.EmpresaProspecto,
            Numero = idComprobante,
            TC = "NP",
            Total = header.Total,
            ContactoTelefono = header.Telefono,
            Subtotal = header.Total,
            Lineas = (await cn.QueryAsync<CotizacionLineaDto>(new CommandDefinition("""
                SELECT ROW_NUMBER() OVER (ORDER BY ISNULL(SECUENCIA, 0), ISNULL(ID, 0)) AS Orden,
                       ISNULL(LTRIM(RTRIM(IDARTICULO)), '') AS CodigoRef,
                       ISNULL(DESCRIPCION, '') AS Descripcion,
                       ISNULL(CONVERT(decimal(15,2), CANTIDAD), 0) AS Cantidad,
                       ISNULL(CONVERT(decimal(15,2), IMPORTE), 0) AS PrecioUnitario,
                       ISNULL(CONVERT(decimal(15,2), TOTAL), 0) AS Subtotal
                FROM dbo.V_MV_CpteInsumos
                WHERE UPPER(LTRIM(RTRIM(TC))) = N'NP'
                  AND UPPER(LTRIM(RTRIM(IDCOMPROBANTE))) = UPPER(LTRIM(RTRIM(@Numero)))
                  AND ISNULL(IDCOMPLEMENTO, 0) = @IdComplemento
                ORDER BY ISNULL(SECUENCIA, 0), ISNULL(ID, 0);
                """, new { Numero = (string)header.IdComprobanteTexto, IdComplemento = (int)header.IdComplemento }, cancellationToken: ct))).AsList()
        };
        var template = previewTemplate ?? await templates.ResolveAsync(TiposDocumentoCore.NotaPedido, uNegocio, ct);
        var definition = templates.DeserializeAndValidate(template.TemplateJson, TiposDocumentoCore.NotaPedido);
        var data = await BuildDataAsync(detail, ct);
        data.Comprobante.FechaEntrega = header.FechaEntrega;
        data.AnticipoPedido = await NotaPedidoAnticipo.LeerAsync(cn, null, (string)header.IdComprobanteTexto, ct);
        var html = renderer.RenderCotizacion(definition, data, template.CssCustom, await templates.GetGeneralThemeAsync(ct), template.Nombre);
        if (definition.TotalesAlPiePagina || definition.Paper.Size == "Ticket80") html = await pdfService.PrepareHtmlAsync(html, ct);
        return new DocumentRenderResult { Html = html, IdTemplate = template.IdTemplate, TipoDocumento = template.TipoDocumento, UNegocio = template.UNegocio };
    }

    public async Task<DocumentRenderResult> RenderNotaPedidoComercialAsync(int idComprobante, CancellationToken ct = default)
    {
        try
        {
            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(ct);

            var header = await cn.QuerySingleOrDefaultAsync<NotaPedidoComercialHeader>(new CommandDefinition("""
                SELECT TOP (1)
                    ID AS Id,
                    LTRIM(RTRIM(IDCOMPROBANTE)) AS IdComprobante,
                    FECHA AS Fecha,
                    FECHAENTREGA AS FechaEntrega,
                    LTRIM(RTRIM(ISNULL(NOMBRE, ''))) AS Cliente,
                    LTRIM(RTRIM(ISNULL(TELEFONO, ''))) AS Telefono,
                    LTRIM(RTRIM(ISNULL(DOMICILIO, ''))) AS Domicilio,
                    LTRIM(RTRIM(ISNULL(LOCALIDAD, ''))) AS Localidad,
                    LTRIM(RTRIM(ISNULL(OBSERVACIONES, ''))) AS Observaciones,
                    CONVERT(decimal(18,2), ISNULL(IMPORTE, 0)) AS Total
                FROM dbo.V_MV_CPTE
                WHERE ID = @Id AND UPPER(LTRIM(RTRIM(TC))) = N'NP';
                """, new { Id = idComprobante }, cancellationToken: ct));
            if (header is null)
                throw new InvalidOperationException("La nota de pedido indicada no existe.");

            var tieneObservacionesLinea = await cn.ExecuteScalarAsync<int>(new CommandDefinition(
                "SELECT CASE WHEN COL_LENGTH(N'dbo.V_MV_CPTEINSUMOS', N'OBSERVACIONES') IS NULL THEN 0 ELSE 1 END;",
                cancellationToken: ct)) == 1;
            var observacionesLineaSql = tieneObservacionesLinea
                ? "ISNULL(LTRIM(RTRIM(CONVERT(nvarchar(max), OBSERVACIONES))), '')"
                : "CONVERT(nvarchar(max), N'')";
            var lines = (await cn.QueryAsync<NotaPedidoComercialLine>(new CommandDefinition($"""
                SELECT
                    ISNULL(LTRIM(RTRIM(IDARTICULO)), '') AS IdArticulo,
                    ISNULL(DESCRIPCION, '') AS Descripcion,
                    CONVERT(decimal(18,4), ISNULL(CANTIDAD, 0)) AS Cantidad,
                    CONVERT(decimal(18,2), {PuntoVentaNpSql.PrecioUnitario()}) AS Precio,
                    CONVERT(decimal(18,2), ISNULL(TOTAL, IMPORTE)) AS Importe,
                    {observacionesLineaSql} AS Observaciones
                FROM dbo.V_MV_CPTEINSUMOS
                WHERE UPPER(LTRIM(RTRIM(TC))) = N'NP'
                  AND UPPER(LTRIM(RTRIM(IDCOMPROBANTE))) = UPPER(LTRIM(RTRIM(@Comprobante)))
                  AND ISNULL(IDCOMPLEMENTO, 0) = 0
                ORDER BY ISNULL(SECUENCIA, 0), ISNULL(ID, 0);
                """, new { Comprobante = header.IdComprobante }, cancellationToken: ct))).AsList();

            var version = await cn.ExecuteScalarAsync<int>(new CommandDefinition("""
                SELECT CASE WHEN OBJECT_ID(N'dbo.ALFACORE_NP_VERSIONES', N'U') IS NULL THEN 0
                    ELSE ISNULL((SELECT MAX(NUMERO_VERSION) FROM dbo.ALFACORE_NP_VERSIONES WHERE ID_NOTA_PEDIDO = @Id), 0) END;
                """, new { Id = header.Id }, cancellationToken: ct));

            var anticipoPedido = await NotaPedidoAnticipo.LeerAsync(cn, null, header.IdComprobante, ct);
            var settings = await puntoVenta.GetSettingsAsync(ct);
            var plantilla = await templates.ResolveAsync(TiposDocumentoCore.NotaPedido, null, ct);
            var definicion = templates.DeserializeAndValidate(plantilla.TemplateJson, TiposDocumentoCore.NotaPedido);
            var html = ConstruirTicketComercial(
                header,
                lines,
                anticipoPedido?.TotalAnticipos ?? 0m,
                anticipoPedido,
                version,
                settings.ImporteDecimalesOverride ?? Math.Clamp(definicion.FormatoImportes.Decimales, 0, 4),
                settings.CantidadDecimalesOverride ?? Math.Clamp(definicion.FormatoCantidades.Decimales, 0, 4));
            return new DocumentRenderResult
            {
                Html = await pdfService.PrepareHtmlAsync(html, ct),
                TipoDocumento = TiposDocumentoCore.NotaPedido
            };
        }
        catch (AppUserFacingException) { throw; }
        catch (Exception ex)
        {
            var incidentId = await appEvents.LogErrorAsync("Documentos", "RenderNotaPedidoComercial", ex,
                "No se pudo generar el ticket comercial de la nota de pedido.", new { IdComprobante = idComprobante }, ct: ct);
            throw new AppUserFacingException("No se pudo generar el ticket comercial de la nota de pedido.", incidentId, ex);
        }
    }

    private static string ConstruirTicketComercial(
        NotaPedidoComercialHeader header,
        IReadOnlyList<NotaPedidoComercialLine> lines,
        decimal anticipos,
        NotaPedidoAnticipoResumen? anticipoPedido,
        int version,
        int importeDecimales,
        int cantidadDecimales)
    {
        static string E(string value) => WebUtility.HtmlEncode(value ?? string.Empty);
        var formatoImporte = $"N{Math.Clamp(importeDecimales, 0, 4)}";
        var formatoCantidad = $"0.{new string('#', Math.Clamp(cantidadDecimales, 0, 4))}";
        if (cantidadDecimales <= 0) formatoCantidad = "0";
        string M(decimal value) => value.ToString(formatoImporte, CultureInfo.GetCultureInfo("es-AR"));
        string Q(decimal value) => value.ToString(formatoCantidad, CultureInfo.GetCultureInfo("es-AR"));
        var sb = new StringBuilder();
        var modalidad = string.IsNullOrWhiteSpace(header.Domicilio) ? "Retiro" : "Envío";
        var saldo = Math.Max(header.Total - anticipos, 0m);
        sb.Append("<!doctype html><html lang='es'><head><meta charset='utf-8'><title>Nota de pedido ");
        sb.Append(E(header.IdComprobante));
        sb.Append("</title><style>@page{size:80mm auto;margin:0}body{width:80mm;margin:0;font-family:Arial,sans-serif;color:#111;font-size:10px}.ticket{padding:4mm;box-sizing:border-box}h1{font-size:15px;text-align:center;margin:0 0 3mm}.line{border-top:1px dashed #777;margin:3mm 0}.row{display:flex;justify-content:space-between;gap:3mm;margin:1.5mm 0}.items{margin-top:3mm}.item{padding:2mm 0;border-bottom:1px dotted #aaa}.item strong{display:block}.item small{display:block;margin-top:1mm}.money{text-align:right;white-space:nowrap}.total{font-size:12px;font-weight:bold;border-top:1px solid #111;padding-top:2mm}.muted{color:#555;font-size:9px}.footer{text-align:center;margin-top:4mm;border-top:1px dashed #777;padding-top:2mm;font-size:9px}</style></head><body><main class='ticket'>");
        sb.Append("<h1>NOTA DE PEDIDO</h1>");
        sb.Append($"<div class='row'><span>N.º</span><strong>{E(header.IdComprobante)}</strong></div>");
        sb.Append($"<div class='row'><span>Emisión</span><strong>{header.Fecha:dd/MM/yyyy HH:mm}</strong></div>");
        sb.Append($"<div class='row'><span>Cliente</span><strong>{E(header.Cliente)}</strong></div>");
        if (!string.IsNullOrWhiteSpace(header.Telefono)) sb.Append($"<div class='row'><span>Teléfono</span><strong>{E(header.Telefono)}</strong></div>");
        sb.Append($"<div class='row'><span>Fecha entrega</span><strong>{(header.FechaEntrega.HasValue ? header.FechaEntrega.Value.ToString("dd/MM/yyyy HH:mm") : "A coordinar")}</strong></div>");
        sb.Append($"<div class='row'><span>Modalidad</span><strong>{modalidad}</strong></div>");
        if (!string.IsNullOrWhiteSpace(header.Domicilio)) sb.Append($"<div class='row'><span>Dirección</span><strong>{E(header.Domicilio)}{(string.IsNullOrWhiteSpace(header.Localidad) ? string.Empty : $" · {E(header.Localidad)}")}</strong></div>");
        sb.Append("<div class='line'></div><div class='items'>");
        foreach (var line in lines)
        {
            sb.Append($"<div class='item'><strong>{Q(line.Cantidad)} · {E(line.Descripcion)}</strong><div class='row'><span>{E(line.IdArticulo)}</span><span class='money'>{M(line.Importe)}</span></div>");
            if (!string.IsNullOrWhiteSpace(line.Observaciones)) sb.Append($"<small>{E(line.Observaciones)}</small>");
            sb.Append("</div>");
        }
        sb.Append("</div>");
        if (!string.IsNullOrWhiteSpace(header.Observaciones)) sb.Append($"<p><strong>Observaciones:</strong> {E(header.Observaciones)}</p>");
        if (anticipoPedido is not null)
        {
            // Retiro, domicilio y observaciones ya salieron arriba en este ticket.
            sb.Append(NotaPedidoAnticipo.Html(anticipoPedido, incluirEntrega: false));
        }
        else
        {
            sb.Append($"<div class='row total'><span>Total</span><span class='money'>$ {M(header.Total)}</span></div>");
            sb.Append($"<div class='row'><span>Anticipos</span><span class='money'>$ {M(anticipos)}</span></div>");
            sb.Append($"<div class='row total'><span>Saldo</span><span class='money'>$ {M(saldo)}</span></div>");
        }
        if (version > 0) sb.Append($"<p class='muted'>MODIFICACIÓN N.º {version}</p>");
        sb.Append("<div class='footer'>Precios finales con IVA incluido · sin IVA discriminado</div></main></body></html>");
        return sb.ToString();
    }

    private sealed class NotaPedidoComercialHeader
    {
        public int Id { get; init; }
        public string IdComprobante { get; init; } = string.Empty;
        public DateTime Fecha { get; init; }
        public DateTime? FechaEntrega { get; init; }
        public string Cliente { get; init; } = string.Empty;
        public string Telefono { get; init; } = string.Empty;
        public string Domicilio { get; init; } = string.Empty;
        public string Localidad { get; init; } = string.Empty;
        public string Observaciones { get; init; } = string.Empty;
        public decimal Total { get; init; }
    }

    private sealed class NotaPedidoComercialLine
    {
        public string IdArticulo { get; init; } = string.Empty;
        public string Descripcion { get; init; } = string.Empty;
        public decimal Cantidad { get; init; }
        public decimal Precio { get; init; }
        public decimal Importe { get; init; }
        public string Observaciones { get; init; } = string.Empty;
    }

    private async Task<CotizacionDocumentData> BuildDataAsync(CotizacionVersionDetailDto detail, CancellationToken ct)
    {
        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct);
        var config = (await cn.QueryAsync<ConfiguracionEmpresaRow>(new CommandDefinition("""
            SELECT UPPER(LTRIM(RTRIM(CLAVE))) AS Clave,
                   CASE WHEN ISNULL(LTRIM(RTRIM(VALOR)), '') <> '' THEN LTRIM(RTRIM(VALOR))
                        ELSE ISNULL(CAST(ValorAux AS nvarchar(max)), '') END AS Valor
            FROM dbo.TA_CONFIGURACION
            WHERE UPPER(LTRIM(RTRIM(CLAVE))) IN (N'NOMBRE', N'CUIT', N'DOMICILIO', N'DIRECCION', N'TELEFONO', N'TEL', N'EMAIL', N'MAIL');
            """, cancellationToken: ct))).ToDictionary(x => x.Clave, x => x.Valor ?? string.Empty, StringComparer.OrdinalIgnoreCase);
        byte[]? logo = null;
        if (await ExistsAsync(cn, "dbo.TA_LOGOS", ct))
            logo = await cn.QueryFirstOrDefaultAsync<byte[]>(new CommandDefinition("SELECT TOP (1) IMAGEN FROM dbo.TA_LOGOS WHERE IDLOGO = 'LOGOEMPRESA';", cancellationToken: ct));

        byte[]? firma = null;
        var firmante = (detail.UsuarioAlta ?? string.Empty).Trim();
        var firmanteMostrar = firmante;
        if (firmante.Length > 0)
        {
            var firmaDto = await usuariosService.GetSignatureAsync(firmante, ct);
            firma = firmaDto?.Imagen;
            if (!string.IsNullOrWhiteSpace(firmaDto?.NombreMostrar))
                firmanteMostrar = firmaDto.NombreMostrar.Trim();
        }

        return new CotizacionDocumentData
        {
            Empresa = new EmpresaDocumentData
            {
                Nombre = Value(config, "NOMBRE"), Cuit = Value(config, "CUIT"),
                Domicilio = First(config, "DOMICILIO", "DIRECCION"), Telefono = First(config, "TELEFONO", "TEL"),
                Email = First(config, "EMAIL", "MAIL"), Logo = logo
            },
            Comprobante = new ComprobanteDocumentData
            {
                Numero = detail.CodigoVisible, Fecha = detail.Fecha, FechaVencimiento = detail.FechaVencimiento,
                Vendedor = detail.UsuarioAlta ?? string.Empty, Moneda = detail.CodigoMoneda
            },
            Cliente = new ClienteDocumentData
            {
                Codigo = detail.CodigoCliente ?? string.Empty, RazonSocial = detail.EmpresaProspecto,
                Cuit = detail.DocumentoFiscal, Telefono = detail.ContactoTelefono, Email = detail.ContactoEmail
            },
            Items = detail.Lineas.OrderBy(x => x.Orden).Select(x => new CotizacionDocumentItemData
            {
                Codigo = x.CodigoRef ?? string.Empty, Descripcion = x.Descripcion, Cantidad = x.Cantidad,
                Precio = x.PrecioUnitario, Descuento = x.PorcentajeDescuento, Total = x.Subtotal, ImpactaTotal = x.ImpactaTotal
            }).ToList(),
            Totales = new TotalesDocumentData { Neto = detail.Subtotal, Descuento = detail.TotalDescuento, Total = detail.Total },
            PropuestaHtml = detail.CuerpoPropuesta,
            FirmaBytes = firma,
            FirmanteNombre = firmanteMostrar
        };
    }

    private static DocumentPdfFooterOptions? BuildFooterOptions(DocumentTemplateDefinition definition, string empresaNombre)
    {
        var pie = definition.Blocks.FirstOrDefault(x => x.Visible && x.Type.Equals(TiposBloqueDocumento.Pie, StringComparison.OrdinalIgnoreCase));
        if (pie is null) return null;
        var campos = pie.VisibleFields;
        var mostrarPagina = campos is null || campos.Contains("NumeroPagina", StringComparer.OrdinalIgnoreCase);
        var mostrarEmpresa = campos is null || campos.Contains("NombreEmpresa", StringComparer.OrdinalIgnoreCase);
        return new DocumentPdfFooterOptions(mostrarPagina, mostrarEmpresa, empresaNombre);
    }

    private static string Value(IReadOnlyDictionary<string, string> source, string key) => source.TryGetValue(key, out var value) ? value : string.Empty;
    private static string First(IReadOnlyDictionary<string, string> source, params string[] keys) => keys.Select(x => Value(source, x)).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)) ?? string.Empty;
    private static async Task<bool> ExistsAsync(SqlConnection cn, string name, CancellationToken ct) => await cn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT CASE WHEN OBJECT_ID(@Name) IS NULL THEN 0 ELSE 1 END;", new { Name = name }, cancellationToken: ct)) == 1;
    private sealed class ConfiguracionEmpresaRow { public string Clave { get; set; } = string.Empty; public string? Valor { get; set; } }
}
