using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;
using System.Globalization;
using System.Text.Json.Nodes;

namespace AlfaCore.Services;

/// <summary>
/// Errores de envío de Conversaciones (2026-12-22): cada envío que falla queda en Auditoría (AUX_ERR)
/// con el error exacto, y el mensaje guarda el número de ese error (AuxErrId en PayloadJson) para que
/// la pantalla muestre el código y lleve al detalle. También el reenvío de un mensaje de texto fallido.
/// </summary>
public sealed partial class ConversacionesService
{
    /// <summary>
    /// Registra en AUX_ERR un envío que falló y devuelve el PayloadJson a grabar en el mensaje (con el
    /// número del error). El registro nunca debe impedir marcar el mensaje con error: si falla, sigue.
    /// </summary>
    private async Task<(string Payload, string IncidentId)> RegistrarFallaEnvioAsync(
        long messageId, long idConversacion, string canal, Exception ex, string? phoneNumberId = null)
    {
        var incidentId = string.Empty;
        try
        {
            incidentId = await _appEvents.LogErrorAsync(
                "Conversaciones",
                $"{canal}Send",
                ex,
                $"No se pudo enviar el mensaje por {canal}.",
                new { IdMensaje = messageId, IdConversacion = idConversacion, PhoneNumberId = phoneNumberId },
                AppEventSeverity.Error,
                CancellationToken.None);
        }
        catch (Exception logEx)
        {
            logger.LogWarning(logEx, "No se pudo registrar en Auditoría la falla de envío del mensaje {IdMensaje}.", messageId);
        }

        return (BuildDeliveryErrorPayload(ex, phoneNumberId, incidentId), incidentId);
    }

    /// <summary>Agrega una clave al PayloadJson (objeto JSON); si no es un objeto JSON lo deja como está.</summary>
    internal static string AddKeyToPayload(string? payload, string key, JsonNode? value)
    {
        if (string.IsNullOrWhiteSpace(payload))
            return new JsonObject { [key] = value }.ToJsonString();
        try
        {
            if (JsonNode.Parse(payload) is JsonObject root)
            {
                root[key] = value;
                return root.ToJsonString();
            }
        }
        catch (System.Text.Json.JsonException)
        {
            // Preservar el payload original si no es JSON.
        }
        return payload ?? string.Empty;
    }

