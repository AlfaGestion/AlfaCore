using AlfaCore.Models;

namespace AlfaCore.Services;

/// <summary>
/// Un "¿Sabías que…?" del Asistente Alfa (2026-12-16): algo útil de la pantalla en la que está el usuario.
/// <see cref="Rutas"/>: pantallas donde aparece ("*" en cualquiera; "/x" en esa y las de abajo).
/// <see cref="Texto"/> es la notificación corta; <see cref="Detalle"/>, lo que se explica si toca «Contame más».
/// <see cref="Guia"/>: clave de <see cref="AyudaGuias"/> para ofrecer «Empezar» (si el usuario la tiene en su menú).
/// <see cref="PideTareas"/>: sólo si el Asistente IA le hace tareas; <see cref="PideAsistenteIa"/>: sólo con el módulo.
/// </summary>
public sealed record AyudaTip(string Clave,IReadOnlyList<string> Rutas,string Texto,string Detalle,string? Guia=null,
    bool PideTareas=false,bool PideAsistenteIa=false);

/// <summary>
/// Los "¿Sabías que…?" de cada pantalla. Sólo cosas que el sistema hace hoy y están en los manuales: si cambia una
/// pantalla, revisar acá. Los de la pantalla van antes que los generales.
/// </summary>
public static class AyudaTips
{
    public static IReadOnlyList<AyudaTip> Todos { get; }=Array.AsReadOnly(new AyudaTip[] {
        new("articulos-excel",["/articulos","/compras/articulos"],
            "¿Sabías que puedo cargarte muchos artículos de una vez desde un Excel?",
            "Tocá el clip 📎 acá abajo, elegí tu planilla y escribime «dame de alta estos artículos». Antes de grabar te muestro lo que voy a cargar, y no grabo nada hasta que confirmes. Los artículos que ya existen no se tocan.",
            PideTareas:true),
        new("precios-excel",["/articulos","/compras/articulos"],
            "¿Sabías que puedo actualizar tus precios con la lista de un proveedor?",
            "Adjuntá la lista con el clip 📎 y escribime «actualizá los precios» (o «son los costos nuevos»). Te muestro cada cambio antes de grabar y te aviso si algo sube o baja mucho.",
            PideTareas:true),
        new("clientes-arca",["/clientes"],
            "¿Sabías que con el CUIT se completan solos los datos del cliente?",
            "Al cargar un cliente, escribí el CUIT o el DNI y tocá **Consultar ARCA**: trae los datos que tiene ARCA, como la razón social y el domicilio. Así no los tipeás.",
            Guia:"cliente-nuevo"),
        new("clientes-excel",["/clientes"],
            "¿Sabías que puedo cargarte la lista de clientes desde un Excel?",
            "Tocá el clip 📎 acá abajo, elegí la planilla y escribime «cargá estos clientes». Si falta la dirección y hay CUIT, la busco en ARCA. Antes de grabar te muestro todo, y los que ya existen no se tocan.",
            PideTareas:true),
        new("proveedores-excel",["/proveedores","/compras/proveedores"],
            "¿Sabías que puedo cargarte los proveedores desde un Excel?",
            "Tocá el clip 📎 acá abajo, elegí la planilla y escribime «cargá estos proveedores». Te muestro lo que voy a cargar y grabo recién cuando confirmes.",
            PideTareas:true),
        new("factura-compartir",["/ventas/carga-comprobantes/visor"],
            "¿Sabías que desde acá podés mandar una factura por WhatsApp o por mail?",
            "Buscá la factura, tocá **Compartir**, elegí el canal y tocá **Enviar**. Al cliente le llega el comprobante en PDF.",
            Guia:"factura-whatsapp"),
        new("pos-cantidad",["/ventas/punto-venta"],
            "¿Sabías que podés cargar varias unidades de una vez con el lector?",
            "En el campo del código escribí **cantidad*código**, por ejemplo `3*7791728001723`, y apretá Enter. Se cargan las 3 unidades juntas."),
        new("pos-atajos",["/ventas/punto-venta"],
            "¿Sabías que el punto de venta tiene atajos de teclado?",
            "- **Ctrl+F:** cliente nuevo (con el cursor en el CUIT, para consultar ARCA).\n- **F2:** cobrar o grabar.\n- **Ctrl+P:** reimprimir comprobantes.\n- **Ctrl+B:** vaciar el carrito.\n\nLa lista completa está en el menú ☰ → **Atajos rápidos**."),
        new("cotizacion-ia",["/cotizaciones"],
            "¿Sabías que te puedo armar un presupuesto si me decís qué querés cotizar?",
            "Escribime, por ejemplo, «armame un presupuesto para Juan Pérez con 10 cajas de …». Te lo dejo preparado para que lo revises y lo grabes en pantalla completa.",
            PideAsistenteIa:true),
        new("usuarios-clave",["/usuarios"],
            "¿Sabías que desde acá le cambiás la contraseña a un usuario?",
            "Abrí el usuario, entrá a la solapa **Acceso**, escribí la contraseña nueva dos veces y tocá **Guardar**.",
            Guia:"cambiar-clave"),
        new("inicio-buscador",["=/"],
            "¿Sabías que con Ctrl + K encontrás cualquier pantalla?",
            "Apretá **Ctrl + K** (o tocá el buscador de Inicio), escribí lo que buscás, por ejemplo «clientes» o «cierre de caja», y elegí la pantalla."),
        new("inicio-favoritos",["=/"],
            "¿Sabías que podés tener a mano las pantallas que más usás?",
            "Buscá la pantalla en el buscador de Inicio y tocá la estrella ☆ (**Agregar a favoritos**). Aparece en **Favoritos**, en Inicio. Para sacarla, tocá la estrella de nuevo."),
        new("ia-datos",["*"],
            "¿Sabías que podés pedirme datos de tu empresa, como «¿cuánto vendí este mes?»?",
            "Escribímelo acá abajo y te respondo con los números de tu empresa, según lo que tu usuario puede ver. Si la respuesta es una tabla, la abrís en pantalla completa.",
            PideAsistenteIa:true)
    });

