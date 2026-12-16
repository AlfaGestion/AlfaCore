using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AlfaCore.Models;
using AlfaCore.Services.ConsultasIa;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>
/// Oportunidades del CRM desde el Asistente IA (2026-12-16): por chat, por planilla o leídas de un PDF / una foto.
/// Qué se carga, en qué etapa, con qué cliente y qué queda afuera, sin base.
/// </summary>
public sealed class AsistenteIaCrmTests
{
    private static readonly List<CrmEtapaDto> Etapas =
    [
        new() { IdEtapa = 1, Nombre = "Nuevo", Orden = 1 },
        new() { IdEtapa = 2, Nombre = "Propuesta enviada", Orden = 2 },
        new() { IdEtapa = 3, Nombre = "Negociación", Orden = 3 },
        new() { IdEtapa = 4, Nombre = "Ganada", Orden = 4, EsGanada = true },
        new() { IdEtapa = 5, Nombre = "Perdida", Orden = 5, EsPerdida = true }
    ];

    private static readonly Dictionary<string, (string Codigo, string Nombre)> Clientes = new()
    {
        [ConsultasIaCrmTareas.Normalizar("Marcos Paz SRL")] = ("112010001", "MARCOS PAZ SRL")
    };

    private static ConsultasIaCrmTareas.Item Item(string titulo, string cliente = "", string importe = "", string etapa = "", string fecha = "",
        string email = "", string telefono = "", string descripcion = "") =>
        new(1, titulo, cliente, "", email, telefono, importe, fecha, etapa, descripcion);

    [Fact]
    public void ArmaLasOportunidadesConClienteEtapaImporteYFecha()
    {
        var r = ConsultasIaCrmTareas.Armar(
            [Item("Alberto - sistema de gestión", "marcos paz srl", "$ 150.000", "propuesta", "2027-01-15", "a@b.com", "341 555")],
            Etapas, Clientes, new HashSet<string>(), new DateTime(2026, 12, 16));
        var o = Assert.Single(r.Oportunidades);
        Assert.Equal("112010001", o.ClienteCodigo);
        Assert.Equal("MARCOS PAZ SRL", o.ClienteNombre);
        Assert.Equal(150000m, o.Importe);
        Assert.Equal(2, o.IdEtapa);
        Assert.Equal(new DateTime(2027, 1, 15), o.FechaCierre);
        Assert.Contains("a@b.com", o.Descripcion);
        Assert.Contains("341 555", o.Descripcion);
        Assert.Empty(r.Avisos);
    }

    [Fact]
    public void SinEtapaQuedaEnLaPrimeraAbiertaYNuncaEnPerdida()
    {
        var r = ConsultasIaCrmTareas.Armar([Item("Uno"), Item("Dos", etapa: "perdida"), Item("Tres", etapa: "inventada")],
            Etapas, Clientes, new HashSet<string>(), DateTime.Today);
        Assert.All(r.Oportunidades, o => Assert.Equal(1, o.IdEtapa));
        Assert.Contains(r.Avisos, a => a.Contains("inventada"));
    }

    [Fact]
    public void ElClienteQueNoEstaCargadoQuedaEnLaDescripcionYSeAvisa()
    {
        var r = ConsultasIaCrmTareas.Armar([Item("favio - Mariló", "Mariló")], Etapas, Clientes, new HashSet<string>(), DateTime.Today);
        var o = Assert.Single(r.Oportunidades);
        Assert.Equal("", o.ClienteCodigo);
        Assert.Contains("Mariló", o.Descripcion);
        Assert.Contains(r.Avisos, a => a.Contains("no está cargado"));
    }

    [Fact]
    public void NoRepiteLasQueYaExistenNiLasRepetidasNiLasSinNombre()
    {
        var existentes = new HashSet<string> { ConsultasIaCrmTareas.Normalizar("Franco - Bella Vista") };
        var r = ConsultasIaCrmTareas.Armar([Item("franco-bella vista"), Item("Nueva"), Item("NUEVA"), Item("", "")],
            Etapas, Clientes, existentes, DateTime.Today);
        Assert.Equal(["Nueva"], r.Oportunidades.Select(o => o.Titulo));
        Assert.Equal(2, r.YaExisten);
        Assert.Contains(r.Avisos, a => a.Contains("sin nombre"));
    }

    [Fact]
    public void SinTituloUsaElCliente()
    {
        var r = ConsultasIaCrmTareas.Armar([Item("", "Panadería Sol")], Etapas, Clientes, new HashSet<string>(), DateTime.Today);
        Assert.Equal("Panadería Sol", Assert.Single(r.Oportunidades).Titulo);
    }

