namespace AlfaCore.Models;

public sealed class AlfaGoLoginRequest
{
    public string Login { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public int? IdBase { get; set; }
}

public sealed class AlfaGoLoginSistemaRequest
{
    public string Login { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public int IdBase { get; set; }
    public string Usuario { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
}

public sealed class AlfaGoLoginVendedorRequest
{
    public string AccessToken { get; set; } = string.Empty;
    public int IdBase { get; set; }
    public string Usuario { get; set; } = string.Empty;
    public string Vendedor { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
}

public sealed class AlfaGoLoginResponse
{
    public string AccessToken { get; init; } = string.Empty;
    public string TokenType { get; init; } = "Bearer";
    public DateTime ExpiresAtUtc { get; init; }
    public string Email { get; init; } = string.Empty;
    public string Usuario { get; init; } = string.Empty;
    public string IdCliente { get; init; } = string.Empty;
    public string Cliente { get; init; } = string.Empty;
    public AlfaGoVendedorDto? Vendedor { get; init; }
    public AlfaGoBaseSessionDto Base { get; init; } = new();
}

public sealed class AlfaGoVendedorDto
{
    public string Id { get; init; } = string.Empty;
    public string Nombre { get; init; } = string.Empty;
}

public sealed class AlfaGoBaseSessionDto
{
    public int IdBase { get; init; }
    public string Nombre { get; init; } = string.Empty;
    public string VersionApi { get; init; } = string.Empty;
    public string Ddns { get; init; } = string.Empty;
}

public sealed class AlfaGoBaseReferenceDto
{
    public int IdBase { get; init; }
    public string IdCliente { get; init; } = string.Empty;
    public string Nombre { get; init; } = string.Empty;
    public string VersionApi { get; init; } = string.Empty;
    public string Ddns { get; init; } = string.Empty;
}

public sealed record AlfaGoLoginFailure(
    string Code,
    string Message,
    int StatusCode,
    string? Email = null,
    int? IdBase = null,
    AlfaGoBaseReferenceDto? Base = null,
    IReadOnlyList<AlfaGoBaseReferenceDto>? Bases = null,
    bool? SuperAdmin = null);
