using AlfaCore.Models;

namespace AlfaCore.Services;

/// <summary>Reglas puras de la previsión por evento: qué día del año anterior se mira y cuánto se ajusta.</summary>
public static class ProduccionEventoCalculo
{
    /// <summary>Evento activo que cubre la fecha y el día de referencia que le corresponde (mismo lugar dentro del evento).</summary>
    public static (ProduccionEvento Evento, DateTime Referencia)? Buscar(IEnumerable<ProduccionEvento> eventos, DateTime fecha)
    {
        var f = fecha.Date;
        var e = eventos.Where(x => x.Activo && x.Desde.Date <= f && f <= x.Hasta.Date).OrderByDescending(x => x.Desde).FirstOrDefault();
        return e is null ? null : (e, e.RefDesde.Date.AddDays((f - e.Desde.Date).Days));
    }

    /// <summary>Día del año anterior que corresponde a la fecha: el mismo lugar dentro del evento, sin salirse de él.</summary>
    public static DateTime DiaDeReferencia(ProduccionEvento e, DateTime fecha)
    {
        var largo = Math.Max((e.Hasta.Date - e.Desde.Date).Days, 0);
        return e.RefDesde.Date.AddDays(Math.Clamp((fecha.Date - e.Desde.Date).Days, 0, largo));
    }

    /// <summary>Unidades vendidas el día de referencia más el porcentaje del evento (negativo = se espera menos).</summary>
    public static decimal Ajustar(decimal unidadesReferencia, decimal porcentaje)
        => Math.Round(Math.Max(unidadesReferencia, 0m) * Math.Max(1m + porcentaje / 100m, 0m), 2);

    public static string? Validar(ProduccionEvento e)
    {
        if (string.IsNullOrWhiteSpace(e.Nombre)) return "Poné el nombre del evento.";
        if (e.Nombre.Trim().Length > 80) return "El nombre del evento admite hasta 80 caracteres.";
        if (e.Hasta.Date < e.Desde.Date) return "La fecha «hasta» no puede ser anterior a «desde».";
        if ((e.Hasta.Date - e.Desde.Date).Days > 31) return "Un evento admite hasta 32 días.";
        if (e.RefDesde.Date >= e.Desde.Date) return "El día de referencia tiene que ser anterior al evento (el del año pasado).";
        if (e.Porcentaje is < -100m or > 1000m) return "El porcentaje tiene que estar entre -100 y 1000.";
        return null;
    }
}
