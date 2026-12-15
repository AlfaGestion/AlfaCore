using System.Reflection;
using System.Text;
using System.Text.Json;
using AlfaCore.Models;
using AlfaCore.Services;
using AlfaCore.Services.ConsultasIa;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>
/// Alta de clientes desde una planilla del Asistente IA (2026-12-15): qué se carga, qué queda afuera y por qué, sin base.
/// Nunca se inventa un dato obligatorio de la ficha (CUIT/DNI, calle, localidad); con CUIT se completa con ARCA.
/// </summary>
public sealed class AsistenteIaClientesPlanillaTests
{
    internal static string Cuit(string prefijo8o10)
    {
        var d = prefijo8o10.Length == 10 ? prefijo8o10 : "20" + prefijo8o10.PadLeft(8, '0');
        int[] f = [5, 4, 3, 2, 7, 6, 5, 4, 3, 2];
        var suma = 0;
        for (var i = 0; i < 10; i++) suma += (d[i] - '0') * f[i];
        var v = 11 - suma % 11;
        if (v == 10) return Cuit("23" + d[2..]);
        return d + (v == 11 ? 0 : v);
    }

    private static CuentaComercialLookupDataDto Lookups() => new()
    {
        TiposDocumento = [new() { Codigo = "1", Descripcion = "C.U.I.T." }, new() { Codigo = "2", Descripcion = "D.N.I." }],
        CondicionesIva =
        [
            new() { Codigo = "1", Descripcion = "RESPONSABLE INSCRIPTO" }, new() { Codigo = "2", Descripcion = "RESPONSABLE NO INSCRIPTO" },
            new() { Codigo = "3", Descripcion = "CONSUMIDOR FINAL" }, new() { Codigo = "4", Descripcion = "EXENTO" },
            new() { Codigo = "6", Descripcion = "RESPONSABLE MONOTRIBUTO" }
        ],
        Provincias = [new() { Codigo = "1", Descripcion = "BUENOS AIRES" }, new() { Codigo = "3", Descripcion = "CÓRDOBA" }]
    };

    private static ConsultasIaClientesTareas.ItemCliente Item(int fila, string razon, string doc, string calle = "Mitre 100", string loc = "Rosario",
        string prov = "", string iva = "") => new(fila, razon, doc, calle, "", loc, prov, "", iva, "", "", "");

    private static T Proxy<T>(Func<MethodInfo, object?[]?, object?>? h = null) where T : class
    {
        var p = DispatchProxy.Create<T, CargaComprobantesUiTests.EventOnlyProxy>();
        ((CargaComprobantesUiTests.EventOnlyProxy)(object)p).Handler = h;
        return p;
    }

    private static ConsultasIaClientesTareas Servicio(IArcaPadronService? padron = null)
        => new(Proxy<IMenuService>(), Proxy<ICuentasComercialesService>(), null, padron);

    [Fact]
    public async Task Armar_SaltaLosQueYaExistenYRechazaLosQueNoTienenDatosObligatorios()
    {
        var existentes = new ConsultasIaClientesTareas.Existentes();
        existentes.Agregar("000101", "Panadería Los Álamos", Cuit("30111222"));
        var items = new List<ConsultasIaClientesTareas.ItemCliente>
        {
            Item(1, "PANADERIA LOS ALAMOS", ""),                         // misma razón social (sin tildes ni mayúsculas)
            Item(2, "Otro nombre", Cuit("30111222")),                    // mismo CUIT
            Item(3, "Ferretería Sur", "20-11111111-0"),                  // CUIT inválido
            Item(4, "Kiosco sin documento", ""),
            Item(5, "Juan Pérez", "28.444.555", iva: ""),                // DNI: consumidor final
            Item(6, "Almacén Centro", Cuit("27333444"), calle: "", loc: ""), // sin dirección y sin ARCA
            Item(7, "Bar Norte", Cuit("20555666"), prov: "cordoba", iva: "RI"),
            Item(8, "", "")
        };
        var r = await Servicio().ArmarAsync(items, Lookups(), existentes, default);

        Assert.Equal(2, r.YaExisten);
        Assert.Equal(3, r.Rechazados);
        Assert.Equal(["Juan Pérez", "Bar Norte"], r.Clientes.Select(c => c.RazonSocial));
        var dni = r.Clientes[0];
        Assert.Equal(("2", "28444555", "3"), (dni.DocumentoTipoCodigo, dni.NumeroDocumento, dni.IvaCodigo));
        var bar = r.Clientes[1];
        Assert.Equal(("1", "3", "1"), (bar.DocumentoTipoCodigo, bar.ProvinciaCodigo, bar.IvaCodigo));
        var aviso = Assert.Single(r.Avisos, a => a.Contains("no se cargan"));
        Assert.Contains("CUIT 20-11111111-0 no es válido", aviso);
        Assert.Contains("no tiene CUIT ni DNI", aviso);
        Assert.Contains("le falta la calle y la localidad", aviso);
    }

