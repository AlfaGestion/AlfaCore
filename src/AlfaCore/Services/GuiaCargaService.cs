using System.Globalization;
using AlfaCore.Common;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public interface IGuiaCargaService
{
    Task<GuiaContexto> GetContextoAsync(CancellationToken ct = default);
    Task<GuiaPagina> ListarAsync(GuiaFiltro filtro, CancellationToken ct = default);
    Task<GuiaPendientes> PendientesAsync(GuiaFiltroPendientes filtro, CancellationToken ct = default);
    Task<GuiaDetalle> VerAsync(string guia, CancellationToken ct = default);
    /// <summary>Busca un comprobante repartible, esté o no pendiente; informa en qué guía abierta está.</summary>
    Task<GuiaComprobante> BuscarComprobanteAsync(string tc, string comprobante, CancellationToken ct = default);
    Task<GuiaResultado> GrabarAsync(GuiaBorrador borrador, Guid operacion, CancellationToken ct = default);
    /// <summary>Suma comprobantes a una guía abierta: entran todos o ninguno.</summary>
    Task AgregarAsync(string guia, IReadOnlyList<GuiaComprobanteClave> comprobantes, bool moverDeOtraGuia, CancellationToken ct = default);
    /// <summary>Pasa comprobantes de la guía a otra guía abierta.</summary>
    Task MoverAsync(string guia, IReadOnlyList<GuiaComprobanteClave> comprobantes, string destino, CancellationToken ct = default);
    /// <summary>Saca comprobantes de la guía y los deja pendientes; con <paramref name="zona"/> además les cambia la zona.</summary>
    Task QuitarAsync(string guia, IReadOnlyList<GuiaComprobanteClave> comprobantes, string? zona, CancellationToken ct = default);
    /// <summary>Cambia la zona de comprobantes pendientes (todavía sin guía).</summary>
    Task CambiarZonaAsync(IReadOnlyList<GuiaComprobanteClave> comprobantes, string zona, CancellationToken ct = default);
    /// <summary>Otra guía sin finalizar del chofer (solo transporte de combustibles), o vacío.</summary>
    Task<string> OtraGuiaAbiertaAsync(string chofer, CancellationToken ct = default);
    Task FinalizarAsync(string guia, CancellationToken ct = default);
    Task AnularAsync(string guia, CancellationToken ct = default);
    /// <summary>Reportes de la guía; <paramref name="sinFechaDeGuia"/> saca de la cuenta corriente los comprobantes de la fecha del reparto.</summary>
    Task<GuiaArchivo> ReporteAsync(string guia, GuiaReporte reportes, bool sinFechaDeGuia, bool pdf, CancellationToken ct = default);
}

