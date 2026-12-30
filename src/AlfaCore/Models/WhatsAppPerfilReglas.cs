using System.Net.Mail;

namespace AlfaCore.Models;

/// <summary>Límites, rubros y armado del cambio del perfil de WhatsApp, según la documentación de Meta.</summary>
public static class WhatsAppPerfilReglas
{
    public const int MaxInfo = 139;
    public const int MaxDescripcion = 512;
    public const int MaxDireccion = 256;
    public const int MaxCorreo = 128;
    public const int MaxSitio = 256;
    public const int MaxFotoBytes = 5 * 1024 * 1024;

    public static readonly IReadOnlyList<(string Codigo, string Nombre)> Categorias =
    [
        ("OTHER", "Otro"),
        ("ALCOHOL", "Bebidas alcohólicas"),
        ("APPAREL", "Ropa e indumentaria"),
        ("AUTO", "Automotor"),
        ("BEAUTY", "Belleza, spa y peluquería"),
        ("EDU", "Educación"),
        ("ENTERTAIN", "Entretenimiento"),
        ("EVENT_PLAN", "Organización de eventos"),
        ("FINANCE", "Finanzas y bancos"),
        ("GOVT", "Servicio público y gobierno"),
        ("GROCERY", "Almacén y supermercado"),
        ("HEALTH", "Medicina y salud"),
        ("HOTEL", "Hotel y alojamiento"),
        ("NONPROFIT", "Organización sin fines de lucro"),
        ("ONLINE_GAMBLING", "Apuestas en línea"),
        ("OTC_DRUGS", "Medicamentos de venta libre"),
        ("PHYSICAL_GAMBLING", "Apuestas presenciales"),
        ("PROF_SERVICES", "Servicios profesionales"),
        ("RESTAURANT", "Restaurante"),
        ("RETAIL", "Compras y venta minorista"),
        ("TRAVEL", "Viajes y transporte")
    ];

    public static string NombreCategoria(string? codigo)
        => Categorias.FirstOrDefault(c => string.Equals(c.Codigo, codigo, StringComparison.OrdinalIgnoreCase)).Nombre ?? string.Empty;

    /// <summary>Saca espacios sobrantes y completa "https://" en los links escritos sin eso.</summary>
    public static WhatsAppPerfilDto Normalizar(WhatsAppPerfilDto perfil)
    {
        var sitios = new[] { Sitio(perfil.Sitio1), Sitio(perfil.Sitio2) }.Where(static s => s.Length > 0).ToArray();
        return perfil with
        {
            Info = Texto(perfil.Info),
            Descripcion = Texto(perfil.Descripcion),
            Direccion = Texto(perfil.Direccion),
            Correo = Texto(perfil.Correo),
            Categoria = CategoriaElegida(perfil.Categoria),
            Sitio1 = sitios.ElementAtOrDefault(0) ?? string.Empty,
            Sitio2 = sitios.ElementAtOrDefault(1) ?? string.Empty
        };
    }

    /// <summary>Primer problema de los datos ya normalizados, en palabras del usuario; null si están bien.</summary>
    public static string? Validar(WhatsAppPerfilDto original, WhatsAppPerfilDto nuevo)
    {
        if (nuevo.Info.Length == 0 && original.Info.Length > 0)
            return "WhatsApp no permite dejar vacía la frase corta. Escribí otra.";
        if (nuevo.Info.Length > MaxInfo)
            return $"La frase corta puede tener hasta {MaxInfo} caracteres.";
        if (nuevo.Descripcion.Length > MaxDescripcion)
            return $"La descripción puede tener hasta {MaxDescripcion} caracteres.";
        if (nuevo.Direccion.Length > MaxDireccion)
            return $"La dirección puede tener hasta {MaxDireccion} caracteres.";
        if (nuevo.Correo.Length > MaxCorreo)
            return $"El correo puede tener hasta {MaxCorreo} caracteres.";
        if (nuevo.Correo.Length > 0 && !CorreoValido(nuevo.Correo))
            return "El correo no es válido. Ejemplo: ventas@tuempresa.com.ar";
        foreach (var sitio in new[] { nuevo.Sitio1, nuevo.Sitio2 }.Where(static s => s.Length > 0))
        {
            if (sitio.Length > MaxSitio)
                return $"Cada link puede tener hasta {MaxSitio} caracteres.";
            if (!SitioValido(sitio))
                return $"El link \"{sitio}\" no es válido. Ejemplo: https://www.instagram.com/tuempresa";
        }
        return null;
    }

    /// <summary>Tipo de imagen por su contenido (no por la extensión); null si no es JPG ni PNG.</summary>
    public static string? TipoFoto(byte[] contenido)
    {
        ReadOnlySpan<byte> bytes = contenido;
        if (bytes.StartsWith(new byte[] { 0xFF, 0xD8, 0xFF }))
            return "image/jpeg";
        return bytes.StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }) ? "image/png" : null;
    }

    /// <summary>
    /// Solo lo que cambió, con los nombres de campo de Meta: así no se pisa lo que otra persona haya
    /// modificado en Meta en otro dato mientras la ventana estaba abierta.
    /// </summary>
    public static Dictionary<string, object> Cambios(WhatsAppPerfilDto original, WhatsAppPerfilDto nuevo)
    {
        var cambios = new Dictionary<string, object>(StringComparer.Ordinal);
        if (original.Info != nuevo.Info) cambios["about"] = nuevo.Info;
        if (original.Descripcion != nuevo.Descripcion) cambios["description"] = nuevo.Descripcion;
        if (original.Direccion != nuevo.Direccion) cambios["address"] = nuevo.Direccion;
        if (original.Correo != nuevo.Correo) cambios["email"] = nuevo.Correo;
        if (original.Categoria != nuevo.Categoria) cambios["vertical"] = nuevo.Categoria;
        if (SinBarra(original.Sitio1) != SinBarra(nuevo.Sitio1) || SinBarra(original.Sitio2) != SinBarra(nuevo.Sitio2))
            cambios["websites"] = new[] { nuevo.Sitio1, nuevo.Sitio2 }.Where(static s => s.Length > 0).ToArray();
        return cambios;
    }

    public static string NombreCampo(string campoMeta) => campoMeta switch
    {
        "about" => "frase corta",
        "description" => "descripción",
        "address" => "dirección",
        "email" => "correo",
        "vertical" => "categoría",
        "websites" => "links",
        "profile_picture_handle" => "foto",
        _ => campoMeta
    };

    private static string Texto(string? valor) => (valor ?? string.Empty).Replace("\r\n", "\n").Trim();

    // "UNDEFINED" y "NOT_A_BIZ" son la forma de Meta de decir que no se eligió ninguna.
    private static string CategoriaElegida(string? valor)
        => Texto(valor).ToUpperInvariant() is var codigo && codigo is "UNDEFINED" or "NOT_A_BIZ" ? string.Empty : codigo;

    private static string Sitio(string? valor)
    {
        var texto = Texto(valor);
        return texto.Length == 0 || texto.Contains("://", StringComparison.Ordinal) ? texto : $"https://{texto}";
    }

    // Meta puede devolver "https://sitio.com/" donde se cargó "https://sitio.com": es el mismo link.
    private static string SinBarra(string valor) => valor.TrimEnd('/');

    private static bool SitioValido(string sitio)
        => Uri.TryCreate(sitio, UriKind.Absolute, out var uri)
           && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
           && uri.Host.Contains('.') && !sitio.Any(char.IsWhiteSpace);

    private static bool CorreoValido(string correo)
        => MailAddress.TryCreate(correo, out var direccion) && direccion.Address == correo && direccion.Host.Contains('.');
}
