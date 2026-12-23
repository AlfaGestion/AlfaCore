using AlfaCore.Models;

namespace AlfaCore.Services;

/// <summary>
/// F4 en todo el sistema (regla de teclas, pedido de Alberto 2026-12-23): una única ventana de consulta configurable
/// (<c>VentanaConsulta</c>) por sesión, en <c>ConsultaRapidaHost</c> (layout). La piden los buscadores comunes
/// (<c>AlfaLookup</c>, <c>LookupAutocomplete</c> con <c>ConsultaF4</c>), los campos simples marcados con
/// <c>data-f4="clientes|articulos|proveedores"</c> (vía <c>alfa-teclas.js</c>) y las pantallas de maestros
/// (Clientes, Proveedores, Artículos), que se registran para abrir lo elegido.
/// </summary>
public sealed class ConsultaRapidaService
{
    public sealed record Pedido(string Tipo, string Texto);

    private sealed record Pantalla(string Tipo, Func<VentanaConsultaFila, Task> Abrir);

    private TaskCompletionSource<VentanaConsultaFila?>? _espera;
    private Pantalla? _pantalla;

    /// <summary>La consulta abierta, o null si no hay ninguna.</summary>
    public Pedido? Actual { get; private set; }

    /// <summary>Hay una ventana montada en el layout (sin ella, F4 no hace nada).</summary>
    public bool HayHost => Changed is not null;

    public event Action? Changed;

    /// <summary>
    /// Abre la consulta del tipo pedido (<see cref="VentanaConsultaTipo"/>) con el texto escrito como primer filtro y
    /// espera la elección: devuelve la fila elegida o null si se cerró sin elegir.
    /// </summary>
    public Task<VentanaConsultaFila?> ElegirAsync(string tipo, string? texto)
    {
        var tipoNormalizado = Normalizar(tipo);
        if (!HayHost || tipoNormalizado is null)
            return Task.FromResult<VentanaConsultaFila?>(null);

        // Una consulta nueva reemplaza a la anterior (que queda sin elección).
        _espera?.TrySetResult(null);
        var espera = new TaskCompletionSource<VentanaConsultaFila?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _espera = espera;
        Actual = new Pedido(tipoNormalizado, (texto ?? string.Empty).Trim());
        Changed?.Invoke();
        return espera.Task;
    }

    /// <summary>Cierra la consulta: con la fila elegida o con null (se cerró sin elegir).</summary>
    public void Terminar(VentanaConsultaFila? fila)
    {
        var espera = _espera;
        _espera = null;
        Actual = null;
        Changed?.Invoke();
        espera?.TrySetResult(fila);
    }

    /// <summary>
    /// Una pantalla de maestro (Clientes, Proveedores, Artículos) se registra para que F4, fuera de un campo de
    /// búsqueda, abra la consulta y después lo elegido. Se quita al desechar el resultado (Dispose de la pantalla).
    /// </summary>
    public IDisposable RegistrarPantalla(string tipo, Func<VentanaConsultaFila, Task> abrir)
    {
        var pantalla = new Pantalla(Normalizar(tipo) ?? VentanaConsultaTipo.Clientes, abrir);
        _pantalla = pantalla;
        return new Registro(() => { if (ReferenceEquals(_pantalla, pantalla)) _pantalla = null; });
    }

    /// <summary>F4 sin campo de búsqueda: si la pantalla está registrada, consulta y abre lo elegido.</summary>
    public async Task<bool> ConsultarPantallaAsync()
    {
        var pantalla = _pantalla;
        if (pantalla is null || Actual is not null)
            return false;
        var fila = await ElegirAsync(pantalla.Tipo, null);
        if (fila is not null)
            await pantalla.Abrir(fila);
        return true;
    }

    /// <summary>"clientes", "CLIENTES", "articulos"... al tipo de la ventana de consulta; null si no es ninguno.</summary>
    public static string? Normalizar(string? tipo)
    {
        var t = (tipo ?? string.Empty).Trim().ToUpperInvariant();
        return VentanaConsultaTipo.Todos.Contains(t) ? t : null;
    }

    private sealed class Registro(Action quitar) : IDisposable
    {
        private Action? _quitar = quitar;
        public void Dispose() { _quitar?.Invoke(); _quitar = null; }
    }
}
