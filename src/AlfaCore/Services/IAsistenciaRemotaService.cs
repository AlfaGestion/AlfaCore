using AlfaCore.Models;

namespace AlfaCore.Services;

public interface IAsistenciaRemotaService
{
    /// <summary>Texto vacío = clientes con conexiones atendidos en los últimos 30 días.</summary>
    Task<List<AsistenciaRemotaClienteResumenDto>> BuscarClientesAsync(string? texto, CancellationToken ct = default);
    Task<AsistenciaRemotaClienteDto?> GetClienteAsync(string codigo, CancellationToken ct = default);
    Task<List<AsistenciaRemotaHistorialDto>> GetHistorialAsync(string codigo, string equipo, CancellationToken ct = default);
    Task<List<AsistenciaRemotaRegistroDto>> GetRegistroAsync(string codigo, string equipo, CancellationToken ct = default);

    /// <summary>Devuelve la clave de un programa del equipo y deja registrado quién la pidió y para qué.</summary>
    Task<string> ObtenerClaveAsync(string codigo, string equipo, string programa, string accion, int? idTicket = null, CancellationToken ct = default);
    Task<string> ObtenerClaveCredencialAsync(string codigo, int idCredencial, string accion, CancellationToken ct = default);
    Task RegistrarConexionAsync(string codigo, string equipo, string programa, int? idTicket = null, CancellationToken ct = default);

    Task GuardarEquipoAsync(string codigo, AsistenciaRemotaEquipoEdicion edicion, CancellationToken ct = default);
    /// <summary>
    /// Guarda el ID de AnyDesk (por ejemplo, el que mandó el cliente por chat) en un equipo existente, o crea el
    /// equipo si no existe. No toca el resto de los datos del equipo.
    /// </summary>
    Task AsignarIdAnyDeskAsync(string codigo, string equipo, string anyDeskId, CancellationToken ct = default);
    Task GuardarCredencialAsync(string codigo, string equipo, AsistenciaRemotaCredencialEdicion edicion, CancellationToken ct = default);
    Task BorrarCredencialAsync(string codigo, int idCredencial, CancellationToken ct = default);

    /// <summary>Pasa al almacén cifrado todas las claves cargadas en el formato de la Mesa de Ayuda VB6.</summary>
    Task<AsistenciaRemotaCifradoResultado> CifrarClavesExistentesAsync(CancellationToken ct = default);

    Task<AsistenciaRemotaPermisos> GetPermisosAsync(CancellationToken ct = default);
}

public sealed record AsistenciaRemotaPermisos(bool VerClaves, bool CifrarExistentes, bool CifradoDisponible, bool SoloCifradas);
