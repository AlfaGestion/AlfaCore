using System.Text.RegularExpressions;
using AlfaCore.Models;

namespace AlfaCore.Services;

/// <summary>Reglas puras del seguimiento de un reparto.</summary>
public static class GuiaSeguimientoCalculo
{
    /// <summary>A partir de estos metros se avisa que la entrega se marcó lejos del domicilio.</summary>
    private const double MetrosLejos = 500;
    /// <summary>Una posición menos precisa que esto (sin GPS, por antenas) no alcanza para decir que estaba lejos.</summary>
    private const int PrecisionUtil = 200;

    /// <summary>Un aviso que se puede grabar: tipo y estado conocidos y, si es una entrega, de una parada de la guía. Un "no entregada" lleva motivo.</summary>
    public static bool Valido(RepartoEvento? e, IReadOnlySet<string> paradas) => e?.Tipo switch
    {
        RepartoEvento.Inicio or RepartoEvento.Fin => true,
        RepartoEvento.Posicion => GuiaRecorridoCalculo.Valida(e.Lat, e.Lng),
        RepartoEvento.Entrega => e.Clave is not null && paradas.Contains(e.Clave) && (e.Estado is "" or GuiaEntrega.Si or GuiaEntrega.Parcial or GuiaEntrega.No)
            && (e.Estado != GuiaEntrega.No || !string.IsNullOrWhiteSpace(e.Motivo)),
        _ => false
    };

    /// <summary>Kilómetros entre donde se marcó la entrega y el domicilio, si quedó lejos; null si está bien o no se puede saber.</summary>
    public static double? Lejos(GuiaParada p)
        => p is { Entrega: { Punto: { } marca, Precision: <= PrecisionUtil }, Confirmada: true, Punto: { } lugar } && GuiaRecorridoCalculo.Km(marca, lugar) is var km && km * 1000 > MetrosLejos ? km : null;

    /// <summary>
    /// Minutos de atraso (o de adelanto, negativos) según la última parada marcada. Null si el reparto no está en curso, si el chofer no siguió
    /// el orden o si no hay hora estimada para comparar.
    /// </summary>
    public static int? Atraso(GuiaRecorrido r, GuiaPlan plan)
    {
        if (r.Seguimiento is not { EnCurso: true }) return null;
        var hechas = r.Paradas.TakeWhile(p => p.Entrega is not null).Count();
        if (hechas == 0 || r.Paradas.Skip(hechas).Any(p => p.Entrega is not null)) return null;
        if (plan.Llegadas[hechas - 1] is not { Hora: { } hora } ll) return null;
        var previsto = r.Guia.Fecha.Date.AddMinutes(hora + ll.Espera + (r.Paradas[hechas - 1].Minutos ?? r.MinutosParada));
        var minutos = (r.Paradas[hechas - 1].Entrega!.FechaHora - previsto).TotalMinutes;
        // Más de medio día de diferencia es una guía de otra fecha, no un atraso.
        return Math.Abs(minutos) <= 720 ? (int)Math.Round(minutos) : null;
    }

    /// <summary>"recién", "hace 12 min", "hace 3 h", "el 24/12 18:05".</summary>
    public static string Hace(DateTime cuando, DateTime ahora) => (ahora - cuando).TotalMinutes switch
    {
        < 1 => "recién",
        < 60 and var m => $"hace {(int)m} min",
        < 720 and var m => $"hace {(int)(m / 60)} h",
        _ => $"el {cuando:dd/MM HH:mm}"
    };

    /// <summary>El primer teléfono que se pueda marcar de un campo escrito a mano ("4567-8901 / 15 4444-5555"). Vacío si no hay.</summary>
    public static string Telefono(string? texto)
    {
        foreach (var parte in Regex.Split(texto ?? "", @"[/;,|]|\s-\s|\s[yo]\s"))
        {
            var m = Regex.Match(parte, @"\+?\d[\d\s().\-]*");
            var numero = Regex.Replace(m.Value, @"[^\d+]", "");
            if (numero.TrimStart('+').Length is >= 6 and <= 15) return numero;
        }
        return "";
    }

    /// <summary>El celular como lo pide WhatsApp (549 + área + número). Vacío si no está completo: se elige el contacto a mano.</summary>
    public static string WhatsApp(string? telefono)
    {
        var n = Telefono(telefono).TrimStart('+');
        if (n.StartsWith("54") && n.Length >= 12) n = n[2..];
        if (n.StartsWith('9') && n.Length == 11) n = n[1..];
        n = n.TrimStart('0');
        return n.Length == 10 && !n.StartsWith("15") ? "549" + n : "";
    }

    /// <summary>Lo que ve el chofer: nada de importes ni saldos.</summary>
    public static RepartoDatos ParaElChofer(GuiaRecorrido r, string empresa, bool abierta)
    {
        var plan = GuiaRecorridoOptimizador.Planificar(r); var dia = GuiaRecorridoOptimizador.Dia(r.Guia.Fecha);
        return new()
        {
            Empresa = empresa, Guia = GuiaCargaCalculo.Numero(r.Guia.Comprobante), Fecha = r.Guia.Fecha.ToString("dd/MM/yyyy"), Chofer = r.Guia.NombreChofer.Trim(), Vehiculo = r.Guia.Vehiculo.Trim(),
            Salida = GuiaRecorridoOptimizador.Hora(r.Salida.Hora), Abierta = abierta, Iniciado = r.Seguimiento?.Inicio is not null, Terminado = r.Seguimiento?.Fin is not null, RecibioObligatorio = r.RecibioObligatorio,
            Paradas = r.Paradas.Select((p, i) => new RepartoParada
            {
                Clave = p.Clave, Nombre = p.Nombre, Domicilio = string.Join(" · ", new[] { p.Domicilio, p.Localidad }.Where(x => x.Length > 0)), Lugar = p.LugarEntrega,
                Llega = plan.Llegadas[i].Hora is { } h ? GuiaRecorridoOptimizador.Hora(h) : "",
                Recibe = p.Horarios.Count == 0 ? "" : p.Horarios.Where(x => x.Dia == dia).OrderBy(x => x.Desde).Select(x => $"{GuiaRecorridoOptimizador.Hora(x.Desde)} a {GuiaRecorridoOptimizador.Hora(x.Hasta)}").ToList() is { Count: > 0 } hoy ? string.Join(" y ", hoy) : "No recibe ese día",
                Indicaciones = p.Indicaciones, Telefono = Telefono(p.Telefono), Navegar = GuiaRecorridoCalculo.EnlaceNavegar(p),
                Comprobantes = string.Join(", ", p.Comprobantes.Select(c => $"{c.Tc} {GuiaCargaCalculo.Numero(c.Comprobante)}")),
                Bultos = p.Comprobantes.Sum(c => r.BultosPorCantidad ? c.Cantidad : c.Bultos), Kilos = p.Comprobantes.Sum(c => c.Kilos),
                Estado = p.Entrega?.Estado ?? "", Motivo = p.Entrega?.Motivo ?? "", Recibio = p.Entrega?.Recibio ?? "", Observacion = p.Entrega?.Observacion ?? "", Hora = p.Entrega?.FechaHora.ToString("HH:mm") ?? ""
            }).ToList()
        };
    }
}
