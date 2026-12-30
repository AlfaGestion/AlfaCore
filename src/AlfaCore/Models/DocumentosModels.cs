using AlfaCore.Services;

namespace AlfaCore.Models;

public static class TiposDocumentoCore
{
    public const string Cotizacion = "COTIZACION";
    public const string NotaPedido = "NOTA_PEDIDO";
    public const string RemitoR = "REMITO_R";
    public const string RemitoX = "REMITO_X";
    public const string CobranzaA = "COBRANZA_A";
    public const string CobranzaB = "COBRANZA_B";
    public const string CobranzaC = "COBRANZA_C";
    public const string CobranzaX = "COBRANZA_CB_X";
    // Se conserva la clave histórica de proformas para mantener sus plantillas guardadas.
    public const string CobranzaProforma = "COBRANZA_X";
    public const string CobranzaContado = "COBRANZA_CONTADO";
    /// <summary>Orden de pago a proveedores (OPG) y su variante proforma (PGFP): documentos de Compras con diseño propio.</summary>
    public const string OrdenPago = "ORDEN_PAGO";
    public const string PagoProforma = "PAGO_PROFORMA";
    /// <summary>Informe de trabajo al cliente de un ticket de soporte (TICK_INFORMES): texto del editor con la hoja membretada de la plantilla.</summary>
    public const string InformeTrabajo = "INFORME_TRABAJO";
    public const string ComandaSector = "COMANDA_SECTOR";
    public const string PedidoInternoSector = "PEDIDO_INTERNO_SECTOR";
    public const string ReunionBultosSector = "REUNION_BULTOS_SECTOR";
    public const string NotaDebitoA = "NOTA_DEBITO_A";
    public const string NotaDebitoB = "NOTA_DEBITO_B";
    public const string NotaDebitoC = "NOTA_DEBITO_C";
    public const string NotaCreditoA = "NOTA_CREDITO_A";
    public const string NotaCreditoB = "NOTA_CREDITO_B";
    public const string NotaCreditoC = "NOTA_CREDITO_C";
    public const string FacturaA = "FACTURA_A";
    public const string FacturaB = "FACTURA_B";
    public const string FacturaC = "FACTURA_C";
    public const string CreditoA = "CREDITO_A";
    public const string CreditoB = "CREDITO_B";
    public const string CreditoC = "CREDITO_C";
    public const string DebitoA = "DEBITO_A";
    public const string DebitoB = "DEBITO_B";
    public const string DebitoC = "DEBITO_C";

    public static readonly IReadOnlyList<TipoFiscalDocumento> Fiscales =
    [
        new(FacturaA, "Factura", "A", 1), new(FacturaB, "Factura", "B", 6), new(FacturaC, "Factura", "C", 11),
        new(CreditoA, "Nota de crédito", "A", 3), new(CreditoB, "Nota de crédito", "B", 8), new(CreditoC, "Nota de crédito", "C", 13),
        new(DebitoA, "Nota de débito", "A", 2), new(DebitoB, "Nota de débito", "B", 7), new(DebitoC, "Nota de débito", "C", 12)
    ];
    public static string NormalizarFiscal(string tipo) => tipo.ToUpperInvariant() switch
    {
        NotaCreditoA => CreditoA, NotaCreditoB => CreditoB, NotaCreditoC => CreditoC,
        NotaDebitoA => DebitoA, NotaDebitoB => DebitoB, NotaDebitoC => DebitoC,
        _ => tipo
    };
    public static string[] TiposEquivalentes(string tipo) => Todos.Where(x => string.Equals(NormalizarFiscal(x), NormalizarFiscal(tipo), StringComparison.OrdinalIgnoreCase)).ToArray();
    public static TipoFiscalDocumento? Fiscal(string tipo) => Fiscales.FirstOrDefault(x => x.Tipo.Equals(NormalizarFiscal(tipo), StringComparison.OrdinalIgnoreCase));
    public static TipoFiscalDocumento? Fiscal(int codigo) => Fiscales.FirstOrDefault(x => x.CodigoArca == codigo);
    public static bool EsFiscal(string tipo) => Fiscal(tipo) is not null;
    public static string NombreDe(string tipo) => Fiscal(tipo) is { } fiscal ? $"{fiscal.Nombre} {fiscal.Letra}" : "Cotización";

