using System.Reflection;
using System.Text.RegularExpressions;
using AlfaCore.Models;
using AlfaCore.Services;
using AlfaCore.Services.ConsultasIa;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>Plantillas básicas de WhatsApp (2026-12-29) y su creación con Alfi, con Conversaciones simulado (nunca llama a Meta).</summary>
public sealed class PlantillasInicialesTests
{
    [Fact]
    public void LasBasicasCumplenLasReglasDeMeta()
    {
        Assert.Equal(6, PlantillasInicialesCatalogo.Todas.Select(p => p.NombreMeta).Distinct().Count());
        Assert.All(PlantillasInicialesCatalogo.Todas, p =>
        {
            Assert.Matches("^[a-z0-9_]+$", p.NombreMeta);
            var c = PlantillasInicialesCatalogo.Compilar(p, "Fernandez Deposito");
            Assert.DoesNotContain("{empresa}", c.CuerpoTexto);
            Assert.InRange(c.CuerpoTexto.Length, 20, PlantillasInicialesCatalogo.CuerpoMaximo);
            // Numeradas desde 1, sin saltos, y ninguna sin ejemplo.
            var usadas = Regex.Matches(c.CuerpoTexto, @"\{\{(\d+)\}\}").Select(m => int.Parse(m.Groups[1].Value)).Distinct().ToArray();
            Assert.Equal(Enumerable.Range(1, usadas.Length), usadas);
            Assert.DoesNotContain("{{", PlantillasInicialesCatalogo.VistaPrevia(c));
            Assert.All(c.VariableMappings.Values, k => Assert.True(WhatsAppTemplateVariableCatalog.IsValidKey(k), k));
        });
        Assert.All(PlantillasInicialesCatalogo.Claves, k => Assert.True(WhatsAppTemplateVariableCatalog.IsValidKey(k), k));
        // El aviso de Producción manda tres valores: cliente, pedido, entrega.
        Assert.Equal(3, Regex.Matches(PlantillasInicialesCatalogo.Compilar(PlantillasInicialesCatalogo.Todas.Single(p => p.NombreMeta == "pedido_listo"), "X").CuerpoTexto, @"\{\{\d+\}\}").Count);
    }

    [Theory]
    [InlineData("{{contact.name}}, hola")]
    [InlineData("Hola {{contact.name}}.")]
    [InlineData("Hola {{no.existe}}, ¿cómo va?")]
    [InlineData("Hola {{1}}, ¿cómo va?")]
    [InlineData("")]
    public void CompilarRechazaLoQueMetaNoAcepta(string cuerpo)
        => Assert.Throws<InvalidOperationException>(() => PlantillasInicialesCatalogo.Compilar(new PlantillaTexto("X", "x", "MARKETING", cuerpo), "E"));

    [Fact]
    public void CompilarNumeraMapeaYNoDejaQueElNombreDeLaEmpresaSeaUnaVariable()
    {
        var c = PlantillasInicialesCatalogo.Compilar(new PlantillaTexto("Turno", "turno", "utility",
            "Hola {{contact.name}}, tu turno en {empresa} es {{libre:15/01 a las 10}}. Te esperamos, {{contact.name}}, gracias."), "La {{9}} S.A.");
        Assert.Equal("Hola {{1}}, tu turno en La 9 S.A. es {{2}}. Te esperamos, {{1}}, gracias.", c.CuerpoTexto);
        Assert.Equal(new Dictionary<int, string> { [1] = "contact.name" }, c.VariableMappings);
        Assert.Contains("es 15/01 a las 10.", PlantillasInicialesCatalogo.VistaPrevia(c));
        Assert.Equal("cierre_por_vacaciones_2027", PlantillasAccionesAlfi.NombreMeta("Cierre por  Vacaciónes 2027!"));
    }

