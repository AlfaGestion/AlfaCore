namespace AlfaCore.Models;

public sealed class UsuarioCentralGridDto
{
    public string UserName { get; init; } = string.Empty;
    public string IdCliente { get; init; } = string.Empty;
    public string RazonSocial { get; init; } = string.Empty;
}

public sealed class AdminClienteDto
{
    public string IdCliente { get; init; } = string.Empty;
    public string RazonSocial { get; init; } = string.Empty;
    public string IdWeb { get; init; } = string.Empty;
    public bool SuperAdmin { get; init; }
    /// <summary>Licencia del legacy (VB6, CfgNW("LICENCIAPRINCIPAL")). Por defecto es el IdCliente.</summary>
    public string LicenciaPrincipal { get; init; } = string.Empty;
    public string FtpServer { get; init; } = string.Empty;
    public string FtpUsuario { get; init; } = string.Empty;
    public bool TieneFtpClave { get; init; }
    public DateTime? FechaActivacion { get; init; }
}

/// <summary>Fila del filtro "clientes con el módulo X" del buscador de Administrar -- misma
/// semántica de EstaActivo que ClienteModuloDto (legacy/explícito/prueba vigente), pivotada por
/// módulo en vez de por cliente.</summary>
public sealed class AdminClienteConModuloDto
{
    public string IdCliente { get; init; } = string.Empty;
    public string RazonSocial { get; init; } = string.Empty;
    public string IdWeb { get; init; } = string.Empty;
    public bool EsClienteLegacy { get; init; }
    public bool EstaActivo { get; init; }
    public string Estado { get; init; } = string.Empty;
    public DateTime? ActivadoUtc { get; init; }
    public DateTime? PruebaVenceUtc { get; init; }
}

public sealed class AdminBaseDto
{
    public int IdBase { get; init; }
    public string IdCliente { get; init; } = string.Empty;
    public string Nombre { get; init; } = string.Empty;
    public string DbServer { get; init; } = string.Empty;
    public string DbName { get; init; } = string.Empty;
    public string DbUser { get; init; } = string.Empty;
    public string DbPassword { get; init; } = string.Empty;
}

public sealed class AdminUserDto
{
    public string UserName { get; init; } = string.Empty;
    public string IdCliente { get; init; } = string.Empty;
    public string RazonSocial { get; init; } = string.Empty;
    public string Password { get; init; } = string.Empty;
}

public sealed class ClienteAlfaLookupDto
{
    public string Codigo { get; init; } = string.Empty;
    public string RazonSocial { get; init; } = string.Empty;
    public string Documento { get; init; } = string.Empty;
    public string Mail { get; init; } = string.Empty;
}

public sealed class CrearClienteRequest
{
    public string IdCliente { get; set; } = string.Empty;
    public string RazonSocial { get; set; } = string.Empty;
    public string IdWeb { get; set; } = string.Empty;
    public bool SuperAdmin { get; set; }
    public string? PasswordInicial { get; set; }
    /// <summary>Vacía al crear = el IdCliente. Vacía al editar = se conserva la actual.</summary>
    public string LicenciaPrincipal { get; set; } = string.Empty;
    public string FtpServer { get; set; } = string.Empty;
    public string FtpUsuario { get; set; } = string.Empty;
    /// <summary>Vacía al editar = se conserva la actual (igual que la contraseña de las bases).</summary>
    public string? FtpClave { get; set; }
}

/// <summary>Datos que el legacy (VB6) pide a partir de su licencia: reemplaza la lectura directa de
/// ESTADISTICAS.dbo.clientes / sp_ObtenerDatosLicencia.</summary>
public sealed class LicenciaLegacyDto
{
    public string IdCliente { get; init; } = string.Empty;
    public string FtpServer { get; init; } = string.Empty;
    public string FtpUsuario { get; init; } = string.Empty;
    public string FtpClave { get; init; } = string.Empty;
    public DateTime? FechaActivacion { get; init; }
}

public sealed class CrearBaseRequest
{
    public int? IdBase { get; set; }
    public string IdCliente { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;
    public string DbServer { get; set; } = string.Empty;
    public string DbName { get; set; } = string.Empty;
    public string DbUser { get; set; } = string.Empty;
    public string DbPassword { get; set; } = string.Empty;
}

public sealed class CrearUserRequest
{
    public string UserName { get; set; } = string.Empty;
    public string? Password { get; set; }
    public string IdCliente { get; set; } = string.Empty;
}

/// <summary>
/// Borra por completo un cliente de prueba: logins centrales, base(s) registradas, pruebas de
/// módulos y el registro oficial (CUIT) en ALFANET2007 — para poder reusar el mismo CUIT/email en
/// un alta pública nueva. Solo pensado para datos de prueba; ver
/// <see cref="ICentralAdminService.ResetClientePruebaAsync"/> para el detalle de qué se borra y
/// qué se preserva si el cliente tiene actividad real.
/// </summary>
public sealed class ResetClientePruebaRequest
{
    public string IdCliente { get; set; } = string.Empty;
    /// <summary>Si es true, además borra la base de SQL Server física y su login — irreversible.</summary>
    public bool EliminarBaseFisica { get; set; }
}

public sealed class ResetClientePruebaResult
{
    public bool RegistroOficialEliminado { get; init; }
    public string? MotivoRegistroOficialNoEliminado { get; init; }
    public IReadOnlyList<string> BasesFisicasEliminadas { get; init; } = [];
}

// ---- Asistente IA (servidor MCP): estado por base y accesos por usuario (ALFA_CENTRAL.MCP_BASE / MCP_ACCESO) ----

public sealed class McpBaseEstadoDto
{
    public int IdBase { get; init; }
    public bool Habilitada { get; init; }
    public string UsuarioSql { get; init; } = string.Empty;
    public DateTime? Modificado { get; init; }
}

public sealed class McpAccesoDto
{
    public string Email { get; init; } = string.Empty;
    public int IdBase { get; init; }
    public bool Activo { get; init; }
    public DateTime? InvitadoUtc { get; init; }
    public DateTime? UltimoIngresoUtc { get; init; }
}

/// <summary>EsquemaListo = false cuando falta el script central 2026-11-27-042 en ALFA_CENTRAL.</summary>
public sealed record McpEstadoClienteDto(bool EsquemaListo, IReadOnlyDictionary<int, McpBaseEstadoDto> Bases, IReadOnlyList<McpAccesoDto> Accesos);

/// <summary>VistasConError: vistas del esquema dir que la actualizacion no pudo crear en esa base (null = todas bien).</summary>
public sealed record McpHabilitacionResultadoDto(string Login, string? VistasConError);

/// <summary>Resultado de pasar las claves de MCP_BASE a la llave común desde un servidor.</summary>
public sealed record McpLlaveComunResultadoDto(string Servidor, IReadOnlyList<int> Pasadas, IReadOnlyList<int> DeOtroServidor, int ConLlaveComun);

public sealed record McpAccesosGuardadosDto(int Agregadas, int Quitadas, bool InvitacionEnviada);
