namespace AlfaCore.Services;

/// <summary>
/// Una respuesta posible a una pregunta del Asistente Alfa. Primero se muestra <see cref="Respuesta"/> (si hay);
/// después, la pregunta <see cref="Siguiente"/>, o la guía (<see cref="Empezar"/>), o el pase a soporte.
/// <see cref="Articulo"/>: artículo del mismo manual que se ofrece abrir junto con la respuesta.
/// </summary>
public sealed record AyudaOpcion(string Texto,string? Respuesta=null,string? Siguiente=null,bool Empezar=false,bool Soporte=false,string? Articulo=null);

public sealed record AyudaPregunta(string Clave,string Texto,IReadOnlyList<AyudaOpcion> Opciones);

/// <summary>Preguntas que hace el asistente antes de una guía, para llevar a cada uno por el camino que le sirve.</summary>
public sealed record AyudaEntrevista(string Clave,string Tema,string Inicio,string Primera,IReadOnlyList<AyudaPregunta> Preguntas)
{
    public AyudaPregunta? Pregunta(string clave)=>Preguntas.FirstOrDefault(p=>p.Clave==clave);
}

/// <summary>
/// Entrevistas del Asistente Alfa (2026-12-14). Escritas a mano, como las guías: la IA no decide el camino. Se
/// abren con «Guiame» cuando la guía de la respuesta tiene entrevista (<see cref="AyudaGuia.Entrevista"/>).
/// </summary>
public static class AyudaEntrevistas
{
    private const string Vincular="vincular-whatsapp-business-a-alfacore";
    private const string Chip="activacion-de-chip-y-configuracion-de-whatsapp-business";

    public static IReadOnlyList<AyudaEntrevista> Todas { get; }=Array.AsReadOnly(new[] {
        new AyudaEntrevista("whatsapp","conversaciones",
            "¡Vamos! Para conectar bien tu WhatsApp te hago unas preguntas cortitas, así te llevo por el camino que te sirve.",
            "usa",
            [
                new("usa","¿El número que querés usar ya tiene **WhatsApp Business** en un celular?",[
                    new("Sí, ya uso WhatsApp Business",Siguiente:"celular"),
                    new("Tiene el WhatsApp común",
                        Respuesta:"Para conectarlo a AlfaCore tiene que estar en **WhatsApp Business** (es gratis). Podés pasar ese mismo número sin perder tus chats: instalá **WhatsApp Business** en el celular, abrila y elegí usar tu número de siempre; la app te ofrece traer las conversaciones.",
                        Siguiente:"pasado"),
                    new("Es un número nuevo",Siguiente:"chip"),
                    new("No sé cómo darme cuenta",
                        Respuesta:"Mirá el ícono en el celular: **WhatsApp Business** es verde con una **B** adentro; el común tiene un teléfono. También podés abrir la app, ir a **Configuración** y fijarte si dice **Herramientas para la empresa**: eso es Business.",
                        Siguiente:"usa")
                ]),
                new("pasado","Cuando lo tengas en WhatsApp Business, seguimos. ¿Cómo estás?",[
                    new("Listo, ya lo pasé",Siguiente:"celular"),
                    new("Prefiero usar un número nuevo",Siguiente:"chip"),
                    new("Lo hago más tarde",Respuesta:"Dale. Cuando lo tengas, preguntame de nuevo «¿Cómo conecto WhatsApp?» y seguimos desde acá.")
                ]),
                new("chip","¿El chip de ese número ya está activo? (puede recibir SMS o llamadas)",[
                    new("Sí, ya funciona",Siguiente:"cuenta"),
                    new("Todavía no",
                        Respuesta:"Primero activá el chip: ponelo en el celular, seguí las indicaciones de tu compañía (Personal, Claro, Movistar…) y comprobá que reciba un SMS. Los pasos completos están en el manual.",
                        Articulo:Chip,Siguiente:"chip-listo")
                ]),
                new("chip-listo","¿Ya tenés el chip funcionando?",[
                    new("Sí, ya funciona",Siguiente:"cuenta"),
                    new("Lo hago más tarde",Respuesta:"Dale. Cuando el chip funcione, preguntame de nuevo «¿Cómo conecto WhatsApp?» y seguimos desde acá.")
                ]),
                new("cuenta","¿Ya instalaste **WhatsApp Business** en ese celular y verificaste el número con el código que llega por SMS?",[
                    new("Sí, ya está",Siguiente:"celular"),
                    new("Todavía no",
                        Respuesta:"Hacelo desde el celular: descargá **WhatsApp Business** (ícono verde con una B) de Play Store o App Store, ingresá el número, poné el código de 6 dígitos que te llega por SMS y completá el nombre de la empresa y el rubro.",
                        Articulo:Chip,Siguiente:"cuenta-lista")
                ]),
                new("cuenta-lista","¿Ya quedó verificado en WhatsApp Business?",[
                    new("Sí, listo",Siguiente:"celular"),
                    new("Lo hago más tarde",Respuesta:"Dale. Cuando lo tengas, preguntame de nuevo «¿Cómo conecto WhatsApp?» y seguimos desde acá.")
                ]),
                new("celular","¿Tenés ese celular a mano ahora? Durante la conexión vas a tener que confirmar desde ahí.",[
                    new("Sí, lo tengo",Siguiente:"facebook"),
                    new("No, ahora no",Respuesta:"Sin el celular no se puede terminar. Cuando lo tengas, preguntame de nuevo «¿Cómo conecto WhatsApp?» y seguimos.")
                ]),
                new("facebook","La conexión se hace con una cuenta de **Facebook** (de Meta). ¿Tenés una?",[
                    new("Sí, tengo",Siguiente:"empresa"),
                    new("No tengo",
                        Respuesta:"Necesitás una cuenta de Facebook personal solo para entrar: no se publica nada. Podés crearla en facebook.com, o pedirle este paso a quien maneja la página de Facebook de tu empresa.",
                        Siguiente:"facebook-lista")
                ]),
                new("facebook-lista","¿Ya tenés la cuenta de Facebook?",[
                    new("Sí, ya la tengo",Siguiente:"empresa"),
                    new("Prefiero que me ayude soporte",Soporte:true)
                ]),
                new("empresa","Última: ¿tu empresa ya está cargada en Meta (por ejemplo, tiene página de Facebook o una cuenta comercial)?",[
                    new("Sí",Respuesta:"Perfecto: en la ventana de Meta la vas a elegir de la lista.",Empezar:true),
                    new("No / no sé",Respuesta:"No hay problema: si no aparece en la ventana de Meta, ahí mismo te deja crearla con el nombre de tu negocio.",Empezar:true)
                ])
            ]) });

    public static AyudaEntrevista? Obtener(string? clave)=>clave is null ? null : Todas.FirstOrDefault(e=>e.Clave==clave);
}
