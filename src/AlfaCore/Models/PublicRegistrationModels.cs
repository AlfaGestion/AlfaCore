namespace AlfaCore.Models;

public sealed class PublicRegistrationRequest
{
    public string Nombre { get; set; } = string.Empty;
    public string Telefono { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string PasswordConfirmacion { get; set; } = string.Empty;
    public string Cuit { get; set; } = string.Empty;
    public string Iva { get; set; } = string.Empty;
    public string RecaptchaToken { get; set; } = string.Empty;
    public string PublicBaseUrl { get; set; } = string.Empty;
    /// <summary>Slug del módulo elegido en /landing/{slug} (ver LandingContenidoCatalogo) — si viene cargado, la prueba de ese módulo se activa sola al confirmar, sin preguntar de nuevo.</summary>
    public string? ModuloSlug { get; set; }
    /// <summary>
    /// Plan elegido en el botón de un plan de la landing (dbo.Planes.Id). Viaja en el link del email
    /// de confirmación (/verify/{codigo}?plan=N) y al confirmar se contrata ese plan; no se guarda en
    /// RegistroPublicoPendiente. Solo se respeta si es un plan visible del módulo de la landing.
    /// </summary>
    public int? IdPlan { get; set; }
}

public sealed class PublicRegistrationResult
{
    public bool Success { get; init; }
    public string Message { get; init; } = string.Empty;
    public string IncidentId { get; init; } = string.Empty;
    public bool VerificationEmailSent { get; init; }
}

public sealed class PublicVerificationResult
{
    public bool Success { get; init; }
    public bool AccountVerified { get; init; }
    public bool ProvisioningCompleted { get; init; }
    public string Message { get; init; } = string.Empty;
    public string IncidentId { get; init; } = string.Empty;
    public string DatabaseName { get; init; } = string.Empty;
    /// <summary>Nombre del módulo activado automáticamente por venir de una landing (null si no aplica o si la activación falló) — Verify.razor usa esto para saltear el selector manual.</summary>
    public string? ModuloPreactivado { get; init; }
    /// <summary>Nombre del plan con el que quedó activado <see cref="ModuloPreactivado"/> (null si el módulo no tiene planes).</summary>
    public string? PlanPreactivado { get; init; }
    /// <summary>Slug del módulo que eligió en la landing, se haya activado solo o no — Verify.razor lo muestra arriba como "Tu elección".</summary>
    public string? ModuloLandingSlug { get; init; }
    /// <summary>Códigos de módulos que la cuenta ya tiene en prueba, activos o pedidos — Verify.razor no los vuelve a ofrecer.</summary>
    public IReadOnlyList<string> CodigosModulosYaTomados { get; init; } = [];
}

public sealed class PublicTrialResult
{
    public bool Success { get; init; }
    public string Message { get; init; } = string.Empty;
}

public sealed class PublicProvisioningRequest
{
    public string IdCliente { get; init; } = string.Empty;
    public string RazonSocial { get; init; } = string.Empty;
    public string Telefono { get; init; } = string.Empty;
    public string Email { get; init; } = string.Empty;
    public string Cuit { get; init; } = string.Empty;
    public string Iva { get; init; } = string.Empty;
    public string UserName { get; init; } = string.Empty;
    public string Password { get; init; } = string.Empty;
}

public sealed class PublicProvisioningResult
{
    public bool Success { get; init; }
    public string DatabaseName { get; init; } = string.Empty;
    public string DatabaseUser { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
}
