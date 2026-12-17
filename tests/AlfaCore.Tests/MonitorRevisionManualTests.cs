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
