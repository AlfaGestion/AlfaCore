using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AlfaCore.Models;
using AlfaCore.Services;
using AlfaCore.Services.ConsultasIa;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>
/// Asistente IA (2026-12-15): precios puntuales (por chat o planilla), alta de proveedores y altas sueltas por chat. Sin base.
/// </summary>
public sealed class AsistenteIaPreciosYCuentasTests
{
    private static ConsultasIaTareasService.IndiceValores Indice()
    {
        var i = new ConsultasIaTareasService.IndiceValores();
        i.Agregar(new("100", "COCA COLA 2,25 L", "7790895000997", 1200m, 2000m));
        i.Agregar(new("101", "YERBA PLAYADITO 1 KG", "", 1800m, 3000m));
        i.Agregar(new("102", "ACEITE GIRASOL 900 ML", "", 1500m, 2500m));
        i.Agregar(new("103", "GALLETITAS", "", 300m, 500m));
        i.Agregar(new("104", "GALLETITAS", "", 310m, 520m)); // descripción repetida en la base
        return i;
    }

    private static ConsultasIaTareasService.ValorPedido P(int fila, string codigo, string barra, string desc, decimal precio, decimal costo = 0) =>
        new(fila, codigo, barra, desc, precio, costo);

    [Fact]
    public void Valores_EncuentraPorCodigoBarraODescripcionYListaLoQueNoEncuentra()
    {
        var r = ConsultasIaTareasService.ArmarValores(
        [
            P(1, "100", "", "", 2300),                         // por código
            P(2, "", "", "yerba playadito 1 kg", 3300),         // por descripción exacta, sin importar mayúsculas
            P(3, "7790895000997", "", "", 2400),                // el código de barras en la columna del código (repetido: va el primero)
            P(4, "", "", "GALLETITAS", 600),                     // dos con esa descripción: no elige
            P(5, "999", "", "PRODUCTO NUEVO", 100),              // no existe
            P(6, "102", "", "", 2500),                           // mismo precio: no cambia
            P(7, "", "", "", 0)                                  // renglón vacío
        ], Indice(), veCostos: true, retail: false);

        Assert.Equal(["100", "101"], r.Valores.Select(v => v.Codigo));
        Assert.Equal(2300m, r.Valores[0].Precio);
        Assert.Null(r.Valores[0].Costo);
        Assert.False(r.ConCosto);
        Assert.Equal(4, r.Filas[0].Count);
        Assert.Contains(r.Avisos, a => a.Contains("no se encontraron") && a.Contains("fila 5"));
        Assert.Contains(r.Avisos, a => a.Contains("más de un artículo posible") && a.Contains("GALLETITAS"));
        Assert.Contains(r.Avisos, a => a.Contains("ya tienen ese valor"));
        Assert.Contains(r.Avisos, a => a.Contains("repetían un artículo"));
    }

    [Fact]
    public void Valores_AvisaSaltosBajasYPrecioDebajoDelCosto()
    {
        var r = ConsultasIaTareasService.ArmarValores(
        [
            P(1, "100", "", "", 1200),            // baja y queda debajo del costo nuevo
            P(2, "101", "", "", 9000, 1900),       // triplica: ¿columna equivocada?
        ], Indice(), veCostos: true, retail: false);
        Assert.True(r.ConCosto);
        Assert.Equal(6, r.Filas[0].Count);
        Assert.Contains(r.Avisos, a => a.StartsWith("Revisá") && a.Contains("101"));
        Assert.Contains(r.Avisos, a => a.Contains("bajan de precio"));
        // 100 queda en 1200 con costo 1200: no es menor. Con costo 1300 sí:
        var r2 = ConsultasIaTareasService.ArmarValores([P(1, "100", "", "", 1250, 1300)], Indice(), true, false);
        Assert.Contains(r2.Avisos, a => a.Contains("menor que el costo"));
    }