    private static bool IsAuxErrId(string? incidentId)
        => long.TryParse(incidentId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0;

    private sealed class MensajeFallidoRow
    {
        public long IdMensaje { get; set; }
        public long IdConversacion { get; set; }
        public string? Direction { get; set; }
        public string? EstadoEnvio { get; set; }
        public string? MessageType { get; set; }
        public string? Texto { get; set; }
        public string? PayloadJson { get; set; }
        public string? WhatsAppReplyToMessageId { get; set; }
        public int CantidadAdjuntos { get; set; }
    }

    /// <summary>
    /// Meta avisó por webhook que no entregó un mensaje (status "failed"): se registra en AUX_ERR con el
    /// error de Meta y se devuelve el estado con el número del error agregado al payload. Meta reintenta
    /// webhooks: si el mensaje ya tiene su error registrado, se reutiliza el mismo número.
    /// </summary>
    private async Task<IncomingWhatsAppStatus> RegistrarRechazoMetaAsync(IncomingWhatsAppStatus status, CancellationToken ct)
    {
        if (!string.Equals(status.EstadoEnvio, "ERROR_ENVIO", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(status.WhatsAppMessageId))
            return status;

        try
        {
            MensajeFallidoRow? row;
            await using (var cn = new SqlConnection(ConnectionString))
            {
                await cn.OpenAsync(ct);
                row = await cn.QueryFirstOrDefaultAsync<MensajeFallidoRow>(new CommandDefinition("""
                    SELECT TOP 1 IdMensaje, IdConversacion, PayloadJson
                    FROM dbo.CONV_MENSAJES
                    WHERE WhatsAppMessageId = @WhatsAppMessageId
                    """, new { status.WhatsAppMessageId }, commandTimeout: 10, cancellationToken: ct));
            }

            var incidentId = WhatsAppOutboundErrorClassifier.GetIncidentId(row?.PayloadJson)?.ToString(CultureInfo.InvariantCulture);
            if (incidentId is null)
            {
                var (code, message) = WhatsAppOutboundErrorClassifier.ExtractGraphError(status.RawJson);
                var error = new InvalidOperationException(
                    $"Meta no entregó el mensaje. Código {(string.IsNullOrWhiteSpace(code) ? "sin código" : code)}: {(string.IsNullOrWhiteSpace(message) ? "sin detalle" : message)}");
                incidentId = await _appEvents.LogErrorAsync(
                    "Conversaciones",
                    "WhatsAppEntregaRechazada",
                    error,
                    "Meta no entregó un mensaje de WhatsApp.",
                    new
                    {
                        IdMensaje = row?.IdMensaje,
                        IdConversacion = row?.IdConversacion,
                        status.PhoneNumberId,
                        status.WhatsAppMessageId,
                        EstadoMeta = status.RawJson
                    },
                    AppEventSeverity.Error,
                    CancellationToken.None);
            }

            if (!IsAuxErrId(incidentId))
                return status;

            return new IncomingWhatsAppStatus
            {
                WhatsAppMessageId = status.WhatsAppMessageId,
                EstadoEnvio = status.EstadoEnvio,
                PhoneNumberId = status.PhoneNumberId,
                EventTimestampUtc = status.EventTimestampUtc,
                RawJson = AddKeyToPayload(status.RawJson, WhatsAppOutboundErrorClassifier.IncidentIdKey, JsonValue.Create(long.Parse(incidentId!, CultureInfo.InvariantCulture)))
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Nunca frenar el webhook por el registro del error.
            logger.LogWarning(ex, "No se pudo registrar en Auditoría el rechazo de Meta del mensaje {WhatsAppMessageId}.", status.WhatsAppMessageId);
            return status;
        }
    }

    public async Task<ConversacionMessageResultDto> ReenviarMensajeFallidoAsync(ConversacionReenviarMensajeRequest request, CancellationToken ct = default)
    {
        var original = await ExecuteLoggedAsync("Conversaciones", "ReenviarMensaje", async token =>
        {
            if (request.IdMensaje <= 0)
                throw new InvalidOperationException("No se indicó el mensaje a reenviar.");

            MensajeFallidoRow? row;
            await using (var cn = new SqlConnection(ConnectionString))
            {
                await cn.OpenAsync(token);
                row = await cn.QueryFirstOrDefaultAsync<MensajeFallidoRow>(new CommandDefinition("""
                    SELECT m.IdMensaje, m.IdConversacion, m.Direction, m.EstadoEnvio, m.MessageType, m.Texto, m.PayloadJson,
                           m.WhatsAppReplyToMessageId,
                           (SELECT COUNT(1) FROM dbo.CONV_ADJUNTOS a WHERE a.IdMensaje = m.IdMensaje) AS CantidadAdjuntos
                    FROM dbo.CONV_MENSAJES m
                    WHERE m.IdMensaje = @IdMensaje
                    """, new { request.IdMensaje }, commandTimeout: 10, cancellationToken: token));
            }

            if (row is null)
                throw new InvalidOperationException("No se encontró el mensaje a reenviar.");
            await conversacionesAuthorizationService.EnsureCanAttendConversationAsync(row.IdConversacion, token);

            if (!string.Equals(row.Direction?.Trim(), "SALIENTE", StringComparison.OrdinalIgnoreCase)
                || !string.Equals(row.EstadoEnvio?.Trim(), "ERROR_ENVIO", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Solo se puede reenviar un mensaje enviado por nosotros que haya fallado.");
            if (!string.Equals(row.MessageType?.Trim(), "TEXT", StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrWhiteSpace(row.Texto)
                || row.CantidadAdjuntos > 0)
                throw new InvalidOperationException("Por ahora solo se pueden reenviar mensajes de texto.");
            if (WhatsAppOutboundErrorClassifier.GetResentAs(row.PayloadJson) is not null)
                throw new InvalidOperationException("Este mensaje ya se reenvió.");
            return row;
        }, "No se pudo preparar el reenvío del mensaje.", ct);

        var ultimoIdAntes = await GetUltimoIdMensajeAsync(original.IdConversacion, ct);
        try
        {
            return await SendMessageAsync(new ConversacionSendMessageRequest
            {
                IdConversacion = original.IdConversacion,
                Texto = original.Texto!.Trim(),
                MessageType = "TEXT",
                IdNumeroWhatsApp = request.IdNumeroWhatsApp,
                UsarApiMetaPredeterminada = request.UsarApiMetaPredeterminada,
                WhatsAppReplyToMessageId = string.IsNullOrWhiteSpace(original.WhatsAppReplyToMessageId) ? null : original.WhatsAppReplyToMessageId,
                IdTecnicoAutor = request.IdTecnicoAutor,
                UsuarioAccion = request.UsuarioAccion,
                SistemaAccion = request.SistemaAccion
            }, ct);
        }
        finally
        {
            // Salga bien o mal, si el reenvío quedó grabado como mensaje nuevo el original se marca
            // como reenviado: así no quedan dos botones "Reenviar" para el mismo texto. Si el envío se
            // frenó antes de grabarse (ventana vencida, permisos), el original sigue reenviable.
            await MarcarMensajeReenviadoAsync(original, ultimoIdAntes);
        }
    }

    private async Task<long> GetUltimoIdMensajeAsync(long idConversacion, CancellationToken ct)
    {
        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct);
        return await cn.ExecuteScalarAsync<long?>(new CommandDefinition(
            "SELECT MAX(IdMensaje) FROM dbo.CONV_MENSAJES WHERE IdConversacion = @IdConversacion",
            new { IdConversacion = idConversacion }, commandTimeout: 10, cancellationToken: ct)) ?? 0;
    }

    private async Task MarcarMensajeReenviadoAsync(MensajeFallidoRow original, long ultimoIdAntes)
    {
        try
        {
            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync();
            var idNuevo = await cn.ExecuteScalarAsync<long?>(new CommandDefinition("""
                SELECT MIN(IdMensaje) FROM dbo.CONV_MENSAJES
                WHERE IdConversacion = @IdConversacion AND IdMensaje > @UltimoIdAntes
                  AND Direction = N'SALIENTE' AND LTRIM(RTRIM(ISNULL(Texto, N''))) = @Texto
                """, new { original.IdConversacion, UltimoIdAntes = ultimoIdAntes, Texto = original.Texto!.Trim() }, commandTimeout: 10));
            if (idNuevo is not > 0)
                return;

            var payload = AddKeyToPayload(original.PayloadJson, WhatsAppOutboundErrorClassifier.ResentAsKey, JsonValue.Create(idNuevo.Value));
            await cn.ExecuteAsync(new CommandDefinition("""
                UPDATE dbo.CONV_MENSAJES
                SET PayloadJson = @PayloadJson, FechaHora_Modificacion = GETDATE()
                WHERE IdMensaje = @IdMensaje AND EstadoEnvio = N'ERROR_ENVIO'
                """, new { PayloadJson = payload, original.IdMensaje }, commandTimeout: 10));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "No se pudo marcar como reenviado el mensaje {IdMensaje}.", original.IdMensaje);
        }
    }
}
