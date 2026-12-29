using System.Text.RegularExpressions;
using AlfaCore.Models;
using AlfaCore.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>Asistente Alfa, la burbuja de ayuda (2026-12-11): guías, configuración y botones marcados.</summary>
public sealed class AsistenteBurbujaTests
{
    [Fact]
    public void CadaGuiaCitaUnArticuloRealDelManual()
    {
        foreach (var guia in AyudaGuias.Todas)
        {
            var manual = AyudaManuales.Obtener(guia.Tema);
            Assert.Equal(guia.Tema, manual.Tema.Clave);
            Assert.Contains(manual.Articulos, a => a.Id == guia.Articulo);
            foreach (var otro in guia.TambienPara ?? [])
                Assert.Contains(manual.Articulos, a => a.Id == otro);
            if (guia.Entrevista is not null) Assert.NotNull(AyudaEntrevistas.Obtener(guia.Entrevista));
        }
    }

    [Fact]
    public void CadaGuiaEmpiezaLlevandoASuPantallaYTerminaConTexto()
    {
        foreach (var guia in AyudaGuias.Todas)
        {
            Assert.Equal(guia.Ruta, guia.Pasos[0].Ruta);
            Assert.True(guia.Pasos[^1].Ruta is null && guia.Pasos[^1].Selector is null, guia.Clave);
        }
        Assert.Equal(AyudaGuias.Todas.Count, AyudaGuias.Todas.Select(g => g.Clave).Distinct().Count());
    }

    [Theory]
    [InlineData("directa", "src/AlfaCore/Components/Pages/VentasCargaComprobantes.razor")]
    [InlineData("cobrar", "src/AlfaCore/Components/Pages/Cobranzas.razor")]
    [InlineData("nuevo", "src/AlfaCore/Components/Shared/ArticulosPage.razor")]
    public void LosBotonesQueIluminaLaGuiaExisten(string key, string archivo)
    {
        Assert.Contains(AyudaGuias.Todas.SelectMany(g => g.Pasos), p => p.Selector == $"[data-ayuda='{key}']");
        Assert.Contains($"Key = \"{key}\"", File.ReadAllText(Path.Combine(FindRepoRoot(), archivo)), StringComparison.Ordinal);
    }

