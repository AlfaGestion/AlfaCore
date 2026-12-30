using AlfaCore.Services;
using Dapper;
using Microsoft.Data.SqlClient;
using Xunit;
using Xunit.Abstractions;

namespace AlfaCore.Tests;

/// <summary>
/// Prueba contra una base real con precios de proveedor (FERNANDEZF2). Solo corre si ALFACORE_TEST_LISTAS_CONN trae la cadena de
/// conexión; TODO se hace dentro de una transacción que siempre termina en ROLLBACK: no deja nada grabado.
/// </summary>
public sealed class CostosListaAplicadorSqlTests(ITestOutputHelper salida)
{
    private static string? Conexion => Environment.GetEnvironmentVariable("ALFACORE_TEST_LISTAS_CONN");

    [Fact]
    public async Task Reaplicar_el_precio_actual_no_cambia_el_costo_y_aplicar_mas_10_se_puede_anular()
    {
        if (string.IsNullOrWhiteSpace(Conexion)) return;
        await using var cn = new SqlConnection(Conexion);
        await cn.OpenAsync();
        await using var tx = (SqlTransaction)await cn.BeginTransactionAsync();
        try
        {
            var cfg = await CostosListaAplicador.LeerConfiguracionAsync(cn, tx, default);
            salida.WriteLine($"Config: retail={cfg.Retail} mkup={cfg.RespetaMargen} claseProv={cfg.ClaseProveedor} claseVenta={cfg.ClaseVenta} iva={cfg.IvaGeneral}");
            var ids = (await cn.QueryAsync<string>(new CommandDefinition(
                "SELECT TOP (400) IDARTICULO FROM dbo.V_MA_ARTICULOS WHERE LTRIM(RTRIM(CUENTAPROVEEDOR)) IN ('211010127','211010454','211010001') AND PRECIO1 > 0 ORDER BY IDARTICULO;",
                transaction: tx))).ToList();
            Assert.NotEmpty(ids);

            // 1) Reaplicar el PRECIO de lista que ya tiene cada artículo: el costo no debe moverse (salvo datos viejos del maestro).
            var sinCambio = 0; var conCambio = new List<string>();
            foreach (var id in ids)
            {
                var a = await CostosListaAplicador.LeerArticuloAsync(cn, tx, id, false, default);
                var r = await CostosListaAplicador.AplicarAsync(cn, tx, cfg, a!, a!.Precio(cfg.ClaseProveedor), 999999, "TEST", DateTime.Today, default);
                if (r.Cambio) conCambio.Add($"{id.Trim()}: costo {r.CostoAnterior} -> {r.CostoNuevo}"); else sinCambio++;
            }
            salida.WriteLine($"Reaplicar precio actual: {sinCambio} sin cambio, {conCambio.Count} con cambio de {ids.Count}");
            foreach (var l in conCambio.Take(8)) salida.WriteLine("  " + l);
            Assert.True(conCambio.Count <= ids.Count * 0.03, "El cálculo no reproduce el costo del maestro.");

            // 2) +10 %: cambia costo, queda foto y se puede restaurar exacto.
            var probar = ids.Take(5).ToList();
            var antes = new Dictionary<string, (decimal Costo, decimal P1)>();
            foreach (var id in probar)
            {
                var a = (await CostosListaAplicador.LeerArticuloAsync(cn, tx, id, false, default))!;
                antes[id] = (a.Costo, a.Precio1);
                var r = await CostosListaAplicador.AplicarAsync(cn, tx, cfg, a, a.Precio(cfg.ClaseProveedor) * 1.10m, 999998, "TEST", DateTime.Today, default);
                var despues = (await CostosListaAplicador.LeerArticuloAsync(cn, tx, id, false, default))!;
                salida.WriteLine($"{id.Trim()}: precio1 {a.Precio1} -> {despues.Precio1}; costo {a.Costo} -> {despues.Costo}; listas venta actualizadas {r.ListasVentaActualizadas}");
                Assert.True(r.Cambio);
                Assert.True(despues.Costo > a.Costo);
            }
            var fotos = await cn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM dbo.V_MV_PreciosSnapshot WHERE Transmision = 999998 AND IdLista = '';", transaction: tx));
            Assert.Equal(probar.Count, fotos);
            var restaurados = await CostosListaAplicador.RestaurarDesdeFotoAsync(cn, tx, 999998, default);
            Assert.Equal(probar.Count, restaurados.Count);
            foreach (var id in probar)
            {
                var a = (await CostosListaAplicador.LeerArticuloAsync(cn, tx, id, false, default))!;
                Assert.Equal(antes[id].Costo, a.Costo);
                Assert.Equal(antes[id].P1, a.Precio1);
            }
            salida.WriteLine("Anulación desde la foto: vuelve exacto.");
        }
        finally
        {
            await tx.RollbackAsync();
        }
    }

    [Fact]
    public async Task Lee_una_lista_xls_real_con_su_sentencia_y_cruza_por_codigo()
    {
        const string archivo = @"\\10.8.0.10\c\Alfa Gestion\Doc_Procesar\LISTA DE PRECIOS ALE 25-09-2026_procesado.xls";
        if (string.IsNullOrWhiteSpace(Conexion) || !File.Exists(archivo)) return;
        await using var cn = new SqlConnection(Conexion);
        await cn.OpenAsync();
        var sentencia = await cn.ExecuteScalarAsync<string>("SELECT CONVERT(nvarchar(max), Sentencia) FROM dbo.V_Ta_InterODBC WHERE LTRIM(RTRIM(Proveedor)) = 'CASA ALE';");
        var mapeo = ListaSentencia.Parsear(sentencia);
        Assert.NotNull(mapeo);
        var matriz = ListaArchivo.LeerMatriz(archivo, mapeo!.Hoja);
        var filas = ListaSentencia.Extraer(mapeo, matriz);
        salida.WriteLine($"Hoja '{mapeo.Hoja}': {matriz.Count} filas leídas, {filas.Count} con precio. Ejemplo: {filas.FirstOrDefault()?.CodigoProveedor} | {filas.FirstOrDefault()?.Descripcion} | {filas.FirstOrDefault()?.Precio}");
        Assert.True(filas.Count > 100);

        static string Norm(string? s) => s is null ? "" : decimal.TryParse(s.Trim(), out var n) && n == Math.Truncate(n) ? ((long)n).ToString() : new string(s.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        var arts = (await cn.QueryAsync<string>("SELECT CODIGOARTPROVEEDOR FROM dbo.V_MA_ARTICULOS WHERE LTRIM(RTRIM(CUENTAPROVEEDOR)) = '211010127';")).Select(Norm).ToHashSet();
        var cruzan = filas.Count(f => arts.Contains(Norm(f.CodigoProveedor)));
        salida.WriteLine($"Artículos del proveedor en la base: {arts.Count}. Filas de la lista que cruzan por código: {cruzan} de {filas.Count}");
        Assert.True(cruzan > 0);
    }
}
