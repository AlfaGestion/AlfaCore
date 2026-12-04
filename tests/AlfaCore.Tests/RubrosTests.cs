using System.Xml.Linq;
using AlfaCore.Models;
using AlfaCore.Services;
using AlfaCore.Services.ConsultasIa;
using AlfaCore.Services.Rubros;
using Xunit;

namespace AlfaCore.Tests;

public sealed class RubrosTests
{
    private static RubrosCatalogoDto Catalogo()
    {
        RubroPreguntaDto Q(string t, bool costos = false, int orden = 10) => new() { Texto = t, RequiereCostos = costos, Orden = orden };
        return new RubrosCatalogoDto
        {
            Rubros =
            [
                new() { IdRubro = 1, Clave = "comercio", Nombre = "Comercios", Orden = 10, ContextoIa = "Comercio minorista.", Preguntas = [Q("G-comercio")] },
                new() { IdRubro = 2, Clave = "kioscos", IdPadre = 1, Nombre = "Kioscos", Orden = 10, ActividadesArca = "471190", ContextoIa = "Kiosco.",
                        Preguntas = [Q("K1", orden: 10), Q("K2", orden: 20), Q("K3", orden: 30), Q("K-ganancia", costos: true, orden: 5)] },
                new() { IdRubro = 3, Clave = "ferreterias", IdPadre = 1, Nombre = "Ferreterías", Orden = 20, ActividadesArca = "4752", Preguntas = [Q("F1")] },
                new() { IdRubro = 4, Clave = "distri", Nombre = "Distribuidoras", Orden = 20, Preguntas = [] },
                new() { IdRubro = 5, Clave = "corralones", IdPadre = 4, Nombre = "Corralones", Orden = 10, ActividadesArca = "4663,475290", ContextoIa = "Corralón.",
                        Preguntas = [Q("C1")] },
                new() { IdRubro = 6, Clave = "viejo", IdPadre = 4, Nombre = "Inactivo", Orden = 20, ActividadesArca = "4663", Activo = false },
            ],
            Generales = [Q("General 1", orden: 10), Q("General ganancia", costos: true, orden: 20), Q("General 2", orden: 30)]
        };
    }

    private static RubroDto R(RubrosCatalogoDto c, int id) => c.Rubros.First(r => r.IdRubro == id);

    [Fact]
    public void SugerenciasPrimeroDelPrincipalDespuesDeLosSecundariosYAlFinalLasGenerales()
    {
        var c = Catalogo();
        var s = RubrosService.Sugerencias([R(c, 2), R(c, 5)], c, veCostos: true, maximo: 6);
        Assert.Equal(["K-ganancia", "K1", "C1", "K2", "K3", "G-comercio"], s);
    }

    [Fact]
    public void SinPermisoDeCostosNoSeSugierenPreguntasDeGanancia()
    {
        var c = Catalogo();
        var s = RubrosService.Sugerencias([R(c, 2)], c, veCostos: false, maximo: 10);
        Assert.DoesNotContain("K-ganancia", s);
        Assert.DoesNotContain("General ganancia", s);
        Assert.Equal(["K1", "K2", "K3", "G-comercio", "General 1", "General 2"], s);
    }

    [Fact]
    public void SinRubroSeSugierenLasGenerales()
    {
        var c = Catalogo();
        Assert.Equal(["General 1", "General ganancia", "General 2"], RubrosService.Sugerencias([], c, veCostos: true, maximo: 4));
    }

    [Fact]
    public void LaPropuestaDeArcaUsaElCodigoMasLargoYLaActividadPrincipalPrimero()
    {
        var c = Catalogo();
        ArcaActividadDto A(string codigo, int orden) => new() { Codigo = codigo, Orden = orden };
        // 475290 coincide con Ferreterías (4752) y con Corralones (475290): gana el código más largo.
        var p = RubrosService.Proponer([A("471190", 2), A("475290", 1), A("999999", 3)], c.Rubros);
        Assert.Equal(5, p.IdPrincipal);
        Assert.Equal([2], p.Secundarios);
        // Los inactivos y los grupos no se proponen.
        Assert.True(RubrosService.Proponer([A("466300", 1)], c.Rubros.Where(r => r.IdRubro != 5)).Vacia);
    }

