using AlfaCore.Services;
using Dapper;
using Microsoft.Data.SqlClient;
using Xunit;
using Xunit.Abstractions;

namespace AlfaCore.Tests;

/// <summary>
/// Prueba contra una base real (ALFACORE_TEST_SQL, p. ej. LANUEVA_PRUEBAS). Siempre revierte: no deja nada grabado.
/// Sin la variable de entorno no hace nada.
/// </summary>
public sealed class StockComprobanteServiceSqlTests(ITestOutputHelper salida)
{
    private static string? Conexion => Environment.GetEnvironmentVariable("ALFACORE_TEST_SQL");

    [Fact]
    public async Task Registra_el_stock_de_una_venta_y_el_PE_de_insumos_y_revierte()
    {
        if (string.IsNullOrWhiteSpace(Conexion)) return;
        await using var cn = new SqlConnection(Conexion);
        await cn.OpenAsync();
        await using var tx = (SqlTransaction)await cn.BeginTransactionAsync();
        try
        {
            var fp = await cn.QueryFirstAsync<(string Tc, string Id)>(new CommandDefinition(
                "SELECT TOP 1 TC, IDCOMPROBANTE FROM dbo.V_MV_CPTE c WHERE TC='FP' AND ISNULL(ANULADA,0)=0 AND NOT EXISTS (SELECT 1 FROM dbo.V_MV_STOCK s WHERE s.TC=c.TC AND s.IDCOMPROBANTE=c.IDCOMPROBANTE) AND EXISTS (SELECT 1 FROM dbo.V_MV_CPTEINSUMOS i WHERE i.TC=c.TC AND i.IDCOMPROBANTE=c.IDCOMPROBANTE) ORDER BY FECHA DESC",
                transaction: tx));
            // Una línea con un artículo con fórmula (225 = pack de 224) para probar el PE.
            var lineas = await cn.ExecuteAsync(new CommandDefinition(
                "UPDATE TOP (1) dbo.V_MV_CPTEINSUMOS SET IDARTICULO = (SELECT TOP 1 IDARTICULO FROM dbo.V_MA_ARTICULOS WHERE LTRIM(RTRIM(IDARTICULO))='225'), CANTIDAD = 2 WHERE TC=@Tc AND IDCOMPROBANTE=@Id AND SECUENCIA=(SELECT MIN(SECUENCIA) FROM dbo.V_MV_CPTEINSUMOS WHERE TC=@Tc AND IDCOMPROBANTE=@Id)",
                new { fp.Tc, fp.Id }, tx));
            Assert.Equal(1, lineas);

            var resultado = await new StockComprobanteService().RegistrarAsync(cn, fp.Tc, fp.Id, null, default, tx, "FC", "000100000001B");
            salida.WriteLine($"{resultado}");
            Assert.True(resultado.Registrado, resultado.Motivo);
            Assert.True(resultado.Filas > 0);
            Assert.True(resultado.FilasInsumos > 0, "El pack 225 tiene fórmula: debía generar el PE.");
            Assert.NotEqual("", resultado.PeComprobante);

            var filas = (await cn.QueryAsync<(string Tc, string Id, int Sec, string Art, double Cant, string? Dep, string? Origen)>(new CommandDefinition(
                "SELECT TC, IDCOMPROBANTE, SECUENCIA, LTRIM(RTRIM(IDArticulo)), Cantidad, IdDeposito, IdComprobante_Origen FROM dbo.V_MV_STOCK WHERE (TC=@Tc AND IDCOMPROBANTE=@Id) OR (TC='PE' AND IDCOMPROBANTE=@Pe) ORDER BY TC, SECUENCIA",
                new { fp.Tc, fp.Id, Pe = resultado.PeComprobante }, tx))).ToList();
            foreach (var f in filas) salida.WriteLine($"{f.Tc} {f.Id} #{f.Sec} art={f.Art} cant={f.Cant} dep='{f.Dep}' origen={f.Origen}");
            Assert.All(filas.Where(f => f.Tc.Trim() == "FP"), f => Assert.True(f.Cant < 0));
            // El origen informado (NC / NCFP) queda en las filas del comprobante.
            Assert.All(filas.Where(f => f.Tc.Trim() == "FP"), f => Assert.Equal("000100000001B", f.Origen?.Trim()));
            Assert.All(filas.Where(f => f.Tc.Trim() == "PE"), f => { Assert.True(f.Cant < 0); Assert.Equal(fp.Id, f.Origen?.Trim()); });

            // Segunda vez: idempotente.
            var otra = await new StockComprobanteService().RegistrarAsync(cn, fp.Tc, fp.Id, null, default, tx);
            Assert.False(otra.Registrado);
        }
        finally
        {
            await tx.RollbackAsync();
        }
    }

