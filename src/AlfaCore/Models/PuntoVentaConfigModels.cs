namespace AlfaCore.Models;

public static class PuntoVentaModoKeys
{
    public const string Mostrador = "MOSTRADOR";
    public const string MostradorProduccion = "MOSTRADOR_PRODUCCION";
    public const string Salon = "SALON";
    public const string Delivery = "DELIVERY";

    public static readonly string[] All = [Mostrador, MostradorProduccion, Salon, Delivery];
}

public static class PuntoVentaIngresoRapidoModoKeys
{
    public const string Deshabilitado = "DESHABILITADO";
    public const string Compacto = "COMPACTO";
    public const string Completo = "COMPLETO";
}

public static class PuntoVentaReciboAnticipoModalidadKeys
{
    public const string NoImprimir = "NO";
    public const string Preguntar = "PREGUNTAR";
    public const string Automatico = "AUTOMATICO";
}

public static class PuntoVentaReciboAnticipoFormatoKeys
{
    public const string Ticket80 = "TICKET80";
    public const string A4 = "A4";
}

public sealed class PuntoVentaCatalogoOpcionDto
{
    public string Valor { get; init; } = string.Empty;
    public string Descripcion { get; init; } = string.Empty;
}

public sealed class PuntoVentaCatalogosDto
{
    public IReadOnlyList<PuntoVentaCatalogoOpcionDto> Sucursales { get; init; } = [];
    public IReadOnlyList<PuntoVentaCatalogoOpcionDto> Cajas { get; init; } = [];
    public IReadOnlyList<PuntoVentaCatalogoOpcionDto> UnidadesNegocio { get; init; } = [];
    public IReadOnlyList<PuntoVentaCatalogoOpcionDto> ListasPrecios { get; init; } = [];
    public IReadOnlyList<PuntoVentaCatalogoOpcionDto> Rubros { get; init; } = [];
}

public sealed class PuntoVentaTopArticuloDto
{
    public int Posicion { get; set; }
    public string IdArticulo { get; set; } = string.Empty;
    public string Descripcion { get; set; } = string.Empty;
    public string IdRubro { get; set; } = string.Empty;
    public string Rubro { get; set; } = string.Empty;
    /// <summary>En cuántos comprobantes se vendió en los últimos 12 meses.</summary>
    public int Frecuencia { get; set; }
    public decimal CantidadVendida { get; set; }
    public decimal TotalVendido { get; set; }
}

/// <summary>Artículo vendible con sus ventas de los últimos 12 meses (para elegir los destacados del catálogo).</summary>
public sealed class PuntoVentaArticuloVendibleDto
{
    public string IdArticulo { get; set; } = string.Empty;
    public string Descripcion { get; set; } = string.Empty;
    public string IdFamilia { get; set; } = string.Empty;
    public string Familia { get; set; } = string.Empty;
    public string IdRubro { get; set; } = string.Empty;
    public string Rubro { get; set; } = string.Empty;
    public int Frecuencia { get; set; }
    public decimal CantidadVendida { get; set; }
    public decimal TotalVendido { get; set; }
}