    [Fact]
    public void LeeTodasLasFilasDeLaPlanillaConLaEtapaParaTodas()
    {
        var planilla = new ConsultasIaPlanilla
        {
            Nombre = "leads.xlsx", Columnas = ["Empresa", "Monto", "Mail"],
            Filas = [["Kiosco Uno", "1.500", "k@x.com"], ["Almacén Dos", "", ""]]
        };
        var args = JsonDocument.Parse("""{"columnas":{"titulo":"","cliente":"Empresa","contacto":"","email":"Mail","telefono":"","importe":"Monto","fecha_cierre":"","etapa":"","descripcion":""},"etapa_para_todas":"negociación"}""").RootElement;
        var (items, error) = ConsultasIaCrmTareas.FilasDePlanilla(planilla, args);
        Assert.Null(error);
        Assert.Equal(2, items.Count);
        var r = ConsultasIaCrmTareas.Armar(items, Etapas, Clientes, new HashSet<string>(), DateTime.Today);
        Assert.Equal(["Kiosco Uno", "Almacén Dos"], r.Oportunidades.Select(o => o.Titulo));
        Assert.All(r.Oportunidades, o => Assert.Equal(3, o.IdEtapa));
        Assert.Equal(1500m, r.Oportunidades[0].Importe);
    }

    [Fact]
    public void LaPlanillaSinNombreNiClienteNoSeCarga()
    {
        var planilla = new ConsultasIaPlanilla { Nombre = "x.xlsx", Columnas = ["Monto"], Filas = [["10"]] };
        var args = JsonDocument.Parse("""{"columnas":{"titulo":"","cliente":"","contacto":"","email":"","telefono":"","importe":"Monto","fecha_cierre":"","etapa":"","descripcion":""},"etapa_para_todas":""}""").RootElement;
        Assert.NotNull(ConsultasIaCrmTareas.FilasDePlanilla(planilla, args).Error);
    }

    [Fact]
    public void UnPdfOUnaFotoVanEnterosALaIaYNoSonPlanilla()
    {
        var pdf = ConsultasIaPlanilla.Leer("pedido.pdf", Encoding.ASCII.GetBytes("%PDF-1.4 prueba"));
        Assert.False(pdf.EsTabla);
        Assert.Equal("PDF", pdf.Descripcion);
        var contenido = Assert.IsType<JsonArray>(ConsultasIaService.ContenidoUsuario("cargá estas oportunidades", pdf));
        Assert.Equal("file", contenido[1]!["type"]!.GetValue<string>());
        Assert.StartsWith("data:application/pdf;base64,", contenido[1]!["file"]!["file_data"]!.GetValue<string>());

        var foto = ConsultasIaPlanilla.Leer("tarjeta.jpg", [1, 2, 3]);
        var c2 = Assert.IsType<JsonArray>(ConsultasIaService.ContenidoUsuario("", foto));
        Assert.Equal("image_url", c2[1]!["type"]!.GetValue<string>());

        var txt = ConsultasIaPlanilla.Leer("notas.txt", Encoding.UTF8.GetBytes("Alberto quiere el sistema"));
        Assert.Contains("Alberto quiere el sistema", ConsultasIaService.ContenidoUsuario("cargalas", txt).ToJsonString());
    }

    [Fact]
    public void ConUnDocumentoSoloSeOfrecenLasHerramientasPorChat()
    {
        var doc = ConsultasIaPlanilla.Leer("pedido.pdf", Encoding.ASCII.GetBytes("%PDF-1.4"));
        var nombres = ConsultasIaService.HerramientasDeTareas(null, false, doc, new(true, false), crm: true)!
            .Select(t => t!["function"]!["name"]!.GetValue<string>()).ToList();
        Assert.Contains(ConsultasIaCrmTareas.Herramienta, nombres);
        Assert.DoesNotContain(ConsultasIaCrmTareas.HerramientaPlanilla, nombres);
        Assert.DoesNotContain(ConsultasIaClientesTareas.Herramienta, nombres);

        var tabla = new ConsultasIaPlanilla { Nombre = "x.xlsx", Columnas = ["A", "B"], Filas = [["1", "2"]] };
        var conTabla = ConsultasIaService.HerramientasDeTareas(null, false, tabla, new(false, false), crm: true)!
            .Select(t => t!["function"]!["name"]!.GetValue<string>()).ToList();
        Assert.Contains(ConsultasIaCrmTareas.HerramientaPlanilla, conTabla);
        Assert.Null(ConsultasIaService.HerramientasDeTareas(null, false, null, new(false, false), crm: false));
    }

    [Fact]
    public void ElPromptDiceQueCargaOportunidadesSoloConPermisoYQueAvisaLoQueNoPuede()
    {
        var con = ConsultasIaService.PromptSistema(true, DateTime.Today, null, crm: true);
        var sin = ConsultasIaService.PromptSistema(true, DateTime.Today, null);
        Assert.Contains(ConsultasIaCrmTareas.Herramienta, con);
        Assert.DoesNotContain(ConsultasIaCrmTareas.Herramienta, sin);
        Assert.Contains("Nueva oportunidad", sin);
        Assert.Contains("Eso no lo puedo hacer yo", sin);
    }
}
