using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.JSInterop;

namespace AlfaCore.Components.Shared.AlfaDesign;

/// <summary>
/// Contenedor que permite reordenar sus hijos arrastrándolos. Cada hijo directo debe llevar
/// <c>draggable="true"</c> y <c>data-sort-key="clave"</c>. El arrastre ocurre en el navegador (wwwroot/js/alfa-sortable.js)
/// y al soltar se informa UNA vez el orden final de claves en <see cref="OnReorder"/>. Para
/// pantallas táctiles, el padre ofrece además botones que usan <see cref="Mover"/>.
/// </summary>
public sealed class AlfaSortable : ComponentBase, IAsyncDisposable
{
    [Inject] private IJSRuntime JS { get; set; } = default!;

    /// <summary>Elemento contenedor: "div", "ul", "tbody"...</summary>
    [Parameter] public string Tag { get; set; } = "div";
    [Parameter] public string? Class { get; set; }
    [Parameter] public RenderFragment? ChildContent { get; set; }
    /// <summary>Orden final de las claves (<c>data-sort-key</c>) tras soltar.</summary>
    [Parameter] public EventCallback<IReadOnlyList<string>> OnReorder { get; set; }

    private ElementReference _root;
    private DotNetObjectReference<AlfaSortable>? _ref;
    private bool _attached;

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, string.IsNullOrWhiteSpace(Tag) ? "div" : Tag);
        builder.AddAttribute(1, "class", $"alfa-sortable {Class}".Trim());
        builder.AddElementReferenceCapture(2, r => _root = r);
        builder.AddContent(3, ChildContent);
        builder.CloseElement();
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (_attached) return;
        _ref = DotNetObjectReference.Create(this);
        await JS.InvokeVoidAsync("alfaSortable.attach", _root, _ref);
        _attached = true;
    }

    [JSInvokable]
    public Task OnSorted(string[] claves) => OnReorder.InvokeAsync(claves);

    /// <summary>Devuelve las claves con <paramref name="clave"/> movida <paramref name="delta"/> posiciones.</summary>
    public static IReadOnlyList<string> Mover(IReadOnlyList<string> claves, string clave, int delta)
    {
        var lista = claves.ToList();
        var desde = lista.IndexOf(clave);
        if (desde < 0) return lista;
        var hasta = Math.Clamp(desde + delta, 0, lista.Count - 1);
        if (desde == hasta) return lista;
        lista.RemoveAt(desde);
        lista.Insert(hasta, clave);
        return lista;
    }

    /// <summary>Reubica los elementos según el orden de claves recibido (los que no aparezcan van al final).</summary>
    public static List<T> Reordenar<T>(IEnumerable<T> items, IReadOnlyList<string> claves, Func<T, string> clave)
    {
        var orden = claves.Select((c, i) => (c, i)).ToDictionary(x => x.c, x => x.i, StringComparer.OrdinalIgnoreCase);
        return items.OrderBy(x => orden.TryGetValue(clave(x), out var i) ? i : int.MaxValue).ToList();
    }

    public async ValueTask DisposeAsync()
    {
        try { if (_attached) await JS.InvokeVoidAsync("alfaSortable.dispose", _root); }
        catch (JSDisconnectedException) { }
        catch (InvalidOperationException) { }
        _ref?.Dispose();
    }
}
