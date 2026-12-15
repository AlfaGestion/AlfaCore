using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

public sealed class VentaDemoAdminTests
{
    [Fact]
    public void ScriptCentralEsIdenticoAlDeReferencia()
    {
        var dir = Directory.GetCurrentDirectory();
        while (!File.Exists(Path.Combine(dir, "src", "AlfaCore", "AlfaCore.csproj"))) dir = Directory.GetParent(dir)?.FullName ?? throw new InvalidOperationException("No se encontró el repositorio.");
        var referencia = File.ReadAllText(Path.Combine(dir, "docs", "base-datos", "sql-referencia", "venta_demos.sql")).Replace("\r\n", "\n").TrimEnd('\n');
        Assert.Equal(referencia, CentralVentaDemosSchema.Script.Replace("\r\n", "\n").TrimEnd('\n'));
        Assert.DoesNotMatch(@"(?im)^\s*GO\s*$", CentralVentaDemosSchema.Script);
        Assert.DoesNotContain("THROW", CentralVentaDemosSchema.Script);
    }

    [Theory]
    [InlineData("BARES", "DEMOBARES")]
    [InlineData("BAZAR", "DEMOBAZAR")]
    [InlineData("COMERCIO", "DEMOCOMER")]
    [InlineData("DISTRIBUIDORAS", "DEMODISTR")]
    [InlineData("SERVICIOS", "DEMOSERVI")]
    public void IdClienteDeLaDemoEntraEnNueveCaracteres(string familia, string esperado)
    {
        Assert.Equal(esperado, VentaDemoAdminService.IdClienteDe(familia));
        Assert.True(esperado.Length <= 9);
    }

    [Fact]
    public void TodasLasDemosTienenIdClienteDistinto()
        => Assert.Equal(VentaRubrosCatalogo.Demos.Count,
            VentaRubrosCatalogo.Demos.Select(d => VentaDemoAdminService.IdClienteDe(d.Clave)).Distinct().Count());

    [Fact]
    public void ClavesDeDemoPorRubro_SonLetrasYHastaCinco()
    {
        foreach (var r in VentaRubrosCatalogo.Familias.SelectMany(f => f.Rubros).Where(r => r.Demo.Length > 0))
        {
            Assert.True(r.Demo.Length <= 5 && r.Demo.All(char.IsLetter), r.Slug);
            Assert.False(string.IsNullOrWhiteSpace(r.NegocioEjemplo), r.Slug);
        }
    }

    [Fact]
    public void RubroConDemoPropia_ProbaPrimeroLaSuyaYDespuesLaDeLaFamilia()
    {
        Assert.Equal(["LIBRE", "COMERCIO"], VentaRubrosCatalogo.DemosParaRubro("librerias"));
        Assert.Equal(["BAZAR", "COMERCIO"], VentaRubrosCatalogo.DemosParaRubro("bazares"));
        Assert.Equal(["COMERCIO"], VentaRubrosCatalogo.DemosParaRubro("almacenes"));
        Assert.Empty(VentaRubrosCatalogo.DemosParaRubro("no-existe"));
        Assert.Equal("COMERCIO", VentaRubrosCatalogo.BuscarFamilia("LIBRE")?.Clave);
        Assert.Equal("librerias", VentaRubrosCatalogo.BuscarDemo("LIBRE")?.SlugPrueba);
        Assert.Equal("bazares", VentaRubrosCatalogo.BuscarDemo("BAZAR")?.SlugPrueba);
        Assert.Equal("Bazar El Andén", VentaRubrosCatalogo.BuscarDemo("BAZAR")?.NegocioEjemplo);
        Assert.Equal("almacenes", VentaRubrosCatalogo.BuscarDemo("COMERCIO")?.SlugPrueba);
    }

    [Fact]
    public void LoginSinArrobaParaQueElUsuarioInternoSeBusquePorNombre()
    {
        var login = VentaDemoAdminService.LoginDe("BARES");
        Assert.Equal("demo.bares", login);
        Assert.DoesNotContain('@', login);
    }

    [Fact]
    public void ClaveGeneradaLargaYDistinta()
    {
        var a = VentaDemoAdminService.GenerarClave();
        var b = VentaDemoAdminService.GenerarClave();
        Assert.Equal(12, a.Length);
        // Codificada (3 dígitos por carácter) tiene que entrar en TA_USUARIOS.PASSWORD nvarchar(40).
        Assert.True(new UsuariosPasswordCodec().Encode(a).Length <= 40);
        Assert.NotEqual(a, b);
    }

    [Theory]
    [InlineData("AW_DEMOBARES")]
    [InlineData("AW_112012800")]
    public void NombreDeBaseValido(string nombre) => Assert.Equal(nombre, VentaDemoAdminService.NombreSeguro(nombre));

    [Theory]
    [InlineData("AW_X]; DROP DATABASE y;--")]
    [InlineData("")]
    [InlineData("AW X")]
    public void NombreDeBaseInvalidoSeRechaza(string nombre)
        => Assert.Throws<InvalidOperationException>(() => VentaDemoAdminService.NombreSeguro(nombre));

    [Theory]
    [InlineData(3, false)]
    [InlineData(4, true)]
    [InlineData(5, true)]
    [InlineData(6, false)]
    public void ResetNocturnoSoloEnLaFranja(int hora, bool esperado)
        => Assert.Equal(esperado, VentaDemoResetHostedService.EnFranja(new DateTime(2026, 12, 1, hora, 30, 0), 4));

    [Fact]
    public void LasFamiliasConPuntoDeVentaArrancanEnElPuntoDeVenta()
    {
        foreach (var f in VentaRubrosCatalogo.Familias.Where(f => f.Modulos.Contains("POS - PUNTO DE VENTA")))
            Assert.Equal("ventas/punto-venta", f.RutaInicial);
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData("2026-12-02T23:00:00", 0)]
    [InlineData("2026-11-30T15:00:00", 2)]
    [InlineData("2026-12-05T10:00:00", 0)]
    public void DiasACorrer_CuentaDiasEnterosDesdeElGuardado(string? guardado, int esperado)
    {
        var ahora = new DateTime(2026, 12, 2, 3, 0, 0, DateTimeKind.Utc);
        DateTime? g = guardado is null ? null : DateTime.Parse(guardado, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(esperado, VentaDemoAdminService.DiasACorrer(g, ahora));
    }
}