    [Fact]
    public async Task Armar_ConCuitYSinDireccion_LaCompletaConArca()
    {
        var cuit = Cuit("27333444");
        var padron = Proxy<IArcaPadronService>((m, a) => m.Name == nameof(IArcaPadronService.ConsultarPersonaAsync)
            ? Task.FromResult(new ArcaPadronPersonaDto { Cuit = cuit, RazonSocial = "ALMACEN CENTRO SRL", Calle = "SAN MARTIN 450", Localidad = "VILLA MARIA",
                Provincia = "CORDOBA", CodigoPostal = "5900", CondicionIva = "IVA RESPONSABLE MONOTRIBUTO" })
            : null);
        var r = await Servicio(padron).ArmarAsync([Item(1, "", cuit, calle: "", loc: "")], Lookups(), new(), default);
        var c = Assert.Single(r.Clientes);
        Assert.True(c.DesdeArca);
        Assert.Equal(("ALMACEN CENTRO SRL", "SAN MARTIN 450", "VILLA MARIA", "5900", "3", "6"),
            (c.RazonSocial, c.Calle, c.Localidad, c.CodigoPostal, c.ProvinciaCodigo, c.IvaCodigo));
    }

    [Fact]
    public async Task Armar_SiArcaFalla_NoInsisteYLoAvisa()
    {
        var llamadas = 0;
        var padron = Proxy<IArcaPadronService>((m, _) => { llamadas++; return Task.FromException<ArcaPadronPersonaDto>(new InvalidOperationException("sin certificado")); });
        var r = await Servicio(padron).ArmarAsync(
            [Item(1, "A", Cuit("20100100"), calle: "", loc: ""), Item(2, "B", Cuit("20100200"), calle: "", loc: "")], Lookups(), new(), default);
        Assert.Empty(r.Clientes);
        Assert.Equal(1, llamadas);
        Assert.Contains(r.Avisos, a => a.Contains("No se pudo consultar ARCA"));
    }

    [Theory]
    [InlineData("RI", "1")]
    [InlineData("Responsable Inscripto", "1")]
    [InlineData("MT", "6")]
    [InlineData("monotributista", "6")]
    [InlineData("CF", "3")]
    [InlineData("exento", "4")]
    [InlineData("No inscripto", "2")]
    public void BuscarIva_EntiendeLasAbreviaturas(string texto, string codigo)
        => Assert.Equal(codigo, ConsultasIaClientesTareas.BuscarIva(Lookups().CondicionesIva, texto)?.Codigo);

    [Fact]
    public void FilasDePlanilla_UsaLasColumnasElegidasYLaLocalidadParaTodos()
    {
        var p = ConsultasIaPlanilla.Leer("c.csv", Encoding.UTF8.GetBytes("Nombre;CUIT;Domicilio;Tel\nBar Norte;20-12345678-6;Mitre 100;341555\n"));
        var args = JsonDocument.Parse("""{"columna_razon_social":"Nombre","columna_documento":"CUIT","columna_calle":"Domicilio","columna_telefono":"Tel","localidad_para_todos":"Rosario","provincia_para_todos":"Santa Fe"}""").RootElement;
        var (items, error) = ConsultasIaClientesTareas.FilasDePlanilla(p, args);
        Assert.Null(error);
        var i = Assert.Single(items);
        Assert.Equal(("Bar Norte", "20-12345678-6", "Mitre 100", "Rosario", "Santa Fe", "341555"), (i.RazonSocial, i.Documento, i.Calle, i.Localidad, i.Provincia, i.Telefono));
        Assert.NotNull(ConsultasIaClientesTareas.FilasDePlanilla(p, JsonDocument.Parse("""{"columna_razon_social":"Cliente"}""").RootElement).Error);
    }

    [Fact]
    public void Definicion_PideTodasLasColumnasYElPromptLaNombra()
    {
        var def = ConsultasIaClientesTareas.Definicion();
        Assert.Equal(ConsultasIaClientesTareas.Herramienta, def["function"]!["name"]!.GetValue<string>());
        Assert.Contains("preparar_alta_clientes_planilla", ConsultasIaService.PromptSistema(true, DateTime.Today, null, clientes: true));
        Assert.DoesNotContain("preparar_alta_clientes_planilla", ConsultasIaService.PromptSistema(true, DateTime.Today, null));
    }
}
