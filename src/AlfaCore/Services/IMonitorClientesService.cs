using AlfaCore.Models;

namespace AlfaCore.Services;

/// <summary>
/// Monitor de Clientes (Administrar → Monitor de Clientes): estado del sistema legacy de cada cliente
/// (envíos y recepciones de puntos de venta, backup, tareas automáticas). El sistema del cliente manda
/// los datos (POST /api/vb6/monitor-estado) y acá se decide, con los límites de MON_CONTROL_TIPO /
/// MON_CONTROL_CLIENTE, si cada control está OK, en aviso o crítico. Las tablas viven en ALFANET2007.
/// </summary>
public interface IMonitorClientesService
{
    /// <summary>False si la instalación no tiene la conexión <c>AlfaGestion</c> (base central de ALFA NET).</summary>
    bool Disponible { get; }

    /// <summary>True si <paramref name="connectionString"/> apunta a la misma base (servidor + catálogo) que la
    /// conexión <c>AlfaGestion</c>, donde vive el hilo interno de los avisos. Sirve para saber si un enlace a
    /// Conversaciones desde la sesión actual abre ese hilo o uno con el mismo número de otra base.</summary>
    bool EsBaseDelChat(string? connectionString);

    /// <summary>Graba el reporte de un sistema. Lanza <see cref="KeyNotFoundException"/> si la licencia no
    /// existe en ALFA_CENTRAL e <see cref="InvalidOperationException"/> si faltan datos.</summary>
    Task<MonitorReporteResultado> RegistrarReporteAsync(MonitorReporteRequest request, CancellationToken ct = default);

    /// <summary>Todas las filas del tablero ya evaluadas, de peor a mejor estado, con su seguimiento.</summary>
    Task<MonitorTableroDto> GetTableroAsync(CancellationToken ct = default);

    /// <summary>Clientes activos e imputables del padrón central que nunca reportaron al monitor.</summary>
    Task<IReadOnlyList<MonitorClienteSinReporteDto>> GetClientesSinReporteAsync(CancellationToken ct = default);

    /// <summary>Todas las bases que reportaron (también las apagadas), con su abono y los controles apagados de cada una.</summary>
    Task<IReadOnlyList<MonitorBaseConfigDto>> GetBasesConfigAsync(CancellationToken ct = default);

    /// <summary>
    /// Enciende o apaga el control de una base. Con <paramref name="tipoCodigo"/> vacío afecta a la base entera
    /// (deja de aparecer en el tablero y de avisar); con un tipo (BACKUP, DISCO, TAREA...) solo a ese control.
    /// </summary>
    Task GuardarControlBaseAsync(int idOrigen, string? tipoCodigo, bool controlar, string usuario, CancellationToken ct = default);

    /// <summary>Tomar / soltar, silenciar o anotar una fila del tablero.</summary>
    Task GuardarSeguimientoAsync(MonitorSeguimientoRequest request, CancellationToken ct = default);

    /// <summary>
    /// Las filas que volvieron a OK o que ya no existen quedan libres (sin tomar ni nota); los silencios
    /// siguen hasta que vencen. Borra los seguimientos que quedaron vacíos. Devuelve cuántos tocó.
    /// </summary>
    Task<int> LimpiarSeguimientosAsync(MonitorTableroDto tablero, CancellationToken ct = default);

    Task<MonitorAvisoConfigDto> GetAvisoConfigAsync(CancellationToken ct = default);

    /// <summary>Usuarios activos de la base central, donde se entregan los avisos push.</summary>
    Task<IReadOnlyList<string>> GetUsuariosPushAsync(string sistema, CancellationToken ct = default);

    /// <summary>Graba lo que se edita desde el tablero (activo, prioridades, repetir, usuarios push).</summary>
    Task GuardarAvisoConfigAsync(MonitorAvisoConfigDto config, string usuario, CancellationToken ct = default);

    /// <summary>Graba lo que actualiza el proceso de avisos (hilo, último envío, firma, forzar).</summary>
    Task GuardarAvisoEstadoAsync(MonitorAvisoConfigDto config, CancellationToken ct = default);

    /// <summary>Pide al proceso de avisos que mande el aviso en su próximo ciclo (cada minuto).</summary>
    Task SolicitarAvisoAhoraAsync(string usuario, CancellationToken ct = default);

    // ---- AlfaActualizacion_Monitor ---------------------------------------------------------

    /// <summary>Registra (o actualiza, si ya existe) una versión publicada en AlfaArchivos. Queda en NADIE.</summary>
    Task<int> PublicarActualizacionAsync(string version, string archivoRemoto, string sha256, long tamanioBytes,
        string? notas, string usuario, CancellationToken ct = default);

    /// <summary>Todas las versiones, de la más nueva a la más vieja, con cuántos sistemas la tienen.</summary>
    Task<IReadOnlyList<MonitorActualizacionDto>> GetActualizacionesAsync(CancellationToken ct = default);

    /// <summary>Los sistemas (bases) que informan esa versión instalada, para ver quién actualizó.</summary>
    Task<IReadOnlyList<MonitorInstalacionDto>> GetInstalacionesAsync(string version, CancellationToken ct = default);

    /// <summary>Cambia a quién se libera una versión.</summary>
    Task CambiarLiberacionAsync(int idVersion, string liberacion, string? clientesPrueba, string usuario, CancellationToken ct = default);

    /// <summary>
    /// La versión más nueva liberada para el sistema de esa licencia y posterior a <paramref name="versionInstalada"/>,
    /// o null si no hay nada. Lanza <see cref="KeyNotFoundException"/> si la licencia no existe.
    /// </summary>
    Task<MonitorActualizacionPendienteDto?> GetActualizacionPendienteAsync(string licenciaPrincipal, string? versionInstalada, CancellationToken ct = default);
}
