namespace AlfaCore.Services;

/// <summary>
/// Herramienta enviar_comprobante del asistente: elige un comprobante de la cuenta corriente del cliente
/// identificado (el último, o el que pidió) y genera su PDF con el mismo armado que el Portal Cliente. El
/// envío por WhatsApp lo hace ConversacionesService (adjunto marcado como mensaje del bot).
/// </summary>
public interface IConversacionBotComprobantesService
{
    Task<ComprobanteParaEnviar> PrepararAsync(string codigoCliente, string? comprobantePedido, CancellationToken ct = default);
}

/// <summary>
/// Pdf null: no hay nada para mandar y InstruccionIa explica por qué (no se encontró, hay varios, sin PDF).
/// Con Pdf: Descripcion es lo que se le dice al cliente ("FA 0001-00000250 A del 29/10/2026 por $ 10.000").
/// </summary>
public sealed record ComprobanteParaEnviar(byte[]? Pdf, string NombreArchivo, string Descripcion, string InstruccionIa);
