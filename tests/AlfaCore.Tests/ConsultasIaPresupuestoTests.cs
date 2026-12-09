using AlfaCore.Models;
using AlfaCore.Services.ConsultasIa;
using Xunit;

namespace AlfaCore.Tests;

public sealed class ConsultasIaPresupuestoTests
{
    [Fact]
    public void ElClienteSeEncuentraConLasPalabrasEnOtroOrdenYSinAcentos()
    {
        var palabras = ConsultasIaPresupuestoService.Palabras("Fernando López");
        Assert.True(ConsultasIaPresupuestoService.TieneTodas("1234 LOPEZ FERNANDO", palabras));
        Assert.True(ConsultasIaPresupuestoService.MismasPalabras("LOPEZ, FERNANDO", palabras));
        Assert.False(ConsultasIaPresupuestoService.TieneTodas("LOPEZ MARIA", palabras));
        Assert.False(ConsultasIaPresupuestoService.MismasPalabras("LOPEZ FERNANDO JOSE", palabras));
    }

    [Fact]
    public void ElTraspasoEsDeUnSoloUsoYDelMismoUsuarioYBase()
    {
        var t = new ConsultasIaTraspasos();
        var p = new ConsultasIaPresupuestoDto { Cliente = "100" };

        var id = t.Guardar(5, "favio", p);
        Assert.Null(t.Tomar<ConsultasIaPresupuestoDto>(id, 6, "favio")); // otra base: se descarta
        Assert.Null(t.Tomar<ConsultasIaPresupuestoDto>(id, 5, "favio")); // ya se consumió

        id = t.Guardar(5, "favio", p);
        Assert.Null(t.Tomar<ConsultasIaPresupuestoDto>(id, 5, "otro"));

        id = t.Guardar(5, "favio", p);
        Assert.Same(p, t.Tomar<ConsultasIaPresupuestoDto>(id, 5, "FAVIO"));
        Assert.Null(t.Tomar<ConsultasIaPresupuestoDto>(id, 5, "favio"));

        id = t.Guardar(5, "favio", p);
        Assert.Same(p, t.Ver<ConsultasIaPresupuestoDto>(id, 5, "favio")); // ver no lo consume
        Assert.Same(p, t.Ver<ConsultasIaPresupuestoDto>(id, 5, "favio"));
        Assert.Null(t.Ver<ConsultasIaArchivoTraspaso>(id, 5, "favio")); // otro tipo
    }

    [Fact]
    public void ElPromptPideAclararNetoOFinalSoloSiPuedeArmarPresupuestos()
    {
        var hoy = new DateTime(2026, 12, 5);
        var con = ConsultasIaService.PromptSistema(true, hoy, null, presupuesto: true);
        Assert.Contains("preparar_presupuesto", con);
        Assert.Contains("más IVA o finales", con);
        var sin = ConsultasIaService.PromptSistema(true, hoy, null);
        Assert.DoesNotContain("preparar_presupuesto", sin);
        Assert.Contains("no podés armar presupuestos", sin);
    }

    [Fact]
    public void LaHerramientaSeOfreceSoloConAcceso()
    {
        static bool Tiene(System.Text.Json.Nodes.JsonArray a) =>
            a.Any(x => x?["function"]?["name"]?.GetValue<string>() == ConsultasIaPresupuestoService.Herramienta);
        Assert.True(Tiene(ConsultasIaHerramientas.ParaOpenAi(conPresupuesto: true)));
        Assert.False(Tiene(ConsultasIaHerramientas.ParaOpenAi()));
    }

    [Fact]
    public void ElPerfilDeCostosSeProponeSoloSiElArchivoNombraAUnProveedor()
    {
        var perfiles = new List<CostosProfileDto>
        {
            new() { Id = 1, ProviderName = "DISTRIBUIDORA EL SOL SRL", ProviderAccount = "2001" },
            new() { Id = 2, ProviderName = "Lácteos La Serenísima S.A.", ProviderAccount = "2002" },
            new() { Id = 3, ProviderName = "SOL BEBIDAS", ProviderAccount = "2003" }
        };
        Assert.Equal(2, ConsultasIaDocumentosService.PerfilPorNombreArchivo(perfiles, "Lista_lacteos_serenisima_dic.xlsx")?.Id);
        Assert.Equal(1, ConsultasIaDocumentosService.PerfilPorNombreArchivo(perfiles, "precios distribuidora sol.csv")?.Id);
        Assert.Equal(3, ConsultasIaDocumentosService.PerfilPorNombreArchivo(perfiles, "lista 2003.xlsx")?.Id);
        Assert.Null(ConsultasIaDocumentosService.PerfilPorNombreArchivo(perfiles, "lista de precios.xlsx"));
    }

    [Fact]
    public void LosDatosDelAltaSeLimpianSinInventar()
    {
        var d = ConsultasIaDocumentosService.InterpretarDatosCuenta(
            """{"cuit":"20-12345678-6","dni":"","razon_social":" LOPEZ FERNANDO ","mail":"no tiene","telefono":"351 555-1234"}""");
        Assert.Equal("20123456786", d.Cuit);
        Assert.Equal("LOPEZ FERNANDO", d.RazonSocial);
        Assert.Equal("", d.Mail); // sin @ no es un mail
        Assert.Equal("351 555-1234", d.Telefono);
        Assert.Equal("", ConsultasIaDocumentosService.InterpretarDatosCuenta("no es json").Cuit);
    }
}
