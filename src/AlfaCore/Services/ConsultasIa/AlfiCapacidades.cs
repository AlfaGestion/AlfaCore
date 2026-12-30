using AlfaCore.Models;

namespace AlfaCore.Services.ConsultasIa;

/// <summary>
/// Algo que Alfi hace y se puede empezar con un toque (2026-12-30, pedido de Evelyn: nadie sabía que crea recordatorios o tickets).
/// <see cref="Texto"/> queda escrito en la caja para que el usuario lo complete; no se manda solo.
/// </summary>
/// <param name="Ruta">Pantalla que da permiso; vacía: la tiene cualquiera.</param>
public sealed record AlfiCapacidad(string Icono, string Titulo, string Texto, string Ruta = "", string Ayuda = "", bool PideTareas = true);

/// <summary>Lista única de lo que se ofrece en la bienvenida del módulo completo y en la burbuja.</summary>
public static class AlfiCapacidades
{
    public static IReadOnlyList<AlfiCapacidad> Todas { get; } =
    [
        new("bi-alarm", "Crear un recordatorio", "Recordame mañana a las 9 "),
        new("bi-ticket-perforated", "Crear un ticket", "Creá un ticket: ", TicketsAccionesAlfi.Ruta),
        new("bi-box-seam", "Cargar artículos desde un Excel", "Dame de alta estos artículos", ConsultasIaTareasService.RutaArticulos,
            "Adjuntá el Excel con el clip, o pegá las filas acá, y mandá el mensaje."),
        new("bi-graph-up-arrow", "Cambiar precios", "Aumentá 10 % los precios de ", ConsultasIaTareasService.RutaArticulos),
        new("bi-person-plus", "Dar de alta un cliente", "Dá de alta al cliente ", ConsultasIaClientesTareas.RutaClientes),
        new("bi-file-earmark-text", "Armar un presupuesto", "Armame un presupuesto para ", ConsultasIaPresupuestoService.RutaCargaDirecta, PideTareas: false),
        new("bi-funnel", "Anotar una oportunidad", "Creá una oportunidad para ", ConsultasIaCrmTareas.Ruta),
        new("bi-whatsapp", "Escribir una plantilla de WhatsApp", "Creá una plantilla de WhatsApp para ", PlantillasAccionesAlfi.Ruta)
    ];

    public static IReadOnlyList<AlfiCapacidad> Para(bool haceTareas, IReadOnlyList<ShellMenuSearchItemDto> menu) =>
        Todas.Where(c => (haceTareas || !c.PideTareas) && (c.Ruta.Length == 0 || AyudaIaService.CaminoMenu(c.Ruta, menu) is not null)).ToList();
}
