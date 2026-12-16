using AlfaCore.Models;
using AlfaCore.Services;
using ClosedXML.Excel;
using Xunit;

namespace AlfaCore.Tests;

public sealed class ControlArcaPercepcionesTests
{
    private static ConciliacionArchivo Libro(params object[][] filas)
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Hoja1");
        for (var f = 0; f < filas.Length; f++)
            for (var c = 0; c < filas[f].Length; c++)
                ws.Cell(f + 1, c + 1).Value = filas[f][c] is double n ? n : filas[f][c].ToString();
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return new("prueba.xlsx", ms.ToArray());
    }

    private static ArcaMisComprobante Factura(decimal otros, int punto = 25, long numero = 689256) => new()
    { Clase = "FC", DocContraparte = "30111111118", PuntoVenta = punto, NumeroDesde = numero, Fecha = new(2026, 11, 6), OtrosTributos = otros };

    private static ArcaPercepcionInformada Perc(decimal importe, string comprobante = "2500689256", string clase = "FC", DateTime? fecha = null)
        => new("30111111118", clase, comprobante, fecha ?? new(2026, 11, 6), importe);

    [Fact]
    public void Lee_Mis_Retenciones_y_descarta_otros_impuestos_y_retenciones()
    {
        object[] Fila(string impuesto, string operacion, string comprobante) =>
            ["30111111118", impuesto, "493", "06/11/2026", "1195", operacion, 100.5, comprobante, "06/11/2026", "FACTURA"];
        var r = ControlArcaPercepciones.Leer(Libro(
            ["CUIT Agente Ret./Perc.", "Impuesto", "Regimen", "Fecha Ret./Perc.", "Numero Certificado", "Descripcion Operacion",
             "Importe Ret./Perc.", "Numero Comprobante", "Fecha Comprobante", "Descripcion Comprobante"],
            Fila("767", "PERCEPCION", "002500689256"), Fila("217", "PERCEPCION", "002500689257"),
            Fila("767", "RETENCION", "002500689258"), Fila("767", "PERCEPCION", "6986")));

        Assert.False(r.Iibb);
        Assert.Equal(2, r.Percepciones.Count);
        Assert.Equal(("2500689256", 100.5m), (r.Percepciones[0].Comprobante, r.Percepciones[0].Importe));
        Assert.Equal("6986", r.Percepciones[1].Comprobante);
    }

    [Fact]
    public void Lee_percepciones_de_ARBA_con_su_encabezado_y_el_CUIT_del_contribuyente()
    {
        var r = ControlArcaPercepciones.Leer(Libro(
            ["CUIT: 30-22222222-9"],
            ["Jurisdicción", "CUIT Agente", "Razón Social", "Fecha Percepción", "Nro. Sucursal", "Nro. Comprobante", "Tipo Comprobante", "Letra Comprobante", "Importe Percibido"],
            [916.0, "30111111118", "AGENTE", "10/11/2026", "00000", "000001300139891", "F", "A", 2417.35]));

        Assert.True(r.Iibb);
        Assert.Equal("30222222229", r.Cuit);
        var p = Assert.Single(r.Percepciones);
        Assert.Equal(("1300139891", "FC", 2417.35m), (p.Comprobante, p.Clase, p.Importe));
    }

    [Fact]
    public void Rechaza_un_archivo_que_no_es_de_percepciones()
        => Assert.Throws<InvalidOperationException>(() => ControlArcaPercepciones.Leer(Libro(["Fecha", "Importe"])));

    [Fact]
    public void Completa_solo_cuando_lo_informado_cubre_los_otros_tributos()
    {
        var completo = ControlArcaPercepciones.Cruzar(Factura(150m), [Perc(100m)], [Perc(50m)]);
        Assert.True(completo.Completo);
        Assert.Equal((100m, 50m), (completo.Iva, completo.Iibb));

        var parcial = ControlArcaPercepciones.Cruzar(Factura(150m), [Perc(100m)], []);
        Assert.False(parcial.Completo);
        Assert.Contains("Faltan 50,00", parcial.Nota);

        Assert.False(ControlArcaPercepciones.Cruzar(Factura(80m), [Perc(100m)], []).Completo);
        Assert.False(ControlArcaPercepciones.Cruzar(Factura(150m), [], []).Completo);
    }

    [Theory]
    [InlineData("002500689256", 25, 689256)]
    [InlineData("0000300000417477", 3, 417477)]
    [InlineData("000020000520315", 2, 520315)]
    [InlineData("0003500038459", 35, 38459)]
    public void Reconoce_el_numero_con_cualquier_relleno(string informado, int punto, long numero)
        => Assert.True(ControlArcaPercepciones.Cruzar(Factura(100m, punto, numero), [Perc(100m, informado.TrimStart('0'))], []).Completo);

    [Fact]
    public void No_cruza_otro_punto_de_venta_otra_clase_ni_otra_fecha_sin_punto_de_venta()
    {
        Assert.False(ControlArcaPercepciones.Cruzar(Factura(100m), [Perc(100m, "2600689256")], []).Completo);
        Assert.False(ControlArcaPercepciones.Cruzar(Factura(100m), [Perc(100m, clase: "NC")], []).Completo);
        Assert.False(ControlArcaPercepciones.Cruzar(Factura(100m), [Perc(100m, "689256", fecha: new(2026, 11, 7))], []).Completo);
        Assert.True(ControlArcaPercepciones.Cruzar(Factura(100m), [Perc(100m, "689256")], []).Completo);
    }

    [Fact]
    public void Una_diferencia_de_centavos_nunca_supera_los_otros_tributos()
    {
        var r = ControlArcaPercepciones.Cruzar(Factura(150m), [Perc(100.02m)], [Perc(50m)]);
        Assert.True(r.Completo);
        Assert.Equal(150m, r.Iva + r.Iibb);
    }
}
