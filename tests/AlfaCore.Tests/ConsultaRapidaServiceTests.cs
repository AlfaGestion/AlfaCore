using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>F4 en todo el sistema (2026-12-23): la ventana de consulta única de la sesión.</summary>
public sealed class ConsultaRapidaServiceTests
{
    [Theory]
    [InlineData("clientes", VentanaConsultaTipo.Clientes)]
    [InlineData("ARTICULOS", VentanaConsultaTipo.Articulos)]
    [InlineData(" proveedores ", VentanaConsultaTipo.Proveedores)]
    [InlineData("cuentas", null)]
    [InlineData(null, null)]
    public void NormalizaElTipoDeLaMarcaDelCampo(string? marca, string? esperado)
        => Assert.Equal(esperado, ConsultaRapidaService.Normalizar(marca));

    [Fact]
    public async Task SinVentanaEnElLayoutNoAbreNada()
    {
        var servicio = new ConsultaRapidaService();
        Assert.Null(await servicio.ElegirAsync(VentanaConsultaTipo.Clientes, "alfa"));
        Assert.Null(servicio.Actual);
    }

    [Fact]
    public async Task DevuelveLaFilaElegidaYCierraLaConsulta()
    {
        var servicio = new ConsultaRapidaService();
        servicio.Changed += () => { };
        var espera = servicio.ElegirAsync("clientes", " alfa ");
        Assert.Equal(new ConsultaRapidaService.Pedido(VentanaConsultaTipo.Clientes, "alfa"), servicio.Actual);

        servicio.Terminar(new VentanaConsultaFila { Clave = "112010002" });

        Assert.Equal("112010002", (await espera)?.Clave);
        Assert.Null(servicio.Actual);
    }

    [Fact]
    public async Task UnaConsultaNuevaDejaSinEleccionALaAnterior()
    {
        var servicio = new ConsultaRapidaService();
        servicio.Changed += () => { };
        var primera = servicio.ElegirAsync(VentanaConsultaTipo.Articulos, null);
        var segunda = servicio.ElegirAsync(VentanaConsultaTipo.Clientes, null);

        Assert.Null(await primera);
        servicio.Terminar(null);
        Assert.Null(await segunda);
    }

    [Fact]
    public async Task LaPantallaRegistradaAbreLoElegidoYAlSalirSeQuita()
    {
        var servicio = new ConsultaRapidaService();
        servicio.Changed += () => { };
        string? abierto = null;
        var registro = servicio.RegistrarPantalla(VentanaConsultaTipo.Proveedores, fila => { abierto = fila.Clave; return Task.CompletedTask; });

        var consulta = servicio.ConsultarPantallaAsync();
        Assert.Equal(VentanaConsultaTipo.Proveedores, servicio.Actual?.Tipo);
        servicio.Terminar(new VentanaConsultaFila { Clave = "211010001" });
        Assert.True(await consulta);
        Assert.Equal("211010001", abierto);

        registro.Dispose();
        Assert.False(await servicio.ConsultarPantallaAsync());
    }
}
