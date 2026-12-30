using System.ComponentModel;
using System.Globalization;
using System.Text;
using AlfaCore.Models;

namespace AlfaCore.Services.ConsultasIa;

/// <summary>
/// Acciones de Alfi sobre Tickets (primer módulo de la etapa 2, 2026-12-17). Cada una valida y arma la vista previa; lo que
/// graba es la misma rutina de la pantalla de Tickets (<see cref="ITicketsService"/>), con el usuario que confirma como autor.
/// </summary>
public sealed class TicketsAccionesAlfi(ITicketsService tickets, IAppUserSessionService usuario)
{
    public const string Ruta = "/tickets";
    private const string DescNumero = "Número del ticket (el que ve el usuario, columna Numero de tickets_listado).";

    private string Usuario => usuario.CurrentUser?.UserName?.Trim() ?? string.Empty;

    [AccionAlfi("cambiar_estado_ticket", "Cambiar el estado de un ticket", Ruta)]
    [Description("Cambia el estado de UN ticket: cerrarlo, reabrirlo, pasarlo a en proceso, en espera, escalado, etc.")]
    public async Task<AccionPreparada> CambiarEstado(
        [Description(DescNumero)] int numero,
        [Description("Estado nuevo, con el nombre que usa el sistema (ej. 'Cerrado', 'En proceso', 'En espera', 'Nuevo'). " +
                     "Para 'reabrir' o 'abrir' un ticket cerrado usá 'En proceso', salvo que diga otro estado.")] string estado,
        [Description("Opcional: nota para dejar en el ticket junto con el cambio (ej. el motivo del cierre).")] string? nota = null,
        CancellationToken ct = default)
    {
        var t = await TicketAsync(numero, ct);
        var lookups = await tickets.GetLookupsAsync(ct);
        var nuevo = Elegir(lookups.Estados, estado, e => [e.Nombre, e.CodigoEstado])
            ?? throw new InvalidOperationException($"No existe el estado '{estado}'. Los estados son: {string.Join(", ", lookups.Estados.Select(e => e.Nombre))}.");
        if (string.Equals(nuevo.CodigoEstado, t.CodigoEstado, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"El ticket {numero} ya está en '{nuevo.Nombre}'.");
        var datos = Encabezado(t);
        datos.Add(("Estado", $"{t.EstadoNombre} → {nuevo.Nombre}"));
        if (!string.IsNullOrWhiteSpace(nota)) datos.Add(("Nota", nota.Trim()));
        return new AccionPreparada
        {
            Resumen = $"{(nuevo.EsCerrado ? "Cerrar" : $"Pasar a '{nuevo.Nombre}'")} el ticket {numero} ({t.Titulo}).",
            Datos = datos,
            Hacer = async c =>
            {
                await tickets.QuickUpdateAsync(new TicketQuickUpdateRequest { IdTicket = t.IdTicket, CodigoEstado = nuevo.CodigoEstado, UsuarioAccion = Usuario }, c);
                if (!string.IsNullOrWhiteSpace(nota))
                    await tickets.AddNoteAsync(new TicketNotaRequest { IdTicket = t.IdTicket, Texto = nota.Trim(), UsuarioAccion = Usuario }, c);
                return $"Listo: el ticket {numero} quedó en '{nuevo.Nombre}'.";
            },
            Reversa = () => string.IsNullOrWhiteSpace(t.CodigoEstado) ? null : ("cambiar_estado_ticket", new { numero, estado = t.CodigoEstado.Trim() })
        };
    }

    [AccionAlfi("asignar_ticket", "Asignar un ticket", Ruta)]
    [Description("Asigna UN ticket a un técnico (o al usuario que pregunta, si dice 'a mí'), o lo deja sin asignar.")]
    public async Task<AccionPreparada> Asignar(
        [Description(DescNumero)] int numero,
        [Description("Nombre (o parte) del técnico; 'yo' para el usuario que pregunta; 'nadie' para dejarlo sin asignar.")] string tecnico,
        CancellationToken ct = default)
    {
        var t = await TicketAsync(numero, ct);
        var tecnicos = (await tickets.GetLookupsAsync(ct)).Tecnicos;
        var pedido = Normalizar(tecnico);
        ConversacionTecnicoOptionDto? nuevo;
        if (pedido is "nadie" or "ninguno" or "sin asignar")
            nuevo = null;
        else if (pedido is "yo" or "a mi" or "mi" or "mio")
            nuevo = tecnicos.FirstOrDefault(x => string.Equals(x.UsuarioAsociado?.Trim(), Usuario, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException($"Tu usuario ({Usuario}) no está asociado a ningún técnico, así que no se le pueden asignar tickets.");
        else
            nuevo = Elegir(tecnicos, tecnico, x => [x.Nombre, x.IdTecnico, x.UsuarioAsociado])
                ?? throw new InvalidOperationException($"No encontré un único técnico '{tecnico}'. Técnicos: {string.Join(", ", tecnicos.Select(x => x.Nombre).Take(30))}.");
        if (string.Equals(nuevo?.IdTecnico ?? "", t.IdTecnico?.Trim() ?? "", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"El ticket {numero} ya está {(nuevo is null ? "sin asignar" : "asignado a " + nuevo.Nombre)}.");
        var datos = Encabezado(t);
        datos.Add(("Técnico", $"{Vacio(t.TecnicoNombre, "Sin asignar")} → {nuevo?.Nombre ?? "Sin asignar"}"));
        return new AccionPreparada
        {
            Resumen = nuevo is null ? $"Dejar sin asignar el ticket {numero} ({t.Titulo})." : $"Asignar el ticket {numero} ({t.Titulo}) a {nuevo.Nombre}.",
            Datos = datos,
            Hacer = async c =>
            {
                await tickets.QuickUpdateAsync(new TicketQuickUpdateRequest { IdTicket = t.IdTicket, IdTecnico = nuevo?.IdTecnico ?? "", UsuarioAccion = Usuario }, c);
                return nuevo is null ? $"Listo: el ticket {numero} quedó sin asignar." : $"Listo: el ticket {numero} quedó asignado a {nuevo.Nombre}.";
            },
            Reversa = () => ("asignar_ticket", new { numero, tecnico = Vacio(t.IdTecnico, "nadie") })
        };
    }

    [AccionAlfi("cambiar_prioridad_ticket", "Cambiar la prioridad de un ticket", Ruta)]
    [Description("Cambia la prioridad de UN ticket: alta, media, baja o sin prioridad.")]
    public async Task<AccionPreparada> CambiarPrioridad(
        [Description(DescNumero)] int numero,
        [Description("alta, media, baja o sin prioridad.")] string prioridad,
        CancellationToken ct = default)
    {
        var t = await TicketAsync(numero, ct);
        var nueva = Normalizar(prioridad) switch
        {
            "alta" or "urgente" or "3" => 3,
            "media" or "normal" or "2" => 2,
            "baja" or "1" => 1,
            "sin prioridad" or "ninguna" or "0" => 0,
            _ => throw new InvalidOperationException("La prioridad tiene que ser alta, media, baja o sin prioridad.")
        };
        if (nueva == t.Prioridad) throw new InvalidOperationException($"El ticket {numero} ya tiene prioridad {Prioridad(nueva)}.");
        var datos = Encabezado(t);
        datos.Add(("Prioridad", $"{Prioridad(t.Prioridad)} → {Prioridad(nueva)}"));
        return new AccionPreparada
        {
            Resumen = $"Poner prioridad {Prioridad(nueva)} al ticket {numero} ({t.Titulo}).",
            Datos = datos,
            Hacer = async c =>
            {
                await tickets.QuickUpdateAsync(new TicketQuickUpdateRequest { IdTicket = t.IdTicket, Prioridad = nueva, UsuarioAccion = Usuario }, c);
                return $"Listo: el ticket {numero} quedó con prioridad {Prioridad(nueva)}.";
            },
            Reversa = () => ("cambiar_prioridad_ticket", new { numero, prioridad = Prioridad(t.Prioridad) })
        };
    }

    [AccionAlfi("agregar_nota_ticket", "Agregar una nota a un ticket", Ruta)]
    [Description("Agrega una nota interna a UN ticket (queda en su historia; el cliente no la ve).")]
    public async Task<AccionPreparada> AgregarNota(
        [Description(DescNumero)] int numero,
        [Description("Texto de la nota, tal como lo dijo el usuario.")] string texto,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(texto)) throw new InvalidOperationException("Falta el texto de la nota.");
        var t = await TicketAsync(numero, ct);
        var datos = Encabezado(t);
        datos.Add(("Nota", texto.Trim()));
        return new AccionPreparada
        {
            Resumen = $"Agregar una nota al ticket {numero} ({t.Titulo}).",
            Datos = datos,
            Hacer = async c =>
            {
                await tickets.AddNoteAsync(new TicketNotaRequest { IdTicket = t.IdTicket, Texto = texto.Trim(), UsuarioAccion = Usuario }, c);
                return $"Listo: se agregó la nota al ticket {numero}.";
            }
        };
    }

    [AccionAlfi("recordar_ticket", "Recordar un ticket más adelante", Ruta)]
    [Description("'Recordarme el...': saca UN ticket de la cola hasta esa fecha (vuelve antes si el cliente escribe). Sin fecha, quita el recordatorio.")]
    public async Task<AccionPreparada> Recordar(
        [Description(DescNumero)] int numero,
        [Description("Fecha AAAA-MM-DD en que vuelve a la cola (calculala si dice 'el lunes', 'en 3 días'). Vacío = quitar el recordatorio.")] string? fecha = null,
        [Description("Opcional: hora HH:MM. Por defecto 09:00.")] string? hora = null,
        CancellationToken ct = default)
    {
        var t = await TicketAsync(numero, ct);
        DateTime? cuando = null;
        if (!string.IsNullOrWhiteSpace(fecha))
        {
            if (!DateTime.TryParseExact(fecha.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dia))
                throw new InvalidOperationException("La fecha tiene que ser AAAA-MM-DD.");
            var hm = TimeSpan.FromHours(9);
            if (!string.IsNullOrWhiteSpace(hora) && !TimeSpan.TryParseExact(hora.Trim(), @"h\:mm", CultureInfo.InvariantCulture, out hm))
                throw new InvalidOperationException("La hora tiene que ser HH:MM.");
            cuando = dia.Date + hm;
            if (cuando <= DateTime.Now) throw new InvalidOperationException("La fecha del recordatorio tiene que ser futura.");
        }
        var datos = Encabezado(t);
        datos.Add(("Vuelve a la cola", cuando?.ToString("dddd dd/MM/yyyy HH:mm", CultureInfo.GetCultureInfo("es-AR")) ?? "Ya (se quita el recordatorio)"));
        return new AccionPreparada
        {
            Resumen = cuando is null ? $"Quitar el recordatorio del ticket {numero} ({t.Titulo})."
                : $"Recordar el ticket {numero} ({t.Titulo}) el {cuando:dd/MM/yyyy HH:mm}.",
            Datos = datos,
            Hacer = async c =>
            {
                await tickets.SetSeguimientoAsync(new TicketSeguimientoRequest { IdTicket = t.IdTicket, Fecha = cuando, UsuarioAccion = Usuario }, c);
                return cuando is null ? $"Listo: el ticket {numero} ya no tiene recordatorio." : $"Listo: el ticket {numero} vuelve a la cola el {cuando:dd/MM/yyyy HH:mm}.";
            },
            Reversa = () => t.FechaSeguimiento is DateTime antes && antes > DateTime.Now
                ? ("recordar_ticket", new { numero, fecha = antes.ToString("yyyy-MM-dd"), hora = antes.ToString("H:mm") })
                : cuando is null ? null : ("recordar_ticket", new { numero })
        };
    }

    [AccionAlfi("crear_ticket", "Crear un ticket", Ruta)]
    [Description("Crea UN ticket de soporte nuevo. Antes conviene buscar el cliente con buscar_clientes para tener su código.")]
    public async Task<AccionPreparada> Crear(
        [Description("Título corto del problema.")] string titulo,
        [Description("Descripción: lo que contó el usuario, sin inventar.")] string descripcion,
        [Description("Opcional: código exacto del cliente (de buscar_clientes).")] string? cliente = null,
        [Description("Opcional: técnico a asignar (nombre o parte; 'yo' para el usuario que pregunta).")] string? tecnico = null,
        [Description("Opcional: alta, media o baja. Por defecto baja.")] string? prioridad = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(titulo)) throw new InvalidOperationException("Falta el título del ticket.");
        var datos = new List<(string, string)> { ("Título", titulo.Trim()), ("Descripción", Vacio(descripcion?.Trim(), "(sin descripción)")) };
        string? clienteCodigo = null;
        if (!string.IsNullOrWhiteSpace(cliente))
        {
            var codigo = cliente.Trim();
            var c = (await tickets.SearchClientesAsync(codigo, ct)).FirstOrDefault(x => string.Equals(x.Codigo?.Trim(), codigo, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException($"No existe el cliente con código '{codigo}'. Buscalo primero con buscar_clientes.");
            clienteCodigo = c.Codigo.Trim();
            datos.Add(("Cliente", $"{c.RazonSocial} ({clienteCodigo})"));
        }
        string? idTecnico = null;
        if (!string.IsNullOrWhiteSpace(tecnico))
        {
            var tecnicos = (await tickets.GetLookupsAsync(ct)).Tecnicos;
            var tec = Normalizar(tecnico) is "yo" or "a mi" or "mi"
                ? tecnicos.FirstOrDefault(x => string.Equals(x.UsuarioAsociado?.Trim(), Usuario, StringComparison.OrdinalIgnoreCase))
                : Elegir(tecnicos, tecnico, x => [x.Nombre, x.IdTecnico, x.UsuarioAsociado]);
            if (tec is null) throw new InvalidOperationException($"No encontré un único técnico '{tecnico}'.");
            idTecnico = tec.IdTecnico;
            datos.Add(("Técnico", tec.Nombre));
        }
        var prio = Normalizar(prioridad) switch { "alta" or "urgente" => 3, "media" or "normal" => 2, _ => 1 };
        datos.Add(("Prioridad", Prioridad(prio)));
        return new AccionPreparada
        {
            Resumen = $"Crear el ticket \"{titulo.Trim()}\".",
            Datos = datos,
            Hacer = async c =>
            {
                var id = await tickets.CreateAsync(new TicketCreateRequest
                {
                    Titulo = titulo.Trim(), Descripcion = descripcion?.Trim() ?? "", ClienteCodigo = clienteCodigo, IdTecnico = idTecnico,
                    Prioridad = prio, UsuarioAccion = Usuario
                }, c);
                var nuevo = await tickets.GetByIdAsync(id, c);
                return nuevo is null ? "Listo: se creó el ticket." : $"Listo: se creó el ticket {nuevo.Numero}.";
            }
        };
    }

    // ---- utilidades ---------------------------------------------------------------------------------------------------

    private async Task<TicketDetailDto> TicketAsync(int numero, CancellationToken ct) =>
        numero > 0 && await tickets.GetByNumeroAsync(numero, ct) is { } t ? t
            : throw new InvalidOperationException($"No existe el ticket número {numero}. Buscalo con tickets_listado.");

    private static List<(string, string)> Encabezado(TicketGridItemDto t) =>
    [
        ("Ticket", $"{t.Numero} · {t.Titulo}"),
        ("Cliente", Vacio(t.ClienteNombre, "(sin cliente)"))
    ];

    internal static string Prioridad(int p) => p switch { >= 3 => "Alta", 2 => "Media", 1 => "Baja", _ => "Sin prioridad" };

    private static string Vacio(string? s, string siVacio) => string.IsNullOrWhiteSpace(s) ? siVacio : s.Trim();

    /// <summary>El único elemento cuyo texto coincide exacto; si no, el único que lo contiene. Ambiguo o ninguno: null.</summary>
    internal static T? Elegir<T>(IEnumerable<T> opciones, string? pedido, Func<T, string?[]> textos) where T : class
    {
        var p = Normalizar(pedido);
        if (p.Length == 0) return null;
        var lista = opciones.ToList();
        var exactos = lista.Where(o => textos(o).Any(x => Normalizar(x) == p)).ToList();
        if (exactos.Count == 1) return exactos[0];
        var parecidos = lista.Where(o => textos(o).Any(x => Normalizar(x) is { Length: > 0 } n && n.Contains(p, StringComparison.Ordinal))).ToList();
        return parecidos.Count == 1 ? parecidos[0] : null;
    }

    internal static string Normalizar(string? s)
    {
        var d = (s ?? string.Empty).Trim().ToLowerInvariant().Replace('_', ' ').Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var ch in d)
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(ch);
        return System.Text.RegularExpressions.Regex.Replace(sb.ToString(), @"\s+", " ");
    }
}
