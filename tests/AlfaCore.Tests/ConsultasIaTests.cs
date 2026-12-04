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
        // Las de datos más la de ayuda del sistema (documentación, no datos).
        Assert.Equal(nombres.Count + 1, herramientas.Count);
        Assert.Contains(ConsultasIaHerramientas.BuscarAyuda, herramientas.Select(h => h!["function"]!["name"]!.GetValue<string>()));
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

    private sealed class CfgFija : AlfaCore.Dir.Infra.IMcpConfigProvider
    {
        public Task<AlfaCore.Dir.Infra.McpRuntimeSettings> GetAsync(CancellationToken ct) =>
            Task.FromResult(new AlfaCore.Dir.Infra.McpRuntimeSettings(true, 500, 100, 120, true, false, true, 5m));
    }

    private sealed class SinAuditoria : AlfaCore.Dir.Infra.IAuditLog
    {
        public Task WriteAsync(AlfaCore.Dir.Infra.AuditEntry e, CancellationToken ct) => Task.CompletedTask;
    }

    [Theory]
    [InlineData(null, 100, 500)]
    [InlineData(1000, 1000, 1000)]
    public async Task ConsultasIaPuedeTraerMasFilasQueElConectorMcp(int? piso, int top, int filas)
    {
        var runner = new ToolRunner(new CfgFija(), new SinAuditoria(), new AlfaCore.Dir.Infra.UsuarioFijoContext("t"),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ToolRunner>.Instance, new ToolRunnerOptions { FilasMinimas = piso });
        AlfaCore.Dir.Infra.McpRuntimeSettings? visto = null;
        await runner.RunAsync("x", null, cfg => { visto = cfg; return Task.FromResult(new ToolResponse()); }, default);
        Assert.Equal(top, visto!.TopMaximo);
        Assert.Equal(filas, visto.MaxFilas);
    }

    [Fact]
    public void ElPromptMandaAExportarAExcel()
    {
        var p = ConsultasIaService.PromptSistema(true, new DateTime(2026, 12, 3), null);
        Assert.Contains("Exportar a Excel", p);
        Assert.Contains("top = 1000", p);
    }

    [Fact]
    public void LaHerramientaDeEmailSoloSeOfreceSiLaBaseDejaQueLaIaLoPrepare()
    {
        static IEnumerable<string> Nombres(System.Text.Json.Nodes.JsonArray a) => a.Select(h => h!["function"]!["name"]!.GetValue<string>());
        Assert.DoesNotContain(ConsultasIaHerramientas.PrepararEmail, Nombres(ConsultasIaHerramientas.ParaOpenAi()));
        Assert.Contains(ConsultasIaHerramientas.PrepararEmail, Nombres(ConsultasIaHerramientas.ParaOpenAi(true)));
        // No es una herramienta del MCP: no se puede guardar en una frecuente ni ejecutar como consulta.
        Assert.Null(ConsultasIaHerramientas.Buscar(ConsultasIaHerramientas.PrepararEmail));
    }

    [Theory]
    [InlineData("NO", true, "NoHabilitado")]
    [InlineData("NO", false, "NoHabilitado")]
    [InlineData("BOTON", false, "SinPermiso")]
    [InlineData("IA", false, "SinPermiso")]
    [InlineData("BOTON", true, "SoloBoton")]
    [InlineData("", true, "SoloBoton")]
    [InlineData("cualquiera", true, "SoloBoton")]
    [InlineData("ia", true, "Ia")]
    public void QueSabeLaIaDelEmail(string modo, bool permiso, string esperado) =>
        Assert.Equal(esperado, ConsultasIaService.EmailParaLaIa(modo, permiso).ToString());

    [Fact]
    public void ElEmailDeLaIaQuedaPreparadoSinEnviar()
    {
        var (paraModelo, email) = ConsultasIaService.PrepararEmail(
            """{"para":"juan@empresa.com; no-es-mail, ana@x.com.ar","asunto":"Deudores","mensaje":"Hola Juan","adjuntar_tablas":true}""");
        Assert.NotNull(email);
        Assert.Equal("juan@empresa.com; ana@x.com.ar", email!.Para);
        Assert.Equal("Deudores", email.Asunto);
        Assert.True(email.AdjuntarTablas);
        Assert.Equal(ConsultasIaEmailDto.Pendiente, email.Estado);
        Assert.Contains("preparado_sin_enviar", paraModelo);
        Assert.Contains("no-es-mail", paraModelo);

        var (_, sinPara) = ConsultasIaService.PrepararEmail("""{"para":"","asunto":"x","mensaje":"y","adjuntar_tablas":false}""");
        Assert.Equal("", sinPara!.Para);
        Assert.Null(ConsultasIaService.PrepararEmail("no es json").Email);
    }

    [Fact]
    public void ElPromptDiceQueLaIaNoMandaElEmail()
    {
        var hoy = new DateTime(2026, 12, 4);
        Assert.Contains("Vos NO mandás el email", ConsultasIaService.PromptSistema(true, hoy, null, EmailEnPrompt.Ia));
        Assert.Contains("'Enviar por email'", ConsultasIaService.PromptSistema(true, hoy, null, EmailEnPrompt.SoloBoton));
        Assert.DoesNotContain("preparar_email", ConsultasIaService.PromptSistema(true, hoy, null, EmailEnPrompt.SoloBoton));
        Assert.Contains("no tiene permiso para enviar emails", ConsultasIaService.PromptSistema(true, hoy, null, EmailEnPrompt.SinPermiso));
    }

    [Fact]
    public void LosAdjuntosTienenNombresDistintos()
    {
        var t = new ConsultasIaLlamadaDto { Herramienta = "deuda_clientes", Titulo = "Deuda de clientes", Columnas = ["A"] };
        var nombres = ConsultasIaService.NombresAdjuntos([t, t], new DateTime(2026, 12, 4, 10, 5, 0));
        Assert.Equal(["Deuda-de-clientes-20261204-1005.xlsx", "Deuda-de-clientes-20261204-1005-2.xlsx"], nombres);
    }

    [Theory]
    [InlineData(null, "BOTON")]
    [InlineData(" ia ", "IA")]
    [InlineData("no", "NO")]
    [InlineData("SI", "BOTON")]
    public void ModoDeEmailSinConfigurarEsElBoton(string? valor, string esperado) =>
        Assert.Equal(esperado, ConsultasIaEmailModo.Normalizar(valor));
}
