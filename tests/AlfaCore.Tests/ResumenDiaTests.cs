using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

public sealed class ResumenDiaTests
{
    private static Dictionary<string, object?> Fila(params (string Campo, object? Valor)[] datos)
        => datos.ToDictionary(d => d.Campo, d => d.Valor, StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void El_permiso_es_explicito_y_viene_dado_a_los_administradores()
    {
        var accion = PermisosWebCatalogo.Buscar(PermisosWebCatalogo.ResumenDelDia)!;
        Assert.True(accion.Explicito);
        Assert.True(accion.PorDefectoAdministrador);
        Assert.Equal("DTABLEROS", accion.PadreClave);
        Assert.Equal(PermisoWebAlmacen.Explicitos, accion.Almacen);
        Assert.Single(PermisosWebCatalogo.Acciones, a => a.PorDefectoAdministrador);
    }

    [Theory]
    // tildada, tieneFila, eraAdmin, seraAdmin => noGrabar, negar, quitarNegacion
    [InlineData(true, false, true, true, true, false, true)]    // administrador que lo deja como viene: no se graba
    [InlineData(true, false, true, false, true, false, true)]   // deja de ser administrador: no le queda grabado
    [InlineData(true, true, true, true, false, false, true)]    // ya lo tenía dado a mano: se conserva
    [InlineData(true, false, false, false, false, false, true)] // usuario común al que se lo tildan: se graba
    [InlineData(false, false, true, true, false, true, false)]  // administrador al que se lo sacan: queda negado
    [InlineData(false, false, false, true, false, false, false)] // recién pasa a administrador: entra con el valor por defecto
    [InlineData(false, false, false, false, false, false, false)]
    public void Guardar_un_permiso_por_defecto(bool tildada, bool tieneFila, bool eraAdmin, bool seraAdmin,
        bool noGrabar, bool negar, bool quitarNegacion)
        => Assert.Equal((noGrabar, negar, quitarNegacion),
            AutorizacionTareasService.ResolverPorDefectoAdministrador(tildada, tieneFila, eraAdmin, seraAdmin));

    [Fact]
    public void Cobrado_se_agrupa_por_cuenta_y_omite_las_sin_cobranzas()
    {
        var medios = ResumenDiaService.MediosCobrados(
        [
            Fila(("descripcion", "Caja Efectivo"), ("cobranzas", 100m)),
            Fila(("descripcion", "MERCADO PAGO"), ("cobranzas", 500m)),
            Fila(("descripcion", "Caja Efectivo"), ("cobranzas", 50m)),
            Fila(("descripcion", "Banco"), ("cobranzas", 0m))
        ]);

        Assert.Equal([new ResumenDiaMedio("MERCADO PAGO", 500m), new ResumenDiaMedio("Caja Efectivo", 150m)], medios);
    }

    [Fact]
    public void Efectivo_en_caja_suma_fondo_cobrado_e_ingresos_y_resta_egresos_y_transferencias()
    {
        var filas = new[] { 1000m, 500m, 200m, 300m, 100m, 0m }.Select(v => Fila(("importe", v))).ToList();
        Assert.Equal(1300m, ResumenDiaService.EfectivoEnCaja(filas));
        Assert.Null(ResumenDiaService.EfectivoEnCaja([]));
    }
}
