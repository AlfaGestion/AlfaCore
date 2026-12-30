namespace AlfaCore.Models;

// MVP del maestro de Artículos (Archivos > Maestros > Artículos). Alcance y decisiones de diseño en
// C:\Users\albert\.claude\plans\fluttering-drifting-moonbeam.md ("Módulo Archivos > Maestros >
// Artículos"). Mismo shape que CuentasComercialesModels.cs (patrón Clientes), reducido a los campos
// básicos confirmados contra V_MA_ARTICULOS/V_MA_PRECIOS de una base real: sin insumos/BOM, talles/
// colores, lotes/series ni imágenes -- eso queda para una fase 2 sobre el
// maestro legacy completo (Ma_art.frm).

public sealed class ArticuloFilters
{
    public string Texto { get; set; } = string.Empty;
    public string RubroCodigo { get; set; } = string.Empty;
    public string MarcaCodigo { get; set; } = string.Empty;
    /// <summary>Familia (V_TA_FAMILIAS); incluye sus subfamilias, que empiezan con el mismo código.</summary>
    public string FamiliaCodigo { get; set; } = string.Empty;
    /// <summary>Proveedor habitual del artículo (V_MA_ARTICULOS.CUENTAPROVEEDOR).</summary>
    public string ProveedorCodigo { get; set; } = string.Empty;
    public bool? Activo { get; set; } = true;
    public int PageNumber { get; set; } = 1;
    public int PageSize { get; set; } = 50;

    /// <summary>Clave de columna (ver ArticuloViewColumnKeys) por la que se ordena el listado al hacer
    /// clic en un encabezado -- vacío usa el orden por defecto (activos primero, por descripción).</summary>
    public string SortBy { get; set; } = string.Empty;
    public bool SortDescending { get; set; }
}

public sealed class ArticuloGridItemDto
{
    public string Codigo { get; set; } = string.Empty;
    public string CodigoBarra { get; set; } = string.Empty;
    public string Descripcion { get; set; } = string.Empty;
    public string RubroCodigo { get; set; } = string.Empty;
    public string RubroDescripcion { get; set; } = string.Empty;
    public string MarcaCodigo { get; set; } = string.Empty;
    public string MarcaDescripcion { get; set; } = string.Empty;
    public string UnidadCodigo { get; set; } = string.Empty;
    public string UnidadDescripcion { get; set; } = string.Empty;
    public decimal Costo { get; set; }
    public decimal Precio { get; set; }
    public int ClasePrecioVenta { get; set; } = ArticuloPrecioVista.ClasePredeterminada;
    public decimal Precio1 { get; set; }
    public decimal Precio2 { get; set; }
    public decimal Precio3 { get; set; }
    public decimal Precio4 { get; set; }
    public decimal Precio5 { get; set; }
    public decimal Precio6 { get; set; }
    public decimal Precio7 { get; set; }
    public decimal Precio8 { get; set; }
    public string CuentaProveedor { get; set; } = string.Empty;
    public string CuentaProveedorNombre { get; set; } = string.Empty;
    public string CodigoArtProveedor { get; set; } = string.Empty;
    public string PoliticaPrecios { get; set; } = string.Empty;
    public string? DestinoPreparacion { get; set; }
    public bool? IncluirEnCarritoWeb { get; set; }
    public bool? Perecedero { get; set; }
    public int? DiasVencimiento { get; set; }
    public decimal Utilidad { get; set; }
    public decimal TasaIva { get; set; }
    public bool Exento { get; set; }
    public bool Pesable { get; set; }
    public bool Activo { get; set; } = true;

    /// <summary>V_MA_ARTICULOS.ModificoImagen='S' -- misma bandera que ya usa CatalogoPublico.razor
    /// para invalidar el caché local de ArticuloImagenFtpService cuando la imagen cambió.</summary>
    public bool ImagenModificada { get; set; }

    public decimal PrecioDeClase(int clase) => clase switch
    {
        1 => Precio1, 2 => Precio2, 3 => Precio3, 4 => Precio4,
        5 => Precio5, 6 => Precio6, 7 => Precio7, 8 => Precio8,
        _ => 0m
    };

    public ArticuloPrecioVista PrecioParaMostrar => ArticuloPrecioVista.Elegir(ClasePrecioVenta, Precio, PrecioDeClase);
}

