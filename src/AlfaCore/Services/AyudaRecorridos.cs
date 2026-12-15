using AlfaCore.Models;

namespace AlfaCore.Services;

/// <summary>Una tarea del recorrido: la guía escrita a mano (Guia) o la armada con un artículo del manual (Tema/Articulo).</summary>
public sealed record AyudaTarea(string Clave,string Titulo,string Logro,string? Guia=null,string? Tema=null,string? Articulo=null)
{
    /// <summary>La guía de esta tarea para el menú del usuario; null si no tiene esa pantalla.</summary>
    public AyudaGuia? GuiaPara(IReadOnlyList<ShellMenuSearchItemDto> menu)
        => Guia is { } clave
            ? AyudaGuias.Obtener(clave) is { } g && AyudaGuias.Disponible(g,menu) ? g : null
            : AyudaGuias.Automatica(new AyudaFuente(Tema!,Articulo!,"",""),menu);
}

/// <summary>Las tareas para arrancar en un tipo de negocio (una familia de la página de venta).</summary>
public sealed record AyudaRecorrido(string Familia,string Nombre,string Ejemplo,IReadOnlyList<AyudaTarea> Tareas);

/// <summary>
/// Recorridos de la bienvenida del Asistente Alfa (2026-12-15): quien entra por primera vez no tiene una pregunta, así que
/// se le proponen 5 tareas cortas según su rubro, en orden. Las familias son las de la página de venta
/// (<see cref="VentaRubrosCatalogo"/>). Cada tarea abre una guía de pocos pasos.
/// </summary>
public static class AyudaRecorridos
{
    public static IReadOnlyList<AyudaRecorrido> Todos { get; }=[
        new(VentaRubrosCatalogo.FamiliaComercio,"Comercio","kiosco, almacén, ropa, ferretería",[
            new("articulo","Cargá tus primeros artículos","Cargaste tu primer artículo.",Guia:"articulo"),
            new("abrir-caja","Abrí la caja","La caja quedó abierta: ya podés vender.",Guia:"abrir-caja"),
            new("vender","Hacé tu primera venta","¡Hiciste tu primera venta!",Guia:"vender-mostrador"),
            new("cerrar-caja","Cerrá la caja","Ya sabés cerrar la caja al final del día.",Guia:"cerrar-caja"),
            new("ver-ventas","Mirá cuánto vendiste","Ya sabés dónde ver tus ventas.",Guia:"ver-ventas")]),
        new(VentaRubrosCatalogo.FamiliaBares,"Gastronomía","bar, restaurante, cafetería",[
            new("articulo","Cargá lo que vendés","Ya tenés tu primer producto en la carta.",Guia:"articulo"),
            new("abrir-caja","Abrí la caja","La caja quedó abierta.",Guia:"abrir-caja"),
            new("abrir-mesa","Abrí una mesa","Abriste tu primera mesa.",Tema:"salon",Articulo:"abrir-una-mesa"),
            new("pedido-mesa","Cargá lo que piden","Cargaste tu primer pedido.",Tema:"salon",Articulo:"cargar-lo-que-piden"),
            new("cobrar-mesa","Cobrá la mesa","Cobraste tu primera mesa.",Tema:"salon",Articulo:"precuenta-y-cobro")]),
        new(VentaRubrosCatalogo.FamiliaDistribuidoras,"Distribuidora","mayorista, reparto, cuenta corriente",[
            new("cliente","Cargá un cliente","Tu cliente ya está cargado.",Guia:"cliente-nuevo"),
            new("articulo","Cargá tus artículos","Cargaste tu primer artículo.",Guia:"articulo"),
            new("facturar","Hacé tu primera factura","¡Hiciste tu primera factura!",Guia:"facturar"),
            new("cobrar","Registrá un cobro","Registraste tu primer cobro.",Guia:"cobrar"),
            new("ver-ventas","Mirá cuánto vendiste","Ya sabés dónde ver tus ventas.",Guia:"ver-ventas")]),
        new(VentaRubrosCatalogo.FamiliaServicios,"Servicios","servicio técnico, soporte, mantenimiento",[
            new("cliente","Cargá un cliente","Tu cliente ya está cargado.",Guia:"cliente-nuevo"),
            new("ticket","Creá un ticket","Creaste tu primer ticket.",Guia:"ticket-nuevo"),
            new("parte","Cargá un parte de horas","Cargaste tu primer parte.",Guia:"parte-nuevo"),
            new("cotizacion","Hacé un presupuesto","Armaste tu primer presupuesto.",Guia:"cotizacion-nueva"),
            new("facturar","Hacé tu primera factura","¡Hiciste tu primera factura!",Guia:"facturar")])];

    public static AyudaRecorrido? Obtener(string? familia)
        => Todos.FirstOrDefault(r => string.Equals(r.Familia,familia?.Trim(),StringComparison.OrdinalIgnoreCase));
}
