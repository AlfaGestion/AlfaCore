namespace AlfaCore.Services.ConsultasIa;

/// <summary>
/// Qué puede consultar el Asistente IA (Alfi) para el usuario que pregunta. Alfi tiene todas las consultas (negocio,
/// contabilidad, soporte y la consulta libre sobre el esquema dir), pero cada una pertenece a un área y un área se habilita
/// si el usuario ve en su menú alguna pantalla de esa área (los mismos permisos de ALFACORE_TAREAS_WEB que usa el menú).
/// El control lo hace el programa, no la IA: lo que el usuario no puede ver ni se le ofrece al modelo ni se ejecuta.
/// Decisión del 2026-12-17: "Alfi ve y hace todo; lo que cambia es lo que puede el usuario que pregunta".
/// </summary>
public sealed class ConsultasIaAccesos
{
    // ---- Áreas y las pantallas que las habilitan (prefijo de ruta del menú web) --------------------------------------------

    public const string Ventas = "Ventas";
    public const string Compras = "Compras";
    public const string Articulos = "Artículos";
    public const string Stock = "Stock";
    public const string Contabilidad = "Contabilidad";
    public const string Bancos = "Caja y bancos";
    public const string Cheques = "Cheques";
    public const string Cobranzas = "Cobranzas";
    public const string Pagos = "Pagos";
    public const string Tickets = "Tickets";
    public const string Conversaciones = "Conversaciones";
    public const string PartesHoras = "Partes de horas";
    /// <summary>Datos sin nada reservado (nombres de unidades de negocio): para cualquiera que use el asistente.</summary>
    public const string General = "General";

    internal static readonly IReadOnlyDictionary<string, string[]> PantallasPorArea = new Dictionary<string, string[]>
    {
        [Ventas] = ["/ventas", "/ventas-dashboard", "/clientes", "/cotizaciones"],
        [Compras] = ["/compras", "/proveedores"],
        [Articulos] = ["/articulos", "/ventas", "/compras", "/stock", "/cotizaciones"],
        [Stock] = ["/stock"],
        [Contabilidad] = ["/contabilidad"],
        [Bancos] = ["/caja-bancos", "/contabilidad"],
        [Cheques] = ["/caja-bancos", "/archivos/chequeras", "/ventas/cobranzas", "/compras/pagos"],
        [Cobranzas] = ["/ventas/cobranzas", "/caja-bancos"],
        [Pagos] = ["/compras/pagos", "/caja-bancos"],
        [Tickets] = ["/tickets"],
        [Conversaciones] = ["/conversaciones"],
        [PartesHoras] = ["/partes-horas", "/tickets"],
    };