public sealed class PuntoVentaEntidadDto
{
    public int Id { get; set; }
    public string Codigo { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;
    public string Modo { get; set; } = PuntoVentaModoKeys.Mostrador;
    public string Unegocio { get; set; } = string.Empty;
    public string IdCaja { get; set; } = string.Empty;
    public string Sucursal { get; set; } = string.Empty;
    /// <summary>Lista de precios del punto de venta. Vacia = la del cliente / configuracion general.</summary>
    public string IdLista { get; set; } = string.Empty;
    /// <summary>Clase de precio 1..8. Null = la de la configuracion general.</summary>
    public int? ClasePrecio { get; set; }
    public bool CargaRapidaGrafica { get; set; }
    public string ModoIngresoRapido { get; set; } = PuntoVentaIngresoRapidoModoKeys.Deshabilitado;
    /// <summary>Muestra la etiqueta "Oferta $..." sobre los artículos en oferta (POS_PUNTOVENTA.MOSTRAR_BADGE_OFERTA).</summary>
    public bool MostrarBadgeOferta { get; set; } = true;
    /// <summary>Oculta el input de código/código de barras del facturador.</summary>
    public bool OcultarCodigoBarra { get; set; }
    /// <summary>Ingreso rápido en una columna al costado del ticket (POS_PUNTOVENTA.TECLADO_AL_COSTADO).</summary>
    public bool TecladoAlCostado { get; set; }
    /// <summary>Renglones del ticket en dos líneas (POS_PUNTOVENTA.TICKET_COMPACTO).</summary>
    public bool TicketCompacto { get; set; }
    /// <summary>Remitos pendientes: traer solo los de hoy (POS_PUNTOVENTA.REMITOS_SOLO_DIA).</summary>
    public bool RemitosSoloDelDia { get; set; }
    public decimal ImporteRapido1 { get; set; } = 1000m;
    public decimal ImporteRapido2 { get; set; } = 2000m;
    public decimal ImporteRapido3 { get; set; } = 5000m;
    public decimal ImporteRapido4 { get; set; } = 10000m;
    public decimal ImporteRapido5 { get; set; } = 20000m;
    public decimal ImporteRapido6 { get; set; } = 50000m;
    public decimal CantidadRapida1 { get; set; } = 0.25m;
    public decimal CantidadRapida2 { get; set; } = 0.5m;
    public decimal CantidadRapida3 { get; set; } = 1m;
    public decimal CantidadRapida4 { get; set; } = 6m;
    public decimal CantidadRapida5 { get; set; } = 12m;
    public decimal CantidadRapida6 { get; set; } = 0m;
    public string ModalidadReciboAnticipo { get; set; } = PuntoVentaReciboAnticipoModalidadKeys.NoImprimir;
    public string FormatoReciboAnticipo { get; set; } = PuntoVentaReciboAnticipoFormatoKeys.Ticket80;
    public bool ReciboAnticipoMuestraEmpresa { get; set; } = true;
    public bool ReciboAnticipoMuestraPedido { get; set; } = true;
    public bool ReciboAnticipoMuestraCliente { get; set; } = true;
    public bool ReciboAnticipoMuestraImportes { get; set; } = true;
    public bool ReciboAnticipoMuestraMediosPago { get; set; } = true;
    public bool ReciboAnticipoMuestraEntrega { get; set; } = true;
    public bool ReciboAnticipoMuestraUsuario { get; set; } = true;
    /// <summary>Rubros que vende el punto de venta. Vacio = todos.</summary>
    public List<string> Rubros { get; set; } = [];
    public bool Activo { get; set; } = true;
    public string Usuario { get; set; } = string.Empty;
    public DateTime? FechaHoraAlta { get; set; }
    public DateTime? FechaHoraModificacion { get; set; }
}

public sealed class PuntoVentaEntidadSaveRequest
{
    public int? Id { get; set; }
    public string Codigo { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;
    public string Modo { get; set; } = PuntoVentaModoKeys.Mostrador;
    public string Unegocio { get; set; } = string.Empty;
    public string IdCaja { get; set; } = string.Empty;
    public string Sucursal { get; set; } = string.Empty;
    public string IdLista { get; set; } = string.Empty;
    public int? ClasePrecio { get; set; }
    public bool CargaRapidaGrafica { get; set; }
    public string ModoIngresoRapido { get; set; } = PuntoVentaIngresoRapidoModoKeys.Deshabilitado;
    /// <summary>Muestra la etiqueta "Oferta $..." sobre los artículos en oferta (POS_PUNTOVENTA.MOSTRAR_BADGE_OFERTA).</summary>
    public bool MostrarBadgeOferta { get; set; } = true;
    /// <summary>Oculta el input de código/código de barras del facturador.</summary>
    public bool OcultarCodigoBarra { get; set; }
    /// <summary>Ingreso rápido en una columna al costado del ticket (POS_PUNTOVENTA.TECLADO_AL_COSTADO).</summary>
    public bool TecladoAlCostado { get; set; }
    /// <summary>Renglones del ticket en dos líneas (POS_PUNTOVENTA.TICKET_COMPACTO).</summary>
    public bool TicketCompacto { get; set; }
    /// <summary>Remitos pendientes: traer solo los de hoy (POS_PUNTOVENTA.REMITOS_SOLO_DIA).</summary>
    public bool RemitosSoloDelDia { get; set; }
    public decimal ImporteRapido1 { get; set; } = 1000m;
    public decimal ImporteRapido2 { get; set; } = 2000m;
    public decimal ImporteRapido3 { get; set; } = 5000m;
    public decimal ImporteRapido4 { get; set; } = 10000m;
    public decimal ImporteRapido5 { get; set; } = 20000m;
    public decimal ImporteRapido6 { get; set; } = 50000m;
    public decimal CantidadRapida1 { get; set; } = 0.25m;
    public decimal CantidadRapida2 { get; set; } = 0.5m;
    public decimal CantidadRapida3 { get; set; } = 1m;
    public decimal CantidadRapida4 { get; set; } = 6m;
    public decimal CantidadRapida5 { get; set; } = 12m;
    public decimal CantidadRapida6 { get; set; } = 0m;
    public string ModalidadReciboAnticipo { get; set; } = PuntoVentaReciboAnticipoModalidadKeys.NoImprimir;
    public string FormatoReciboAnticipo { get; set; } = PuntoVentaReciboAnticipoFormatoKeys.Ticket80;
    public bool ReciboAnticipoMuestraEmpresa { get; set; } = true;
    public bool ReciboAnticipoMuestraPedido { get; set; } = true;
    public bool ReciboAnticipoMuestraCliente { get; set; } = true;
    public bool ReciboAnticipoMuestraImportes { get; set; } = true;
    public bool ReciboAnticipoMuestraMediosPago { get; set; } = true;
    public bool ReciboAnticipoMuestraEntrega { get; set; } = true;
    public bool ReciboAnticipoMuestraUsuario { get; set; } = true;
    public List<string> Rubros { get; set; } = [];
    public bool Activo { get; set; } = true;
    public string? UsuarioAccion { get; set; }
}

public sealed class PuntoVentaSectorDto
{
    public int Id { get; set; }
    public string Codigo { get; set; } = string.Empty;
    public int IdPuntoVenta { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public string Icono { get; set; } = string.Empty;
    public string Imagen { get; set; } = string.Empty;
    public int Orden { get; set; }
    public bool Activo { get; set; } = true;
}

public sealed class PuntoVentaSectorSaveRequest
{
    public int? Id { get; set; }
    public string Codigo { get; set; } = string.Empty;
    public int IdPuntoVenta { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public string Icono { get; set; } = string.Empty;
    public string Imagen { get; set; } = string.Empty;
    public int Orden { get; set; }
    public bool Activo { get; set; } = true;
    public string? UsuarioAccion { get; set; }
}

public sealed class PuntoVentaMesaDto
{
    public int Id { get; set; }
    public string Codigo { get; set; } = string.Empty;
    public int IdSector { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public int? Capacidad { get; set; }
    public double? PosX { get; set; }
    public double? PosY { get; set; }
    public double? Width { get; set; }
    public double? Height { get; set; }
    public string Formato { get; set; } = PuntoVentaMesaFormatoKeys.Cuadrada;
    public string Icono { get; set; } = string.Empty;
    public string Imagen { get; set; } = string.Empty;
    public bool Activo { get; set; } = true;
}

public sealed class PuntoVentaMesaSaveRequest
{
    public int? Id { get; set; }
    public string Codigo { get; set; } = string.Empty;
    public int IdSector { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public int? Capacidad { get; set; }
    public double? PosX { get; set; }
    public double? PosY { get; set; }
    public double? Width { get; set; }
    public double? Height { get; set; }
    public string Formato { get; set; } = PuntoVentaMesaFormatoKeys.Cuadrada;
    public string Icono { get; set; } = string.Empty;
    public string Imagen { get; set; } = string.Empty;
    public bool Activo { get; set; } = true;
    public string? UsuarioAccion { get; set; }
}

public static class PuntoVentaMesaFormatoKeys
{
    public const string Cuadrada = "CUADRADA";
    public const string Circular = "CIRCULAR";
    public const string Triangular = "TRIANGULAR";

    public static string Normalizar(string? formato) => formato?.Trim().ToUpperInvariant() switch
    {
        Circular => Circular,
        Triangular => Triangular,
        _ => Cuadrada
    };
}

/// <summary>Qué hizo «Cantidad de mesas» en un sector.</summary>
public sealed class PuntoVentaAjusteMesasResultado
{
    public int Agregadas { get; set; }
    public int Reactivadas { get; set; }
    public int Borradas { get; set; }
    public int Desactivadas { get; set; }
}
