using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;
using Xunit.Abstractions;

namespace AlfaCore.Tests;

/// <summary>Plan por turno contra una base de pruebas (ALFACORE_TEST_SQL con «PRUEBA») y los pedidos 9998… del 24/12. Solo lee.</summary>
public sealed class ProduccionPlanTurnoSqlTests(ITestOutputHelper salida)
{
    private static string? Conexion => Environment.GetEnvironmentVariable("ALFACORE_TEST_SQL");

    [Fact]
    public async Task Plan_del_dia_la_manana_y_la_tarde_de_los_pedidos_de_prueba()
    {
        if (string.IsNullOrWhiteSpace(Conexion) || !Conexion.Contains("PRUEBA", StringComparison.OrdinalIgnoreCase)) return;
        var sesion = new SessionDto { Id = Guid.NewGuid() };
        var sessions = PedidoSectorSqlTests_Crear<ISessionService>(m => { m["GetConnectionString"] = _ => Conexion!; m["GetActiveSession"] = _ => sesion; });
        var user = PedidoSectorSqlTests_Crear<IAppUserSessionService>(m => { m["get_IsAuthenticated"] = _ => true; m["IsAuthorizedForSession"] = _ => true; m["GetCurrentUserName"] = _ => "prueba"; });
        var permisos = PedidoSectorSqlTests_Crear<IPermissionService>(m => m["HasAccessAsync"] = _ => Task.FromResult(true));
        var eventos = PedidoSectorSqlTests_Crear<IAppEventService>(_ => { });
        var servicio = new ProduccionPlanService(sessions, user, permisos, eventos);

        async Task<ProduccionPlan> Plan(string turno) => await servicio.GetPlanAsync(
            new ProduccionPlanFiltro { Fecha = new DateTime(2026, 12, 24), Turno = turno, UsaVentaEsperada = false });
        var dia = await Plan(""); var man = await Plan("Mañana"); var tar = await Plan("Tarde");
        foreach (var (n, p) in new[] { ("día", dia), ("mañana", man), ("tarde", tar) })
            salida.WriteLine($"{n}: " + string.Join("; ", p.Lineas.Where(x => x.Pedidos > 0).Select(x => $"{x.Descripcion} ped {x.Pedidos:0.##} prod {x.AProducir:0.##}")));

        // Lo pedido en el día es lo pedido a la mañana más lo pedido a la tarde, artículo por artículo.
        foreach (var d in dia.Lineas)
        {
            var m = man.Lineas.FirstOrDefault(x => x.Articulo == d.Articulo)?.Pedidos ?? 0m;
            var t = tar.Lineas.FirstOrDefault(x => x.Articulo == d.Articulo)?.Pedidos ?? 0m;
            Assert.Equal(d.Pedidos, m + t);
        }
        Assert.Equal("Tarde", tar.Turno);
        Assert.Contains(man.Lineas, x => x.Pedidos > 0);
        Assert.Contains(tar.Lineas, x => x.Pedidos > 0);
    }

    [Fact]
    public async Task Evento_reemplaza_el_promedio_por_la_venta_del_anio_anterior()
    {
        if (string.IsNullOrWhiteSpace(Conexion) || !Conexion.Contains("PRUEBA", StringComparison.OrdinalIgnoreCase)) return;
        var sesion = new SessionDto { Id = Guid.NewGuid() };
        var sessions = PedidoSectorSqlTests_Crear<ISessionService>(m => { m["GetConnectionString"] = _ => Conexion!; m["GetActiveSession"] = _ => sesion; });
        var user = PedidoSectorSqlTests_Crear<IAppUserSessionService>(m => { m["get_IsAuthenticated"] = _ => true; m["IsAuthorizedForSession"] = _ => true; m["GetCurrentUserName"] = _ => "prueba"; });
        var permisos = PedidoSectorSqlTests_Crear<IPermissionService>(m => m["HasAccessAsync"] = _ => Task.FromResult(true));
        var servicio = new ProduccionPlanService(sessions, user, permisos, PedidoSectorSqlTests_Crear<IAppEventService>(_ => { }));
        var fecha = new DateTime(2026, 12, 24);
        var id = await servicio.GuardarEventoAsync(new ProduccionEvento { Nombre = "PRUEBA Navidad", Desde = fecha, Hasta = fecha, RefDesde = new DateTime(2025, 12, 24), Porcentaje = 20 });
        try
        {
            var plan = await servicio.GetPlanAsync(new ProduccionPlanFiltro { Fecha = fecha, UsaVentaEsperada = true });
            salida.WriteLine(plan.Evento + " | " + string.Join("; ", plan.Lineas.Where(x => x.VentaEsperada > 0).Select(x => $"{x.Descripcion} {x.VentaEsperada:0.##}")));
            Assert.Equal("PRUEBA Navidad", plan.Evento);
            Assert.Contains(plan.Avisos, x => x.Contains("Evento «PRUEBA Navidad»"));
        }
        finally { await servicio.EliminarEventoAsync(id); }
        Assert.DoesNotContain(await servicio.ListarEventosAsync(), x => x.IdEvento == id);
    }

