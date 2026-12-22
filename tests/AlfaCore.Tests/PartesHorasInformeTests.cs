using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

public class PartesHorasInformeTests
{
    private static ParteHoraGridItemDto Parte(long id, string fecha, int min, string estado = ParteHoraEstadoKeys.Aprobado, string tecnico = "Franco", string cliente = "100", bool fact = true)
        => new()
        {
            IdParteHora = id, Fecha = DateTime.Parse(fecha), Minutos = min, Estado = estado, TecnicoNombre = tecnico,
            ClienteCodigo = cliente, ClienteNombre = "Cliente " + cliente, Facturable = fact, Descripcion = "Tarea " + id,
            TipoTrabajo = ParteHoraTipoTrabajoKeys.Soporte
        };

    private static readonly ParteHoraGridItemDto[] Datos =
    [
        Parte(1, "2026-12-01", 60),                                  // martes, semana del 30/11
        Parte(2, "2026-12-06", 30),                                  // domingo, misma semana
        Parte(3, "2026-12-07", 45, tecnico: "Marcos"),               // lunes, semana siguiente
        Parte(4, "2026-12-08", 20, ParteHoraEstadoKeys.Rechazado),
        Parte(5, "2027-01-02", 15, ParteHoraEstadoKeys.Borrador, fact: false),
    ];

    [Fact]
    public void AgrupaPorSemanaConLunesComoInicio()
    {
        var i = PartesHorasInformeExportador.Armar(new() { Agrupacion = ParteHoraInformeAgrupacion.Semana }, "X", Datos);
        Assert.Equal(3, i.Periodos.Count);
        Assert.Equal(90, i.Periodos[0].Minutos); // domingo 6/12 cae en la semana del lunes 30/11
        Assert.Equal(45, i.Periodos[1].Minutos);
    }

    [Fact]
    public void AgrupaPorMesYAnio()
    {
        var mes = PartesHorasInformeExportador.Armar(new() { Agrupacion = ParteHoraInformeAgrupacion.Mes }, "X", Datos);
        Assert.Equal(["Diciembre 2026", "Enero 2027"], mes.Periodos.Select(p => p.Etiqueta));
        var anio = PartesHorasInformeExportador.Armar(new() { Agrupacion = ParteHoraInformeAgrupacion.Anio }, "X", Datos);
        Assert.Equal(2, anio.Periodos.Count);
    }

    [Theory]
    [InlineData(ParteHoraInformeEstados.Aprobados, 3, 135)]
    [InlineData(ParteHoraInformeEstados.SinRechazados, 4, 150)]
    [InlineData(ParteHoraInformeEstados.Todos, 5, 170)]
    public void FiltraPorEstado(ParteHoraInformeEstados estados, int partes, int minutos)
    {
        var i = PartesHorasInformeExportador.Armar(new() { Estados = estados }, "X", Datos);
        Assert.Equal(partes, i.Partes);
        Assert.Equal(minutos, i.Minutos);
    }

    [Fact]
    public void FacturablesYDesglosePorTecnico()
    {
        var i = PartesHorasInformeExportador.Armar(new() { Tipo = ParteHoraInformeTipo.Cliente }, "X", Datos);
        Assert.Equal(135, i.MinutosFacturables); // el borrador no es facturable
        Assert.Equal(["Franco", "Marcos"], i.Desglose.Select(d => d.Etiqueta));
    }

    [Fact]
    public void GeneraExcelYPdfSinErrores()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        foreach (var tipo in new[] { ParteHoraInformeTipo.Cliente, ParteHoraInformeTipo.Tecnico })
        {
            var i = PartesHorasInformeExportador.Armar(new() { Tipo = tipo }, "Sujeto", Datos);
            Assert.True(PartesHorasInformeExportador.Excel(i).Length > 1000);
            Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(PartesHorasInformeExportador.Pdf(i), 0, 4));
        }
        var vacio = PartesHorasInformeExportador.Armar(new(), "Sujeto", []);
        Assert.True(PartesHorasInformeExportador.Excel(vacio).Length > 1000);
        Assert.True(PartesHorasInformeExportador.Pdf(vacio).Length > 500);
    }

    [Fact]
    public void GeneraConsumoEnExcelYPdf()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        List<ParteHoraResumenClienteDto> clientes =
        [
            new() { ClienteCodigo = "100", ClienteNombre = "Uno", MinutosTrabajados = 205, MinutosFacturables = 169, MinutosIncluidos = 120, ToleranciaMinutos = 10, Tickets = 3 },
            new() { ClienteCodigo = "200", ClienteNombre = "Dos", MinutosTrabajados = 30, MinutosExcedentes = 30, CostoInterno = 1500.5m }
        ];
        Assert.True(PartesHorasInformeExportador.ConsumoExcel(clientes, "Del 01/12/2026 al 22/12/2026").Length > 1000);
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(PartesHorasInformeExportador.ConsumoPdf(clientes, "Del 01/12/2026 al 22/12/2026"), 0, 4));
    }
}
