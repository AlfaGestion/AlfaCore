using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

public class MonitorClientesVistaTests
{
    private static readonly DateTime Ahora = new(2026, 12, 17, 15, 0, 0);

    private static MonitorFilaDto Fila(int origen, string tipo, MonitorEstado estado, DateTime? ultimoOk = null,
        string prioridad = "1", string razon = "CLIENTE", string db = "BASE", string? tomadoPor = null, bool silenciado = false)
        => new()
        {
            IdOrigen = origen,
            ClienteCodigo = $"11201{origen:0000}",
            RazonSocial = razon,
            PrioridadCodigo = prioridad,
            DbServidor = "SERVER",
            DbNombre = db,
            UltimoReporte = Ahora.AddMinutes(-origen),
            TipoCodigo = tipo,
            TipoNombre = tipo,
            Estado = estado,
            UltimoOk = ultimoOk,
            TomadoPor = tomadoPor,
            Silenciado = silenciado
        };

    [Fact]
    public void Agrupa_por_origen_con_el_peor_estado_y_los_backups()
    {
        var filas = new[]
        {
            Fila(1, "REPORTE", MonitorEstado.Ok, Ahora),
            Fila(1, "BACKUP", MonitorEstado.Ok, Ahora.AddHours(-10)),
            Fila(1, "BACKUP_NUBE", MonitorEstado.Critico, Ahora.AddDays(-3)),
            Fila(1, "TAREA", MonitorEstado.Aviso),
            Fila(2, "REPORTE", MonitorEstado.Ok, Ahora),
        };

        var bases = MonitorClientesVista.AgruparPorBase(filas);

        Assert.Equal(2, bases.Count);
        var b = bases[0];
        Assert.Equal(1, b.IdOrigen);
        Assert.Equal(MonitorEstado.Critico, b.Estado);
        Assert.Equal(1, b.Criticos);
        Assert.Equal(1, b.Avisos);
        Assert.Equal(Ahora.AddHours(-10), b.UltimoBackupOk);
        Assert.Equal(MonitorEstado.Ok, b.EstadoBackup);
        Assert.Equal(Ahora.AddDays(-3), b.UltimoBackupNubeOk);
        Assert.Equal(MonitorEstado.Critico, b.EstadoBackupNube);
        Assert.Equal(MonitorEstado.Critico, b.Filas[0].Estado);

        Assert.Equal(MonitorEstado.Ok, bases[1].Estado);
        Assert.Null(bases[1].EstadoBackup);
        Assert.Null(bases[1].UltimoBackupOk);
    }

    [Fact]
    public void Ordena_por_estado_y_despues_por_prioridad_sin_prioridad_al_final()
    {
        var filas = new[]
        {
            Fila(1, "REPORTE", MonitorEstado.Critico, prioridad: "", razon: "A"),
            Fila(2, "REPORTE", MonitorEstado.Critico, prioridad: "2", razon: "B"),
            Fila(3, "REPORTE", MonitorEstado.Critico, prioridad: "1", razon: "C"),
            Fila(4, "REPORTE", MonitorEstado.Ok, prioridad: "1", razon: "D"),
        };

        var orden = MonitorClientesVista.AgruparPorBase(filas).Select(b => b.IdOrigen).ToArray();

        Assert.Equal(new[] { 3, 2, 1, 4 }, orden);
    }

    [Fact]
    public void Pendientes_sin_tomar_ignora_lo_tomado_y_lo_silenciado()
    {
        var tomadas = MonitorClientesVista.AgruparPorBase(new[]
        {
            Fila(1, "BACKUP", MonitorEstado.Critico, tomadoPor: "favio"),
            Fila(1, "TAREA", MonitorEstado.Aviso, silenciado: true),
        });
        var libres = MonitorClientesVista.AgruparPorBase(new[]
        {
            Fila(2, "BACKUP", MonitorEstado.Critico, tomadoPor: "favio"),
            Fila(2, "TAREA", MonitorEstado.Aviso),
        });

        Assert.False(tomadas[0].TienePendientesSinTomar);
        Assert.True(libres[0].TienePendientesSinTomar);
    }
}

