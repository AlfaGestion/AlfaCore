using System.Text.Json;
using AlfaCore.Models;
using AlfaCore.Services.ConsultasIa;
using Xunit;

namespace AlfaCore.Tests;

public sealed class AyudaSistemaTests
{
    private static string[] T(string consulta) => AlfaCore.Services.AyudaManuales.TerminosBusqueda(consulta).Where(t => t.Length > 2).ToArray();

    [Fact]
    public void ElMenuDeAlfaGestionEncuentraLasOpcionesDeCheques()
    {
        var menu = new List<AyudaSistemaService.OpcionEscritorio>
        {
            new("Alfa", "Caja y Bancos", "Reporte Cheques", ""),
            new("Alfa", "Caja y Bancos", "Impresion de Cheques", ""),
            new("Alfa", "Ventas", "Cobranzas", "Recibos con efectivo, cheques y tarjetas"),
            new("Alfa", "Stock", "Ajustes de stock", ""),
        };
        var o = AyudaSistemaService.OpcionesEscritorio(menu, T("¿Cómo cargo un cheque?")).ToList();
        Assert.All(o, x => Assert.Equal(AyudaSistemaService.AlfaGestion, x.Sistema));
        // El nombre pesa más que la descripción: Cobranzas aparece, pero después.
        Assert.Equal(["Alfa → Caja y Bancos → Reporte Cheques", "Alfa → Caja y Bancos → Impresion de Cheques", "Alfa → Ventas → Cobranzas"], o.Select(x => x.Camino));
    }

    [Fact]
    public void ElMenuWebNoDevuelveModulosNiRepetidos()
    {
        ShellMenuSearchItemDto I(string mod, string sec, string nom, bool esModulo = false) =>
            new() { ModuloNombre = mod, SeccionNombre = sec, Nombre = nom, EsModulo = esModulo, RutaWeb = "/x" };
        var items = new[] { I("Cobranzas", "", "Cobranzas", true), I("Ventas", "Cobranzas", "Recibos"), I("Ventas", "Cobranzas", "Recibos"), I("Stock", "", "Ajustes") };
        var o = AyudaSistemaService.OpcionesWeb(items, T("cobranzas")).ToList();
        Assert.Equal(["Ventas → Cobranzas → Recibos"], o.Select(x => x.Camino));
        Assert.Equal(AyudaSistemaService.AlfaCore, o[0].Sistema);
    }

    [Fact]
    public void ElCaminoNoRepiteNiveles() =>
        Assert.Equal("Punto de venta → Cerrar caja", AyudaSistemaService.Camino("Punto de venta", "punto de venta", " ", "Cerrar caja"));

    [Fact]
    public void LaBusquedaYLasCitasViejasDeAlfaKnowledgeSeLeenIgual()
    {
        var json = """
            {"status":"ok","results":[{"title":"Cobranzas con cheques","plainText":"Desde Cobranzas, elegí la forma de pago Cheque..."},{"title":"vacío","plainText":" "}],
             "citations":[{"title":"Cita","plainText":"texto"}]}
            """;
        var r = JsonSerializer.Deserialize<AyudaSistemaService.Respuesta>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var f = AyudaSistemaService.Fragmentos(r, x => x.Results);
        Assert.Single(f);
        Assert.Equal(AyudaSistemaService.AlfaGestion, f[0].Sistema);
        Assert.Equal("Cobranzas con cheques", f[0].Titulo);
        Assert.Single(AyudaSistemaService.Fragmentos(r, x => x.Citations));
        Assert.Empty(AyudaSistemaService.Fragmentos(null, x => x.Results));
    }

    [Fact]
    public void LaIaRecibeElSistemaDeCadaOpcionYDocumento()
    {
        var r = new AyudaSistemaResultado
        {
            UsaAlfaGestion = true,
            Opciones = [new(AyudaSistemaService.AlfaCore, "Ventas → Cobranzas"), new(AyudaSistemaService.AlfaGestion, "Alfa → Ventas → Cobranzas")],
            Fragmentos = [new(AyudaSistemaService.AlfaGestion, "Base de conocimientos de Alfa Gestión", "Cheques", "texto")]
        };
        using var doc = JsonDocument.Parse(AlfaCore.Services.ConsultasIa.ConsultasIaService.AyudaParaElModelo(r));
        Assert.True(doc.RootElement.GetProperty("usa_alfa_gestion").GetBoolean());
        Assert.Equal("Alfa Gestión", doc.RootElement.GetProperty("opciones_menu")[1].GetProperty("sistema").GetString());
        Assert.Equal("Cheques", doc.RootElement.GetProperty("documentos")[0].GetProperty("titulo").GetString());
    }

    [Fact]
    public void ElPromptExplicaComoResponderPreguntasDeUso()
    {
        var p = AlfaCore.Services.ConsultasIa.ConsultasIaService.PromptSistema(true, new DateTime(2026, 12, 4), null);
        Assert.Contains("buscar_ayuda_sistema", p);
        Assert.Contains("primero cómo se hace en AlfaCore", p);
    }
}