    [Fact]
    public void Valores_SinPermisoDeCostosORetail_NoTocaLoQueNoCorresponde()
    {
        var sinCostos = ConsultasIaTareasService.ArmarValores([P(1, "100", "", "", 2100, 1300)], Indice(), veCostos: false, retail: false);
        Assert.Null(Assert.Single(sinCostos.Valores).Costo);
        Assert.Contains(sinCostos.Avisos, a => a.Contains("permiso para ver costos"));

        var retail = ConsultasIaTareasService.ArmarValores([P(1, "100", "", "", 2100, 1300)], Indice(), veCostos: true, retail: true);
        var v = Assert.Single(retail.Valores);
        Assert.Null(v.Precio);
        Assert.Equal(1300m, v.Costo);
        Assert.Contains(retail.Avisos, a => a.Contains("Retail"));
    }

    [Fact]
    public void Valores_PorChatUsaLaBusquedaPorPalabrasSiNoHayExacto()
    {
        var indice = Indice();
        var r = ConsultasIaTareasService.ArmarValores([P(0, "la coca", "", "la coca", 2600), P(0, "galle", "", "galle", 700)], indice, true, false,
            p => p.Descripcion == "la coca" ? (indice.Buscar("100", "", "").Articulo, null) : (null, "«galle»: 103 GALLETITAS, 104 GALLETITAS"));
        Assert.Equal("100", Assert.Single(r.Valores).Codigo);
        Assert.Contains(r.Avisos, a => a.Contains("«galle»: 103"));
    }

    [Fact]
    public void PedidosDePlanilla_PideColumnaParaEncontrarYParaElValor()
    {
        var planilla = ConsultasIaPlanilla.Leer("lista.csv", Encoding.UTF8.GetBytes("Codigo;Detalle;Precio\n100;COCA;2.300\n101;YERBA;\"3.300,50\"\n"));
        var (pedidos, error) = ConsultasIaTareasService.PedidosDePlanilla(planilla, "Codigo", "", "Detalle", "Precio", "");
        Assert.Null(error);
        Assert.Equal([2300m, 3300.50m], pedidos.Select(p => p.Precio));
        Assert.Equal(1, pedidos[0].Fila);
        Assert.Contains("precio o del costo", ConsultasIaTareasService.PedidosDePlanilla(planilla, "Codigo", "", "", "", "").Error);
        Assert.Contains("código", ConsultasIaTareasService.PedidosDePlanilla(planilla, "", "", "", "Precio", "").Error);
    }

    [Fact]
    public void Herramientas_PreciosPorChatSiempreConTareasYPorPlanillaSoloConPlanilla()
    {
        static List<string> Nombres(JsonArray a) => a.Select(t => t!["function"]!["name"]!.GetValue<string>()).ToList();
        var sinPlanilla = Nombres(ConsultasIaTareasService.Definiciones(conTareas: true));
        Assert.Contains(ConsultasIaTareasService.PreciosArticulos, sinPlanilla);
        Assert.DoesNotContain(ConsultasIaTareasService.PreciosPlanilla, sinPlanilla);
        Assert.Contains(ConsultasIaTareasService.PreciosPlanilla, Nombres(ConsultasIaTareasService.Definiciones(true, conPlanilla: true)));
        Assert.DoesNotContain(ConsultasIaTareasService.PreciosArticulos, Nombres(ConsultasIaTareasService.Definiciones(conTareas: false)));
        Assert.True(ConsultasIaTareasService.EsTarea(ConsultasIaTareasService.PreciosPlanilla));
        Assert.True(ConsultasIaTareasService.UsaPlanilla(ConsultasIaTareasService.PreciosPlanilla));
        Assert.False(ConsultasIaTareasService.UsaPlanilla(ConsultasIaTareasService.PreciosArticulos));
    }

