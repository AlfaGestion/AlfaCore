namespace AlfaCore.Models;

/// <summary>
/// Datos de la empresa y logo/estilo de impresión, equivalente web de FrmAsistenteConfig.frm
/// (solapas "Datos empresa" y "Logo y Estilo" únicamente -- el selector de skin Azul/Negro/Luna/
/// Royale/iTunes del form original no se porta: es una preferencia local por PC guardada en un
/// .ini de escritorio, no un dato de servidor, y no aplica al tema fijo de AlfaDesign).
/// Todo vive en TA_CONFIGURACION (claves reales tomadas del form original, ver comentarios en
/// ConfiguracionGeneralService) salvo el logo en sí, que vive en TA_LOGOS.
/// </summary>
public sealed class ConfiguracionEmpresaDto
{
    public string Nombre { get; set; } = string.Empty;
    public string EmailWeb { get; set; } = string.Empty;
    public string SitioWeb { get; set; } = string.Empty;
    public string Calle { get; set; } = string.Empty;
    public string Numero { get; set; } = string.Empty;
    public string Piso { get; set; } = string.Empty;
    public string Departamento { get; set; } = string.Empty;
    public string CodigoPostal { get; set; } = string.Empty;
    public string Localidad { get; set; } = string.Empty;
    public string Provincia { get; set; } = string.Empty;
    public string Pais { get; set; } = string.Empty;
    public string Telefono { get; set; } = string.Empty;
    public string CondicionIva { get; set; } = string.Empty;
    public string Cuit { get; set; } = string.Empty;
    public string NroIngresosBrutos { get; set; } = string.Empty;
    public bool AgenteRetencionIibb { get; set; }
    public bool AgenteRetencionGanancias { get; set; }
    public DateTime? FechaInicioActividades { get; set; }
    public string PuntoVentaPrincipal { get; set; } = string.Empty;
    public string UnidadNegocio { get; set; } = string.Empty;
    public string CodigoFiscal { get; set; } = string.Empty;
    public string RegistroIgj { get; set; } = string.Empty;
    public string RegistroSagpya { get; set; } = string.Empty;
    public string Pagina { get; set; } = string.Empty;
}

public sealed class ConfiguracionCondIvaOptionDto
{
    public string Codigo { get; set; } = string.Empty;
    public string Descripcion { get; set; } = string.Empty;
}

public sealed class ConfiguracionLogoDto
{
    public bool TieneLogo { get; set; }
    public bool IncluirEnFacturas { get; set; }
    public bool IncluirEnPresupuestos { get; set; }
    public bool IncluirEnOtrosComprobantes { get; set; }
    public bool PosicionIzquierda { get; set; }
}

/// <summary>Correo saliente general de la empresa (TA_CONFIGURACION: EMAIL_SERVER/EMAIL_PORT/
/// EMAIL_CTA/EMAIL_PASS/EMAIL_SSL) -- una sola cuenta para toda la instalación. Un usuario puede
/// tener la suya propia en Usuarios → Email propio, que se usa en su lugar cuando está completa
/// (ver CotizacionesService.ResolveEffectiveMailConfigAsync).</summary>
public sealed class ConfiguracionEmailDto
{
    public string Server { get; set; } = string.Empty;
    public string Port { get; set; } = string.Empty;
    public string Cuenta { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public bool Ssl { get; set; }
}

/// <summary>Secciones habilitadas del Portal Cliente (Configuración General → Ventas → Portal del
/// Cliente, TA_CONFIGURACION claves PORTALCLIENTE_MUESTRA_*). Inicio y Mi cuenta son fijas -- no
/// están acá porque siempre se muestran. Todo en true por defecto: una instalación que nunca tocó
/// esta pantalla sigue viendo el Portal Cliente exactamente como antes de que existiera esta
/// configuración.</summary>
public sealed class ConfiguracionVentasPortalClienteDto
{
    public bool CuentaCorriente { get; set; } = true;
    public bool ListaPrecios { get; set; } = true;
    public bool Catalogos { get; set; } = true;
    public bool Carrito { get; set; } = true;
    public bool Pedidos { get; set; } = true;
    public string EmailNotificacionPedidos { get; set; } = string.Empty;
}

/// <summary>Catálogo de configuraciones ("Cfg") que usa el maestro de Artículos (Archivos > Maestros >
/// Artículos), acotado a las claves relevantes al MVP -- ver plan en
/// C:\Users\albert\.claude\plans\fluttering-drifting-moonbeam.md. El resto de las ~55 claves que usa
/// el maestro legacy completo (Ma_art.frm) queda documentado ahí para una eventual fase 2.
/// Todo vive en TA_CONFIGURACION, mismas claves reales que ya usa el sistema de escritorio.</summary>
public sealed class ConfiguracionArticulosDto
{
    public decimal TasaIvaDefault { get; set; }
    public string ClasePrecioVenta { get; set; } = "1";
    public bool PrecioIncluyeIva { get; set; }
    public bool Clase2ConIva { get; set; }
    public bool ModoRetail { get; set; }
    public string PlantillaCodigoBarraPesable { get; set; } = string.Empty;
    public bool CodigoBarraAutomatico { get; set; }
    public string RutaImagenes { get; set; } = string.Empty;
    /// <summary>UsaPerecederos (grupo STOCK): muestra Perecedero/días en el maestro y pide vencimiento en los ingresos de stock.</summary>
    public bool UsaPerecederos { get; set; }
}