    [Fact]
    public async Task Las_cargas_descargan_insumos_solo_con_la_clave_en_SI_y_una_sola_vez()
    {
        if (string.IsNullOrWhiteSpace(Conexion)) return;
        await using var cn = new SqlConnection(Conexion);
        await cn.OpenAsync();
        await using var tx = (SqlTransaction)await cn.BeginTransactionAsync();
        try
        {
            var fp = await cn.QueryFirstAsync<(string Tc, string Id)>(new CommandDefinition(
                "SELECT TOP 1 TC, IDCOMPROBANTE FROM dbo.V_MV_CPTE c WHERE TC='FP' AND ISNULL(ANULADA,0)=0 AND NOT EXISTS (SELECT 1 FROM dbo.V_MV_STOCK s WHERE s.TC=c.TC AND s.IDCOMPROBANTE=c.IDCOMPROBANTE) AND EXISTS (SELECT 1 FROM dbo.V_MV_CPTEINSUMOS i WHERE i.TC=c.TC AND i.IDCOMPROBANTE=c.IDCOMPROBANTE) ORDER BY FECHA DESC",
                transaction: tx));
            await cn.ExecuteAsync(new CommandDefinition(
                "UPDATE TOP (1) dbo.V_MV_CPTEINSUMOS SET IDARTICULO = (SELECT TOP 1 IDARTICULO FROM dbo.V_MA_ARTICULOS WHERE LTRIM(RTRIM(IDARTICULO))='225'), CANTIDAD = 2 WHERE TC=@Tc AND IDCOMPROBANTE=@Id AND SECUENCIA=(SELECT MIN(SECUENCIA) FROM dbo.V_MV_CPTEINSUMOS WHERE TC=@Tc AND IDCOMPROBANTE=@Id)",
                new { fp.Tc, fp.Id }, tx));
            var servicio = new StockComprobanteService();
            var primera = await servicio.RegistrarAsync(cn, fp.Tc, fp.Id, null, default, tx);
            Assert.True(primera.FilasInsumos > 0);

            // Como si la carga hubiera grabado solo las filas del comprobante: se quitan los PE y se pide el circuito de Carga.
            await cn.ExecuteAsync(new CommandDefinition("DELETE FROM dbo.V_MV_STOCK WHERE TC='PE' AND TC_Origen=@Tc AND IdComprobante_Origen=@Id", new { fp.Tc, fp.Id }, tx));
            await cn.ExecuteAsync(new CommandDefinition("DELETE FROM dbo.TA_CONFIGURACION WHERE CLAVE='STOCK_INSUMOS_CARGA_VENTAS'", transaction: tx));

            var sinClave = await servicio.RegistrarInsumosCargaAsync(cn, tx, StockComprobanteReglas.CircuitoVentas, fp.Tc, fp.Id);
            Assert.False(sinClave.Registrado);

            await cn.ExecuteAsync(new CommandDefinition("INSERT INTO dbo.TA_CONFIGURACION (GRUPO, CLAVE, VALOR) VALUES ('STOCK','STOCK_INSUMOS_CARGA_VENTAS','SI')", transaction: tx));
            var conClave = await servicio.RegistrarInsumosCargaAsync(cn, tx, StockComprobanteReglas.CircuitoVentas, fp.Tc, fp.Id);
            salida.WriteLine($"{conClave}");
            Assert.True(conClave.Registrado);
            Assert.Equal(primera.FilasInsumos, conClave.FilasInsumos);

            var otra = await servicio.RegistrarInsumosCargaAsync(cn, tx, StockComprobanteReglas.CircuitoVentas, fp.Tc, fp.Id);
            Assert.False(otra.Registrado);
        }
        finally
        {
            await tx.RollbackAsync();
        }
    }

