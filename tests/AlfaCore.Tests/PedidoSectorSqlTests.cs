using System.Reflection;
using AlfaCore.Models;
using AlfaCore.Services;
using Dapper;
using Microsoft.Data.SqlClient;
using Xunit;
using Xunit.Abstractions;

namespace AlfaCore.Tests;

/// <summary>
/// Recorre comandas y cierre por sector contra una base de pruebas (ALFACORE_TEST_SQL con «PRUEBA» en el nombre de la base) y los
/// pedidos 9998… de PEDIDOS_PRUEBA_24_12.sql. Graba por conexiones propias del servicio, así que al final borra sus cierres y
/// el historial de estados de esos pedidos. Sin la variable (o con otra base) no hace nada.
/// </summary>
public sealed class PedidoSectorSqlTests(ITestOutputHelper salida)
{
    private static string? Conexion => Environment.GetEnvironmentVariable("ALFACORE_TEST_SQL");

    /// <summary>Doble genérico: devuelve valores por defecto salvo los métodos indicados.</summary>
    public class Doble : DispatchProxy
    {
        public Dictionary<string, Func<object?[], object?>> Metodos { get; } = new();
        protected override object? Invoke(MethodInfo? m, object?[]? args)
        {
            if (m is null) return null;
            if (Metodos.TryGetValue(m.Name, out var f)) return f(args ?? []);
            var t = m.ReturnType;
            if (t == typeof(Task)) return Task.CompletedTask;
            if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(Task<>))
            {
                var r = t.GetGenericArguments()[0];
                return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(r).Invoke(null, [r.IsValueType ? Activator.CreateInstance(r) : null]);
            }
            return t.IsValueType && t != typeof(void) ? Activator.CreateInstance(t) : null;
        }
    }

    private static T Crear<T>(Action<Dictionary<string, Func<object?[], object?>>> config) where T : class
    {
        var d = DispatchProxy.Create<T, Doble>();
        config(((Doble)(object)d).Metodos);
        return d;
    }

    [Fact]
    public async Task Comandas_cierre_reunion_y_reabrir_de_los_pedidos_de_prueba()
    {
        if (string.IsNullOrWhiteSpace(Conexion) || !Conexion.Contains("PRUEBA", StringComparison.OrdinalIgnoreCase)) return;
        var sesion = new SessionDto { Id = Guid.NewGuid() };
        var sessions = Crear<ISessionService>(m => { m["GetConnectionString"] = _ => Conexion!; m["GetActiveSession"] = _ => sesion; });
        var user = Crear<IAppUserSessionService>(m =>
        {
            m["get_IsAuthenticated"] = _ => true; m["IsAuthorizedForSession"] = _ => true; m["GetCurrentUserName"] = _ => "prueba";
        });
        var permisos = Crear<IPermissionService>(m => m["HasAccessAsync"] = _ => Task.FromResult(true));
        var eventos = Crear<IAppEventService>(_ => { });
        var aviso = Crear<IPedidoListoAvisoService>(_ => { });
        var tablero = new PedidosTableroService(sessions, user, permisos, eventos, aviso);
        var servicio = new PedidoSectorService(sessions, user, permisos, eventos, tablero);

        await using var cn = new SqlConnection(Conexion);
        await cn.OpenAsync();
        try
        {
            var pedidos = await servicio.ListarAsync(new DateTime(2026, 12, 24));
            foreach (var p in pedidos.Where(x => x.IdComprobante.StartsWith("9998")))
                salida.WriteLine($"{p.IdComprobante} {p.FechaEntrega:HH:mm} {p.Turno} {p.Cliente}: {string.Join(", ", p.Partes.Select(x => $"{x.Sector}({x.Lineas.Count})"))}");
            var demo = pedidos.Where(x => x.IdComprobante.StartsWith("9998")).ToList();
            Assert.Equal(10, demo.Count);
            Assert.Equal(6, demo.Count(x => x.Turno == "Mañana"));
            Assert.Equal(4, demo.Count(x => x.Turno == "Tarde"));

            // El pedido 101 (box + chips + saladitos) tiene que repartirse entre Armado de boxes y Confitería.
            var p101 = demo.Single(x => x.IdComprobante == "999800000101X");
            Assert.Contains(p101.Partes, x => x.Sector == "Armado de boxes");
            Assert.Contains(p101.Partes, x => x.Sector == "Confiteria");

            // Buscar por últimos dígitos y por QR.
            var porNumero = await servicio.BuscarAsync("000101X");
            Assert.Equal("999800000101X", porNumero.Pedido?.IdComprobante);
            var porQr = await servicio.BuscarAsync(PedidoSectorCalculo.TextoQr("999800000101X", "Confiteria"));
            Assert.Equal("Confiteria", porQr.Sector);

            // Datos inválidos no graban.
            await Assert.ThrowsAsync<CargaComprobantesReglaException>(() => servicio.CerrarAsync("999800000101X", "Confiteria", 0, "H1", "Ana"));

            // El box del 101 espera lo que le preparan otros sectores: se envía y se recibe todo antes de poder cerrarlo.
            var claves101 = p101.Internos.Select(x => new PedidoInternoClave(x.IdComprobante, x.Origen, x.Destino, x.Articulo)).ToList();
            Assert.NotEmpty(claves101);
            await Assert.ThrowsAsync<CargaComprobantesReglaException>(() => servicio.CerrarAsync("999800000101X", "Armado de boxes", 1, "B1", "Ana"));
            await servicio.AvanzarInternosAsync(claves101, PedidoInternoAccion.Enviar);
            await servicio.AvanzarInternosAsync(claves101, PedidoInternoAccion.Recibir);

            // Cierra el primer sector: el pedido pasa a En producción; al cerrar el segundo, a Listo.
            foreach (var parte in p101.Partes)
                await servicio.CerrarAsync("999800000101X", parte.Sector, 2, "Heladera H1", "Ana");
            var tras = (await servicio.BuscarAsync("999800000101X")).Pedido!;
            Assert.True(tras.TodosTerminados);
            Assert.Equal(PedidoEstado.Listo, tras.EstadoGuardado);

            await servicio.ReunirAsync("999800000101X", "Confiteria");
            await Assert.ThrowsAsync<CargaComprobantesReglaException>(() => servicio.ReabrirAsync("999800000101X", "Confiteria"));
            await servicio.ReabrirAsync("999800000101X", "Armado de boxes");
            var reabierto = (await servicio.BuscarAsync("999800000101X")).Pedido!;
            Assert.False(reabierto.TodosTerminados);
            Assert.Equal(PedidoEstado.EnProduccion, reabierto.EstadoGuardado);
            Assert.True(reabierto.Partes.Single(x => x.Sector == "Confiteria").Reunido);

            // Pedidos internos: el tostado (106) y el box (101) le piden a otros sectores.
            var rutas = await servicio.ListarInternosAsync(new DateTime(2026, 12, 24));
            foreach (var r in rutas) salida.WriteLine($"Ruta {r.Origen} -> {r.Destino}: {string.Join(", ", r.Lineas.Select(x => $"{x.IdComprobante[^4..]} {x.Cantidad:0.##} {x.Descripcion.Trim()}"))}");
            var triplesACafeteria = rutas.Single(r => r.Origen == "Sandwicheria" && r.Destino == "Cafeteria");
            Assert.Equal(20m, triplesACafeteria.Lineas.Single(x => x.IdComprobante == "999800000106X").Cantidad);    // 5 tostados x 4 triples
            Assert.Equal(32m, triplesACafeteria.Lineas.Single(x => x.IdComprobante == "999800000108X").Cantidad);    // 8 tostados x 4 triples
            Assert.Contains(rutas, r => r.Destino == "Armado de boxes");
            var clave106 = new PedidoInternoClave("999800000106X", "Sandwicheria", "Cafeteria", triplesACafeteria.Lineas.First(x => x.IdComprobante == "999800000106X").Articulo);
            await Assert.ThrowsAsync<CargaComprobantesReglaException>(() => servicio.AvanzarInternosAsync([clave106], PedidoInternoAccion.Recibir));   // no se puede recibir lo no enviado
            // Cafetería no puede cerrar el pedido 106 mientras no reciba los triples.
            var bloqueo = await Assert.ThrowsAsync<CargaComprobantesReglaException>(() => servicio.CerrarAsync("999800000106X", "Cafeteria", 1, "C1", "Ana"));
            Assert.Contains("Falta recibir", bloqueo.Message);
            Assert.Equal(1, await servicio.AvanzarInternosAsync([clave106], PedidoInternoAccion.Enviar));
            Assert.Equal(0, await servicio.AvanzarInternosAsync([clave106], PedidoInternoAccion.Enviar));          // idempotente
            await Assert.ThrowsAsync<CargaComprobantesReglaException>(() => servicio.CerrarAsync("999800000106X", "Cafeteria", 1, "C1", "Ana"));  // enviado pero no recibido
            Assert.Equal(1, await servicio.AvanzarInternosAsync([clave106], PedidoInternoAccion.Recibir));
            await servicio.CerrarAsync("999800000106X", "Cafeteria", 1, "C1", "Ana");
            Assert.Equal(PedidoInternoEstado.Recibido, (await servicio.BuscarAsync("999800000106X")).Pedido!.Internos.Single().Estado);

            // Comanda y hoja F9 se arman sin error y llevan el QR.
            var html = PedidoComandaHtml.Documento([PedidoComandaHtml.Comanda(p101, p101.Partes[0], "Demo"), PedidoComandaHtml.ReunionBultos(reabierto, "Demo")]);
            Assert.Contains("data:image/svg+xml;base64,", html);
            Assert.Contains("999800000101X", html);
        }
        finally
        {
            await cn.ExecuteAsync("DELETE FROM dbo.PROD_PEDIDO_SECTOR WHERE IdComprobante LIKE N'9998%'; DELETE FROM dbo.PROD_PEDIDO_ESTADO WHERE IdComprobante LIKE N'9998%'; DELETE FROM dbo.PROD_PEDIDO_INTERNO WHERE IdComprobante LIKE N'9998%';");
        }
    }
}
