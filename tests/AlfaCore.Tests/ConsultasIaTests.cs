using System.Text.Json;
using AlfaCore.Compartido;
using AlfaCore.Dir.Tools;
using AlfaCore.Models;
using AlfaCore.Services.ConsultasIa;
using Microsoft.Data.SqlClient;
using Xunit;

namespace AlfaCore.Tests;

public sealed class ConsultasIaTests
{
    [Fact]
    public void ElCatalogoSoloOfreceHerramientasDeNegocio()
    {
        var nombres = ConsultasIaHerramientas.Definiciones.Select(d => d.Nombre).ToList();
        Assert.Contains("ventas_resumen", nombres);
        Assert.Contains("ficha_cliente", nombres);
        Assert.Contains("compras_resumen", nombres);
        Assert.DoesNotContain("consultar_sql", nombres);
        Assert.DoesNotContain("describir_esquema", nombres);
        Assert.DoesNotContain(nombres, n => n.Contains("soporte") || n.Contains("ticket") || n.Contains("conversacion")
            || n.Contains("encuesta") || n.Contains("partes_horas"));
        Assert.Equal(nombres.Count, nombres.Distinct().Count());

        var herramientas = ConsultasIaHerramientas.ParaOpenAi();
        Assert.Equal(nombres.Count, herramientas.Count);
        Assert.All(herramientas, h => Assert.Equal("function", h!["type"]!.GetValue<string>()));
    }

    [Fact]
    public void QuitarCostosSacaColumnasTotalesAvisosYCriterio()
    {
        var r = new ToolResponse
        {
            Herramienta = "ranking_articulos",
            Criterio = "Importes netos sin IVA. La ganancia es venta menos costo. Las NC restan.",
            Totales = new() { ["Importe"] = 100m, ["Ganancia"] = 30m, ["MargenPct"] = 30m },
            Filas = [new() { ["Articulo"] = "A", ["Importe"] = 100m, ["Costo"] = 70m, ["Ganancia"] = 30m }]
        };
        r.Advertencias.Add("Hay ventas sin costo registrado.");
        r.Advertencias.Add("Hay comprobantes anulados.");

        ConsultasIaHerramientas.QuitarCostos(r);

        Assert.Equal(["Articulo", "Importe"], r.Filas[0].Keys);
        Assert.Equal(["Importe"], r.Totales!.Keys);
        Assert.Equal(["Hay comprobantes anulados."], r.Advertencias);
        Assert.Equal("Importes netos sin IVA. Las NC restan.", r.Criterio);
    }

    [Theory]
    [InlineData("""{"criterio":"ganancia"}""", true)]
    [InlineData("""{}""", false)]
    public void SinPermisoDeCostosElRankingVaPorFacturacion(string args, bool conAviso)
    {
        var (ajustados, aviso) = ConsultasIaHerramientas.AjustarArgumentos("ranking_articulos", JsonDocument.Parse(args).RootElement, veCostos: false);
        Assert.Equal("facturacion", ajustados.GetProperty("criterio").GetString());
        Assert.Equal(conAviso, aviso is not null);

        var (sinCambio, sinAviso) = ConsultasIaHerramientas.AjustarArgumentos("ranking_articulos", JsonDocument.Parse(args).RootElement, veCostos: true);
        Assert.Equal(args, sinCambio.GetRawText());
        Assert.Null(sinAviso);
    }

    [Fact]
    public void LasFrecuentesCorrenLasFechasRelativas()
    {
        var noviembre = new DateTime(2026, 11, 18);
        var args = """{"desde":"2026-11-01","hasta":"2026-11-18","anterior_desde":"2026-10-01","anterior_hasta":"2026-10-31","otra":"2026-05-07","texto":"hola"}""";

        var guardado = ConsultasIaHerramientas.Relativizar(args, noviembre);
        using (var g = JsonDocument.Parse(guardado))
        {
            Assert.Equal("{inicio_mes}", g.RootElement.GetProperty("desde").GetString());
            Assert.Equal("{hoy}", g.RootElement.GetProperty("hasta").GetString());
            Assert.Equal("{inicio_mes_anterior}", g.RootElement.GetProperty("anterior_desde").GetString());
            Assert.Equal("{fin_mes_anterior}", g.RootElement.GetProperty("anterior_hasta").GetString());
            Assert.Equal("2026-05-07", g.RootElement.GetProperty("otra").GetString());
            Assert.Equal("hola", g.RootElement.GetProperty("texto").GetString());
        }

        using var r = JsonDocument.Parse(ConsultasIaHerramientas.Resolver(guardado, new DateTime(2026, 12, 3)));
        Assert.Equal("2026-12-01", r.RootElement.GetProperty("desde").GetString());
        Assert.Equal("2026-12-03", r.RootElement.GetProperty("hasta").GetString());
        Assert.Equal("2026-11-01", r.RootElement.GetProperty("anterior_desde").GetString());
        Assert.Equal("2026-11-30", r.RootElement.GetProperty("anterior_hasta").GetString());
        Assert.Equal("2026-05-07", r.RootElement.GetProperty("otra").GetString());
    }

