using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

public sealed class PosBotoneraTests
{
    private static readonly string[] Base = ["A", "B", "C"];

    [Fact]
    public void SinDistribucionGuardadaRespetaElOrdenDelGrupo()
        => Assert.Equal(["A", "B", "C"], PosBotonera.Armar(Base, null));

    [Fact]
    public void DestinoOcupadoIntercambia()
        => Assert.Equal(["C", "B", "A"], PosBotonera.Mover(["A", "B", "C"], 0, 2));

    [Fact]
    public void DestinoLibreTrasladaYDejaElHueco()
        => Assert.Equal([null, "B", "C", null, "A"], PosBotonera.Mover(["A", "B", "C"], 0, 4));

    [Fact]
    public void ReemplazarConservaLaPosicionYQuitaElAnterior()
    {
        var grilla = PosBotonera.Reemplazar(["A", "B", "C"], 1, "X");
        Assert.Equal(["A", "X", "C"], grilla);

        var filas = PosBotonera.AFilas(grilla, Base);
        Assert.Contains(new PosBoton("X", 1, true), filas);
        Assert.Contains(new PosBoton("B", null, false), filas);
        Assert.Equal(["A", "X", "C"], PosBotonera.Armar(Base, filas));
    }

    [Fact]
    public void ReemplazarPorUnoQueYaEstaIntercambiaSinDuplicar()
        => Assert.Equal(["C", "B", "A"], PosBotonera.Reemplazar(["A", "B", "C"], 0, "c").Select(x => x!.ToUpperInvariant()));

    [Fact]
    public void LoGuardadoSeRecuperaConSusHuecos()
    {
        var grilla = PosBotonera.Mover(["A", "B", "C"], 1, 5);
        Assert.Equal(grilla, PosBotonera.Armar(Base, PosBotonera.AFilas(grilla, Base)));
    }

    [Fact]
    public void BotonQuitadoNoVuelveAAparecer()
    {
        var filas = PosBotonera.AFilas(PosBotonera.Quitar(["A", "B", "C"], 1), Base);
        Assert.Equal(["A", null, "C"], PosBotonera.Armar(Base, filas));
    }

    [Fact]
    public void ActualizarElTopNoDesordenaLosQuePermanecen()
    {
        var filas = PosBotonera.AFilas(["C", null, "A", "B"], Base);
        // Sale A del Top y entran D y E: D toma el lugar de A, E va al final y el hueco manual se respeta.
        Assert.Equal(["C", null, "D", "B", "E"], PosBotonera.Armar(["B", "C", "D", "E"], filas));
    }

    [Fact]
    public void UnArticuloAgregadoAManoSigueAunqueNoSeaDelGrupo()
    {
        var filas = PosBotonera.AFilas(["A", "B", "C", "X"], Base);
        Assert.Equal(["A", "B", "C", "X"], PosBotonera.Armar(Base, filas));
    }

    [Fact]
    public void LaCopiaEnOtroPuntoDeVentaSeVeIgualAunqueSusRubrosSeanOtros()
    {
        string?[] origen = ["B", null, "A"];
        var copia = PosBotonera.AFilas(origen, ["A", "Z"]);
        Assert.Equal(origen, PosBotonera.Armar(["A", "Z"], copia));
    }

    [Fact]
    public void SugerirCompletaHuecosSinMoverNiPasarLaCapacidad()
        => Assert.Equal(["A", "X", "C", "Y"], PosBotonera.Sugerir(["A", null, "C"], ["c", "X", "Y", "Z"], 4));

    [Fact]
    public void LaListaPropiaSeArmaSoloConLoGuardado()
    {
        var filas = PosBotonera.AFilas(["B", null, "A"], []);
        Assert.Equal(["B", null, "A"], PosBotonera.Armar([], filas));
    }

    [Fact]
    public void LaExcepcionDelArticuloGanaAlRubroYAlMaestro()
    {
        var colores = new Dictionary<string, int> { [PosColores.Clave("R", "pan")] = 10, [PosColores.Clave("A", "1")] = 20 };
        Assert.Equal(20, PosColores.DeArticulo(colores, " 1 ", "PAN", 30));
        Assert.Equal(10, PosColores.DeArticulo(colores, "2", "PAN", 30));
        Assert.Equal(30, PosColores.DeArticulo(colores, "2", "OTRO", 30));
        Assert.Null(PosColores.DeArticulo(colores, "2", "OTRO", 0));
    }

    [Fact]
    public void ElColorHtmlSeGuardaComoColorDeWindows()
    {
        Assert.Equal(0x0000FF, PosColores.DesdeHtml("#ff0000"));
        Assert.Equal("#ff8000", PosColores.AHtml(PosColores.DesdeHtml("#ff8000")!.Value));
        Assert.Null(PosColores.DesdeHtml("rojo"));
    }

    [Fact]
    public void SinOpcionesGuardadasLaVistaEsLaDeSiempre()
    {
        var vista = new PosVistaConfig().Normalizada();
        Assert.Equal(new PosVistaConfig(), vista);
        Assert.Equal(PosPresentacion.Actual, new PosVistaConfig { Presentacion = "otra", ColumnasArticulos = 40 }.Normalizada().Presentacion);
    }

    [Fact]
    public void CadaRubroVaALaFamiliaDondeTieneMasArticulos()
    {
        var grupos = PosGrupos.DesdeFamilias(["CAFE", "PAN", "SUELTO"],
        [
            ("CAFE", "06", "Cafeteria"), ("CAFE", "06", "Cafeteria"), ("CAFE", "02", "Panaderia"),
            ("PAN", "02", "Panaderia"), ("PAN", "", ""), ("PAN", "", ""), ("SUELTO", "", "")
        ]);
        Assert.Equal(["Panaderia", "Cafeteria"], grupos.Select(x => x.Nombre));
        Assert.Equal(["PAN"], grupos[0].Rubros);
        Assert.Equal(["CAFE"], grupos[1].Rubros);
    }

    [Fact]
    public void LosRubrosSinGrupoQuedanEnOtrosYLosGruposVaciosNoSeMuestran()
    {
        var grupos = PosGrupos.Efectivos(
            [new("1", "Uno", null, ["B"]), new("2", "Vacío", null, ["NOESTA"])], ["A", "B", "C"]);
        Assert.Equal(["Uno", PosGrupos.NombreOtros], grupos.Select(x => x.Nombre));
        Assert.Equal(["A", "C"], grupos[1].Rubros);
        Assert.Empty(PosGrupos.Efectivos([], ["A"]));
    }

    [Fact]
    public void TodosDelGrupoRespetaElOrdenDeRubrosYDeSusArticulosSinHuecos()
    {
        var porRubro = new Dictionary<string, List<string>> { ["R1"] = ["a", "b"], ["R2"] = ["c", "d"] };
        var orden = PosGrupos.Todos(["R2", null, "R1"], porRubro, r => r == "R2" ? ["d", null, "c"] : null);
        Assert.Equal(["d", "c", "a", "b"], orden);
    }

    [Fact]
    public void AlGrabarCadaRubroQuedaEnUnSoloGrupoConCodigoUnico()
    {
        var grupos = PosGrupos.Normalizar([new("G1", " Uno ", null, ["A"]), new("G1", "Dos", null, ["a", "B"]), new("G3", " ", null, ["C"])]);
        Assert.Equal(["G1", "G2"], grupos.Select(x => x.Id));
        Assert.Equal(["B"], grupos[1].Rubros);
        Assert.True(PosGrupos.Clave(new string('x', PosGrupos.LargoId)).Length <= 20);
    }
}