    [Fact]
    public void ElContextoParaLaIaDiceElRubroYUsaElDelGrupoSiElRubroNoTiene()
    {
        var c = Catalogo();
        var t = RubrosService.ContextoIa([R(c, 5), R(c, 3)], c)!;
        Assert.StartsWith("Rubro del negocio: Corralones (principal); también Ferreterías.", t);
        Assert.Contains("Corralón.", t);
        Assert.Contains("Comercio minorista.", t);
        Assert.Null(RubrosService.ContextoIa([], c));
    }

    [Fact]
    public void ElPromptIncluyeElNegocio()
    {
        var p = ConsultasIaService.PromptSistema(true, new DateTime(2026, 12, 4), null, negocio: "Rubro del negocio: Corralones (principal).");
        Assert.Contains("Rubro del negocio: Corralones (principal).", p);
        Assert.DoesNotContain("Rubro del negocio", ConsultasIaService.PromptSistema(true, new DateTime(2026, 12, 4), null));
    }

    [Theory]
    [InlineData("Corralón de materiales", "corralon-de-materiales")]
    [InlineData("  Kioscos y maxikioscos ", "kioscos-y-maxikioscos")]
    [InlineData("Ñandú & Cía.", "nandu-cia")]
    public void LaClaveSeArmaSinTildesNiEspacios(string texto, string clave) => Assert.Equal(clave, RubrosService.NormalizarClave(texto));

    [Fact]
    public void LosCodigosDeActividadQuedanSoloConDigitos() =>
        Assert.Equal("4663,475290,4752", RubrosService.NormalizarActividades("4663; 475290 , 4752,4663, x, 7"));

    [Fact]
    public void ElSecundarioNoRepiteAlPrincipal()
    {
        var a = new RubroAsignacionDto { IdPrincipal = 5, Secundarios = [5, 2, 2, 0] };
        RubrosService.Normalizar(a);
        Assert.Equal([2], a.Secundarios);
    }

    [Fact]
    public void LaSemillaTieneTodosLosRubrosDeLaPaginaDeVenta()
    {
        var (grupos, hijos, generales) = RubrosSemilla.Armar();
        Assert.Equal(VentaRubrosCatalogo.Familias.Count, grupos.Count);
        var slugs = VentaRubrosCatalogo.Familias.SelectMany(f => f.Rubros).Select(r => r.Slug).ToList();
        var claves = hijos.Values.SelectMany(l => l).Select(r => r.Clave).ToList();
        Assert.Equal(slugs.OrderBy(x => x), claves.OrderBy(x => x));
        Assert.Equal(claves.Count + grupos.Count, claves.Concat(grupos.Select(g => g.Clave)).Distinct().Count());
        Assert.All(RubrosSemilla.Rubros, r => Assert.Contains(r.Clave, slugs));
        var preguntas = grupos.Concat(hijos.Values.SelectMany(l => l)).SelectMany(r => r.Preguntas).Concat(generales).ToList();
        Assert.All(preguntas, q => Assert.InRange(q.Texto.Length, 10, 200));
        Assert.Contains(generales, q => q.RequiereCostos);
        Assert.All(hijos.Values.SelectMany(l => l), r => Assert.Equal(r.ActividadesArca, RubrosService.NormalizarActividades(r.ActividadesArca)));
    }

    [Fact]
    public void LasActividadesSeLeenDeLaConstanciaDeArca()
    {
        var xml = XDocument.Parse("""
            <Envelope><Body><personaReturn>
              <datosRegimenGeneral>
                <actividad><descripcionActividad>VENTA AL POR MENOR EN KIOSCOS</descripcionActividad><idActividad>471190</idActividad><nomenclador>883</nomenclador><orden>2</orden></actividad>
                <actividad><descripcionActividad>VENTA AL POR MAYOR DE MATERIALES</descripcionActividad><idActividad>466310</idActividad><orden>1</orden></actividad>
                <impuesto><idImpuesto>30</idImpuesto></impuesto>
              </datosRegimenGeneral>
              <datosMonotributo><actividadMonotributista><idActividad>471190</idActividad><descripcionActividad>KIOSCO</descripcionActividad><orden>1</orden></actividadMonotributista></datosMonotributo>
            </personaReturn></Body></Envelope>
            """);
        var a = ArcaPadronSoap.Actividades(xml);
        // 471190 aparece dos veces: queda una, con el orden más bajo (1, la de monotributo).
        Assert.Equal(["466310", "471190"], a.Select(x => x.Codigo));
        Assert.Equal("KIOSCO", a[1].Descripcion);
        Assert.All(a, x => Assert.Equal(1, x.Orden));
    }
}
