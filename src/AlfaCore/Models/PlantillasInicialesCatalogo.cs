using System.Text.Json;
using System.Text.RegularExpressions;

namespace AlfaCore.Models;

/// <summary>Una plantilla escrita con las variables por su nombre: <c>{{contact.name}}</c> (clave de
/// <see cref="WhatsAppTemplateVariableCatalog"/>, se completa sola) o <c>{{libre:15/01 a las 10}}</c> (se carga al enviar; lo que
/// sigue a "libre:" es el ejemplo que ve Meta). <see cref="PlantillasInicialesCatalogo.Compilar"/> la pasa al formato de Meta.</summary>
public sealed record PlantillaTexto(string NombreVisible, string NombreMeta, string Categoria, string Cuerpo, string Pie = "", bool ConPdf = false);

/// <summary>
/// Juego básico de plantillas de WhatsApp para una empresa que recién conecta su número (2026-12-29). Son genéricas: el nombre
/// de la empresa entra por <c>{empresa}</c>. Lo usan el alta automática, la pantalla de Plantillas y Alfi.
/// </summary>
public static class PlantillasInicialesCatalogo
{
    public const int CuerpoMaximo = 550; // el mismo tope que la pantalla de Plantillas
    public const int PieMaximo = 60;
    private const string PrefijoLibre = "libre:";

    public static IReadOnlyList<PlantillaTexto> Todas { get; } =
    [
        new("Primer contacto", "primer_contacto", ConversacionPlantillaCategorias.Marketing,
            "Hola {{contact.name}}, te escribimos de {empresa}. Este es nuestro WhatsApp para consultas, pedidos y novedades. " +
            "Agendanos y, cuando necesites algo, respondé este mensaje y te atendemos."),
        new("Retomar conversación", "retomar_conversacion", ConversacionPlantillaCategorias.Utility,
            "Hola {{contact.name}}, te escribimos de {empresa} para continuar con la consulta que nos hiciste por este medio. " +
            "Respondé este mensaje y lo seguimos."),
        new("Recordatorio de saldo", "recordatorio_de_saldo", ConversacionPlantillaCategorias.Utility,
            "Hola {{contact.name}}, te recordamos que tenés un saldo pendiente en tu cuenta con {empresa}. Detalle: {{cobranza.detalleDeuda}}. " +
            "Podés abonarlo por estos medios: {{pago.formaPago}}. Si ya pagaste, respondé este mensaje con el comprobante. ¡Gracias!"),
        // Mismo nombre y variables que "Crear plantilla para facturas" de Ver comprobantes → Compartir.
        new("Envío de factura", "envio_de_factura", ConversacionPlantillaCategorias.Utility,
            "Hola {{cliente.nombre}}, te enviamos el comprobante {{factura.detalle}}. Lo encontrás en el archivo adjunto. " +
            "Ante cualquier consulta, respondé este mensaje.", ConPdf: true),
        // Las tres variables van en el orden que manda PedidoListoAvisoService: cliente, número de pedido, entrega.
        new("Pedido listo", "pedido_listo", ConversacionPlantillaCategorias.Utility,
            "Hola {{contact.name}}, tu pedido {{libre:0001-00000123}} de {empresa} ya está listo. Entrega o retiro: {{libre:15/01 10:00}}. " +
            "Ante cualquier consulta, respondé este mensaje."),
        new("Novedades y ofertas", "novedades_y_ofertas", ConversacionPlantillaCategorias.Marketing,
            "Hola {{contact.name}}, en {empresa} tenemos novedades y ofertas para vos. " +
            "Respondé este mensaje y te pasamos los productos y precios de esta semana.",
            "Si no querés recibir novedades, avisanos por acá.")
    ];

    private static readonly Dictionary<string, string> Ejemplos = new(StringComparer.Ordinal)
    {
        [WhatsAppTemplateVariableCatalog.ContactName] = "Juan Pérez",
        [WhatsAppTemplateVariableCatalog.ContactPhone] = "5491100000000",
        [WhatsAppTemplateVariableCatalog.ContactEmail] = "cliente@ejemplo.com",
        [WhatsAppTemplateVariableCatalog.ClienteNombre] = "Cliente Ejemplo S.A.",
        [WhatsAppTemplateVariableCatalog.ClienteCodigo] = "112010001",
        [WhatsAppTemplateVariableCatalog.FechaHoy] = "15/01/2027",
        [WhatsAppTemplateVariableCatalog.FechaAyer] = "14/01/2027",
        [WhatsAppTemplateVariableCatalog.HoraActual] = "10:30",
        [WhatsAppTemplateVariableCatalog.MesActual] = "enero de 2027",
        [WhatsAppTemplateVariableCatalog.AnioActual] = "2027",
        [WhatsAppTemplateVariableCatalog.CobranzaDetalleDeuda] = "FC 0001-00000123 por $ 150.000,00",
        [WhatsAppTemplateVariableCatalog.PagoFormaPago] = "transferencia al alias EMPRESA.EJEMPLO",
        [WhatsAppTemplateVariableCatalog.FacturaDetalle] = "FC 0001-00000123 A del 15/01/2027 por $ 150.000,00"
    };