    private sealed class Fake
    {
        public readonly List<ConversacionPlantillaDto> Plantillas = [];
        public readonly List<string> Enviadas = [];
        public Exception? AlEnviar;
        public bool Permiso = true;
        public List<ConversacionWhatsAppNumeroDto> Numeros = [new() { IdNumero = 7, Nombre = "Fernandez Deposito", PhoneNumberId = "1", WabaId = "W1", Activo = true }];
        public readonly List<string> Eventos = [];
    }

    private static T Proxy<T>(Func<MethodInfo, object?[]?, object?> h) where T : class
    {
        var p = DispatchProxy.Create<T, CargaComprobantesUiTests.EventOnlyProxy>();
        ((CargaComprobantesUiTests.EventOnlyProxy)(object)p).Handler = h;
        return p;
    }

    private static ServiceProvider Armar(Fake f)
    {
        var conv = Proxy<IConversacionesService>((m, a) =>
        {
            switch (m.Name)
            {
                case "SyncTemplatesCatalogFromMetaAsync": return Task.FromResult(new ConversacionPlantillasSyncResultDto());
                case "GetTemplatesAsync": return Task.FromResult<IReadOnlyList<ConversacionPlantillaDto>>(f.Plantillas.ToList());
                case "SaveTemplateDraftAsync":
                    var r = (ConversacionPlantillaSaveRequest)a![0]!;
                    Assert.Equal(7, r.IdNumeroWhatsApp);
                    f.Plantillas.Add(new() { IdPlantilla = f.Plantillas.Count + 1, NombreMeta = r.NombreMeta, NombreVisible = r.NombreVisible, CuerpoTexto = r.CuerpoTexto, EstadoMeta = "DRAFT" });
                    return Task.FromResult((long)f.Plantillas.Count);
                case "SubmitTemplateForApprovalAsync":
                    if (f.AlEnviar is not null) return Task.FromException(f.AlEnviar);
                    var p = f.Plantillas.Single(x => x.IdPlantilla == ((ConversacionPlantillaSubmitRequest)a![0]!).IdPlantilla);
                    p.EstadoMeta = "PENDING"; p.MetaTemplateId = "M" + p.IdPlantilla;
                    f.Enviadas.Add(p.NombreMeta);
                    return Task.CompletedTask;
                default: throw new NotSupportedException(m.Name);
            }
        });
        var config = Proxy<IConversacionesConfigService>((m, a) => m.Name switch
        {
            "GetWhatsAppNumeroAsync" => Task.FromResult(f.Numeros.FirstOrDefault(n => n.IdNumero == (int)a![0]!)),
            "GetWhatsAppNumerosAsync" => Task.FromResult<IReadOnlyList<ConversacionWhatsAppNumeroDto>>(f.Numeros),
            _ => throw new NotSupportedException(m.Name)
        });
        return new ServiceCollection().AddSingleton(conv).AddSingleton(config)
            .AddSingleton(Proxy<ISessionService>((_, _) => null))
            .AddSingleton(Proxy<IPermissionService>((_, _) => Task.FromResult(f.Permiso)))
            .AddSingleton(Proxy<IAppUserSessionService>((m, _) => m.Name == "get_CurrentUser" ? new AppUserSessionInfo { UserName = "eve" } : null))
            .AddScoped<IPlantillasInicialesService, PlantillasInicialesService>().AddScoped<PlantillasAccionesAlfi>().AddScoped<AlfiAcciones>().BuildServiceProvider();
    }

    [Fact]
    public async Task CreaEnviaYAlRepetirNoDuplicaNiReenvia()
    {
        var f = new Fake();
        var s = Armar(f).GetRequiredService<IPlantillasInicialesService>();
        f.Plantillas.Add(new() { IdPlantilla = 1, NombreMeta = "hello_world", EstadoMeta = "APPROVED", MetaTemplateId = "x" }); // la de muestra de Meta no cuenta
        Assert.Equal(6, (await s.CrearYEnviarAsync(7, soloSiNoTienePropias: true)).Enviadas.Count);
        Assert.All(f.Plantillas.Skip(1).Where(p => p.CuerpoTexto.Contains("Fernandez")), p => Assert.Contains("Fernandez Deposito", p.CuerpoTexto));

        var otra = await s.CrearYEnviarAsync(7);
        Assert.Equal((0, 6), (otra.Enviadas.Count, otra.YaEstaban.Count));
        Assert.Equal(6, f.Enviadas.Count);
        // En el alta automática, si ya tiene propias no toca nada.
        Assert.True((await s.CrearYEnviarAsync(7, soloSiNoTienePropias: true)).YaTeniaPropias);
    }