/// <summary>
/// «Guía de Carga» (D8519, V_MV_Reparto / v_mv_Reparto.frm) en la web, sobre las mismas tablas: la guía es un MV_VIAJES (TC 'VJ') y sus
/// comprobantes, renglones de MV_APLICACION. V_MV_CPTE.IdReparto dice cómo está cada comprobante: -1 pendiente de reparto, -2 en una guía.
/// Al entrar en una guía descarga el stock que todavía no se había descargado, con la fecha del reparto.
/// Diferencias con el legacy: se graba todo en una transacción; las entregas parciales se aplican con el número del comprobante (el legacy
/// grababa "&gt; 0001..." y no se podían volver a leer) y el comprobante sigue pendiente hasta que se repartió todo.
/// </summary>
public sealed class GuiaCargaService(ISessionService sessions, IAppUserSessionService users, IPermissionService permissions, IAppEventService events,
    IStockComprobanteService stock) : LogisticaEjecutor(sessions, users, permissions, events), IGuiaCargaService
{
    internal const string MenuKey = "D010180-GUIAS";
    private const string Tc = GuiaCargaCalculo.Tc;
    private const string Proceso = "AlfaCore: guía de carga";
    private const int MaximoPendientes = 1500;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private Task<T> Correr<T>(string accion, Func<SqlConnection, Task<T>> f, CancellationToken ct) => EjecutarAsync(MenuKey, accion, f, ct);

    private Task Transaccion(string accion, Func<SqlConnection, SqlTransaction, Task> f, CancellationToken ct) => Correr(accion, async cn =>
    {
        await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(ct);
        await f(cn, tx);
        await tx.CommitAsync(ct);
        return true;
    }, ct);

    // ── Configuración ───────────────────────────────────────────────────────────────────────────

    private sealed class Config
    {
        public Dictionary<string, string> Valores { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        private string Valor(string clave) => Valores.GetValueOrDefault(clave, "");
        private bool Si(string clave) => Valor(clave).Equals("SI", StringComparison.OrdinalIgnoreCase);
        public bool Combustibles => Si("TRANSPORTECOMBUSTIBLES");
        public bool NotasDeCredito => Si("INCLUIRENREPARTONC");
        public bool Parciales => Si("INCLUIRENTREGAPARCIALENREPARTO");
        public bool StockPorReparto => Si("DESCARGASTOCKXREPARTO");
        public bool UnidadPorRazonSocial => Si("RAZONSOCIALPORUNEG");
        public bool BultosPorCantidad => Valor("UNIDADDEMEDIDA_BL").Length == 0;
        public DateTime? OperativaDesde => Fecha("FECHAOPERDESDE");
        public DateTime? OperativaHasta => Fecha("FECHAOPERHASTA");
        public DateTime? CierreStock => Fecha("CIERRESTOCK");
        private DateTime? Fecha(string clave) => DateTime.TryParse(Valor(clave), CultureInfo.GetCultureInfo("es-AR"), DateTimeStyles.None, out var f) && f.Year > 1900 ? f : null;
    }

    private static async Task<Config> LeerConfigAsync(SqlConnection cn, SqlTransaction? tx, CancellationToken ct) => new()
    {
        Valores = (await cn.QueryAsync<(string Clave, string Valor)>(Cmd("""
            SELECT UPPER(LTRIM(RTRIM(CLAVE))), LTRIM(RTRIM(ISNULL(VALOR,''))) FROM dbo.TA_CONFIGURACION
            WHERE UPPER(LTRIM(RTRIM(CLAVE))) IN ('TRANSPORTECOMBUSTIBLES','INCLUIRENREPARTONC','INCLUIRENTREGAPARCIALENREPARTO','DESCARGASTOCKXREPARTO',
                'RAZONSOCIALPORUNEG','UNIDADDEMEDIDA_BL','FECHAOPERDESDE','FECHAOPERHASTA','CIERRESTOCK');
            """, null, tx, ct))).GroupBy(x => x.Clave).ToDictionary(g => g.Key, g => g.First().Valor, StringComparer.OrdinalIgnoreCase)
    };

    private async Task<string> UnidadUsuarioAsync(SqlConnection cn, SqlTransaction? tx, CancellationToken ct)
        => await cn.ExecuteScalarAsync<string?>(Cmd("SELECT TOP (1) LTRIM(RTRIM(ISNULL(UNEGOCIO,''))) FROM dbo.TA_USUARIOS WHERE UPPER(LTRIM(RTRIM(NOMBRE))) = UPPER(@u);",
            new { u = Usuario }, tx, ct)) ?? throw Regla("Tu usuario no está definido en la base activa.");

    public Task<GuiaContexto> GetContextoAsync(CancellationToken ct = default) => Correr("Contexto", async cn =>
    {
        var cfg = await LeerConfigAsync(cn, null, ct);
        var unidad = await UnidadUsuarioAsync(cn, null, ct);
        using var g = await cn.QueryMultipleAsync(Cmd("""
            SELECT LTRIM(RTRIM(CODIGO)) Codigo, LTRIM(RTRIM(ISNULL(APELLIDO,''))) Apellido, LTRIM(RTRIM(ISNULL(NOMBRES,''))) Nombres, ACTIVO Activo
            FROM dbo.MA_CHOFERES ORDER BY APELLIDO, NOMBRES;
            SELECT LTRIM(RTRIM(PATENTE)) Patente, LTRIM(RTRIM(ISNULL(MODELO,''))) Modelo, ISNULL(CAP_KILOS,0) CapKilos, ISNULL(CAP_M3,0) CapM3
            FROM dbo.MA_VEHICULOS ORDER BY PATENTE;
            SELECT LTRIM(RTRIM(Codigo)) Codigo, LTRIM(RTRIM(ISNULL(DESCRIPCION,''))) Descripcion FROM dbo.V_TA_UnidadNegocio ORDER BY Codigo;
            SELECT LTRIM(RTRIM(IdVendedor)) Codigo, LTRIM(RTRIM(Nombre)) Descripcion FROM dbo.V_TA_VENDEDORES ORDER BY Nombre;
            SELECT LTRIM(RTRIM(ZONA)) FROM dbo.MA_CUENTASADIC WHERE LTRIM(RTRIM(ISNULL(ZONA,''))) <> '' GROUP BY LTRIM(RTRIM(ZONA)) ORDER BY 1;
            """, null, null, ct));
        var c = new GuiaContexto
        {
            Unidad = cfg.UnidadPorRazonSocial ? "" : unidad, Combustibles = cfg.Combustibles, BultosPorCantidad = cfg.BultosPorCantidad,
            Choferes = (await g.ReadAsync<GuiaChofer>()).ToList(), Vehiculos = (await g.ReadAsync<GuiaVehiculo>()).ToList(),
            Unidades = (await g.ReadAsync<LogisticaOpcion>()).ToList(), Vendedores = (await g.ReadAsync<LogisticaOpcion>()).ToList(),
            Zonas = (await g.ReadAsync<string>()).ToList()
        };
        var tal = await TalonarioAsync(cn, null, unidad, ct);
        if (tal is null) c.Aviso = $"Falta el comprobante {Tc} (guía de carga) en la tabla de comprobantes de venta: sin él no se puede numerar una guía.";
        else c.ProximoNumero = Armar(tal.Sucursal, await ProximoAsync(cn, null, tal, ct));
        return c;
    }, ct);

    // ── Numeración ──────────────────────────────────────────────────────────────────────────────

    private sealed class Talonario { public string Codigo { get; set; } = ""; public int Id { get; set; } public int Sucursal { get; set; } public int? Ultimo { get; set; } }
    private static string Armar(int sucursal, int numero) => sucursal.ToString("0000", Inv) + numero.ToString("00000000", Inv) + GuiaCargaCalculo.Letra;

    private static async Task<Talonario?> TalonarioAsync(SqlConnection cn, SqlTransaction? tx, string unidad, CancellationToken ct)
        => await cn.QueryFirstOrDefaultAsync<Talonario>(Cmd($"""
            SELECT TOP (1) CODIGO Codigo, ISNULL(TALONARIO,0) Id, ISNULL(X_SUC_DEFAULT,1) Sucursal, X_ULTIMO_NRO Ultimo FROM dbo.V_TA_CPTE {(tx is null ? "" : "WITH (UPDLOCK, HOLDLOCK)")}
            WHERE LTRIM(RTRIM(CODIGO)) = @Tc AND LTRIM(RTRIM(ISNULL(UNEGOCIO,''))) IN ('',@unidad)
            ORDER BY CASE WHEN LTRIM(RTRIM(ISNULL(UNEGOCIO,''))) = @unidad THEN 0 ELSE 1 END, ISNULL(TALONARIO,0);
            """, new { Tc, unidad }, tx, ct))
           ?? await cn.QueryFirstOrDefaultAsync<Talonario>(Cmd("SELECT TOP (1) CODIGO Codigo, ISNULL(TALONARIO,0) Id, ISNULL(X_SUC_DEFAULT,1) Sucursal, X_ULTIMO_NRO Ultimo FROM dbo.V_TA_CPTE WHERE LTRIM(RTRIM(CODIGO)) = @Tc ORDER BY ISNULL(TALONARIO,0);",
               new { Tc }, tx, ct));

    /// <summary>X_ULTIMO_NRO guarda el próximo número; si quedó atrasado manda el último usado + 1.</summary>
    private static async Task<int> ProximoAsync(SqlConnection cn, SqlTransaction? tx, Talonario t, CancellationToken ct)
    {
        var sucursal = t.Sucursal.ToString("0000", Inv);
        var usado = await cn.ExecuteScalarAsync<int?>(Cmd("""
            SELECT MAX(n) FROM (
                SELECT CASE WHEN SUBSTRING(IDCOMPROBANTE,5,8) NOT LIKE '%[^0-9]%' THEN CONVERT(int, SUBSTRING(IDCOMPROBANTE,5,8)) END n
                FROM dbo.MV_VIAJES WHERE TC = @Tc AND IDCOMPROBANTE LIKE @patron
                UNION ALL
                SELECT CASE WHEN LTRIM(RTRIM(NUMERO)) NOT LIKE '%[^0-9]%' AND LTRIM(RTRIM(NUMERO)) <> '' THEN CONVERT(int, NUMERO) END
                FROM dbo.V_MV_CTROL_CPTE WHERE TC = @Tc AND SUCURSAL = @sucursal AND LETRA = @letra) x;
            """, new { Tc, sucursal, letra = GuiaCargaCalculo.Letra, patron = sucursal + "________" + GuiaCargaCalculo.Letra }, tx, ct));
        return StockMovimientosCalculo.ProximoNumero(t.Ultimo, usado);
    }

    private async Task<string> NumerarAsync(SqlConnection cn, SqlTransaction tx, CancellationToken ct)
    {
        var t = await TalonarioAsync(cn, tx, await UnidadUsuarioAsync(cn, tx, ct), ct)
            ?? throw Regla($"Falta el comprobante {Tc} (guía de carga) en la tabla de comprobantes de venta.");
        var numero = await ProximoAsync(cn, tx, t, ct);
        await cn.ExecuteAsync(Cmd("""
            UPDATE dbo.V_TA_CPTE SET X_ULTIMO_NRO = @siguiente WHERE CODIGO = @Codigo AND ISNULL(TALONARIO,0) = @Id;
            INSERT INTO dbo.V_MV_CTROL_CPTE (TC, SUCURSAL, NUMERO, LETRA) VALUES (@Tc, @sucursal, @numero, @letra);
            """, new { t.Codigo, t.Id, siguiente = numero + 1, Tc, sucursal = t.Sucursal.ToString("0000", Inv), numero = numero.ToString("00000000", Inv), letra = GuiaCargaCalculo.Letra }, tx, ct));
        return Armar(t.Sucursal, numero);
    }

    // ── Listado de guías ────────────────────────────────────────────────────────────────────────

    private const string ColumnasGuia = """
        LTRIM(RTRIM(v.IDCOMPROBANTE)) Comprobante, v.FECHA Fecha, LTRIM(RTRIM(ISNULL(v.CHOFER,''))) Chofer, LTRIM(RTRIM(ISNULL(v.NOMBRE_CHOFER,''))) NombreChofer,
        LTRIM(RTRIM(ISNULL(v.VEHICULO,''))) Vehiculo, LTRIM(RTRIM(ISNULL(v.PRECINTO,''))) Precinto, LTRIM(RTRIM(ISNULL(v.OBSERVACIONES,''))) Observaciones,
        v.FECHA_FINALIZACION Finalizacion, v.ANULADO Anulada, ISNULL(v.TOTAL_KILOS,0) Kilos, ISNULL(v.TOTAL_BULTOS,0) Bultos, ISNULL(v.TOTAL_M3,0) M3
        """;

    public Task<GuiaPagina> ListarAsync(GuiaFiltro f, CancellationToken ct = default) => Correr("Listar", async cn =>
    {
        var where = new List<string> { "v.TC = @Tc" };
        if (f.Desde is not null) where.Add("v.FECHA >= @desde");
        if (f.Hasta is not null) where.Add("v.FECHA < @hasta");
        where.Add(f.Estado switch
        {
            "abiertas" => "v.ANULADO = 0 AND v.FECHA_FINALIZACION IS NULL",
            "finalizadas" => "v.ANULADO = 0 AND v.FECHA_FINALIZACION IS NOT NULL",
            "anuladas" => "v.ANULADO = 1",
            _ => "1 = 1"
        });
        if (f.Chofer.Length > 0) where.Add("LTRIM(RTRIM(ISNULL(v.CHOFER,''))) = @Chofer");
        if (f.Vehiculo.Length > 0) where.Add("LTRIM(RTRIM(ISNULL(v.VEHICULO,''))) = @Vehiculo");
        var texto = f.Texto.Trim();
        // El texto busca en la guía y en los comprobantes que lleva.
        if (texto.Length > 0) where.Add("""
            (v.IDCOMPROBANTE LIKE @texto OR v.NOMBRE_CHOFER LIKE @texto OR v.OBSERVACIONES LIKE @texto OR v.PRECINTO LIKE @texto OR v.VEHICULO LIKE @texto
             OR EXISTS (SELECT 1 FROM dbo.MV_APLICACION a WHERE a.TC = @Tc AND a.IDComprobante = v.IDCOMPROBANTE AND a.IDComprobante_Origen LIKE @texto))
            """);
        var condicion = string.Join(" AND ", where);
        var p = new
        {
            Tc, desde = f.Desde?.Date, hasta = f.Hasta?.Date.AddDays(1), f.Chofer, f.Vehiculo, texto = $"%{texto.Replace("-", "").Replace(" ", "%")}%",
            primero = (Math.Max(1, f.Pagina) - 1) * f.TamanoPagina, ultimo = Math.Max(1, f.Pagina) * f.TamanoPagina
        };
        var total = await cn.ExecuteScalarAsync<int>(Cmd($"SELECT COUNT(*) FROM dbo.MV_VIAJES v WHERE {condicion};", p, null, ct));
        var filas = (await cn.QueryAsync<GuiaResumen>(Cmd($"""
            SELECT x.*, ISNULL(a.Cantidad,0) Cantidad, ISNULL(a.Importe,0) Importe
            FROM (SELECT {ColumnasGuia}, ROW_NUMBER() OVER (ORDER BY v.FECHA DESC, v.IDCOMPROBANTE DESC) Orden FROM dbo.MV_VIAJES v WHERE {condicion}) x
            OUTER APPLY (SELECT COUNT(*) Cantidad, SUM(d.Importe) Importe
                         FROM (SELECT MAX(CASE WHEN TCO_ORIGEN IN ('NC','NCFP') THEN -ISNULL(IMPORTE,0) ELSE ISNULL(IMPORTE,0) END) Importe
                               FROM dbo.MV_APLICACION WHERE TC = @Tc AND IDComprobante = x.Comprobante GROUP BY TCO_ORIGEN, IDComprobante_Origen) d) a
            WHERE x.Orden > @primero AND x.Orden <= @ultimo ORDER BY x.Orden;
            """, p, null, ct))).ToList();
        if (filas.Count > 0 && await ExisteTablaAsync(cn, null, "ALFACORE_LOGISTICA_SEGUIMIENTO_ENTREGA", ct))
        {
            var repartos = (await cn.QueryAsync<(string Guia, bool Termino, int Paradas, int Hechas, int Sin)>(Cmd("""
                SELECT s.IdComprobante, CONVERT(bit, CASE WHEN s.Fin IS NULL THEN 0 ELSE 1 END), COUNT(*), ISNULL(SUM(CASE WHEN e.Estado <> '' THEN 1 ELSE 0 END),0), ISNULL(SUM(CASE WHEN e.Estado = 'N' THEN 1 ELSE 0 END),0)
                FROM dbo.ALFACORE_LOGISTICA_SEGUIMIENTO s JOIN dbo.ALFACORE_LOGISTICA_RECORRIDO_PARADA p ON p.IdComprobante = s.IdComprobante
                LEFT JOIN dbo.ALFACORE_LOGISTICA_SEGUIMIENTO_ENTREGA e ON e.IdComprobante = p.IdComprobante AND e.Cuenta = p.Cuenta AND e.ClaveDomicilio = p.ClaveDomicilio
                WHERE s.IdComprobante IN @ids AND s.Inicio IS NOT NULL GROUP BY s.IdComprobante, s.Fin;
                """, new { ids = filas.Select(x => x.Comprobante).ToList() }, null, ct))).ToDictionary(x => x.Guia);
            foreach (var x in filas.Where(x => !x.Anulada))
                if (repartos.TryGetValue(x.Comprobante, out var s))
                    x.Reparto = $"{(s.Termino ? "Reparto terminado" : "En reparto")} · {s.Hechas} de {s.Paradas}{(s.Sin > 0 ? $" · {s.Sin} sin entregar" : "")}";
        }
        return new GuiaPagina(filas, total, Math.Max(1, f.Pagina), Math.Max(1, (int)Math.Ceiling(total / (double)f.TamanoPagina)));
    }, ct);

    // ── Pendientes ──────────────────────────────────────────────────────────────────────────────

    // Cabecera de un comprobante de ventas, como la muestra el reparto.
    // La entrega es FECHAESTINICIO, como en Alfa Gestión; si falta (carga de AlfaCore anterior al 26/12/2026), la fecha del comprobante.
    private const string FechaDeEntrega = "ISNULL(c.FECHAESTINICIO, c.FECHA)";
    private const string ColumnasCpte = $"""
        LTRIM(RTRIM(c.TC)) Tc, LTRIM(RTRIM(c.IDCOMPROBANTE)) Comprobante, c.FECHA Fecha, {FechaDeEntrega} Entrega, LTRIM(RTRIM(ISNULL(c.CUENTA,''))) Cuenta,
        LTRIM(RTRIM(ISNULL(c.NOMBRE,''))) Nombre, LTRIM(RTRIM(ISNULL(c.DOMICILIO,''))) Domicilio, LTRIM(RTRIM(ISNULL(c.LOCALIDAD,''))) Localidad,
        LTRIM(RTRIM(ISNULL(c.IdPalm,''))) Zona, LTRIM(RTRIM(ISNULL(c.IdVendedor,''))) Vendedor, LTRIM(RTRIM(ISNULL(c.IdDeposito,''))) Deposito,
        LTRIM(RTRIM(ISNULL(c.UNEGOCIO_DESTINO,''))) Destino, ISNULL(cv.Descripcion,'') Condicion,
        ISNULL(c.KG,0) Kilos, ISNULL(c.BL,0) Bultos, ISNULL(c.M3,0) M3, ISNULL(c.IMPORTE,0) Importe,
        ISNULL((SELECT SUM(ABS(i.CANTIDAD)) FROM dbo.V_MV_CPTEINSUMOS i WHERE i.TC = c.TC AND i.IDCOMPROBANTE = c.IDCOMPROBANTE),0) Cantidad
        """;
    private const string TablasCpte = "dbo.V_MV_CPTE c LEFT JOIN dbo.V_TA_Cpra_Vta cv ON cv.IDCond_Cpra_Vta = c.IDCOND_CPRA_VTA";

    public Task<GuiaPendientes> PendientesAsync(GuiaFiltroPendientes f, CancellationToken ct = default) => Correr("Pendientes", async cn =>
    {
        var cfg = await LeerConfigAsync(cn, null, ct);
        var notas = cfg.Combustibles && f.NotasDePedido;
        var where = new List<string> { "ISNULL(c.ANULADA,0) = 0", "ISNULL(c.IDCOMPLEMENTO,0) = 0", "EXISTS (SELECT 1 FROM dbo.MA_CUENTASADIC m WHERE m.CODIGO = c.CUENTA)" };
        where.Add(notas
            ? "c.TC = 'NP' AND ISNULL(c.IdReparto,0) <> -2 AND EXISTS (SELECT 1 FROM dbo.V_NP_Pendientes p WHERE p.TC = c.TC AND p.IDCOMPROBANTE = c.IDCOMPROBANTE)"
            : "c.IdReparto = -1 AND c.TC IN @tipos");
        if (f.Desde is not null) where.Add($"{FechaDeEntrega} >= @desde");
        if (f.Hasta is not null) where.Add($"{FechaDeEntrega} < @hasta");
        if (f.Chofer.Length > 0) where.Add("LTRIM(RTRIM(ISNULL(c.CHOFER,''))) = @Chofer");
        if (f.Unidad.Length > 0) where.Add("LTRIM(RTRIM(ISNULL(c.UNEGOCIO,''))) = @Unidad");
        if (f.Vendedores.Count > 0) where.Add("LTRIM(RTRIM(ISNULL(c.IdVendedor,''))) IN @Vendedores");
        var zona = f.Zona.Trim();
        var patron = GuiaCargaCalculo.PatronZona(zona);
        if (zona.Length > 0) where.Add(patron is null ? "LTRIM(RTRIM(ISNULL(c.IdPalm,''))) = @zona" : "c.IdPalm LIKE @patron");
        var texto = f.Texto.Trim();
        if (texto.Length > 0) where.Add("(c.IDCOMPROBANTE LIKE @numero OR c.NOMBRE LIKE @texto OR c.CUENTA LIKE @texto OR c.DOMICILIO LIKE @texto OR c.LOCALIDAD LIKE @texto)");
        var filas = (await cn.QueryAsync<GuiaComprobante>(Cmd($"""
            SELECT TOP ({MaximoPendientes + 1}) {ColumnasCpte} FROM {TablasCpte}
            WHERE {string.Join(" AND ", where)} ORDER BY c.IdPalm, c.FECHA, c.IDCOMPROBANTE;
            """, new
        {
            tipos = GuiaCargaCalculo.TiposPendientes(cfg.NotasDeCredito), desde = f.Desde?.Date, hasta = f.Hasta?.Date.AddDays(1), f.Chofer, f.Unidad, f.Vendedores,
            zona, patron, texto = $"%{texto.Replace(' ', '%')}%", numero = $"%{texto.Replace("-", "").Replace(" ", "")}%"
        }, null, ct, 120))).ToList();
        var truncado = filas.Count > MaximoPendientes;
        if (truncado) filas.RemoveAt(filas.Count - 1);
        await CargarSaldosAsync(cn, filas, ct);
        if (cfg.Parciales && !notas) filas = await SumarParcialesAsync(cn, null, filas, ct);

        var zonas = (await cn.QueryAsync<GuiaZonaPendiente>(Cmd("""
            SELECT LTRIM(RTRIM(IdPalm)) Zona, COUNT(*) Cantidad FROM dbo.V_MV_CPTE
            WHERE IdReparto = -1 AND TC IN @tipos AND ISNULL(ANULADA,0) = 0 AND LTRIM(RTRIM(ISNULL(IdPalm,''))) <> ''
            GROUP BY LTRIM(RTRIM(IdPalm)) ORDER BY 1;
            """, new { tipos = GuiaCargaCalculo.TiposRepartibles }, null, ct))).ToList();
        return new GuiaPendientes(filas, zonas, truncado);
    }, ct);

    /// <summary>Saldo e importe en cuenta corriente, para el estado Pago / Pago parcial / Impago. En lotes para no recorrer la vista entera por comprobante.</summary>
    private static async Task CargarSaldosAsync(SqlConnection cn, IReadOnlyList<GuiaComprobante> filas, CancellationToken ct)
    {
        foreach (var lote in filas.Where(f => !f.Compra && f.Tc is not ("RM" or "NP")).Select(f => f.Cuenta).Distinct().Chunk(500))
        {
            var saldos = (await cn.QueryAsync<(string Tc, string Comprobante, decimal Saldo, decimal Importe)>(Cmd("""
                SELECT LTRIM(RTRIM(TC)), SUCURSAL + NUMERO + LETRA, SUM(ISNULL(SALDO,0)), SUM(ISNULL(IMPORTE,0)) FROM dbo.VE_CPTES_SALDOS_TODOS
                WHERE CUENTA IN @cuentas GROUP BY TC, SUCURSAL, NUMERO, LETRA;
                """, new { cuentas = lote }, null, ct, 120))).GroupBy(s => (s.Tc, s.Comprobante)).ToDictionary(g => g.Key, g => g.First());
            var cuentas = lote.ToHashSet();
            foreach (var f in filas.Where(f => cuentas.Contains(f.Cuenta)))
                if (saldos.TryGetValue((f.Tc, f.Comprobante), out var s)) { f.Saldo = s.Saldo; f.SaldoImporte = s.Importe; }
        }
    }

    private sealed class FilaParcial
    {
        public string Tc { get; set; } = ""; public string Comprobante { get; set; } = ""; public int Complemento { get; set; } public DateTime Fecha { get; set; }
        public decimal Cantidad { get; set; } public decimal Kilos { get; set; } public decimal Bultos { get; set; } public decimal M3 { get; set; }
    }

    /// <summary>
    /// Entregas parciales (IncluirEntregaParcialEnReparto): cada complemento de V_MV_STOCK que todavía no salió en ninguna guía. El legacy
    /// las lista una vez por artículo y sin mirar el tipo; acá va una fila por entrega, debajo de su comprobante.
    /// </summary>
    private static async Task<List<GuiaComprobante>> SumarParcialesAsync(SqlConnection cn, SqlTransaction? tx, List<GuiaComprobante> filas, CancellationToken ct)
    {
        var parciales = new List<FilaParcial>();
        foreach (var lote in filas.Select(f => f.Comprobante).Distinct().Chunk(1000))
            parciales.AddRange(await cn.QueryAsync<FilaParcial>(Cmd("""
                SELECT LTRIM(RTRIM(s.TC)) Tc, LTRIM(RTRIM(s.IDCOMPROBANTE)) Comprobante, s.IDCOMPLEMENTO Complemento, MAX(s.FECHA) Fecha, ABS(SUM(s.Cantidad)) Cantidad,
                       ABS(SUM(ISNULL(s.CANT_KG,0))) Kilos, ABS(SUM(ISNULL(s.CANT_BL,0))) Bultos, ABS(SUM(ISNULL(s.CANT_M3,0))) M3
                FROM dbo.V_MV_STOCK s
                WHERE s.IDCOMPROBANTE IN @lote AND ISNULL(s.Anulado,0) = 0
                  AND NOT EXISTS (SELECT 1 FROM dbo.MV_APLICACION a WHERE a.TC = @Tc AND a.TCO_ORIGEN = s.TC AND a.IDComprobante_Origen = s.IDCOMPROBANTE AND a.IDCOMPLEMENTO_ORIGEN = s.IDCOMPLEMENTO)
                GROUP BY s.TC, s.IDCOMPROBANTE, s.IDCOMPLEMENTO
                HAVING MAX(CASE WHEN ISNULL(s.ControladoPor,'') LIKE 'VJ %' THEN 1 ELSE 0 END) = 0;
                """, new { lote, Tc }, tx, ct)));
        var porCpte = parciales.ToLookup(p => (p.Tc, p.Comprobante));
        var salida = new List<GuiaComprobante>(filas.Count + parciales.Count);
        foreach (var f in filas)
        {
            var suyos = porCpte[(f.Tc, f.Comprobante)].OrderBy(p => p.Complemento).ToList();
            f.TieneParciales = suyos.Count > 0;
            salida.Add(f);
            salida.AddRange(suyos.Select(p => new GuiaComprobante
            {
                Tc = f.Tc, Comprobante = f.Comprobante, Complemento = p.Complemento, Parcial = true, Fecha = f.Fecha, Entrega = p.Fecha, Cuenta = f.Cuenta, Nombre = f.Nombre,
                Domicilio = f.Domicilio, Localidad = f.Localidad, Zona = f.Zona, Vendedor = f.Vendedor, Deposito = f.Deposito, Destino = f.Destino, Condicion = f.Condicion,
                Cantidad = p.Cantidad, Kilos = p.Kilos, Bultos = p.Bultos, M3 = p.M3, Importe = f.Importe, Saldo = f.Saldo, SaldoImporte = f.SaldoImporte
            }));
        }
        return salida;
    }

    // ── Ver ─────────────────────────────────────────────────────────────────────────────────────

    public Task<GuiaDetalle> VerAsync(string guia, CancellationToken ct = default) => Correr("Ver", cn => LeerAsync(cn, guia, ct), ct);

    internal static async Task<GuiaDetalle> LeerAsync(SqlConnection cn, string guia, CancellationToken ct)
    {
        var d = await cn.QueryFirstOrDefaultAsync<GuiaDetalle>(Cmd($"""
            SELECT {ColumnasGuia}, ISNULL(m.CAP_KILOS,0) CapKilos, ISNULL(m.CAP_M3,0) CapM3
            FROM dbo.MV_VIAJES v LEFT JOIN dbo.MA_VEHICULOS m ON m.PATENTE = v.VEHICULO WHERE v.TC = @Tc AND v.IDCOMPROBANTE = @guia;
            """, new { Tc, guia }, null, ct)) ?? throw Regla($"La guía {GuiaCargaCalculo.Numero(guia)} no existe.");
        var cfg = await LeerConfigAsync(cn, null, ct);
        // El número del comprobante se arma con sucursal + número + letra, como el legacy: IDComprobante_Origen puede faltar en datos viejos.
        var filas = (await cn.QueryAsync<GuiaComprobante>(Cmd($"""
            SELECT {ColumnasCpte}, a.Complemento, CONVERT(bit, CASE WHEN a.Complemento > 0 OR (@parciales = 1 AND (c.IdReparto = -1 OR EXISTS (SELECT 1 FROM dbo.V_MV_STOCK o WHERE o.TC = c.TC AND o.IDCOMPROBANTE = c.IDCOMPROBANTE AND o.IDCOMPLEMENTO > 0))) THEN 1 ELSE 0 END) Parcial
            FROM (SELECT DISTINCT TCO_ORIGEN, SUCURSAL_ORIGEN + NUMERO_ORIGEN + LETRA_ORIGEN Numero, IDCOMPLEMENTO_ORIGEN Complemento
                  FROM dbo.MV_APLICACION WHERE TC = @Tc AND SUCURSAL + NUMERO + LETRA = @guia AND SUCURSAL = LEFT(@guia,4) AND NUMERO = SUBSTRING(@guia,5,8)) a
            JOIN {TablasCpte} ON c.TC = a.TCO_ORIGEN AND c.IDCOMPROBANTE = a.Numero AND ISNULL(c.IDCOMPLEMENTO,0) = 0
            ORDER BY c.IdPalm, c.FECHA, c.IDCOMPROBANTE, a.Complemento;
            """, new { Tc, guia, parciales = cfg.Parciales }, null, ct))).ToList();

        // Lo que salió en cada entrega, según el stock.
        var salidas = (await cn.QueryAsync<FilaParcial>(Cmd("""
            SELECT LTRIM(RTRIM(s.TC)) Tc, LTRIM(RTRIM(s.IDCOMPROBANTE)) Comprobante, s.IDCOMPLEMENTO Complemento, MAX(s.FECHA) Fecha, SUM(ABS(s.Cantidad)) Cantidad,
                   SUM(ABS(ISNULL(s.CANT_KG,0))) Kilos, SUM(ABS(ISNULL(s.CANT_BL,0))) Bultos, SUM(ABS(ISNULL(s.CANT_M3,0))) M3
            FROM dbo.V_MV_STOCK s
            WHERE EXISTS (SELECT 1 FROM dbo.MV_APLICACION a WHERE a.TC = @Tc AND a.SUCURSAL = LEFT(@guia,4) AND a.NUMERO = SUBSTRING(@guia,5,8) AND a.LETRA = RIGHT(@guia,1)
                          AND a.TCO_ORIGEN = s.TC AND a.SUCURSAL_ORIGEN + a.NUMERO_ORIGEN + a.LETRA_ORIGEN = s.IDCOMPROBANTE AND a.IDCOMPLEMENTO_ORIGEN = s.IDCOMPLEMENTO)
            GROUP BY s.TC, s.IDCOMPROBANTE, s.IDCOMPLEMENTO;
            """, new { Tc, guia }, null, ct))).ToDictionary(s => (s.Tc, s.Comprobante, s.Complemento));
        var repetidos = filas.GroupBy(f => (f.Tc, f.Comprobante)).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        foreach (var f in filas)
        {
            f.Parcial |= repetidos.Contains((f.Tc, f.Comprobante));
            if (!salidas.TryGetValue((f.Tc, f.Comprobante, f.Complemento), out var s)) continue;
            f.Cantidad = s.Cantidad;
            if (f.Parcial) { f.Kilos = s.Kilos; f.Bultos = s.Bultos; f.M3 = s.M3; f.Entrega = s.Fecha; }
        }
        await CargarSaldosAsync(cn, filas, ct);

        if (cfg.Combustibles)
        {
            // Transporte de combustibles: qué remito o factura cumplió cada nota de pedido, y las compras que se retiran en el viaje.
            var aplicados = (await cn.QueryAsync<(string Np, string En)>(Cmd("""
                SELECT x.SUCURSAL_ORIGEN + x.NUMERO_ORIGEN + x.LETRA_ORIGEN, LTRIM(RTRIM(x.TC)) + ' ' + x.SUCURSAL + x.NUMERO + x.LETRA
                FROM dbo.MV_APLICACION a JOIN dbo.MV_APLICACION x ON x.TCO_ORIGEN = 'NP' AND x.SUCURSAL_ORIGEN = a.SUCURSAL_ORIGEN AND x.NUMERO_ORIGEN = a.NUMERO_ORIGEN
                     AND x.LETRA_ORIGEN = a.LETRA_ORIGEN AND x.TC <> @Tc
                WHERE a.TC = @Tc AND a.TCO_ORIGEN = 'NP' AND a.SUCURSAL = LEFT(@guia,4) AND a.NUMERO = SUBSTRING(@guia,5,8) AND a.LETRA = RIGHT(@guia,1);
                """, new { Tc, guia }, null, ct))).ToLookup(x => x.Np, x => x.En);
            foreach (var f in filas.Where(f => f.Tc == "NP")) f.AplicadoEn = string.Join(", ", aplicados[f.Comprobante].Distinct());
            if (await ExisteTablaAsync(cn, null, "C_MV_CPTE", ct))
                filas.AddRange(await cn.QueryAsync<GuiaComprobante>(Cmd("""
                    SELECT LTRIM(RTRIM(c.TC)) Tc, LTRIM(RTRIM(c.IDCOMPROBANTE)) Comprobante, a.IDCOMPLEMENTO_ORIGEN Complemento, c.FECHA Fecha, LTRIM(RTRIM(c.CUENTA)) Cuenta,
                           LTRIM(RTRIM(ISNULL(c.NOMBRE,''))) Nombre, LTRIM(RTRIM(ISNULL(c.DOMICILIO,''))) Domicilio, LTRIM(RTRIM(ISNULL(c.LOCALIDAD,''))) Localidad,
                           ISNULL(c.KG,0) Kilos, ISNULL(c.BL,0) Bultos, ISNULL(c.M3,0) M3, ISNULL(c.IMPORTE,0) Importe, CONVERT(bit,1) Compra
                    FROM dbo.MV_APLICACION a JOIN dbo.C_MV_CPTE c ON c.TC = a.TCO_ORIGEN AND c.IDCOMPROBANTE = a.SUCURSAL_ORIGEN + a.NUMERO_ORIGEN + a.LETRA_ORIGEN AND c.CUENTA = a.CUENTA
                    WHERE a.TC = @Tc AND a.SUCURSAL = LEFT(@guia,4) AND a.NUMERO = SUBSTRING(@guia,5,8) AND a.LETRA = RIGHT(@guia,1);
                    """, new { Tc, guia }, null, ct)));
        }
        d.Comprobantes = filas; d.Cantidad = filas.Count;
        await GuiaRecorridoService.OrdenarAsync(cn, d, ct);
        d.Importe = GuiaCargaCalculo.Totales(filas, false).Importe;
        return d;
    }

    public Task<GuiaComprobante> BuscarComprobanteAsync(string tc, string comprobante, CancellationToken ct = default) => Correr("Buscar comprobante", async cn =>
    {
        var cfg = await LeerConfigAsync(cn, null, ct);
        ValidarTipo(tc, cfg);
        var fila = await cn.QueryFirstOrDefaultAsync<GuiaComprobante>(Cmd($"""
            SELECT {ColumnasCpte} FROM {TablasCpte} WHERE c.TC = @tc AND c.IDCOMPROBANTE = @comprobante AND ISNULL(c.IDCOMPLEMENTO,0) = 0;
            """, new { tc, comprobante }, null, ct)) ?? throw Regla($"{tc} {GuiaCargaCalculo.Numero(comprobante)}: el comprobante no existe o no está disponible para reparto.");
        if (await cn.ExecuteScalarAsync<int>(Cmd("SELECT COUNT(*) FROM dbo.V_MV_CPTE WHERE TC = @tc AND IDCOMPROBANTE = @comprobante AND ISNULL(ANULADA,0) <> 0;", new { tc, comprobante }, null, ct)) > 0)
            throw Regla($"El comprobante {tc} {GuiaCargaCalculo.Numero(comprobante)} está anulado.");
        if (await GuiaDeAsync(cn, null, tc, comprobante, 0, ct) is { } g)
        {
            if (g.Finalizacion is { } fin) throw Regla($"{tc} {GuiaCargaCalculo.Numero(comprobante)} está en la guía {GuiaCargaCalculo.Numero(g.Guia)}, finalizada el {fin:dd/MM/yyyy}: no se puede modificar.");
            fila.GuiaActual = g.Guia;
        }
        await CargarSaldosAsync(cn, [fila], ct);
        return fila;
    }, ct);

    private static void ValidarTipo(string tc, Config cfg)
    {
        if (!GuiaCargaCalculo.TiposRepartibles.Contains(tc) && !(cfg.Combustibles && tc == "NP"))
            throw Regla($"Un comprobante {tc} no se reparte: usá {string.Join(", ", GuiaCargaCalculo.TiposRepartibles)}{(cfg.Combustibles ? " o NP" : "")}.");
    }

    // ── Aplicar y quitar comprobantes ───────────────────────────────────────────────────────────

    private sealed class GuiaDe { public string Guia { get; set; } = ""; public DateTime? Finalizacion { get; set; } }

    private static Task<GuiaDe?> GuiaDeAsync(SqlConnection cn, SqlTransaction? tx, string tc, string comprobante, int complemento, CancellationToken ct)
        => cn.QueryFirstOrDefaultAsync<GuiaDe?>(Cmd("""
            SELECT TOP (1) LTRIM(RTRIM(v.IDCOMPROBANTE)) Guia, v.FECHA_FINALIZACION Finalizacion FROM dbo.MV_APLICACION a
            JOIN dbo.MV_VIAJES v ON v.TC = @Tc AND v.IDCOMPROBANTE = a.SUCURSAL + a.NUMERO + a.LETRA AND v.ANULADO = 0
            WHERE a.TC = @Tc AND a.TCO_ORIGEN = @origen AND a.SUCURSAL_ORIGEN = LEFT(@comprobante,4) AND a.NUMERO_ORIGEN = SUBSTRING(@comprobante,5,8)
              AND a.LETRA_ORIGEN = RIGHT(@comprobante,1) AND a.IDCOMPLEMENTO_ORIGEN = @complemento;
            """, new { Tc, origen = tc, comprobante, complemento }, tx, ct));

    internal sealed class Cabecera { public DateTime Fecha { get; set; } public DateTime? Finalizacion { get; set; } public bool Anulado { get; set; } }

    internal static async Task<Cabecera> BloquearGuiaAsync(SqlConnection cn, SqlTransaction tx, string guia, CancellationToken ct)
    {
        var c = await cn.QueryFirstOrDefaultAsync<Cabecera>(Cmd("SELECT FECHA Fecha, FECHA_FINALIZACION Finalizacion, ANULADO Anulado FROM dbo.MV_VIAJES WITH (UPDLOCK, HOLDLOCK) WHERE TC = @Tc AND IDCOMPROBANTE = @guia;",
            new { Tc, guia }, tx, ct)) ?? throw Regla($"La guía {GuiaCargaCalculo.Numero(guia)} no existe.");
        if (c.Anulado) throw Regla($"La guía {GuiaCargaCalculo.Numero(guia)} está anulada.");
        if (c.Finalizacion is not null) throw Regla($"La guía {GuiaCargaCalculo.Numero(guia)} se encuentra finalizada: no se puede modificar.");
        return c;
    }

    private sealed class FilaCpte
    {
        public string Cuenta { get; set; } = ""; public decimal Importe { get; set; } public bool Anulada { get; set; } public string Unidad { get; set; } = "";
    }

    private async Task AplicarAsync(SqlConnection cn, SqlTransaction tx, Config cfg, string guia, DateTime fecha, GuiaComprobanteClave k, bool moverDeOtraGuia, CancellationToken ct)
    {
        var (tc, id) = (k.Tc.Trim().ToUpperInvariant(), k.Comprobante.Trim());
        var texto = $"{tc} {GuiaCargaCalculo.Numero(id)}{(k.Parcial ? $" (entrega {k.Complemento})" : "")}";
        ValidarTipo(tc, cfg);
        var c = await cn.QueryFirstOrDefaultAsync<FilaCpte>(Cmd("""
            SELECT LTRIM(RTRIM(CUENTA)) Cuenta, ISNULL(IMPORTE,0) Importe, CONVERT(bit,ISNULL(ANULADA,0)) Anulada, LTRIM(RTRIM(ISNULL(UNEGOCIO,''))) Unidad
            FROM dbo.V_MV_CPTE WITH (UPDLOCK, HOLDLOCK) WHERE TC = @tc AND IDCOMPROBANTE = @id AND ISNULL(IDCOMPLEMENTO,0) = 0;
            """, new { tc, id }, tx, ct)) ?? throw Regla($"{texto}: el comprobante no existe.");
        if (c.Anulada) throw Regla($"{texto}: el comprobante está anulado.");
        if (await GuiaDeAsync(cn, tx, tc, id, k.Complemento, ct) is { } otra)
        {
            if (otra.Guia == guia) throw Regla($"{texto}: el comprobante ya está en esta guía.");
            if (otra.Finalizacion is { } f) throw Regla($"{texto} está en la guía {GuiaCargaCalculo.Numero(otra.Guia)}, finalizada el {f:dd/MM/yyyy}: no se puede modificar.");
            if (!moverDeOtraGuia) throw Regla($"{texto} ya está en la guía {GuiaCargaCalculo.Numero(otra.Guia)}. Actualizá los pendientes.");
            await DesaplicarAsync(cn, tx, cfg, otra.Guia, k, ct);
            await ActualizarTotalesAsync(cn, tx, cfg, otra.Guia, ct);
        }

        if (tc != "NP" && !k.Parcial)
        {
            // Si el stock ya bajó al facturar (reparto sin DescargaStockxReparto) no se vuelve a descargar.
            var descargo = await stock.RegistrarAsync(cn, tc, id, c.Unidad, ct, tx, fechaReparto: fecha);
            if (descargo.Registrado) await MarcarStockAsync(cn, tx, cfg, tc, id, 0, "", GuiaCargaCalculo.Marca(guia), ct);
        }
        else
        {
            if (k.Parcial && await cn.ExecuteScalarAsync<int>(Cmd("SELECT COUNT(*) FROM dbo.V_MV_STOCK WHERE TC = @tc AND IDCOMPROBANTE = @id AND IDCOMPLEMENTO = @Complemento;", new { tc, id, k.Complemento }, tx, ct)) == 0)
                throw Regla($"{texto}: la entrega parcial ya no existe. Actualizá los pendientes.");
            await MarcarStockAsync(cn, tx, cfg, tc, id, k.Complemento, "", GuiaCargaCalculo.Marca(guia), ct);
        }

        await cn.ExecuteAsync(Cmd("""
            INSERT INTO dbo.MV_APLICACION (CUENTA, TC, SUCURSAL, NUMERO, LETRA, TCO_ORIGEN, SUCURSAL_ORIGEN, NUMERO_ORIGEN, LETRA_ORIGEN, IMPORTE, IDComprobante, IDComprobante_Origen, IDCOMPLEMENTO_ORIGEN)
            VALUES (@Cuenta, @Tc, LEFT(@guia,4), SUBSTRING(@guia,5,8), RIGHT(@guia,1), @origen, LEFT(@id,4), SUBSTRING(@id,5,8), RIGHT(@id,1), @Importe, @guia, @id, @Complemento);
            """, new { c.Cuenta, Tc, guia, origen = tc, id, c.Importe, k.Complemento }, tx, ct));
        // Una entrega parcial cierra el comprobante recién cuando se entregó todo y todas las entregas están en guías.
        var cierra = !k.Parcial || await EntregadoAsync(cn, tx, tc, id, ct);
        await cn.ExecuteAsync(Cmd("""
            UPDATE dbo.V_MV_CPTE SET FechaEntrega = @fecha, FechaEntCpte = GETDATE(), IdReparto = CASE WHEN @cierra = 1 THEN -2 ELSE -1 END WHERE TC = @tc AND IDCOMPROBANTE = @id;
            IF OBJECT_ID(N'dbo.V_MV_RESERVAS') IS NOT NULL DELETE dbo.V_MV_RESERVAS WHERE TC = @tc AND IDCOMPROBANTE = @id;
            """, new { fecha = fecha.Date, cierra, tc, id }, tx, ct));
        await ComprobanteAcciones.RegistrarAsync(cn, tx, tc, id, ComprobanteAcciones.Modificacion, Usuario, Proceso, ct, comentario: $"Asignado A {guia}", cuenta: c.Cuenta);
    }

    /// <summary>Lo pedido menos lo entregado (como el trigger FMT_V_MV_CPTE) no deja saldo y no quedan entregas sin guía.</summary>
    private static async Task<bool> EntregadoAsync(SqlConnection cn, SqlTransaction tx, string tc, string id, CancellationToken ct)
        => await cn.ExecuteScalarAsync<int>(Cmd("""
            SELECT CASE WHEN (SELECT ISNULL(SUM(ABS(i.CANTIDAD)),0) FROM dbo.V_MV_CPTEINSUMOS i JOIN dbo.V_MA_ARTICULOS r ON r.IDARTICULO = i.IDARTICULO AND ISNULL(r.NO_CONTROLA_STOCK,0) = 0
                            WHERE i.TC = @tc AND i.IDCOMPROBANTE = @id)
                           - (SELECT ISNULL(ABS(SUM(Cantidad)),0) FROM dbo.V_MV_STOCK WHERE TC = @tc AND IDCOMPROBANTE = @id AND ISNULL(Anulado,0) = 0) <= 0.0001
                         AND NOT EXISTS (SELECT 1 FROM dbo.V_MV_STOCK s WHERE s.TC = @tc AND s.IDCOMPROBANTE = @id AND ISNULL(s.Anulado,0) = 0
                                         AND NOT EXISTS (SELECT 1 FROM dbo.MV_APLICACION a WHERE a.TC = 'VJ' AND a.TCO_ORIGEN = s.TC AND a.IDComprobante_Origen = s.IDCOMPROBANTE
                                                         AND a.IDCOMPLEMENTO_ORIGEN = s.IDCOMPLEMENTO))
                   THEN 1 ELSE 0 END;
            """, new { tc, id }, tx, ct)) == 1;

    /// <summary>
    /// Marca de la guía en el stock. El trigger de V_MV_STOCK rechaza cualquier cambio en renglones fuera de la fecha operativa o anteriores al
    /// cierre: esos quedan sin marcar (la aplicación ya dice en qué guía están).
    /// </summary>
    private static Task MarcarStockAsync(SqlConnection cn, SqlTransaction tx, Config cfg, string tc, string id, int complemento, string actual, string nueva, CancellationToken ct)
        => cn.ExecuteAsync(Cmd("""
            UPDATE dbo.V_MV_STOCK SET ControladoPor = @nueva WHERE TC = @tc AND IDCOMPROBANTE = @id AND IDCOMPLEMENTO = @complemento AND (@actual = '' OR ControladoPor = @actual)
              AND (@desde IS NULL OR FECHA >= @desde) AND (@hasta IS NULL OR FECHA <= @hasta) AND (@cierre IS NULL OR FECHA > @cierre);
            """, new { tc, id, complemento, actual, nueva, desde = cfg.OperativaDesde, hasta = cfg.OperativaHasta, cierre = cfg.CierreStock }, tx, ct));

    private async Task DesaplicarAsync(SqlConnection cn, SqlTransaction tx, Config cfg, string guia, GuiaComprobanteClave k, CancellationToken ct, int reparto = -1)
    {
        var (tc, id) = (k.Tc.Trim().ToUpperInvariant(), k.Comprobante.Trim());
        var borradas = await cn.ExecuteAsync(Cmd("""
            DELETE dbo.MV_APLICACION WHERE TC = @Tc AND SUCURSAL = LEFT(@guia,4) AND NUMERO = SUBSTRING(@guia,5,8) AND LETRA = RIGHT(@guia,1)
              AND TCO_ORIGEN = @origen AND SUCURSAL_ORIGEN = LEFT(@id,4) AND NUMERO_ORIGEN = SUBSTRING(@id,5,8) AND LETRA_ORIGEN = RIGHT(@id,1) AND IDCOMPLEMENTO_ORIGEN = @Complemento;
            """, new { Tc, guia, origen = tc, id, k.Complemento }, tx, ct));
        if (borradas == 0) throw Regla($"{tc} {GuiaCargaCalculo.Numero(id)} ya no está en la guía {GuiaCargaCalculo.Numero(guia)}.");
        await cn.ExecuteAsync(Cmd("UPDATE dbo.V_MV_CPTE SET IdReparto = @reparto WHERE TC = @tc AND IDCOMPROBANTE = @id;", new { reparto, tc, id }, tx, ct));
        await MarcarStockAsync(cn, tx, cfg, tc, id, k.Complemento, GuiaCargaCalculo.Marca(guia), "", ct);
        await ComprobanteAcciones.RegistrarAsync(cn, tx, tc, id, ComprobanteAcciones.Modificacion, Usuario, Proceso, ct, comentario: $"Quitado de {guia}");
    }

    /// <summary>Los totales de la cabecera al día con lo que quedó en la guía (el legacy los dejaba como en el alta).</summary>
    private static async Task ActualizarTotalesAsync(SqlConnection cn, SqlTransaction tx, Config cfg, string guia, CancellationToken ct)
    {
        var filas = (await cn.QueryAsync<GuiaComprobante>(Cmd("""
            SELECT LTRIM(RTRIM(c.TC)) Tc, LTRIM(RTRIM(c.IDCOMPROBANTE)) Comprobante, a.IDCOMPLEMENTO_ORIGEN Complemento,
                   CASE WHEN e.Parcial = 1 THEN e.Kilos ELSE ISNULL(c.KG,0) END Kilos, CASE WHEN e.Parcial = 1 THEN e.Bultos ELSE ISNULL(c.BL,0) END Bultos, CASE WHEN e.Parcial = 1 THEN e.M3 ELSE ISNULL(c.M3,0) END M3,
                   CASE WHEN e.Parcial = 1 THEN e.Cantidad ELSE ISNULL((SELECT SUM(ABS(i.CANTIDAD)) FROM dbo.V_MV_CPTEINSUMOS i WHERE i.TC = c.TC AND i.IDCOMPROBANTE = c.IDCOMPROBANTE),0) END Cantidad
            FROM dbo.MV_APLICACION a JOIN dbo.V_MV_CPTE c ON c.TC = a.TCO_ORIGEN AND c.IDCOMPROBANTE = a.SUCURSAL_ORIGEN + a.NUMERO_ORIGEN + a.LETRA_ORIGEN AND ISNULL(c.IDCOMPLEMENTO,0) = 0
            OUTER APPLY (SELECT CASE WHEN @parciales = 1 AND (c.IdReparto = -1 OR EXISTS (SELECT 1 FROM dbo.V_MV_STOCK o WHERE o.TC = c.TC AND o.IDCOMPROBANTE = c.IDCOMPROBANTE AND o.IDCOMPLEMENTO > 0)) THEN 1 ELSE 0 END Parcial,
                                SUM(ABS(ISNULL(s.CANT_KG,0))) Kilos, SUM(ABS(ISNULL(s.CANT_BL,0))) Bultos, SUM(ABS(ISNULL(s.CANT_M3,0))) M3, SUM(ABS(ISNULL(s.Cantidad,0))) Cantidad
                         FROM dbo.V_MV_STOCK s WHERE s.TC = c.TC AND s.IDCOMPROBANTE = c.IDCOMPROBANTE AND s.IDCOMPLEMENTO = a.IDCOMPLEMENTO_ORIGEN) e
            WHERE a.TC = @Tc AND a.SUCURSAL = LEFT(@guia,4) AND a.NUMERO = SUBSTRING(@guia,5,8) AND a.LETRA = RIGHT(@guia,1);
            """, new { Tc, guia, parciales = cfg.Parciales }, tx, ct))).GroupBy(f => (f.Tc, f.Comprobante, f.Complemento)).Select(g => g.First()).ToList();
        var t = GuiaCargaCalculo.Totales(filas, cfg.BultosPorCantidad);
        await cn.ExecuteAsync(Cmd("UPDATE dbo.MV_VIAJES SET TOTAL_KILOS = @Kilos, TOTAL_BULTOS = @Bultos, TOTAL_M3 = @M3 WHERE TC = @Tc AND IDCOMPROBANTE = @guia;",
            new { t.Kilos, t.Bultos, t.M3, Tc, guia }, tx, ct));
    }

    // ── Operaciones ─────────────────────────────────────────────────────────────────────────────

    private static List<GuiaComprobanteClave> SinRepetir(IEnumerable<GuiaComprobanteClave> comprobantes)
    {
        var claves = comprobantes.Distinct().ToList();
        if (claves.Count == 0) throw Regla("Debe seleccionar al menos un comprobante.");
        var parciales = claves.Where(k => k.Parcial).Select(k => (k.Tc, k.Comprobante)).ToHashSet();
        if (claves.Any(k => !k.Parcial && parciales.Contains((k.Tc, k.Comprobante)))) throw Regla("Un comprobante con entregas parciales se elige por sus entregas, no entero.");
        return claves;
    }

    public Task<GuiaResultado> GrabarAsync(GuiaBorrador b, Guid operacion, CancellationToken ct = default) => Correr("Grabar", async cn =>
    {
        var claves = SinRepetir(b.Comprobantes);
        if (b.Fecha.Year < 2000) throw Regla("La fecha de reparto no es válida.");
        if (!await ExisteTablaAsync(cn, null, "ALFACORE_LOGISTICA_OPERACION", ct))
            throw Regla("Falta actualizar la base para las guías de carga (ALFACORE_LOGISTICA_OPERACION). Reiniciá AlfaCore para aplicar la actualización.");

        await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(ct);
        if (await cn.ExecuteScalarAsync<string?>(Cmd("SELECT LTRIM(RTRIM(IdComprobante)) FROM dbo.ALFACORE_LOGISTICA_OPERACION WITH (UPDLOCK, HOLDLOCK) WHERE Operacion = @operacion;", new { operacion }, tx, ct)) is { } ya)
            return new GuiaResultado(ya, claves.Count);
        var cfg = await LeerConfigAsync(cn, tx, ct);
        var (patente, nombre) = ("", "");
        if (b.Vehiculo.Trim().Length > 0)
            patente = await cn.ExecuteScalarAsync<string?>(Cmd("SELECT PATENTE FROM dbo.MA_VEHICULOS WHERE LTRIM(RTRIM(PATENTE)) = @p;", new { p = b.Vehiculo.Trim() }, tx, ct)) ?? throw Regla("La patente informada no existe.");
        if (b.Chofer.Trim().Length > 0)
            nombre = await cn.ExecuteScalarAsync<string?>(Cmd("SELECT LTRIM(RTRIM(APELLIDO)) FROM dbo.MA_CHOFERES WHERE LTRIM(RTRIM(CODIGO)) = @c;", new { c = b.Chofer.Trim() }, tx, ct)) ?? throw Regla("El chofer informado no existe.");

        var guia = await NumerarAsync(cn, tx, ct);
        await cn.ExecuteAsync(Cmd("""
            INSERT INTO dbo.MV_VIAJES (TC, IDCOMPROBANTE, FECHA, VEHICULO, CHOFER, NOMBRE_CHOFER, PRECINTO, OBSERVACIONES, IMPRESO, ANULADO, TOTAL_KILOS, TOTAL_BULTOS, TOTAL_M3)
            VALUES (@Tc, @guia, @fecha, @patente, @chofer, @nombre, @precinto, @observaciones, 0, 0, 0, 0, 0);
            INSERT INTO dbo.ALFACORE_LOGISTICA_OPERACION (Operacion, IdComprobante, Usuario) VALUES (@operacion, @guia, @usuario);
            """, new
        {
            Tc, guia, fecha = b.Fecha.Date, patente = Nulo(patente, 7), chofer = b.Chofer.Trim().Length == 0 ? null : CodigoPk.Format(b.Chofer, 4), nombre = Nulo(nombre, 100),
            precinto = Nulo(b.Precinto, 250), observaciones = Nulo(b.Observaciones, 250), operacion, usuario = Corto(Usuario, 50)
        }, tx, ct));
        foreach (var k in claves) await AplicarAsync(cn, tx, cfg, guia, b.Fecha.Date, k, b.MoverDeOtraGuia, ct);
        await ActualizarTotalesAsync(cn, tx, cfg, guia, ct);
        await ComprobanteAcciones.RegistrarAsync(cn, tx, Tc, guia, ComprobanteAcciones.Alta, Usuario, Proceso, ct);
        await tx.CommitAsync(ct);
        return new GuiaResultado(guia, claves.Count);
    }, ct);

    public Task AgregarAsync(string guia, IReadOnlyList<GuiaComprobanteClave> comprobantes, bool moverDeOtraGuia, CancellationToken ct = default) => Transaccion("Agregar comprobantes", async (cn, tx) =>
    {
        var claves = SinRepetir(comprobantes);
        var c = await BloquearGuiaAsync(cn, tx, guia, ct);
        var cfg = await LeerConfigAsync(cn, tx, ct);
        foreach (var k in claves) await AplicarAsync(cn, tx, cfg, guia, c.Fecha, k, moverDeOtraGuia, ct);
        await ActualizarTotalesAsync(cn, tx, cfg, guia, ct);
    }, ct);

    public Task MoverAsync(string guia, IReadOnlyList<GuiaComprobanteClave> comprobantes, string destino, CancellationToken ct = default) => Transaccion("Mover comprobantes", async (cn, tx) =>
    {
        if (comprobantes.Count == 0) throw Regla("Elegí al menos un comprobante.");
        if (destino == guia) throw Regla("El comprobante ya está en esta guía.");
        // Siempre en el mismo orden, para que dos usuarios moviendo entre las mismas guías no se bloqueen entre sí.
        var cabeceras = new Dictionary<string, Cabecera>();
        foreach (var g in new[] { guia, destino }.Order(StringComparer.Ordinal)) cabeceras[g] = await BloquearGuiaAsync(cn, tx, g, ct);
        var cfg = await LeerConfigAsync(cn, tx, ct);
        foreach (var k in comprobantes)
        {
            await DesaplicarAsync(cn, tx, cfg, guia, k, ct);
            await AplicarAsync(cn, tx, cfg, destino, cabeceras[destino].Fecha, k, false, ct);
        }
        await ActualizarTotalesAsync(cn, tx, cfg, guia, ct);
        await ActualizarTotalesAsync(cn, tx, cfg, destino, ct);
    }, ct);

    public Task QuitarAsync(string guia, IReadOnlyList<GuiaComprobanteClave> comprobantes, string? zona, CancellationToken ct = default) => Transaccion("Quitar comprobantes", async (cn, tx) =>
    {
        if (comprobantes.Count == 0) throw Regla("Elegí al menos un comprobante.");
        await BloquearGuiaAsync(cn, tx, guia, ct);
        var cfg = await LeerConfigAsync(cn, tx, ct);
        foreach (var k in comprobantes)
        {
            if (k.Tc == "NP" && await AplicadaEnAsync(cn, tx, k.Comprobante, ct) is { Length: > 0 } en)
                throw Regla($"La NP {GuiaCargaCalculo.Numero(k.Comprobante)} no se puede quitar porque tiene comprobantes aplicados ({en}). Anulalos primero.");
            // Una nota de pedido vuelve a la lista de pedidos pendientes; el resto, a pendiente de reparto.
            await DesaplicarAsync(cn, tx, cfg, guia, k, ct, k.Tc == "NP" ? 0 : -1);
        }
        if (zona is not null) await ZonaAsync(cn, tx, comprobantes, zona, ct);
        await ActualizarTotalesAsync(cn, tx, cfg, guia, ct);
    }, ct);

    private static Task<string?> AplicadaEnAsync(SqlConnection cn, SqlTransaction tx, string np, CancellationToken ct) => cn.ExecuteScalarAsync<string?>(Cmd("""
        SELECT TOP (1) LTRIM(RTRIM(TC)) + ' ' + SUCURSAL + NUMERO + LETRA FROM dbo.MV_APLICACION
        WHERE TCO_ORIGEN = 'NP' AND SUCURSAL_ORIGEN = LEFT(@np,4) AND NUMERO_ORIGEN = SUBSTRING(@np,5,8) AND LETRA_ORIGEN = RIGHT(@np,1) AND TC <> @Tc;
        """, new { np, Tc }, tx, ct));

    public Task CambiarZonaAsync(IReadOnlyList<GuiaComprobanteClave> comprobantes, string zona, CancellationToken ct = default)
        => Transaccion("Cambiar zona", (cn, tx) => ZonaAsync(cn, tx, comprobantes, zona, ct), ct);

    private async Task ZonaAsync(SqlConnection cn, SqlTransaction tx, IReadOnlyList<GuiaComprobanteClave> comprobantes, string zona, CancellationToken ct)
    {
        zona = Corto(zona, 15);
        if (zona.Length == 0) throw Regla("Elegí la zona.");
        foreach (var (tc, id) in comprobantes.Select(k => (k.Tc, k.Comprobante)).Distinct())
        {
            await cn.ExecuteAsync(Cmd("UPDATE dbo.V_MV_CPTE SET IdPalm = @zona WHERE TC = @tc AND IDCOMPROBANTE = @id;", new { zona, tc, id }, tx, ct));
            await ComprobanteAcciones.RegistrarAsync(cn, tx, tc, id, ComprobanteAcciones.Modificacion, Usuario, Proceso, ct, comentario: $"Zona de reparto: {zona}");
        }
    }

    public Task<string> OtraGuiaAbiertaAsync(string chofer, CancellationToken ct = default) => Correr("Guía abierta del chofer", async cn =>
        !(await LeerConfigAsync(cn, null, ct)).Combustibles || chofer.Trim().Length == 0 ? "" : await cn.ExecuteScalarAsync<string?>(Cmd("""
            SELECT TOP (1) LTRIM(RTRIM(IDCOMPROBANTE)) FROM dbo.MV_VIAJES WHERE TC = @Tc AND ANULADO = 0 AND FECHA_FINALIZACION IS NULL AND LTRIM(RTRIM(CHOFER)) = @chofer ORDER BY FECHA DESC;
            """, new { Tc, chofer = chofer.Trim() }, null, ct)) ?? "", ct);

    public Task FinalizarAsync(string guia, CancellationToken ct = default) => Transaccion("Finalizar", async (cn, tx) =>
    {
        if (!(await LeerConfigAsync(cn, tx, ct)).Combustibles) throw Regla("Las guías se finalizan solo con TransporteCombustibles = SI.");
        await BloquearGuiaAsync(cn, tx, guia, ct);
        var sinAplicar = await cn.ExecuteScalarAsync<string?>(Cmd("""
            SELECT TOP (1) a.SUCURSAL_ORIGEN + a.NUMERO_ORIGEN + a.LETRA_ORIGEN FROM dbo.MV_APLICACION a
            WHERE a.TC = @Tc AND a.SUCURSAL = LEFT(@guia,4) AND a.NUMERO = SUBSTRING(@guia,5,8) AND a.LETRA = RIGHT(@guia,1) AND a.TCO_ORIGEN = 'NP'
              AND NOT EXISTS (SELECT 1 FROM dbo.MV_APLICACION x WHERE x.TCO_ORIGEN = 'NP' AND x.SUCURSAL_ORIGEN = a.SUCURSAL_ORIGEN AND x.NUMERO_ORIGEN = a.NUMERO_ORIGEN AND x.LETRA_ORIGEN = a.LETRA_ORIGEN AND x.TC <> @Tc);
            """, new { Tc, guia }, tx, ct));
        if (sinAplicar is not null) throw Regla($"La NP {GuiaCargaCalculo.Numero(sinAplicar)} no tiene remito ni factura. Aplicala o quitala de la guía para poder finalizarla.");
        await cn.ExecuteAsync(Cmd("UPDATE dbo.MV_VIAJES SET FECHA_FINALIZACION = @hoy WHERE TC = @Tc AND IDCOMPROBANTE = @guia;", new { hoy = DateTime.Today, Tc, guia }, tx, ct));
        await ComprobanteAcciones.RegistrarAsync(cn, tx, Tc, guia, ComprobanteAcciones.Modificacion, Usuario, Proceso, ct, comentario: "Finalizada");
    }, ct);

    public Task AnularAsync(string guia, CancellationToken ct = default) => Transaccion("Anular", async (cn, tx) =>
    {
        await BloquearGuiaAsync(cn, tx, guia, ct);
        var cfg = await LeerConfigAsync(cn, tx, ct);
        var aplicados = (await cn.QueryAsync<(string Tc, string Id, int Complemento)>(Cmd("""
            SELECT DISTINCT LTRIM(RTRIM(TCO_ORIGEN)), SUCURSAL_ORIGEN + NUMERO_ORIGEN + LETRA_ORIGEN, IDCOMPLEMENTO_ORIGEN FROM dbo.MV_APLICACION
            WHERE TC = @Tc AND SUCURSAL = LEFT(@guia,4) AND NUMERO = SUBSTRING(@guia,5,8) AND LETRA = RIGHT(@guia,1);
            """, new { Tc, guia }, tx, ct))).ToList();
        foreach (var (tc, id, complemento) in aplicados)
        {
            // Con DescargaStockxReparto el stock lo bajó el reparto: vuelve. Si no, ya había bajado al facturar y no se toca.
            if (cfg.StockPorReparto)
                await cn.ExecuteAsync(Cmd("""
                    DELETE dbo.V_MV_STOCK WHERE TC = @tc AND IDCOMPROBANTE = @id AND IDCOMPLEMENTO = @complemento;
                    IF @complemento = 0 DELETE dbo.V_MV_STOCK WHERE TC = @pe AND TC_Origen = @tc AND IdComprobante_Origen = @id;
                    """, new { tc, id, complemento, pe = StockComprobanteReglas.TcInsumos }, tx, ct));
            await DesaplicarAsync(cn, tx, cfg, guia, new(tc, id, complemento, complemento > 0), ct);
        }
        await cn.ExecuteAsync(Cmd("UPDATE dbo.MV_VIAJES SET ANULADO = 1 WHERE TC = @Tc AND IDCOMPROBANTE = @guia;", new { Tc, guia }, tx, ct));
        await ComprobanteAcciones.RegistrarAsync(cn, tx, Tc, guia, ComprobanteAcciones.Baja, Usuario, Proceso, ct);
    }, ct);

    // ── Reportes ────────────────────────────────────────────────────────────────────────────────

    public Task<GuiaArchivo> ReporteAsync(string guia, GuiaReporte reportes, bool sinFechaDeGuia, bool pdf, CancellationToken ct = default) => Correr("Reporte", async cn =>
    {
        if (reportes == 0) throw Regla("Elegí al menos un reporte.");
        var d = await LeerAsync(cn, guia, ct);
        // De lo que salió del depósito; si el comprobante no tiene stock grabado, de sus renglones.
        var articulos = (await cn.QueryAsync<GuiaArticulo>(Cmd("""
            SELECT LTRIM(RTRIM(a.TCO_ORIGEN)) Tc, a.Numero Comprobante, a.Complemento, LTRIM(RTRIM(s.IDArticulo)) Articulo, LTRIM(RTRIM(MAX(s.Descripcion))) Descripcion,
                   LTRIM(RTRIM(ISNULL(s.IDUnidad,''))) Unidad, -SUM(ISNULL(s.Cantidad,0)) Cantidad, -SUM(ISNULL(s.CANT_BL,0)) Bultos, -SUM(ISNULL(s.CANT_KG,0)) Kilos, -SUM(ISNULL(s.CANT_M3,0)) M3
            FROM (SELECT DISTINCT TCO_ORIGEN, SUCURSAL_ORIGEN + NUMERO_ORIGEN + LETRA_ORIGEN Numero, IDCOMPLEMENTO_ORIGEN Complemento FROM dbo.MV_APLICACION
                  WHERE TC = @Tc AND SUCURSAL = LEFT(@guia,4) AND NUMERO = SUBSTRING(@guia,5,8) AND LETRA = RIGHT(@guia,1)) a
            JOIN dbo.V_MV_STOCK s ON s.TC = a.TCO_ORIGEN AND s.IDCOMPROBANTE = a.Numero AND s.IDCOMPLEMENTO = a.Complemento
            GROUP BY a.TCO_ORIGEN, a.Numero, a.Complemento, s.IDArticulo, s.IDUnidad
            UNION ALL
            SELECT LTRIM(RTRIM(a.TCO_ORIGEN)), a.Numero, a.Complemento, LTRIM(RTRIM(i.IDARTICULO)), LTRIM(RTRIM(MAX(i.DESCRIPCION))), LTRIM(RTRIM(ISNULL(i.IDUNIDAD,''))),
                   SUM(ISNULL(i.CANTIDAD,0)) * MAX(a.Signo), SUM(ISNULL(i.CANT_BL,0)) * MAX(a.Signo), SUM(ISNULL(i.CANT_KG,0)) * MAX(a.Signo), SUM(ISNULL(i.CANT_M3,0)) * MAX(a.Signo)
            FROM (SELECT DISTINCT TCO_ORIGEN, SUCURSAL_ORIGEN + NUMERO_ORIGEN + LETRA_ORIGEN Numero, IDCOMPLEMENTO_ORIGEN Complemento, CASE WHEN TCO_ORIGEN IN ('NC','NCFP') THEN -1 ELSE 1 END Signo
                  FROM dbo.MV_APLICACION WHERE TC = @Tc AND SUCURSAL = LEFT(@guia,4) AND NUMERO = SUBSTRING(@guia,5,8) AND LETRA = RIGHT(@guia,1)) a
            JOIN dbo.V_MV_CPTEINSUMOS i ON i.TC = a.TCO_ORIGEN AND i.IDCOMPROBANTE = a.Numero
            WHERE NOT EXISTS (SELECT 1 FROM dbo.V_MV_STOCK s WHERE s.TC = a.TCO_ORIGEN AND s.IDCOMPROBANTE = a.Numero)
            GROUP BY a.TCO_ORIGEN, a.Numero, a.Complemento, i.IDARTICULO, i.IDUNIDAD;
            """, new { Tc, guia }, null, ct))).OrderBy(a => a.Descripcion, StringComparer.CurrentCultureIgnoreCase).ToList();
        var cuentas = new List<GuiaCuentaCorriente>();
        if (reportes.HasFlag(GuiaReporte.CuentaCorriente) && d.Comprobantes.Any(c => !c.Compra))
        {
            var nombres = d.Comprobantes.Where(c => !c.Compra).GroupBy(c => c.Cuenta).ToDictionary(g => g.Key, g => g.First().Nombre);
            foreach (var lote in nombres.Keys.Chunk(500))
                cuentas.AddRange(await cn.QueryAsync<GuiaCuentaCorriente>(Cmd("""
                    SELECT LTRIM(RTRIM(s.CUENTA)) Cuenta, LTRIM(RTRIM(ISNULL(m.DESCRIPCION,''))) Nombre, s.FECHA Fecha, s.VENCIMIENTO Vencimiento, LTRIM(RTRIM(s.TC)) Tc,
                           s.SUCURSAL + s.NUMERO + s.LETRA Comprobante, ISNULL(s.IMPORTE,0) Importe, ISNULL(s.SALDO,0) Saldo
                    FROM dbo.VE_CPTES_SALDOS_TODOS s LEFT JOIN dbo.MA_CUENTAS m ON m.CODIGO = s.CUENTA
                    WHERE s.CUENTA IN @lote AND ISNULL(s.SALDO,0) <> 0 AND (@excluir IS NULL OR s.FECHA < @excluir OR s.FECHA >= DATEADD(day,1,@excluir));
                    """, new { lote, excluir = sinFechaDeGuia ? d.Fecha.Date : (DateTime?)null }, null, ct, 120)));
        }
        var empresa = await cn.ExecuteScalarAsync<string?>(Cmd("""
            SELECT TOP (1) LTRIM(RTRIM(VALOR)) FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) IN ('NOMBREEMPRESA','NOMBRE','RAZONSOCIAL','RAZON_SOCIAL') AND LTRIM(RTRIM(ISNULL(VALOR,''))) <> ''
            ORDER BY CASE UPPER(LTRIM(RTRIM(CLAVE))) WHEN 'NOMBREEMPRESA' THEN 0 WHEN 'NOMBRE' THEN 1 ELSE 2 END;
            """, null, null, ct)) ?? Empresa;
        var recorrido = reportes.HasFlag(GuiaReporte.Recorrido) ? await GuiaRecorridoService.LeerAsync(cn, d, ct) : null;
        if (recorrido is { Grabado: false }) throw Regla("La guía no tiene un recorrido grabado.");
        var datos = new GuiaCargaExportador.Datos(empresa, d, articulos, cuentas.OrderBy(c => c.Nombre).ThenBy(c => c.Cuenta).ThenBy(c => c.Fecha).ToList(),
            reportes, sinFechaDeGuia, (await LeerConfigAsync(cn, null, ct)).BultosPorCantidad, recorrido);
        if (d.Editable) await ComprobanteAcciones.RegistrarSiPuedeAsync(cn, Tc, guia, ComprobanteAcciones.Impresion, Usuario, Proceso, ct);
        var nombre = $"guia-{guia}";
        return pdf ? new GuiaArchivo(GuiaCargaExportador.Pdf(datos), nombre + ".pdf", "application/pdf")
            : new GuiaArchivo(GuiaCargaExportador.Excel(datos), nombre + ".xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
    }, ct);
}
