using System.Diagnostics;
using System.Reflection;
using System.Text;
using AlfaCore.Models;
using AlfaCore.Services;
using AlfaCore.Services.ConsultasIa;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Xunit;
using Xunit.Abstractions;

namespace AlfaCore.Tests;

/// <summary>
/// Carga masiva de artículos con Alfi contra una base de PRUEBAS (opt-in, mismas variables que
/// <see cref="AsistenteIaPlanillaIntegracionTests"/>). Prepara, graba, mide y al final borra lo que creó (códigos QAM*).
/// </summary>
public sealed class AsistenteIaCargaMasivaTests(ITestOutputHelper output)
{
    private static T Proxy<T>(Func<MethodInfo, object?[]?, object?>? handler = null) where T : class
    {
        var proxy = DispatchProxy.Create<T, CargaComprobantesUiTests.EventOnlyProxy>();
        ((CargaComprobantesUiTests.EventOnlyProxy)(object)proxy).Handler = handler;
        return proxy;
    }

    private static object? Vacio(MethodInfo m) =>
        m.ReturnType == typeof(Task) ? Task.CompletedTask
        : m.ReturnType == typeof(Task<string>) ? Task.FromResult("PRUEBA")
        : m.ReturnType.IsGenericType && m.ReturnType.GetGenericTypeDefinition() == typeof(Task<>)
            ? typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(m.ReturnType.GetGenericArguments()[0])
                .Invoke(null, [m.ReturnType.GetGenericArguments()[0].IsValueType ? Activator.CreateInstance(m.ReturnType.GetGenericArguments()[0]) : null])
        : null;

    private const string Columnas = """{"columna_codigo":"Codigo","columna_descripcion":"Producto","columna_codigo_barra":"EAN","columna_rubro":"Rubro","columna_unidad":"","columna_costo":"Costo","columna_precio":"Precio","rubro_para_todos":""}""";

