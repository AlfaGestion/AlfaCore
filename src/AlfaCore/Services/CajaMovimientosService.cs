using System.Data;
using System.Globalization;
using AlfaCore.Common;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public interface ICajaMovimientosService
{
    Task<CajaMovimientosContexto> GetContextoAsync(CancellationToken ct = default);
    Task<IReadOnlyDictionary<string, decimal>> CotizacionesAsync(DateTime fecha, CancellationToken ct = default);
    /// <summary>Cheques de terceros en cartera de una cuenta (todas las cuentas de cheques si va vacía).</summary>
    Task<IReadOnlyList<CajaChequeCartera>> CarteraAsync(string cuenta, string unidad, CancellationToken ct = default);
    Task<CajaProximoCheque> ProximoChequeAsync(string cuentaBanco, string serie, CancellationToken ct = default);
    /// <summary>Valida y arma el asiento sin grabar (lo que se muestra antes de confirmar).</summary>
    Task<CajaMovimientoPlan> CalcularAsync(CajaMovimientoBorrador borrador, CancellationToken ct = default);
    Task<CajaMovimientoResultado> GrabarAsync(CajaMovimientoBorrador borrador, Guid operacion, CancellationToken ct = default);
    Task<CajaMovimientoPagina> ListarAsync(CajaMovimientoFiltro filtro, CancellationToken ct = default);
    /// <summary>El listado completo (todas las páginas, hasta <c>MaximoExportar</c>) en Excel o PDF; <paramref name="filtros"/> va en el encabezado.</summary>
    Task<CajaMovimientosArchivo> ExportarAsync(CajaMovimientoFiltro filtro, bool pdf, string filtros, CancellationToken ct = default);
    Task<CajaMovimientoDetalle> VerAsync(AsientoClave clave, CancellationToken ct = default);
    Task<CajaMovimientoResultado> AnularAsync(AsientoClave clave, string huella, Guid operacion, CancellationToken ct = default);
}