    [Fact]
    public void CadaSelectorDeLasGuiasEstaEnAlgunaPantalla()
    {
        var pantallas = Directory.GetFiles(Path.Combine(FindRepoRoot(), "src", "AlfaCore", "Components"), "*.razor", SearchOption.AllDirectories)
            .Select(File.ReadAllText).ToArray();
        foreach (var paso in AyudaGuias.Todas.SelectMany(g => g.Pasos).Where(p => p.Selector is not null))
        {
            var clave = Regex.Match(paso.Selector!, @"^\[data-ayuda='([^']+)'\]$").Groups[1].Value;
            Assert.False(string.IsNullOrEmpty(clave), paso.Selector);
            // data-ayuda="clave" escrito en la pantalla, o la Key de un botón de la barra de arriba, o calculado ("…" ? "clave").
            Assert.Contains(pantallas, t => t.Contains($"\"{clave}\"", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void LaBarraDeArribaMarcaCadaBotonConSuKey()
    {
        var raiz = FindRepoRoot();
        foreach (var archivo in new[] { "MainPageHeader.razor", "ModuleListToolbar.razor" })
            Assert.Contains("data-ayuda=\"@(string.IsNullOrWhiteSpace(action.Key) ? null : action.Key)\"",
                File.ReadAllText(Path.Combine(raiz, "src", "AlfaCore", "Components", "Shared", archivo)), StringComparison.Ordinal);
        Assert.Matches(new Regex("class=\"compra-soltar[^>]*data-ayuda=\"soltar-comprobante\""),
            File.ReadAllText(Path.Combine(raiz, "src", "AlfaCore", "Components", "Pages", "ComprasCarga.razor")));
    }

    [Fact]
    public void SinConfiguracionLaBurbujaSoloSeOcultaEnLaBandejaDeConversaciones()
    {
        var config = AsistenteAyudaService.Desde(new Dictionary<string, string>());
        Assert.True(config.Habilitada);
        Assert.Equal("", config.SoporteWhatsapp);
        Assert.False(config.OcultaEn("https://x/ventas/punto-venta/mostrador"));
        Assert.True(config.OcultaEn("https://x/alfanet/4264/conversaciones?id=3"));
        Assert.False(config.OcultaEn("https://x/alfanet/4264/conversaciones/configuracion?seccion=canales"));
        Assert.False(config.OcultaEn("https://x/ventas/carga-comprobantes"));
        Assert.False(config.OcultaEn("https://x/conversaciones-informe"));
    }

    [Fact]
    public void LaConfiguracionSeLeeDeTaConfiguracion()
    {
        var config = AsistenteAyudaService.Desde(new Dictionary<string, string>
        {
            [AsistenteAyudaService.ClaveHabilitada] = "n",
            [AsistenteAyudaService.ClaveRutasOcultas] = "/compras ; /stock/",
            [AsistenteAyudaService.ClaveSoporteWhatsapp] = "+54 9 11 1234-5678"
        });
        Assert.False(config.Habilitada);
        Assert.Equal("5491112345678", config.SoporteWhatsapp);
        Assert.Equal(["/compras", "/stock"], config.RutasOcultas);
        Assert.False(config.OcultaEn("/ventas/punto-venta"));
    }

    [Fact]
    public void LaGuiaReconoceElPasoDeGuardarDeCadaTareaQueGraba()
    {
        // Ese paso espera a ver si se guardó: si quedó algo en rojo, la guía no sigue hasta "¡Listo!".
        foreach (var clave in new[] { "articulo", "cliente-nuevo", "ticket-nuevo", "parte-nuevo", "cotizacion-nueva", "punto-venta-nuevo", "salon-nuevo" })
        {
            var guia = AyudaGuias.Obtener(clave)!;
            Assert.True(guia.Pasos.Any(AlfaCore.Components.Shared.AsistenteBurbuja.EsGuardar), $"{clave}: no reconoce su «Guardar»");
            Assert.False(AlfaCore.Components.Shared.AsistenteBurbuja.EsGuardar(guia.Pasos[^1]));
        }
    }

    [Fact]
    public void CadaRubroDeLaPaginaDeVentaTieneSuRecorridoYCadaTareaSuGuia()
    {
        Assert.All(VentaRubrosCatalogo.Familias, f => Assert.NotNull(AyudaRecorridos.Obtener(f.Clave)));
        Assert.All(AyudaRecorridos.Todos, r =>
        {
            Assert.InRange(r.Tareas.Count, 3, 5);
            // Lo que hay que armar antes (el punto de venta) es otra tarea del mismo recorrido, y va antes.
            Assert.All(r.Tareas.Where(t => t.Requiere is not null), t =>
                Assert.True(r.Tareas.TakeWhile(x => x != t).Any(x => x.Clave == t.Requiere), $"{r.Familia}/{t.Clave}: requiere {t.Requiere}, que no está antes"));
            Assert.Equal(r.Tareas.Count, r.Tareas.Select(t => t.Clave).Distinct().Count());
            Assert.All(r.Tareas, t =>
            {
                if (t.Guia is { } clave)
                {
                    var guia = AyudaGuias.Obtener(clave);
                    Assert.True(guia is not null, $"{r.Familia}/{t.Clave}: no existe la guía {clave}");
                    // Cortas, pero con todas las casillas que la pantalla pide para guardar: una guía que termina
                    // en "Revisá los datos" es peor que una con dos pasos más (2026-12-15, alta de cliente).
                    Assert.True(guia!.Pasos.Count(p => p.Ruta is null) <= 9, $"{clave} tiene demasiados pasos");
                }
                else
                {
                    Assert.True(AyudaManuales.Obtener(t.Tema!).Articulos.Any(a => a.Id == t.Articulo), $"{r.Familia}/{t.Clave}: no existe {t.Tema}/{t.Articulo}");
                }
            });
        });
    }

    [Fact]
    public void LasTareasDelSalonEntranPorLaTarjetaDelSalonYNoPorLosQr()
    {
        var menu = new[] { new ShellMenuSearchItemDto { RutaWeb = "/ventas/punto-venta", ModuloNombre = "Ventas", Nombre = "Punto de venta" } };
        var guia = AyudaGuias.Automatica(new AyudaFuente("salon", "abrir-una-mesa", "", ""), menu);
        Assert.Equal("/ventas/punto-venta", guia?.Ruta);
        Assert.Equal("[data-ayuda='punto-venta-salon']", guia!.Pasos[1].Selector);
    }

    [Fact]
    public void ElRubroDeLaBaseSeTraduceASuFamilia()
    {
        var grupo = new RubroDto { IdRubro = 1, Clave = "grupo-comercio" };
        var hijo = new RubroDto { IdRubro = 2, Clave = "ferreterias", IdPadre = 1 };
        var otro = new RubroDto { IdRubro = 3, Clave = "grupo-industria" };
        var todos = new[] { grupo, hijo, otro };
        Assert.Equal("COMERCIO", AlfaCore.Services.Rubros.RubrosService.Familia(grupo, todos));
        Assert.Equal("COMERCIO", AlfaCore.Services.Rubros.RubrosService.Familia(hijo, todos));
        Assert.Null(AlfaCore.Services.Rubros.RubrosService.Familia(otro, todos));
    }

    [Fact]
    public void ConVariosArticulosDelMismoManualGanaLaGuiaEscritaAMano()
    {
        var respuesta = new AyudaRespuesta("Para vender…", [
            new AyudaFuente("mostrador", "antes-de-empezar", "Antes de empezar", ""),
            new AyudaFuente("mostrador", "cobrar", "Cobrar", "")]);
        var menu = new[] { new ShellMenuSearchItemDto { RutaWeb = "/ventas/punto-venta", ModuloNombre = "Ventas", Nombre = "Punto de venta" },
            new ShellMenuSearchItemDto { RutaWeb = "/ventas/puntos-venta", ModuloNombre = "Ventas", Nombre = "Puntos de venta" } };
        Assert.Equal("vender-mostrador", AyudaGuias.ParaRespuesta(respuesta, menu)?.Clave);
    }

    [Fact]
    public void PresupuestoConElAsistenteIa_LaGuiaEntraAlAsistenteYNoASuConfiguracion()
    {
        var menu = new[] { new ShellMenuSearchItemDto { RutaWeb = "/consultas-ia", ModuloNombre = "Asistente IA", Nombre = "Asistente IA" },
            new ShellMenuSearchItemDto { RutaWeb = "/consultas-ia/configuracion", ModuloNombre = "Asistente IA", Nombre = "Configuración" } };
        var guia = AyudaGuias.ParaRespuesta(new AyudaRespuesta("…", [new AyudaFuente("consultas-ia", "preparar-un-presupuesto", "x", "")]), menu);
        Assert.Equal("/consultas-ia", guia?.Ruta);
    }

    [Theory]
    [InlineData("mostrador", "anular-una-venta-o-hacer-una-devolucion", "/ventas/punto-venta", "anular-venta")]
    [InlineData("ventas", "anular-una-factura-o-una-venta-hecha-mal", "/ventas/carga-comprobantes", "anular-factura")]
    [InlineData("ventas", "mandar-una-factura-por-whatsapp-o-por-mail", "/ventas/carga-comprobantes/visor", "factura-whatsapp")]
    [InlineData("seguridad", "cambiar-la-contrasena-de-un-usuario", "/usuarios", "cambiar-clave")]
    public void LosTemasNuevosDelManualTienenSuGuia(string tema, string articulo, string ruta, string clave)
    {
        var menu = new[] { new ShellMenuSearchItemDto { RutaWeb = ruta, ModuloNombre = "M", Nombre = "Pantalla" } };
        Assert.Equal(clave, AyudaGuias.ParaRespuesta(new AyudaRespuesta("…", [new AyudaFuente(tema, articulo, "x", "")]), menu)?.Clave);
    }

    [Fact]
    public void GuiameSoloSiLaRespuestaCitaElArticuloYElUsuarioTieneLaPantalla()
    {
        var respuesta = new AyudaRespuesta("Entrá a Ventas…", [
            new AyudaFuente("ventas-modulo", "otra-cosa", "x", ""),
            new AyudaFuente("ventas", "comprobante-directo", "Comprobante directo", "")]);
        var conPantalla = new[] { new ShellMenuSearchItemDto { RutaWeb = "/ventas/carga-comprobantes", ModuloNombre = "Ventas", Nombre = "Carga de comprobantes" } };

        Assert.Equal("facturar", AyudaGuias.ParaRespuesta(respuesta, conPantalla)?.Clave);
        Assert.Null(AyudaGuias.ParaRespuesta(respuesta, []));
        // Otro artículo no usa la guía de facturar: a lo sumo la que se arma con su propio texto.
        Assert.NotEqual("facturar", AyudaGuias.ParaRespuesta(new AyudaRespuesta("…", [new AyudaFuente("ventas", "ver-comprobantes", "x", "")]), conPantalla)?.Clave);
    }

    // "Igual no me guía" (2026-12-11): sin guía escrita a mano, se arma con el artículo del manual.
    [Fact]
    public void SinGuiaEscritaSeArmaConElManual()
    {
        var menu = new[] { new ShellMenuSearchItemDto { RutaWeb = "/crm", ModuloNombre = "CRM", Nombre = "CRM oportunidades" } };
        var crm = new AyudaFuente("crm", "crear-y-trabajar-una-oportunidad", "Crear y trabajar una oportunidad", "");
        var guia = AyudaGuias.Automatica(crm, menu);
        Assert.NotNull(guia);
        Assert.Equal("/crm", guia!.Pasos[0].Ruta);
        Assert.Equal("Entrá a CRM → CRM oportunidades.", guia.Pasos[0].Texto);
        Assert.Equal(("plus-circle", "Nueva oportunidad"), (guia.Pasos[1].Icono, guia.Pasos[1].Etiqueta));
        Assert.True(guia.Pasos[^1].Ruta is null && guia.Pasos[^1].Etiqueta is null);
        // Sin la pantalla en el menú, no hay guía.
        Assert.Null(AyudaGuias.Automatica(crm, []));
        Assert.Equal("auto:crm/crear-y-trabajar-una-oportunidad", AyudaGuias.ParaRespuesta(new AyudaRespuesta("…", [crm]), menu)?.Clave);
    }

    [Fact]
    public void LaGuiaNoLlevaAPantallasSinBurbuja()
    {
        var menu = new[] {
            new ShellMenuSearchItemDto { RutaWeb = "/conversaciones", ModuloNombre = "Conversaciones", Nombre = "Conversaciones" },
            new ShellMenuSearchItemDto { RutaWeb = "/crm", ModuloNombre = "CRM", Nombre = "CRM oportunidades" } };
        var desdeConversacion = AyudaManuales.Obtener("conversaciones").Articulos
            .First(a => a.Contenido.Contains("Crear oportunidad de CRM desde esta conversación"));
        var respuesta = new AyudaRespuesta("…", [
            new AyudaFuente("conversaciones", desdeConversacion.Id, desdeConversacion.Titulo, ""),
            new AyudaFuente("crm", "crear-y-trabajar-una-oportunidad", "Crear y trabajar una oportunidad", "")]);
        Assert.Equal("/crm", AyudaGuias.ParaRespuesta(respuesta, menu, AsistenteConfig.PorDefecto.OcultaEn)?.Ruta);
    }

    [Fact]
    public void LaGuiaSigueLosPasosNumeradosDelManual()
    {
        var pasos = AyudaGuias.PasosDelManual("- [[bi:pencil]] **Abrir** la ficha.\n1. Hacé doble clic en la fila.\n2. Tocá [[bi:floppy]] (**Guardar**).");
        Assert.Equal(2, pasos.Count);
        Assert.Equal("Hacé doble clic en la fila.", pasos[0].Texto);
        Assert.Null(pasos[0].Etiqueta);
        Assert.Equal(("floppy", "Guardar", "Tocá (Guardar)."), (pasos[1].Icono, pasos[1].Etiqueta, pasos[1].Texto));
        Assert.Equal("Con el botón al lado del CUIT se consulta ARCA.", AyudaGuias.TextoPaso("5. Con [[bi:search]] al lado del CUIT se consulta ARCA."));
        Assert.Equal("La prioridad va con las estrellas.", AyudaGuias.TextoPaso("3. La prioridad va con las estrellas [[bi:star]]."));
        Assert.Equal("Guardar", AyudaGuias.PasosDelManual("1. Pulsá **Guardar**.")[0].Etiqueta);
        // Sin pasos numerados, los botones que nombra.
        Assert.Equal("Abrir", Assert.Single(AyudaGuias.PasosDelManual("- [[bi:pencil]] **Abrir** la ficha.")).Etiqueta);
    }

    [Fact]
    public void CambiarElPrecioDeUnArticuloTieneGuia()
    {
        var menu = new[] { new ShellMenuSearchItemDto { RutaWeb = "/articulos", ModuloNombre = "Archivos", SeccionNombre = "Maestros", Nombre = "Artículos" } };
        var guia = AyudaGuias.Automatica(new AyudaFuente("archivos", "cambiar-el-precio-de-un-articulo", "x", ""), menu);
        Assert.NotNull(guia);
        Assert.Equal("/articulos", guia!.Ruta);
        Assert.Contains("doble clic", guia.Pasos[1].Texto);
        Assert.Equal("Precios", guia.Pasos[2].Etiqueta);
        Assert.Equal("Guardar", guia.Pasos[^2].Etiqueta);
    }

    [Fact]
    public void AltaDeClienteMarcaCadaCasillaDeAUna()
    {
        var menu = new[] { new ShellMenuSearchItemDto { RutaWeb = "/clientes", ModuloNombre = "Archivos", SeccionNombre = "Maestros", Nombre = "Clientes" } };
        var guia = AyudaGuias.Automatica(new AyudaFuente("archivos", "dar-de-alta-un-cliente", "x", ""), menu);
        Assert.NotNull(guia);
        var etiquetas = guia!.Pasos.Select(p => p.Etiqueta).Where(e => e is not null).ToList();
        Assert.True(etiquetas.IndexOf("Razón social") < etiquetas.IndexOf("Teléfono"));
        Assert.True(etiquetas.IndexOf("Teléfono") < etiquetas.IndexOf("Email"));
        Assert.Equal("Guardar", guia.Pasos[^2].Etiqueta);
        var telefono = guia.Pasos.Single(p => p.Etiqueta == "Teléfono");
        Assert.True(telefono.Parte);
        Assert.True(telefono.Opcional);
        Assert.Contains("Teléfono y Email", telefono.Texto);
        // La primera de cada línea espera a que aparezca (la ficha se abre después de tocar «Nuevo cliente»).
        Assert.False(guia.Pasos.Single(p => p.Etiqueta == "Carga de datos").Opcional);
        Assert.True(guia.Pasos.Count <= AyudaGuias.MaximoPasos + 2);
    }

    [Fact]
    public void UnCaminoDeMenuEnNegritaNoEsUnaCasilla()
    {
        Assert.Empty(AyudaGuias.Marcas("1. En **Archivos → Artículos**, buscá el artículo."));
        Assert.Equal(new (string?, string)[] { ("floppy", "Guardar"), (null, "Email") },
            AyudaGuias.Marcas("Tocá [[bi:floppy]] **Guardar** y revisá **Email** y **Email**."));
    }

    [Fact]
    public void LoQueVaEntreParentesisEsUnaAlternativaYNoUnPaso()
    {
        Assert.Equal(new (string?, string)[] { (null, "Cliente") },
            AyudaGuias.Marcas("2. Elegí el **Cliente** (**Buscar cliente existente**, o [[bi:pencil]] **Cambiar** para reemplazarlo)."));
        // Pegado al ícono, el paréntesis es el nombre del botón.
        Assert.Equal(new (string?, string)[] { ("graph-up-arrow", "Crear oportunidad") },
            AyudaGuias.Marcas("1. Tocá [[bi:graph-up-arrow]] (**Crear oportunidad**)."));
    }

    [Fact]
    public void LosBotonesQueSoloSeDescribenNoSonPasos()
    {
        var ventas = AyudaManuales.Temas.SelectMany(t => AyudaManuales.Obtener(t.Clave).Articulos).First(a => a.Titulo == "Inicio de Ventas (tablero)");
        Assert.Empty(AyudaGuias.Botones(ventas.Contenido));
        Assert.Empty(AyudaGuias.Botones("Los filtros están arriba. Con [[bi:file-earmark-excel]] **Excel** bajás la solapa completa."));
        Assert.Equal(new[] { "Nuevo" }, AyudaGuias.Botones("Arriba está la lista. Tocá [[bi:plus]] **Nuevo** para cargar uno.").Select(b => b.Etiqueta));
    }

    [Fact]
    public void SoloLaPrimeraOracionDelPasoSeIlumina()
    {
        // Lo que sigue es aclaración: la guía no tiene que pedir tocar Cancelar.
        Assert.Equal(new (string?, string)[] { (null, "Grabar") },
            AyudaGuias.Marcas("5. Tocá **Grabar** (arriba a la izquierda). El sistema graba. [[bi:x-circle]] **Cancelar** descarta la carga."));
    }

    [Fact]
    public void LaEntrevistaDeWhatsappNoTieneCaminosSinSalida()
    {
        foreach (var e in AyudaEntrevistas.Todas)
        {
            var manual = AyudaManuales.Obtener(e.Tema);
            Assert.NotNull(e.Pregunta(e.Primera));
            var alcanzadas = new HashSet<string> { e.Primera };
            foreach (var p in e.Preguntas)
            foreach (var o in p.Opciones)
            {
                // Cada respuesta lleva a algo: otra pregunta, la guía, soporte o un mensaje final.
                Assert.True(o.Siguiente is not null || o.Empezar || o.Soporte || o.Respuesta is not null, $"{p.Clave}: {o.Texto}");
                if (o.Siguiente is not null) { Assert.NotNull(e.Pregunta(o.Siguiente)); alcanzadas.Add(o.Siguiente); }
                if (o.Articulo is not null) Assert.Contains(manual.Articulos, a => a.Id == o.Articulo);
            }
            Assert.Equal(e.Preguntas.Select(p => p.Clave).OrderBy(x => x), alcanzadas.OrderBy(x => x));
            Assert.Contains(e.Preguntas.SelectMany(p => p.Opciones), o => o.Empezar);
        }
    }

    [Fact]
    public void ComoConectoWhatsappOfreceLaEntrevista()
    {
        var menu = new[] { new ShellMenuSearchItemDto { RutaWeb = "/conversaciones/configuracion", ModuloNombre = "Conversaciones", SeccionNombre = "Módulo principal", Nombre = "Configuración" } };
        foreach (var articulo in new[] { "vincular-whatsapp-business-a-alfacore", "activacion-de-chip-y-configuracion-de-whatsapp-business" })
        {
            var guia = AyudaGuias.ParaRespuesta(new AyudaRespuesta("…", [new AyudaFuente("conversaciones", articulo, "x", "")]), menu, AsistenteConfig.PorDefecto.OcultaEn);
            Assert.Equal("whatsapp", guia?.Clave);
            Assert.Equal("whatsapp", guia!.Entrevista);
        }
        // Sin permiso para configurar Conversaciones no hay guía (la respuesta dice que lo pida al administrador).
        Assert.Null(AyudaGuias.ParaRespuesta(new AyudaRespuesta("…", [new AyudaFuente("conversaciones", "vincular-whatsapp-business-a-alfacore", "x", "")]), [], AsistenteConfig.PorDefecto.OcultaEn));
    }

    // 2026-12-28: "¿cómo conecto mi instagram?" terminaba en "no encontré documentación".
    [Theory]
    [InlineData("como conecto mi instagram?", "conectar-instagram", "instagram")]
    [InlineData("quiero vincular el facebook del negocio", "conectar-facebook-messenger", "facebook")]
    public void ConectarInstagramYFacebookEstanEnElManualYTienenGuia(string pregunta, string articulo, string clave)
    {
        // Las mismas que le llegan a la IA (las 4 primeras).
        Assert.Contains(AyudaIaService.Recuperar(pregunta, "").Take(4), f => f.Id == "conversaciones/" + articulo);
        var menu = new[] { new ShellMenuSearchItemDto { RutaWeb = "/conversaciones/configuracion", ModuloNombre = "Conversaciones", Nombre = "Configuración" } };
        var guia = AyudaGuias.ParaRespuesta(new AyudaRespuesta("…", [new AyudaFuente("conversaciones", articulo, "x", "")]), menu, AsistenteConfig.PorDefecto.OcultaEn);
        Assert.Equal(clave, guia?.Clave);

        var vuelta = $"https://x/ALFANET/4264/conversaciones/configuracion?seccion=canales&subseccion={clave}&meta_conexion=abc";
        Assert.Equal("[data-ayuda='confirmar-canal']", guia!.Pasos[AyudaGuias.PasoAlVolver(guia, vuelta)!.Value].Selector);
        Assert.Null(AyudaGuias.PasoAlVolver(guia, vuelta.Replace("&meta_conexion=abc", "")));
        Assert.Null(AyudaGuias.PasoAlVolver(guia, vuelta.Replace("subseccion=" + clave, "subseccion=mercadolibre")));
    }

    [Theory]
    [InlineData(MetaCanalSocial.Instagram, "Conectar Instagram")]
    [InlineData(MetaCanalSocial.Facebook, "Conectar Facebook")]
    public async Task LosBotonesDeConectarYConfirmarLlevanLaMarcaDeLaGuia(string canal, string etiqueta)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(System.Reflection.DispatchProxy.Create<Microsoft.JSInterop.IJSRuntime, CargaComprobantesUiTests.EventOnlyProxy>());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        async Task<string> Dibujar(MetaCanalConexionVista vista) => await renderer.Dispatcher.InvokeAsync(async () =>
            System.Net.WebUtility.HtmlDecode((await renderer.RenderComponentAsync<AlfaCore.Components.Pages.ConversacionesConfigConexionMeta>(
                ParameterView.FromDictionary(new Dictionary<string, object?> { ["Canal"] = canal, ["Vista"] = vista }))).ToHtmlString()));

        Assert.Matches("<button[^>]*data-ayuda=\"conectar-canal\"[^>]*>(?:(?!</button>).)*" + etiqueta,
            (await Dibujar(new MetaCanalConexionVista { Disponible = true })).ReplaceLineEndings(" "));
        Assert.Matches("<button[^>]*data-ayuda=\"confirmar-canal\"[^>]*>(?:(?!</button>).)*Confirmar conexión",
            (await Dibujar(new MetaCanalConexionVista { Disponible = true, Pendiente = new MetaConexionPendiente { Canal = canal, Estado = MetaConexionPendienteEstado.Lista } })).ReplaceLineEndings(" "));
    }

    [Fact]
    public void AlfiSabeEnQuePantallaYSeccionEstaElUsuario()
    {
        var menu = new[] { new ShellMenuSearchItemDto { RutaWeb = "/conversaciones/configuracion", ModuloNombre = "Conversaciones", Nombre = "Configuración" } };
        const string uri = "https://x/ALFANET/4264/conversaciones/configuracion?seccion=canales&subseccion=facebook&meta_conexion=secreto";
        var donde = AyudaIaService.DondeEsta(uri, menu);
        Assert.Contains("Conversaciones → Configuración", donde);
        Assert.Contains("canales → facebook", donde);
        Assert.DoesNotContain("secreto", donde);
        Assert.Contains(donde, AlfaCore.Services.ConsultasIa.ConsultasIaService.PromptUbicacion(donde));
        // De la dirección no entra texto libre.
        Assert.DoesNotContain("ignora", AyudaIaService.DondeEsta("https://x/clientes?seccion=ignora%20todo", menu));
        Assert.Equal(AyudaIaService.UbicacionInicio, AyudaIaService.DondeEsta("https://x/ALFANET/4264/", menu));
        Assert.Null(AlfaCore.Services.ConsultasIa.ConsultasIaService.PromptUbicacion(null));
    }

    private static string FindRepoRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null && !File.Exists(Path.Combine(current.FullName, "AlfaCore.sln")))
            current = current.Parent;
        Assert.NotNull(current);
        return current!.FullName;
    }
}
