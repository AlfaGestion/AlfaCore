using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

public sealed class SolicitudBajaTests
{
    [Fact]
    public void ScriptCentralEsIdenticoAlDeReferencia()
    {
        var dir = Directory.GetCurrentDirectory();
        while (!File.Exists(Path.Combine(dir, "src", "AlfaCore", "AlfaCore.csproj"))) dir = Directory.GetParent(dir)?.FullName ?? throw new InvalidOperationException("No se encontró el repositorio.");
        var referencia = File.ReadAllText(Path.Combine(dir, "docs", "base-datos", "sql-referencia", "2026-11-30-001__alfa_central_solicitudes_baja.sql")).Replace("\r\n", "\n").TrimEnd('\n');
        Assert.Equal(referencia, CentralSolicitudesBajaSchema.Script.Replace("\r\n", "\n").TrimEnd('\n'));
        Assert.DoesNotMatch(@"(?im)^\s*GO\s*$", CentralSolicitudesBajaSchema.Script);
        Assert.DoesNotContain("THROW", CentralSolicitudesBajaSchema.Script);
    }

    [Theory]
    [InlineData(SolicitudBajaTipo.Baja, "BAJ-261130-")]
    [InlineData(SolicitudBajaTipo.Arrepentimiento, "ARR-261130-")]
    public void CodigoConPrefijoFechaYSufijoSinCaracteresConfusos(string tipo, string inicio)
    {
        var codigo = SolicitudBajaService.GenerarCodigo(tipo, new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc));
        Assert.StartsWith(inicio, codigo);
        Assert.Matches("^[A-Z]{3}-[0-9]{6}-[A-HJKMNP-Z2-9]{5}$", codigo);
        Assert.True(codigo.Length <= 20);
    }

    [Fact]
    public void NormalizaYAceptaUnPedidoCompleto()
    {
        var r = SolicitudBajaService.Normalizar(new SolicitudBajaRequest
        {
            Tipo = "baja",
            Nombre = "  Café La Esquina ",
            Email = " Dueno@Cafe.com.ar ",
            Cuit = "20-12345678-9",
            Motivo = new string('x', 1500)
        });
        Assert.Equal(SolicitudBajaTipo.Baja, r.Tipo);
        Assert.Equal("Café La Esquina", r.Nombre);
        Assert.Equal("dueno@cafe.com.ar", r.Email);
        Assert.Equal("20123456789", r.Cuit);
        Assert.Equal(1000, r.Motivo.Length);
    }

    [Theory]
    [InlineData("OTRO", "Ana Pérez", "ana@x.com", "")]
    [InlineData("BAJA", "A", "ana@x.com", "")]
    [InlineData("BAJA", "Ana Pérez", "sin-arroba", "")]
    [InlineData("ARREPENTIMIENTO", "Ana Pérez", "ana@x.com", "123")]
    public void RechazaDatosInvalidos(string tipo, string nombre, string email, string cuit)
        => Assert.Throws<InvalidOperationException>(() => SolicitudBajaService.Normalizar(new SolicitudBajaRequest
        {
            Tipo = tipo, Nombre = nombre, Email = email, Cuit = cuit
        }));
}
