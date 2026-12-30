using AlfaCore.Models;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>
/// Aviso de superposicion al cerrar una conversacion: minutos del tramo que ya cubren otros partes
/// (p. ej. la sesion de IA que registra sola el tiempo del mismo cliente).
/// </summary>
public sealed class ParteHoraSuperposicionTests
{
    private static readonly DateTime Dia = new(2026, 12, 30);

    private static DateTime H(int hora, int minuto) => Dia.AddHours(hora).AddMinutes(minuto);

    [Fact]
    public void Parte_dentro_del_tramo_cubre_su_duracion()
    {
        // Caso real 30/12: conversacion 11:38-13:25 y sesion IA 12:52-13:31.
        var cubiertos = ParteHoraSuperposicion.MinutosCubiertos(H(11, 38), H(13, 25), [(H(12, 52), H(13, 31))]);

        Assert.Equal(33, cubiertos); // solo cuenta hasta el fin del tramo (13:25)
    }

    [Fact]
    public void Tramos_que_se_pisan_no_se_descuentan_dos_veces()
    {
        var cubiertos = ParteHoraSuperposicion.MinutosCubiertos(H(10, 0), H(12, 0),
            [(H(10, 0), H(10, 40)), (H(10, 30), H(11, 0)), (H(11, 30), H(11, 45))]);

        Assert.Equal(75, cubiertos); // 10:00-11:00 + 11:30-11:45
    }

    [Fact]
    public void Tramo_fuera_de_rango_o_invertido_no_cubre()
    {
        Assert.Equal(0, ParteHoraSuperposicion.MinutosCubiertos(H(10, 0), H(11, 0), [(H(11, 0), H(12, 0))]));
        Assert.Equal(0, ParteHoraSuperposicion.MinutosCubiertos(H(10, 0), H(11, 0), [(H(10, 30), H(10, 10))]));
        Assert.Equal(0, ParteHoraSuperposicion.MinutosCubiertos(H(11, 0), H(10, 0), [(H(10, 0), H(11, 0))]));
    }

    [Fact]
    public void Sin_cubrir_nunca_es_negativo()
    {
        Assert.Equal(74, ParteHoraSuperposicion.MinutosSinCubrir(107, 33));
        Assert.Equal(0, ParteHoraSuperposicion.MinutosSinCubrir(30, 45));
        Assert.Equal(30, ParteHoraSuperposicion.MinutosSinCubrir(30, -5));
    }
}