    [Fact]
    public void LaFrecuenteGuardaLasConsultasSinLasBusquedasNiLosErrores()
    {
        var llamadas = new List<ConsultasIaLlamadaDto>
        {
            new() { Herramienta = "buscar_clientes", ArgumentosJson = """{"texto":"perez"}""" },
            new() { Herramienta = "ficha_cliente", ArgumentosJson = """{"cliente":"12"}""" },
            new() { Herramienta = "ventas_resumen", ArgumentosJson = """{"desde":"2026-11-01"}""", Error = "fallo" },
            new() { Herramienta = "consultar_sql", ArgumentosJson = "{}" }
        };
        var g = ConsultasIaService.LlamadasParaFrecuente(llamadas, new DateTime(2026, 11, 18));
        Assert.Equal(["ficha_cliente"], g.Select(x => x.Herramienta));
    }

    [Fact]
    public void CreditosSegunPrecioDelModelo()
    {
        // 1.000.000 de entrada (200.000 cacheados) a 2 / 0,5 USD y 100.000 de salida a 8 USD por millón; 0,001 USD por crédito.
        var c = ConsultasIaService.CalcularCreditos(1_000_000, 200_000, 100_000, 2m, 0.5m, 8m, 0.001m);
        Assert.Equal(2500m, c); // (1,6 + 0,1 + 0,8) USD
        Assert.Null(ConsultasIaService.CalcularCreditos(10, 0, 10, 0m, 0m, 0m, 0.001m));
    }

    [Fact]
    public void ElModeloDeLaBaseGanaAlDelCliente()
    {
        Assert.Equal("gpt-6.1-terra", ConsultasIaConfigService.Efectivo("gpt-6-luna", " gpt-6.1-terra "));
        Assert.Equal("gpt-6.1-terra", ConsultasIaConfigService.Efectivo("gpt-6.1-terra", ""));
        Assert.Equal(ConsultasIaConfigService.ModeloPorDefecto, ConsultasIaConfigService.Efectivo(null, null));
    }

    [Fact]
    public void LaConexionSoloUsaElLoginDeLecturaDeLaBase()
    {
        var b = new ConsultasIaConexionResolver.BaseMcp
        {
            Habilitada = true, UsuarioSql = "sa", ClaveCifrada = "dpapi:xx", Servidor = "srv", BaseDatos = "AW_1"
        };
        var (cn, error) = ConsultasIaConexionResolver.Armar(4271, b);
        Assert.Null(cn);
        Assert.Contains("mcp_ro_4271", error);

        b.UsuarioSql = "mcp_ro_4271";
        b.Habilitada = false;
        Assert.NotNull(ConsultasIaConexionResolver.Armar(4271, b).Error);
        Assert.NotNull(ConsultasIaConexionResolver.Armar(4271, null).Error);

        b.Habilitada = true;
        b.ClaveCifrada = "clave-en-texto";
        Assert.NotNull(ConsultasIaConexionResolver.Armar(4271, b).Error);

        if (!OperatingSystem.IsWindows()) return;
        b.ClaveCifrada = ClaveBaseMcp.Cifrar("Clave123");
        (cn, error) = ConsultasIaConexionResolver.Armar(4271, b);
        Assert.Null(error);
        var csb = new SqlConnectionStringBuilder(cn);
        Assert.Equal("mcp_ro_4271", csb.UserID);
        Assert.Equal("AW_1", csb.InitialCatalog);
        Assert.Equal("AlfaCore.ConsultasIa", csb.ApplicationName);
    }

    [Fact]
    public void SinPermisoDeCostosElPromptLoProhibe()
    {
        var hoy = new DateTime(2026, 12, 3);
        Assert.Contains("NO tiene permiso para ver costos", ConsultasIaService.PromptSistema(false, hoy, "Panadería"));
        Assert.DoesNotContain("NO tiene permiso", ConsultasIaService.PromptSistema(true, hoy, null));
        Assert.Contains("2026-12-03", ConsultasIaService.PromptSistema(true, hoy, null));
    }
}
