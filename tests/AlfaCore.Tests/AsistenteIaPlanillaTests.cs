using System.Text;
using AlfaCore.Services.ConsultasIa;
using ClosedXML.Excel;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>
/// Planilla adjunta al Asistente IA (2026-12-15): "dame de alta todos estos artículos" con un Excel. Se prueba la lectura
/// (fila de títulos, columnas vacías, números escritos de varias formas), el armado de los artículos con las columnas que
/// elige la IA y la marca de fuente del manual que deja la IA para que la burbuja ofrezca "Guiame".
/// </summary>
public sealed class AsistenteIaPlanillaTests
{
    private static byte[] Xlsx(Action<IXLWorksheet> llenar)
    {
        using var wb = new XLWorkbook();
        llenar(wb.AddWorksheet("Productos"));
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    [Fact]
    public void Leer_Xlsx_SaltaElTituloDeLaHojaYTomaLaFilaDeEncabezados()
    {
        var bytes = Xlsx(ws =>
        {
            ws.Cell(1, 1).Value = "Lista de precios diciembre";
            ws.Cell(3, 1).Value = "Código"; ws.Cell(3, 2).Value = "Producto"; ws.Cell(3, 4).Value = "Precio";
            ws.Cell(4, 1).Value = "A1"; ws.Cell(4, 2).Value = "Yerba 1 kg"; ws.Cell(4, 4).Value = 3500.5;
            ws.Cell(5, 1).Value = "A2"; ws.Cell(5, 2).Value = "Azúcar 1 kg"; ws.Cell(5, 4).Value = 2.125;
        });
        var p = ConsultasIaPlanilla.Leer("precios.xlsx", bytes);
        Assert.Equal(["Código", "Producto", "Precio"], p.Columnas);
        Assert.Equal(2, p.Filas.Count);
        Assert.Equal("Yerba 1 kg", ConsultasIaPlanilla.Valor(p.Filas[0], p.Indice("producto")));
        Assert.Equal(3500.5m, ConsultasIaPlanilla.Numero(ConsultasIaPlanilla.Valor(p.Filas[0], p.Indice("Precio"))));
        Assert.Equal(2.125m, ConsultasIaPlanilla.Numero(ConsultasIaPlanilla.Valor(p.Filas[1], p.Indice("Precio"))));
        Assert.Contains("Producto", p.ParaLaIa());
    }

    [Fact]
    public void Leer_Csv_ConPuntoYComa()
    {
        var csv = Encoding.UTF8.GetBytes("Descripcion;Precio\nFideos 500 g;$ 1.234,50\nArroz;980\n");
        var p = ConsultasIaPlanilla.Leer("lista.csv", csv);
        Assert.Equal(2, p.Filas.Count);
        Assert.Equal(1234.50m, ConsultasIaPlanilla.Numero(p.Filas[0][1]));
    }

    [Theory]
    [InlineData("1.234,50", 1234.50)]
    [InlineData("1,234.50", 1234.50)]
    [InlineData("$ 980", 980)]
    [InlineData("12,5", 12.5)]
    [InlineData("1.234.567", 1234567)]
    [InlineData("1.500", 1500)]
    [InlineData("2.1250", 2.125)]
    [InlineData("1500.5", 1500.5)]
    [InlineData("", 0)]
    [InlineData("sin precio", 0)]
    public void Numero_EntiendeLasFormasHabituales(string texto, double esperado)
        => Assert.Equal((decimal)esperado, ConsultasIaPlanilla.Numero(texto));

    [Fact]
    public void Leer_RechazaOtrosArchivosYPlanillasVacias()
    {
        // Desde 2026-12-16 las fotos, los PDF y los textos se aceptan (la IA los lee); otros formatos no.
        Assert.Throws<InvalidOperationException>(() => ConsultasIaPlanilla.Leer("programa.exe", [1, 2, 3]));
        Assert.Throws<InvalidOperationException>(() => ConsultasIaPlanilla.Leer("vacia.csv", Encoding.UTF8.GetBytes("solo un titulo\n")));
    }

    [Fact]
    public void FilasDePlanilla_UsaLasColumnasElegidasYElRubroParaTodos()
    {
        var p = ConsultasIaPlanilla.Leer("l.csv", Encoding.UTF8.GetBytes("Cod;Detalle;P. venta;Costo\nX1;Galletitas;1.500;900\n;;;\nX2;Mate cocido;700;\n"));
        var (items, error) = ConsultasIaTareasService.FilasDePlanilla(p, "Cod", "detalle", "", "", "", "Costo", "P. venta", "ALMACEN");
        Assert.Null(error);
        Assert.Equal(2, items.Count);
        Assert.Equal(new ConsultasIaTareasService.ItemAlta("X1", "Galletitas", "", "ALMACEN", "", 900, 1500, 0), items[0]);
        Assert.Equal(0, items[1].Costo);
    }

    [Fact]
    public void FilasDePlanilla_SinLaColumnaDeDescripcion_DiceCualesHay()
    {
        var p = ConsultasIaPlanilla.Leer("l.csv", Encoding.UTF8.GetBytes("Cod;Detalle\nX1;Galletitas\n"));
        var (items, error) = ConsultasIaTareasService.FilasDePlanilla(p, "Cod", "Nombre", "", "", "", "", "", "");
        Assert.Empty(items);
        Assert.Contains("Cod, Detalle", error);
    }

    [Fact]
    public void Existentes_EncuentraPorCodigoBarraYDescripcionSinImportarMayusculas()
    {
        var e = new ConsultasIaTareasService.Existentes();
        e.Agregar(" 0001 ", "YERBA 1 KG", "779123", "ALM");
        Assert.Contains("0001", e.Codigos);
        Assert.True(e.PorBarra.ContainsKey("779123"));
        Assert.True(e.PorDescripcion.ContainsKey("yerba 1 kg"));
        Assert.Equal(["0001"], e.PorRubro["alm"]);
    }

    [Fact]
    public void FuenteAyuda_SeparaLaMarcaDelTexto()
    {
        var (texto, id) = ConsultasIaFuenteAyuda.Separar("Entrá a **Ventas**.\n[[fuente:ventas/cobrar]]");
        Assert.Equal("Entrá a **Ventas**.", texto);
        Assert.Equal("ventas/cobrar", id);
        Assert.Equal(("Hola", (string?)null), ConsultasIaFuenteAyuda.Separar("Hola"));
        Assert.Equal("Tocá [[bi:plus]] **Nuevo**", ConsultasIaFuenteAyuda.SinMarca("Tocá [[bi:plus]] **Nuevo**"));
    }

    [Fact]
    public void Herramientas_LaDePlanillaSoloSeOfreceConPlanillaYPermiso()
    {
        static IEnumerable<string> Nombres(System.Text.Json.Nodes.JsonArray a) => a.Select(n => n!["function"]!["name"]!.GetValue<string>());
        Assert.DoesNotContain(ConsultasIaTareasService.AltaArticulosPlanilla, Nombres(ConsultasIaTareasService.Definiciones(true)));
        Assert.DoesNotContain(ConsultasIaTareasService.AltaArticulosPlanilla, Nombres(ConsultasIaTareasService.Definiciones(false, true)));
        Assert.Contains(ConsultasIaTareasService.AltaArticulosPlanilla, Nombres(ConsultasIaTareasService.Definiciones(true, true)));
        Assert.True(ConsultasIaTareasService.EsTarea(ConsultasIaTareasService.AltaArticulosPlanilla));
    }
}