    public static readonly IReadOnlySet<string> Todos = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Cotizacion, NotaPedido, RemitoR, RemitoX, CobranzaA, CobranzaB, CobranzaC, CobranzaX, CobranzaProforma, CobranzaContado, OrdenPago, PagoProforma, InformeTrabajo,
        ComandaSector, PedidoInternoSector, ReunionBultosSector,
        NotaDebitoA, NotaDebitoB, NotaDebitoC, NotaCreditoA, NotaCreditoB, NotaCreditoC,
        FacturaA, FacturaB, FacturaC,
        CreditoA, CreditoB, CreditoC, DebitoA, DebitoB, DebitoC
    };

    private static readonly IReadOnlyDictionary<string, string> LetraPorTipo = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        [FacturaA] = "A",
        [FacturaB] = "B",
        [FacturaC] = "C", [RemitoR] = "R", [RemitoX] = "X", [NotaPedido] = "X",
        [CobranzaA] = "A", [CobranzaB] = "B", [CobranzaC] = "C", [CobranzaX] = "X", [CobranzaProforma] = "X", [CobranzaContado] = "X", [OrdenPago] = "X", [PagoProforma] = "X",
        [NotaDebitoA] = "A", [NotaDebitoB] = "B", [NotaDebitoC] = "C",
        [NotaCreditoA] = "A", [NotaCreditoB] = "B", [NotaCreditoC] = "C"
    };

    public static bool EsFactura(string tipoDocumento)
        => LetraPorTipo.ContainsKey(tipoDocumento ?? string.Empty) || EsFiscal(tipoDocumento ?? string.Empty);

    public static bool EsOrdenPago(string tipoDocumento)
        => string.Equals(tipoDocumento, OrdenPago, StringComparison.OrdinalIgnoreCase) || string.Equals(tipoDocumento, PagoProforma, StringComparison.OrdinalIgnoreCase);

    public static bool EsInformeTrabajo(string tipoDocumento)
        => string.Equals(tipoDocumento, InformeTrabajo, StringComparison.OrdinalIgnoreCase);

    public static bool EsNotaPedido(string tipoDocumento)
        => string.Equals(tipoDocumento, NotaPedido, StringComparison.OrdinalIgnoreCase);

    public static bool EsDocumentoConLetra(string tipoDocumento)
        => LetraPorTipo.ContainsKey(tipoDocumento ?? string.Empty) || EsFiscal(tipoDocumento ?? string.Empty);

    public static string NombrePredeterminado(string tipoDocumento)
        => tipoDocumento?.Trim().ToUpperInvariant() switch
        {
            NotaPedido => "Nota de pedido",
            RemitoR => "Remito R",
            RemitoX => "Remito X",
            CobranzaA => "Cobranza A",
            CobranzaB => "Cobranza B",
            CobranzaC => "Cobranza C",
            CobranzaX => "Cobranza X",
            CobranzaProforma => "Factura proforma",
            CobranzaContado => "Cobranza contado",
            OrdenPago => "Orden de pago",
            PagoProforma => "Pago proforma",
            InformeTrabajo => "Informe de trabajo",
            ComandaSector => "Comanda por sector",
            PedidoInternoSector => "Pedido interno",
            ReunionBultosSector => "Reunión de bultos",
            NotaDebitoA => "Nota de débito A",
            NotaDebitoB => "Nota de débito B",
            NotaDebitoC => "Nota de débito C",
            NotaCreditoA => "Nota de crédito A",
            NotaCreditoB => "Nota de crédito B",
            NotaCreditoC => "Nota de crédito C",
            FacturaA => "Factura A",
            FacturaB => "Factura B",
            FacturaC => "Factura C",
            _ => NombreDe(tipoDocumento ?? string.Empty)
        };

    public static string TipoParaComprobante(string tc, string letra)
    {
        var codigo = (tc ?? string.Empty).Trim().ToUpperInvariant();
        var l = (letra ?? string.Empty).Trim().ToUpperInvariant();
        // El POS usa FP para una factura proforma. No es una factura fiscal:
        // se representa como cobranza/proforma y siempre conserva letra X.
        if (codigo == "FP") return CobranzaProforma;
        if (l.Length == 0)
        {
            if (codigo is "FA" or "FVA") return FacturaA;
            if (codigo is "FB" or "FVB") return FacturaB;
            if (codigo is "FC" or "FVC") return FacturaC;
        }
        return codigo switch
        {
            "RM" => l == "X" ? RemitoX : RemitoR,
            "NP" => NotaPedido,
            "CBCT" => CobranzaContado,
            "OPG" => OrdenPago,
            "PGFP" => PagoProforma,
            "CB" => l == "X" ? CobranzaX : l == "B" ? CobranzaB : l == "C" ? CobranzaC : CobranzaA,
            "ND" => l == "B" ? NotaDebitoB : l == "C" ? NotaDebitoC : NotaDebitoA,
            "NC" => l == "B" ? NotaCreditoB : l == "C" ? NotaCreditoC : NotaCreditoA,
            _ => l == "B" ? FacturaB : l == "C" ? FacturaC : FacturaA
        };
    }

    public static string? LetraDe(string tipoDocumento)
        => Fiscal(tipoDocumento)?.Letra ?? (LetraPorTipo.TryGetValue(tipoDocumento, out var letra) ? letra : null);

    public static string ParaLetra(string letra) => letra?.Trim().ToUpperInvariant() switch
    {
        "A" => FacturaA,
        "B" => FacturaB,
        "C" => FacturaC,
        _ => throw new InvalidOperationException($"Letra de comprobante no soportada: '{letra}'.")
    };
}

public sealed record TipoFiscalDocumento(string Tipo, string Nombre, string Letra, int CodigoArca);

public static class TiposBloqueDocumento
{
    public const string Logo = "Logo";
    public const string Empresa = "Empresa";
    public const string Comprobante = "Comprobante";
    public const string Cliente = "Cliente";
    public const string Items = "Items";
    public const string Totales = "Totales";
    public const string Propuesta = "Propuesta";
    public const string Firma = "Firma";
    public const string Portada = "Portada";
    public const string Pie = "Pie";
    public const string RecuadroTipo = "RecuadroTipo";
    public const string Cae = "Cae";
    public const string QrAfip = "QrAfip";
    /// <summary>Medios de pago (y créditos aplicados) de una orden de pago.</summary>
    public const string MediosPago = "MediosPago";
    /// <summary>Forma de pago de la unidad de negocio (FORMADEPAGO_UN_x, ej. datos para transferir) en el cuerpo de la factura.</summary>
    public const string FormaPago = "FormaPago";

    public static readonly IReadOnlySet<string> Permitidos = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Logo, Empresa, Comprobante, Cliente, Items, Totales, Propuesta, Firma, Portada, Pie,
        RecuadroTipo, Cae, QrAfip, MediosPago, FormaPago
    };
}