/// <summary>
/// «Movimientos de Caja y Banco» (D7501, CyB.exe) en la web: ingresos y egresos de caja, depósito de cheques, débitos y créditos bancarios y
/// emisión de cheques propios. Graba lo mismo que el legacy (un asiento en MV_ASIENTOS con el talonario de EQU_CYB_*, en el subdiario del
/// comprobante), con los controles que al legacy le faltaban: ejercicio y fecha operativa, chequera del cheque propio y cheque no emitido.
/// A diferencia del legacy, un movimiento se puede anular (se borra el asiento, como la carga de asientos) si sus cheques no siguieron camino.
/// </summary>
public sealed class CajaMovimientosService(ISessionService sessions, IAppUserSessionService users, IPermissionService permissions, IAppEventService events)
    : ICajaMovimientosService
{
    internal const string MenuKey = "D75-MOVCAJA";
    private const string Modulo = "CajaMovimientos";
    private const string Proceso = "AlfaCore: caja y bancos";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static AsientosService.ReglaException Regla(string mensaje) => new(mensaje);

    // ── Contexto ────────────────────────────────────────────────────────────────────────────────

    private sealed class Usuario
    {
        public string Nombre { get; set; } = ""; public string Unidad { get; set; } = ""; public string Caja { get; set; } = ""; public string Grupo { get; set; } = "";
        public bool Admin { get; set; } public bool Anular { get; set; }
    }

    private sealed class Contexto
    {
        public Usuario Usuario { get; set; } = new();
        public Dictionary<string, string> Config { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public List<AsientoTalonario> Talonarios { get; set; } = [];
        public CajaMovimientosContexto Publico { get; set; } = new();
        public Dictionary<string, CajaCuenta> Cuentas { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Bancos { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public string Tc(CajaOperacion op) => Config.GetValueOrDefault(CajaMovimientosCalculo.ClaveConfiguracion(op), "").Trim();
        public IReadOnlyList<string> TcsCyb => CajaMovimientosCalculo.Operaciones.Select(Tc).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private async Task<Contexto> LeerContextoAsync(SqlConnection cn, SqlTransaction? tx, CancellationToken ct)
    {
        var nombre = users.GetCurrentUserName();
        var conGrupo = await cn.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT CASE WHEN COL_LENGTH(N'dbo.TA_USUARIOS', N'GRUPO') IS NULL THEN 0 ELSE 1 END;", transaction: tx, cancellationToken: ct)) == 1;
        var u = await cn.QuerySingleOrDefaultAsync<Usuario>(new CommandDefinition($"""
            SELECT LTRIM(RTRIM(NOMBRE)) Nombre, LTRIM(RTRIM(ISNULL(UNEGOCIO,''))) Unidad, LTRIM(RTRIM(ISNULL(CONVERT(nvarchar(10), IdCaja),''))) Caja,
                   {(conGrupo ? "LTRIM(RTRIM(ISNULL(CONVERT(nvarchar(20), GRUPO),'')))" : "N''")} Grupo,
                   CONVERT(bit, CASE WHEN ISNULL(AdminCentral,0) <> 0 OR ISNULL(Administrador,0) <> 0 THEN 1 ELSE 0 END) Admin,
                   CONVERT(bit, CASE WHEN ISNULL(AstAnular,0) <> 0 OR ISNULL(Administrador,0) <> 0 THEN 1 ELSE 0 END) Anular
            FROM dbo.TA_USUARIOS WHERE UPPER(LTRIM(RTRIM(NOMBRE))) = UPPER(@Usuario);
            """, new { Usuario = nombre }, tx, cancellationToken: ct)) ?? throw Regla("Tu usuario no está definido en la base activa.");
        u.Nombre = nombre;
        var claves = CajaMovimientosCalculo.Operaciones.Select(CajaMovimientosCalculo.ClaveConfiguracion).Concat(["CHEQUESXUNEGOCIO", "SS_BLOQUEOACTIVO"]).Select(c => c.ToUpperInvariant()).ToArray();
        var config = (await cn.QueryAsync<(string Clave, string Valor)>(new CommandDefinition("""
            SELECT UPPER(LTRIM(RTRIM(CLAVE))), LTRIM(RTRIM(ISNULL(VALOR,''))) FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) IN @Claves;
            """, new { Claves = claves }, tx, cancellationToken: ct))).GroupBy(x => x.Clave).ToDictionary(g => g.Key, g => g.First().Valor, StringComparer.OrdinalIgnoreCase);
        var c = new Contexto { Usuario = u, Config = config, Talonarios = await AsientosService.TalonariosAsync(cn, tx, u.Unidad, ct) };

        var conCajaYBanco = await cn.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT CASE WHEN COL_LENGTH(N'dbo.MA_CUENTAS', N'CajaYBanco') IS NULL THEN 0 ELSE 1 END;", transaction: tx, cancellationToken: ct)) == 1;
        // SS_BloqueoActivo (CuentaHabilitada del legacy): una cuenta asignada a grupos solo la usan los usuarios de esos grupos.
        var bloqueo = config.GetValueOrDefault("SS_BLOQUEOACTIVO", "").Equals("SI", StringComparison.OrdinalIgnoreCase);
        var cuentas = (await cn.QueryAsync<CajaCuenta>(new CommandDefinition($"""
            SELECT LTRIM(RTRIM(m.CODIGO)) Codigo, LTRIM(RTRIM(ISNULL(m.DESCRIPCION,''))) Descripcion, UPPER(LTRIM(RTRIM(ISNULL(m.MedioDePago,'')))) MedioDePago,
                   UPPER(LTRIM(RTRIM(ISNULL(m.TipoVista,'')))) TipoVista, CASE WHEN LTRIM(RTRIM(ISNULL(m.Moneda,''))) = '' THEN N'1' ELSE LTRIM(RTRIM(m.Moneda)) END Moneda,
                   {(conCajaYBanco ? "CONVERT(bit, ISNULL(m.CajaYBanco,0))" : "CONVERT(bit, 0)")} CajaYBanco
            FROM dbo.MA_CUENTAS m
            WHERE ISNULL(m.TITULO,0) = 0 AND ISNULL(m.Dada_De_Baja,0) = 0 AND ISNULL(m.BLOQUEO,0) = 0
              {(bloqueo ? """
                AND (OBJECT_ID(N'dbo.MA_CUENTAS_USUARIOS', N'U') IS NULL
                     OR NOT EXISTS (SELECT 1 FROM dbo.MA_CUENTAS_USUARIOS g WHERE LTRIM(RTRIM(g.CUENTA)) = LTRIM(RTRIM(m.CODIGO)))
                     OR EXISTS (SELECT 1 FROM dbo.MA_CUENTAS_USUARIOS g WHERE LTRIM(RTRIM(g.CUENTA)) = LTRIM(RTRIM(m.CODIGO)) AND LTRIM(RTRIM(CONVERT(nvarchar(20), g.GRUPOUSER))) = @Grupo))
                """ : "")}
            ORDER BY m.CODIGO;
            """, new { u.Grupo }, tx, commandTimeout: 60, cancellationToken: ct))).ToList();
        c.Cuentas = cuentas.GroupBy(x => x.Codigo, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var titulos = (await cn.QueryAsync<(string Codigo, string Descripcion)>(new CommandDefinition("""
            SELECT LTRIM(RTRIM(CODIGO)), LTRIM(RTRIM(ISNULL(DESCRIPCION,''))) FROM dbo.MA_CUENTAS WHERE ISNULL(TITULO,0) <> 0 AND ISNULL(Dada_De_Baja,0) = 0 ORDER BY CODIGO;
            """, transaction: tx, commandTimeout: 60, cancellationToken: ct)))
            .Select(x => new AsientoCuenta(x.Codigo, x.Descripcion + " (título)", "", false)).ToList();

        var bancos = (await cn.QueryAsync<ChequeraBanco>(new CommandDefinition(
            "IF OBJECT_ID(N'dbo.V_TA_Bancos', N'U') IS NULL SELECT TOP 0 N'' IdBanco, N'' Descripcion ELSE SELECT LTRIM(RTRIM(IdBanco)) IdBanco, LTRIM(RTRIM(ISNULL(Descripcion,''))) Descripcion FROM dbo.V_TA_Bancos ORDER BY Descripcion;",
            transaction: tx, cancellationToken: ct))).ToList();
        c.Bancos = bancos.Select(b => b.IdBanco).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var chequeras = (await cn.QueryAsync<CajaChequera>(new CommandDefinition("""
            IF OBJECT_ID(N'dbo.V_TA_CTRL_CHEQUERAS', N'U') IS NULL SELECT TOP 0 0 Id, N'' IdBanco, N'' Serie, CONVERT(bigint,0) Desde, CONVERT(bigint,0) Hasta, N'' CuentaBanco, N'' CuentaBancoDiferido
            ELSE SELECT CONVERT(int, ID) Id, LTRIM(RTRIM(ISNULL(IDBANCO,''))) IdBanco, UPPER(LTRIM(RTRIM(ISNULL(SERIE,'')))) Serie,
                        CONVERT(bigint, ISNULL(NUMERO_DESDE,0)) Desde, CONVERT(bigint, ISNULL(NUMERO_HASTA,0)) Hasta,
                        LTRIM(RTRIM(ISNULL(CuentaBanco,''))) CuentaBanco, LTRIM(RTRIM(ISNULL(CuentaBancoDiferido,''))) CuentaBancoDiferido
                 FROM dbo.V_TA_CTRL_CHEQUERAS ORDER BY IDBANCO, SERIE, NUMERO_DESDE;
            """, transaction: tx, cancellationToken: ct))).ToList();
        var unidades = (await cn.QueryAsync<CajaOpcion>(new CommandDefinition("""
            SELECT LTRIM(RTRIM(Codigo)) Codigo, LTRIM(RTRIM(ISNULL(DESCRIPCION,''))) Descripcion, N'' Unidad FROM dbo.V_TA_UnidadNegocio
            WHERE @Admin = 1 OR LTRIM(RTRIM(Codigo)) = @Unidad ORDER BY Codigo;
            """, new { u.Admin, u.Unidad }, tx, cancellationToken: ct))).ToList();
        var cajas = (await cn.QueryAsync<CajaOpcion>(new CommandDefinition("""
            IF OBJECT_ID(N'dbo.V_Ta_Cajas', N'V') IS NULL AND OBJECT_ID(N'dbo.V_Ta_Cajas', N'U') IS NULL SELECT TOP 0 N'' Codigo, N'' Descripcion, N'' Unidad
            ELSE SELECT LTRIM(RTRIM(IdCajas)) Codigo, MAX(LTRIM(RTRIM(ISNULL(Descripcion,'')))) Descripcion, MAX(LTRIM(RTRIM(ISNULL(UNIDADNEGOCIO,'')))) Unidad
                 FROM dbo.V_Ta_Cajas GROUP BY LTRIM(RTRIM(IdCajas)) ORDER BY 1;
            """, transaction: tx, cancellationToken: ct))).ToList();

        var operaciones = CajaMovimientosCalculo.Operaciones.Select(op =>
        {
            var tc = c.Tc(op);
            var tal = c.Talonarios.FirstOrDefault(t => t.Codigo.Equals(tc, StringComparison.OrdinalIgnoreCase));
            var aviso = tc.Length == 0 ? $"Falta configurar el comprobante ({CajaMovimientosCalculo.ClaveConfiguracion(op)} en la configuración)."
                : CajaMovimientosCalculo.TcProhibidos.Contains(tc, StringComparer.OrdinalIgnoreCase) ? $"El comprobante {tc} es comercial: no se usa para movimientos de caja."
                : tal is null ? $"El comprobante {tc} no tiene talonario contable con letra X."
                : op == CajaOperacion.EmisionCheques && chequeras.Count == 0 ? "No hay chequeras cargadas (Archivos → Chequeras)."
                : "";
            return new CajaOperacionInfo(op, CajaMovimientosCalculo.Nombre(op), CajaMovimientosCalculo.ClaveConfiguracion(op), tc, tal?.Descripcion ?? "",
                tal is null ? "" : tal.Sucursal.ToString("D4", Inv), tal is null ? "" : Math.Max(tal.Proximo, 1).ToString("D8", Inv), aviso);
        }).ToList();

        c.Publico = new CajaMovimientosContexto
        {
            Operaciones = operaciones, Cuentas = cuentas, Bancos = bancos, Chequeras = chequeras, Unidades = unidades, Cajas = cajas,
            Imputaciones = cuentas.Select(x => new AsientoCuenta(x.Codigo, x.Descripcion, x.MedioDePago, false, x.Moneda, x.TipoVista)).ToList(),
            Centros = await AsientosService.CentrosAsync(cn, tx, ct), CentrosPorCuenta = await AsientosService.CentrosPorCuentaAsync(cn, tx, u.Unidad, ct),
            Unidad = u.Unidad, Caja = u.Caja.Length == 0 ? "1" : u.Caja, PuedeCambiarCaja = u.Admin, PuedeAnular = u.Anular,
            ChequesPorUnidad = config.GetValueOrDefault("CHEQUESXUNEGOCIO", "").Equals("SI", StringComparison.OrdinalIgnoreCase),
            Titulos = titulos
        };
        return c;
    }

    public Task<CajaMovimientosContexto> GetContextoAsync(CancellationToken ct = default)
        => EjecutarAsync("Contexto", async cn => (await LeerContextoAsync(cn, null, ct)).Publico, ct);

    public Task<IReadOnlyDictionary<string, decimal>> CotizacionesAsync(DateTime fecha, CancellationToken ct = default)
        => EjecutarAsync("Cotizaciones", async cn => (IReadOnlyDictionary<string, decimal>)await AsientosService.CotizacionesAsync(cn, null, fecha, ct), ct);

    // ── Cartera y chequeras ─────────────────────────────────────────────────────────────────────

    private const string CarteraSql = """
        SELECT LTRIM(RTRIM(c.CUENTA)) Cuenta, LTRIM(RTRIM(c.NroComprobanteBancario)) NroComprobante, LTRIM(RTRIM(c.IdBanco)) IdBanco,
               LTRIM(RTRIM(ISNULL(b.Descripcion,''))) Banco, c.Saldo Importe, c.VENCIMIENTO Vencimiento, ISNULL(c.Clearing,0) Clearing, c.FECHA Fecha,
               LTRIM(RTRIM(c.TC)) + ' ' + LTRIM(RTRIM(c.SUCURSAL)) + '-' + LTRIM(RTRIM(c.NUMERO)) Origen, LTRIM(RTRIM(ISNULL(c.CuentaOrigen,''))) CuentaOrigen,
               LTRIM(RTRIM(ISNULL(CONVERT(nvarchar(200), c.DETALLE),''))) Detalle
        FROM dbo.V_ChequesEnCartera c
        LEFT JOIN dbo.V_TA_Bancos b ON b.IdBanco = c.IdBanco
        WHERE c.Saldo > 0 AND c.Saldo = c.IMPORTE AND LTRIM(RTRIM(ISNULL(c.MONEDA,'1'))) IN ('','1')
          AND (@Cuenta = '' OR LTRIM(RTRIM(c.CUENTA)) = @Cuenta)
          AND (@Unidad = '' OR LTRIM(RTRIM(ISNULL(c.UNEGOCIO,''))) = @Unidad)
        """;

    public Task<IReadOnlyList<CajaChequeCartera>> CarteraAsync(string cuenta, string unidad, CancellationToken ct = default) => EjecutarAsync("Cartera", async cn =>
    {
        var c = await LeerContextoAsync(cn, null, ct);
        // CHEQUESXUNEGOCIO=SI: cada unidad ve solo sus cheques (como el legacy).
        var filtroUnidad = c.Publico.ChequesPorUnidad ? UnidadEfectiva(c, unidad) : "";
        return (IReadOnlyList<CajaChequeCartera>)(await cn.QueryAsync<CajaChequeCartera>(new CommandDefinition(CarteraSql + " ORDER BY c.VENCIMIENTO, c.FECHA;",
            new { Cuenta = (cuenta ?? "").Trim(), Unidad = filtroUnidad }, commandTimeout: 120, cancellationToken: ct))).ToList();
    }, ct);

    private static IEnumerable<CajaChequera> ChequerasDe(IEnumerable<CajaChequera> chequeras, string cuenta)
        => chequeras.Where(q => q.CuentaBanco.Equals(cuenta.Trim(), StringComparison.OrdinalIgnoreCase) || q.CuentaBancoDiferido.Equals(cuenta.Trim(), StringComparison.OrdinalIgnoreCase));

    public Task<CajaProximoCheque> ProximoChequeAsync(string cuentaBanco, string serie, CancellationToken ct = default) => EjecutarAsync("ProximoCheque", async cn =>
    {
        var c = await LeerContextoAsync(cn, null, ct);
        var cuenta = (cuentaBanco ?? "").Trim();
        var propias = ChequerasDe(c.Publico.Chequeras, cuenta).Where(q => (serie ?? "").Trim().Length == 0 || q.Serie.Equals(serie!.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
        if (propias.Count == 0) return new CajaProximoCheque("", (serie ?? "").Trim().ToUpperInvariant(), "", "La cuenta no tiene chequeras con esa serie (Archivos → Chequeras).");
        var emitidos = (await cn.QueryAsync<string>(new CommandDefinition("""
            SELECT LTRIM(RTRIM(NroComprobanteBancario)) FROM dbo.V_ChequesFirmados WHERE LTRIM(RTRIM(CUENTA)) = @Cuenta;
            """, new { Cuenta = cuenta }, commandTimeout: 60, cancellationToken: ct))).ToList();
        foreach (var q in propias)
            if (CajaMovimientosCalculo.ProximoCheque(q, emitidos) is { } n)
                return new CajaProximoCheque(q.IdBanco, q.Serie, n.ToString(Inv), "");
        return new CajaProximoCheque(propias[0].IdBanco, propias[0].Serie, "", "La chequera está agotada: cargá el número a mano o una chequera nueva.");
    }, ct);

    // ── Validación y armado ─────────────────────────────────────────────────────────────────────

    private static string UnidadEfectiva(Contexto c, string? pedida)
    {
        var u = (pedida ?? "").Trim();
        return u.Length == 0 || !c.Usuario.Admin ? c.Usuario.Unidad : u;
    }

    private sealed record Preparado(CajaMovimientoPlan Plan, AsientoTalonario Talonario, string Periodo, string Unidad, string Caja, string Detalle);

    private async Task<Preparado> PrepararAsync(SqlConnection cn, SqlTransaction tx, Contexto c, CajaMovimientoBorrador b, CancellationToken ct)
    {
        var op = b.Operacion;
        var info = c.Publico.Operaciones.First(o => o.Operacion == op);
        if (!info.Disponible) throw Regla(info.Aviso);
        var talonario = c.Talonarios.First(t => t.Codigo.Equals(info.Tc, StringComparison.OrdinalIgnoreCase));

        // Unidad y caja: las del usuario; un administrador puede elegir otras (FrmChange). El asiento y sus centros de costo llevan la elegida.
        var unidad = UnidadEfectiva(c, b.Unidad);
        if (c.Usuario.Admin && unidad.Length > 0 && c.Publico.Unidades.Count > 0 && c.Publico.Unidades.All(x => x.Codigo.TrimStart('0') != unidad.TrimStart('0')))
            throw Regla("La unidad de negocio no existe.");
        var caja = c.Usuario.Admin && (b.Caja ?? "").Trim().Length > 0 ? b.Caja!.Trim() : c.Publico.Caja;
        if (c.Publico.Cajas.Count > 0)
        {
            var cajaInfo = c.Publico.Cajas.FirstOrDefault(x => x.Codigo.TrimStart('0') == caja.TrimStart('0')) ?? throw Regla($"La caja {caja} no existe.");
            if (cajaInfo.Unidad.Length > 0 && unidad.Length > 0 && cajaInfo.Unidad.TrimStart('0') != unidad.TrimStart('0'))
                throw Regla($"La caja {caja} es de otra unidad de negocio.");
        }

        var detalle = (b.Detalle ?? "").Trim();
        if (detalle.Length < 3) throw Regla("Escribí el concepto del movimiento.");
        if (detalle.Length > CajaMovimientosCalculo.LargoDetalle) throw Regla("El concepto es demasiado largo.");
        var renglones = (b.Renglones ?? []).Where(r => r.Medio.Trim().Length > 0 || r.Imputacion.Trim().Length > 0 || r.Importe != 0 || r.Cheque is not null).ToList();
        if (renglones.Count == 0) throw Regla("Cargá al menos un renglón.");
        if (renglones.Count > CajaMovimientosCalculo.MaximoRenglones) throw Regla($"Un movimiento puede tener hasta {CajaMovimientosCalculo.MaximoRenglones} renglones.");

        var periodo = await AsientosService.ValidarFechaAsync(cn, tx, b.Fecha, tocaCaja: true, ct);
        await ValidarCajaAbiertaAsync(cn, tx, caja, b.Fecha, ct);

        var plan = new CajaMovimientoPlan { Tc = talonario.Codigo, Comprobante = $"{talonario.Sucursal:D4}-{Math.Max(talonario.Proximo, 1):D8} X", Fecha = b.Fecha.Date };
        var chequesVistos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var filtroUnidadCartera = c.Publico.ChequesPorUnidad ? unidad : "";
        for (var i = 0; i < renglones.Count; i++)
        {
            var r = renglones[i]; var n = i + 1;
            if (!c.Cuentas.TryGetValue(r.Medio.Trim(), out var medio))
                throw Regla($"Renglón {n}: elegí {(CajaMovimientosCalculo.EsDeBanco(op) ? "la cuenta bancaria" : "el medio de pago")}.");
            if (!CajaMovimientosCalculo.MedioValido(op, medio, c.Publico.Chequeras))
                throw Regla($"Renglón {n}: {medio.Texto} no sirve para {CajaMovimientosCalculo.Nombre(op).ToLowerInvariant()}.");
            if (!c.Cuentas.TryGetValue(r.Imputacion.Trim(), out var imputacion))
                throw Regla($"Renglón {n}: la imputación {r.Imputacion.Trim()} no existe, es un título, está dada de baja o bloqueada, o tu usuario no la puede usar.");
            if (imputacion.Codigo.Equals(medio.Codigo, StringComparison.OrdinalIgnoreCase)) throw Regla($"Renglón {n}: la imputación no puede ser la misma cuenta del medio.");
            if (op == CajaOperacion.DepositoCheques && !imputacion.EsBancaria) throw Regla($"Renglón {n}: el depósito va a una cuenta bancaria ({imputacion.Texto} no lo es).");
            if ((r.Concepto ?? "").Trim().Length > CajaMovimientosCalculo.LargoDetalle - 1) throw Regla($"Renglón {n}: el concepto es demasiado largo.");

            // Moneda extranjera (FrmCotiz): el importe en pesos sale de cantidad × cotización; la otra cuenta queda en pesos.
            decimal importe, cotizacion = 1m;
            var extranjeras = new[] { medio, imputacion }.Where(x => x.EnMonedaExtranjera).Select(x => x.Moneda.Trim()).Distinct().ToList();
            if (extranjeras.Count > 1) throw Regla($"Renglón {n}: el medio y la imputación están en monedas extranjeras distintas.");
            if (extranjeras.Count == 1)
            {
                if (medio.EsChequesTerceros || op == CajaOperacion.EmisionCheques) throw Regla($"Renglón {n}: los cheques se cargan en pesos.");
                if (r.Cantidad <= 0 || r.Cotizacion <= 0) throw Regla($"Renglón {n}: la cuenta es en moneda extranjera: cargá la cantidad y la cotización.");
                if (decimal.Round(r.Cantidad, 2) != r.Cantidad || decimal.Round(r.Cotizacion, 6) != r.Cotizacion || r.Cotizacion > 1_000_000m) throw Regla($"Renglón {n}: revisá la cantidad y la cotización.");
                importe = CajaMovimientosCalculo.Pesos(r.Cantidad, r.Cotizacion); cotizacion = r.Cotizacion;
            }
            else importe = r.Importe;

            var ch = r.Cheque;
            string idBanco = "", nro = "", cuit = "", origenCartera = ""; DateTime? vence = null; var clearing = 0;
            if (CajaMovimientosCalculo.UsaCartera(op, medio))
            {
                // El cheque se vuelve a leer de la cartera: tiene que seguir ahí, completo, en esa cuenta.
                if (ch is null || ch.NroCartera.Trim().Length == 0) throw Regla($"Renglón {n}: elegí el cheque de la cartera.");
                var fila = await cn.QueryFirstOrDefaultAsync<CajaChequeCartera>(new CommandDefinition(CarteraSql + """
                     AND LTRIM(RTRIM(c.IdBanco)) = @Banco AND LTRIM(RTRIM(c.NroComprobanteBancario)) = @Nro AND c.IMPORTE = @Importe;
                    """, new { Cuenta = medio.Codigo, Unidad = filtroUnidadCartera, Banco = ch.IdBanco.Trim(), Nro = ch.NroCartera.Trim(), Importe = ch.ImporteCartera },
                    tx, commandTimeout: 60, cancellationToken: ct))
                    ?? throw Regla($"Renglón {n}: el cheque {ch.NroCartera.Trim()} ya no está en la cartera de {medio.Descripcion} (se entregó, se depositó o cambió). Actualizá la lista.");
                if (!chequesVistos.Add($"{fila.IdBanco}|{fila.NroComprobante}")) throw Regla($"Renglón {n}: el cheque {fila.NroComprobante} está dos veces.");
                (importe, idBanco, nro, vence, clearing, origenCartera) = (fila.Importe, fila.IdBanco, fila.NroComprobante, fila.Vencimiento, fila.Clearing, fila.CuentaOrigen);
            }
            else if (medio.EsChequesTerceros || op == CajaOperacion.EmisionCheques)
            {
                if (ch is null) throw Regla($"Renglón {n}: cargá los datos del cheque.");
                var serie = (ch.Serie ?? "").Trim().ToUpperInvariant(); var numero = (ch.Numero ?? "").Trim();
                if (serie.Length != 1) throw Regla($"Renglón {n}: la serie del cheque es una letra.");
                if (numero.Length is < 1 or > 20 || !numero.All(char.IsDigit)) throw Regla($"Renglón {n}: cargá el número del cheque (solo dígitos).");
                if (ch.Vencimiento is null) throw Regla($"Renglón {n}: cargá la fecha de pago del cheque.");
                if (!CajaMovimientosCalculo.Clearings.Contains(ch.Clearing)) throw Regla($"Renglón {n}: el clearing es 0, 24, 48, 72, 96, 120, 144 o 168 horas.");
                (nro, vence, clearing) = ($"{serie}-{numero}", ch.Vencimiento.Value.Date, ch.Clearing);
                if (!chequesVistos.Add($"{medio.Codigo}|{nro}")) throw Regla($"Renglón {n}: el cheque {nro} está dos veces.");
                if (op == CajaOperacion.EmisionCheques)
                {
                    if (vence < b.Fecha.Date) throw Regla($"Renglón {n}: la fecha de pago del cheque no puede ser anterior a la del movimiento.");
                    var num = long.Parse(numero, Inv);
                    var chequera = ChequerasDe(c.Publico.Chequeras, medio.Codigo).FirstOrDefault(q => q.Serie == serie && num >= q.Desde && num <= q.Hasta)
                        ?? throw Regla($"Renglón {n}: el cheque {nro} no está en ninguna chequera de {medio.Descripcion} (Archivos → Chequeras).");
                    var emitido = await cn.QueryFirstOrDefaultAsync<string?>(new CommandDefinition("""
                        SELECT TOP (1) LTRIM(RTRIM(TC)) + ' ' + LTRIM(RTRIM(SUCURSAL)) + '-' + LTRIM(RTRIM(NUMERO)) + ' del ' + CONVERT(varchar(10), FECHA, 103)
                        FROM dbo.V_ChequesFirmados WITH (UPDLOCK, HOLDLOCK) WHERE LTRIM(RTRIM(CUENTA)) = @Cuenta AND LTRIM(RTRIM(NroComprobanteBancario)) = @Nro;
                        """, new { Cuenta = medio.Codigo, Nro = nro }, tx, commandTimeout: 60, cancellationToken: ct));
                    if (emitido is not null) throw Regla($"Renglón {n}: el cheque propio {nro} ya fue emitido ({emitido}).");
                    idBanco = c.Bancos.Contains(chequera.IdBanco) ? chequera.IdBanco : "";
                }
                else
                {
                    idBanco = (ch.IdBanco ?? "").Trim();
                    if (idBanco.Length == 0 || (c.Bancos.Count > 0 && !c.Bancos.Contains(idBanco))) throw Regla($"Renglón {n}: elegí el banco del cheque.");
                    cuit = new string((ch.Cuit ?? "").Where(char.IsDigit).ToArray());
                    if (cuit.Length is not (0 or 11)) throw Regla($"Renglón {n}: el CUIT del librador tiene 11 dígitos.");
                    var enCartera = await cn.QueryFirstOrDefaultAsync<string?>(new CommandDefinition("""
                        SELECT TOP (1) LTRIM(RTRIM(TC)) + ' ' + LTRIM(RTRIM(SUCURSAL)) + '-' + LTRIM(RTRIM(NUMERO)) FROM dbo.V_ChequesEnCartera
                        WHERE LTRIM(RTRIM(NroComprobanteBancario)) = @Nro AND LTRIM(RTRIM(IdBanco)) = @Banco;
                        """, new { Nro = nro, Banco = idBanco }, tx, commandTimeout: 60, cancellationToken: ct));
                    if (enCartera is not null) throw Regla($"Renglón {n}: el cheque {nro} de ese banco ya está en cartera (entró con {enCartera}).");
                    if (vence < b.Fecha.Date.AddDays(-30)) plan.Avisos.Add($"El cheque {nro} tiene fecha de pago {vence:dd/MM/yyyy}: puede estar vencido.");
                }
            }
            else if (CajaMovimientosCalculo.EsDeBanco(op))
            {
                // Débito / crédito bancario: el banco de la cuenta (BancoCuenta del legacy), si está en la tabla de bancos.
                var q = ChequerasDe(c.Publico.Chequeras, medio.Codigo).FirstOrDefault();
                idBanco = q is not null && c.Bancos.Contains(q.IdBanco) ? q.IdBanco : "";
            }

            if (importe <= 0) throw Regla($"Renglón {n}: cargá el importe.");
            if (decimal.Round(importe, 2) != importe) throw Regla($"Renglón {n}: el importe va con dos decimales.");
            if (importe > 999_999_999_999m) throw Regla($"Renglón {n}: el importe es demasiado grande.");

            var lineas = CajaMovimientosCalculo.Lineas(op, new CajaMovimientosCalculo.Renglon(medio, imputacion, importe, cotizacion, r.Concepto ?? "",
                idBanco, nro, vence, clearing, cuit, origenCartera, r.Centros), detalle, b.Fecha);
            foreach (var l in lineas)
            {
                // Centros de costo: los cargados para la imputación, o la distribución automática de la cuenta (ClsCCosto).
                var tmp = new AsientoRenglon { Cuenta = l.Cuenta, Debe = l.Dh == "D" ? l.Importe : 0, Haber = l.Dh == "H" ? l.Importe : 0, Centros = l.Centros };
                AsientosService.ValidarCentros(tmp, n, c.Publico.Centros, c.Publico.CentrosPorCuenta);
                l.Centros = tmp.Centros;
                l.Banco = c.Publico.Bancos.FirstOrDefault(x => x.IdBanco.Equals(l.IdBanco, StringComparison.OrdinalIgnoreCase))?.Descripcion ?? "";
            }
            plan.Lineas.AddRange(lineas);
        }

        await ValidarConciliacionesAsync(cn, tx, plan.Lineas.Select(l => l.Cuenta), b.Fecha, ct);
        plan.Total = plan.Lineas.Where(l => l.Dh == "D").Sum(l => l.Importe);
        if (plan.Total != plan.Lineas.Where(l => l.Dh == "H").Sum(l => l.Importe)) throw Regla("El asiento no balancea.");
        return new Preparado(plan, talonario, periodo, unidad, caja, detalle);
    }

    /// <summary>EstadoCaja del legacy: no se registran movimientos en una caja cerrada ese día (V_MV_CierreCaja con FechaCierre).</summary>
    private static async Task ValidarCajaAbiertaAsync(SqlConnection cn, SqlTransaction tx, string caja, DateTime fecha, CancellationToken ct)
    {
        var cerrada = await cn.ExecuteScalarAsync<int>(new CommandDefinition("""
            IF OBJECT_ID(N'dbo.V_MV_CierreCaja', N'U') IS NULL SELECT 0
            ELSE SELECT COUNT(*) FROM dbo.V_MV_CierreCaja WHERE LTRIM(RTRIM(IdCaja)) = @Caja AND FechaOperativa >= @Fecha AND FechaOperativa < DATEADD(day, 1, @Fecha) AND FechaCierre IS NOT NULL;
            """, new { Caja = caja.Trim(), Fecha = fecha.Date }, tx, cancellationToken: ct));
        if (cerrada > 0) throw Regla($"La caja {caja.Trim()} está cerrada el {fecha:dd/MM/yyyy}: no se pueden registrar movimientos en ella ese día.");
    }

    /// <summary>ValidaCuentasConc del legacy: una cuenta con conciliación finalizada en ese período no recibe movimientos.</summary>
    private static async Task ValidarConciliacionesAsync(SqlConnection cn, SqlTransaction tx, IEnumerable<string> cuentas, DateTime fecha, CancellationToken ct)
    {
        var lista = cuentas.Select(x => x.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (lista.Count == 0) return;
        var conciliada = await cn.QueryFirstOrDefaultAsync<string?>(new CommandDefinition("""
            IF OBJECT_ID(N'dbo.VT_CUENTAS_CONC') IS NULL SELECT CONVERT(nvarchar(30), NULL)
            ELSE SELECT TOP (1) LTRIM(RTRIM(Cuenta)) FROM dbo.VT_CUENTAS_CONC WHERE LTRIM(RTRIM(Cuenta)) IN @Cuentas AND @Fecha BETWEEN FECHAD AND FECHAH;
            """, new { Cuentas = lista, Fecha = fecha.Date }, tx, cancellationToken: ct));
        if (conciliada is not null) throw Regla($"La cuenta {conciliada} tiene una conciliación finalizada que incluye el {fecha:dd/MM/yyyy}: no se puede registrar ni anular el movimiento.");
    }

    public Task<CajaMovimientoPlan> CalcularAsync(CajaMovimientoBorrador borrador, CancellationToken ct = default) => EjecutarAsync("Calcular", async cn =>
    {
        await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var c = await LeerContextoAsync(cn, tx, ct);
        var p = await PrepararAsync(cn, tx, c, borrador, ct);
        await tx.RollbackAsync(ct);
        return p.Plan;
    }, ct);

    // ── Grabar ──────────────────────────────────────────────────────────────────────────────────

    private sealed class OperacionSql
    {
        public string Tc { get; set; } = ""; public string IdComprobante { get; set; } = ""; public string Periodo { get; set; } = ""; public int Mes { get; set; }
        public int Asiento { get; set; } public string TipoReg { get; set; } = ""; public decimal Total { get; set; }
    }

    private static async Task<CajaMovimientoResultado?> OperacionPreviaAsync(SqlConnection cn, SqlTransaction tx, Guid operacion, CancellationToken ct)
    {
        if (await cn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT CASE WHEN OBJECT_ID(N'dbo.ALFACORE_CAJA_MOV_OPERACION', N'U') IS NULL THEN 0 ELSE 1 END;",
                transaction: tx, cancellationToken: ct)) == 0)
            throw Regla("Falta actualizar la base para Movimientos de caja (ALFACORE_CAJA_MOV_OPERACION). Reiniciá AlfaCore para aplicar la actualización.");
        var o = await cn.QueryFirstOrDefaultAsync<OperacionSql>(new CommandDefinition("""
            SELECT LTRIM(RTRIM(TC)) Tc, LTRIM(RTRIM(IdComprobante)) IdComprobante, LTRIM(RTRIM(Periodo)) Periodo, Mes, Asiento, ISNULL(TipoReg,'') TipoReg, Total
            FROM dbo.ALFACORE_CAJA_MOV_OPERACION WITH (UPDLOCK, HOLDLOCK) WHERE Operacion = @Operacion;
            """, new { Operacion = operacion }, tx, cancellationToken: ct));
        return o is null ? null : Resultado(o.Tc, o.IdComprobante, new AsientoClave(o.Periodo, o.Mes, o.Asiento, o.TipoReg.Trim(), o.Tc, o.IdComprobante[..4], o.IdComprobante[4..12], o.IdComprobante[12..]), o.Total);
    }

    private static CajaMovimientoResultado Resultado(string tc, string idComprobante, AsientoClave clave, decimal total) => new()
    {
        Tc = tc, Comprobante = $"{idComprobante[..4]}-{idComprobante[4..12]} {idComprobante[12..]}", Asiento = clave.Texto, Total = total, Clave = clave
    };

    private static Task RegistrarOperacionAsync(SqlConnection cn, SqlTransaction tx, Guid operacion, string accion, string tc, string idComprobante, AsientoClave k,
        decimal total, string usuario, CancellationToken ct)
        => cn.ExecuteAsync(new CommandDefinition("""
            INSERT INTO dbo.ALFACORE_CAJA_MOV_OPERACION (Operacion, Accion, TC, IdComprobante, Periodo, Mes, Asiento, TipoReg, Total, Usuario, FechaHora)
            VALUES (@Operacion, @Accion, @Tc, @Id, @Periodo, @Mes, @Asiento, @TipoReg, @Total, @Usuario, GETDATE());
            """, new { Operacion = operacion, Accion = accion, Tc = tc, Id = idComprobante, k.Periodo, k.Mes, Asiento = k.Numero, TipoReg = k.TipoReg, Total = total,
                Usuario = usuario.Length > 50 ? usuario[..50] : usuario }, tx, cancellationToken: ct));

    public Task<CajaMovimientoResultado> GrabarAsync(CajaMovimientoBorrador borrador, Guid operacion, CancellationToken ct = default) => EjecutarAsync("Grabar", async cn =>
    {
        await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        // Doble clic o reconexión: la misma operación no se graba dos veces.
        if (await OperacionPreviaAsync(cn, tx, operacion, ct) is { } previa) { await tx.CommitAsync(ct); return previa; }
        var c = await LeerContextoAsync(cn, tx, ct);
        var p = await PrepararAsync(cn, tx, c, borrador, ct);
        var tal = p.Talonario;
        var fecha = borrador.Fecha.Date;

        // Número: el contador del talonario (X_ULTIMO_NRO guarda el próximo), compartido con el Alfa Gestión; nunca uno ya usado.
        var t = await cn.QuerySingleAsync<(int Sucursal, int Proximo, int Desde, int Hasta, DateTime? Vence)>(new CommandDefinition("""
            SELECT TOP (1) CONVERT(int, ISNULL(X_SUC_DEFAULT,1)), CONVERT(int, ISNULL(X_ULTIMO_NRO,0)), CONVERT(int, ISNULL(X_NRO_DESDE,0)), CONVERT(int, ISNULL(X_NRO_HASTA,0)), VenceX
            FROM dbo.V_TA_CPTE WITH (UPDLOCK, HOLDLOCK)
            WHERE LTRIM(RTRIM(CODIGO)) = @Codigo AND LTRIM(RTRIM(ISNULL(UNEGOCIO,''))) = @Unidad AND UPPER(LTRIM(RTRIM(ISNULL(SISTEMA,'')))) = 'CONTABLE';
            """, new { tal.Codigo, tal.Unidad }, tx, cancellationToken: ct));
        if (t.Sucursal is < 1 or > 9999) throw Regla($"El talonario {tal.Codigo} tiene una sucursal inválida.");
        if (t.Vence?.Date < fecha) throw Regla($"El talonario {tal.Codigo} está vencido.");
        var suc = t.Sucursal.ToString("D4", Inv);
        var control = await cn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT CASE WHEN OBJECT_ID(N'dbo.V_MV_CTROL_CPTE', N'U') IS NULL THEN 0 ELSE 1 END;",
            transaction: tx, cancellationToken: ct)) == 1;
        var usado = await cn.ExecuteScalarAsync<int>(new CommandDefinition($"""
            SELECT ISNULL(MAX(n),0) FROM (
                SELECT MAX(CONVERT(int, CASE WHEN LTRIM(RTRIM(NUMERO)) NOT LIKE '%[^0-9]%' THEN NULLIF(LTRIM(RTRIM(NUMERO)),'') ELSE '0' END)) n
                FROM dbo.MV_ASIENTOS WITH (UPDLOCK, HOLDLOCK) WHERE TC = @Codigo AND SUCURSAL = @Suc AND LETRA = 'X'
                {(control ? "UNION ALL SELECT MAX(CONVERT(int, CASE WHEN LTRIM(RTRIM(NUMERO)) NOT LIKE '%[^0-9]%' THEN NULLIF(LTRIM(RTRIM(NUMERO)),'') ELSE '0' END)) FROM dbo.V_MV_CTROL_CPTE WITH (UPDLOCK, HOLDLOCK) WHERE LTRIM(RTRIM(TC)) = @Codigo AND SUCURSAL = @Suc AND LETRA = 'X'" : "")}
            ) x;
            """, new { tal.Codigo, Suc = suc }, tx, commandTimeout: 60, cancellationToken: ct));
        var numero = Math.Max(Math.Max(t.Proximo, Math.Max(t.Desde, 1)), checked(usado + 1));
        if ((t.Hasta > 0 && numero > t.Hasta) || numero > 99_999_999) throw Regla($"El talonario {tal.Codigo} agotó su numeración.");
        var nro = numero.ToString("D8", Inv);
        await cn.ExecuteAsync(new CommandDefinition("""
            UPDATE dbo.V_TA_CPTE SET X_ULTIMO_NRO = @Proximo
            WHERE LTRIM(RTRIM(CODIGO)) = @Codigo AND LTRIM(RTRIM(ISNULL(UNEGOCIO,''))) = @Unidad AND UPPER(LTRIM(RTRIM(ISNULL(SISTEMA,'')))) = 'CONTABLE';
            """, new { Proximo = checked(numero + 1), tal.Codigo, tal.Unidad }, tx, cancellationToken: ct));
        if (control)
            await cn.ExecuteAsync(new CommandDefinition("INSERT INTO dbo.V_MV_CTROL_CPTE (TC, SUCURSAL, NUMERO, LETRA) VALUES (@Tc, @Suc, @Nro, 'X');",
                new { Tc = tal.Codigo, Suc = suc, Nro = nro }, tx, cancellationToken: ct));

        // Subdiario del comprobante (MA_SUBDIARIOSCOMPROBANTES), como el legacy; sin subdiario, el diario general.
        var sub = (await cn.QueryFirstOrDefaultAsync<string?>(new CommandDefinition("""
            IF OBJECT_ID(N'dbo.MA_SUBDIARIOSCOMPROBANTES', N'U') IS NULL OR OBJECT_ID(N'dbo.MA_SUBDIARIOS', N'U') IS NULL SELECT CONVERT(nvarchar(10), NULL)
            ELSE SELECT TOP (1) LTRIM(RTRIM(s.CODIGO)) FROM dbo.MA_SUBDIARIOSCOMPROBANTES c JOIN dbo.MA_SUBDIARIOS s ON LTRIM(RTRIM(s.CODIGO)) = LTRIM(RTRIM(c.Subdiario))
                 WHERE LTRIM(RTRIM(c.TC)) = @Tc;
            """, new { Tc = tal.Codigo }, tx, cancellationToken: ct)) ?? "").Trim();
        var tipoReg = sub.Length > 0 ? sub : CodigoPk.Format("", 4);
        var asiento = await NumeracionAsiento.SiguienteAsync(cn, tx, p.Periodo, fecha.Month, sub, ct);
        var clave = new AsientoClave(p.Periodo, fecha.Month, asiento, sub, tal.Codigo, suc, nro, "X");
        var usuario = c.Usuario.Nombre;

        for (var i = 0; i < p.Plan.Lineas.Count; i++)
        {
            var l = p.Plan.Lineas[i];
            await cn.ExecuteAsync(new CommandDefinition("""
                INSERT INTO dbo.MV_ASIENTOS (CUENTA, SECUENCIA, MES_OPERATIVO, [NUMERO ASIENTO], FECHA, DETALLE, TC, SUCURSAL, NUMERO, LETRA,
                    [DEBE-HABER], IMPORTE, MONEDA, COTIZACION, PERIODO, CABIMPORTE, TIPO_REG, CONTABILIZADO, FechaHora_Grabacion, FechaSubdiario,
                    USUARIO_LOGEADO, IdCajas, UNEGOCIO, VENCIMIENTO, ES_SALDO_APERTURA, NroComprobanteBancario, IdBanco, Clearing, ChPropio, CuentaOrigen, CuentaDestino, TJ_Observaciones)
                VALUES (@Cuenta, @Secuencia, @Mes, @Asiento, @Fecha, @Detalle, @Tc, @Suc, @Nro, 'X',
                    @Dh, @Importe, @Moneda, @Cotizacion, @Periodo, @Total, @TipoReg, 0, GETDATE(), @Fecha,
                    @Usuario, @Caja, @Unidad, @Vencimiento, 0, @NroCheque, @IdBanco, @Clearing, @ChPropio, @Origen, @Destino, @Cuit);
                """, new
            {
                Cuenta = l.Cuenta.Trim(), Secuencia = i + 1, Mes = fecha.Month, Asiento = asiento, Fecha = fecha, l.Detalle, Tc = tal.Codigo, Suc = suc, Nro = nro,
                l.Dh, l.Importe, Moneda = CodigoPk.Format(l.Moneda, 4), l.Cotizacion, Periodo = p.Periodo, Total = p.Plan.Total, TipoReg = tipoReg,
                Usuario = usuario, Caja = CodigoPk.Format(p.Caja, 4), Unidad = CodigoPk.Format(p.Unidad, 4), Vencimiento = (l.Vencimiento ?? fecha).Date,
                NroCheque = l.NroCheque.Length > 0 ? l.NroCheque : null, IdBanco = l.IdBanco.Length > 0 ? CodigoPk.Format(l.IdBanco, 4) : null,
                Clearing = l.ConDatosBanco ? l.Clearing : null, ChPropio = l.ChPropio,
                Origen = l.ConDatosBanco && l.CuentaOrigen.Length > 0 ? l.CuentaOrigen : null, Destino = l.ConDatosBanco && l.CuentaDestino.Length > 0 ? l.CuentaDestino : null,
                Cuit = l.Cuit.Length > 0 ? l.Cuit : null
            }, tx, cancellationToken: ct));
            foreach (var cc in l.Centros)
                await cn.ExecuteAsync(new CommandDefinition("""
                    INSERT INTO dbo.MV_ASIENTOSCCOSTO (PERIODO, MES_OPERATIVO, [NUMERO ASIENTO], CUENTA, SECUENCIA, [DEBE-HABER], MONEDA, CCOSTO, PORCENTAJE,
                        FechaHora_Grabacion, Tipo_Reg, Importe, Fecha, UNEGOCIO)
                    VALUES (@Periodo, @Mes, @Asiento, @Cuenta, @Secuencia, @Dh, @Moneda, @CCosto, @Porcentaje, GETDATE(), @TipoReg, @Importe, @Fecha, @Unidad);
                    """, new
                {
                    Periodo = p.Periodo, Mes = fecha.Month, Asiento = asiento, Cuenta = l.Cuenta.Trim(), Secuencia = i + 1, l.Dh, Moneda = CodigoPk.Format(l.Moneda, 4),
                    CCosto = CodigoPk.Format(cc.CCosto, 4), Porcentaje = (double)cc.Porcentaje, TipoReg = tipoReg, cc.Importe, Fecha = fecha, Unidad = CodigoPk.Format(p.Unidad, 4)
                }, tx, cancellationToken: ct));
        }
        var control2 = await cn.QuerySingleAsync<(int Renglones, decimal Saldo)>(new CommandDefinition($"""
            SELECT COUNT(*), ISNULL(SUM(CASE WHEN a.[DEBE-HABER] = 'D' THEN a.IMPORTE ELSE -a.IMPORTE END),0) FROM dbo.MV_ASIENTOS a
            WHERE LTRIM(RTRIM(a.PERIODO)) = @Periodo AND a.MES_OPERATIVO = @Mes AND a.[NUMERO ASIENTO] = @Numero AND ISNULL(LTRIM(RTRIM(a.TIPO_REG)),'') = @TipoReg
              {AsientosService.FiltroCpte("a")};
            """, AsientosService.Parametros(clave), tx, cancellationToken: ct));
        if (control2.Renglones != p.Plan.Lineas.Count || control2.Saldo != 0) throw Regla("El asiento no quedó completo y balanceado. No se grabó.");
        var id = suc + nro + "X";
        await ComprobanteAcciones.RegistrarAsync(cn, tx, tal.Codigo, id, ComprobanteAcciones.Alta, usuario, Proceso, ct,
            asiento: asiento, periodo: p.Periodo, tipoReg: tipoReg, fecha: fecha, cuenta: p.Plan.Lineas[0].Cuenta);
        await RegistrarOperacionAsync(cn, tx, operacion, "A", tal.Codigo, id, clave, p.Plan.Total, usuario, ct);
        await tx.CommitAsync(ct);
        await events.LogAuditAsync(Modulo, "Alta", "MV_ASIENTOS", $"{tal.Codigo} {suc}-{nro}",
            $"{CajaMovimientosCalculo.Nombre(borrador.Operacion)} {tal.Codigo} {suc}-{nro} (asiento {clave.Texto}) por {p.Plan.Total:N2}: {p.Detalle}.",
            new { operacion = borrador.Operacion.ToString(), clave.Periodo, clave.Mes, clave.Numero, tc = tal.Codigo, suc, nro, total = p.Plan.Total, caja = p.Caja, unidad = p.Unidad, renglones = p.Plan.Lineas.Count },
            CancellationToken.None);
        return Resultado(tal.Codigo, id, clave, p.Plan.Total);
    }, ct);

    // ── Lista y consulta ────────────────────────────────────────────────────────────────────────

    public Task<CajaMovimientoPagina> ListarAsync(CajaMovimientoFiltro f, CancellationToken ct = default)
        => EjecutarAsync("Listar", cn => ListarCoreAsync(cn, f, Math.Clamp(f.TamanoPagina, 10, 200), ct), ct);

    /// <summary>Máximo de comprobantes de una exportación (Excel o PDF).</summary>
    internal const int MaximoExportar = 5000;

    public Task<CajaMovimientosArchivo> ExportarAsync(CajaMovimientoFiltro f, bool pdf, string filtros, CancellationToken ct = default)
        => EjecutarAsync("Exportar", async cn =>
        {
            var copia = new CajaMovimientoFiltro
            {
                Desde = f.Desde, Hasta = f.Hasta, Texto = f.Texto, Caja = f.Caja, Unidad = f.Unidad, Medios = [.. f.Medios], Cuentas = [.. f.Cuentas],
                Imputaciones = [.. f.Imputaciones], IncluirRetenciones = f.IncluirRetenciones, MostrarImputacion = f.MostrarImputacion,
                SoloCajaYBancos = f.SoloCajaYBancos, Pagina = 1
            };
            var pagina = await ListarCoreAsync(cn, copia, MaximoExportar, ct);
            if (pagina.Filas.Count == 0) throw Regla("No hay movimientos para exportar con esos filtros.");
            var c = await LeerContextoAsync(cn, null, ct);
            var cajas = c.Publico.Cajas.ToDictionary(x => x.Codigo, x => x.Descripcion, StringComparer.OrdinalIgnoreCase);
            var datos = new CajaMovimientosExportacion(pagina, filtros, copia.MostrarImputacion, cajas, pagina.Total > pagina.Filas.Count);
            var nombre = $"movimientos_caja_{(f.Desde ?? DateTime.Today):yyyyMMdd}_{(f.Hasta ?? DateTime.Today):yyyyMMdd}";
            await events.LogAuditAsync(Modulo, "Exportar", "MV_ASIENTOS", pdf ? "PDF" : "Excel",
                $"Exportó {pagina.Filas.Count} movimientos de caja y bancos a {(pdf ? "PDF" : "Excel")} ({filtros}).", null, CancellationToken.None);
            return pdf
                ? new CajaMovimientosArchivo(CajaMovimientosExportador.Pdf(datos), nombre + ".pdf", "application/pdf")
                : new CajaMovimientosArchivo(CajaMovimientosExportador.Excel(datos), nombre + ".xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        }, ct);

    private async Task<CajaMovimientoPagina> ListarCoreAsync(SqlConnection cn, CajaMovimientoFiltro f, int tam, CancellationToken ct)
    {
        var c = await LeerContextoAsync(cn, null, ct);
        var tcs = c.TcsCyb;
        if (f.SoloCajaYBancos && tcs.Count == 0) return new CajaMovimientoPagina { TamanoPagina = tam };
        var desde = (f.Desde ?? new DateTime(1900, 1, 1)).Date; var hasta = (f.Hasta ?? new DateTime(2100, 12, 31)).Date;
        if (hasta < desde) throw Regla("La fecha hasta es anterior a la fecha desde.");
        var medios = (f.Medios ?? []).Select(x => (x ?? "").Trim().ToUpperInvariant()).Where(x => x.Length > 0).Distinct().ToList();
        if (medios.Any(m => CajaMovimientosCalculo.GruposMedio.All(g => g.Clave != m))) throw Regla("El medio de pago elegido no existe.");
        if (!f.IncluirRetenciones) medios.Remove("RT");
        var cuentas = (f.Cuentas ?? []).Select(x => (x ?? "").Trim()).Where(x => x.Length is > 0 and <= 30).Distinct(StringComparer.OrdinalIgnoreCase).Take(100).ToList();
        var imputaciones = (f.Imputaciones ?? []).Select(x => (x ?? "").Trim()).Where(x => x.Length is > 0 and <= 30).Distinct(StringComparer.OrdinalIgnoreCase).Take(50).ToList();
        var texto = (f.Texto ?? "").Trim();
        var like = texto.Length == 0 ? "" : "%" + Escapar(texto) + "%";
        decimal? importe = decimal.TryParse(texto.Replace(".", "").Replace(',', '.'), NumberStyles.Number, Inv, out var imp) && texto.Any(char.IsDigit) ? imp : null;
        var args = new DynamicParameters(new
        {
            Tcs = tcs, SoloCyb = f.SoloCajaYBancos, Desde = desde, Hasta = hasta, Like = like, Importe = importe, Caja = (f.Caja ?? "").Trim(),
            Unidad = (f.Unidad ?? "").Trim(), Medios = medios.Count == 0 ? ["-"] : medios, HayMedios = medios.Count > 0,
            Cuentas = cuentas.Count == 0 ? ["-"] : cuentas, HayCuentas = cuentas.Count > 0, ConRet = f.IncluirRetenciones,
            HayImp = imputaciones.Count > 0, Desplazar = (Math.Max(f.Pagina, 1) - 1) * tam, Tam = tam
        });
        for (var i = 0; i < imputaciones.Count; i++) args.Add($"Imp{i}", Escapar(imputaciones[i]) + "%");
        string Imputada(string alias) => imputaciones.Count == 0 ? "1 = 0" : "(" + string.Join(" OR ", imputaciones.Select((_, i) => $"{alias}.CUENTA LIKE @Imp{i}")) + ")";

        var g = CajaMovimientosCalculo.GrupoMedioSql("m");
        // Medio de pago: cuentas con MEDIODEPAGO o TipoVista BC (las retenciones solo si se piden; si no, son imputación).
        var esMedioBase = $"{g} <> '' AND (@ConRet = 1 OR {g} <> 'RT')";
        // Renglón de medio que entra en el filtro de medios y de cuentas.
        var esMedio = $"{esMedioBase} AND (@HayMedios = 0 OR {g} IN @Medios) AND (@HayCuentas = 0 OR LTRIM(RTRIM(a.CUENTA)) IN @Cuentas)";
        // Renglón de imputación (contrapartida) de las cuentas filtradas.
        var esImputada = $"CASE WHEN {esMedioBase} THEN 0 WHEN {Imputada("a")} THEN 1 ELSE 0 END";
        // Sin asientos de cierre ni de apertura de ejercicio.
        var donde = """
            WHERE a.FECHA >= @Desde AND a.FECHA < DATEADD(day, 1, @Hasta)
              AND ISNULL(a.EsCierre, 0) = 0 AND ISNULL(a.ES_SALDO_APERTURA, 0) = 0
              AND (@SoloCyb = 0 OR (LTRIM(RTRIM(a.TC)) IN @Tcs AND LTRIM(RTRIM(a.LETRA)) = 'X'))
              AND (@Unidad = '' OR LTRIM(RTRIM(ISNULL(a.UNEGOCIO,''))) = @Unidad)
            """;
        const string grupo = "a.PERIODO, a.MES_OPERATIVO, a.[NUMERO ASIENTO], a.TIPO_REG, LTRIM(RTRIM(a.TC)), LTRIM(RTRIM(a.SUCURSAL)), LTRIM(RTRIM(a.NUMERO)), LTRIM(RTRIM(a.LETRA))";
        var baseSql = $"""
            FROM dbo.MV_ASIENTOS a
            LEFT JOIN dbo.MA_CUENTAS m ON m.CODIGO = a.CUENTA
            {donde}
            GROUP BY {grupo}
            HAVING SUM(CASE WHEN {esMedio} THEN 1 ELSE 0 END) > 0
               AND (@HayImp = 0 OR MAX({esImputada}) = 1)
               AND (@Caja = '' OR MAX(CASE WHEN LTRIM(RTRIM(ISNULL(a.IdCajas,''))) = @Caja THEN 1 ELSE 0 END) = 1)
               AND (@Like = '' OR MAX(CASE WHEN CONVERT(nvarchar(200), a.DETALLE) LIKE @Like OR a.CUENTA LIKE @Like OR CONVERT(nvarchar(200), m.DESCRIPCION) LIKE @Like
                        OR a.USUARIO_LOGEADO LIKE @Like OR a.NroComprobanteBancario LIKE @Like OR a.NUMERO LIKE @Like
                        OR LTRIM(RTRIM(a.TC)) + ' ' + LTRIM(RTRIM(a.SUCURSAL)) + '-' + LTRIM(RTRIM(a.NUMERO)) LIKE @Like
                        OR (@Importe IS NOT NULL AND a.IMPORTE = @Importe) THEN 1 ELSE 0 END) = 1)
            """;
        var ingresos = $"SUM(CASE WHEN {esMedio} AND a.[DEBE-HABER] = 'D' THEN a.IMPORTE ELSE 0 END)";
        var egresos = $"SUM(CASE WHEN {esMedio} AND a.[DEBE-HABER] = 'H' THEN a.IMPORTE ELSE 0 END)";
        var totales = await cn.QuerySingleAsync<(int Total, decimal Ingresos, decimal Egresos, decimal Imputado)>(new CommandDefinition($"""
            SELECT COUNT(*), ISNULL(SUM(q.Ing), 0), ISNULL(SUM(q.Egr), 0), ISNULL(SUM(q.Imp), 0) FROM (
                SELECT {ingresos} Ing, {egresos} Egr,
                       SUM(CASE WHEN {esImputada} = 1 THEN CASE WHEN a.[DEBE-HABER] = 'D' THEN a.IMPORTE ELSE -a.IMPORTE END ELSE 0 END) Imp
                {baseSql}) q;
            """, args, commandTimeout: 120, cancellationToken: ct));
        var mediosSql = string.Join(" + ", CajaMovimientosCalculo.GruposMedio.Select(x => $"CASE WHEN MAX(CASE WHEN {esMedioBase} AND {g} = '{x.Clave}' THEN 1 ELSE 0 END) = 1 THEN '{x.Clave} ' ELSE '' END"));
        var paginaSql = $"""
            SELECT * FROM (
                SELECT ROW_NUMBER() OVER (ORDER BY MIN(a.FECHA) DESC, MAX(a.FechaHora_Grabacion) DESC, a.[NUMERO ASIENTO] DESC) Fila,
                       a.PERIODO kP, a.MES_OPERATIVO kM, a.[NUMERO ASIENTO] kN, a.TIPO_REG kT,
                       LTRIM(RTRIM(a.PERIODO)) Periodo, CONVERT(int, a.MES_OPERATIVO) Mes, CONVERT(int, a.[NUMERO ASIENTO]) Numero, LTRIM(RTRIM(ISNULL(a.TIPO_REG,''))) TipoReg,
                       MIN(a.FECHA) Fecha, LTRIM(RTRIM(a.TC)) Tc, LTRIM(RTRIM(a.SUCURSAL)) Sucursal, LTRIM(RTRIM(a.NUMERO)) NumeroCpte, LTRIM(RTRIM(a.LETRA)) Letra,
                       ISNULL(MAX(CASE WHEN RIGHT(RTRIM(CONVERT(nvarchar(200), a.DETALLE)), 1) <> '.' THEN LEFT(LTRIM(RTRIM(CONVERT(nvarchar(200), a.DETALLE))), 120) END),
                              MAX(LEFT(LTRIM(RTRIM(ISNULL(CONVERT(nvarchar(200), a.DETALLE),''))), 120))) Detalle,
                       SUM(CASE WHEN a.[DEBE-HABER] = 'D' THEN a.IMPORTE ELSE 0 END) Total,
                       {ingresos} Ingresos, {egresos} Egresos, {mediosSql} MediosClaves,
                       MAX(LTRIM(RTRIM(ISNULL(a.IdCajas,'')))) Caja, MAX(LTRIM(RTRIM(ISNULL(a.UNEGOCIO,'')))) Unidad, MAX(LTRIM(RTRIM(ISNULL(a.USUARIO_LOGEADO,'')))) Usuario
                {baseSql}
            ) q WHERE q.Fila > @Desplazar AND q.Fila <= @Desplazar + @Tam
            """;
        var filas = (await cn.QueryAsync<CajaMovimientoResumen>(new CommandDefinition(paginaSql + " ORDER BY q.Fila;", args, commandTimeout: 120, cancellationToken: ct))).ToList();
        foreach (var x in filas) { x.Detalle = x.Detalle.TrimEnd('.'); x.MediosClaves = x.MediosClaves.Trim(); }

        if (f.MostrarImputacion && filas.Count > 0)
        {
            // Contrapartidas de los comprobantes de la página: los renglones que no son medio de pago, sumados por cuenta.
            var gi = CajaMovimientosCalculo.GrupoMedioSql("mi");
            var lineas = await cn.QueryAsync<ImputacionSql>(new CommandDefinition($"""
                SELECT LTRIM(RTRIM(k.Periodo)) Periodo, k.Mes, k.Numero, k.TipoReg, k.Tc, k.Sucursal, k.NumeroCpte, k.Letra,
                       LTRIM(RTRIM(i.CUENTA)) Cuenta, MAX(LTRIM(RTRIM(ISNULL(mi.DESCRIPCION,'')))) Nombre,
                       SUM(CASE WHEN i.[DEBE-HABER] = 'D' THEN i.IMPORTE ELSE 0 END) Debe, SUM(CASE WHEN i.[DEBE-HABER] = 'H' THEN i.IMPORTE ELSE 0 END) Haber
                FROM ({paginaSql}) k
                JOIN dbo.MV_ASIENTOS i ON i.PERIODO = k.kP AND i.MES_OPERATIVO = k.kM AND i.[NUMERO ASIENTO] = k.kN AND ISNULL(i.TIPO_REG,'') = ISNULL(k.kT,'')
                     AND LTRIM(RTRIM(i.TC)) = k.Tc AND LTRIM(RTRIM(i.SUCURSAL)) = k.Sucursal AND LTRIM(RTRIM(i.NUMERO)) = k.NumeroCpte AND LTRIM(RTRIM(i.LETRA)) = k.Letra
                LEFT JOIN dbo.MA_CUENTAS mi ON mi.CODIGO = i.CUENTA
                WHERE NOT ({gi} <> '' AND (@ConRet = 1 OR {gi} <> 'RT'))
                GROUP BY k.Fila, k.Periodo, k.Mes, k.Numero, k.TipoReg, k.Tc, k.Sucursal, k.NumeroCpte, k.Letra, LTRIM(RTRIM(i.CUENTA))
                ORDER BY k.Fila, MIN(i.SECUENCIA);
                """, args, commandTimeout: 120, cancellationToken: ct));
            var porClave = filas.ToDictionary(x => x.ClaveTexto);
            foreach (var l in lineas)
                if (porClave.TryGetValue($"{l.Periodo}|{l.Mes}|{l.Numero}|{l.TipoReg}|{l.Tc}|{l.Sucursal}|{l.NumeroCpte}|{l.Letra}", out var fila))
                    fila.Imputacion.Add(new CajaImputacionLinea { Cuenta = l.Cuenta, Nombre = l.Nombre, Debe = l.Debe, Haber = l.Haber });
        }

        // Tarjetas: totales por grupo de medio a nivel renglón (la caja y las cuentas filtran el renglón del medio; el filtro de
        // imputación, el comprobante). No aplican el filtro de medios: así se ve cada medio y se puede sumar o sacar tocándolo.
        var gk = CajaMovimientosCalculo.GrupoMedioSql("mk");
        var resumen = (await cn.QueryAsync<CajaMedioResumen>(new CommandDefinition($"""
            SELECT {g} Clave,
                   SUM(CASE WHEN a.[DEBE-HABER] = 'D' THEN a.IMPORTE ELSE 0 END) Ingresos,
                   SUM(CASE WHEN a.[DEBE-HABER] = 'H' THEN a.IMPORTE ELSE 0 END) Egresos,
                   COUNT(DISTINCT LTRIM(RTRIM(a.TC)) + '|' + LTRIM(RTRIM(a.SUCURSAL)) + '|' + LTRIM(RTRIM(a.NUMERO)) + '|' + LTRIM(RTRIM(a.LETRA))) Comprobantes
            FROM dbo.MV_ASIENTOS a
            LEFT JOIN dbo.MA_CUENTAS m ON m.CODIGO = a.CUENTA
            {donde}
              AND {esMedioBase} AND (@HayCuentas = 0 OR LTRIM(RTRIM(a.CUENTA)) IN @Cuentas)
              AND (@Caja = '' OR LTRIM(RTRIM(ISNULL(a.IdCajas,''))) = @Caja)
              AND (@HayImp = 0 OR EXISTS (
                    SELECT 1 FROM dbo.MV_ASIENTOS k LEFT JOIN dbo.MA_CUENTAS mk ON mk.CODIGO = k.CUENTA
                    WHERE k.PERIODO = a.PERIODO AND k.MES_OPERATIVO = a.MES_OPERATIVO AND k.[NUMERO ASIENTO] = a.[NUMERO ASIENTO] AND ISNULL(k.TIPO_REG,'') = ISNULL(a.TIPO_REG,'')
                      AND k.TC = a.TC AND k.SUCURSAL = a.SUCURSAL AND k.NUMERO = a.NUMERO AND k.LETRA = a.LETRA
                      AND NOT ({gk} <> '' AND (@ConRet = 1 OR {gk} <> 'RT')) AND {Imputada("k")}))
            GROUP BY {g};
            """, args, commandTimeout: 120, cancellationToken: ct))).ToDictionary(x => x.Clave);
        var tarjetas = CajaMovimientosCalculo.GruposMedio
            .Where(x => f.IncluirRetenciones || x.Clave != "RT")
            .Select(x => resumen.TryGetValue(x.Clave, out var r)
                ? new CajaMedioResumen { Clave = x.Clave, Nombre = x.Nombre, Icono = x.Icono, Ingresos = r.Ingresos, Egresos = r.Egresos, Comprobantes = r.Comprobantes }
                : new CajaMedioResumen { Clave = x.Clave, Nombre = x.Nombre, Icono = x.Icono })
            // Siempre las principales; las demás solo si tuvieron movimiento.
            .Where(x => x.Comprobantes > 0 || x.Clave is "EF" or "BC" or "CH" or "TJ")
            .ToList();
        return new CajaMovimientoPagina
        {
            Filas = filas, Medios = tarjetas, Total = totales.Total, TotalIngresos = totales.Ingresos, TotalEgresos = totales.Egresos,
            TotalImputado = totales.Imputado, Pagina = Math.Max(f.Pagina, 1), TamanoPagina = tam
        };
    }

    private static string Escapar(string texto) => texto.Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]");

    private sealed class ImputacionSql
    {
        public string Periodo { get; set; } = ""; public int Mes { get; set; } public int Numero { get; set; } public string TipoReg { get; set; } = "";
        public string Tc { get; set; } = ""; public string Sucursal { get; set; } = ""; public string NumeroCpte { get; set; } = ""; public string Letra { get; set; } = "";
        public string Cuenta { get; set; } = ""; public string Nombre { get; set; } = ""; public decimal Debe { get; set; } public decimal Haber { get; set; }
    }

    private sealed class LineaSql
    {
        public int Secuencia { get; set; } public DateTime Fecha { get; set; } public string Tc { get; set; } = ""; public string Sucursal { get; set; } = "";
        public string Numero { get; set; } = ""; public string Letra { get; set; } = ""; public string Cuenta { get; set; } = ""; public string CuentaNombre { get; set; } = "";
        public string MedioDePago { get; set; } = ""; public string Dh { get; set; } = ""; public decimal Importe { get; set; } public string Moneda { get; set; } = "";
        public decimal Cotizacion { get; set; } public string Detalle { get; set; } = ""; public DateTime? Vencimiento { get; set; } public string Unidad { get; set; } = "";
        public string Caja { get; set; } = ""; public string Usuario { get; set; } = ""; public DateTime? Grabado { get; set; } public string NroCheque { get; set; } = "";
        public string IdBanco { get; set; } = ""; public string Banco { get; set; } = ""; public int? Clearing { get; set; } public bool ChPropio { get; set; }
        public string CuentaOrigen { get; set; } = ""; public string CuentaDestino { get; set; } = ""; public string Cuit { get; set; } = "";
        public string LivaTipo { get; set; } = ""; public bool Conciliado { get; set; } public bool Cierre { get; set; } public bool Resumen { get; set; }
        public string TcOrigen { get; set; } = ""; public string CpteOrigen { get; set; } = "";
    }

    private static async Task<List<LineaSql>> LineasAsync(SqlConnection cn, SqlTransaction? tx, AsientoClave k, bool bloquear, CancellationToken ct)
        => (await cn.QueryAsync<LineaSql>(new CommandDefinition($"""
            SELECT CONVERT(int, a.SECUENCIA) Secuencia, a.FECHA Fecha, LTRIM(RTRIM(a.TC)) Tc, LTRIM(RTRIM(a.SUCURSAL)) Sucursal, LTRIM(RTRIM(a.NUMERO)) Numero,
                   LTRIM(RTRIM(a.LETRA)) Letra, LTRIM(RTRIM(a.CUENTA)) Cuenta, LTRIM(RTRIM(ISNULL(c.DESCRIPCION,''))) CuentaNombre, LTRIM(RTRIM(ISNULL(c.MedioDePago,''))) MedioDePago,
                   a.[DEBE-HABER] Dh, ISNULL(a.IMPORTE,0) Importe, LTRIM(RTRIM(ISNULL(a.MONEDA,''))) Moneda, ISNULL(a.COTIZACION,1) Cotizacion,
                   ISNULL(CONVERT(nvarchar(200), a.DETALLE),'') Detalle, a.VENCIMIENTO Vencimiento, LTRIM(RTRIM(ISNULL(a.UNEGOCIO,''))) Unidad,
                   LTRIM(RTRIM(ISNULL(a.IdCajas,''))) Caja, LTRIM(RTRIM(ISNULL(a.USUARIO_LOGEADO,''))) Usuario, a.FechaHora_Grabacion Grabado,
                   LTRIM(RTRIM(ISNULL(a.NroComprobanteBancario,''))) NroCheque, LTRIM(RTRIM(ISNULL(a.IdBanco,''))) IdBanco, LTRIM(RTRIM(ISNULL(b.Descripcion,''))) Banco,
                   a.Clearing Clearing, CONVERT(bit, ISNULL(a.ChPropio,0)) ChPropio, LTRIM(RTRIM(ISNULL(a.CuentaOrigen,''))) CuentaOrigen,
                   LTRIM(RTRIM(ISNULL(a.CuentaDestino,''))) CuentaDestino, LTRIM(RTRIM(ISNULL(a.TJ_Observaciones,''))) Cuit,
                   LTRIM(RTRIM(ISNULL(a.LIVA_TIPO,''))) LivaTipo, CONVERT(bit, ISNULL(a.Conciliado,0)) Conciliado, CONVERT(bit, ISNULL(a.EsCierre,0)) Cierre,
                   CONVERT(bit, ISNULL(a.EsResumen,0)) Resumen, LTRIM(RTRIM(ISNULL(a.Tc_Origen,''))) TcOrigen, LTRIM(RTRIM(ISNULL(a.CPTE_ORIGEN,''))) CpteOrigen
            FROM dbo.MV_ASIENTOS a {(bloquear ? "WITH (UPDLOCK, HOLDLOCK)" : "")}
            LEFT JOIN dbo.MA_CUENTAS c ON c.CODIGO = a.CUENTA
            LEFT JOIN dbo.V_TA_Bancos b ON b.IdBanco = a.IdBanco
            WHERE LTRIM(RTRIM(a.PERIODO)) = @Periodo AND a.MES_OPERATIVO = @Mes AND a.[NUMERO ASIENTO] = @Numero AND ISNULL(LTRIM(RTRIM(a.TIPO_REG)),'') = @TipoReg
              {AsientosService.FiltroCpte("a")}
            ORDER BY a.SECUENCIA;
            """, AsientosService.Parametros(k), tx, commandTimeout: 60, cancellationToken: ct))).ToList();

    /// <summary>Por qué un movimiento no se anula desde acá (vacío = se puede). Los controles de fecha, caja y cheques se hacen al anular.</summary>
    internal static string MotivoNoAnulable(IReadOnlyList<(string Tc, string LivaTipo, bool Conciliado, bool Cierre, bool Resumen, string TcOrigen, string CpteOrigen, string Caja, string Comprobante)> r,
        IReadOnlyCollection<string> tcsCyb, bool puedeAnular)
    {
        if (r.Count == 0) return "El movimiento no existe (puede haberse anulado).";
        if (!tcsCyb.Contains(r[0].Tc, StringComparer.OrdinalIgnoreCase)) return $"El comprobante {r[0].Tc} no es de movimientos de caja y bancos.";
        if (r.Any(x => x.Resumen || x.Cierre)) return "Es un asiento de cierre o resumen.";
        if (r.Any(x => x.LivaTipo.Length > 0)) return "Está en el libro de IVA: se corrige desde su comprobante.";
        if (r.Any(x => x.Conciliado)) return "Tiene movimientos conciliados con el banco.";
        if (r.Any(x => x.CpteOrigen.Length > 0 || x.TcOrigen.Length > 0)) return "Lo generó otro proceso (conciliación, cierre de caja, punto de venta o transferencia): se anula desde ahí.";
        if (r.Select(x => x.Comprobante).Distinct().Count() > 1) return "El asiento agrupa más de un comprobante.";
        if (r.Select(x => x.Caja).Distinct().Count() > 1) return "Es una transferencia entre cajas.";
        if (!puedeAnular) return "Tu usuario no tiene permiso para anular (Anular asientos, en el usuario).";
        return "";
    }

    private static string Motivo(List<LineaSql> r, Contexto c)
        => MotivoNoAnulable(r.Select(x => (x.Tc, x.LivaTipo, x.Conciliado, x.Cierre, x.Resumen, x.TcOrigen, x.CpteOrigen, x.Caja, x.Tc + x.Sucursal + x.Numero + x.Letra)).ToList(),
            c.TcsCyb, c.Usuario.Anular);

    private static string Huella(List<LineaSql> r) => AsientosService.Huella(r.Select(x => (x.Cuenta, x.Dh, x.Importe, x.Detalle, x.Fecha)));

    public Task<CajaMovimientoDetalle> VerAsync(AsientoClave clave, CancellationToken ct = default) => EjecutarAsync("Ver", async cn =>
    {
        var c = await LeerContextoAsync(cn, null, ct);
        var r = await LineasAsync(cn, null, clave, false, ct);
        if (r.Count == 0) throw Regla("El movimiento no existe (puede haberse anulado).");
        var p = r[0];
        var detalle = r.Select(x => x.Detalle.Trim()).FirstOrDefault(d => d.Length > 0 && !d.EndsWith('.')) ?? p.Detalle.Trim().TrimEnd('.');
        var motivo = Motivo(r, c);
        return new CajaMovimientoDetalle
        {
            Clave = clave, Fecha = p.Fecha, Tc = p.Tc, Comprobante = $"{p.Sucursal}-{p.Numero} {p.Letra}", Detalle = detalle, Caja = p.Caja, Unidad = p.Unidad,
            Usuario = p.Usuario, Grabado = p.Grabado, Total = r.Where(x => x.Dh == "D").Sum(x => x.Importe),
            Lineas = r.Select(x => new CajaAsientoLinea
            {
                Cuenta = x.Cuenta, CuentaNombre = x.CuentaNombre, Dh = x.Dh, Importe = x.Importe, Moneda = x.Moneda.Length == 0 ? "1" : x.Moneda, Cotizacion = x.Cotizacion,
                Detalle = x.Detalle.Trim().EndsWith('.') ? x.Detalle.Trim().TrimEnd('.') : "", Vencimiento = x.Vencimiento, IdBanco = x.IdBanco, Banco = x.Banco,
                NroCheque = x.NroCheque, Clearing = x.Clearing, ChPropio = x.ChPropio, CuentaOrigen = x.CuentaOrigen, CuentaDestino = x.CuentaDestino, Cuit = x.Cuit,
                ConDatosBanco = x.IdBanco.Length > 0 || x.NroCheque.Length > 0
            }).ToList(),
            Anulable = motivo.Length == 0, MotivoNoAnulable = motivo, Huella = Huella(r)
        };
    }, ct);

    // ── Anular ──────────────────────────────────────────────────────────────────────────────────

    public Task<CajaMovimientoResultado> AnularAsync(AsientoClave k, string huella, Guid operacion, CancellationToken ct = default) => EjecutarAsync("Anular", async cn =>
    {
        await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (await OperacionPreviaAsync(cn, tx, operacion, ct) is { } previa) { await tx.CommitAsync(ct); return previa; }
        var c = await LeerContextoAsync(cn, tx, ct);
        var r = await LineasAsync(cn, tx, k, bloquear: true, ct);
        var motivo = Motivo(r, c);
        if (motivo.Length > 0) throw Regla(motivo);
        if (Huella(r) != huella) throw Regla("Otro usuario modificó este movimiento. Volvé a abrirlo antes de anularlo.");
        var p = r[0];
        await AsientosService.ValidarFechaAsync(cn, tx, p.Fecha, tocaCaja: true, ct);
        await ValidarCajaAbiertaAsync(cn, tx, p.Caja, p.Fecha, ct);
        await ValidarConciliacionesAsync(cn, tx, r.Select(x => x.Cuenta), p.Fecha, ct);
        // Un cheque que entró con este movimiento y después salió (entregado, depositado) no deja anularlo.
        await AsientosService.ValidarChequesSinSalidaAsync(cn, tx, k, ct);
        // Un cheque propio emitido acá que ya se debitó (conciliado) tampoco.
        var debitado = await cn.QueryFirstOrDefaultAsync<string?>(new CommandDefinition("""
            IF OBJECT_ID(N'dbo.V_ChequesFirmados') IS NULL SELECT CONVERT(nvarchar(60), NULL)
            ELSE SELECT TOP (1) LTRIM(RTRIM(NroComprobanteBancario)) FROM dbo.V_ChequesFirmados
                 WHERE LTRIM(RTRIM(CUENTA)) IN @Cuentas AND LTRIM(RTRIM(NroComprobanteBancario)) IN @Nros AND ISNULL(Importeconc,0) <> 0;
            """, new
        {
            Cuentas = r.Where(x => x.ChPropio).Select(x => x.Cuenta).DefaultIfEmpty("").ToList(),
            Nros = r.Where(x => x.ChPropio).Select(x => x.NroCheque).DefaultIfEmpty("").ToList()
        }, tx, commandTimeout: 60, cancellationToken: ct));
        if (debitado is not null) throw Regla($"El cheque propio {debitado} ya se debitó en el banco (conciliado): el movimiento no se puede anular.");
        try
        {
            // Como la carga de asientos: se borra el asiento (no hay contra-asiento) y sus centros de costo.
            await cn.ExecuteAsync(new CommandDefinition($"""
                IF OBJECT_ID(N'dbo.MV_ASIENTOSCCOSTO', N'U') IS NOT NULL
                    DELETE c FROM dbo.MV_ASIENTOSCCOSTO c WHERE LTRIM(RTRIM(c.PERIODO)) = @Periodo AND c.MES_OPERATIVO = @Mes AND c.[NUMERO ASIENTO] = @Numero AND ISNULL(LTRIM(RTRIM(c.TIPO_REG)),'') = @TipoReg
                        {AsientosService.FiltroCentros};
                DELETE a FROM dbo.MV_ASIENTOS a WHERE LTRIM(RTRIM(a.PERIODO)) = @Periodo AND a.MES_OPERATIVO = @Mes AND a.[NUMERO ASIENTO] = @Numero AND ISNULL(LTRIM(RTRIM(a.TIPO_REG)),'') = @TipoReg
                    {AsientosService.FiltroCpte("a")};
                """, AsientosService.Parametros(k), tx, cancellationToken: ct));
        }
        catch (SqlException ex) when (ex.Number is 50000 or 3609)
        {
            throw Regla("La base no permite eliminar asientos (configuración BLOQUEA_ELIMINACION del Alfa Gestión).");
        }
        var id = p.Sucursal + p.Numero + p.Letra;
        var total = r.Where(x => x.Dh == "D").Sum(x => x.Importe);
        await ComprobanteAcciones.RegistrarAsync(cn, tx, p.Tc, id, ComprobanteAcciones.Baja, c.Usuario.Nombre, Proceso, ct,
            asiento: k.Numero, periodo: k.Periodo, tipoReg: k.TipoReg.Length > 0 ? k.TipoReg : CodigoPk.Format("", 4), fecha: p.Fecha, cuenta: p.Cuenta);
        await RegistrarOperacionAsync(cn, tx, operacion, "B", p.Tc, id, k, total, c.Usuario.Nombre, ct);
        await tx.CommitAsync(ct);
        await events.LogAuditAsync(Modulo, "Anulacion", "MV_ASIENTOS", $"{p.Tc} {p.Sucursal}-{p.Numero}",
            $"Anuló el movimiento {p.Tc} {p.Sucursal}-{p.Numero} (asiento {k.Texto}) por {total:N2}.",
            new { k.Periodo, k.Mes, k.Numero, renglones = r.Select(x => new { x.Cuenta, x.Dh, x.Importe, x.NroCheque, x.Detalle }) }, CancellationToken.None);
        return Resultado(p.Tc, id, k, total);
    }, ct);

    // ── Ejecución ───────────────────────────────────────────────────────────────────────────────

    private async Task<T> EjecutarAsync<T>(string accion, Func<SqlConnection, Task<T>> operacion, CancellationToken ct)
    {
        if (!TenantDataAccessGuard.TryGetAuthorizedSession(sessions, users, out var sesion)) throw Regla("Ingresá en la base activa.");
        try
        {
            if (!await permissions.HasAccessAsync(MenuKey, ct)) throw Regla("Tu usuario no tiene permiso para Movimientos de caja y bancos.");
            await using var cn = new SqlConnection(sessions.GetConnectionString());
            await cn.OpenAsync(ct);
            var resultado = await operacion(cn);
            if (!TenantDataAccessGuard.TryGetAuthorizedSession(sessions, users, out var actual) || actual != sesion) throw new OperationCanceledException("La sesión cambió.");
            return resultado;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (AsientosService.ReglaException) { throw; }
        catch (AppUserFacingException) { throw; }
        catch (SqlException ex) when (ex.Number == 50000)
        {
            // Mensajes de los triggers del Alfa Gestión (MV_Asientos_ValidaFechas): se muestran tal cual.
            throw Regla(ex.Message);
        }
        catch (Exception ex)
        {
            var codigo = await events.LogErrorAsync(Modulo, accion, ex, "No se pudo completar la operación de caja y bancos.", ct: ct);
            throw new AppUserFacingException("No se pudo completar la operación de caja y bancos.", codigo, ex);
        }
    }
}
