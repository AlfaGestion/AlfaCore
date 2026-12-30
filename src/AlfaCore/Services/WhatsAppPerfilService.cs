using AlfaCore.Models;

namespace AlfaCore.Services;

public interface IWhatsAppPerfilService
{
    /// <summary>Perfil de empresa del número tal como está hoy en Meta.</summary>
    Task<WhatsAppPerfilVistaDto> GetAsync(int idBase, ConversacionWhatsAppNumeroDto numero, CancellationToken ct = default);

    /// <summary>Manda a Meta solo lo que cambió (y la foto, si hay una nueva) y devuelve el perfil releído.</summary>
    Task<WhatsAppPerfilGuardadoDto> GuardarAsync(int idBase, ConversacionWhatsAppNumeroDto numero, WhatsAppPerfilDto original,
        WhatsAppPerfilDto nuevo, WhatsAppPerfilFoto? foto, CancellationToken ct = default);
}

public sealed class WhatsAppPerfilService(
    IConversacionesConfigService conversacionesConfig,
    IWhatsAppRuntimeCredentialResolver credentialResolver,
    IMetaWhatsAppManagementClient managementClient,
    IAppEventService appEvents) : IWhatsAppPerfilService
{
    private const string MensajeAppCelular =
        "Este número también se usa desde la app WhatsApp Business. Meta solo deja cambiar el perfil desde el celular.";

    public async Task<WhatsAppPerfilVistaDto> GetAsync(int idBase, ConversacionWhatsAppNumeroDto numero, CancellationToken ct = default)
    {
        try
        {
            var credential = await ResolverAsync(idBase, numero, ct);
            return await LeerAsync(credential, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw await RegistrarAsync(ex, "Leer", "No se pudo traer el perfil desde Meta.", idBase, numero, ct);
        }
    }

    public async Task<WhatsAppPerfilGuardadoDto> GuardarAsync(int idBase, ConversacionWhatsAppNumeroDto numero, WhatsAppPerfilDto original,
        WhatsAppPerfilDto nuevo, WhatsAppPerfilFoto? foto, CancellationToken ct = default)
    {
        original = WhatsAppPerfilReglas.Normalizar(original);
        nuevo = WhatsAppPerfilReglas.Normalizar(nuevo);
        if (WhatsAppPerfilReglas.Validar(original, nuevo) is { } problema)
            throw new AppValidationException(problema, new ValidationResult());

        string? tipoFoto = null;
        if (foto is not null)
        {
            tipoFoto = WhatsAppPerfilReglas.TipoFoto(foto.Contenido)
                ?? throw new AppValidationException("La foto tiene que ser una imagen JPG o PNG.", new ValidationResult());
            if (foto.Contenido.Length > WhatsAppPerfilReglas.MaxFotoBytes)
                throw new AppValidationException("La foto no puede pesar más de 5 MB.", new ValidationResult());
        }

        var cambios = WhatsAppPerfilReglas.Cambios(original, nuevo);
        WhatsAppRuntimeCredential credential;
        try
        {
            credential = await ResolverAsync(idBase, numero, ct);
            // Se vuelve a mirar en Meta: el número pudo pasar a usarse desde el celular con la pantalla abierta.
            var datos = await managementClient.GetPhoneProfileInfoAsync(credential.PhoneNumberId, credential.AccessToken, credential.GraphVersion, ct);
            if (datos.UsaAppDelCelular)
                throw new AppValidationException(MensajeAppCelular, new ValidationResult());

            if (foto is not null)
                cambios["profile_picture_handle"] = await managementClient.UploadFileAsync(
                    foto.Contenido, foto.NombreArchivo, tipoFoto!, credential.AccessToken, credential.GraphVersion, ct);

            if (cambios.Count > 0)
                await managementClient.UpdateBusinessProfileAsync(credential.PhoneNumberId, cambios, credential.AccessToken, credential.GraphVersion, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AppValidationException)
        {
            throw await RegistrarAsync(ex, "Guardar", "Meta no aceptó los cambios del perfil.", idBase, numero, ct);
        }

        // Desde acá el cambio ya está hecho en Meta: un problema al auditar o releer no es un error de guardado.
        if (cambios.Count > 0)
            await appEvents.LogAuditAsync("Conversaciones", "WhatsAppPerfilGuardar", "WHATSAPP_NUMERO", numero.IdNumero.ToString(),
                "Se modificó el perfil de WhatsApp en Meta.", new { idBase, numero.PhoneNumberId, Campos = cambios.Keys.ToArray() }, ct);

        try
        {
            var vista = await LeerAsync(credential, ct);
            if (vista.Perfil is null)
                return new(vista, []);
            var pendientes = WhatsAppPerfilReglas.Cambios(WhatsAppPerfilReglas.Normalizar(vista.Perfil), nuevo);
            return new(vista, pendientes.Keys.Where(cambios.ContainsKey).Select(WhatsAppPerfilReglas.NombreCampo).ToArray());
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await RegistrarAsync(ex, "Releer", "Los cambios se guardaron en Meta, pero no se pudo volver a leer el perfil.", idBase, numero, ct);
            return new(null, []);
        }
    }

    private async Task<WhatsAppRuntimeCredential> ResolverAsync(int idBase, ConversacionWhatsAppNumeroDto numero, CancellationToken ct)
    {
        var legacyConfig = await conversacionesConfig.GetWhatsAppConfigAsync(idBase, ct);
        return await credentialResolver.ResolveAsync(idBase, numero.IdNumero, numero.PhoneNumberId, legacyConfig, ct);
    }

    private async Task<WhatsAppPerfilVistaDto> LeerAsync(WhatsAppRuntimeCredential credential, CancellationToken ct)
    {
        var numero = await managementClient.GetPhoneProfileInfoAsync(credential.PhoneNumberId, credential.AccessToken, credential.GraphVersion, ct);
        try
        {
            return new(numero, await managementClient.GetBusinessProfileAsync(credential.PhoneNumberId, credential.AccessToken, credential.GraphVersion, ct));
        }
        catch (MetaWhatsAppManagementException) when (numero.UsaAppDelCelular)
        {
            // Con la app del celular Meta no garantiza el perfil por la API: se muestra el aviso, no un error.
            return new(numero, null);
        }
    }

    private async Task<AppUserFacingException> RegistrarAsync(Exception ex, string accion, string mensaje, int idBase,
        ConversacionWhatsAppNumeroDto numero, CancellationToken ct)
    {
        var meta = ex as MetaWhatsAppManagementException;
        var codigo = await appEvents.LogErrorAsync("Conversaciones", $"WhatsAppPerfil{accion}", ex, mensaje,
            new { idBase, numero.IdNumero, numero.PhoneNumberId, MetaCode = meta?.ErrorCode, meta?.ErrorSubcode, meta?.MetaErrorMessage },
            AppEventSeverity.Error, ct);
        var detalle = meta?.RequiresReauthorization == true
            ? $"{mensaje} La conexión con Meta no tiene permiso para hacerlo."
            : mensaje;
        return new AppUserFacingException(detalle, codigo, ex);
    }
}
