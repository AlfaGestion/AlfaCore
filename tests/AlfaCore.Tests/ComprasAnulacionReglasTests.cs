using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>Compras → Anulación de comprobantes (2026-12-22): rama «GestionCompras» de FrmAnulCpteVta.frm del Alfa Gestión.</summary>
public sealed class ComprasAnulacionReglasTests
{
    [Fact]
    public void Tipos_YOpcionesDelLegacy()
    {
        Assert.Equal(["FCC", "NCC", "NDC", "RMC", "RC", "PG"], ComprasAnulacionReglas.TiposSoportados);
        Assert.True(ComprasAnulacionReglas.EsSoportado(" fcc "));
        Assert.False(ComprasAnulacionReglas.EsSoportado("OC"));
        Assert.False(ComprasAnulacionReglas.EsSoportado(null));
        Assert.Equal("D500301", ComprasAnulacionReglas.TareaLegacy["FCC"]);
        Assert.Equal("D500307", ComprasAnulacionReglas.TareaLegacy["PG"]);
        Assert.False(ComprasAnulacionReglas.TareaLegacy.ContainsKey("RC")); // solo con D5009
        Assert.Equal("D50-ANULACION-RMC", ComprasAnulacionReglas.ClavePermiso("rmc"));
    }

    [Fact]
    public void CadaTipo_TienePermisoEnElCatalogoDebajoDeLaPantalla()
    {
        foreach (var tc in ComprasAnulacionReglas.TiposSoportados)
        {
            var accion = PermisosWebCatalogo.Buscar(ComprasAnulacionReglas.ClavePermiso(tc));
            Assert.NotNull(accion);
            Assert.Equal(ComprasAnulacionReglas.MenuKey, accion!.PadreClave);
            Assert.False(accion.Explicito);
            Assert.StartsWith(tc + " · ", accion.Nombre);
        }
    }

    [Theory]
    [InlineData("PG", true)]
    [InlineData(" pgfp ", true)]
    [InlineData("FCC", false)]
    [InlineData("RC", false)]
    public void Pagos_SeMarcanNoSeBorran(string tc, bool esPago) => Assert.Equal(esPago, ComprasAnulacionReglas.EsPago(tc));

    [Theory]
    [InlineData("NCC", true)]
    [InlineData("ND", true)]
    [InlineData("NDC", false)] // el legacy no lo controla en la NDC
    [InlineData("FCC", false)]
    public void Ncpe_SoloEnNotasDeCredito(string tc, bool controla) => Assert.Equal(controla, ComprasAnulacionReglas.ControlaNcpe(tc));

    [Theory]
    [InlineData("PG", true)]
    [InlineData("VJ", false)]
    [InlineData(" vj ", false)]
    public void Aplicaciones_DeRepartosNoSeAvisan(string tc, bool avisa) => Assert.Equal(avisa, ComprasAnulacionReglas.AplicacionAvisa(tc));

    [Fact]
    public void Pasos_Comprobante()
    {
        var fcc = ComprasAnulacionReglas.Pasos("FCC", true, true, false);
        Assert.Contains(fcc, p => p.Contains("stock"));
        Assert.Contains(fcc, p => p.Contains("Libro de IVA Compras"));
        Assert.Contains(fcc, p => p.Contains("vuelve a quedar pendiente"));
        Assert.Contains(fcc, p => p.Contains("copia"));
        var rmc = ComprasAnulacionReglas.Pasos("RMC", false, false, false);
        Assert.DoesNotContain(rmc, p => p.Contains("stock"));
        Assert.DoesNotContain(rmc, p => p.Contains("asiento"));
        Assert.DoesNotContain(rmc, p => p.Contains("pendiente"));
    }

    [Fact]
    public void Pasos_Pago()
    {
        var pg = ComprasAnulacionReglas.Pasos("PG", true, false, true);
        Assert.Equal("Se anula también el comprobante asociado al pago.", pg[0]);
        Assert.Contains(pg, p => p.Contains("marca el pago como anulado"));
        Assert.Contains(pg, p => p.Contains("cheques"));
        Assert.Contains(pg, p => p.Contains("copia"));
        Assert.DoesNotContain(ComprasAnulacionReglas.Pasos("PG", false, false, false), p => p.Contains("asociado"));
    }
}