public readonly record struct ArticuloPrecioVista(int Clase, decimal Importe, bool EsAlternativo)
{
    public const int ClasePredeterminada = 1;
    public static IEnumerable<int> Clases => Enumerable.Range(1, 8);

    public static int LeerClaseVenta(string? valor)
        => int.TryParse(valor, out var clase) && clase is >= 1 and <= 8 ? clase : ClasePredeterminada;

    public static ArticuloPrecioVista Elegir(int claseVenta, decimal precioVenta, Func<int, decimal> precioDeClase)
    {
        if (precioVenta != 0)
            return new(claseVenta, precioVenta, false);

        foreach (var clase in Clases)
        {
            var precio = precioDeClase(clase);
            if (clase != claseVenta && precio > 0)
                return new(clase, precio, true);
        }

        return new(claseVenta, 0, false);
    }
}

public class ArticuloSaveRequest
{
    public bool? IncluirEnCarritoWeb { get; set; }
    public ArticuloEquivalenciasDto? Equivalencias { get; set; }
    /// <summary>Código de artículo (IDARTICULO) -- PK real de la tabla, nvarchar(25), inmutable una
    /// vez creado. Se alinea con AlfaCore.Common.CodigoPk.Format (numérico a la derecha, alfanumérico
    /// a la izquierda) al grabar, igual que el resto de los códigos-PK de texto del sistema.</summary>
    public string CodigoOriginal { get; set; } = string.Empty;
    public string Codigo { get; set; } = string.Empty;

    /// <summary>Código de barras -- campo independiente del código de artículo, siempre editable
    /// (no es la PK).</summary>
    public string CodigoBarra { get; set; } = string.Empty;
    public string Descripcion { get; set; } = string.Empty;
    public string RubroCodigo { get; set; } = string.Empty;
    public string RubroDescripcion { get; set; } = string.Empty;
    public string MarcaCodigo { get; set; } = string.Empty;
    public string MarcaDescripcion { get; set; } = string.Empty;
    public string UnidadCodigo { get; set; } = string.Empty;
    public string UnidadDescripcion { get; set; } = string.Empty;
    public string CuentaProveedor { get; set; } = string.Empty;
    public string CodigoArtProveedor { get; set; } = string.Empty;
    /// <summary>V_MA_ARTICULOS.IdFamilia. Vacío = sin familia; null = no se toca al grabar.</summary>
    public string? FamiliaCodigo { get; set; }
    /// <summary>Sector de producción propio (PROD_ARTICULO.Sector). Vacío = el de su familia o rubro; null = no se toca.</summary>
    public string? SectorProduccion { get; set; }
    public bool Pesable { get; set; }
    /// <summary>Perecedero (V_MA_ARTICULOS.Perecedero). Solo se graba con UsaPerecederos=SI.</summary>
    public bool Perecedero { get; set; }
    /// <summary>Días hasta el vencimiento desde el ingreso. Como Ma_art.frm (TxtDiasCaducidad) se guarda en V_MA_ARTICULOS.Largo.</summary>
    public int DiasVencimiento { get; set; }
    public decimal Costo { get; set; }
    public decimal Precio { get; set; }
    public decimal? PrecioOferta { get; set; }
    public DateTime? OfertaHasta { get; set; }
    public decimal Precio1 { get; set; }
    public decimal Precio2 { get; set; }
    public decimal Precio3 { get; set; }
    public decimal Precio4 { get; set; }
    public decimal Precio5 { get; set; }
    public decimal Precio6 { get; set; }
    public decimal Precio7 { get; set; }
    public decimal Precio8 { get; set; }
    public decimal Utilidad { get; set; }
    public decimal TasaIva { get; set; }
    public bool Exento { get; set; }

    /// <summary>Destino de preparación del salón (ver <see cref="ArticuloDestinoPreparacion"/>), guardado en
    /// V_MA_ARTICULOS.TalleDefault como el salón de Alfa Gestión. null = no se toca al grabar.</summary>
    public string? DestinoPreparacion { get; set; }

    /// <summary>Política de precios (V_TA_POLITICAPRECIOS.CODIGO); vacía = sin política. La aplica la base al grabar.</summary>
    public string PoliticaPrecios { get; set; } = string.Empty;

    /// <summary>Solapa "Fórmula": insumos y tareas de producción (null = la solapa no se abrió, no se toca).</summary>
    public ArticuloFormulaDto? Formula { get; set; }

    /// <summary>Solapa "Listas": listas de ventas del artículo (null = no se tocan las listas).</summary>
    public List<ArticuloListaPrecioDto>? Listas { get; set; }
    /// <summary>Alta: agregarlo a todas las listas de ventas con los precios del artículo (las que no vengan en <see cref="Listas"/>).</summary>
    public bool IncluirEnTodasLasListas { get; set; }
}