    [Fact]
    public async Task SiMetaFallaQuedaElBorradorYAlRepetirSeEnvia()
    {
        var f = new Fake
        {
            AlEnviar = new AppUserFacingException("No se pudo enviar.", "INC1",
                new HttpRequestException("Meta devolvió 400 al crear la plantilla: {\"error\":{\"message\":\"Invalid\",\"error_user_msg\":\"El nombre ya existe\"}}"))
        };
        var s = Armar(f).GetRequiredService<IPlantillasInicialesService>();
        var r = await s.CrearYEnviarAsync(7);
        Assert.Equal(6, r.ConError.Count);
        Assert.Contains("El nombre ya existe", r.Texto());
        f.AlEnviar = null;
        Assert.Equal(6, (await s.CrearYEnviarAsync(7)).Enviadas.Count);
        Assert.Equal(6, f.Plantillas.Count);
    }

    [Fact]
    public async Task AlfiPreparaSinGrabarYAlConfirmarMandaAMeta()
    {
        var f = new Fake();
        var acciones = Armar(f).GetRequiredService<AlfiAcciones>();
        var accesos = ConsultasIaAccesos.DesdeRutas(["/conversaciones"]);
        const string args = """{"nombre":"Cierre por vacaciones","categoria":"MARKETING","texto":"Hola {{contact.name}}, en {empresa} cerramos por vacaciones desde el {{libre:15/01}}. Te esperamos a la vuelta."}""";
        var (_, llamada) = await acciones.PrepararAsync("crear_plantilla_whatsapp", args, accesos, true, default);
        Assert.Null(llamada.Error);
        Assert.Empty(f.Plantillas);
        Assert.Contains(llamada.Filas, x => x[1]?.ToString()?.Contains("Hola Juan Pérez, en Fernandez Deposito cerramos") == true);
        Assert.Contains("ya está en Meta", await acciones.EjecutarAsync(llamada.Tarea!, accesos, default));
        Assert.Equal(["cierre_por_vacaciones"], f.Enviadas);

        // Repetida, sin permiso o con dos cuentas sin decir cuál: no prepara nada.
        Assert.Contains("Ya existe", (await acciones.PrepararAsync("crear_plantilla_whatsapp", args, accesos, true, default)).Llamada.Error);
        f.Numeros.Add(new() { IdNumero = 8, Nombre = "Sucursal", PhoneNumberId = "2", WabaId = "W2", Activo = true });
        Assert.Contains("varios WhatsApp", (await acciones.PrepararAsync("crear_plantillas_basicas_whatsapp", "{}", accesos, true, default)).Llamada.Error);
        f.Permiso = false;
        Assert.Contains("permiso", (await acciones.PrepararAsync("crear_plantillas_basicas_whatsapp", "{}", accesos, true, default)).Llamada.Error);
    }

    [Fact]
    public void LaConsultaDePlantillasSoloSeOfreceAQuienVeConversaciones()
    {
        static bool Tiene(string ruta) => ConsultasIaService.HerramientasDeTareas(null, false, null, null, false, ConsultasIaAccesos.DesdeRutas([ruta]))!
            .Any(x => x!["function"]!["name"]!.GetValue<string>() == PlantillasAccionesAlfi.Ver);
        Assert.True(Tiene("/conversaciones"));
        Assert.False(Tiene("/tickets"));
        Assert.True(PlantillasInicialesService.EstaHabilitado(null));
        Assert.False(PlantillasInicialesService.EstaHabilitado(" n "));
    }