/// <summary>Campos seleccionables por tipo de bloque (para el checklist del diseñador y para
/// validar que VisibleFields no traiga nombres inventados).</summary>
public sealed record DocumentFieldOption(string Field, string Label);

public static class DocumentBlockFields
{
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<DocumentFieldOption>> PorTipo = new Dictionary<string, IReadOnlyList<DocumentFieldOption>>(StringComparer.OrdinalIgnoreCase)
    {
        [TiposBloqueDocumento.Empresa] = [new("Nombre", "Nombre"), new("Cuit", "CUIT"), new("Domicilio", "Domicilio"), new("Telefono", "Teléfono"), new("Email", "Email")],
        [TiposBloqueDocumento.Comprobante] = [new("PuntoVenta", "Punto de venta"), new("Numero", "Número"), new("Fecha", "Fecha"), new("FechaEntrega", "Fecha de entrega (con hora)"), new("Vencimiento", "Vencimiento"), new("CondicionVenta", "Condición de venta"), new("Moneda", "Moneda")],
        [TiposBloqueDocumento.Cliente] = [new("Codigo", "Código"), new("RazonSocial", "Razón social"), new("Cuit", "CUIT"), new("CondicionIva", "Condición IVA"), new("Domicilio", "Domicilio"), new("Telefono", "Teléfono"), new("Email", "Email"), new("FechaEntrega", "Fecha de entrega (con hora)")],
        // "Descuento" se conserva como alias de compatibilidad para plantillas
        // anteriores. El diseñador nuevo usa los cuatro descuentos por separado.
        [TiposBloqueDocumento.Totales] =
        [
            new("Neto", "Subtotal"),
            new("Descuento", "Descuentos (todos)"),
            new("Descuento1", "Descuento 1"), new("Descuento2", "Descuento 2"),
            new("Descuento3", "Descuento 3"), new("Descuento4", "Descuento 4"),
            new("Impuestos", "Impuestos / percepciones"),
            new("Iva", "IVA"), new("IvaRecargo", "IVA recargo"),
            new("Total", "Total")
        ],
        [TiposBloqueDocumento.Pie] = [new("NumeroPagina", "Número de página"), new("NombreEmpresa", "Nombre de la empresa")],
        [TiposBloqueDocumento.RecuadroTipo] = [new("Letra", "Letra"), new("CodigoAfip", "Código AFIP")],
        [TiposBloqueDocumento.MediosPago] = [new("Medios", "Medios de pago y total pagado"), new("EnLetras", "Total en letras"), new("Concepto", "En concepto de y anticipo generado"),
            new("Autorizado", "Autorizado por (firma y aclaración)"), new("Recibi", "Recibí de la empresa el importe (firma y aclaración)")],
        [TiposBloqueDocumento.Cae] = [new("Cae", "CAE"), new("Vencimiento", "Vencimiento"), new("CodigoBarra", "Código de barras"), new("Estado", "Estado de autorización")]
    };

    public static IReadOnlyList<DocumentFieldOption> For(string tipo)
        => PorTipo.TryGetValue(tipo, out var options) ? options : [];

    public static IReadOnlyList<DocumentFieldOption> ForDesigner(string tipo)
        => string.Equals(tipo, TiposBloqueDocumento.Totales, StringComparison.OrdinalIgnoreCase)
            ? PorTipo[TiposBloqueDocumento.Totales].Where(x => !string.Equals(x.Field, "Descuento", StringComparison.OrdinalIgnoreCase)).ToArray()
            : For(tipo);
}

/// <summary>Fuente de verdad versionable del diseño; no contiene HTML ni código ejecutable.</summary>
public sealed class DocumentTemplateDefinition
{
    public int SchemaVersion { get; set; } = 1;
    public DocumentPaperDefinition Paper { get; set; } = new();
    public DocumentNumericFormatDefinition FormatoImportes { get; set; } = new() { Decimales = 2 };
    public DocumentNumericFormatDefinition FormatoCantidades { get; set; } = new() { Decimales = 2 };
    public bool TotalesAlPiePagina { get; set; }
    /// <summary>Determina si el detalle impreso dibuja un renglón debajo de cada artículo.</summary>
    public bool MostrarRenglonesDetalle { get; set; } = true;
    /// <summary>Datos opcionales pensados para el cierre de tickets y comprobantes del POS.</summary>
    public DocumentTicketExtrasDefinition DatosTicket { get; set; } = new();
    public List<DocumentBlockDefinition> Blocks { get; set; } = [];

    /// <summary>
    /// Bloque «Forma de pago» (FORMADEPAGO_UN_x de la unidad), como el cuerpo de la factura del legacy. Las plantillas
    /// sin ese bloque (anteriores o recién creadas) lo reciben después del detalle: visible en Factura A/B/C y oculto
    /// en notas de crédito/débito y proforma, para activarlo desde el diseñador. Una plantilla que ya lo tiene no cambia.
    /// </summary>
    public DocumentTemplateDefinition AsegurarFormaPago(string tipoDocumento)
    {
        if (Blocks.Any(x => x.Type.Equals(TiposBloqueDocumento.FormaPago, StringComparison.OrdinalIgnoreCase))) return this;
        var tipo = (tipoDocumento ?? string.Empty).Trim();
        var esFactura = tipo.ToUpperInvariant() is TiposDocumentoCore.FacturaA or TiposDocumentoCore.FacturaB or TiposDocumentoCore.FacturaC;
        if (!esFactura && !TiposDocumentoCore.EsFiscal(tipo) && !string.Equals(tipo, TiposDocumentoCore.CobranzaProforma, StringComparison.OrdinalIgnoreCase))
            return this;
        var items = Blocks.FindIndex(x => x.Type.Equals(TiposBloqueDocumento.Items, StringComparison.OrdinalIgnoreCase));
        var id = Blocks.Any(x => string.Equals(x.Id, "forma-pago", StringComparison.OrdinalIgnoreCase)) ? $"forma-pago-{Guid.NewGuid():N}"[..20] : "forma-pago";
        Blocks.Insert(items >= 0 ? items + 1 : Blocks.Count, new DocumentBlockDefinition { Id = id, Type = TiposBloqueDocumento.FormaPago, Visible = esFactura });
        return this;
    }

