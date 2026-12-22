using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>Ventas → Anulación de comprobantes (2026-12-22): reglas de FrmAnulCpteVta.frm del Alfa Gestión.</summary>
public sealed class VentasAnulacionReglasTests
{
    [Fact]
    public void Tipos_SonLosDelSubmenuAnulacionDelLegacy()
    {
        Assert.Equal(["FC", "NC", "ND", "RM", "CB", "CBCT"], VentasAnulacionReglas.TiposSoportados);
        Assert.True(VentasAnulacionReglas.EsSoportado(" fc "));
        Assert.False(VentasAnulacionReglas.EsSoportado("TK"));
        Assert.Equal("D600405", VentasAnulacionReglas.TareaLegacy["CB"]);
        Assert.Equal("D60-ANULACION-CBCT", VentasAnulacionReglas.ClavePermiso("cbct"));
    }

    [Fact]
    public void CadaTipo_TienePermisoEnElCatalogoDebajoDeLaPantalla()
    {
        foreach (var tc in VentasAnulacionReglas.TiposSoportados)
        {
            var accion = PermisosWebCatalogo.Buscar(VentasAnulacionReglas.ClavePermiso(tc));
            Assert.NotNull(accion);
            Assert.Equal(VentasAnulacionReglas.MenuKey, accion!.PadreClave);
            Assert.False(accion.Explicito);
            Assert.StartsWith(tc + " · ", accion.Nombre);
        }
    }

    [Theory]
    [InlineData("FC", "NC", true)]
    [InlineData("FC", "CB", true)]
    [InlineData("FC", "VJ", false)]   // reparto: se anula igual
    [InlineData("RM", "RM", false)]   // remito de un remito
    [InlineData("FC", "RM", true)]
    public void Aplicaciones_QueFrenan(string anulado, string aplicado, bool bloquea)
        => Assert.Equal(bloquea, VentasAnulacionReglas.AplicacionBloquea(anulado, aplicado));

    [Theory]
    [InlineData("RM", true)]
    [InlineData("FP", true)]
    [InlineData("FC", false)]
    [InlineData("NC", false)]
    public void Reanular_SoloRemitosYProformas(string tc, bool permite) => Assert.Equal(permite, VentasAnulacionReglas.PermiteReanular(tc));

    [Fact]
    public void Partes_SucursalNumeroLetra()
    {
        Assert.Equal(("0001", "00000123", "A"), VentasAnulacionReglas.Partes("000100000123A"));
        Assert.Equal("0001-00000123 A", VentasAnulacionReglas.NumeroVisible("000100000123A"));
        Assert.Throws<ArgumentException>(() => VentasAnulacionReglas.Partes("0001-123"));
    }

    [Fact]
    public void Textos_ComoLosDejaElLegacy()
    {
        Assert.Equal("1500,5", VentasAnulacionReglas.ImporteLegacy(1500.50m));
        Assert.Equal("12100", VentasAnulacionReglas.ImporteLegacy(12100m));
        Assert.Equal("Anulado ** O'BRIEN SA".Replace("'", ""), VentasAnulacionReglas.NombreAnulado("O'BRIEN SA "));
        Assert.Equal(50, VentasAnulacionReglas.NombreAnulado(new string('X', 80)).Length);
        Assert.Equal("\u00FF\u00FFAnulado ** Importe (12100) ** FC 0001-00000123", VentasAnulacionReglas.DetalleAnulado(12100m, "FC 0001-00000123"));
        Assert.Equal(200, VentasAnulacionReglas.DetalleAnulado(1m, new string('d', 300)).Length);
        Assert.Equal("ANULADO ** Cpte (4455) - Importe (800) Cobranza", VentasAnulacionReglas.DetalleCobranzaAnulada("4455", 800m, "Cobranza"));
        Assert.Equal("(Por Anulación de Cpte: FC 000100000123A) Venta", VentasAnulacionReglas.DetalleContraasiento("FC", "000100000123A", "Venta"));
    }

    [Fact]
    public void Pasos_ContraasientoSoloSiEstaConfiguradoYVaAlLibroDeIva()
    {
        Assert.Contains(VentasAnulacionReglas.Pasos("FC", true, true, "CN", false), p => p.Contains("contraasiento (CN)"));
        Assert.Contains(VentasAnulacionReglas.Pasos("FC", true, true, "", false), p => p.Contains("quedan en cero"));
        Assert.Contains(VentasAnulacionReglas.Pasos("RM", true, false, "CN", true), p => p.Contains("sin importes en el Libro de IVA"));
        Assert.Contains(VentasAnulacionReglas.Pasos("RM", false, false, "", true), p => p.Contains("remito queda anulado y finalizado"));
        Assert.Contains(VentasAnulacionReglas.Pasos("FC", false, false, "", true), p => p.Contains("pendiente"));
        var cobranza = VentasAnulacionReglas.Pasos("CB", true, false, "CN", false);
        Assert.Contains(cobranza, p => p.Contains("ANULADO"));
        Assert.DoesNotContain(cobranza, p => p.Contains("contraasiento"));
    }
}
