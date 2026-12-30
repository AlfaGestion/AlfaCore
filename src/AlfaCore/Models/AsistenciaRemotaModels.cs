namespace AlfaCore.Models;

/// <summary>Programas de conexión que guarda la Mesa de Ayuda VB6 para cada equipo (mismo orden que sus opciones).</summary>
public static class AsistenciaRemotaProgramas
{
    public const string TeamViewer = "TEAMVIEWER";
    public const string AnyDesk = "ANYDESK";
    public const string RustDesk = "RUSTDESK";
    public const string EscritorioRemoto = "RDP";

    /// <summary>Credencial adicional (usuario de Windows, SQL, router...). Solo vive cifrada en AlfaCore.</summary>
    public const string Otra = "OTRA";

    public static readonly string[] ConClave = [AnyDesk, TeamViewer, RustDesk];

    public static string Nombre(string programa) => programa switch
    {
        TeamViewer => "TeamViewer",
        AnyDesk => "AnyDesk",
        RustDesk => "RustDesk",
        EscritorioRemoto => "Escritorio remoto",
        _ => "Otra"
    };

    public static bool EsValido(string? programa)
        => programa is TeamViewer or AnyDesk or RustDesk or EscritorioRemoto or Otra;
}

public static class AsistenciaRemotaAcciones
{
    public const string Conectar = "CONECTAR";
    public const string VerClave = "VER_CLAVE";
    public const string CopiarClave = "COPIAR_CLAVE";
    public const string Grabar = "GRABAR";
    public const string Cifrar = "CIFRAR";
    public const string MarcarPrincipal = "MARCAR_PRINCIPAL";
    /// <summary>La herramienta de soporte (tickets.py conexion) pidió la clave de la base para conectarse.</summary>
    public const string ClaveSoporte = "CLAVE_SOPORTE";
}

public sealed class AsistenciaRemotaClienteResumenDto
{
    public string Codigo { get; set; } = string.Empty;
    public string RazonSocial { get; set; } = string.Empty;
    public string Contacto { get; set; } = string.Empty;
    public int Equipos { get; set; }
}

public sealed class AsistenciaRemotaClienteDto
{
    public string Codigo { get; set; } = string.Empty;
    public string RazonSocial { get; set; } = string.Empty;
    public string Contacto { get; set; } = string.Empty;
    public string Telefono { get; set; } = string.Empty;
    public string Celular { get; set; } = string.Empty;
    public string Mail { get; set; } = string.Empty;
    public string RutaDocumentos { get; set; } = string.Empty;
    public List<AsistenciaRemotaEquipoDto> Equipos { get; set; } = [];
}

/// <summary>Un equipo del cliente. Nunca trae claves: solo si hay una cargada (se piden aparte y queda registrado).</summary>
public sealed class AsistenciaRemotaEquipoDto
{
    public string Nombre { get; set; } = string.Empty;
    public bool EsServidorPrincipal { get; set; }
    public string NombreServidor { get; set; } = string.Empty;
    public string TeamViewerId { get; set; } = string.Empty;
    public string AnyDeskId { get; set; } = string.Empty;
    public string RustDeskId { get; set; } = string.Empty;
    public string EscritorioRemoto { get; set; } = string.Empty;
    public bool TieneClaveTeamViewer { get; set; }
    public bool TieneClaveAnyDesk { get; set; }
    public bool TieneClaveRustDesk { get; set; }

    /// <summary>Programas cuya clave ya está en el almacén cifrado.</summary>
    public List<string> ClavesCifradas { get; set; } = [];
    public string Notas { get; set; } = string.Empty;
    public bool NotasConFormato { get; set; }
    public List<AsistenciaRemotaCredencialDto> Credenciales { get; set; } = [];

    public string Id(string programa) => programa switch
    {
        AsistenciaRemotaProgramas.TeamViewer => TeamViewerId,
        AsistenciaRemotaProgramas.AnyDesk => AnyDeskId,
        AsistenciaRemotaProgramas.RustDesk => RustDeskId,
        AsistenciaRemotaProgramas.EscritorioRemoto => EscritorioRemoto,
        _ => string.Empty
    };

    public bool TieneClave(string programa) => programa switch
    {
        AsistenciaRemotaProgramas.TeamViewer => TieneClaveTeamViewer,
        AsistenciaRemotaProgramas.AnyDesk => TieneClaveAnyDesk,
        AsistenciaRemotaProgramas.RustDesk => TieneClaveRustDesk,
        _ => false
    };
}

