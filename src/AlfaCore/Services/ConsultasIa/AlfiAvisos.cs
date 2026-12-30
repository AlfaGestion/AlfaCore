using AlfaCore.Models;

namespace AlfaCore.Services.ConsultasIa;

/// <summary>Algo que Alfi le avisa al usuario porque a la pantalla le falta un dato.</summary>
/// <param name="Clave">Identifica el aviso: si el usuario lo descarta, no se repite en la sesión.</param>
/// <param name="Pedido">Lo que Alfi pide en el chat para cargarlo. Vacío: es solo una explicación.</param>
/// <param name="Ruta">Pantalla donde se carga a mano; también es la que da permiso para que lo cargue Alfi.</param>
public sealed record AlfiAviso(string Clave, string Texto, string Pedido = "", string Ruta = "")
{
    public bool SePuedeCargar => Pedido.Length > 0;
}

/// <summary>Guía pedida desde el módulo completo: la charla que hay que seguir en la burbuja y la guía a empezar.</summary>
public sealed record AlfiGuiaPedida(int IdConversacion, AyudaGuia Guia);

/// <summary>
/// Puente entre las pantallas y la burbuja de Alfi (2026-12-30, pedido de Evelyn: que Alfi avise qué dato falta y lo cargue por chat).
/// La pantalla avisa, la burbuja lo muestra y, al confirmarse una tarea, la pantalla vuelve a leer sus datos. Una por sesión (scoped).
/// </summary>
public sealed class AlfiAvisos
{
    private readonly HashSet<string> _descartados = new(StringComparer.OrdinalIgnoreCase);

    public AlfiAviso? Actual { get; private set; }
    public event Action? Cambio;
    /// <summary>El usuario pidió cargarlo hablando con Alfi.</summary>
    public event Action<AlfiAviso>? ChatPedido;
    /// <summary>Alfi guardó un dato o hizo una tarea: lo que faltaba puede estar cargado.</summary>
    public event Action? TareaHecha;

    /// <summary>En el módulo completo tocaron «Llevame a la pantalla» o «Abrir el manual»: lo hace la burbuja, con esa misma charla.</summary>
    public event Action<AlfiGuiaPedida>? GuiaPedida;
    public event Action<AyudaFuente>? ManualPedido;

    /// <summary>La burbuja está habilitada para guiar; si no, el módulo completo solo lleva a la pantalla.</summary>
    public bool PuedeGuiar => GuiaPedida is not null;

    public void PedirGuia(AlfiGuiaPedida pedido) => GuiaPedida?.Invoke(pedido);
    public void PedirManual(AyudaFuente fuente) => ManualPedido?.Invoke(fuente);

    /// <summary>La burbuja está en pantalla para atender <see cref="PedirChat"/>.</summary>
    public bool Disponible => ChatPedido is not null;

    public void Mostrar(AlfiAviso? aviso)
    {
        if (aviso is not null && _descartados.Contains(aviso.Clave)) aviso = null;
        if (Equals(aviso, Actual)) return;
        Actual = aviso;
        Cambio?.Invoke();
    }

    public void Quitar() => Mostrar(null);

    public void Descartar()
    {
        if (Actual is { } a) _descartados.Add(a.Clave);
        Quitar();
    }

    public void PedirChat(AlfiAviso aviso)
    {
        Quitar();
        ChatPedido?.Invoke(aviso);
    }

    public void AvisarTareaHecha() => TareaHecha?.Invoke();

    /// <summary>Qué decirle al usuario por los datos que le faltan a una plantilla, o null si solo faltan los que se escriben en cada envío.</summary>
    public static AlfiAviso? ParaPlantilla(string? plantilla, IReadOnlyCollection<PlantillaDatoFaltante> faltantes)
    {
        var nombre = (plantilla ?? string.Empty).Trim();
        if (faltantes.Any(f => f.Clave == WhatsAppTemplateVariableCatalog.PagoFormaPago))
            return new AlfiAviso($"forma-pago|{nombre}",
                $"Noté que a la plantilla «{nombre}» le falta la forma de pago de tu empresa. Si querés, decímela por acá y te la dejo cargada.",
                $"Para usar la plantilla «{nombre}» necesito la forma de pago de tu empresa.\n\nEscribime el **alias o CBU** y **a nombre de quién está**, tal como querés que " +
                "lo lea tu cliente. Por ejemplo: «transferencia al alias MI.EMPRESA, a nombre de Mi Empresa SRL».\n\nTe lo muestro antes de guardarlo y queda para todos los envíos.",
                "/ventas/reclamo-saldos");
        return faltantes.FirstOrDefault(f => f.Clave.Length > 0) is { } otro
            ? new AlfiAviso($"{otro.Clave}|{nombre}|{otro.Mensaje}", $"No pude completar la plantilla «{nombre}». {otro.Mensaje}")
            : null;
    }
}