    public static DocumentTemplateDefinition CrearCotizacionEstandar() => new()
    {
        Paper = new DocumentPaperDefinition(),
        Blocks =
        [
            new() { Id = "cover", Type = TiposBloqueDocumento.Portada, Visible = true },
            new() { Id = "header-logo", Type = TiposBloqueDocumento.Logo, Visible = true, Align = "right", Width = 120 },
            new() { Id = "company", Type = TiposBloqueDocumento.Empresa, Visible = true },
            new() { Id = "document", Type = TiposBloqueDocumento.Comprobante, Visible = true },
            new() { Id = "customer", Type = TiposBloqueDocumento.Cliente, Visible = true },
            new() { Id = "proposal", Type = TiposBloqueDocumento.Propuesta, Visible = true },
            new()
            {
                Id = "items", Type = TiposBloqueDocumento.Items, Visible = true,
                Columns =
                [
                    new() { Field = "Codigo", Title = "Código", Visible = true, WidthPercent = 14, Align = "left" },
                    new() { Field = "Descripcion", Title = "Descripción", Visible = true, WidthPercent = 42, Align = "left" },
                    new() { Field = "Cantidad", Title = "Cant.", Visible = true, WidthPercent = 11, Align = "right" },
                    new() { Field = "Precio", Title = "Precio", Visible = true, WidthPercent = 16, Align = "right" },
                    new() { Field = "Total", Title = "Total", Visible = true, WidthPercent = 17, Align = "right" }
                ]
            },
            new() { Id = "totals", Type = TiposBloqueDocumento.Totales, Visible = true },
            new() { Id = "signature", Type = TiposBloqueDocumento.Firma, Visible = true },
            new() { Id = "footer", Type = TiposBloqueDocumento.Pie, Visible = false }
        ]
    };

    /// <summary>Plantilla base de la orden de pago (OPG / PGFP): empresa con logo, proveedor, comprobantes cancelados y medios de pago.</summary>
    public static DocumentTemplateDefinition CrearOrdenPagoEstandar() => new()
    {
        Paper = new DocumentPaperDefinition(),
        Blocks =
        [
            new() { Id = "header-logo", Type = TiposBloqueDocumento.Logo, Visible = true, Align = "left", Width = 100, CombineWithCompany = true },
            new() { Id = "company", Type = TiposBloqueDocumento.Empresa, Visible = true },
            new() { Id = "document", Type = TiposBloqueDocumento.Comprobante, Visible = true },
            new() { Id = "customer", Type = TiposBloqueDocumento.Cliente, Visible = true },
            new()
            {
                Id = "items", Type = TiposBloqueDocumento.Items, Visible = true,
                Columns =
                [
                    new() { Field = "Codigo", Title = "Tipo", Visible = true, WidthPercent = 14, Align = "left" },
                    new() { Field = "Descripcion", Title = "Comprobante cancelado", Visible = true, WidthPercent = 64, Align = "left" },
                    new() { Field = "Total", Title = "Importe aplicado", Visible = true, WidthPercent = 22, Align = "right" }
                ]
            },
            new() { Id = "payments", Type = TiposBloqueDocumento.MediosPago, Visible = true },
            new() { Id = "footer", Type = TiposBloqueDocumento.Pie, Visible = false }
        ]
    };

    /// <summary>
    /// Plantilla base del informe de trabajo: encabezado con logo y empresa, número de ticket y fecha, cliente,
    /// el contenido del informe (bloque Propuesta) y pie con número de página. Sin detalle ni totales.
    /// </summary>
    public static DocumentTemplateDefinition CrearInformeTrabajoEstandar() => new()
    {
        Paper = new DocumentPaperDefinition(),
        MostrarRenglonesDetalle = false,
        Blocks =
        [
            new() { Id = "header-logo", Type = TiposBloqueDocumento.Logo, Visible = true, Align = "left", Width = 100, CombineWithCompany = true },
            new() { Id = "company", Type = TiposBloqueDocumento.Empresa, Visible = true },
            new() { Id = "document", Type = TiposBloqueDocumento.Comprobante, Visible = true, VisibleFields = ["Numero", "Fecha"] },
            new() { Id = "customer", Type = TiposBloqueDocumento.Cliente, Visible = true, VisibleFields = ["RazonSocial", "Telefono", "Email"] },
            new() { Id = "proposal", Type = TiposBloqueDocumento.Propuesta, Visible = true },
            new() { Id = "signature", Type = TiposBloqueDocumento.Firma, Visible = false },
            new() { Id = "footer", Type = TiposBloqueDocumento.Pie, Visible = true, VisibleFields = ["NumeroPagina", "NombreEmpresa"] }
        ]
    };

