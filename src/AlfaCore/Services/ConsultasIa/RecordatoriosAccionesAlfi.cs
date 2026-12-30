using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AlfaCore.Services.ConsultasIa;

/// <summary>
/// Recordatorios personales con Alfi (2026-12-17): "recordame mañana a las 9 mandarle un mensaje a Carlos". Son de cada
/// usuario, así que no dependen de una pantalla (ruta vacía). Graban con <see cref="IRecordatoriosService"/>.
/// </summary>
/// <summary>La charla de Alfi en curso (la fija <see cref="ConsultasIaService"/> antes de llamar a la IA), para que las acciones sepan dónde anotar.</summary>
public sealed class ConsultasIaCharlaActual
{
    public int? IdConversacion { get; set; }
}

public sealed class RecordatoriosAccionesAlfi(IRecordatoriosService recordatorios, ConsultasIaCharlaActual? charla = null)
{
    private static readonly CultureInfo Es = CultureInfo.GetCultureInfo("es-AR");

    /// <summary>Consulta de solo lectura: sin ella la IA usaba cancelar/crear como "búsqueda" y preparaba acciones que nadie pidió.</summary>
    public const string Ver = "ver_mis_recordatorios";

    public static JsonObject DefinicionVer() => new()
    {
        ["type"] = "function",
        ["function"] = new JsonObject
        {
            ["name"] = Ver,
            ["description"] = "Lista los recordatorios pendientes del usuario que pregunta (número, qué, cuándo y si ya le sonó). Solo lee, no cambia nada. " +
                              "Usala para '¿qué recordatorios tengo?', '¿qué tengo para mañana?' o antes de cancelar uno.",
            ["parameters"] = new JsonObject { ["type"] = "object", ["properties"] = new JsonObject() }
        }
    };

    public static async Task<string> VerAsync(IRecordatoriosService recordatorios, CancellationToken ct)
    {
        var lista = await recordatorios.PendientesAsync(ct);
        return JsonSerializer.Serialize(new
        {
            ahora = DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
            cantidad = lista.Count,
            recordatorios = lista.Select(r => new
            {
                numero = r.IdRecordatorio,
                texto = r.Texto,
                cuando = Texto(r.FechaHora),
                yaSono = r.FechaHora <= DateTime.Now
            })
        });
    }

    [AccionAlfi("crear_recordatorio", "Crear un recordatorio", "", SinConfirmar = true)]
    [Description("Crea un recordatorio PERSONAL para el usuario que pregunta ('recordame mañana a las 9 llamar a Carlos'). A esa hora le llega " +
                 "una notificación al celular o la PC (si las activó) y Alfi se lo avisa en pantalla. Recuerda: no hace la tarea ni le escribe a nadie.")]
    public Task<AccionPreparada> Crear(
        [Description("Qué hay que recordar, corto y en infinitivo, como lo dijo el usuario (ej. 'Mandarle un mensaje a Carlos').")] string texto,
        [Description("Fecha AAAA-MM-DD (calculala: 'mañana', 'el lunes', 'en 2 horas').")] string fecha,
        [Description("Hora HH:MM en 24 horas (ej. '09:00', '15:30'), la que dijo el usuario o calculada ('en 2 horas'). " +
                     "Si no dijo ninguna hora, NO la inventes ni la supongas: preguntásela antes de llamar.")] string hora,
        CancellationToken ct = default)
    {
        var t = (texto ?? string.Empty).Trim();
        if (t.Length == 0) throw new InvalidOperationException("Falta qué hay que recordar.");
        var cuando = FechaHora(fecha, hora);
        if (cuando <= DateTime.Now) throw new InvalidOperationException("Esa hora ya pasó: decime una fecha y hora futuras.");
        long id = 0;
        var datos = new List<(string, string)> { ("Recordatorio", t), ("Cuándo", Texto(cuando)) };
        return Task.FromResult(new AccionPreparada
        {
            Resumen = $"Recordarte \"{t}\" el {Texto(cuando)}.",
            Datos = datos,
            Hacer = async c =>
            {
                id = await recordatorios.CrearAsync(t, cuando, charla?.IdConversacion, c);
                return $"Listo: te lo recuerdo el {Texto(cuando)}.";
            },
            Reversa = () => id > 0 ? ("cancelar_recordatorio", new { id }) : null
        });
    }

    [AccionAlfi("cancelar_recordatorio", "Cancelar un recordatorio", "")]
    [Description("Cancela UNO de los recordatorios pendientes del usuario (la lista está en las instrucciones, con su número). " +
                 "Solo si pide cancelarlo o borrarlo; si pregunta qué recordatorios tiene, respondé con la lista y no la llames.")]
    public async Task<AccionPreparada> Cancelar(
        [Description("Número del recordatorio (el id de la lista de recordatorios pendientes).")] long id,
        CancellationToken ct = default)
    {
        var r = (await recordatorios.PendientesAsync(ct)).FirstOrDefault(x => x.IdRecordatorio == id)
            ?? throw new InvalidOperationException("No encontré ese recordatorio entre los tuyos pendientes.");
        return new AccionPreparada
        {
            Resumen = $"Cancelar el recordatorio \"{r.Texto}\" del {Texto(r.FechaHora)}.",
            Datos = [("Recordatorio", r.Texto), ("Era para", Texto(r.FechaHora))],
            Hacer = async c =>
            {
                await recordatorios.CancelarAsync(r.IdRecordatorio, c);
                return "Listo: cancelé el recordatorio.";
            },
            Reversa = () => r.FechaHora > DateTime.Now
                ? ("crear_recordatorio", new { texto = r.Texto, fecha = r.FechaHora.ToString("yyyy-MM-dd"), hora = r.FechaHora.ToString("HH:mm") }) : null
        };
    }

    internal static DateTime FechaHora(string? fecha, string? hora)
    {
        if (!DateTime.TryParseExact((fecha ?? "").Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dia))
            throw new InvalidOperationException("La fecha tiene que ser AAAA-MM-DD.");
        if (!TimeSpan.TryParseExact((hora ?? "").Trim(), [@"h\:mm", @"hh\:mm"], CultureInfo.InvariantCulture, out var hm) || hm >= TimeSpan.FromDays(1))
            throw new InvalidOperationException("La hora tiene que ser HH:MM (24 horas).");
        return dia.Date + hm;
    }

    internal static string Texto(DateTime d) => d.ToString("dddd dd/MM 'a las' HH:mm", Es);
}
