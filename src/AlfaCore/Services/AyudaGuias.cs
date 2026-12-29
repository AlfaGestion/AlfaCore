using System.Text.RegularExpressions;
using AlfaCore.Models;

namespace AlfaCore.Services;

/// <summary>
/// Un paso de una guía del Asistente Alfa. Con <see cref="Ruta"/> lleva a esa pantalla; con
/// <see cref="Selector"/> ilumina ese elemento (los botones de la barra de arriba llevan data-ayuda con su Key);
/// con <see cref="Etiqueta"/> (y su <see cref="Icono"/>) ilumina el botón que tiene ese texto, tal como lo nombra el manual.
/// Sin ninguno es un paso de texto: lo hace el usuario. <paramref name="Parte"/>: es una de varias casillas/solapas de la misma línea del manual
/// (la tarjeta marca la palabra y el globo dice qué hacer según lo que encuentre). <paramref name="Opcional"/>: no es la
/// primera de su línea; si no está en la pantalla se salta sola (por ejemplo, un valor de una lista y no una casilla).
/// </summary>
public sealed record AyudaGuiaPaso(string Texto,string? Ruta=null,string? Selector=null,string? Icono=null,string? Etiqueta=null,bool Parte=false,bool Opcional=false);

/// <summary>Guía "Guiame": pantalla + botón a tocar, atada a un artículo del manual (Tema/Articulo) y, si hace falta,
/// a otros del mismo manual (<paramref name="TambienPara"/>). Con <paramref name="Entrevista"/>, antes de guiar el
/// asistente hace esas preguntas (<see cref="AyudaEntrevistas"/>).</summary>
public sealed record AyudaGuia(string Clave,string Titulo,string Tema,string Articulo,string Ruta,IReadOnlyList<AyudaGuiaPaso> Pasos,
    string? Entrevista=null,IReadOnlyList<string>? TambienPara=null)
{
    public bool Cita(string tema,string articulo)=>Tema==tema && (Articulo==articulo || (TambienPara?.Contains(articulo) ?? false));
}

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
        // Paso a paso por casilla (2026-12-15): con un solo paso de texto la gente no sabía qué era obligatorio.
        new AyudaGuia("articulo","Dar de alta un artículo","archivos","dar-de-alta-un-articulo","/articulos",[
            new("Entrá a Archivos → Artículos.","/articulos"),
            new("Tocá «Nuevo artículo», arriba.",Selector:"[data-ayuda='nuevo']"),
            new("Escribí un código para el artículo: el código de barras o uno tuyo, por ejemplo 1001.",Etiqueta:"Código de artículo"),
            new("Escribí la descripción: el nombre con el que sale en el ticket.",Etiqueta:"Descripción"),
            new("Tocá la solapa «Precios» y cargá el precio de venta.",Etiqueta:"Precios",Opcional:true),
            new("Tocá «Guardar».",Icono:"floppy",Etiqueta:"Guardar"),
            new("¡Listo! Ya lo podés vender. Rubro, marca y lo demás lo completás cuando quieras.")]),
        new AyudaGuia("compra","Cargar una factura de compra","carga-compras","cargar-una-factura-de-compra","/compras/carga",[
            new("Entrá a Compras → Carga de comprobantes.","/compras/carga"),
            new("Arrastrá acá el PDF o la foto de la factura (o hacé clic para elegirla): la IA completa la carga.",Selector:"[data-ayuda='soltar-comprobante']"),
            new("Revisá el proveedor, los artículos y los importes que leyó la IA, y grabá.")]),
        new AyudaGuia("logo","Subir el logo de la empresa","utilidades","logo-y-estilo","/configuracion-general/logo",[
            new("Entrá a Configuración General → Logo y estilo.","/configuracion-general/logo"),
            new("Tocá «Subir logo» y elegí la imagen de tu logo (JPG o PNG, hasta 2 MB). Si no la tenés a mano, salteá este paso.",Selector:"[data-ayuda='logo-subir']"),
            new("Acá tildá en qué comprobantes querés que salga el logo (por ejemplo, Facturas).",Selector:"[data-ayuda='logo-incluir']"),
            new("Tocá «Guardar» para que quede.",Icono:"floppy",Etiqueta:"Guardar")]),
        new AyudaGuia("impresion","Elegir cómo se imprime la factura","utilidades","disenador-de-comprobantes","/documentos",[
            new("Entrá a Utilidades → Diseñador de comprobantes.","/documentos"),
            new("Elegí el documento (por ejemplo, la factura) y partí del diseño estándar con «Editar original». Ubicá los campos y tocá «Guardar».")]),
        // Recorrido de una venta para quien prueba el sistema (demos). El primer botón se saltea si hay un solo punto
        // de venta (la pantalla entra directo).
        new AyudaGuia("vender-mostrador","Vender en el mostrador","mostrador","elegir-el-punto-de-venta","/ventas/punto-venta",[
            new("Entrá a Ventas → Punto de venta.","/ventas/punto-venta"),
            new("Tocá el punto de venta de mostrador para abrirlo.",Selector:"[data-ayuda='punto-venta-mostrador']",Opcional:true),
            new("Tocá un artículo para sumarlo al carrito (cada toque suma uno). Si no lo ves, buscalo arriba en «Buscar artículos».",Selector:"[data-ayuda='pos-catalogo']"),
            new("El cliente es «Consumidor final». Si querés venderle a otro, tocá acá y buscalo; si no, salteá este paso.",Selector:"[data-ayuda='pos-cliente']"),
            new("Arriba elegís el comprobante (por ejemplo EFC, factura electrónica). Tocá el que quieras o salteá este paso.",Selector:"[data-ayuda='pos-comprobante']"),
            new("Tocá «Cobrar». Si está gris, primero abrí la caja: menú ☰ → «Abrir caja».",Selector:"[data-ayuda='pos-cobrar']"),
            new("Elegí cómo te pagan (efectivo, tarjeta…), revisá el importe y tocá «ACEPTAR» o «ACEPTAR E IMPRIMIR». ¡Venta hecha!")],
            TambienPara:["buscar-y-cargar-articulos","modificar-el-carrito","elegir-el-cliente","tipo-de-comprobante","cobrar"]),
        // Recorridos por rubro (AyudaRecorridos, 2026-12-15): guías de pocos pasos, solo lo justo para la primera vez.
        // Con las casillas que pide CuentasComercialesValidator para guardar (2026-12-15): con sólo el nombre daba error.
        // Provincia y país vienen elegidos de entrada.
        new AyudaGuia("cliente-nuevo","Cargar un cliente","archivos","dar-de-alta-un-cliente","/clientes",[
            new("Entrá a Archivos → Clientes.","/clientes"),
            new("Tocá «Nuevo cliente», el botón azul de arriba a la izquierda.",Icono:"plus-circle",Etiqueta:"Nuevo cliente"),
            new("Escribí el nombre del cliente o de su empresa.",Etiqueta:"Razón social"),
            new("Elegí el tipo de documento: C.U.I.T si tiene, o D.N.I si es una persona.",Etiqueta:"Tipo documento"),
            new("Escribí el número, sin guiones. Si es un CUIT, tocá «Consultar ARCA» al lado: completa el nombre, el domicilio y el IVA solo.",Etiqueta:"CUIT / Nro. documento"),
            new("Escribí la calle (y al lado, la altura). Si la completó ARCA, seguí.",Etiqueta:"Calle"),
            new("Escribí la localidad. Si la completó ARCA, seguí.",Etiqueta:"Localidad"),
            new("Elegí la condición frente al IVA (para un particular, Consumidor final).",Etiqueta:"Condición IVA",Opcional:true),
            new("Tocá «Guardar». Si algo queda en rojo, completalo y volvé a tocar «Guardar».",Icono:"floppy",Etiqueta:"Guardar"),
            new("¡Listo! Ya lo podés elegir cuando le vendés o le hacés una factura.")]),
        new AyudaGuia("ticket-nuevo","Crear un ticket","tickets","crear-un-ticket","/tickets",[
            new("Entrá a Tickets.","/tickets"),
            new("Tocá «Nuevo», el botón azul de arriba a la izquierda.",Icono:"plus-circle",Etiqueta:"Nuevo"),
            new("Contá en pocas palabras qué hay que hacer.",Etiqueta:"Nombre del ticket"),
            new("Si es para un cliente, buscalo y elegilo. Si no, salteá este paso.",Etiqueta:"Cliente / empresa",Opcional:true),
            new("Tocá «Guardar», arriba a la izquierda.",Etiqueta:"Guardar"),
            new("¡Listo! El ticket queda en la mesa de ayuda para quien lo tenga asignado.")]),
        // Con lo que pide PartesHorasService para guardar: cliente y minutos (el usuario ya viene puesto).
        new AyudaGuia("parte-nuevo","Cargar un parte de horas","tickets","cargar-un-parte","/partes-de-horas",[
            new("Entrá a Partes de horas.","/partes-de-horas"),
            new("Tocá «Nuevo parte», el botón azul de arriba a la izquierda.",Icono:"plus-circle",Etiqueta:"Nuevo parte"),
            new("Escribí el código del cliente al que le hiciste el trabajo (lo ves en Archivos → Clientes).",Etiqueta:"Código cliente"),
            new("Contá en pocas palabras qué hiciste.",Etiqueta:"Descripción de la tarea"),
            new("Poné cuántos minutos te llevó.",Selector:"[data-ayuda='minutos']"),
            new("Tocá «Guardar».",Icono:"floppy",Etiqueta:"Guardar"),
            new("¡Listo! Las horas quedan cargadas para el informe del cliente.")]),
        new AyudaGuia("cotizacion-nueva","Hacer un presupuesto","crm","armar-una-cotizacion","/cotizaciones",[
            new("Entrá a CRM → Cotizaciones.","/cotizaciones"),
            new("Tocá «Nueva cotización», arriba.",Selector:"[data-ayuda='nueva']"),
            new("Elegí el cliente: tocá «Cambiar», al lado de «Sin cliente asignado», y buscalo por nombre o CUIT.",Selector:"[data-ayuda='cotiz-cliente']",Opcional:true),
            new("Tocá «Agregar» y cargá lo que cotizás, con la cantidad y el precio.",Etiqueta:"Agregar"),
            new("Tocá «Guardar borrador».",Selector:"[data-ayuda='guardar']"),
            new("¡Listo! Desde la cotización lo podés mandar por mail o imprimir.")]),
        new AyudaGuia("ver-ventas","Ver cuánto vendiste","ventas-modulo","inicio-de-ventas-tablero","/ventas-dashboard",[
            new("Entrá a Tableros → Ventas.","/ventas-dashboard"),
            new("Acá ves el total vendido y cómo vas mes a mes. Para elegir otro período, tocá el embudo del buscador de arriba.")]),
        // Armar el punto de venta (2026-12-15): en una base nueva no hay ninguno, y sin él no hay caja ni venta.
        // Pide código, nombre y modo (PuntoVentaConfigValidator); la caja sale del usuario o es la 1.
        new AyudaGuia("punto-venta-nuevo","Armar tu punto de venta","mostrador","elegir-el-punto-de-venta","/ventas/puntos-venta",[
            new("Entrá a Ventas → Punto de venta → Agregar o editar puntos.","/ventas/puntos-venta"),
            new("Tocá «+ Nuevo».",Etiqueta:"+ Nuevo"),
            new("Escribí un código corto, de hasta 4 letras o números: por ejemplo 001.",Selector:"[data-ayuda='pv-codigo']"),
            new("Poné un nombre, por ejemplo Mostrador o Caja 1.",Selector:"[data-ayuda='pv-nombre']"),
            new("Tocá «Guardar». El modo ya viene en Mostrador, que es para vender en la caja.",Etiqueta:"Guardar"),
            new("¡Listo! Ya aparece en Ventas → Punto de venta. El comprobante y la lista de precios los ajustás después, si hace falta.")]),
        // El salón: al guardarlo con modo Salón se arma solo un sector con barra y mesas (PuntoVentaAdministracion).
        new AyudaGuia("salon-nuevo","Armar tu salón","salon","antes-de-empezar","/ventas/puntos-venta",[
            new("Entrá a Ventas → Punto de venta → Agregar o editar puntos.","/ventas/puntos-venta"),
            new("Tocá «+ Nuevo».",Etiqueta:"+ Nuevo"),
            new("Escribí un código corto, de hasta 4 letras o números: por ejemplo SAL.",Selector:"[data-ayuda='pv-codigo']"),
            new("Poné un nombre, por ejemplo Salón.",Selector:"[data-ayuda='pv-nombre']"),
            new("En «Modo» elegí Salón.",Selector:"[data-ayuda='pv-modo']"),
            new("Tocá «Guardar». Se arma solo el salón con una barra y algunas mesas.",Etiqueta:"Guardar"),
            new("¡Listo! Abajo podés cambiar la cantidad de mesas y tocar «Aplicar». Para atender, entrá a Ventas → Punto de venta.")]),
        // El salón, escrito a mano (2026-12-15): la guía armada con el manual no marcaba las mesas ni los botones.
        new AyudaGuia("salon-mesa","Abrir una mesa y cargar lo que piden","salon","abrir-una-mesa","/ventas/punto-venta",[
            new("Entrá a Ventas → Punto de venta.","/ventas/punto-venta"),
            new("Tocá la tarjeta del salón.",Selector:"[data-ayuda='punto-venta-salon']",Opcional:true),
            new("Tocá una mesa libre.",Selector:"[data-ayuda='mesa-libre']"),
            new("Poné cuántas personas son. Si te pide mozo, elegilo.",Selector:"[data-ayuda='mesa-cubiertos']",Opcional:true),
            new("Tocá «Abrir y cargar»: la mesa queda abierta y vas a cargar lo que piden.",Selector:"[data-ayuda='mesa-abrir-cargar']"),
            new("Tocá lo que pidieron para sumarlo (cada toque suma uno).",Selector:"[data-ayuda='pos-catalogo']"),
            new("Tocá «Enviar comanda»: se suma a la mesa y sale a la cocina o a la barra.",Selector:"[data-ayuda='pos-comanda']"),
            new("¡Listo! En el plano la mesa queda ocupada. Si piden algo más, tocá la mesa y «Agregar artículos».")]),
        new AyudaGuia("salon-cobrar","Cobrar una mesa","salon","precuenta-y-cobro","/ventas/punto-venta",[
            new("Entrá a Ventas → Punto de venta.","/ventas/punto-venta"),
            new("Tocá la tarjeta del salón.",Selector:"[data-ayuda='punto-venta-salon']",Opcional:true),
            new("Tocá la mesa que se va.",Selector:"[data-ayuda='mesa-ocupada']"),
            new("Si te piden la cuenta, tocá «Precuenta»: imprime lo consumido (no es factura). Si no, salteá este paso.",Selector:"[data-ayuda='mesa-precuenta']",Opcional:true),
            new("Tocá «Cobrar». Si la caja está cerrada, primero te pide abrirla.",Selector:"[data-ayuda='mesa-cobrar']"),
            new("Elegí cómo te pagan (efectivo, tarjeta…) y tocá «Aceptar» o «Aceptar e imprimir». La mesa queda libre.")]),
        // Abrir y cerrar la caja (demos, 2026-12-14): la guía automática no llegaba, sus pantallas cuelgan del selector.
        new AyudaGuia("abrir-caja","Abrir la caja","mostrador","abrir-la-caja","/ventas/punto-venta",[
            new("Entrá a Ventas → Punto de venta.","/ventas/punto-venta"),
            new("Tocá la tarjeta del punto de venta de mostrador.",Selector:"[data-ayuda='punto-venta-mostrador']",Opcional:true),
            new("Tocá «Abrir caja», en el aviso de arriba.",Selector:"[data-ayuda='pos-abrir-caja']",Opcional:true),
            new("Escribí el Saldo inicial: la plata en efectivo con la que arranca la caja (si no hay, poné 0).",Etiqueta:"Saldo inicial",Opcional:true),
            new("Tocá «Abrir caja» abajo para confirmar. Si no viste el aviso, tu caja ya estaba abierta: ya podés vender.")]),
        new AyudaGuia("cerrar-caja","Cerrar la caja","mostrador","corte-x-y-cierre-de-caja","/ventas/punto-venta",[
            new("Entrá a Ventas → Punto de venta.","/ventas/punto-venta"),
            new("Tocá la tarjeta del punto de venta de mostrador.",Selector:"[data-ayuda='punto-venta-mostrador']",Opcional:true),
            new("Abrí el menú ☰, arriba a la derecha.",Selector:"[data-ayuda='pos-menu']"),
            new("Tocá «Cerrar caja». Si está gris, la caja no está abierta: no hay nada que cerrar.",Icono:"lock",Etiqueta:"Cerrar caja"),
            new("Contá el efectivo y escribilo en Saldo final declarado. Abajo ves la diferencia contra lo que debería haber.",Etiqueta:"Saldo final declarado",Opcional:true),
            new("Revisá cuánto queda de fondo para mañana y tocá «Cerrar caja». Para volver a vender, abrí la caja de nuevo.")]),
        // Lo que más preguntaba un cliente nuevo y el manual no tenía con ese nombre (2026-12-15).
        new AyudaGuia("anular-venta","Anular una venta con nota de crédito","mostrador","anular-una-venta-o-hacer-una-devolucion","/ventas/punto-venta",[
            new("Entrá a Ventas → Punto de venta.","/ventas/punto-venta"),
            new("Tocá la tarjeta del punto de venta de mostrador.",Selector:"[data-ayuda='punto-venta-mostrador']",Opcional:true),
            new("Abrí el menú ☰, arriba a la derecha.",Selector:"[data-ayuda='pos-menu']"),
            new("Tocá «Nota de crédito (NC)». Si no aparece, tu usuario no tiene ese comprobante: pedíselo a quien administra el sistema.",Etiqueta:"Nota de crédito (NC)"),
            new("Elegí la venta que querés anular: buscala por número o tildá «Buscar en todos los clientes», y tocá «Elegir»."),
            new("Cargá los artículos que se devuelven (si anulás toda la venta, todos), tocá «Cobrar» y elegí cómo le devolvés la plata. Se autoriza en ARCA como una factura.")]),
        new AyudaGuia("anular-factura","Anular una factura con nota de crédito","ventas","anular-una-factura-o-una-venta-hecha-mal","/ventas/carga-comprobantes",[
            new("Entrá a Ventas → Carga de comprobantes.","/ventas/carga-comprobantes"),
            new("Tocá «Nuevo comprobante directo», arriba.",Selector:"[data-ayuda='directa']"),
            new("Elegí el cliente y, en Tipo de comprobante, «Nota de crédito electrónica».",Etiqueta:"Tipo de comprobante",Opcional:true),
            new("Elegí la Factura asociada (la que querés anular) y cargá los artículos que se devuelven, o todos si anulás la factura entera."),
            new("Tocá «Validar» y, si está todo bien, «Emitir». Si la factura salió con un dato mal, después hacé una nueva bien hecha.")],
            TambienPara:["notas-de-credito-y-debito"]),
        new AyudaGuia("factura-whatsapp","Mandar una factura por WhatsApp o mail","ventas","mandar-una-factura-por-whatsapp-o-por-mail","/ventas/carga-comprobantes/visor",[
            new("Entrá a Ventas → Carga de comprobantes → Ver comprobantes.","/ventas/carga-comprobantes/visor"),
            new("Buscá la factura: escribí arriba el cliente o el número."),
            new("En la fila de la factura tocá «Compartir».",Icono:"share",Etiqueta:"Compartir"),
            new("En Canal elegí WhatsApp o Email, revisá el celular o el mail y tocá «Enviar». Si dice que falta una plantilla, tocá «Crear plantilla para facturas» y esperá que Meta la apruebe.")]),
        new AyudaGuia("cambiar-clave","Cambiar la contraseña de un usuario","seguridad","cambiar-la-contrasena-de-un-usuario","/usuarios",[
            new("Entrá a Archivos → Seguridad → Usuarios.","/usuarios"),
            new("Tocá el usuario al que le querés cambiar la contraseña (puede ser el tuyo)."),
            new("Tocá la solapa «Acceso».",Etiqueta:"Acceso"),
            new("Escribí la nueva contraseña (hasta 13 caracteres).",Etiqueta:"Contraseña",Opcional:true),
            new("Escribila otra vez, igual.",Etiqueta:"Confirmación de contraseña",Opcional:true),
            new("Tocá «Guardar», arriba.",Selector:"[data-ayuda='guardar']"),
            new("¡Listo! La próxima vez que entre, usa la nueva contraseña.")]),
        // Antes de guiar pregunta (AyudaEntrevistas "whatsapp"): todos llegan acá con WhatsApp Business ya en el celular.
        new AyudaGuia("whatsapp","Conectar WhatsApp","conversaciones","vincular-whatsapp-business-a-alfacore",
            "/conversaciones/configuracion?seccion=canales&subseccion=whatsapp-api",[
            new("Entrá a Conversaciones → Configuración → Canales → WhatsApp.","/conversaciones/configuracion?seccion=canales&subseccion=whatsapp-api"),
            new("Tocá «Conectar WhatsApp» (si ya tenés otro número conectado, dice «Conectar otro WhatsApp»).",Selector:"[data-ayuda='conectar-whatsapp']"),
            new("Elegí «Ya uso WhatsApp Business».",Etiqueta:"Ya uso WhatsApp Business"),
            new("Tocá «Continuar»: se abre la ventana de Meta.",Etiqueta:"Continuar"),
            new("En la ventana de Meta: entrá con tu Facebook, elegí tu empresa (o creala), escribí el mismo número de WhatsApp Business y confirmá desde el celular cuando te lo pida. Si la ventana no se abre, permití las ventanas emergentes del navegador."),
            new("Al volver, esperá a que el número aparezca como conectado. Si te lo pide, tocá «Asignar usuarios» y elegí quiénes lo atienden."),
            new("Probalo: desde otro celular mandale un mensaje a ese número y fijate que llegue a Conversaciones. ¡Listo!")],
            Entrevista:"whatsapp",TambienPara:["activacion-de-chip-y-configuracion-de-whatsapp-business"]),
        // Instagram y Facebook (2026-12-28): «Conectar» lleva toda la página a Meta; al volver, la burbuja retoma la guía
        // en «Confirmar conexión» (PasoAlVolver).
        new AyudaGuia("instagram","Conectar Instagram","conversaciones","conectar-instagram",
            "/conversaciones/configuracion?seccion=canales&subseccion=instagram",[
            new("Entrá a Conversaciones → Configuración → Canales → Instagram.","/conversaciones/configuracion?seccion=canales&subseccion=instagram"),
            new("Tocá «Conectar Instagram» (si ya estaba conectado, dice «Volver a conectar»). Se abre Instagram: entrá con la cuenta del negocio y aceptá los permisos. Cuando vuelvas, seguimos acá.",Selector:"[data-ayuda='conectar-canal']"),
            new("Fijate que sea la cuenta de tu negocio y tocá «Confirmar conexión».",Selector:"[data-ayuda='confirmar-canal']"),
            new("Probalo: desde otra cuenta de Instagram mandale un mensaje a la del negocio, fijate que llegue a Conversaciones y contestalo. ¡Listo!")]),
        new AyudaGuia("facebook","Conectar Facebook","conversaciones","conectar-facebook-messenger",
            "/conversaciones/configuracion?seccion=canales&subseccion=facebook",[
            new("Entrá a Conversaciones → Configuración → Canales → Facebook.","/conversaciones/configuracion?seccion=canales&subseccion=facebook"),
            new("Tocá «Conectar Facebook» (si ya estaba conectado, dice «Volver a conectar»). Se abre Facebook: entrá con tu usuario, elegí la página del negocio y aceptá los permisos. Cuando vuelvas, seguimos acá.",Selector:"[data-ayuda='conectar-canal']"),
            new("Si aparecen varias páginas, tocá primero la de tu negocio. Después tocá «Confirmar conexión».",Selector:"[data-ayuda='confirmar-canal']"),
            new("Probalo: desde otro usuario de Facebook mandale un mensaje a la página, fijate que llegue a Conversaciones y contestalo. ¡Listo!")]) });

    /// <summary>Guías que salen de AlfaCore (la conexión con Meta) y siguen al volver: el paso en el que se retoman si la
    /// dirección es la de la vuelta de esa misma conexión ("?seccion=canales&amp;subseccion=instagram&amp;meta_conexion=…"), o null.</summary>
    internal static int? PasoAlVolver(AyudaGuia guia,string uri)
    {
        if(!uri.Contains("meta_conexion=",StringComparison.OrdinalIgnoreCase) || !uri.Contains(guia.Ruta.Split('?')[^1]+"&",StringComparison.OrdinalIgnoreCase))return null;
        for(var i=0;i<guia.Pasos.Count;i++)if(guia.Pasos[i].Selector=="[data-ayuda='confirmar-canal']")return i;
        return null;
    }

    public static AyudaGuia? Obtener(string clave)=>Todas.FirstOrDefault(g=>g.Clave==clave);

    // "[[bi:plus-circle]] **Nueva oportunidad**" o "[[bi:graph-up-arrow]] (**Crear oportunidad…**)": botón del manual.
    private static readonly Regex BotonDelManual=new(@"\[\[bi:([a-z0-9-]{1,60})\]\]\s*\(?\*\*([^*\n]{2,80})\*\*",RegexOptions.Compiled);
    // Lo que va en negrita en un paso: botón (con su ícono si lo tiene), solapa, sección o casilla.
    private static readonly Regex Negrita=new(@"(?:\[\[bi:([a-z0-9-]{1,60})\]\]\s*\(?)?\*\*([^*\n]{2,80})\*\*",RegexOptions.Compiled);
    private static readonly Regex PasoNumerado=new(@"^\s*\d+\.\s",RegexOptions.Compiled|RegexOptions.Multiline);
    internal const int MaximoBotones=3;
    private static readonly Regex Imperativo=new(@"\b(?:[Tt]ocá|[Pp]ulsá|[Pp]resioná|[Uu]sá|[Hh]acé clic|[Ee]legí|[Aa]brí|[Ee]ntrá|[Ss]eleccioná|[Mm]arcá|[Tt]ildá)\b",RegexOptions.Compiled);
    private static IEnumerable<string> Oraciones(string linea)=>PrimeraOracion.Split(linea);

    /// <summary>
    /// Guía armada con el artículo del manual (2026-12-11, "igual no me guía" en CRM): lleva a la pantalla del
    /// artículo y sigue sus pasos numerados de a uno (iluminando el botón que nombra cada paso, si nombra uno).
    /// Sin pasos numerados, ilumina en orden los botones que nombra. Null si el artículo no tiene pantalla en el
    /// menú del usuario o no da nada para guiar.
    /// </summary>
    public static AyudaGuia? Automatica(AyudaFuente fuente,IReadOnlyList<ShellMenuSearchItemDto> menu)
    {
        var articulo=AyudaManuales.Obtener(fuente.Tema).Articulos.FirstOrDefault(a=>a.Id==fuente.Articulo);
        if(articulo is null)return null;
        var (ruta,_)=AyudaIaService.Pantalla(fuente,menu);
        if(ruta is null || AyudaIaService.ItemMenu(ruta,menu) is not { } item || AyudaIaService.CaminoMenu(ruta,menu) is not { } camino)return null;
        // Las rutas del mapa que no empiezan con "/" son pedazos ("cobranzas"): se va a la opción del menú.
        var destino=ruta.StartsWith('/') ? AyudaIaService.RutaRelativa(ruta) : AyudaIaService.RutaRelativa(item.RutaWeb);
        // Sin pasos ni botones en el artículo, igual lo lleva a la pantalla.
        var pasos=PasosDelManual(articulo.Contenido);
        // Mostrador (2026-12-14): sus pantallas cuelgan del selector de punto de venta; se entra por la tarjeta.
        // Salón (2026-12-15): igual que el mostrador, se entra por la tarjeta del punto de venta de salón.
        // Un artículo sin pantalla propia (abrir una mesa, cobrar) caía en otra del mismo manual, como la de imprimir los QR.
        if(fuente.Tema=="salon" && destino.StartsWith("/ventas/punto-venta",StringComparison.OrdinalIgnoreCase)
            && !AyudaManuales.Pantallas.Any(p=>p.Tema=="salon" && p.Articulo==articulo.Titulo))
        {
            destino="/ventas/punto-venta";
            pasos=[new("Tocá la tarjeta del punto de venta de salón.",Selector:"[data-ayuda='punto-venta-salon']",Opcional:true),..pasos];
        }
        // Solo el selector y el mostrador: el informe (/ventas/punto-venta/informe) tiene pantalla propia.
        if(fuente.Tema=="mostrador" && (destino.Equals("/ventas/punto-venta",StringComparison.OrdinalIgnoreCase)
            || destino.StartsWith("/ventas/punto-venta/mostrador",StringComparison.OrdinalIgnoreCase)))
        {
            // "¿Cómo hago para vender?" citaba la presentación del manual, sin pasos: mejor el recorrido de una venta.
            if(pasos.Count==0 && Obtener("vender-mostrador") is { } venta && Disponible(venta,menu))return venta;
            destino="/ventas/punto-venta";
            pasos=[new("Tocá la tarjeta del punto de venta de mostrador.",Selector:"[data-ayuda='punto-venta-mostrador']",Opcional:true),..pasos];
        }
        return new AyudaGuia("auto:"+fuente.Id,articulo.Titulo,fuente.Tema,fuente.Articulo,destino,
            [new($"Entrá a {camino}.",destino),..pasos,new("Listo. Si querés tener todo a mano, tocá «Ver los pasos» en mi respuesta.")]);
    }

    internal const int MaximoLineas=10;
    internal const int MaximoPasos=30;

    /// <summary>Una línea numerada del manual da un paso por cada cosa en negrita ("**Teléfono**", "**Email**"): la
    /// burbuja las marca de a una. Sin líneas numeradas, los botones del artículo.</summary>
    internal static IReadOnlyList<AyudaGuiaPaso> PasosDelManual(string contenido)
    {
        var numerados=contenido.Split('\n').Where(l=>PasoNumerado.IsMatch(l)).Take(MaximoLineas).ToArray();
        if(numerados.Length==0)
            return Botones(contenido).Select(b=>new AyudaGuiaPaso($"Tocá «{b.Etiqueta}».",Icono:b.Icono,Etiqueta:b.Etiqueta)).ToArray();
        var pasos=new List<AyudaGuiaPaso>();
        foreach(var linea in numerados)
        {
            var texto=TextoPaso(linea);
            var marcas=Marcas(linea);
            if(marcas.Count==0) pasos.Add(new AyudaGuiaPaso(texto));
            else if(marcas.Count==1) pasos.Add(new AyudaGuiaPaso(texto,Icono:marcas[0].Icono,Etiqueta:marcas[0].Etiqueta));
            else pasos.AddRange(marcas.Select((m,i)=>new AyudaGuiaPaso(texto,Icono:m.Icono,Etiqueta:m.Etiqueta,Parte:true,Opcional:i>0)));
        }
        return pasos.Take(MaximoPasos).ToArray();
    }

    /// <summary>Lo que va en negrita en una línea, en orden, con su ícono si lo tiene. Un camino de menú
    /// ("**Archivos → Artículos**") no cuenta: a la pantalla ya lleva el primer paso.</summary>
    private static readonly Regex Alternativas=new(@"(?<!\]\]\s*)\([^()]*\)",RegexOptions.Compiled);
    private static readonly Regex PrimeraOracion=new(@"(?<=[.!?])\s+(?=[A-ZÁÉÍÓÚÑ¿¡\[])",RegexOptions.Compiled);

    internal static IReadOnlyList<(string? Icono,string Etiqueta)> Marcas(string linea)
    {
        var lista=new List<(string?,string)>();
        // Solo la primera oración es lo que hay que hacer; lo que sigue son aclaraciones ("**Cancelar** descarta
        // la carga", "**Volver** sale") y la guía terminaba pidiendo tocar Cancelar (2026-12-14).
        linea=PrimeraOracion.Split(PasoNumerado.Replace(linea,""),2)[0];
        // Entre paréntesis van alternativas ("Elegí el **Cliente** (**Buscar cliente existente**, o **Cambiar**…)"):
        // eran pasos que no aparecían y repetían el mismo texto. El paréntesis pegado a un ícono es el nombre del botón.
        linea=Alternativas.Replace(linea,"");
        foreach(Match m in Negrita.Matches(linea))
        {
            var etiqueta=m.Groups[2].Value.Trim().TrimEnd(':').TrimEnd();
            if(etiqueta.Contains('→')||etiqueta.Length<2||lista.Any(x=>x.Item2==etiqueta)) continue;
            lista.Add((m.Groups[1].Success ? m.Groups[1].Value : null,etiqueta));
        }
        return lista;
    }

    /// <summary>"2. Tocá [[bi:floppy]] **Guardar**." → "Tocá Guardar." (el ícono lo dibuja el botón iluminado).</summary>
    internal static string TextoPaso(string linea)
    {
        var t=PasoNumerado.Replace(linea,"");
        // Con nombre ("[[bi:floppy]] **Guardar**") el ícono sobra; solo ("Con [[bi:search]] al lado") es "el botón".
        t=Regex.Replace(t,@"(?<=\b(?:[Cc]on|[Tt]ocá|[Pp]ulsá|[Uu]sá)\s+)\[\[bi:[a-z0-9-]{1,60}\]\](?!\s*\(?\*\*)","el botón");
        t=AyudaManuales.MarcaIcono.Replace(t,"").Replace("**","");
        t=Regex.Replace(Regex.Replace(t,@"\s+"," "),@"\s+([.,;:)])","$1").Trim();
        return t.Length>260 ? t[..257].TrimEnd()+"…" : t;
    }

    /// <summary>Botones que el texto manda tocar, o que se listan de a uno ("- [[bi:lock]] **Cerrar caja:** …"). Los que
    /// solo se describen ("los botones **Área**, **Línea** y **Barras** cambian el tipo de gráfico") no son pasos: la
    /// guía de "¿cuánto vendí este mes?" pedía tocarlos (2026-12-14).</summary>
    internal static IReadOnlyList<(string Icono,string Etiqueta)> Botones(string contenido)
        => contenido.Split('\n').SelectMany(l=>l.TrimStart().StartsWith("- ") ? [l] : Oraciones(l).Where(o=>Imperativo.IsMatch(o)))
            .SelectMany(o=>BotonDelManual.Matches(o)).Select(m=>(m.Groups[1].Value,m.Groups[2].Value.Trim().TrimEnd(':').TrimEnd()))
            .DistinctBy(b=>b.Item2,StringComparer.OrdinalIgnoreCase).Take(MaximoBotones).ToArray();

    /// <summary>
    /// La guía de la respuesta: la del primer artículo citado que tenga guía. Sólo si el usuario ve esa pantalla
    /// en su menú (sin permiso, "Guiame" lo mandaría a una pantalla que no puede abrir).
    /// </summary>
    public static AyudaGuia? ParaRespuesta(AyudaRespuesta respuesta,IReadOnlyList<ShellMenuSearchItemDto> menu,Func<string,bool>? oculta=null)
    {
        // Por cada fuente, en el orden que las citó la IA: primero la guía escrita a mano, si no la armada con el manual.
        // Una pantalla sin burbuja (Conversaciones, punto de venta) no sirve: al llegar, la guía desaparecería.
        // Antes, una guía escrita a mano para otro artículo citado del mismo manual: "¿cómo hago una venta?" citó primero
        // "Antes de empezar" (crear el punto de venta) y después "Cobrar", que tiene el recorrido de la venta (2026-12-14).
        if(respuesta.Fuentes.Count>0)
        {
            var tema=respuesta.Fuentes[0].Tema;
            var aMano=respuesta.Fuentes.Where(f=>f.Tema==tema)
                .Select(f=>Todas.FirstOrDefault(g=>g.Cita(f.Tema,f.Articulo) && Disponible(g,menu)))
                .FirstOrDefault(g=>g is not null && !(oculta?.Invoke(g.Ruta) ?? false));
            if(aMano is not null)return aMano;
        }
        foreach(var f in respuesta.Fuentes)
        {
            var guia=Todas.FirstOrDefault(g=>g.Cita(f.Tema,f.Articulo) && Disponible(g,menu)) ?? Automatica(f,menu);
            if(guia is not null && !(oculta?.Invoke(guia.Ruta) ?? false))return guia;
        }
        return null;
    }

    public static bool Disponible(AyudaGuia guia,IReadOnlyList<ShellMenuSearchItemDto> menu)
        => AyudaIaService.CaminoMenu(guia.Ruta,menu) is not null;
}
