using System.Globalization;
using System.Text.RegularExpressions;
using AlfaCore.Models;

namespace AlfaCore.Services;

// Enviar facturas por el chat (Las Vertientes, 2026-12-02: "que pueda enviar factura"). Reglas:
// - Sólo comprobantes de la cuenta del cliente identificado (la resuelve ConversacionesService, nunca el
//   modelo). La lista sale del estado de cuenta del Portal Cliente y el PDF de GeneratePdfParaClienteAsync,
//   que vuelve a validar que el comprobante sea de ese cliente.
// - Sin número: el último comprobante con importe a su cargo (factura, nota de débito). Con número: el que
//   lo contenga; si hay varios, se le pregunta cuál.
public sealed class ConversacionBotComprobantesService(
    IPortalClienteService portalClienteService,
    IFacturaDocumentService facturaDocumentService,
    IAppEventService appEvents) : IConversacionBotComprobantesService
{
    private const string ModuleName = "Conversaciones";
    internal const int MaxOpciones = 5;
    private static readonly CultureInfo Ar = CultureInfo.GetCultureInfo("es-AR");

    public async Task<ComprobanteParaEnviar> PrepararAsync(string codigoCliente, string? comprobantePedido, CancellationToken ct = default)
    {
        try
        {
            var estado = await portalClienteService.GetEstadoCuentaAsync(new PortalClienteEstadoCuentaFiltroDto
            {
                CodigoCliente = codigoCliente.Trim(),
                FechaDesde = DateTime.Today.AddYears(-2)
            }, ct);

            var candidatos = Elegir(estado.Movimientos, comprobantePedido);
            if (candidatos.Count == 0)
            {
                var ultimos = ACargo(estado.Movimientos).Take(MaxOpciones).ToList();
                return SinPdf(ultimos.Count == 0
                    ? "No hay facturas en su cuenta para mandar. Decíselo; si busca otra cosa, ofrecele el enlace a su cuenta corriente o que alguien del equipo lo revise."
                    : $"No encontré ese comprobante. Los últimos de su cuenta son: {Listar(ultimos)}. Preguntale cuál quiere.");
            }
            if (candidatos.Count > 1)
                return SinPdf($"Hay varios que coinciden: {Listar(candidatos)}. Preguntale cuál quiere (una sola pregunta).");

            var elegido = candidatos[0];
            var pdf = await facturaDocumentService.GeneratePdfParaClienteAsync(codigoCliente.Trim(), elegido.IdComprobante!.Value, ct);
            if (pdf is not { Length: > 0 })
                return SinPdf($"El comprobante {Describir(elegido)} no tiene PDF disponible. Decíselo y ofrecele el enlace a su cuenta corriente, donde lo ve.");

            var nombre = Regex.Replace($"{elegido.Comprobante.Trim()}.pdf", @"[^\w\-. ]", "_").Replace(' ', '_');
            return new ComprobanteParaEnviar(pdf, nombre, Describir(elegido), string.Empty);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await appEvents.LogErrorAsync(ModuleName, "BotEnviarComprobante", ex,
                "No se pudo preparar el comprobante pedido por chat.", new { codigoCliente }, AppEventSeverity.Warning, ct);
            return SinPdf("No se pudo preparar el comprobante por un error del sistema. Respondé tipo DERIVA: alguien del equipo se lo manda.");
        }
    }

    /// <summary>
    /// Comprobantes a su cargo (importe positivo, con ID para generar el PDF), del más nuevo al más viejo. Con un
    /// pedido que tenga números, sólo los que los contienen ("250" encuentra "FA 0001-00000250 A").
    /// </summary>
    internal static IReadOnlyList<PortalClienteEstadoCuentaMovimientoDto> Elegir(
        IReadOnlyList<PortalClienteEstadoCuentaMovimientoDto> movimientos, string? pedido)
    {
        var aCargo = ACargo(movimientos);
        var digitos = Regex.Replace(pedido ?? string.Empty, @"\D", string.Empty).TrimStart('0');
        if (digitos.Length == 0)
            return aCargo.Take(1).ToList();
        return aCargo
            .Where(m => Regex.Replace(m.Comprobante, @"\D", string.Empty).Contains(digitos, StringComparison.Ordinal))
            .Take(MaxOpciones)
            .ToList();
    }

    private static List<PortalClienteEstadoCuentaMovimientoDto> ACargo(IEnumerable<PortalClienteEstadoCuentaMovimientoDto> movimientos)
        => movimientos
            .Where(m => m.IdComprobante is > 0 && m.Importe > 0)
            .OrderByDescending(m => m.Fecha).ThenByDescending(m => m.IdComprobante)
            .ToList();

    internal static string Describir(PortalClienteEstadoCuentaMovimientoDto m)
        => $"{m.Comprobante.Trim()} del {m.Fecha.ToString("dd/MM/yyyy", Ar)} por $ {m.Importe.ToString("N2", Ar)}";

    private static string Listar(IEnumerable<PortalClienteEstadoCuentaMovimientoDto> movimientos)
        => string.Join("; ", movimientos.Select(Describir));

    private static ComprobanteParaEnviar SinPdf(string instruccion) => new(null, string.Empty, string.Empty, instruccion);
}
