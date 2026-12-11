using AlfaCore.Models;

namespace AlfaCore.Services;

/// <summary>
/// Un paso de una guía del Asistente Alfa. Con <see cref="Ruta"/> lleva a esa pantalla; con
/// <see cref="Selector"/> ilumina ese elemento (los botones de la barra de arriba llevan data-ayuda con su Key).
/// Sin ninguno de los dos es un paso de texto: lo hace el usuario.
/// </summary>
public sealed record AyudaGuiaPaso(string Texto,string? Ruta=null,string? Selector=null);

/// <summary>Guía "Guiame": pantalla + botón a tocar, atada a un artículo del manual (Tema/Articulo).</summary>
public sealed record AyudaGuia(string Clave,string Titulo,string Tema,string Articulo,string Ruta,IReadOnlyList<AyudaGuiaPaso> Pasos);

/// <summary>
/// Guías paso a paso del Asistente Alfa (burbuja de ayuda, 2026-12-11). La IA no elige la guía: se ofrece la que
/// corresponde al artículo del manual que respaldó la respuesta, y sólo si el usuario tiene esa pantalla en su menú.
/// Cada guía cita un artículo real de los manuales (lo comprueba un test).
/// </summary>
public static class AyudaGuias
{
    public static IReadOnlyList<AyudaGuia> Todas { get; }=Array.AsReadOnly(new[] {
        new AyudaGuia("facturar","Hacer una factura","ventas","comprobante-directo","/ventas/carga-comprobantes",[
            new("Entrá a Ventas → Carga de comprobantes.","/ventas/carga-comprobantes"),
            new("Tocá «Nuevo comprobante directo», arriba.",Selector:"[data-ayuda='directa']"),
            new("Elegí el cliente y el tipo de comprobante, cargá los artículos y tocá «Validar». Si está todo bien, tocá «Emitir».")]),
        new AyudaGuia("cobrar","Registrar un cobro","cobranzas","registrar-un-cobro","/ventas/cobranzas",[
            new("Entrá a Ventas → Cobranzas.","/ventas/cobranzas"),
            new("Tildá las facturas que te pagó el cliente y tocá «Cobrar seleccionados». Si es un anticipo, sin tildar nada tocá «Nueva cobranza».",Selector:"[data-ayuda='cobrar']"),
            new("En la ventana de cobro cargá cómo te pagó (efectivo, transferencia…) y confirmá el recibo.")]),
        new AyudaGuia("articulo","Dar de alta un artículo","archivos","dar-de-alta-un-articulo","/articulos",[
            new("Entrá a Archivos → Artículos.","/articulos"),
            new("Tocá «Nuevo artículo», arriba.",Selector:"[data-ayuda='nuevo']"),
            new("Completá el código, la descripción y el precio, y tocá «Guardar».")]),
        new AyudaGuia("compra","Cargar una factura de compra","carga-compras","cargar-una-factura-de-compra","/compras/carga",[
            new("Entrá a Compras → Carga de comprobantes.","/compras/carga"),
            new("Arrastrá acá el PDF o la foto de la factura (o hacé clic para elegirla): la IA completa la carga.",Selector:"[data-ayuda='soltar-comprobante']"),
            new("Revisá el proveedor, los artículos y los importes que leyó la IA, y grabá.")]),
        new AyudaGuia("logo","Subir el logo de la empresa","utilidades","logo-y-estilo","/configuracion-general/logo",[
            new("Entrá a Configuración General → Logo y estilo.","/configuracion-general/logo"),
            new("Subí el logo, tildá «Incluir logo en la impresión de comprobantes» y tocá «Guardar».")]),
        new AyudaGuia("impresion","Elegir cómo se imprime la factura","utilidades","disenador-de-comprobantes","/documentos",[
            new("Entrá a Utilidades → Diseñador de comprobantes.","/documentos"),
            new("Elegí el documento (por ejemplo, la factura) y partí del diseño estándar con «Editar original». Ubicá los campos y tocá «Guardar».")]) });

    public static AyudaGuia? Obtener(string clave)=>Todas.FirstOrDefault(g=>g.Clave==clave);

    /// <summary>
    /// La guía de la respuesta: la del primer artículo citado que tenga guía. Sólo si el usuario ve esa pantalla
    /// en su menú (sin permiso, "Guiame" lo mandaría a una pantalla que no puede abrir).
    /// </summary>
    public static AyudaGuia? ParaRespuesta(AyudaRespuesta respuesta,IReadOnlyList<ShellMenuSearchItemDto> menu)
        => respuesta.Fuentes.Select(f=>Todas.FirstOrDefault(g=>g.Tema==f.Tema && g.Articulo==f.Articulo))
            .FirstOrDefault(g=>g is not null && Disponible(g,menu));

    public static bool Disponible(AyudaGuia guia,IReadOnlyList<ShellMenuSearchItemDto> menu)
        => AyudaIaService.CaminoMenu(guia.Ruta,menu) is not null;
}