    [Fact]
    public async Task Un_combo_de_un_rubro_configurado_descarga_sus_componentes_y_no_deja_stock_propio()
    {
        if (string.IsNullOrWhiteSpace(Conexion)) return;
        await using var cn = new SqlConnection(Conexion);
        await cn.OpenAsync();
        await using var tx = (SqlTransaction)await cn.BeginTransactionAsync();
        try
        {
            var fp = await cn.QueryFirstAsync<(string Tc, string Id)>(new CommandDefinition(
                "SELECT TOP 1 TC, IDCOMPROBANTE FROM dbo.V_MV_CPTE c WHERE TC='FP' AND ISNULL(ANULADA,0)=0 AND NOT EXISTS (SELECT 1 FROM dbo.V_MV_STOCK s WHERE s.TC=c.TC AND s.IDCOMPROBANTE=c.IDCOMPROBANTE) AND EXISTS (SELECT 1 FROM dbo.V_MV_CPTEINSUMOS i WHERE i.TC=c.TC AND i.IDCOMPROBANTE=c.IDCOMPROBANTE) ORDER BY FECHA DESC",
                transaction: tx));
            // 225 hace de combo (tiene fórmula): su rubro pasa a ser el de los combos.
            await cn.ExecuteAsync(new CommandDefinition(
                "UPDATE TOP (1) dbo.V_MV_CPTEINSUMOS SET IDARTICULO = (SELECT TOP 1 IDARTICULO FROM dbo.V_MA_ARTICULOS WHERE LTRIM(RTRIM(IDARTICULO))='225'), CANTIDAD = 2 WHERE TC=@Tc AND IDCOMPROBANTE=@Id AND SECUENCIA=(SELECT MIN(SECUENCIA) FROM dbo.V_MV_CPTEINSUMOS WHERE TC=@Tc AND IDCOMPROBANTE=@Id)",
                new { fp.Tc, fp.Id }, tx));
            var rubro = await cn.ExecuteScalarAsync<string>(new CommandDefinition("SELECT LTRIM(RTRIM(IDRUBRO)) FROM dbo.V_MA_ARTICULOS WHERE LTRIM(RTRIM(IDARTICULO))='225'", transaction: tx));
            await cn.ExecuteAsync(new CommandDefinition("DELETE FROM dbo.TA_CONFIGURACION WHERE CLAVE=@K", new { K = StockComprobanteReglas.ClaveCombosRubros }, tx));
            await cn.ExecuteAsync(new CommandDefinition("INSERT INTO dbo.TA_CONFIGURACION (GRUPO, CLAVE, VALOR) VALUES ('STOCK', @K, @V)", new { K = StockComprobanteReglas.ClaveCombosRubros, V = rubro }, tx));

            var resultado = await new StockComprobanteService().RegistrarAsync(cn, fp.Tc, fp.Id, null, default, tx);
            salida.WriteLine($"{resultado}");
            Assert.True(resultado.FilasInsumos > 0, "El combo debía descargar sus componentes en el PE.");

            var propias = await cn.ExecuteScalarAsync<int>(new CommandDefinition(
                "SELECT COUNT(*) FROM dbo.V_MV_STOCK WHERE TC=@Tc AND IDCOMPROBANTE=@Id AND LTRIM(RTRIM(IDArticulo))='225'", new { fp.Tc, fp.Id }, tx));
            Assert.Equal(0, propias);
            var componentes = await cn.ExecuteScalarAsync<int>(new CommandDefinition(
                "SELECT COUNT(*) FROM dbo.V_MV_STOCK WHERE TC='PE' AND IDCOMPROBANTE=@Pe AND LTRIM(RTRIM(ControladoPor))='225'", new { Pe = resultado.PeComprobante }, tx));
            Assert.True(componentes > 0);
        }
        finally
        {
            await tx.RollbackAsync();
        }
    }
}