public sealed record ArticuloEquivalenciaDto
{
    public int Id { get; init; }
    public string Unidad { get; set; } = "";
    public string UnidadEquivalente { get; set; } = "";
    public double Coeficiente { get; set; } = 1;
}

public sealed class ArticuloEquivalenciasDto
{
    public IReadOnlyList<ArticuloEquivalenciaDto> Originales { get; init; } = [];
    public List<ArticuloEquivalenciaDto> Filas { get; init; } = [];
}

public sealed class ArticuloDetailDto : ArticuloSaveRequest
{
    public bool Activo { get; set; } = true;
    public DateTime? FechaAlta { get; set; }

    /// <summary>Razón social del proveedor (vt_proveedores.RAZON_SOCIAL) resuelta solo para mostrar en
    /// el combo de búsqueda del editor -- no se persiste, se recalcula siempre en el servidor.</summary>
    public string CuentaProveedorNombre { get; set; } = string.Empty;

    /// <summary>PideMedidas: Largo es la medida, no los días de vencimiento (Ma_art.frm oculta Perecedero). Solo lectura.</summary>
    public bool PideMedidas { get; set; }
    /// <summary>USALOTE: el trigger FMT_V_MA_ARTICULOS lo apaga si se marca Perecedero. Solo lectura.</summary>
    public bool UsaLote { get; set; }
    /// <summary>UsaTalle: TalleDefault es el talle real (indumentaria), no el destino de preparación. Solo lectura.</summary>
    public bool UsaTalle { get; set; }
    /// <summary>ActualizaCosto: el costo sale de la fórmula (el campo Costo queda de solo lectura). Solo lectura.</summary>
    public bool CostoPorFormula { get; set; }
}

/// <summary>
/// Destino de preparación del salón. Se guarda en V_MA_ARTICULOS.TalleDefault, igual que el salón VB6:
/// C = cocina, B = barra, R = barra 2, vacío = no se prepara (queda servido al enviar la comanda).
/// Si hay varias letras gana C, después B, después R (mismo orden que PuntoVentaSalonService y
/// ArticulosService.GetByIdAsync).
/// </summary>
public static class ArticuloDestinoPreparacion
{
    public const string Ninguno = "";
    public const string Cocina = "C";
    public const string Barra = "B";
    public const string Barra2 = "R";

    /// <summary>Valor de un combo para "sin destino" (los combos no aceptan clave vacía).</summary>
    public const string OpcionNinguno = "N";

    public static readonly IReadOnlyList<(string Codigo, string Descripcion)> Opciones =
    [
        (OpcionNinguno, "Ninguno (no pasa por cocina)"),
        (Cocina, "Cocina"),
        (Barra, "Barra"),
        (Barra2, "Barra 2")
    ];

    /// <summary>Valida lo elegido (acepta <see cref="OpcionNinguno"/>); null si no es un destino válido.</summary>
    public static string? Normalizar(string? valor)
    {
        var v = (valor ?? string.Empty).Trim().ToUpperInvariant();
        return v switch
        {
            "" or OpcionNinguno => Ninguno,
            Cocina or Barra or Barra2 => v,
            _ => null
        };
    }
}

public sealed class ArticuloLookupOptionDto
{
    public string Codigo { get; set; } = string.Empty;
    public string Descripcion { get; set; } = string.Empty;
}

public sealed class ArticuloLookupDataDto
{
    public bool UsaEquivalencias { get; set; }
    public bool UsaVisibilidadCarritoWeb { get; set; }
    public List<ArticuloLookupOptionDto> Rubros { get; set; } = [];
    public List<ArticuloLookupOptionDto> Marcas { get; set; } = [];
    public List<ArticuloLookupOptionDto> Unidades { get; set; } = [];

    /// <summary>
    /// Máximo de opciones que muestran los combos de rubro, marca y unidad
    /// (TA_CONFIGURACION: ARTICULOS_LOOKUP_MAX_RESULTADOS). Cada combo tiene scroll y búsqueda por texto.
    /// </summary>
    public int LookupMaxResultados { get; set; } = DefaultLookupMaxResultados;
    public const int DefaultLookupMaxResultados = 200;

