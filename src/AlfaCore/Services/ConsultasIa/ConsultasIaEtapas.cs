using System.Diagnostics;

namespace AlfaCore.Services.ConsultasIa;

/// <summary>
/// Cuánto tardó cada paso de una respuesta del Asistente IA (2026-12-17): un "Hola" tardó casi un minuto en producción
/// y la IA había contestado en 1-2 s, así que el tiempo se iba en los pasos previos. Queda en el log y, si pasa de
/// <see cref="LentoMs"/>, en AUX_ERR como aviso con el detalle.
/// </summary>
internal sealed class ConsultasIaEtapas
{
    /// <summary>A partir de cuánto una respuesta se avisa en AUX_ERR (umbral técnico de diagnóstico).</summary>
    internal const long LentoMs = 15_000;

    private readonly Stopwatch _reloj = Stopwatch.StartNew();
    private readonly List<(string Nombre, long Ms)> _etapas = [];
    private long _anterior;

    public void Marca(string nombre)
    {
        var ahora = _reloj.ElapsedMilliseconds;
        _etapas.Add((nombre, ahora - _anterior));
        _anterior = ahora;
    }

    public long TotalMs => _reloj.ElapsedMilliseconds;

    public IReadOnlyList<(string Nombre, long Ms)> Etapas => _etapas;

    public string Detalle() => string.Join(", ", _etapas.Select(e => $"{e.Nombre} {e.Ms}"));
}
