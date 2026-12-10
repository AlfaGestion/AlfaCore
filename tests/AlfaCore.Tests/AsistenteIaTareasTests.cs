using AlfaCore.Models;
using AlfaCore.Services.ConsultasIa;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>
/// Asistente IA (2026-12-09): tareas que la IA prepara y el usuario confirma (cambio de precios por lote, alta de
/// artículos). Se prueban los cálculos de la vista previa y las reglas que no dependen de la base.
/// </summary>
public sealed class AsistenteIaTareasTests
{
    [Fact]
    public void SiguienteCodigoDelRubro_SigueElPrefijoYElAncho()
    {
        var r = ConsultasIaTareasService.SiguienteCodigoDelRubro(["MP001", "MP031", "MP009"], new HashSet<string>());
        Assert.Equal("MP032", r);
    }

    [Fact]
    public void SiguienteCodigoDelRubro_SaltaLosYaUsadosEnLaMismaTanda()
    {
        var usados = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "MP032", "MP033" };
        Assert.Equal("MP034", ConsultasIaTareasService.SiguienteCodigoDelRubro(["MP031"], usados));
    }

    [Fact]
    public void SiguienteCodigoDelRubro_SinFormatoPrefijoNumero_DevuelveNull()
    {
        Assert.Null(ConsultasIaTareasService.SiguienteCodigoDelRubro(["1001", "ABC-1"], new HashSet<string>()));
        Assert.Null(ConsultasIaTareasService.SiguienteCodigoDelRubro([], new HashSet<string>()));
    }

    [Theory]
    [InlineData(100, 150, 0, 50)]
    [InlineData(100, 181.5, 21, 50)]
    [InlineData(0, 150, 0, 0)]
    [InlineData(100, 80, 0, 0)]
    public void UtilidadDesdePrecio_EsLaInversaDelEditor(decimal costo, decimal precio, decimal iva, decimal esperado)
    {
        Assert.Equal(esperado, ConsultasIaTareasService.UtilidadDesdePrecio(costo, precio, iva));
    }

    private static ArticuloGridItemDto Articulo(decimal costo, decimal precio, decimal iva = 21) => new()
    {
        Codigo = " A1 ", Descripcion = "HARINA 000 ", RubroDescripcion = "HARINAS", Costo = costo,
        Precio = precio, Precio1 = precio, ClasePrecioVenta = 1, TasaIva = iva
    };

    [Fact]
    public void PrevisualizarPrecio_AumentoSoloPrecios_NoTocaElCosto()
    {
        var p = ConsultasIaTareasService.PrevisualizarPrecio(Articulo(100, 200), ArticuloLoteAcciones.Aumento, 10,
            ArticuloLoteAumentoDestino.Precios, 0, 0, 1, true, 21);
        Assert.Equal(100, p.CostoDespues);
        Assert.Equal(220, p.PrecioDespues);
        Assert.Equal("A1", p.Codigo);
    }

    [Fact]
    public void PrevisualizarPrecio_AumentoCostoYPrecios_ConRedondeo()
    {
        var p = ConsultasIaTareasService.PrevisualizarPrecio(Articulo(100, 1234), ArticuloLoteAcciones.Aumento, 10,
            ArticuloLoteAumentoDestino.CostoYPrecios, 0, 10, 1, true, 21);
        Assert.Equal(110, p.CostoDespues);
        Assert.Equal(1360, p.PrecioDespues);
    }

    [Fact]
    public void PrevisualizarPrecio_Utilidad_SumaIvaSiElMaestroEsConIva()
    {
        var conIva = ConsultasIaTareasService.PrevisualizarPrecio(Articulo(100, 0), "utilidad", 0, ArticuloLoteAumentoDestino.Precios, 50, 0, 1, true, 21);
        var sinIva = ConsultasIaTareasService.PrevisualizarPrecio(Articulo(100, 0), "utilidad", 0, ArticuloLoteAumentoDestino.Precios, 50, 0, 1, false, 21);
        Assert.Equal(181.5m, conIva.PrecioDespues);
        Assert.Equal(150, sinIva.PrecioDespues);
    }

    [Fact]
    public void PrevisualizarPrecio_UtilidadSinCosto_DejaElPrecio()
    {
        var p = ConsultasIaTareasService.PrevisualizarPrecio(Articulo(0, 500), "utilidad", 0, ArticuloLoteAumentoDestino.Precios, 50, 0, 1, true, 21);
        Assert.Equal(500, p.PrecioDespues);
    }

    private static readonly ArticuloLookupOptionDto[] Rubros =
    [
        new() { Codigo = "01", Descripcion = "HARINAS" },
        new() { Codigo = "02", Descripcion = "MATERIA PRIMA" },
        new() { Codigo = "03", Descripcion = "PRODUCTO TERMINADO" },
    ];

    [Theory]
    [InlineData("02", "02")]
    [InlineData("harinas", "01")]
    [InlineData("harina", "01")]
    [InlineData("terminado", "03")]
    [InlineData("Materia prima", "02")]
    public void ResolverOpcional_PorCodigoDescripcionOParte(string texto, string esperado)
    {
        Assert.Equal(esperado, ConsultasIaTareasService.ResolverOpcional(Rubros, texto)?.Codigo);
    }

    [Theory]
    [InlineData("")]
    [InlineData("bebidas")]
    [InlineData("r")]
    public void ResolverOpcional_SinCoincidenciaUnica_DevuelveNull(string texto)
    {
        Assert.Null(ConsultasIaTareasService.ResolverOpcional(Rubros, texto));
    }

    [Theory]
    [InlineData("sandwiches", true, "04")]
    [InlineData("Bebidas", true, "02")]
    [InlineData("coca cola", false, "M1")]
    public void RubroOMarcaDelTexto_ReconoceElNombreDelRubroOMarca(string texto, bool esRubro, string codigo)
    {
        var lookups = new ArticuloLookupDataDto
        {
            Rubros = [new() { Codigo = "02", Descripcion = "BEBIDAS" }, new() { Codigo = "04", Descripcion = "SANDWICHES" }],
            Marcas = [new() { Codigo = "M1", Descripcion = "COCA COLA" }]
        };
        var r = ConsultasIaTareasService.RubroOMarcaDelTexto(lookups, texto);
        Assert.NotNull(r);
        Assert.Equal(esRubro, r!.Value.EsRubro);
        Assert.Equal(codigo, r.Value.Opcion.Codigo);
        Assert.Null(ConsultasIaTareasService.RubroOMarcaDelTexto(lookups, "medialunas"));
    }

    [Fact]
    public void AvisoBajas_AvisaCuandoLaUtilidadBajaPrecios()
    {
        var filas = new List<ConsultasIaTareasService.PrecioPrevisto>
        {
            new("01", "PILA AA", "Varios", 1500, 1500, 2500, 2540),
            new("02", "PILA AAA", "Varios", 1000, 1000, 2000, 1690),
        };
        var aviso = ConsultasIaTareasService.AvisoBajas(filas);
        Assert.NotNull(aviso);
        Assert.Contains("1 artículo(s) BAJAN", aviso);
        Assert.Contains("PILA AAA", aviso);
        Assert.Null(ConsultasIaTareasService.AvisoBajas([filas[0]]));
    }

    [Fact]
    public void Definiciones_SinPermiso_SoloOfreceElResumen()
    {
        var sin = ConsultasIaTareasService.Definiciones(false);
        var con = ConsultasIaTareasService.Definiciones(true);
        Assert.Single(sin);
        Assert.Equal(3, con.Count);
        var nombres = con.Select(d => d!["function"]!["name"]!.GetValue<string>()).ToList();
        Assert.All(nombres, n => Assert.True(ConsultasIaTareasService.EsHerramienta(n)));
        Assert.Equal(2, nombres.Count(ConsultasIaTareasService.EsTarea));
        Assert.False(ConsultasIaTareasService.EsTarea(sin[0]!["function"]!["name"]!.GetValue<string>()));
    }

    [Fact]
    public void ReglasPrompt_DicenQueNadaSeHaceSinConfirmar()
    {
        Assert.Contains("Confirmar", ConsultasIaTareasService.ReglasPrompt);
        Assert.Contains("Nunca digas que ya se hizo", ConsultasIaTareasService.ReglasPrompt);
        Assert.Contains("Hace tareas", ConsultasIaTareasService.ReglasPromptSinPermiso);
    }

    [Fact]
    public void TareaEn_SoloDevuelveTareasSinError()
    {
        var tarea = new ConsultasIaTareaDto { Tipo = ConsultasIaTareaDto.TipoPrecios, Estado = ConsultasIaTareaDto.Pendiente };
        var llamadas = new List<ConsultasIaLlamadaDto>
        {
            new() { Herramienta = "ventas_por_mes" },
            new() { Herramienta = "preparar_cambio_precios", Tarea = tarea },
            new() { Herramienta = "preparar_alta_articulos", Tarea = new ConsultasIaTareaDto(), Error = "falló" },
        };
        Assert.Same(tarea, ConsultasIaService.TareaEn(llamadas, 1));
        Assert.Throws<InvalidOperationException>(() => ConsultasIaService.TareaEn(llamadas, 0));
        Assert.Throws<InvalidOperationException>(() => ConsultasIaService.TareaEn(llamadas, 2));
        Assert.Throws<InvalidOperationException>(() => ConsultasIaService.TareaEn(llamadas, 5));
    }
}

public sealed class AsistenteIaRespuestaTests
{
    [Fact]
    public void LosImportesConPesosNoSeTomanComoFormulas()
    {
        var html = AlfaCore.Components.Pages.ConsultasIa.RespuestaHtml("PRUEBA (costo $1.000, precio $1.500) y **listo**");
        Assert.Contains("costo $1.000, precio $1.500", html);
        Assert.DoesNotContain("math", html);
        Assert.Contains("<strong>listo</strong>", html);
    }
}