    [Fact]
    public void SinNombreElSaludoSaleSinNombreYNuncaConElTelefono()
    {
        const string hola = "Hola {{1}}, te escribimos de Fernandez.";
        Assert.Equal("Ana", PlantillaNombre.Valor(hola, 1, "", "Ana"));
        Assert.Equal("Ana", PlantillaNombre.Valor(hola, 1, "+54 9 11 5555-0000", "Ana"));
        foreach (var vacio in new[] { null, "", "-", "CONSUMIDOR FINAL", "5491155550000", "+54 9 (11) 5555-0000" })
            Assert.Equal("qué tal", PlantillaNombre.Valor(hola, 1, vacio));
        Assert.Equal("qué tal", PlantillaNombre.Valor("¡Buenas tardes {{ 1 }}! Ya está.", 1, ""));
        // Fuera de un saludo no se inventa nada: se pide.
        Assert.Equal("", PlantillaNombre.Valor("El cliente {{1}} pidió un turno.", 1, ""));
        Assert.Equal("", PlantillaNombre.Valor("Hola {{1}}, viene {{2}} a tu casa.", 2, ""));
        // Las 6 básicas llevan el nombre en el saludo.
        Assert.All(PlantillasInicialesCatalogo.Todas, p => Assert.True(PlantillaNombre.EsSaludo(PlantillasInicialesCatalogo.Compilar(p, "X").CuerpoTexto, 1)));
    }

    [Fact]
    public void LaDeudaYLosDatosVanEnUnRenglon()
    {
        var d = ConversacionesService.DetalleDeudaUnaLinea(150000m, 2, 12, new DateTime(2026, 12, 1));
        Assert.Contains("150.000,00", d);
        Assert.EndsWith("en 2 comprobantes, el más antiguo del 01/12/2026, con 12 días de atraso", d);
        Assert.EndsWith("en 1 comprobante", ConversacionesService.DetalleDeudaUnaLinea(1m, 1, 0, null));
        Assert.Equal(["Alias: X Titular: Y", "", "42"], ConversacionesService.NormalizeTemplateValues(["Alias: X\r\n\tTitular:     Y ", " ", "42"]));
    }

    [Fact]
    public void LaFacturaSinNombreNoSaleConGuion()
    {
        var pl = new ConversacionPlantillaDto { CuerpoTexto = "Hola {{1}}, te enviamos el comprobante {{2}}. Saludos." };
        pl.VariableMappings = new Dictionary<int, string> { [1] = "cliente.nombre", [2] = "factura.detalle" };
        Assert.Equal(["qué tal", "FC 1"], CargaComprobantesService.ValoresWhatsAppComprobante(pl, "", "1", "FC 1", ""));
        Assert.Equal(["Ana", "FC 1"], CargaComprobantesService.ValoresWhatsAppComprobante(pl, "Ana", "1", "FC 1", ""));
    }

    [Fact]
    public void AlfiCargaLaFormaDePagoSinTocarLosDatos()
    {
        Assert.Equal("transferencia al alias MI.EMPRESA, a nombre de Ana", CobranzaAccionesAlfi.Validar(" transferencia al alias MI.EMPRESA,\n a nombre de Ana. "));
        Assert.Throws<InvalidOperationException>(() => CobranzaAccionesAlfi.Validar(" "));
        Assert.Null(CobranzaAccionesAlfi.AvisoCbu("CBU 0170099220000067797370, tel 1155550000"));
        Assert.Contains("tiene 21", CobranzaAccionesAlfi.AvisoCbu("CBU 017009922000006779737"));
        Assert.True(AlfiAcciones.EsAccion(CobranzaAccionesAlfi.CargarFormaPago));
        Assert.DoesNotContain(AlfiAcciones.ParaOpenAi(ConsultasIaAccesos.DesdeRutas(["/conversaciones"])), x => x["function"]!["name"]!.GetValue<string>() == CobranzaAccionesAlfi.CargarFormaPago);
        Assert.Contains("alias o CBU", new PlantillasInicialesResultado { Falta = PlantillasInicialesService.AvisoFormaPago }.Texto());
    }
}
