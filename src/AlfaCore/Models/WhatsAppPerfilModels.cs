namespace AlfaCore.Models;

/// <summary>
/// Perfil de empresa que ven los clientes en WhatsApp (foto, descripción, dirección, links...).
/// Vive en Meta: AlfaCore no guarda copia, siempre se lee y se escribe allá.
/// </summary>
public sealed record WhatsAppPerfilDto
{
    public string Info { get; init; } = string.Empty;
    public string Descripcion { get; init; } = string.Empty;
    public string Direccion { get; init; } = string.Empty;
    public string Correo { get; init; } = string.Empty;
    /// <summary>Código de rubro de Meta (vertical). Ver <see cref="WhatsAppPerfilReglas.Categorias"/>.</summary>
    public string Categoria { get; init; } = string.Empty;
    public string Sitio1 { get; init; } = string.Empty;
    public string Sitio2 { get; init; } = string.Empty;
    /// <summary>Dirección temporal de Meta con la foto actual (vence; no guardarla).</summary>
    public string FotoUrl { get; init; } = string.Empty;
}

/// <summary>Datos del número en Meta que acompañan al perfil y no se editan desde AlfaCore.</summary>
public sealed record WhatsAppPerfilNumeroDto(string Telefono, string NombreVisible, string EstadoNombre, bool UsaAppDelCelular);

public sealed record WhatsAppPerfilVistaDto(WhatsAppPerfilNumeroDto Numero, WhatsAppPerfilDto? Perfil)
{
    /// <summary>
    /// En los números que también se usan desde la app WhatsApp Business (coexistence) Meta no admite
    /// administrar el perfil por la API: se cambia desde el celular.
    /// </summary>
    public bool SePuedeEditar => Perfil is not null && !Numero.UsaAppDelCelular;
}

public sealed record WhatsAppPerfilFoto(byte[] Contenido, string NombreArchivo);

/// <summary>
/// Resultado de guardar: el perfil releído de Meta (null si se guardó pero no se pudo releer) y los datos
/// que todavía no figuran cambiados.
/// </summary>
public sealed record WhatsAppPerfilGuardadoDto(WhatsAppPerfilVistaDto? Vista, IReadOnlyList<string> SinReflejar);