    public static AyudaTip? Obtener(string clave)=>Todos.FirstOrDefault(t=>t.Clave==clave);

    /// <summary>Si el tip va en esta pantalla ("*" cualquiera; "=/x" sólo esa; "/x" esa y las de abajo).</summary>
    public static bool VaEn(AyudaTip tip,string ruta)
    {
        var r=AyudaIaService.RutaRelativa(ruta);
        return tip.Rutas.Any(x => x=="*" || (x.StartsWith('=') ? r==x[1..] : r==x || r.StartsWith(x+"/",StringComparison.Ordinal)));
    }

    /// <summary>Si el usuario lo puede aprovechar: con el módulo o las tareas que pide.</summary>
    public static bool Sirve(AyudaTip tip,bool asistenteIa,bool haceTareas)
        => (!tip.PideAsistenteIa || asistenteIa) && (!tip.PideTareas || haceTareas);

    /// <summary>Los tips de esta pantalla que le sirven, primero los propios de la pantalla y después los generales.</summary>
    public static IReadOnlyList<AyudaTip> DePantalla(string ruta,bool asistenteIa,bool haceTareas)
        => Todos.Where(t => VaEn(t,ruta) && Sirve(t,asistenteIa,haceTareas))
            .OrderBy(t => t.Rutas.Contains("*") ? 1 : 0).ToArray();

    /// <summary>
    /// El "¿Sabías que…?" para mostrar ahora, o null: uno que no haya visto, y sólo si pasaron los días de espera desde
    /// el último que se le mostró (<paramref name="ultimo"/>, yyyy-MM-dd; vacío si nunca).
    /// </summary>
    public static AyudaTip? Elegir(string ruta,IReadOnlyCollection<string> vistos,string ultimo,int cadaDias,DateTime hoy,bool asistenteIa,bool haceTareas)
    {
        if(DateTime.TryParse(ultimo,out var fecha) && (hoy.Date-fecha.Date).TotalDays<cadaDias)return null;
        return DePantalla(ruta,asistenteIa,haceTareas).FirstOrDefault(t => !vistos.Contains(t.Clave));
    }

    /// <summary>La guía del tip, si existe y el usuario tiene esa pantalla en su menú.</summary>
    public static AyudaGuia? GuiaDe(AyudaTip tip,IReadOnlyList<ShellMenuSearchItemDto> menu)
        => tip.Guia is { } clave && AyudaGuias.Obtener(clave) is { } g && AyudaGuias.Disponible(g,menu) ? g : null;
}
