using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>Monitor de Clientes: marca "Requiere revisión manual" (2026-12-17).</summary>
public sealed class MonitorRevisionManualTests
{
    private static readonly DateTime Ahora = new(2026, 12, 17, 10, 0, 0);

    [Fact]
    public void AplicarSeguimiento_CargaLaRevisionManual()
    {
        var fila = new MonitorFilaDto { IdOrigen = 7, TipoCodigo = "BACKUP_NUBE", Estado = MonitorEstado.Critico };

        MonitorClientesService.AplicarSeguimiento([fila],
        [
            new MonitorClientesService.SeguimientoFila
            {
                IdOrigen = 7, TipoCodigo = "BACKUP_NUBE", Destino = string.Empty,
                RevisionManualPor = " alberto ", RevisionManualFecha = Ahora
            }
        ], Ahora);

        Assert.True(fila.RequiereRevisionManual);
        Assert.Equal("alberto", fila.RevisionManualPor);
        Assert.Equal(Ahora, fila.RevisionManualFecha);
        Assert.False(fila.Tomado);
    }

    private static readonly IReadOnlyList<string> Textos = MonitorRevisionManual.Textos(MonitorRevisionManual.TextosPorDefecto);
    private static readonly IReadOnlyList<string> Controles = MonitorRevisionManual.Controles(MonitorRevisionManual.ControlesPorDefecto);

    private static MonitorFilaDto Fila(string tipo, MonitorEstado estado, string? mensaje)
        => new() { IdOrigen = 1, TipoCodigo = tipo, TipoNombre = tipo, Estado = estado, Mensaje = mensaje };

    [Fact]
    public void Detectar_PermisoDeWindowsEnElMensaje()
    {
        var fila = Fila("BACKUP_NUBE", MonitorEstado.Critico,
            @"Backup NO realizado: No hay permiso para modificar c:\Bck\ALFANET\SISTEMA.RAR Usuario de Windows: Sistemas");

        MonitorRevisionManual.Detectar([fila], Textos, Controles);

        Assert.True(fila.RequiereRevisionManual);
        Assert.False(fila.RevisionManualMarcada);
        Assert.Contains("no hay permiso", fila.RevisionManualAutomatica);
    }

    [Theory]
    [InlineData("ACCESO DENEGADO al archivo")]
    [InlineData("No hay espacio suficiente en el disco")]
    [InlineData("Falta espacio en disco en D:")]
    public void Detectar_SinImportarMayusculasNiAcentos(string mensaje)
    {
        var fila = Fila("BACKUP", MonitorEstado.Aviso, mensaje);
        MonitorRevisionManual.Detectar([fila], Textos, Controles);
        Assert.True(fila.RequiereRevisionManual);
    }

    [Fact]
    public void Detectar_ErroresPasajerosNoRequierenRevision()
    {
        var sinInternet = Fila("BACKUP_NUBE", MonitorEstado.Critico, "Backup SQL correcto, pero fallo la subida: intento 1: tiempo de espera agotado");
        var sinMensaje = Fila("REPORTE", MonitorEstado.Critico, null);

        MonitorRevisionManual.Detectar([sinInternet, sinMensaje], Textos, Controles);

        Assert.False(sinInternet.RequiereRevisionManual);
        Assert.False(sinMensaje.RequiereRevisionManual);
    }

    [Fact]
    public void Detectar_ControlesQueSiempreSonManuales()
    {
        var disco = Fila("DISCO", MonitorEstado.Critico, "C: 2 GB libres");
        var certificado = Fila("CERT_ARCA", MonitorEstado.Aviso, "No se encuentra el archivo");

        MonitorRevisionManual.Detectar([disco, certificado], Textos, Controles);

        Assert.True(disco.RequiereRevisionManual);
        Assert.True(certificado.RequiereRevisionManual);
    }

    [Fact]
    public void Detectar_NoMarcaFilasEnOkNiSinDatos()
    {
        var ok = Fila("DISCO", MonitorEstado.Ok, "No hay permiso");
        var sinDatos = Fila("BACKUP", MonitorEstado.SinDatos, "No hay permiso");

        MonitorRevisionManual.Detectar([ok, sinDatos], Textos, Controles);

        Assert.False(ok.RequiereRevisionManual);
        Assert.False(sinDatos.RequiereRevisionManual);
    }

    [Fact]
    public void Detectar_ConfiguracionVaciaApagaLaRegla()
    {
        var fila = Fila("DISCO", MonitorEstado.Critico, "No hay permiso");

        MonitorRevisionManual.Detectar([fila], MonitorRevisionManual.Textos(""), MonitorRevisionManual.Controles(""));

        Assert.False(fila.RequiereRevisionManual);
    }

    [Fact]
    public void Detectar_RespetaLaMarcaManual()
    {
        var fila = Fila("TAREA", MonitorEstado.Critico, "Proceso no encontrado");
        fila.RevisionManualPor = "alberto";

        MonitorRevisionManual.Detectar([fila], Textos, Controles);

        Assert.True(fila.RequiereRevisionManual);
        Assert.True(fila.RevisionManualMarcada);
        Assert.Null(fila.RevisionManualAutomatica);
    }

    [Fact]
    public void AplicarSeguimiento_SinMarcaNoRequiereRevision()
    {
        var fila = new MonitorFilaDto { IdOrigen = 7, TipoCodigo = "BACKUP_NUBE", Estado = MonitorEstado.Critico };

        MonitorClientesService.AplicarSeguimiento([fila],
        [
            new MonitorClientesService.SeguimientoFila { IdOrigen = 7, TipoCodigo = "BACKUP_NUBE", Destino = string.Empty, TomadoPor = "alberto" }
        ], Ahora);

        Assert.False(fila.RequiereRevisionManual);
        Assert.Null(fila.RevisionManualFecha);
        Assert.True(fila.Tomado);
    }
}