    [Theory]
    [InlineData(150)]
    [InlineData(1200)]
    public async Task PlanillaGrande_CargaTodoYSePuedeDeshacer(int filas)
    {
        var cs = Environment.GetEnvironmentVariable("ALFACORE_TEST_ASISTENTE_SQL");
        if (Environment.GetEnvironmentVariable("ALFACORE_TEST_ASISTENTE") != "1" || string.IsNullOrWhiteSpace(cs)) return;
        if (Environment.GetEnvironmentVariable("ALFACORE_TEST_ASISTENTE_GRABAR") != "1") return;

        var sesiones = Proxy<ISessionService>((m, _) => m.Name == "GetConnectionString" ? cs : Vacio(m));
        var articulos = new ArticulosService(new ConfigurationBuilder().Build(), sesiones, Proxy<IAppEventService>((m, a) =>
            {
                if (m.Name == "LogErrorAsync") output.WriteLine("ERROR registrado: " + a!.OfType<Exception>().FirstOrDefault()?.Message);
                return Vacio(m);
            }),
            Proxy<IArticuloImagenFtpService>((m, _) => Vacio(m)), Proxy<ICentralBasesService>((m, _) => Vacio(m)));
        var menu = Proxy<IMenuService>((m, _) => m.Name == nameof(IMenuService.GetNodeByRouteAsync)
            ? Task.FromResult<ShellMenuNodeDto?>(new ShellMenuNodeDto()) : Vacio(m));
        var tareas = new ConsultasIaTareasService(menu, articulos, sesiones);

        // Como viene de un cliente: la mitad sin código, dos variantes con el mismo nombre y distinto código, y un rubro con nombre largo.
        var marca = $"QAM{DateTime.Now:HHmmss}{filas}";
        var sb = new StringBuilder("Codigo;Producto;EAN;Rubro;Costo;Precio\n");
        for (var i = 1; i <= filas; i++)
        {
            var nombre = i is 10 or 12 ? $"{marca} remera lisa" : $"{marca} articulo {i}";
            var rubro = i == 20 ? $"{marca} rubro con un nombre bastante mas largo de lo que entra en la tabla de rubros" : $"{marca} R{i % 3}";
            sb.Append($"{(i % 2 == 0 ? $"{marca}{i:0000}" : "")};{nombre};;{rubro};{100 + i};{200 + i * 2},50\n");
        }
        var planilla = ConsultasIaPlanilla.Leer("masiva.csv", Encoding.UTF8.GetBytes(sb.ToString()));
        output.WriteLine($"Filas leidas: {planilla.Filas.Count} de {filas}");

        await using var cn = new SqlConnection(cs);
        await cn.OpenAsync();
        Assert.Equal("AW_112012800", await cn.ExecuteScalarAsync<string>("SELECT DB_NAME()"));
        try
        {
            var sw = Stopwatch.StartNew();
            var (paraModelo, llamada) = await tareas.PrepararAltaDesdePlanillaAsync(planilla, Columnas, veCostos: true);
            output.WriteLine($"Preparar: {sw.ElapsedMilliseconds} ms. {paraModelo[..Math.Min(300, paraModelo.Length)]}");
            foreach (var a in llamada.Advertencias) output.WriteLine("Aviso: " + a);
            Assert.Null(llamada.Error);
            sw.Restart();
            string resultado;
            var avances = 0;
            try { resultado = await tareas.EjecutarAsync(llamada.Tarea!, default, (_, _) => avances++); }
            catch (Exception ex) { resultado = ex.GetType().Name + ": " + ex.Message; }
            output.WriteLine($"Grabar: {sw.ElapsedMilliseconds} ms. {resultado}");
            var grabados = await cn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.V_MA_ARTICULOS WHERE DESCRIPCION LIKE @m", new { m = marca + "%" });
            output.WriteLine($"Grabados en la base: {grabados}");
            Assert.Equal(filas, grabados);
            Assert.True(avances > filas / 20);

            sw.Restart();
            var deshecho = await tareas.DeshacerAsync(llamada.Tarea!);
            output.WriteLine($"Deshacer: {deshecho} {sw.ElapsedMilliseconds} ms.");
            // La base de pruebas tiene compras y precios viejos de artículos que ya no están: si el alta reusó uno de esos códigos
            // numéricos, no se borra (ante la duda) y se avisa. Los códigos propios de esta corrida se tienen que ir todos.
            var quedan = (await cn.QueryAsync<string>("SELECT LTRIM(RTRIM(IDARTICULO)) FROM dbo.V_MA_ARTICULOS WHERE DESCRIPCION LIKE @m", new { m = marca + "%" })).ToList();
            Assert.DoesNotContain(quedan, c => c.StartsWith("QAM", StringComparison.Ordinal));
            Assert.True(quedan.Count <= filas / 20, $"Quedaron {quedan.Count}");
            if (quedan.Count == 0)
                Assert.Equal(0, await cn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.V_TA_RUBROS WHERE Descripcion LIKE @m", new { m = marca + "%" }));
            else
                Assert.Contains($"{quedan.Count} quedaron", deshecho);
        }
        finally
        {
            // Solo lo creado por esta corrida (la marca lleva la hora).
            await cn.ExecuteAsync("""
                DECLARE @c TABLE (Id nvarchar(25));
                INSERT INTO @c SELECT IDARTICULO FROM dbo.V_MA_ARTICULOS WHERE DESCRIPCION LIKE @m;
                DELETE e FROM dbo.S_TA_EQUIV e JOIN @c c ON c.Id = e.IDARTICULO;
                DELETE p FROM dbo.V_MA_PRECIOS p JOIN @c c ON c.Id = p.IDARTICULO;
                DELETE b FROM dbo.V_MA_PRECIOS_BORRADOR b JOIN @c c ON c.Id = b.IDARTICULO;
                DELETE a FROM dbo.V_MA_ARTICULOS a JOIN @c c ON c.Id = a.IDARTICULO;
                DELETE FROM dbo.V_TA_RUBROS WHERE Descripcion LIKE @m;
                """, new { m = marca + "%" }, commandTimeout: 300);
        }
    }
}
