namespace AlfaCore.Services.ConsultasIa;

/// <summary>
/// La charla que la burbuja de Alfi tiene abierta en esta sesión del navegador (2026-12-21). Al entrar a la pantalla
/// completa del Asistente sin elegir una consulta, se abre esta misma charla en vez de la bienvenida vacía.
/// Vive mientras dura la sesión de Blazor (scoped); con F5 se pierde y la pantalla completa arranca de cero.
/// </summary>
public sealed class AlfiCharlaBurbuja
{
    public int? IdConversacion { get; set; }
}