    [Fact]
    public void Cuentas_SoloOfreceLoQueElUsuarioPuede()
    {
        static List<string> Nombres(IEnumerable<JsonObject> a) => a.Select(t => t["function"]!["name"]!.GetValue<string>()).ToList();
        var soloClientes = ConsultasIaClientesTareas.Definiciones(new(true, false), conPlanilla: true).ToList();
        Assert.Equal([ConsultasIaClientesTareas.Herramienta, ConsultasIaClientesTareas.HerramientaChat], Nombres(soloClientes));
        var chat = soloClientes.Last()["function"]!["parameters"]!["properties"]!["tipo"]!["enum"]!.AsArray().Select(x => x!.GetValue<string>());
        Assert.Equal(["cliente"], chat);

        Assert.Equal([ConsultasIaClientesTareas.HerramientaProveedores, ConsultasIaClientesTareas.HerramientaChat],
            Nombres(ConsultasIaClientesTareas.Definiciones(new(false, true), conPlanilla: true)));
        Assert.Equal([ConsultasIaClientesTareas.HerramientaChat], Nombres(ConsultasIaClientesTareas.Definiciones(new(true, true), conPlanilla: false)));
        Assert.Empty(ConsultasIaClientesTareas.Definiciones(new(false, false), conPlanilla: true));

        Assert.Contains("No podés dar de alta proveedores", ConsultasIaClientesTareas.Reglas(new(true, false)));
        Assert.Contains("no podés dar de alta clientes ni proveedores", ConsultasIaClientesTareas.Reglas(new(false, false)));
        Assert.Contains("preparar_alta_cuentas", ConsultasIaService.PromptSistema(true, DateTime.Today, null, clientes: true, proveedores: true));
        Assert.Contains("preparar_precios_articulos", ConsultasIaService.PromptSistema(true, DateTime.Today, null, tareas: true));
    }

    [Fact]
    public void Cuentas_ElChatSeLeeComoUnaFilaDePlanilla()
    {
        var args = JsonDocument.Parse("""
            {"tipo":"proveedor","cuentas":[{"razon_social":"Distribuidora Norte","documento":"30-71234567-1","calle":"Ruta 9 km 5","numero":"","localidad":"Funes",
             "provincia":"Santa Fe","codigo_postal":"","condicion_iva":"RI","telefono":"","email":"","contacto":"Marta"}]}
            """).RootElement;
        var it = Assert.Single(ConsultasIaClientesTareas.ItemsDelChat(args));
        Assert.Equal("Distribuidora Norte", it.RazonSocial);
        Assert.Equal("30-71234567-1", it.Documento);
        Assert.Equal("Marta", it.Contacto);

        var muchos = JsonDocument.Parse("{\"tipo\":\"cliente\",\"cuentas\":[" + string.Join(",", Enumerable.Range(0, 21).Select(_ => "{\"razon_social\":\"x\"}")) + "]}").RootElement;
        Assert.Throws<InvalidOperationException>(() => ConsultasIaClientesTareas.ItemsDelChat(muchos));
    }

    [Fact]
    public async Task Cuentas_ProveedorSinPermiso_NoSePrepara()
    {
        var menu = Proxy<IMenuService>((m, a) => m.Name == nameof(IMenuService.GetNodeByRouteAsync)
            ? Task.FromResult<ShellMenuNodeDto?>((string)a![0]! == ConsultasIaClientesTareas.RutaClientes ? new ShellMenuNodeDto() : null) : null);
        var s = new ConsultasIaClientesTareas(menu, Proxy<ICuentasComercialesService>());
        var (_, llamada) = await s.PrepararAsync(ConsultasIaClientesTareas.HerramientaChat, null,
            """{"tipo":"proveedor","cuentas":[{"razon_social":"X","documento":"20111111112"}]}""");
        Assert.Contains("no tiene acceso a Proveedores", llamada.Error);
        Assert.Null(llamada.Tarea);
        Assert.Equal(new ConsultasIaClientesTareas.Permitidos(true, false), await s.PermitidosAsync());
    }

    private static T Proxy<T>(Func<MethodInfo, object?[]?, object?>? h = null) where T : class
    {
        var p = DispatchProxy.Create<T, CargaComprobantesUiTests.EventOnlyProxy>();
        ((CargaComprobantesUiTests.EventOnlyProxy)(object)p).Handler = h;
        return p;
    }
}
