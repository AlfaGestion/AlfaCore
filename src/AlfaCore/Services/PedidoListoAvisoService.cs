using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public interface IPedidoListoAvisoService
{
    /// <summary>
    /// Avisa por WhatsApp que el pedido está listo, si PROD_AVISO_LISTO_WHATSAPP = SI. Nunca lanza: devuelve el texto del resultado
    /// (null si el aviso está apagado) para mostrarlo al usuario; el cambio de estado del pedido no depende de este envío.
    /// </summary>
    Task<string?> AvisarAsync(SqlConnection cn, string idComprobante, string cliente, string telefono, DateTime? fechaEntrega, CancellationToken ct = default);
}

/// <summary>
/// Aviso «pedido listo» por WhatsApp con una plantilla aprobada de Meta (cuerpo sin adjunto). Variables por posición:
/// {{1}} cliente, {{2}} número de pedido, {{3}} fecha y hora de entrega; las demás van con «-». Claves de TA_CONFIGURACION
/// (grupo PRODUCCION): PROD_AVISO_LISTO_WHATSAPP, PROD_WA_LISTO_PLANTILLA (id), PROD_WA_LISTO_NUMERO (id, opcional),
/// PROD_WA_LISTO_PRUEBA (celular: si está, todos los avisos van ahí).
/// </summary>
public sealed class PedidoListoAvisoService(
    IAppUserSessionService appUserSession, IAppEventService events,
    IConversacionesService? conversaciones = null, IConversacionesConfigService? conversacionesConfig = null) : IPedidoListoAvisoService
{
    public const string ClaveActivo = "PROD_AVISO_LISTO_WHATSAPP";
    public const string ClavePlantilla = "PROD_WA_LISTO_PLANTILLA";
    public const string ClaveNumero = "PROD_WA_LISTO_NUMERO";
    public const string ClavePrueba = "PROD_WA_LISTO_PRUEBA";

    public async Task<string?> AvisarAsync(SqlConnection cn, string idComprobante, string cliente, string telefono, DateTime? fechaEntrega, CancellationToken ct = default)
    {
        try
        {
            if (!string.Equals(await ConfigAsync(cn, ClaveActivo, ct), "SI", StringComparison.OrdinalIgnoreCase)) return null;
            if (conversaciones is null || conversacionesConfig is null) return "Aviso por WhatsApp: no está disponible en este servidor.";
            if (!long.TryParse(await ConfigAsync(cn, ClavePlantilla, ct), out var idPlantilla) || idPlantilla <= 0)
                return "Aviso por WhatsApp: falta elegir la plantilla (clave PROD_WA_LISTO_PLANTILLA).";
            var prueba = ReclamoSaldosPlantilla.NormalizarTelefono(await ConfigAsync(cn, ClavePrueba, ct));
            var destino = prueba.Length > 0 ? prueba : ReclamoSaldosPlantilla.NormalizarTelefono(telefono);
            if (destino.Length == 0) return $"Aviso por WhatsApp: el pedido {idComprobante} no tiene un celular válido.";

            var plantilla = await conversaciones.GetTemplateAsync(idPlantilla, ct);
            if (plantilla is null || !plantilla.Activa || !string.Equals(plantilla.EstadoMeta, "APPROVED", StringComparison.OrdinalIgnoreCase))
                return "Aviso por WhatsApp: la plantilla configurada no está aprobada por Meta.";
            if (WhatsAppTemplateValidation.UnsupportedReason(plantilla, documentoDisponible: false) is { Length: > 0 } motivoPlantilla)
                return $"Aviso por WhatsApp: la plantilla no es compatible ({motivoPlantilla}).";

            var n = ReclamoSaldosPlantilla.ContarVariablesPlantilla(plantilla.CuerpoTexto);
            var base3 = new[] { PlantillaNombre.Valor(plantilla.CuerpoTexto, 1, cliente), idComprobante.Trim(), fechaEntrega is { } f ? f.ToString("dd/MM HH:mm") : "-" };
            var valores = Enumerable.Range(0, n).Select(i => i < base3.Length && base3[i].Length > 0 ? base3[i] : "-").ToList();

            int.TryParse(await ConfigAsync(cn, ClaveNumero, ct), out var numero);
            var usuario = appUserSession.GetCurrentUserName().Trim();
            var conv = await conversaciones.CreateOrGetWhatsAppConversationAsync(new ConversacionCrearWhatsAppRequest
            { TelefonoWhatsApp = destino, IdNumeroWhatsApp = numero > 0 ? numero : null, UsuarioAccion = usuario }, ct);
            await conversaciones.SendTemplateMessageAsync(new ConversacionPlantillaSendRequest
            {
                IdConversacion = conv.IdConversacion, IdPlantilla = plantilla.IdPlantilla, NombreMeta = plantilla.NombreMeta, Idioma = plantilla.Idioma,
                EsMetaRemota = plantilla.EsMetaRemota, UsuarioAccion = usuario, ValoresVariables = valores
            }, ct);
            return prueba.Length > 0 ? $"Aviso enviado por WhatsApp en modo prueba a {destino}." : $"Aviso enviado por WhatsApp a {destino}.";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var motivo = ex is AppUserFacingException { InnerException: { } causa } uf ? $"{causa.Message} (incidente {uf.ErrorCode})"
                : ex is AppUserFacingException u ? u.UserMessage : ex.Message;
            await events.LogErrorAsync("PedidoListoAviso", "Avisar", ex, "No se pudo avisar por WhatsApp que el pedido está listo.", new { idComprobante }, ct: CancellationToken.None);
            return $"No se pudo avisar por WhatsApp: {motivo}";
        }
    }

    private static async Task<string> ConfigAsync(SqlConnection cn, string clave, CancellationToken ct)
        => await cn.ExecuteScalarAsync<string>(new CommandDefinition("""
            SELECT TOP (1) LTRIM(RTRIM(ISNULL(NULLIF(CONVERT(varchar(max), ValorAux), ''), VALOR))) FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = @Clave;
            """, new { Clave = clave.ToUpperInvariant() }, cancellationToken: ct)) ?? "";
}
