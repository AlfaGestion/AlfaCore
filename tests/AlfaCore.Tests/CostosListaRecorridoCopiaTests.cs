using AlfaCore.Models;
using AlfaCore.Services;
using Dapper;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Xunit;
using Xunit.Abstractions;

namespace AlfaCore.Tests;

/// <summary>
/// Recorrido completo del servicio (importar → cruzar → aplicar → anular) contra una COPIA de una base con listas de proveedor.
/// Solo corre si ALFACORE_TEST_LISTAS_COPIA_CONN apunta a la copia. ESCRIBE en esa base: nunca apuntar a producción.
/// </summary>
public sealed class CostosListaRecorridoCopiaTests(ITestOutputHelper salida)
{
    private const string Archivo = @"\\10.8.0.10\c\Alfa Gestion\Doc_Procesar\LISTA DE PRECIOS ALE 25-09-2026_procesado.xls";

    [Fact]
    public async Task Importa_cruza_aplica_y_anula_una_lista_real()
    {
        var conn = Environment.GetEnvironmentVariable("ALFACORE_TEST_LISTAS_COPIA_CONN");
        if (string.IsNullOrWhiteSpace(conn) || !File.Exists(Archivo)) return;
        Assert.Contains("PRUEBA", conn, StringComparison.OrdinalIgnoreCase);

        var raiz = Path.Combine(Path.GetTempPath(), "costos_recorrido_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(raiz);
        var svc = new CostosService(new ConfigurationBuilder().Build(), new PlanCuentasAbmSqlTests.Sesion(conn), new Entorno(raiz), new PlanCuentasAbmSqlTests.Eventos());
        await using var cn = new SqlConnection(conn);
        await cn.OpenAsync();

        var perfil = (await svc.GetProfilesAsync()).Single(p => p.ProviderName.Trim() == "CASA ALE");
        Assert.False(string.IsNullOrWhiteSpace(perfil.Statement));

        // 1) Importar
        await using var fs = File.OpenRead(Archivo);
        var importado = await svc.ImportStructuredFileAsync(perfil.Id, Path.GetFileName(Archivo), fs, "PRUEBA-LISTAS");
        var lote = importado.Batch.Id;
        var detalle = (await svc.GetBatchDetailAsync(lote))!;
        var porTipo = detalle.Rows.GroupBy(r => r.Status + "/" + r.MatchType).OrderByDescending(g => g.Count()).Select(g => $"{g.Key}={g.Count()}");
        salida.WriteLine($"Lote {lote}: {detalle.Rows.Count} filas. {string.Join(", ", porTipo)}");
        var cruzadas = detalle.Rows.Where(r => r.Status == "MATCHEADO" && r.CostRead.HasValue && r.NewCost.HasValue).ToList();
        Assert.NotEmpty(cruzadas);

        // 2) Estado previo de una muestra
        var muestra = cruzadas.Take(40).ToList();
        var ids = muestra.Select(r => r.ArticleId).ToArray();
        var antes = (await cn.QueryAsync<(string Id, decimal Costo, decimal P1, decimal P4)>(
            "SELECT IDARTICULO, COSTO, PRECIO1, PRECIO4 FROM dbo.V_MA_ARTICULOS WHERE IDARTICULO IN @ids;", new { ids })).ToDictionary(x => x.Id);
        var listasAntes = await cn.ExecuteScalarAsync<decimal>("SELECT ISNULL(SUM(PRECIO4),0) FROM dbo.V_MA_PRECIOS WHERE TIPOLISTA='V' AND IDARTICULO IN @ids;", new { ids });

        // 3) Aplicar
        var res = await svc.ApplySelectedRowsAsync(lote, muestra.Select(r => r.RowNumber).ToList(), "PRUEBA-LISTAS");
        salida.WriteLine($"Aplicar: actualizadas={res.Updated} sin cambio={res.Same} errores={res.Errors} estado={res.Status}");
        Assert.Equal(0, res.Errors);
        Assert.True(res.Updated > 0);
        var nro = await cn.ExecuteScalarAsync<int>("SELECT Transmision FROM dbo.IA_Costos_Importacion_CAB WHERE ID=@lote;", new { lote });
        Assert.True(nro > 0);
        var reg = await cn.QuerySingleAsync<(int Recibidos, int Enviados, bool Anulado)>(
            "SELECT CONVERT(int,Registros_Recibidos), CONVERT(int,Registros_enviados), Anulado FROM dbo.MV_Transmisiones WHERE Tipo='P' AND Transmision=@nro;", new { nro });
        Assert.Equal(res.Updated, reg.Recibidos);
        Assert.Equal(muestra.Count, reg.Enviados);
        var fotos = await cn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.V_MV_PreciosSnapshot WHERE Transmision=@nro AND IdLista='';", new { nro });
        var novedades = await cn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.V_MV_PreciosProvHis WHERE Transmision=@nro;", new { nro });
        salida.WriteLine($"Transmisión {nro}: fotos={fotos} novedades={novedades}");
        Assert.Equal(res.Updated, fotos);

        var despues = (await cn.QueryAsync<(string Id, decimal Costo, decimal P1, decimal P4)>(
            "SELECT IDARTICULO, COSTO, PRECIO1, PRECIO4 FROM dbo.V_MA_ARTICULOS WHERE IDARTICULO IN @ids;", new { ids })).ToDictionary(x => x.Id);
        var cambiados = 0;
        foreach (var r in muestra)
        {
            var d = despues[r.ArticleId]; var a = antes[r.ArticleId];
            // El maestro tiene el precio de lista de la planilla (ya en unidad base) y su costo recalculado.
            Assert.True(Math.Abs(d.P1 - r.NewCost!.Value) <= 0.011m || d.P1 == a.P1, $"{r.ArticleId.Trim()}: PRECIO1 {d.P1} vs lista {r.NewCost}");
            if (d.Costo != a.Costo) cambiados++;
        }
        salida.WriteLine($"Artículos de la muestra con costo distinto: {cambiados} de {muestra.Count}. Ejemplo: {muestra[0].ArticleId.Trim()} precio1 {antes[muestra[0].ArticleId].P1} -> {despues[muestra[0].ArticleId].P1}; costo {antes[muestra[0].ArticleId].Costo} -> {despues[muestra[0].ArticleId].Costo}");

        // 4) Anular
        var undo = await svc.UndoLastApplyAsync(lote, "PRUEBA-LISTAS");
        salida.WriteLine($"Anular: restaurados={undo.Reverted} estado={undo.Status}");
        var vuelta = (await cn.QueryAsync<(string Id, decimal Costo, decimal P1, decimal P4)>(
            "SELECT IDARTICULO, COSTO, PRECIO1, PRECIO4 FROM dbo.V_MA_ARTICULOS WHERE IDARTICULO IN @ids;", new { ids })).ToDictionary(x => x.Id);
        foreach (var id in ids) Assert.Equal(antes[id], vuelta[id]);
        var listasVuelta = await cn.ExecuteScalarAsync<decimal>("SELECT ISNULL(SUM(PRECIO4),0) FROM dbo.V_MA_PRECIOS WHERE TIPOLISTA='V' AND IDARTICULO IN @ids;", new { ids });
        Assert.Equal(listasAntes, listasVuelta);
        Assert.True(await cn.ExecuteScalarAsync<bool>("SELECT Anulado FROM dbo.MV_Transmisiones WHERE Tipo='P' AND Transmision=@nro;", new { nro }));
        salida.WriteLine("Anulación: maestro y listas de venta vuelven exactos.");
    }

    private sealed class Entorno(string raiz) : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "Test";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = raiz;
        public string EnvironmentName { get; set; } = "Test";
        public string ContentRootPath { get; set; } = raiz;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