    /// <summary>Variables que se completan solas al enviar desde Conversaciones o desde la pantalla que manda la plantilla.</summary>
    public static IEnumerable<string> Claves => Ejemplos.Keys;

    /// <summary>
    /// Pasa la plantilla al formato que guarda Conversaciones ({{1}}, {{2}}… con su variable y su ejemplo) y controla lo que Meta
    /// rechaza. Tira <see cref="InvalidOperationException"/> con el motivo en palabras simples.
    /// </summary>
    public static ConversacionPlantillaSaveRequest Compilar(PlantillaTexto p, string? empresa)
    {
        var nombre = (p.NombreVisible ?? string.Empty).Trim();
        if (nombre.Length == 0) throw new InvalidOperationException("Falta el nombre de la plantilla.");
        var categoria = (p.Categoria ?? string.Empty).Trim().ToUpperInvariant();
        if (categoria is not (ConversacionPlantillaCategorias.Marketing or ConversacionPlantillaCategorias.Utility))
            throw new InvalidOperationException("La categoría tiene que ser MARKETING o UTILITY.");

        var posiciones = new Dictionary<string, int>(StringComparer.Ordinal);
        var mapeos = new Dictionary<int, string>();
        var ejemplos = new List<string>();
        var cuerpo = Regex.Replace((p.Cuerpo ?? string.Empty).Trim().Replace("\r\n", "\n"), @"\{\{\s*([^{}]+?)\s*\}\}", m =>
        {
            var clave = m.Groups[1].Value;
            if (posiciones.TryGetValue(clave, out var ya)) return $"{{{{{ya}}}}}";
            string ejemplo;
            if (clave.StartsWith(PrefijoLibre, StringComparison.OrdinalIgnoreCase))
            {
                ejemplo = clave[PrefijoLibre.Length..].Trim();
                if (ejemplo.Length == 0) throw new InvalidOperationException("Cada dato libre necesita un ejemplo: {{libre:15/01 a las 10}}.");
            }
            else if (!Ejemplos.TryGetValue(clave, out ejemplo!))
                throw new InvalidOperationException($"No existe la variable '{clave}'. Se puede usar {string.Join(", ", Ejemplos.Keys)} o {{{{libre:ejemplo}}}}.");
            var n = posiciones.Count + 1;
            posiciones[clave] = n;
            ejemplos.Add(ejemplo);
            if (Ejemplos.ContainsKey(clave)) mapeos[n] = clave;
            return $"{{{{{n}}}}}";
        });
        // Después de las variables: un nombre de empresa con llaves no puede convertirse en variable.
        cuerpo = cuerpo.Replace("{empresa}", LimpiarEmpresa(empresa), StringComparison.Ordinal);
        cuerpo = Regex.Replace(cuerpo, @"\n{3,}", "\n\n");

        var pie = (p.Pie ?? string.Empty).Trim();
        if (cuerpo.Length == 0) throw new InvalidOperationException("Falta el texto de la plantilla.");
        if (cuerpo.Length > CuerpoMaximo) throw new InvalidOperationException($"El texto tiene {cuerpo.Length} caracteres y el máximo es {CuerpoMaximo}: hay que acortarlo.");
        if (pie.Length > PieMaximo) throw new InvalidOperationException($"El pie tiene {pie.Length} caracteres y el máximo es {PieMaximo}.");
        if (pie.Contains("{{", StringComparison.Ordinal)) throw new InvalidOperationException("El pie no puede llevar variables.");
        if (Regex.IsMatch(cuerpo, @"^\{\{\d+\}\}|\{\{\d+\}\}[\s.,;:!?]*$"))
            throw new InvalidOperationException("Meta no permite que el texto empiece ni termine con una variable: tiene que haber texto antes y después.");

        return new ConversacionPlantillaSaveRequest
        {
            NombreVisible = nombre,
            NombreMeta = p.NombreMeta,
            Categoria = categoria,
            EncabezadoFormato = p.ConPdf ? ConversacionPlantillaEncabezados.Documento : ConversacionPlantillaEncabezados.Texto,
            CuerpoTexto = cuerpo,
            PieTexto = pie,
            EjemplosVariablesJson = ejemplos.Count == 0 ? string.Empty : JsonSerializer.Serialize(ejemplos),
            VariableMappings = mapeos
        };
    }

    /// <summary>El cuerpo con los ejemplos puestos, como lo ve quien lo recibe.</summary>
    public static string VistaPrevia(ConversacionPlantillaSaveRequest p)
    {
        var ejemplos = p.EjemplosVariablesJson.Length == 0 ? [] : JsonSerializer.Deserialize<List<string>>(p.EjemplosVariablesJson) ?? [];
        return Regex.Replace(p.CuerpoTexto, @"\{\{(\d+)\}\}", m => int.Parse(m.Groups[1].Value) is var n && n <= ejemplos.Count ? ejemplos[n - 1] : m.Value);
    }

    private static string LimpiarEmpresa(string? empresa)
    {
        var e = Regex.Replace(empresa ?? string.Empty, @"[{}\s]+", " ").Trim();
        return e.Length == 0 ? "nuestra empresa" : e.Length > 60 ? e[..60].TrimEnd() : e;
    }
}