public class MonitorClientesVistaBackupsTests
{
    private static readonly DateTime Ahora = new(2026, 12, 22, 10, 0, 0);

    private static MonitorFilaDto Fila(int origen, string tipo, MonitorEstado estado, string prioridad = "1", string razon = "CLIENTE")
        => new()
        {
            IdOrigen = origen, ClienteCodigo = $"C{origen}", RazonSocial = razon, PrioridadCodigo = prioridad,
            DbServidor = "S", DbNombre = "B", UltimoReporte = Ahora, TipoCodigo = tipo, TipoNombre = tipo, Estado = estado
        };

    [Fact]
    public void Lista_solo_bases_con_backup_problemas_primero_y_ok_al_final()
    {
        var filas = new[]
        {
            Fila(1, "BACKUP", MonitorEstado.Ok), Fila(1, "BACKUP_NUBE", MonitorEstado.Ok), Fila(1, "REPORTE", MonitorEstado.Critico),
            Fila(2, "BACKUP", MonitorEstado.SinDatos),
            Fila(3, "BACKUP_NUBE", MonitorEstado.Critico, prioridad: "2"), Fila(3, "BACKUP", MonitorEstado.Ok, prioridad: "2"),
            Fila(4, "REPORTE", MonitorEstado.Ok), Fila(4, "TAREA", MonitorEstado.Critico),
        };

        var lista = MonitorClientesVista.Backups(filas);

        Assert.Equal(new[] { 3, 2, 1 }, lista.Select(b => b.Base.IdOrigen).ToArray());
        Assert.Equal(MonitorEstado.Critico, lista[0].Estado);
        Assert.Equal("BACKUP_NUBE", lista[0].Peor.TipoCodigo);
        Assert.Equal(MonitorEstado.SinDatos, lista[1].Estado);
        // El reporte en crítico no cuenta: sus backups están bien.
        Assert.Equal(MonitorEstado.Ok, lista[2].Estado);
    }
}

public class MonitorClientesVistaOrdenBackupsTests
{
    private static MonitorBackupBaseDto B(int id, MonitorEstado estado, DateTime? diario, DateTime? nube = null)
        => new() { Base = new MonitorBaseResumenDto { IdOrigen = id, UltimoBackupOk = diario, UltimoBackupNubeOk = nube }, Estado = estado };

    private static readonly DateTime D = new(2026, 12, 22);

    private static readonly IReadOnlyList<MonitorBackupBaseDto> Lista =
    [
        B(1, MonitorEstado.SinDatos, D.AddDays(-3), D.AddDays(-1)),
        B(2, MonitorEstado.Ok, D, null),
        B(3, MonitorEstado.Critico, null, D.AddDays(-5)),
        B(4, MonitorEstado.Aviso, D.AddDays(-1), D),
    ];

    private static int[] Ids(IReadOnlyList<MonitorBackupBaseDto> l) => l.Select(x => x.Base.IdOrigen).ToArray();

    [Fact]
    public void Estado_ascendente_es_del_peor_al_mejor_y_descendente_al_reves()
    {
        Assert.Equal(new[] { 3, 4, 1, 2 }, Ids(MonitorClientesVista.OrdenarBackups(Lista, "estado", false)));
        Assert.Equal(new[] { 2, 1, 4, 3 }, Ids(MonitorClientesVista.OrdenarBackups(Lista, "estado", true)));
    }

    [Fact]
    public void Fechas_ordenan_y_las_vacias_van_al_final()
    {
        Assert.Equal(new[] { 1, 4, 2, 3 }, Ids(MonitorClientesVista.OrdenarBackups(Lista, "diario", false)));
        Assert.Equal(new[] { 2, 4, 1, 3 }, Ids(MonitorClientesVista.OrdenarBackups(Lista, "diario", true)));
        Assert.Equal(new[] { 4, 1, 3, 2 }, Ids(MonitorClientesVista.OrdenarBackups(Lista, "nube", true)));
    }

    [Fact]
    public void Sin_columna_deja_el_orden_original()
        => Assert.Equal(new[] { 1, 2, 3, 4 }, Ids(MonitorClientesVista.OrdenarBackups(Lista, null, false)));
}
