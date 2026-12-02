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
    [InlineData("COMERCIO", "DEMOCOMER")]
    [InlineData("DISTRIBUIDORAS", "DEMODISTR")]
    [InlineData("SERVICIOS", "DEMOSERVI")]
    public void IdClienteDeLaDemoEntraEnNueveCaracteres(string familia, string esperado)
    {
        Assert.Equal(esperado, VentaDemoAdminService.IdClienteDe(familia));
        Assert.True(esperado.Length <= 9);
    }

    [Fact]
    public void TodasLasFamiliasTienenIdClienteDistinto()
        => Assert.Equal(VentaRubrosCatalogo.Familias.Count,
            VentaRubrosCatalogo.Familias.Select(f => VentaDemoAdminService.IdClienteDe(f.Clave)).Distinct().Count());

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
}