    /// <summary>Plantilla estándar según el tipo de documento.</summary>
    public static DocumentTemplateDefinition CrearEstandar(string tipoDocumento)
    {
        if (TiposDocumentoCore.EsOrdenPago(tipoDocumento)) return CrearOrdenPagoEstandar();
        if (TiposDocumentoCore.EsInformeTrabajo(tipoDocumento)) return CrearInformeTrabajoEstandar();
        if (tipoDocumento is TiposDocumentoCore.ComandaSector or TiposDocumentoCore.PedidoInternoSector or TiposDocumentoCore.ReunionBultosSector) return CrearProduccionEstandar(tipoDocumento);
        if (TiposDocumentoCore.EsDocumentoConLetra(tipoDocumento) && TiposDocumentoCore.LetraDe(tipoDocumento) is { } letra) return CrearFacturaEstandar(letra);
        return TiposDocumentoCore.EsNotaPedido(tipoDocumento) ? CrearNotaPedidoEstandar() : CrearCotizacionEstandar();
    }

    public static DocumentTemplateDefinition CrearNotaPedidoEstandar()
        => CrearCotizacionEstandar();

    /// <summary>Plantilla base para Factura A/B/C -- la letra sólo cambia el default de la columna
    /// "Iva" (A discrimina IVA por línea en el cuerpo, B/C no) y el bloque RecuadroTipo (letra +
    /// código AFIP). El resto del layout es igual para las tres; cada letra queda como una plantilla
    /// de sistema independiente y editable por separado (ver TiposDocumentoCore).</summary>
    public static DocumentTemplateDefinition CrearFacturaEstandar(string letra)
    {
        // La columna "Iva" por línea queda oculta por default en las 3 letras: las líneas de
        // "Otros conceptos" (texto libre, ej. servicios facturados manualmente) no tienen alícuota
        // propia confiable en el origen de datos -- el desglose de IVA legalmente válido es el de
        // la cabecera (bloque Totales), no por línea. El usuario puede tildarla igual si su base
        // sí carga alícuota por artículo/tarea y la quiere ver.
        return new DocumentTemplateDefinition
        {
            Paper = new DocumentPaperDefinition(),
            Blocks =
            [
                new() { Id = "header-logo", Type = TiposBloqueDocumento.Logo, Visible = true, Align = "left", Width = 100, CombineWithCompany = true },
                new() { Id = "company", Type = TiposBloqueDocumento.Empresa, Visible = true },
                new() { Id = "recuadro-tipo", Type = TiposBloqueDocumento.RecuadroTipo, Visible = true },
                new() { Id = "document", Type = TiposBloqueDocumento.Comprobante, Visible = true },
                new() { Id = "customer", Type = TiposBloqueDocumento.Cliente, Visible = true },
                new()
                {
                    Id = "items", Type = TiposBloqueDocumento.Items, Visible = true,
                    Columns =
                    [
                        new() { Field = "Codigo", Title = "Código", Visible = true, WidthPercent = 10, Align = "left" },
                        new() { Field = "Descripcion", Title = "Descripción", Visible = true, WidthPercent = 36, Align = "left" },
                        new() { Field = "Cantidad", Title = "Cantidad", Visible = true, WidthPercent = 10, Align = "right" },
                        new() { Field = "Precio", Title = "P.Unitario", Visible = true, WidthPercent = 14, Align = "right" },
                        new() { Field = "Descuento", Title = "Bonif.", Visible = false, WidthPercent = 8, Align = "right" },
                        new() { Field = "Iva", Title = "Alíc. IVA", Visible = false, WidthPercent = 10, Align = "right" },
                        new() { Field = "Total", Title = "Total", Visible = true, WidthPercent = 12, Align = "right" }
                    ]
                },
                new() { Id = "totals", Type = TiposBloqueDocumento.Totales, Visible = true },
                new() { Id = "cae", Type = TiposBloqueDocumento.Cae, Visible = true },
                new() { Id = "qr", Type = TiposBloqueDocumento.QrAfip, Visible = true, Align = "left", Width = 30 },
                new() { Id = "footer", Type = TiposBloqueDocumento.Pie, Visible = false }
            ]
        };
    }

    public static DocumentTemplateDefinition CrearProduccionEstandar(string tipoDocumento) => new()
    {
        Paper = new DocumentPaperDefinition { Size = "Ticket80", MarginTopMm = 4, MarginBottomMm = 4, MarginLeftMm = 4, MarginRightMm = 4 },
        MostrarRenglonesDetalle = true,
        Blocks =
        [
            new() { Id = "company", Type = TiposBloqueDocumento.Empresa, Visible = true, Align = "center", Bold = true },
            new() { Id = "document", Type = TiposBloqueDocumento.Comprobante, Visible = true, Align = "center", Bold = true },
            new() { Id = "customer", Type = TiposBloqueDocumento.Cliente, Visible = tipoDocumento == TiposDocumentoCore.ComandaSector },
            new()
            {
                Id = "items", Type = TiposBloqueDocumento.Items, Visible = true,
                Columns =
                [
                    new() { Field = "Cantidad", Title = "Cant.", Visible = true, WidthPercent = 22, Align = "right", Bold = true },
                    new() { Field = "Descripcion", Title = "Artículo", Visible = true, WidthPercent = 78, Align = "left", Bold = true }
                ]
            },
            new() { Id = "proposal", Type = TiposBloqueDocumento.Propuesta, Visible = tipoDocumento == TiposDocumentoCore.ComandaSector, Bold = true },
            new() { Id = "signature", Type = TiposBloqueDocumento.Firma, Visible = true, Bold = true },
            new() { Id = "footer", Type = TiposBloqueDocumento.Pie, Visible = true, Align = "center" }
        ]
    };
}

