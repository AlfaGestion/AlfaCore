using Xunit;
using AlfaCore.Models;
using AlfaCore.Services;

namespace AlfaCore.Tests;

public sealed class TicketInformeAvisosTests
{
    private static readonly DateTime Ahora = new(2026, 12, 4, 12, 0, 0);

    [Fact]
    public void ConTecnico_AvisaSoloAlTecnico()
    {
        Assert.True(TicketInformeAvisos.EsParaUsuario("FRANCO", "alberto", ["franco"], "franco", ["alberto"]));
        Assert.False(TicketInformeAvisos.EsParaUsuario("FRANCO", "alberto", [], "alberto", ["alberto"]));
    }

    [Fact]
    public void SinTecnico_AvisaACoordinadores_YSiNoHay_AQuienEscribioElInforme()
    {
        Assert.True(TicketInformeAvisos.EsParaUsuario("", "alberto", [], "Marcos", ["marcos", "lucia"]));
        Assert.False(TicketInformeAvisos.EsParaUsuario("", "alberto", [], "alberto", ["marcos"]));
        Assert.True(TicketInformeAvisos.EsParaUsuario("", "Administrador", [], "administrador", []));
        Assert.False(TicketInformeAvisos.EsParaUsuario("", "", [], "administrador", []));
    }

    [Fact]
    public void Campana_MuestraConformeYConsultaDelResponsable_ConLinkAlTicket()
    {
        var respuestas = new[]
        {
            new AvisoInformeRespuestaFuente(1, 12, 193, "T1", "alberto", TicketInformeRespuestaTipos.Conforme, "Solange", "", "Cliente SA", Ahora.AddHours(-1)),
            new AvisoInformeRespuestaFuente(2, 12, 193, "T1", "alberto", TicketInformeRespuestaTipos.Consulta, "", "¿Y la sucursal 3?", "Cliente SA", Ahora.AddHours(-2)),
            new AvisoInformeRespuestaFuente(3, 13, 194, "OTRO", "alberto", TicketInformeRespuestaTipos.Consulta, "", "No es mío", "Otro SA", Ahora.AddHours(-1)),
            new AvisoInformeRespuestaFuente(4, 12, 193, "T1", "alberto", TicketInformeRespuestaTipos.Conforme, "", "", "Cliente SA", Ahora.AddDays(-20))
        };

        var avisos = CentroAvisosService.ConstruirAvisos([], [], ["T1"], "franco", new HashSet<string>(), Ahora, respuestasInformes: respuestas)
            .Where(a => a.Tipo == AvisoTipos.InformeCliente).ToList();

        Assert.Equal(2, avisos.Count);
        var conforme = Assert.Single(avisos, a => a.Clave == "tkinf:1");
        Assert.Contains("conforme", conforme.Titulo);
        Assert.Contains("Solange (Cliente SA)", conforme.Detalle);
        Assert.Equal("/tickets?id=12", conforme.Ruta);
        var consulta = Assert.Single(avisos, a => a.Clave == "tkinf:2");
        Assert.Contains("consulta", consulta.Titulo);
        Assert.Contains("¿Y la sucursal 3?", consulta.Detalle);
    }

    [Fact]
    public void MensajeWhatsAppConsulta_DiceQuienEscribeYDeQueTicket()
    {
        var informe = new TicketInformePublicoDto { NumeroTicket = 193, TituloTicket = "Leyenda en ticket factura", Cliente = "Cliente SA" };
        Assert.Equal("Hola, soy Solange, de Cliente SA. Tengo una consulta sobre el informe del ticket #193 (Leyenda en ticket factura): ",
            informe.MensajeWhatsAppConsulta("Solange"));
        Assert.StartsWith("Hola, te escribo de parte de Cliente SA.", informe.MensajeWhatsAppConsulta(""));
    }

    [Fact]
    public void LinkWhatsAppConsulta_VaAlNumeroDeSoporte_ConElTextoDelCliente()
    {
        var informe = new TicketInformePublicoDto { NumeroTicket = 201, TituloTicket = "Ticket probando", Cliente = "ALFA NET PLUS" };
        var link = InformeDocumento.LinkWhatsApp("+54 9 11 5148-0148", informe.MensajeWhatsAppConsulta("Solange") + "¿Aplica a la sucursal 3?");
        Assert.StartsWith("https://wa.me/5491151480148?text=", link);
        var texto = Uri.UnescapeDataString(link[(link.IndexOf("text=", StringComparison.Ordinal) + 5)..]);
        Assert.Equal("Hola, soy Solange, de ALFA NET PLUS. Tengo una consulta sobre el informe del ticket #201 (Ticket probando): ¿Aplica a la sucursal 3?", texto);
    }
}
