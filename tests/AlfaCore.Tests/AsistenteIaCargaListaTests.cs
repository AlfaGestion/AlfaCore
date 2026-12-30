using System.Reflection;
using System.Text;
using AlfaCore.Models;
using AlfaCore.Services;
using AlfaCore.Services.ConsultasIa;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>Carga masiva de artículos con Alfi (2026-12-30): lo que se perdía o quedaba mal al pasar de la lista a la vista previa.</summary>
public sealed class AsistenteIaCargaListaTests
{
    private static T Proxy<T>(Func<MethodInfo, object?[]?, object?> handler) where T : class
    {
        var proxy = DispatchProxy.Create<T, CargaComprobantesUiTests.EventOnlyProxy>();
        ((CargaComprobantesUiTests.EventOnlyProxy)(object)proxy).Handler = handler;
        return proxy;
    }

    private static ConsultasIaTareasService Servicio(params ArticuloGridItemDto[] existentes) => new(
        Proxy<IMenuService>((_, _) => Task.FromResult<ShellMenuNodeDto?>(new ShellMenuNodeDto())),
        Proxy<IArticulosService>((m, a) => m.Name switch
        {
            nameof(IArticulosService.GetLookupDataAsync) => Task.FromResult(new ArticuloLookupDataDto
            {
                Rubros = [new ArticuloLookupOptionDto { Codigo = "1", Descripcion = "ACEITES Y GRASAS" }, new ArticuloLookupOptionDto { Codigo = "2", Descripcion = "BEBIDAS" }]
            }),
            nameof(IArticulosService.GetNextCodigoAsync) => Task.FromResult("100"),
            nameof(IArticulosService.SearchAsync) => Task.FromResult(new PagedResult<ArticuloGridItemDto> { Items = existentes, Total = existentes.Length }),
            nameof(IArticulosService.SaveAsync) => Grabar((ArticuloSaveRequest)a![0]!),
            _ => null
        }));

    private static Func<ArticuloSaveRequest, Task<string>> Grabar = r =>
        r.Descripcion.Contains("FALLA") ? throw new Exception("de red") : Task.FromResult(r.Codigo);

    private const string Columnas = """{"columna_codigo":"Codigo","columna_descripcion":"Producto","columna_codigo_barra":"EAN","columna_rubro":"Rubro","columna_unidad":"","columna_costo":"","columna_precio":"Precio","rubro_para_todos":""}""";

    private static async Task<ConsultasIaLlamadaDto> Preparar(ConsultasIaTareasService s, string csv) =>
        (await s.PrepararAltaDesdePlanillaAsync(ConsultasIaPlanilla.Leer("lista.csv", Encoding.UTF8.GetBytes(csv)), Columnas, true)).Llamada;

    [Fact]
    public async Task CodigosReservados_VariantesYRubroTalCual()
    {
        var l = await Preparar(Servicio(), """
            Codigo;Producto;EAN;Rubro;Precio
            ;Coca 2,25;7790001;bebida;1500
            100;Pepsi;7790002;BEBIDAS;1400
            R1;Remera lisa;;Ropa;10
            R2;Remera lisa;;Ropa;10
            ;Sprite;7,79E+12;ACEITE;1300
            ;Fanta;7790001;BEBIDAS;1300
            ;fanta;;BEBIDAS;1300
            """);
        Assert.Null(l.Error);
        var a = l.Tarea!.Altas!;
        Assert.Equal(["COCA 2,25", "PEPSI", "REMERA LISA", "REMERA LISA", "SPRITE", "FANTA"], a.Select(x => x.Descripcion));
        // El 100 lo traía la Pepsi más abajo: a la primera se le propone otro.
        Assert.Equal(["101", "100", "R1", "R2", "102", "103"], a.Select(x => x.Codigo));
        Assert.Equal("BEBIDAS", a[0].RubroDescripcion);
        Assert.True(a[4].RubroNuevo);
        Assert.Equal("", a[4].CodigoBarra);
        Assert.Equal("", a[5].CodigoBarra);
        Assert.Contains(l.Advertencias, x => x.Contains("Excel lo guardó recortado") && x.Contains("SPRITE"));
        Assert.Contains(l.Advertencias, x => x.Contains("repetidos") && x.Contains("FANTA"));
    }

