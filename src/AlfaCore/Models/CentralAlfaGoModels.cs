namespace AlfaCore.Models;

public sealed class AlfaGoBaseConfigDto
{
    public int IdBase { get; init; }
    public string IdCliente { get; init; } = string.Empty;
    public string NombreBase { get; init; } = string.Empty;
    public string Email { get; init; } = string.Empty;
    public string VersionApi { get; init; } = string.Empty;
    public string Ddns { get; init; } = string.Empty;
    public bool Habilitado { get; init; }
}

public sealed class GuardarAlfaGoBaseConfigRequest
{
    public int IdBase { get; set; }
    public string Email { get; set; } = string.Empty;
    public string VersionApi { get; set; } = string.Empty;
    public string Ddns { get; set; } = string.Empty;
    public bool Habilitado { get; set; }
}

public sealed class AlfaGoAccesoDto
{
    public string Email { get; init; } = string.Empty;
    public int IdBase { get; init; }
    public string NombreBase { get; init; } = string.Empty;
    public bool Activo { get; init; }
}

public sealed record AlfaGoAsociacionResult(bool Asociado, int IdBase, string NombreBase);
