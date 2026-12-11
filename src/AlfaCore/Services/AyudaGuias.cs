using System.Text.RegularExpressions;
using AlfaCore.Models;

namespace AlfaCore.Services;

/// <summary>
/// Un paso de una guía del Asistente Alfa. Con <see cref="Ruta"/> lleva a esa pantalla; con
/// <see cref="Selector"/> ilumina ese elemento (los botones de la barra de arriba llevan data-ayuda con su Key);
/// con <see cref="Etiqueta"/> (y su <see cref="Icono"/>) ilumina el botón que tiene ese texto, tal como lo nombra el manual.
/// Sin ninguno es un paso de texto: lo hace el usuario.
/// </summary>
public sealed record AyudaGuiaPaso(string Texto,string? Ruta=null,string? Selector=null,string? Icono=null,string? Etiqueta=null);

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

    // "[[bi:plus-circle]] **Nueva oportunidad**" o "[[bi:graph-up-arrow]] (**Crear oportunidad…**)": botón del manual.
    private static readonly Regex BotonDelManual=new(@"\[\[bi:([a-z0-9-]{1,60})\]\]\s*\(?\*\*([^*\n]{2,80})\*\*",RegexOptions.Compiled);
    private static readonly Regex PasoNumerado=new(@"^\s*\d+\.\s",RegexOptions.Compiled|RegexOptions.Multiline);
    internal const int MaximoBotones=3;

    /// <summary>
    /// Guía armada con el artículo del manual (2026-12-11, "igual no me guía" en CRM): lleva a la pantalla del
    /// artículo e ilumina, en orden, los botones que nombra (los de la lista numerada si la hay). Null si el
    /// artículo no tiene pantalla en el menú del usuario o no nombra botones.
    /// </summary>
    public static AyudaGuia? Automatica(AyudaFuente fuente,IReadOnlyList<ShellMenuSearchItemDto> menu)
    {
        var articulo=AyudaManuales.Obtener(fuente.Tema).Articulos.FirstOrDefault(a=>a.Id==fuente.Articulo);
        if(articulo is null)return null;
        var (ruta,_)=AyudaIaService.Pantalla(fuente,menu);
        if(ruta is null || AyudaIaService.ItemMenu(ruta,menu) is not { } item || AyudaIaService.CaminoMenu(ruta,menu) is not { } camino)return null;
        // Las rutas del mapa que no empiezan con "/" son pedazos ("cobranzas"): se va a la opción del menú.
        var destino=ruta.StartsWith('/') ? AyudaIaService.RutaRelativa(ruta) : AyudaIaService.RutaRelativa(item.RutaWeb);
        var botones=Botones(articulo.Contenido);
        if(botones.Count==0)return null;
        var pasos=new List<AyudaGuiaPaso>{new($"Entrá a {camino}.",destino)};
        pasos.AddRange(botones.Select(b=>new AyudaGuiaPaso($"Tocá «{b.Etiqueta}».",Icono:b.Icono,Etiqueta:b.Etiqueta)));
        pasos.Add(new("Seguí con lo que explica el manual. Si querés tenerlo a mano, tocá «Ver los pasos» en mi respuesta."));
        return new AyudaGuia("auto:"+fuente.Id,articulo.Titulo,fuente.Tema,fuente.Articulo,destino,pasos);
    }

    internal static IReadOnlyList<(string Icono,string Etiqueta)> Botones(string contenido)
    {
        // Si hay pasos numerados, los botones de esos pasos: los demás suelen ser opciones sueltas de la pantalla.
        var lineas=contenido.Split('\n');
        var numeradas=lineas.Where(l=>PasoNumerado.IsMatch(l)).ToArray();
        var texto=numeradas.Any(l=>BotonDelManual.IsMatch(l)) ? string.Join("\n",numeradas) : contenido;
        return BotonDelManual.Matches(texto).Select(m=>(m.Groups[1].Value,m.Groups[2].Value.Trim()))
            .DistinctBy(b=>b.Item2,StringComparer.OrdinalIgnoreCase).Take(MaximoBotones).ToArray();
    }

    /// <summary>
    /// La guía de la respuesta: la del primer artículo citado que tenga guía. Sólo si el usuario ve esa pantalla
    /// en su menú (sin permiso, "Guiame" lo mandaría a una pantalla que no puede abrir).
    /// </summary>
    public static AyudaGuia? ParaRespuesta(AyudaRespuesta respuesta,IReadOnlyList<ShellMenuSearchItemDto> menu,Func<string,bool>? oculta=null)
    {
        // Por cada fuente, en el orden que las citó la IA: primero la guía escrita a mano, si no la armada con el manual.
        // Una pantalla sin burbuja (Conversaciones, punto de venta) no sirve: al llegar, la guía desaparecería.
        foreach(var f in respuesta.Fuentes)
        {
            var guia=Todas.FirstOrDefault(g=>g.Tema==f.Tema && g.Articulo==f.Articulo && Disponible(g,menu)) ?? Automatica(f,menu);
            if(guia is not null && !(oculta?.Invoke(guia.Ruta) ?? false))return guia;
        }
        return null;
    }

    public static bool Disponible(AyudaGuia guia,IReadOnlyList<ShellMenuSearchItemDto> menu)
        => AyudaIaService.CaminoMenu(guia.Ruta,menu) is not null;
}
