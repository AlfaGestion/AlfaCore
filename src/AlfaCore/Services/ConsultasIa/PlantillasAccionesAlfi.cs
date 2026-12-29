using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using AlfaCore.Models;

namespace AlfaCore.Services.ConsultasIa;

/// <summary>
/// Plantillas de WhatsApp con Alfi (2026-12-29): "creame un par de plantillas para avisar que cerramos en enero". La IA escribe el
/// texto, el usuario lo ve y confirma, y se guarda y manda a Meta con las rutinas de la pantalla de Plantillas.
/// </summary>
public sealed class PlantillasAccionesAlfi(IPlantillasInicialesService iniciales, IConversacionesService conversaciones,
    IConversacionesConfigService config, IPermissionService permisos, IAppUserSessionService usuario)
{
    public const string Ruta = "/conversaciones";
    /// <summary>Consulta de solo lectura: sin ella la IA usa una acción como "búsqueda" (pasó con los recordatorios).</summary>
    public const string Ver = "ver_plantillas_whatsapp";
    private const string DescWhatsApp = "Opcional: nombre del WhatsApp de la empresa, solo si tiene varios y el usuario dijo cuál.";

    public static JsonObject DefinicionVer() => new()
    {
        ["type"] = "function",
        ["function"] = new JsonObject
        {
            ["name"] = Ver,
            ["description"] = "Lista las plantillas de WhatsApp de la empresa con su texto, categoría y estado en Meta (aprobada, en revisión, rechazada). " +
                              "Solo lee. Usala para '¿qué plantillas tengo?', '¿ya me la aprobaron?' y antes de crear una, para no repetirla.",
            ["parameters"] = new JsonObject { ["type"] = "object", ["properties"] = new JsonObject() }
        }
    };

    public async Task<string> VerAsync(CancellationToken ct)
    {
        try
        {
            await ExigirPermisoAsync(ct);
            var lista = new List<object>();
            foreach (var n in PorCuenta(await NumerosAsync(ct)))
                foreach (var p in await conversaciones.GetTemplatesAsync(new ConversacionPlantillaFilters { IdNumeroWhatsApp = n.IdNumero }, ct))
                    lista.Add(new { whatsapp = n.Nombre, nombre = p.NombreVisible, categoria = p.Categoria, estado = Estado(p.EstadoMeta), motivoRechazo = p.MetaRechazoMotivo, texto = p.CuerpoTexto });
            return JsonSerializer.Serialize(new { cantidad = lista.Count, plantillas = lista.Take(60), nota = "El estado es el de la última sincronización con Meta.", faltaCargar = await iniciales.FaltaFormaPagoAsync(ct) });
        }
        catch (InvalidOperationException ex)
        {
            return JsonSerializer.Serialize(new { error = ex is AppUserFacingException u ? u.UserMessage : ex.Message });
        }
    }

    [AccionAlfi("crear_plantilla_whatsapp", "Crear una plantilla de WhatsApp", Ruta)]
    [Description("Crea UNA plantilla de WhatsApp y la manda a Meta para que la apruebe. El texto lo escribís vos según lo que pide el usuario.")]
    public async Task<AccionPreparada> Crear(
        [Description("Nombre corto para reconocerla (ej. 'Cierre por vacaciones').")] string nombre,
        [Description("UTILITY si es sobre algo que el cliente ya hizo o tiene con la empresa (pedido, turno, factura, deuda). " +
                     "MARKETING si es promoción, novedades, saludo o invitación.")] string categoria,
        [Description("El mensaje, en español rioplatense, claro y cordial, hasta 500 caracteres. Donde va el nombre de la empresa poné {empresa}. " +
                     "Datos que se completan solos: {{contact.name}} nombre del contacto, {{cliente.nombre}} razón social, {{cobranza.detalleDeuda}} deuda, " +
                     "{{pago.formaPago}} cómo pagar, {{fecha.hoy}}. Cualquier otro dato que cambie en cada envío va como {{libre:ejemplo}}, con un ejemplo real " +
                     "(ej. {{libre:15/01 a las 10}}). No puede empezar ni terminar con un dato: siempre texto antes y después. " +
                     "No inventes precios, descuentos, fechas ni promesas que el usuario no dijo.")] string texto,
        [Description("Opcional: pie de hasta 60 caracteres, sin datos variables.")] string? pie = null,
        [Description(DescWhatsApp)] string? whatsapp = null,
        CancellationToken ct = default)
    {
        await ExigirPermisoAsync(ct);
        var numero = await ElegirNumeroAsync(whatsapp, ct);
        var nombreMeta = NombreMeta(nombre);
        var p = PlantillasInicialesCatalogo.Compilar(new PlantillaTexto(nombre, nombreMeta, categoria, texto, pie ?? string.Empty), numero.Nombre);
        var existentes = await conversaciones.GetTemplatesAsync(new ConversacionPlantillaFilters { IdNumeroWhatsApp = numero.IdNumero, IncluirInactivas = true }, ct);
        if (existentes.Any(e => string.Equals(e.NombreMeta, nombreMeta, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"Ya existe una plantilla llamada '{nombre}': usá otro nombre.");
        var datos = new List<(string, string)>
        {
            ("Plantilla", p.NombreVisible), ("WhatsApp", numero.Nombre), ("Categoría", p.Categoria == ConversacionPlantillaCategorias.Utility ? "Utilidad" : "Marketing"),
            ("Mensaje (con datos de ejemplo)", PlantillasInicialesCatalogo.VistaPrevia(p))
        };
        if (p.PieTexto.Length > 0) datos.Add(("Pie", p.PieTexto));
        var avisos = new List<string> { "Después de enviarla a Meta no se puede editar." };
        if (p.VariableMappings.ContainsValue(WhatsAppTemplateVariableCatalog.PagoFormaPago) && await iniciales.FaltaFormaPagoAsync(ct) is { Length: > 0 } falta) avisos.Add(falta);
        return new AccionPreparada
        {
            Resumen = $"Crear la plantilla \"{p.NombreVisible}\" y mandarla a Meta para su aprobación.",
            Datos = datos,
            Avisos = avisos,
            Hacer = async c => await iniciales.GuardarYEnviarAsync(p, numero.IdNumero, c) is { } motivo
                ? throw new InvalidOperationException($"No se pudo enviar la plantilla a Meta: {motivo.TrimEnd('.')}. Si quedó como borrador, está en Conversaciones → Plantillas.")
                : $"Listo: la plantilla \"{p.NombreVisible}\" ya está en Meta para su revisión. Cuando la aprueben la vas a poder usar."
        };
    }

    [AccionAlfi("crear_plantillas_basicas_whatsapp", "Crear las plantillas básicas de WhatsApp", Ruta)]
    [Description("Crea de una vez el juego básico de plantillas de WhatsApp (primer contacto, retomar conversación, recordatorio de saldo, envío de factura, " +
                 "pedido listo y novedades) y lo manda a Meta. Para 'creame las plantillas básicas / de siempre / para empezar'. Si pide un tema puntual, usá crear_plantilla_whatsapp.")]
    public async Task<AccionPreparada> CrearBasicas([Description(DescWhatsApp)] string? whatsapp = null, CancellationToken ct = default)
    {
        await ExigirPermisoAsync(ct);
        var numero = await ElegirNumeroAsync(whatsapp, ct);
        var avisos = new List<string> { "Las que ya existan no se repiten. Después de enviarlas a Meta no se pueden editar." };
        if (await iniciales.FaltaFormaPagoAsync(ct) is { Length: > 0 } falta) avisos.Add(falta);
        return new AccionPreparada
        {
            Resumen = $"Crear las plantillas básicas en {numero.Nombre} y mandarlas a Meta para su aprobación.",
            Datos = PlantillasInicialesCatalogo.Todas.Select(p => (p.NombreVisible, PlantillasInicialesCatalogo.VistaPrevia(PlantillasInicialesCatalogo.Compilar(p, numero.Nombre)))).ToList(),
            Avisos = avisos,
            Hacer = async c => (await iniciales.CrearYEnviarAsync(numero.IdNumero, false, c)).Texto()
        };
    }

    private async Task ExigirPermisoAsync(CancellationToken ct)
    {
        if (!await permisos.HasAccessAsync(PermisosWebCatalogo.ConversacionesPlantillas, ct))
            throw new InvalidOperationException("Tu usuario no tiene el permiso «Plantillas de WhatsApp».");
    }

    private async Task<List<ConversacionWhatsAppNumeroDto>> NumerosAsync(CancellationToken ct)
    {
        var lista = (await config.GetWhatsAppNumerosAsync(ct)).Where(n => n.Activo && !string.IsNullOrWhiteSpace(n.PhoneNumberId))
            // Los mismos que le ofrece la pantalla de Plantillas.
            .Where(n => usuario.CurrentUser?.SuperAdmin == true || n.Usuarios.Count == 0
                        || n.Usuarios.Contains(usuario.CurrentUser?.UserName ?? string.Empty, StringComparer.OrdinalIgnoreCase)).ToList();
        return lista.Count > 0 ? lista : throw new InvalidOperationException("No hay un WhatsApp conectado que puedas usar: se conecta en Conversaciones → Configuración → Canales.");
    }

    // Las plantillas son de la cuenta de Meta: dos números de la misma cuenta comparten las mismas.
    private static IEnumerable<ConversacionWhatsAppNumeroDto> PorCuenta(IEnumerable<ConversacionWhatsAppNumeroDto> numeros)
        => numeros.GroupBy(n => string.IsNullOrWhiteSpace(n.WabaId) ? $"n{n.IdNumero}" : n.WabaId.Trim()).Select(g => g.First());

    private async Task<ConversacionWhatsAppNumeroDto> ElegirNumeroAsync(string? pedido, CancellationToken ct)
    {
        var numeros = await NumerosAsync(ct);
        if (!string.IsNullOrWhiteSpace(pedido))
            return TicketsAccionesAlfi.Elegir(numeros, pedido, n => [n.Nombre])
                ?? throw new InvalidOperationException($"No encontré un único WhatsApp '{pedido}'. Hay: {string.Join(", ", numeros.Select(n => n.Nombre))}.");
        var cuentas = PorCuenta(numeros).ToList();
        return cuentas.Count == 1 ? cuentas[0]
            : throw new InvalidOperationException($"La empresa tiene varios WhatsApp: preguntá para cuál es. Hay: {string.Join(", ", numeros.Select(n => n.Nombre))}.");
    }

    internal static string NombreMeta(string? nombre)
    {
        var n = System.Text.RegularExpressions.Regex.Replace(TicketsAccionesAlfi.Normalizar(nombre), "[^a-z0-9]+", "_").Trim('_');
        return n.Length == 0 ? throw new InvalidOperationException("Falta el nombre de la plantilla.") : n.Length > 100 ? n[..100].TrimEnd('_') : n;
    }

    private static string Estado(string? meta) => (meta ?? string.Empty).Trim().ToUpperInvariant() switch
    {
        "APPROVED" => "aprobada", "PENDING" or "IN_APPEAL" => "en revisión", "REJECTED" => "rechazada",
        "PAUSED" => "pausada", "DISABLED" => "deshabilitada", "DRAFT" or "" => "borrador sin enviar", var otro => otro
    };

    internal const string ReglasPrompt =
        "- Plantillas de WhatsApp: si pide plantillas 'sobre' algo, escribilas vos completas con lo que dijo (no le pidas el texto) y prepará una acción por " +
        "cada una; si pide 'un par' son 2, con enfoques distintos. Aclarale que al confirmar se mandan a Meta y que Meta decide si las aprueba. " +
        "Crear una plantilla no le manda mensajes a ningún cliente.\n" +
        "- Datos de las plantillas: el nombre del contacto y la deuda se completan solos (el nombre sale de Contactos o del cliente; si no hay, el saludo sale sin nombre). " +
        "La forma de pago la carga la empresa una sola vez: si falta, o el usuario pregunta cómo completar las variables, pedile en una pregunta el alias o CBU y a nombre de quién está, y cuando te lo diga usá " +
        CobranzaAccionesAlfi.CargarFormaPago + "; si prefiere hacerlo él, es en Ventas → Reclamo de saldos → Mensaje y configuración. " +
        "Nunca inventes esos datos. Los que cambian en cada envío (número de pedido, fecha) los escribe quien manda la plantilla desde el chat.";
}
