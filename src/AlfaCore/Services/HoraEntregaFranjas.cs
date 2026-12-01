using System.Globalization;

namespace AlfaCore.Services;

/// <summary>
/// Franjas horarias seleccionables (por ejemplo la hora de entrega de una nota de pedido):
/// un rango del día dividido en pasos fijos de minutos. Utilidad pura, reutilizable por otros
/// módulos (Salón/reservas) y por el componente <c>AlfaTimeSlotSelect</c>.
/// </summary>
public static class HoraEntregaFranjas
{
    public const string ClaveDesde = "NP_HORA_ENTREGA_DESDE";
    public const string ClaveHasta = "NP_HORA_ENTREGA_HASTA";
    public const string ClavePasoMin = "NP_HORA_ENTREGA_PASO_MIN";

    public static readonly TimeOnly DesdePorDefecto = new(6, 0);
    public static readonly TimeOnly HastaPorDefecto = new(20, 0);
    public const int PasoMinPorDefecto = 15;

    /// <summary>Lee "HH:mm"; si el texto no es válido devuelve el valor por defecto.</summary>
    public static TimeOnly ParseHora(string? texto, TimeOnly porDefecto)
        => TimeOnly.TryParseExact(texto?.Trim(), ["HH:mm", "H:mm", "HH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var hora)
            ? hora
            : porDefecto;

    /// <summary>Paso en minutos: entre 1 y 240; si no es válido usa el valor por defecto.</summary>
    public static int ParsePasoMin(string? texto)
        => int.TryParse(texto?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var paso) && paso is >= 1 and <= 240
            ? paso
            : PasoMinPorDefecto;

    /// <summary>Todas las horas desde <paramref name="desde"/> hasta <paramref name="hasta"/> (inclusive) de a <paramref name="pasoMin"/>.</summary>
    public static IReadOnlyList<TimeOnly> Generar(TimeOnly desde, TimeOnly hasta, int pasoMin)
    {
        var paso = pasoMin is >= 1 and <= 240 ? pasoMin : PasoMinPorDefecto;
        if (hasta < desde)
            (desde, hasta) = (hasta, desde);

        var franjas = new List<TimeOnly>();
        for (var minutos = (int)desde.ToTimeSpan().TotalMinutes; minutos <= (int)hasta.ToTimeSpan().TotalMinutes; minutos += paso)
            franjas.Add(TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(minutos)));
        return franjas;
    }

    /// <summary>Indica si la hora cae exactamente en una de las franjas del rango.</summary>
    public static bool EstaEnFranja(TimeOnly hora, TimeOnly desde, TimeOnly hasta, int pasoMin)
        => Generar(desde, hasta, pasoMin).Contains(new TimeOnly(hora.Hour, hora.Minute));

    public static string Formatear(TimeOnly hora)
        => hora.ToString("HH:mm", CultureInfo.InvariantCulture);
}