    [Fact]
    public async Task Promedio_de_mostrador_sin_encargos_no_supera_al_promedio_total()
    {
        if (string.IsNullOrWhiteSpace(Conexion) || !Conexion.Contains("PRUEBA", StringComparison.OrdinalIgnoreCase)) return;
        var sesion = new SessionDto { Id = Guid.NewGuid() };
        var sessions = PedidoSectorSqlTests_Crear<ISessionService>(m => { m["GetConnectionString"] = _ => Conexion!; m["GetActiveSession"] = _ => sesion; });
        var user = PedidoSectorSqlTests_Crear<IAppUserSessionService>(m => { m["get_IsAuthenticated"] = _ => true; m["IsAuthorizedForSession"] = _ => true; m["GetCurrentUserName"] = _ => "prueba"; });
        var permisos = PedidoSectorSqlTests_Crear<IPermissionService>(m => m["HasAccessAsync"] = _ => Task.FromResult(true));
        var servicio = new ProduccionPlanService(sessions, user, permisos, PedidoSectorSqlTests_Crear<IAppEventService>(_ => { }));
        var fecha = new DateTime(2026, 12, 17);
        var con = await servicio.GetPlanAsync(new ProduccionPlanFiltro { Fecha = fecha, UsaVentaEsperada = true, MostradorSinEncargos = false });
        var sin = await servicio.GetPlanAsync(new ProduccionPlanFiltro { Fecha = fecha, UsaVentaEsperada = true, MostradorSinEncargos = true });
        salida.WriteLine($"con encargos {con.Lineas.Sum(x => x.VentaEsperada):0.##} | sin encargos {sin.Lineas.Sum(x => x.VentaEsperada):0.##}");
        foreach (var l in sin.Lineas)
            Assert.True(l.VentaEsperada <= (con.Lineas.FirstOrDefault(x => x.Articulo == l.Articulo)?.VentaEsperada ?? 0m) + 0.001m, l.Descripcion);
        Assert.True(sin.Lineas.Sum(x => x.VentaEsperada) <= con.Lineas.Sum(x => x.VentaEsperada));
    }

    [Fact]
    public async Task Planificar_mostrador_trae_encargos_y_referencias_del_evento()
    {
        if (string.IsNullOrWhiteSpace(Conexion) || !Conexion.Contains("PRUEBA", StringComparison.OrdinalIgnoreCase)) return;
        var sesion = new SessionDto { Id = Guid.NewGuid() };
        var sessions = PedidoSectorSqlTests_Crear<ISessionService>(m => { m["GetConnectionString"] = _ => Conexion!; m["GetActiveSession"] = _ => sesion; });
        var user = PedidoSectorSqlTests_Crear<IAppUserSessionService>(m => { m["get_IsAuthenticated"] = _ => true; m["IsAuthorizedForSession"] = _ => true; m["GetCurrentUserName"] = _ => "prueba"; });
        var permisos = PedidoSectorSqlTests_Crear<IPermissionService>(m => m["HasAccessAsync"] = _ => Task.FromResult(true));
        var servicio = new ProduccionPlanService(sessions, user, permisos, PedidoSectorSqlTests_Crear<IAppEventService>(_ => { }));
        var fecha = new DateTime(2026, 12, 24);
        var id = await servicio.GuardarEventoAsync(new ProduccionEvento { Nombre = "PRUEBA Mostrador", Desde = fecha, Hasta = fecha, RefDesde = new DateTime(2025, 12, 24), Porcentaje = 10 });
        try
        {
            var m = await servicio.GetMostradorAsync(new ProduccionMostradorFiltro { Fecha = fecha, IdEvento = id });
            salida.WriteLine($"{m.Evento} ref {m.Referencia:dd/MM/yyyy} filas {m.Filas.Count}");
            foreach (var f in m.Filas.Take(12))
                salida.WriteLine($"{f.Sector} | {f.Descripcion}: enc {f.Encargos:0.##} evento {f.BaseEvento:0.##} total {f.BaseTotalEvento:0.##} prom {f.BasePromedio:0.##} stock {f.Stock:0.##} tanda {f.Tanda:0.##} -> fabricar {ProduccionMostradorCalculo.Fabricar(f, MetodoMostrador.ObjetivoTotal, 100 + m.Porcentaje):0.##}");
            Assert.Equal(new DateTime(2025, 12, 24), m.Referencia);
            Assert.NotEmpty(m.Filas);
            // Lo vendido sin encargos nunca supera a lo vendido en total ese día.
            Assert.All(m.Filas, f => Assert.True(f.BaseEvento <= f.BaseTotalEvento + 0.001m, f.Descripcion));
            // Los encargos del 24/12 de prueba aparecen.
            Assert.Contains(m.Filas, f => f.Encargos > 0);
        }
        finally { await servicio.EliminarEventoAsync(id); }
    }

    private static T PedidoSectorSqlTests_Crear<T>(Action<Dictionary<string, Func<object?[], object?>>> config) where T : class
    {
        var d = System.Reflection.DispatchProxy.Create<T, PedidoSectorSqlTests.Doble>();
        config(((PedidoSectorSqlTests.Doble)(object)d).Metodos);
        return d;
    }
}