public sealed class AsistenciaRemotaCredencialDto
{
    public int IdCredencial { get; set; }
    public string Descripcion { get; set; } = string.Empty;
    public string Usuario { get; set; } = string.Empty;
    public bool TieneClave { get; set; }
}

public sealed class AsistenciaRemotaHistorialDto
{
    public DateTime? Fecha { get; set; }
    public string IdComprobante { get; set; } = string.Empty;
    public string Detalle { get; set; } = string.Empty;
    public string Asunto { get; set; } = string.Empty;
    public string Tecnico { get; set; } = string.Empty;
    public string Estado { get; set; } = string.Empty;
}

public sealed class AsistenciaRemotaRegistroDto
{
    public DateTime FechaHora { get; set; }
    public string Usuario { get; set; } = string.Empty;
    public string Accion { get; set; } = string.Empty;
    public string Programa { get; set; } = string.Empty;
    public string Detalle { get; set; } = string.Empty;
}

/// <summary>
/// Alta o modificación de un equipo. En las claves: <c>null</c> = no cambia, vacío = se borra, texto = clave nueva.
/// </summary>
public sealed class AsistenciaRemotaEquipoEdicion
{
    /// <summary>Nombre con el que se leyó (vacío = equipo nuevo).</summary>
    public string NombreOriginal { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;
    public bool EsServidorPrincipal { get; set; }
    public string NombreServidor { get; set; } = string.Empty;
    public string TeamViewerId { get; set; } = string.Empty;
    public string AnyDeskId { get; set; } = string.Empty;
    public string RustDeskId { get; set; } = string.Empty;
    public string EscritorioRemoto { get; set; } = string.Empty;
    public string? ClaveTeamViewer { get; set; }
    public string? ClaveAnyDesk { get; set; }
    public string? ClaveRustDesk { get; set; }
    public string Notas { get; set; } = string.Empty;

    /// <summary>true si el usuario tocó las notas (si no, se conserva el RTF original con su formato).</summary>
    public bool NotasModificadas { get; set; }
}

public sealed class AsistenciaRemotaCredencialEdicion
{
    public int IdCredencial { get; set; }
    public string Descripcion { get; set; } = string.Empty;
    public string Usuario { get; set; } = string.Empty;

    /// <summary><c>null</c> = no cambia.</summary>
    public string? Clave { get; set; }
}

public sealed class AsistenciaRemotaCifradoResultado
{
    public int Clientes { get; set; }
    public int ClavesCifradas { get; set; }
    public int YaCifradas { get; set; }
    public bool QuitadasDelFormatoViejo { get; set; }
}

/// <summary>
/// Una base SQL del cliente según ALFA_CENTRAL.dbo.bases (la misma con la que AlfaCore entra a esa base). Nunca trae
/// la clave: solo cómo es (igual al nombre de la base, igual al usuario u otra); se pide aparte y queda registrado.
/// </summary>
public sealed class AsistenciaRemotaBaseDto
{
    public int IdBase { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public string Servidor { get; set; } = string.Empty;
    public string BaseDatos { get; set; } = string.Empty;
    public string Usuario { get; set; } = string.Empty;
    public bool TieneClave { get; set; }
    public bool ClaveIgualBase { get; set; }
    public bool ClaveIgualUsuario { get; set; }
    /// <summary>IP del servidor (sin instancia ni puerto) si es una IP; vacío si es un nombre de equipo.</summary>
    public string Ip { get; set; } = string.Empty;
    public bool EsWireGuard { get; set; }
    public bool Principal { get; set; }
    /// <summary>true = alguien la marcó como principal; false = se eligió sola.</summary>
    public bool PrincipalMarcada { get; set; }
    public AsistenciaRemotaTunelDto? Tunel { get; set; }

    /// <summary>Texto corto de cómo es la clave, para mostrar sin revelarla.</summary>
    public string ClaveDescripcion => !TieneClave ? "sin clave cargada"
        : ClaveIgualBase ? "igual al nombre de la base"
        : ClaveIgualUsuario ? "igual al usuario"
        : "otra clave";
}

/// <summary>Estado del túnel de WireGuard de la IP (ALFA_CENTRAL.dbo.WG_CLIENTES_ESTADO).</summary>
public sealed class AsistenciaRemotaTunelDto
{
    public string Nombre { get; set; } = string.Empty;
    public bool Activo { get; set; }
    public DateTime? UltimoContacto { get; set; }
}