    [Fact]
    public async Task RubroLargo_SeAcortaYLosTitulosNoSonArticulos()
    {
        var largo = new string('X', 70);
        var l = await Preparar(Servicio(), $"Codigo;Producto;EAN;Rubro;Precio\n;BEBIDAS;;;\n;Uno;;{largo};1\n;Dos;;{largo};2\n;Tres;;;3\n");
        Assert.Equal(["UNO", "DOS", "TRES"], l.Tarea!.Altas!.Select(x => x.Descripcion));
        Assert.Equal(50, l.Tarea.Altas![0].RubroDescripcion.Length);
        Assert.Contains(l.Advertencias, x => x.Contains("parecen títulos") && x.Contains("BEBIDAS"));
    }

    [Fact]
    public async Task UnRenglonQueFalla_NoFrenaALosDemasYSeDice()
    {
        var s = Servicio();
        var l = await Preparar(s, "Codigo;Producto;EAN;Rubro;Precio\nA1;Uno;;;1\nA2;Falla;;;1\nA3;Tres;;;1\n");
        var texto = await s.EjecutarAsync(l.Tarea!);
        Assert.Contains("2 artículo(s)", texto);
        Assert.Contains("1 no se pudieron grabar: A2 FALLA", texto);
        Assert.Equal(["A1", "A3"], l.Tarea!.Deshacer!.Articulos);
    }

    [Fact]
    public async Task VariasTandasEnUnaPregunta_NoRepitenCodigos()
    {
        var s = Servicio();
        const string csv = "Codigo;Producto;EAN;Rubro;Precio\n;Uno;;;1\n;Dos;;;1\n";
        s.EmpezarPregunta();
        await Preparar(s, csv);
        var segunda = await Preparar(s, csv.Replace("Uno", "Tres").Replace("Dos", "Cuatro"));
        Assert.Equal(["102", "103"], segunda.Tarea!.Altas!.Select(a => a.Codigo));
        s.EmpezarPregunta();
        Assert.Equal("100", (await Preparar(s, csv)).Tarea!.Altas![0].Codigo);
    }

    [Fact]
    public void ListaPegadaDeExcel_EsUnaPlanilla()
    {
        var r = ConsultasIaPlanilla.DesdeTextoPegado("cargame estos\nCodigo\tProducto\tPrecio\nA1\tCoca\t1500\nA2\tPepsi\t1400")!.Value;
        Assert.Equal("cargame estos", r.Texto);
        Assert.Equal(["Codigo", "Producto", "Precio"], r.Planilla.Columnas);
        Assert.Equal(2, r.Planilla.Filas.Count);
        // Sin títulos no se pierde el primero.
        var sin = ConsultasIaPlanilla.DesdeTextoPegado("Coca\t1500\nPepsi\t1400")!.Value.Planilla;
        Assert.Equal(["Columna A", "Columna B"], sin.Columnas);
        Assert.Equal(2, sin.Filas.Count);
        Assert.Null(ConsultasIaPlanilla.DesdeTextoPegado("¿cuánto vendí este mes?\ny el anterior?"));
    }

    [Fact]
    public void LosTitulosDeLaPlanilla_NoSonElEncabezadoDelProveedor()
    {
        var p = ConsultasIaPlanilla.Leer("p.csv", Encoding.UTF8.GetBytes("Proveedor SA;30/12/2026;;\n;;;\nCodigo;Producto;Rubro;Precio\nA1;Coca;Bebidas;1500\n"));
        Assert.Equal(["Codigo", "Producto", "Rubro", "Precio"], p.Columnas);
        Assert.Single(p.Filas);
    }

    [Fact]
    public async Task CincoMilFilas_SePreparanRapido()
    {
        var sb = new StringBuilder("Codigo;Producto;EAN;Rubro;Precio\n");
        for (var i = 0; i < 5000; i++) sb.Append($";Articulo {i};;R{i % 40};10\n");
        // Con los artículos de la base leídos una vez (como en producción).
        var planilla = ConsultasIaPlanilla.Leer("l.csv", Encoding.UTF8.GetBytes(sb.ToString()));
        Assert.Equal(5000, planilla.Filas.Count);
        Assert.False(planilla.Recortada);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var l = (await Servicio().PrepararAltaDesdePlanillaAsync(planilla, Columnas, true)).Llamada;
        Assert.Equal(5000, l.Tarea!.Altas!.Select(a => a.Codigo).Distinct().Count());
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(20), sw.Elapsed.ToString());
    }

    [Theory]
    [InlineData("V_MV_STOCK", true)]
    [InlineData("POS_PEDIDO_DET", true)]
    [InlineData("V_MA_PRECIOS", false)]
    [InlineData("AUD_V_MA_ARTICULOS", false)]
    public void DeshacerAlta_SeFrenaConLoQueUsaElArticulo(string tabla, bool uso) => Assert.Equal(uso, ArticulosService.EsUsoDelArticulo(tabla));
}
