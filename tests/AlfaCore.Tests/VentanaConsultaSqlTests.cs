using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>Ventana de consulta (2026-12-18): reglas de Lib_FrmCons3 / ConsultaLike de Alfa Gestión.</summary>
public sealed class VentanaConsultaSqlTests
{
    private static Dictionary<string, VentanaConsultaSql.Campo> Campos(params string[] nombres)
        => nombres.ToDictionary(n => n, n => new VentanaConsultaSql.Campo(n, n.StartsWith("Fh", StringComparison.OrdinalIgnoreCase)),
            StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, VentanaConsultaSql.Campo> Articulos =
        Campos("IDARTICULO", "DESCRIPCION", "CodigoArtProveedor", "DescRubro", "FhUltimoCosto", "CODIGOBARRA", "PUNTOPEDIDO");

    private static readonly Dictionary<string, VentanaConsultaSql.Campo> Clientes =
        Campos("CODIGO", "RAZON_SOCIAL", "CONTACTO", "LOCALIDAD", "NUMERO_DOCUMENTO", "Dada_De_Baja", "BLOQUEO", "IDVENDEDOR");

    [Theory]
    [InlineData("al", true, "%al%")]
    [InlineData("med man", true, "%med%man%")]
    [InlineData("al", false, "al%")]
    [InlineData("med*man", false, "med%man%")]
    [InlineData("50%_[x", true, "%50[%][_][[]x%")]
    public void Patron_ComoAlfaGestion(string texto, bool contiene, string esperado)
        => Assert.Equal(esperado, VentanaConsultaSql.Patron(texto, contiene));

    [Fact]
    public void Columnas_SeGuardanYLeenConAncho()
    {
        var columnas = VentanaConsultaSql.ParsearColumnas("DESCRIPCION:320|IDARTICULO|DescRubro:140|descripcion:50");
        Assert.Equal(["DESCRIPCION", "IDARTICULO", "DescRubro"], columnas.Select(c => c.Campo));
        Assert.Equal([320, 0, 140], columnas.Select(c => c.Ancho));
        Assert.Equal("DESCRIPCION:320|IDARTICULO|DescRubro:140", VentanaConsultaSql.SerializarColumnas(columnas));
    }

    [Fact]
    public void Columnas_SinConfigurarUsaLasDeAlfaGestionQueExisten()
    {
        var def = VentanaConsultaSql.Def(VentanaConsultaTipo.Articulos);
        var (columnas, porDefecto) = VentanaConsultaSql.ResolverColumnas(def, [], Campos("IDARTICULO", "DESCRIPCION", "DescRubro"));
        Assert.True(porDefecto);
        Assert.Equal(["DESCRIPCION", "IDARTICULO", "DescRubro"], columnas.Select(c => c.Campo));
    }

    [Fact]
    public void Columnas_UnCampoQueNoExisteNoLlegaAlSql()
    {
        var def = VentanaConsultaSql.Def(VentanaConsultaTipo.Articulos);
        var (columnas, porDefecto) = VentanaConsultaSql.ResolverColumnas(def,
            [new() { Campo = "DESCRIPCION" }, new() { Campo = "1;DROP TABLE X" }], Articulos);
        Assert.False(porDefecto);
        Assert.Equal(["DESCRIPCION"], columnas.Select(c => c.Campo));

        var consulta = VentanaConsultaSql.Armar(def, [new() { Campo = "1;DROP TABLE X" }],
            [new() { Campo = "1;DROP TABLE X", Texto = "x" }], Articulos, contiene: true, tope: 100, vendedor: null);
        Assert.DoesNotContain("DROP", consulta.Sql);
    }

    [Fact]
    public void Busqueda_LosFiltrosSeSumanComoBusquedaSobreBusqueda()
    {
        var def = VentanaConsultaSql.Def(VentanaConsultaTipo.Articulos);
        var columnas = VentanaConsultaSql.ResolverColumnas(def, [], Articulos).Columnas;
        var consulta = VentanaConsultaSql.Armar(def, columnas,
        [
            new() { Texto = "al" },
            new() { Texto = "luna" },
            new() { Campo = "DescRubro", Texto = "facturas" }
        ], Articulos, contiene: true, tope: 1000, vendedor: null);

        // La general va contra la primera columna (DESCRIPCION), el código y el código de barras.
        Assert.Contains("CONVERT(nvarchar(4000), [DESCRIPCION]) LIKE @F0 OR CONVERT(nvarchar(4000), [IDARTICULO]) LIKE @F0", consulta.Sql);
        Assert.Contains("LIKE @F1", consulta.Sql);
        Assert.Contains("CONVERT(nvarchar(4000), [DescRubro]) LIKE @F2", consulta.Sql);
        Assert.Equal(2, CountOf(consulta.Sql, " AND "));
        Assert.Equal("%luna%", consulta.Parametros.Get<string>("F1"));
        Assert.Equal(1001, consulta.Parametros.Get<int>("Tope"));
        Assert.Contains("ORDER BY [DESCRIPCION]", consulta.Sql);
        Assert.Contains("AS [__PuntoPedido]", consulta.Sql);
    }

    [Fact]
    public void Busqueda_GeneralMiraLaDescripcionAunqueNoSeaLaPrimeraColumna()
    {
        var def = VentanaConsultaSql.Def(VentanaConsultaTipo.Articulos);
        var consulta = VentanaConsultaSql.Armar(def, [new() { Campo = "IDARTICULO" }, new() { Campo = "DESCRIPCION" }],
            [new() { Texto = "al" }], Articulos, contiene: true, tope: 10, vendedor: null);
        Assert.Contains("CONVERT(nvarchar(4000), [DESCRIPCION]) LIKE @F0", consulta.Sql);
        Assert.Contains("ORDER BY [IDARTICULO]", consulta.Sql);
    }

    [Fact]
    public void Busqueda_FechasSeComparanComoDdMmAaaa()
    {
        var def = VentanaConsultaSql.Def(VentanaConsultaTipo.Articulos);
        var consulta = VentanaConsultaSql.Armar(def, [new() { Campo = "DESCRIPCION" }],
            [new() { Campo = "FhUltimoCosto", Texto = "14/12" }], Articulos, contiene: true, tope: 10, vendedor: null);
        Assert.Contains("CONVERT(nvarchar(30), [FhUltimoCosto], 103) LIKE @F0", consulta.Sql);
    }

    [Fact]
    public void Clientes_SinBajasConBloqueadosMarcadosYDocumento()
    {
        var def = VentanaConsultaSql.Def(VentanaConsultaTipo.Clientes);
        var columnas = VentanaConsultaSql.ResolverColumnas(def, [], Clientes).Columnas;
        var consulta = VentanaConsultaSql.Armar(def, columnas, [new() { Texto = "cons" }], Clientes, contiene: true, tope: 1000, vendedor: null);

        Assert.Contains("ISNULL([Dada_De_Baja], 0) = 0", consulta.Sql);
        Assert.Contains("AS [__Bloqueado]", consulta.Sql);
        Assert.DoesNotContain("[BLOQUEO], 0) = 0", consulta.Sql); // los bloqueados se ven, no se filtran
        Assert.Contains("[NUMERO_DOCUMENTO]) LIKE @F0", consulta.Sql);
        Assert.DoesNotContain("@Vendedor", consulta.Sql);
    }

    [Fact]
    public void Clientes_UnUsuarioVendedorVeSoloSusClientes()
    {
        var def = VentanaConsultaSql.Def(VentanaConsultaTipo.Clientes);
        var consulta = VentanaConsultaSql.Armar(def, [new() { Campo = "RAZON_SOCIAL" }], [], Clientes, contiene: true, tope: 50, vendedor: " 07 ");
        Assert.Contains("LTRIM(RTRIM([IDVENDEDOR])) = @Vendedor", consulta.Sql);
        Assert.Equal("07", consulta.Parametros.Get<string>("Vendedor"));
    }

    [Fact]
    public void Formato_DeValores()
    {
        Assert.Equal("14/12/2023", VentanaConsultaService.Formatear(new DateTime(2023, 12, 14)));
        Assert.Equal("14/12/2023", VentanaConsultaService.Formatear(new DateTime(2023, 12, 14, 7, 59, 0)));
        Assert.Equal("1.234,5", VentanaConsultaService.Formatear(1234.5m));
        Assert.Equal("", VentanaConsultaService.Formatear(DBNull.Value));
        Assert.Equal("Medialunas", VentanaConsultaService.Formatear("  Medialunas  "));
    }

    private static int CountOf(string texto, string buscado)
    {
        var n = 0;
        for (var i = texto.IndexOf(buscado, StringComparison.Ordinal); i >= 0; i = texto.IndexOf(buscado, i + 1, StringComparison.Ordinal))
            n++;
        return n;
    }
}