    // Cfg relevante al cálculo Precio<->Costo<->Utilidad (ver CalcularUtlPrecio en FrmArtAlta.frm).
    public decimal TasaIvaDefault { get; set; }
    public bool PrecioIncluyeIva { get; set; }
    public bool ModoRetail { get; set; }
    public int ClasePrecioVenta { get; set; } = ArticuloPrecioVista.ClasePredeterminada;
    public List<string> NombresPrecios { get; set; } = [];
    /// <summary>Políticas de precios para el combo de la solapa Precios.</summary>
    public List<PoliticaPrecioDto> Politicas { get; set; } = [];
    /// <summary>Clase de oferta por fecha de las listas (CLASEPRECIOOFERTA; 0 = sin ofertas).</summary>
    public int ClasePrecioOferta { get; set; }
    /// <summary>OFERTAPORDESCUENTO=SI: los precios por cantidad de las listas (PRECIO9/10) son % de descuento.</summary>
    public bool OfertaPorDescuento { get; set; }
    /// <summary>UsaPerecederos=SI (grupo STOCK): se ven y se graban Perecedero y los días de vencimiento.</summary>
    public bool UsaPerecederos { get; set; }
    /// <summary>La base tiene V_MA_ARTICULOS.TalleDefault: se puede elegir el destino de preparación del salón.</summary>
    public bool UsaDestinoPreparacion { get; set; }
    /// <summary>La base tiene V_MA_INSUMOS: se ve la solapa Fórmula.</summary>
    public bool UsaFormula { get; set; }
    /// <summary>Cfg UsaTareasEnArticulos=SI: la fórmula tiene grilla de tareas (como Ma_art.frm).</summary>
    public bool UsaTareas { get; set; }
    public List<ArticuloTareaOptionDto> Tareas { get; set; } = [];
    /// <summary>V_TA_FAMILIAS; vacía si la base no tiene familias.</summary>
    public List<ArticuloLookupOptionDto> Familias { get; set; } = [];
    /// <summary>La base tiene producción (PROD_ARTICULO): se elige el sector en la ficha.</summary>
    public bool UsaSectorProduccion { get; set; }
    public List<string> Sectores { get; set; } = [];
    /// <summary>Sector por defecto de cada rubro (PROD_RUBRO_SECTOR).</summary>
    public Dictionary<string, string> SectorPorRubro { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class ArticuloViewSettingsDto
{
    public string AgruparPor { get; set; } = ArticuloViewGroupKeys.None;
    public string Vista { get; set; } = ArticuloViewModeKeys.Listado;
    public List<ArticuloViewColumnDto> Columnas { get; set; } = [];
}

/// <summary>Acciones por lote del listado de articulos.</summary>
public static class ArticuloLoteAcciones
{
    public const string Aumento = "aumento";
    public const string Rubro = "rubro";
    public const string Marca = "marca";
    public const string Familia = "familia";
    public const string Utilidad = "utilidad";
    public const string DestinoPreparacion = "destino";
    /// <summary>Costo y/o precio de venta puntual por artículo (ver ArticuloLoteRequest.Valores), p. ej. desde una planilla.</summary>
    public const string Valores = "valores";
    /// <summary>Volver costo, utilidad y precios a los de una foto anterior (ver ArticuloLoteRequest.Anteriores): deshacer un cambio.</summary>
    public const string Restaurar = "restaurar";
}

/// <summary>Sobre que se aplica el aumento por porcentaje.</summary>
public static class ArticuloLoteAumentoDestino
{
    public const string CostoYPrecios = "ambos";
    public const string Precios = "precios";
    public const string Costo = "costo";
}

public sealed class ArticuloLoteRequest
{
    public List<string> Codigos { get; set; } = [];
    public string Accion { get; set; } = string.Empty;
    /// <summary>Aumento: porcentaje (negativo para bajar).</summary>
    public decimal Porcentaje { get; set; }
    /// <summary>Aumento: ver ArticuloLoteAumentoDestino.</summary>
    public string AplicarA { get; set; } = ArticuloLoteAumentoDestino.CostoYPrecios;
    /// <summary>Aumento/utilidad: redondear los precios a este paso (0 = sin redondeo, 2 decimales).</summary>
    public decimal Redondeo { get; set; }
    /// <summary>Rubro, marca o familia a asignar; en destino de preparación, C/B/R o N (ninguno).</summary>
    public string Codigo { get; set; } = string.Empty;
    /// <summary>Utilidad % a asignar.</summary>
    public decimal Utilidad { get; set; }
    /// <summary>Acción Valores: el costo y/o el precio de venta nuevo de cada artículo (null = no se toca).</summary>
    public List<ArticuloLoteValor> Valores { get; set; } = [];
    /// <summary>Acción Restaurar: los valores a los que vuelve cada artículo.</summary>
    public List<ArticuloPreciosFoto>? Anteriores { get; set; }
}

/// <summary>Costo, utilidad y precios de un artículo en un momento (2026-12-30, para deshacer un cambio de precios).</summary>
public sealed record ArticuloPreciosFoto
{
    public string Codigo { get; set; } = string.Empty;
    public decimal Costo { get; set; }
    public decimal Utilidad { get; set; }
    public decimal P1 { get; set; }
    public decimal P2 { get; set; }
    public decimal P3 { get; set; }
    public decimal P4 { get; set; }
    public decimal P5 { get; set; }
    public decimal P6 { get; set; }
    public decimal P7 { get; set; }
    public decimal P8 { get; set; }
}

/// <summary>Resultado de deshacer un alta de artículos: cuántos se sacaron y cuáles quedan porque ya se usaron.</summary>
public sealed class ArticuloDeshacerResultado
{
    public int Eliminados { get; set; }
    public List<string> EnUso { get; } = [];
}

public sealed class ArticuloLoteValor
{
    public string Codigo { get; set; } = string.Empty;
    public decimal? Costo { get; set; }
    public decimal? Precio { get; set; }
}

public sealed class ArticuloLoteResultado
{
    public int Actualizados { get; set; }
    /// <summary>Productos recalculados en cascada por usar como insumo a los artículos tocados (fórmulas).</summary>
    public int ProductosRecalculados { get; set; }
    /// <summary>Los precios nuevos quedaron en el borrador de precios (PreciosArticulosPorBorrador=SI).</summary>
    public bool PreciosAlBorrador { get; set; }
    /// <summary>Artículos del lote con precios nuevos pendientes en el borrador.</summary>
    public int ArticulosAlBorrador { get; set; }
    /// <summary>Articulos que no se pudieron cambiar del todo (ej. utilidad sin costo), con el motivo.</summary>
    public List<string> Observaciones { get; set; } = [];
}

public static class ArticuloViewModeKeys
{
    public const string Listado = "listado";
    public const string Kanban = "kanban";
}

public static class ArticuloViewGroupKeys
{
    public const string None = "none";
    public const string Rubro = "rubro";
}

public sealed class ArticuloViewColumnDto
{
    public string Key { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public bool Visible { get; set; }
    public int Order { get; set; }
}

public static class ArticuloViewColumnKeys
{
    public const string Codigo = "codigo";
    public const string CodigoBarra = "codigo-barra";
    public const string Descripcion = "descripcion";
    public const string Rubro = "rubro";
    public const string Marca = "marca";
    public const string Unidad = "unidad";
    public const string Costo = "costo";
    public const string Precio = "precio";
    public const string TasaIva = "tasa-iva";
    public const string Proveedor = "proveedor";
    public const string CodigoArtProveedor = "codigo-art-proveedor";
    public const string Pesable = "pesable";
    public const string CarritoWeb = "carrito-web";
    public const string DestinoPreparacion = "destino-preparacion";
    public const string Perecedero = "perecedero";
    public const string DiasVencimiento = "dias-vencimiento";
    public const string Utilidad = "utilidad";
    public const string Politica = "politica";
    public const string Exento = "exento";
    public const string Estado = "estado";
    public const string Imagen = "imagen";

    public static string PrecioClase(int clase) => $"precio-{clase}";

    public static int LeerClase(string key)
        => key.Length == 8 && key.StartsWith("precio-", StringComparison.Ordinal) && key[^1] is >= '1' and <= '8'
            ? key[^1] - '0'
            : 0;

    public static ArticuloViewSettingsDto CrearConfiguracionInicial()
    {
        (string Key, string Label, bool Visible)[] columnas =
        [
            (Codigo, "Código", true), (CodigoBarra, "Cód. barras", false), (Descripcion, "Descripción", true),
            (Rubro, "Rubro", true), (Marca, "Marca", false), (Unidad, "Unidad", false),
            (Costo, "Costo", true), (Precio, "Precio de referencia", true), (TasaIva, "IVA %", false),
            (Proveedor, "Proveedor", false), (CodigoArtProveedor, "Artículo del proveedor", false),
            (Pesable, "Pesable", false), (CarritoWeb, "Incluir en el carrito web", false),
            (DestinoPreparacion, "Destino de preparación", false), (Perecedero, "Perecedero", false),
            (DiasVencimiento, "Días de vencimiento", false), (Utilidad, "Utilidad guardada %", false),
            (Politica, "Política de precios", false), (Exento, "Exento de IVA", false),
            (Estado, "Estado", false), (Imagen, "Imagen", false)
        ];

        return new ArticuloViewSettingsDto
        {
            Columnas = columnas.Concat(ArticuloPrecioVista.Clases.Select(c => (Key: PrecioClase(c), Label: $"Precio {c}", Visible: false)))
                .Select((c, i) => new ArticuloViewColumnDto { Key = c.Key, Label = c.Label, Visible = c.Visible, Order = i })
                .ToList()
        };
    }
}