public sealed class DocumentTicketExtrasDefinition
{
    public bool MostrarMediosPago { get; set; }
    public bool MostrarTotalUnidades { get; set; }
    public bool MostrarCantidadProductos { get; set; }
    public bool MostrarCajero { get; set; }
    public bool MostrarVendedor { get; set; }
    public bool MostrarLeyendaFinal { get; set; }
    public string LeyendaFinal { get; set; } = "Gracias por su compra";
}

public sealed class DocumentPaperDefinition
{
    public string Size { get; set; } = "A4";
    public string Orientation { get; set; } = "Portrait";
    public decimal MarginTopMm { get; set; } = 10;
    public decimal MarginBottomMm { get; set; } = 10;
    public decimal MarginLeftMm { get; set; } = 10;
    public decimal MarginRightMm { get; set; } = 10;
}

public sealed class DocumentNumericFormatDefinition
{
    public int Decimales { get; set; } = 2;
    public bool SeparadorMiles { get; set; } = true;
    public bool MostrarSignoPesos { get; set; }
}

public sealed class DocumentBlockDefinition
{
    public string Id { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public bool Visible { get; set; } = true;
    public string Align { get; set; } = "left";
    /// <summary>Ancho del logo en píxeles; lado del QR fiscal en milímetros (null = 30 mm).</summary>
    public decimal? Width { get; set; }
    /// <summary>Tamaño de letra del bloque en puntos. Null = usa el tamaño por defecto del tema.</summary>
    public decimal? FontSizePt { get; set; }
    /// <summary>Familia tipográfica del bloque. Vacío = Arial (valor histórico).</summary>
    public string FontFamily { get; set; } = string.Empty;
    /// <summary>Negrita para todo el texto del bloque.</summary>
    public bool Bold { get; set; }
    /// <summary>Campos a mostrar (ver DocumentBlockFields.PorTipo). Null = todos los campos del bloque.</summary>
    public List<string>? VisibleFields { get; set; }
    /// <summary>Solo aplica al bloque Logo: en vez de mostrarse arriba en su propia línea, se
    /// combina en una sola cabecera con recuadro junto a los datos de la empresa. El lado lo decide
    /// Align (left/right) del propio bloque Logo.</summary>
    public bool CombineWithCompany { get; set; }
    /// <summary>Formato específico de campos que necesitan una presentación distinta dentro del bloque.</summary>
    public Dictionary<string, DocumentFieldStyleDefinition> FieldStyles { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<DocumentItemColumnDefinition> Columns { get; set; } = [];
}

public sealed class DocumentFieldStyleDefinition
{
    public decimal? FontSizePt { get; set; }
    public string FontFamily { get; set; } = string.Empty;
    public bool Bold { get; set; }
}

public sealed class DocumentItemColumnDefinition
{
    public string Field { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public bool Visible { get; set; } = true;
    public decimal WidthPercent { get; set; }
    public string Align { get; set; } = "left";
    /// <summary>Tamaño de letra de esta columna en el renglón del artículo. Null = el del bloque.</summary>
    public decimal? FontSizePt { get; set; }
    /// <summary>Negrita en esta columna del renglón del artículo.</summary>
    public bool Bold { get; set; }
}

public sealed class DocumentTemplateDto
{
    public int IdTemplate { get; set; }
    public string? UNegocio { get; set; }
    public string TipoDocumento { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;
    public string TemplateJson { get; set; } = string.Empty;
    public string? CssCustom { get; set; }
    public bool EsSistema { get; set; }
    public bool EsPredeterminado { get; set; }
    public bool Activo { get; set; }
    public bool TienePortada { get; set; }
    public DateTime FechaAlta { get; set; }
    public DateTime? FechaModificacion { get; set; }
    public string? UsuarioModificacion { get; set; }
}

public sealed class DocumentTemplateSaveRequest
{
    public int? IdTemplate { get; set; }
    public string? UNegocio { get; set; }
    public string TipoDocumento { get; set; } = TiposDocumentoCore.Cotizacion;
    public string Nombre { get; set; } = string.Empty;
    public DocumentTemplateDefinition Definition { get; set; } = DocumentTemplateDefinition.CrearCotizacionEstandar();
    public string? CssCustom { get; set; }
    public bool EsPredeterminado { get; set; }
    public bool Activo { get; set; } = true;
    public string? Usuario { get; set; }
}

public sealed class CotizacionDocumentData
{
    public EmpresaDocumentData Empresa { get; set; } = new();
    public ComprobanteDocumentData Comprobante { get; set; } = new();
    public ClienteDocumentData Cliente { get; set; } = new();
    public List<CotizacionDocumentItemData> Items { get; set; } = [];
    public TotalesDocumentData Totales { get; set; } = new();
    /// <summary>HTML ya saneado de la solapa "Propuesta" (pensado para el cliente). Nunca las
    /// "Observaciones internas" -- esas son notas de uso interno y no deben imprimirse.</summary>
    public string PropuestaHtml { get; set; } = string.Empty;
    public byte[]? FirmaBytes { get; set; }
    public string FirmanteNombre { get; set; } = string.Empty;
    public byte[]? PortadaBytes { get; set; }
    /// <summary>Tilde por versión de la cotización (COT_VERSION.IncluyePortada) -- independiente de
    /// que la plantilla tenga o no configurado el bloque Portada. Deben darse las dos cosas.</summary>
    public bool IncluyePortada { get; set; } = true;
    /// <summary>Solo notas de pedido con anticipo: se imprime siempre junto a los totales.</summary>
    public AlfaCore.Services.NotaPedidoAnticipoResumen? AnticipoPedido { get; set; }
}

public sealed class EmpresaDocumentData { public string Nombre { get; set; } = string.Empty; public string Cuit { get; set; } = string.Empty; public string Domicilio { get; set; } = string.Empty; public string Telefono { get; set; } = string.Empty; public string Email { get; set; } = string.Empty; public byte[]? Logo { get; set; } }
public sealed class ComprobanteDocumentData { public string Numero { get; set; } = string.Empty; public DateTime Fecha { get; set; } public DateTime? FechaEntrega { get; set; } public DateTime? FechaVencimiento { get; set; } public string Vendedor { get; set; } = string.Empty; public string CondicionVenta { get; set; } = string.Empty; public string Moneda { get; set; } = string.Empty; }
public sealed class ClienteDocumentData { public string Codigo { get; set; } = string.Empty; public string RazonSocial { get; set; } = string.Empty; public string Cuit { get; set; } = string.Empty; public string Domicilio { get; set; } = string.Empty; public string Telefono { get; set; } = string.Empty; public string Email { get; set; } = string.Empty; }
public sealed class CotizacionDocumentItemData { public string Codigo { get; set; } = string.Empty; public string Descripcion { get; set; } = string.Empty; public decimal Cantidad { get; set; } public decimal Precio { get; set; } public decimal Descuento { get; set; } public decimal Total { get; set; } public bool ImpactaTotal { get; set; } }
public sealed class TotalesDocumentData { public decimal Neto { get; set; } public decimal Descuento { get; set; } public decimal Impuestos { get; set; } public decimal Total { get; set; } }

/// <summary>Datos resueltos de una Factura A/B/C ya emitida (comprobante real, no un borrador) para
/// el Diseñador de comprobantes. A diferencia de CotizacionDocumentData, viene de tablas
/// transaccionales de venta (V_MV_Cpte/V_MV_CpteInsumos/V_MV_CPTE_ELECTRONICOS), no de
/// un módulo propio con estado editable.</summary>
public sealed class FacturaDocumentData
{
    public EmpresaDocumentData Empresa { get; set; } = new();
    /// <summary>Condición de IVA del EMISOR (Alfa Gestión), no del cliente -- ej. "Responsable
    /// Monotributo". Sale de TA_CONFIGURACION, no de la cabecera del comprobante.</summary>
    public string CondicionIvaEmisor { get; set; } = string.Empty;
    public string IngresosBrutosEmisor { get; set; } = string.Empty;
    public DateTime? InicioActividadesEmisor { get; set; }

    public FacturaComprobanteDocumentData Comprobante { get; set; } = new();
    public FacturaClienteDocumentData Cliente { get; set; } = new();
    public List<FacturaDocumentItemData> Items { get; set; } = [];
    public FacturaTotalesDocumentData Totales { get; set; } = new();
    public FacturaTicketExtrasData DatosTicket { get; set; } = new();
    /// <summary>Null = todavía no hay CAE (comprobante pre-electrónico o pendiente de AFIP) -- el
    /// renderer omite el bloque en vez de mostrarlo vacío.</summary>
    public FacturaCaeDocumentData? Cae { get; set; }
    /// <summary>QR fiscal generado en memoria al solicitar el reporte. Null sin autorización aprobada.</summary>
    public byte[]? QrBytes { get; set; }
    /// <summary>Cómo se llama el tercero en el bloque Cliente ("Cliente" por defecto; "Proveedor" en las órdenes de pago).</summary>
    public string EtiquetaTercero { get; set; } = "Cliente";
    /// <summary>Orden de pago: medios con los que se pagó (efectivo, banco, cheques) y créditos aplicados (notas de crédito, anticipos).</summary>
    public List<FacturaPagoDocumentData> MediosPago { get; set; } = [];
    public List<FacturaPagoDocumentData> CreditosAplicados { get; set; } = [];
    /// <summary>Orden de pago: texto «En concepto de» y anticipo generado a favor del proveedor.</summary>
    public string Concepto { get; set; } = "";
    public decimal AnticipoGenerado { get; set; }
    /// <summary>Forma de pago de la unidad de negocio del comprobante (FORMADEPAGO_UN_x); vacío = el bloque no se imprime.</summary>
    public string FormaPago { get; set; } = "";
    /// <summary>Solo notas de pedido con anticipo: se imprime siempre junto a los totales.</summary>
    public AlfaCore.Services.NotaPedidoAnticipoResumen? AnticipoPedido { get; set; }
}

public sealed class FacturaComprobanteDocumentData
{
    public string TipoDocumento { get; set; } = TiposDocumentoCore.FacturaA;
    public string Denominacion => TiposDocumentoCore.Fiscal(TipoDocumento)?.Nombre
        ?? TiposDocumentoCore.NombrePredeterminado(TipoDocumento);
    public string Tc { get; set; } = string.Empty;
    /// <summary>"A" | "B" | "C" -- determina si Totales discrimina IVA por alícuota en el cuerpo.</summary>
    public string Letra { get; set; } = string.Empty;
    /// <summary>Código AFIP de 3 dígitos ("001"/"006"/"011"), para el recuadro de tipo.</summary>
    public string CodigoAfip { get; set; } = string.Empty;
    public string PuntoVenta { get; set; } = string.Empty;
    public string Numero { get; set; } = string.Empty;
    public DateTime Fecha { get; set; }
    public DateTime? FechaEntrega { get; set; }
    public string CondicionVenta { get; set; } = string.Empty;
    public string Vendedor { get; set; } = string.Empty;
}

public sealed class FacturaTicketExtrasData
{
    public List<FacturaPagoDocumentData> Pagos { get; set; } = [];
    public decimal TotalUnidades { get; set; }
    public int CantidadProductos { get; set; }
    public string Cajero { get; set; } = string.Empty;
    public string Vendedor { get; set; } = string.Empty;
}

public sealed record FacturaPagoDocumentData(string MedioPago, decimal Importe);

public sealed class FacturaClienteDocumentData
{
    public string Codigo { get; set; } = string.Empty;
    public string RazonSocial { get; set; } = string.Empty;
    /// <summary>"CUIT"/"DNI"/etc, según DOCUMENTOTIPO del receptor.</summary>
    public string DocumentoTipoDescripcion { get; set; } = string.Empty;
    public string DocumentoNumero { get; set; } = string.Empty;
    /// <summary>Condición de IVA del RECEPTOR (distinta de FacturaDocumentData.CondicionIvaEmisor).</summary>
    public string CondicionIvaDescripcion { get; set; } = string.Empty;
    public string Domicilio { get; set; } = string.Empty;
    public string Localidad { get; set; } = string.Empty;
    public string Telefono { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
}

public sealed class FacturaDocumentItemData
{
    public string Codigo { get; set; } = string.Empty;
    public string Descripcion { get; set; } = string.Empty;
    public string Unidad { get; set; } = string.Empty;
    public decimal Cantidad { get; set; }
    public decimal PrecioUnitario { get; set; }
    public decimal Bonificacion { get; set; }
    /// <summary>Se guarda siempre aunque la letra no la imprima en el cuerpo (B/C).</summary>
    public decimal AlicuotaIva { get; set; }
    public decimal Subtotal { get; set; }
}

public sealed class FacturaTotalesDocumentData
{
    public decimal NetoGravado { get; set; }
    public decimal NetoNoGravado { get; set; }
    public decimal ImporteExento { get; set; }
    public decimal ImporteImpuestosInternos { get; set; }
    /// <summary>Armada desde AlicIva/ImporteIva .. AlicIVA4/ImpIVA4 + AlicIvaRec/ImporteIvaRec de la
    /// cabecera real (V_MV_Cpte) -- nunca recalculada agrupando el detalle. Viaja siempre completa;
    /// es el renderer quien decide no imprimirla si Letra != "A".</summary>
    public List<FacturaIvaLineaData> LineasIva { get; set; } = [];
    public List<FacturaDescuentoLineaData> LineasDescuento { get; set; } = [];
    /// <summary>IIBB (RETIBR_*), IVA (RETIVA_*), Ganancias (RETGAN_Importe), SUSS (RETSUSS_Importe).</summary>
    public List<FacturaPercepcionLineaData> LineasPercepcion { get; set; } = [];
    public decimal Total { get; set; }
    public string Moneda { get; set; } = string.Empty;
}

public sealed record FacturaIvaLineaData(decimal Alicuota, decimal Importe, bool EsRecargo = false);
public sealed record FacturaDescuentoLineaData(int Numero, decimal Porcentaje, decimal Importe);
public sealed record FacturaPercepcionLineaData(string Descripcion, decimal BaseImponible, decimal Alicuota, decimal Importe);

/// <summary>Fila liviana para el combo de preview del Diseñador (buscar un comprobante real de una
/// letra puntual) -- no trae el detalle completo, solo lo necesario para identificarlo en una lista.</summary>
public sealed record FacturaResumenDto(string Tc, string IdComprobante, string Numero, DateTime Fecha, string Cliente);
public sealed record NotaPedidoResumenDto(int IdComprobante, string IdComprobanteTexto, DateTime Fecha, string Cliente);

public sealed class FacturaCaeDocumentData
{
    public string Cae { get; set; } = string.Empty;
    public DateTime VencimientoCae { get; set; }
    public string? CodigoBarra { get; set; }
    /// <summary>'A' = aprobado por AFIP. Distinto de 'A' -- se muestra un aviso, no se bloquea el PDF.</summary>
    public string Resultado { get; set; } = string.Empty;
    public string? Motivo { get; set; }
}

public sealed class DocumentRenderResult
{
    public string Html { get; init; } = string.Empty;
    public int IdTemplate { get; init; }
    public string TipoDocumento { get; init; } = string.Empty;
    public string? UNegocio { get; init; }
    public DocumentPdfFooterOptions? Footer { get; init; }
}

/// <summary>Tema visual (paleta de colores) aplicado a TODOS los documentos, independiente de la
/// plantilla elegida -- es una preferencia general de la base, no por plantilla.</summary>
public sealed record DocumentThemePreset(string Key, string Nombre, string ColorPrimario, string ColorSecundario, string ColorTexto, string ColorFondoSuave);

public static class DocumentThemePresets
{
    public const string Default = "clasico";

    public static readonly IReadOnlyList<DocumentThemePreset> Todos =
    [
        new("clasico", "Clásico", "#123a63", "#168da0", "#172033", "#f8fafc"),
        new("moderno", "Moderno", "#0f766e", "#14b8a6", "#0f172a", "#f0fdfa"),
        new("minimalista", "Minimalista", "#374151", "#6b7280", "#111827", "#f9fafb"),
        new("corporativo", "Corporativo", "#1c1917", "#b45309", "#1c1917", "#fafaf9"),
        new("calido", "Cálido", "#9a3412", "#ea580c", "#1c1917", "#fff7ed")
    ];

    public static DocumentThemePreset Resolve(string? key)
        => Todos.FirstOrDefault(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase)) ?? Todos[0];
}