    /// <summary>Área(s) de cada consulta: alcanza con tener una. Una consulta que no está acá no se ofrece (ver el test).</summary>
    internal static readonly IReadOnlyDictionary<string, string[]> AreasPorHerramienta = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        // Ventas y clientes
        ["ventas_resumen"] = [Ventas],
        ["ranking_articulos"] = [Ventas],
        ["comparar_periodos"] = [Ventas],
        ["clientes_top"] = [Ventas],
        ["deuda_clientes"] = [Ventas, Cobranzas],
        ["ficha_cliente"] = [Ventas, Cobranzas],
        ["buscar_clientes"] = [Ventas, Cobranzas, Tickets, Conversaciones, PartesHoras],
        ["remitos_pendientes_facturar"] = [Ventas],
        // Compras y proveedores
        ["buscar_proveedores"] = [Compras, Pagos],
        ["compras_resumen"] = [Compras],
        ["deuda_proveedores"] = [Compras, Pagos],
        ["ficha_proveedor"] = [Compras, Pagos],
        ["compras_articulo"] = [Compras],
        // Artículos y stock
        ["buscar_articulos"] = [Articulos],
        ["ficha_articulo"] = [Articulos],
        ["stock_critico"] = [Stock],
        ["stock_saldos"] = [Stock],
        ["stock_valorizado"] = [Stock],
        ["ficha_stock"] = [Stock],
        ["stock_sin_movimiento"] = [Stock],
        ["stock_cobertura"] = [Stock],
        // Tesorería
        ["cheques_terceros"] = [Cheques],
        ["cheques_propios"] = [Cheques],
        ["cobranzas"] = [Cobranzas],
        ["pagos"] = [Pagos],
        // Contabilidad y bancos
        ["buscar_cuentas"] = [Contabilidad],
        ["mayor_cuenta"] = [Contabilidad],
        ["extracto_bancario"] = [Bancos],
        // Soporte
        ["soporte_resumen"] = [Tickets],
        ["soporte_por_tecnico"] = [Tickets],
        ["tickets_listado"] = [Tickets],
        ["ticket_detalle"] = [Tickets],
        ["conversaciones_listado"] = [Conversaciones],
        ["conversacion_detalle"] = [Conversaciones],
        // Busca en mensajes de conversaciones además de tickets: lo más reservado manda.
        ["buscar_en_soporte"] = [Conversaciones],
        ["encuestas_satisfaccion"] = [Conversaciones, Tickets],
        ["partes_horas_resumen"] = [PartesHoras],
        // Consulta libre: se ofrece siempre; qué vistas puede leer lo dice AreasPorVista.
        ["describir_esquema"] = [General],
        ["consultar_sql"] = [General],
    };

    /// <summary>Área(s) de cada vista del esquema dir para la consulta libre. Una vista que no está acá no se puede leer (ej. vw_Config).</summary>
    internal static readonly IReadOnlyDictionary<string, string[]> AreasPorVista = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
    {
        ["vw_Ventas"] = [Ventas],
        ["vw_Clientes"] = [Ventas, Cobranzas],
        ["vw_CuentaCorriente"] = [Ventas, Cobranzas],
        ["vw_RemitosPendientes"] = [Ventas],
        ["vw_Articulos"] = [Articulos],
        ["vw_Stock"] = [Stock],
        ["vw_StockMovimientos"] = [Stock],
        ["vw_Proveedores"] = [Compras, Pagos],
        ["vw_Compras"] = [Compras],
        ["vw_ComprasDetalle"] = [Compras],
        ["vw_CuentaCorrienteProveedores"] = [Compras, Pagos],
        ["vw_UnidadesNegocio"] = [General],
        ["vw_PlanCuentas"] = [Contabilidad],
        ["vw_MayorContable"] = [Contabilidad],
        ["vw_ExtractoBancario"] = [Bancos],
        // Tiene cobros y pagos juntos: solo quien ve caja y bancos.
        ["vw_CobranzasPagos"] = [Bancos],
        ["vw_ChequesTerceros"] = [Cheques],
        ["vw_ChequesPropios"] = [Cheques],
        ["vw_Tickets"] = [Tickets],
        ["vw_TicketsHistorial"] = [Tickets],
        ["vw_Conversaciones"] = [Conversaciones],
        ["vw_ConversacionesMensajes"] = [Conversaciones],
        ["vw_Encuestas"] = [Conversaciones, Tickets],
        ["vw_PartesHoras"] = [PartesHoras],
    };

    // ---- Instancia: las áreas del usuario que pregunta -----------------------------------------------------------------

    private readonly HashSet<string> _areas;
    /// <summary>Rutas visibles normalizadas; null = todas (superadministrador).</summary>
    private readonly HashSet<string>? _rutas;

    private ConsultasIaAccesos(IEnumerable<string> areas, HashSet<string>? rutas)
    {
        _areas = new HashSet<string>(areas, StringComparer.Ordinal) { General };
        _rutas = rutas;
    }

    /// <summary>Todas las áreas y pantallas (superadministrador).</summary>
    public static ConsultasIaAccesos Todas { get; } = new(PantallasPorArea.Keys, null);

    /// <summary>
    /// Las áreas de las pantallas que el usuario ve en su menú. Cada pantalla cuenta para el prefijo más largo que la abarca:
    /// ver solo /ventas/cobranzas habilita Cobranzas, no todo Ventas.
    /// </summary>
    public static ConsultasIaAccesos DesdeRutas(IEnumerable<string> rutasVisibles)
    {
        var areas = new HashSet<string>(StringComparer.Ordinal);
        var rutas = new HashSet<string>(rutasVisibles.Select(Normalizar).Where(r => r.Length > 1), StringComparer.Ordinal);
        foreach (var ruta in rutas)
        {
            var prefijo = PantallasPorArea.Values.SelectMany(p => p)
                .Where(p => ruta == p || ruta.StartsWith(p + "/", StringComparison.Ordinal))
                .OrderByDescending(p => p.Length)
                .FirstOrDefault();
            if (prefijo is null) continue;
            foreach (var a in PantallasPorArea.Where(a => a.Value.Contains(prefijo)))
                areas.Add(a.Key);
        }
        return new(areas, rutas);
    }

    /// <summary>¿Ve el usuario esa pantalla (o una dentro de ella)? Es el permiso de las acciones de Alfi.</summary>
    public bool PuedeRuta(string ruta)
    {
        if (_rutas is null || string.IsNullOrWhiteSpace(ruta)) return true;
        var r = Normalizar(ruta);
        return _rutas.Any(v => v == r || v.StartsWith(r + "/", StringComparison.Ordinal));
    }

    public IReadOnlySet<string> Areas => _areas;

    public bool PuedeHerramienta(string? nombre) =>
        nombre is not null && AreasPorHerramienta.TryGetValue(nombre, out var areas) && areas.Any(_areas.Contains);

    public bool PuedeVista(string vista)
    {
        var v = vista.StartsWith("dir.", StringComparison.OrdinalIgnoreCase) ? vista[4..] : vista;
        return AreasPorVista.TryGetValue(v, out var areas) && areas.Any(_areas.Contains);
    }

    /// <summary>Áreas que el usuario NO tiene, para que la IA sepa qué contestar si se las piden.</summary>
    public IReadOnlyList<string> AreasSinPermiso() => PantallasPorArea.Keys.Where(a => !_areas.Contains(a)).ToList();

    private static string Normalizar(string? ruta)
    {
        var r = (ruta ?? string.Empty).Trim().ToLowerInvariant();
        var corte = r.IndexOfAny(['?', '#']);
        if (corte >= 0) r = r[..corte];
        if (!r.StartsWith('/')) r = "/" + r;
        return r.TrimEnd('/') is { Length: > 0 } t ? t : "/";
    }
}
