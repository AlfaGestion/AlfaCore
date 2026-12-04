using AlfaCore.Models;
using AlfaCore.Services;
using AlfaCore.Services.ConsultasIa;
using Xunit;

namespace AlfaCore.Tests;

public sealed class ConsultasIaModuloTests
{
    private static readonly DateTime Ahora = new(2026, 12, 4, 15, 0, 0, DateTimeKind.Utc);

    private static ClienteModuloDto M(string estado, bool activo, DateTime? vence = null) =>
        new() { IdModulo = 7, Codigo = ConsultasIaClaves.CodigoModuloCentral, Estado = estado, EstaActivo = activo, PruebaVenceUtc = vence, PlanNombre = "Consultas" };

    [Fact]
    public void EnPruebaMuestraLosDiasRestantesRedondeandoParaArriba()
    {
        var m = ConsultasIaModuloDto.Desde("112", M(ClienteModuloEstados.Prueba, true, Ahora.AddDays(4).AddHours(2)), Ahora);
        Assert.True(m.Habilitado);
        Assert.True(m.EnPrueba);
        Assert.Equal(5, m.DiasRestantes);
        Assert.Null(m.Motivo);
        Assert.False(m.PuedeSolicitar);
    }

    [Fact]
    public void ElUltimoDiaDeLaPruebaCuentaComoUno()
    {
        var m = ConsultasIaModuloDto.Desde("112", M(ClienteModuloEstados.Prueba, true, Ahora.AddMinutes(30)), Ahora);
        Assert.Equal(1, m.DiasRestantes);
    }

    [Fact]
    public void ContratadoNoEsPrueba()
    {
        var m = ConsultasIaModuloDto.Desde("112", M(ClienteModuloEstados.Activo, true), Ahora);
        Assert.True(m.Habilitado);
        Assert.False(m.EnPrueba);
        Assert.Equal(0, m.DiasRestantes);
    }

    [Fact]
    public void PruebaVencidaBloqueaYDiceCuandoTermino()
    {
        var m = ConsultasIaModuloDto.Desde("112", M(ClienteModuloEstados.Suspendido, false, Ahora.AddDays(-2)), Ahora);
        Assert.False(m.Habilitado);
        Assert.Contains("prueba sin cargo", m.Motivo);
        Assert.True(m.PuedeSolicitar);
    }

    [Fact]
    public void SolicitadoNoSePuedeVolverAPedir()
    {
        var m = ConsultasIaModuloDto.Desde("112", M(ClienteModuloEstados.Solicitado, false), Ahora);
        Assert.True(m.Solicitado);
        Assert.False(m.PuedeSolicitar);
        Assert.Contains("ALFA NET", m.Motivo);
    }

    [Fact]
    public void SinContratoOfrecePrueba()
    {
        var m = ConsultasIaModuloDto.Desde("112", M(string.Empty, false), Ahora);
        Assert.True(m.PuedeSolicitar);
        Assert.Contains("prueba sin cargo", m.Motivo);
    }

    [Theory]
    [InlineData(2000000, "ARS", "Conversaciones", "ANUAL", "plan Conversaciones: ARS 2.000.000 por año")]
    [InlineData(15, "USD", null, null, "USD 15 por mes")]
    [InlineData(0, "ARS", "Gratis", "MENSUAL", "sin costo")]
    [InlineData(500, "ARS", "Packs", "CREDITOS", "plan Packs: ARS 500")]
    public void ElRecordatorioDiceElPrecioDelPlan(decimal precio, string moneda, string? plan, string? tipo, string esperado) =>
        Assert.Equal(esperado, ModuloPruebaRecordatorioHostedService.PrecioTexto(
            new PruebaModuloRecordatorioDto { Precio = precio, Moneda = moneda, PlanNombre = plan, TipoFacturacion = tipo }));

    [Fact]
    public void ElPedidoDePruebaSeRecuerdaUnaSemana()
    {
        var hoy = new DateTime(2026, 12, 4, 10, 0, 0);
        var p = ConsultasIaService.LeerPedido("2026-12-01 09:30|Administrador", hoy)!;
        Assert.Equal(new DateTime(2026, 12, 1, 9, 30, 0), p.Fecha);
        Assert.Equal("Administrador", p.Usuario);
        Assert.Null(ConsultasIaService.LeerPedido("2026-11-20 09:30|Administrador", hoy));
        Assert.Null(ConsultasIaService.LeerPedido("", hoy));
        Assert.Null(ConsultasIaService.LeerPedido("cualquier cosa", hoy));
    }

    [Fact]
    public void ElMailDelPedidoTraeLosDatosYLosPasosParaActivarlo()
    {
        var d = new ConsultasIaService.PedidoPruebaMail("Kiosco <Lo de Ana>", "112012807", 4271, "ALFANET EN VB6", "Administrador", "ana@x.com",
            "Consultas con IA todavía no está activo para tu empresa.", Contratar: false, SolicitudRegistrada: true, Negocio: "Rubro del negocio: Kioscos.");
        Assert.Equal("[Consultas IA] Pide la prueba sin cargo: Kiosco <Lo de Ana>", ConsultasIaService.AsuntoPedido(d));
        var html = ConsultasIaService.CuerpoPedido(d);
        Assert.Contains("Kiosco &lt;Lo de Ana&gt;", html);
        Assert.Contains("4271 &#183; ALFANET EN VB6", html);
        Assert.Contains("CONSULTAS_IA", html);
        Assert.Contains("Administrar → Solicitudes", html);
        Assert.StartsWith("[Consultas IA] Quiere contratarlo", ConsultasIaService.AsuntoPedido(d with { Contratar = true }));
    }

    [Fact]
    public void ElMailDeLaPruebaActivadaSolaAvisaQueNoHayQueHacerNada()
    {
        var d = new ConsultasIaService.PedidoPruebaMail("Cintas", "112000001", 4271, "LEXIS", "SISTEMAS", "", "", Contratar: false,
            SolicitudRegistrada: false, Negocio: null, AutoActivada: true, DiasPrueba: 7);
        Assert.Equal("[Consultas IA] Activó la prueba sin cargo: Cintas", ConsultasIaService.AsuntoPedido(d));
        var html = ConsultasIaService.CuerpoPedido(d);
        Assert.Contains("(7 días)", html);
        Assert.Contains("No hay que hacer nada", html);
        Assert.DoesNotContain("Para activarlo", html);
    }

    [Fact]
    public void SiLaActivacionSolaFallaElPedidoTraeElMotivo()
    {
        var d = new ConsultasIaService.PedidoPruebaMail("Cintas", "112000001", 4271, "LEXIS", "SISTEMAS", "", "", Contratar: false,
            SolicitudRegistrada: true, Negocio: null, ErrorAuto: "No se pudo conectar <SQL>");
        var html = ConsultasIaService.CuerpoPedido(d);
        Assert.Contains("No se pudo conectar &lt;SQL&gt;", html);
        Assert.Contains("Para activarlo", html);
    }
}
