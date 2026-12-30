using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

public sealed class CostosListaLegacyTests
{
    [Fact]
    public void Parsea_sentencia_por_posicion_con_barra_y_literal()
    {
        var m = ListaSentencia.Parsear("Select [CODIGO] as ART_CODIGOPROV,  [DESCRIPCION] as ART_DESCRIPCION,  'CASA ALE' as ART_PRESENTACION,  [PRECIO_FINAL] as ART_PRECIOPROV,  [BARRA] as ART_CODIGODEBARRA   from [Lista$]");
        Assert.NotNull(m);
        Assert.Equal("Lista", m!.Hoja);
        Assert.Equal("CODIGO", m.Columnas["ART_CODIGOPROV"].Encabezado);
        Assert.Equal("CASA ALE", m.Columnas["ART_PRESENTACION"].Literal);
        Assert.True(m.Tiene("ART_CODIGODEBARRA"));
    }

    [Fact]
    public void Parsea_columnas_F_y_letras_de_excel()
    {
        var f = ListaSentencia.Parsear("Select [F1] as ART_CODIGOPROV, [F4] as ART_DESCRIPCION, [F18] as ART_PRECIOPROV from [NV GOLO$]");
        Assert.Equal(0, f!.Columnas["ART_CODIGOPROV"].Indice);
        Assert.Equal(17, f.Columnas["ART_PRECIOPROV"].Indice);
        Assert.Equal("NV GOLO", f.Hoja);

        var a = ListaSentencia.Parsear("SELECT [A] as ART_CODIGOPROV, [B] as ART_DESCRIPCION, 'Lista Default' as ART_PRESENTACION,   [C] as ART_PRECIOPROV from [Hoja1$]");
        Assert.Equal(0, a!.Columnas["ART_CODIGOPROV"].Indice);
        Assert.Equal(2, a.Columnas["ART_PRECIOPROV"].Indice);
    }

    [Fact]
    public void Sentencia_sin_precio_no_es_utilizable()
        => Assert.Null(ListaSentencia.Parsear("Select [F1] as ART_CODIGOPROV from [Hoja1$]"));

    [Fact]
    public void Extrae_filas_por_posicion_aplica_descuento_y_salta_filas_sin_precio()
    {
        var m = ListaSentencia.Parsear("Select [F1] as ART_CODIGOPROV, [F2] as ART_DESCRIPCION, [F3] as ART_PRECIOPROV from [Hoja$]")!;
        IReadOnlyList<IReadOnlyList<string>> matriz =
        [
            new[] { "Código", "Detalle", "Precio" },
            new[] { "0055722", "MARCADOR", "1.000,00" },
            new[] { "1915.0", "OTRO", "200" },
            new[] { "", "", "" },
            new[] { "X1", "SIN PRECIO", "" },
        ];
        var filas = ListaSentencia.Extraer(m, matriz, 15m);
        Assert.Single(filas.Where(f => f.CodigoProveedor == "1915"));
        Assert.Equal(850m, filas.Single(f => f.CodigoProveedor == "0055722").Precio);
        Assert.Equal(170m, filas.Single(f => f.CodigoProveedor == "1915").Precio);
        Assert.DoesNotContain(filas, f => f.CodigoProveedor == "X1");
    }

    [Fact]
    public void Extrae_por_nombre_de_encabezado_buscando_la_fila_de_titulos()
    {
        var m = ListaSentencia.Parsear("Select [CODIGO] as ART_CODIGOPROV, [PRECIO_FINAL] as ART_PRECIOPROV, [BARRA] as ART_CODIGODEBARRA from [Lista$]")!;
        IReadOnlyList<IReadOnlyList<string>> matriz =
        [
            new[] { "LISTA DE PRECIOS", "", "" },
            new[] { "codigo", "barra", "precio_final" },
            new[] { "A1", "7790001", "10,5" },
        ];
        var filas = ListaSentencia.Extraer(m, matriz);
        var f = Assert.Single(filas);
        Assert.Equal("A1", f.CodigoProveedor);
        Assert.Equal("7790001", f.CodigoBarra);
        Assert.Equal(10.5m, f.Precio);
        Assert.Equal(3, f.Fila);
    }

    [Theory]
    [InlineData("1.234,56", 1234.56)]
    [InlineData("1,234.56", 1234.56)]
    [InlineData("$ 12,5", 12.5)]
    [InlineData("12.5", 12.5)]
    [InlineData("1500", 1500)]
    public void Parsea_importes_argentinos_y_anglosajones(string texto, double esperado)
        => Assert.Equal((decimal)esperado, ListaSentencia.ParsearImporte(texto));

    [Fact]
    public void Importe_vacio_o_texto_no_es_numero()
    {
        Assert.Null(ListaSentencia.ParsearImporte(""));
        Assert.Null(ListaSentencia.ParsearImporte("consultar"));
    }

    // Datos reales de FERNANDEZF2 (artículo 647304): PRECIO1 5705,70; seguro 10 % → PRECIO3 570,57; COSTO 6276,27.
    [Fact]
    public void Costo_con_seguro_coincide_con_el_maestro_real()
    {
        var (costo, p3) = CostoListaProveedor.Calcular(5705.70m, new CostoListaProveedor.Datos { PorcSeguro = 10 }, new DateTime(2026, 12, 30));
        Assert.Equal(570.57m, p3);
        Assert.Equal(6276.27m, costo);
    }

    [Fact]
    public void Descuentos_de_oferta_solo_dentro_del_rango()
    {
        var dto = new decimal[9]; dto[0] = 10; dto[3] = 20;
        var a = new CostoListaProveedor.Datos { Dto = dto, DtoDesde = new DateTime(2026, 12, 1), DtoHasta = new DateTime(2026, 12, 31) };
        Assert.Equal(72m, CostoListaProveedor.Calcular(100m, a, new DateTime(2026, 12, 15)).Costo);
        Assert.Equal(90m, CostoListaProveedor.Calcular(100m, a, new DateTime(2027, 1, 5)).Costo);
    }

    [Fact]
    public void Sin_seguro_conserva_el_precio3_del_articulo_y_suma_precio2()
    {
        var a = new CostoListaProveedor.Datos { Precio2 = 5, Precio3 = 3, Rec = [10, 0, 0] };
        var r = CostoListaProveedor.Calcular(100m, a, DateTime.Today);
        Assert.Equal(118m, r.Costo);
        Assert.Equal(3m, r.Precio3);
    }
}
