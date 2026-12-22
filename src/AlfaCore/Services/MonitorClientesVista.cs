using AlfaCore.Models;

namespace AlfaCore.Services;

/// <summary>
/// Reglas de la vista "Por cliente y base" del Monitor de Clientes (2026-12-17). Sin base de datos:
/// agrupa las filas ya evaluadas del tablero por sistema (origen = cliente + servidor + base).
/// </summary>
public static class MonitorClientesVista
{
    public const string TipoBackup = "BACKUP";
    public const string TipoBackupNube = "BACKUP_NUBE";

    /// <summary>
    /// Un resumen por origen, ordenado por peor estado, prioridad (P1 primero, sin prioridad al final),
    /// razón social y base.
    /// </summary>
    public static IReadOnlyList<MonitorBaseResumenDto> AgruparPorBase(IEnumerable<MonitorFilaDto> filas)
    {
        ArgumentNullException.ThrowIfNull(filas);

        return filas
            .GroupBy(f => f.IdOrigen)
            .Select(Resumir)
            .OrderBy(b => b.Estado)
            .ThenBy(b => int.TryParse(b.PrioridadCodigo, out var n) ? n : int.MaxValue)
            .ThenBy(b => b.RazonSocial, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(b => b.DbNombre, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Vista "Backups" (2026-12-22): todas las bases que tienen backup configurado (BACKUP o BACKUP_NUBE),
    /// con el peor estado entre esos dos controles. Primero las que tienen problemas (crítico, aviso, sin datos),
    /// después las OK; dentro de cada grupo, por prioridad, razón social y base.
    /// </summary>
    public static IReadOnlyList<MonitorBackupBaseDto> Backups(IEnumerable<MonitorFilaDto> filas)
    {
        ArgumentNullException.ThrowIfNull(filas);

        return AgruparPorBase(filas)
            .Select(b => (Base: b, Peor: b.Filas
                .Where(f => EsBackup(f.TipoCodigo))
                .OrderBy(f => f.Estado)
                .ThenBy(f => f.TipoOrden)
                .FirstOrDefault()))
            .Where(x => x.Peor is not null)
            .Select(x => new MonitorBackupBaseDto { Base = x.Base, Estado = x.Peor!.Estado, Peor = x.Peor })
            .OrderBy(x => x.Estado == MonitorEstado.Ok)
            .ThenBy(x => x.Estado)
            .ThenBy(x => int.TryParse(x.Base.PrioridadCodigo, out var n) ? n : int.MaxValue)
            .ThenBy(x => x.Base.RazonSocial, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(x => x.Base.DbNombre, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Orden por columna de la vista Backups. <paramref name="columna"/>: "estado" (Crítico, Aviso, Sin datos, OK),
    /// "diario" (último backup OK) o "nube" (última subida OK). Las fechas vacías van siempre al final.
    /// Empates: el orden original (peor estado, prioridad, razón social).
    /// </summary>
    public static IReadOnlyList<MonitorBackupBaseDto> OrdenarBackups(IReadOnlyList<MonitorBackupBaseDto> lista, string? columna, bool descendente)
    {
        ArgumentNullException.ThrowIfNull(lista);
        return columna switch
        {
            "estado" => descendente
                ? lista.OrderByDescending(x => x.Estado).ToList()
                : lista.OrderBy(x => x.Estado).ToList(),
            "diario" => PorFecha(lista, x => x.Base.UltimoBackupOk, descendente),
            "nube" => PorFecha(lista, x => x.Base.UltimoBackupNubeOk, descendente),
            _ => lista
        };
    }

    private static List<MonitorBackupBaseDto> PorFecha(IReadOnlyList<MonitorBackupBaseDto> lista, Func<MonitorBackupBaseDto, DateTime?> fecha, bool descendente)
    {
        var conFecha = lista.OrderBy(x => fecha(x) is null);
        return (descendente ? conFecha.ThenByDescending(fecha) : conFecha.ThenBy(fecha)).ToList();
    }

    public static bool EsBackup(string? tipoCodigo)
        => string.Equals(tipoCodigo, TipoBackup, StringComparison.OrdinalIgnoreCase)
            || string.Equals(tipoCodigo, TipoBackupNube, StringComparison.OrdinalIgnoreCase);

    private static MonitorBaseResumenDto Resumir(IGrouping<int, MonitorFilaDto> g)
    {
        var filas = g.OrderBy(f => f.Estado).ThenBy(f => f.TipoOrden).ThenBy(f => f.Destino, StringComparer.OrdinalIgnoreCase).ToList();
        var primera = filas[0];
        var backup = Control(filas, TipoBackup);
        var nube = Control(filas, TipoBackupNube);

        return new MonitorBaseResumenDto
        {
            IdOrigen = g.Key,
            ClienteCodigo = primera.ClienteCodigo,
            RazonSocial = primera.RazonSocial,
            PrioridadCodigo = primera.PrioridadCodigo,
            PrioridadDescripcion = primera.PrioridadDescripcion,
            DbServidor = primera.DbServidor,
            DbNombre = primera.DbNombre,
            HostCliente = filas.Select(f => f.HostCliente).FirstOrDefault(h => !string.IsNullOrWhiteSpace(h)),
            UltimoReporte = filas.Max(f => f.UltimoReporte),
            Estado = filas.Min(f => f.Estado),
            Criticos = filas.Count(f => f.Estado == MonitorEstado.Critico),
            Avisos = filas.Count(f => f.Estado == MonitorEstado.Aviso),
            SinDatos = filas.Count(f => f.Estado == MonitorEstado.SinDatos),
            UltimoBackupOk = backup?.UltimoOk,
            EstadoBackup = backup?.Estado,
            UltimoBackupNubeOk = nube?.UltimoOk,
            EstadoBackupNube = nube?.Estado,
            TienePendientesSinTomar = filas.Any(f => f.Estado is MonitorEstado.Critico or MonitorEstado.Aviso && !f.Tomado && !f.Silenciado),
            Filas = filas
        };
    }

    // Un origen tiene una sola fila de cada tipo de backup; si hubiera más (destinos distintos), vale la peor.
    private static MonitorFilaDto? Control(IReadOnlyList<MonitorFilaDto> filas, string tipo)
        => filas
            .Where(f => string.Equals(f.TipoCodigo, tipo, StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f.Estado)
            .ThenBy(f => f.UltimoOk ?? DateTime.MinValue)
            .FirstOrDefault();
}
