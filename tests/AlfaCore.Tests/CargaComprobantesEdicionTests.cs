using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

public sealed class CargaComprobantesEdicionTests
{
    [Theory]
    [InlineData("NP", true)]
    [InlineData("RM", true)]
    [InlineData("PR", true)]
    [InlineData(" NP ", true)]
    [InlineData("FC", false)]
    [InlineData("NC", false)]
    [InlineData("ND", false)]
    [InlineData("FP", false)]
    [InlineData("NCFP", false)]
    [InlineData(null, false)]
    public void SoloSePuedenModificarPedidosRemitosYPresupuestos(string? tc, bool esperado)
        => Assert.Equal(esperado, CargaComprobantesEdicion.TipoEditable(tc));

    /// <summary>La fila de ingreso tiene que estar en la tabla del detalle y no en la de otros conceptos (fallo del 28/12/2026: no dejaba cargar artículos).</summary>
    [Fact]
    public void LaFilaDeIngresoEstaEnLaTablaDelDetalleDeArticulos()
    {
        var dir = AppContext.BaseDirectory;
        string? ruta = null;
        for (var d = new DirectoryInfo(dir); d is not null && ruta is null; d = d.Parent)
        {
            var candidato = Path.Combine(d.FullName, "src", "AlfaCore", "Components", "Pages", "VentasCargaDirecta.razor");
            if (File.Exists(candidato)) ruta = candidato;
        }
        Assert.NotNull(ruta);
        var fuente = File.ReadAllText(ruta!);
        var tablaDetalle = fuente.IndexOf("<table class=\"directa-table\">", StringComparison.Ordinal);
        var cierreDetalle = fuente.IndexOf("</table>", tablaDetalle, StringComparison.Ordinal);
        var fila = fuente.IndexOf("<tr class=\"directa-nueva\">", StringComparison.Ordinal);
        Assert.True(tablaDetalle >= 0 && fila > tablaDetalle && fila < cierreDetalle,
            "La fila de ingreso (tr.directa-nueva) debe estar dentro de la tabla del detalle de artículos.");
        Assert.Equal(1, fuente.Split("<tr class=\"directa-nueva\">").Length - 1);
    }
}
