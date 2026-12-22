using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public interface IComprasAnulacionService
{
    Task<ComprasAnulacionContexto> GetContextoAsync(CancellationToken ct = default);
    Task<ComprasAnulacionResultado> BuscarAsync(ComprasAnulacionFiltro filtro, CancellationToken ct = default);
    Task<ComprasAnulacionRevision> RevisarAsync(string tc, string idComprobante, string cuenta, CancellationToken ct = default);
    Task<ComprasAnulacionHecha> AnularAsync(ComprasAnulacionPedido pedido, CancellationToken ct = default);
}

/// <summary>
/// Compras → Anulación de comprobantes: port de la rama de compras de FrmAnulCpteVta.frm (V_MV_ANULACIONES.vbp).
/// Como el legacy: FCC, NCC, NDC, RMC y RC se borran físicamente (asiento, aplicaciones, stock, renglones,
/// observaciones y percepciones) y se liberan la OC o el remito de origen; los pagos (PG) quedan marcados como
/// anulados y se les borra el asiento y las aplicaciones. Diferencias a propósito: todo va en una sola transacción y,
/// antes de borrar, AlfaCore guarda una copia de cada fila en ALFACORE_COMPRA_ANULACION_COPIA.
/// </summary>
public sealed class ComprasAnulacionService(ISessionService sessions, IAppUserSessionService users, IPermissionService permissions, IAppEventService events)
    : IComprasAnulacionService
{
    private const string Modulo = "ComprasAnulacion";
    private const string Proceso = "AlfaCore: anulación de comprobantes de compras";

    private sealed class ReglaException(string message) : InvalidOperationException(message);

    private sealed class Usuario
    {
        public string Nombre { get; set; } = string.Empty;
        public string Unidad { get; set; } = string.Empty;
        public bool Admin { get; set; }
    }

    private sealed class Cabecera
    {
        public int Id { get; set; }
        public DateTime? Fecha { get; set; }
        public string Nombre { get; set; } = string.Empty;
        public decimal Importe { get; set; }
        public bool Anulada { get; set; }
        public string Unidad { get; set; } = string.Empty;
        public string TcOrigen { get; set; } = string.Empty;
        public string ComprobanteOrigen { get; set; } = string.Empty;
    }

    private sealed class Renglon
    {
        public string Cuenta { get; set; } = string.Empty;
        public string CabCuenta { get; set; } = string.Empty;
        public string CabNombre { get; set; } = string.Empty;
        public DateTime? Fecha { get; set; }
        public decimal CabImporte { get; set; }
        public int Contabilizado { get; set; }
        public string Periodo { get; set; } = string.Empty;
        public int Mes { get; set; }
        public int Asiento { get; set; }
        public string IdBanco { get; set; } = string.Empty;
        public string Unidad { get; set; } = string.Empty;
    }

    private sealed class Conciliacion { public string Id { get; set; } = string.Empty; public DateTime? Desde { get; set; } public DateTime? Hasta { get; set; } }

    private sealed class Datos
    {
        public string Tc { get; init; } = string.Empty;
        public string Id { get; init; } = string.Empty;
        public string Cuenta { get; init; } = string.Empty;
        public string Sucursal { get; init; } = string.Empty;
        public string Numero { get; init; } = string.Empty;
        public string Letra { get; init; } = string.Empty;
        public string TcDescripcion { get; set; } = string.Empty;
        public Cabecera? Cabecera { get; set; }
        /// <summary>Renglones del asiento con CUENTA = proveedor (de ahí el legacy toma período y número de asiento).</summary>
        public List<Renglon> AsientoProveedor { get; set; } = [];
        /// <summary>Renglones del asiento con CABCUENTA = proveedor (TieneConciliacion).</summary>
        /// <summary>Todos los renglones del asiento que se borra (también los de bancos y cuentas de compras).</summary>
        public List<Renglon> AsientoCompleto { get; set; } = [];
        public List<string> Aplicados { get; set; } = [];
        public string Ncpe { get; set; } = string.Empty;
        public int Stock { get; set; }
        public bool EsPago => ComprasAnulacionReglas.EsPago(Tc);
        public bool Existe => Cabecera is not null || (EsPago && AsientoProveedor.Count > 0);
        public string Unidad => Cabecera?.Unidad is { Length: > 0 } u ? u : AsientoProveedor.Select(r => r.Unidad).FirstOrDefault(x => x.Length > 0) ?? string.Empty;
        /// <summary>Pago generado desde otro comprobante; el propio pago a veces figura como su origen y no cuenta.</summary>
        public string Asociado => EsPago && Cabecera is { TcOrigen.Length: > 0, ComprobanteOrigen.Length: > 0 } c
            && !(c.TcOrigen.Equals(Tc, StringComparison.OrdinalIgnoreCase) && c.ComprobanteOrigen.Equals(Id, StringComparison.OrdinalIgnoreCase))
            ? $"{c.TcOrigen} {VentasAnulacionReglas.NumeroVisible(c.ComprobanteOrigen)}" : string.Empty;
    }

    // ── Contexto y búsqueda ──────────────────────────────────────────────────────────────────────

    public Task<ComprasAnulacionContexto> GetContextoAsync(CancellationToken ct = default) => EjecutarAsync("Contexto", async cn =>
        new ComprasAnulacionContexto { Tipos = await TiposPermitidosAsync(cn, ct) }, ct);

    public Task<ComprasAnulacionResultado> BuscarAsync(ComprasAnulacionFiltro filtro, CancellationToken ct = default) => EjecutarAsync("Buscar", async cn =>
    {
        var tipos = (await TiposPermitidosAsync(cn, ct)).Select(t => t.Codigo).ToList();
        var tc = (filtro.Tc ?? string.Empty).Trim().ToUpperInvariant();
        if (tc.Length > 0 && !tipos.Contains(tc, StringComparer.OrdinalIgnoreCase)) throw new ReglaException($"Tu usuario no tiene permiso para anular comprobantes {tc}.");
        var lista = tc.Length > 0 ? [tc] : tipos;
        var pageSize = Math.Clamp(filtro.PageSize, 10, 200);
        var page = Math.Max(1, filtro.PageNumber);
        if (lista.Count == 0) return new ComprasAnulacionResultado { PageNumber = 1, PageSize = pageSize };
        var comprobantes = lista.Where(t => !ComprasAnulacionReglas.EsPago(t)).DefaultIfEmpty("~").ToList();
        var pagos = lista.Where(ComprasAnulacionReglas.EsPago).DefaultIfEmpty("~").ToList();

        var hasta = (filtro.FechaHasta ?? DateTime.Today).Date;
        var desde = (filtro.FechaDesde ?? hasta.AddDays(-30)).Date;
        if (desde > hasta) (desde, hasta) = (hasta, desde);
        if ((hasta - desde).TotalDays > 3700) throw new ReglaException("Elegí un período de hasta 10 años.");
        var u = await UsuarioAsync(cn, null, ct);
        var texto = (filtro.Busqueda ?? string.Empty).Trim();
        static string Literal(string s) => s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_").Replace("[", "\\[");
        var textoNumero = new string(texto.Where(char.IsLetterOrDigit).ToArray());

        var filas = (await cn.QueryAsync<FilaTotal>(new CommandDefinition("""
            WITH b AS (
                SELECT c.ID Id, LTRIM(RTRIM(c.TC)) Tc, c.IDCOMPROBANTE IdComprobante, c.FECHA Fecha, LTRIM(RTRIM(c.CUENTA)) Cuenta,
                       LTRIM(RTRIM(ISNULL(c.NOMBRE,''))) Nombre, ISNULL(c.IMPORTE,0) Importe, CONVERT(bit,ISNULL(c.ANULADA,0)) Anulada,
                       LTRIM(RTRIM(ISNULL(c.UNEGOCIO,''))) UnidadNegocio
                FROM dbo.C_MV_CPTE c
                WHERE LTRIM(RTRIM(c.TC)) IN @Comprobantes AND c.FECHA >= @Desde AND c.FECHA < DATEADD(day, 1, @Hasta)
                UNION ALL
                SELECT v.ID, LTRIM(RTRIM(v.TC)), v.IDCOMPROBANTE, v.FECHA, LTRIM(RTRIM(v.CUENTA)), LTRIM(RTRIM(ISNULL(v.NOMBRE,''))), ISNULL(v.IMPORTE,0),
                       CONVERT(bit,ISNULL(v.ANULADA,0)), LTRIM(RTRIM(ISNULL(v.UNEGOCIO,'')))
                FROM dbo.V_MV_CPTE v
                WHERE LTRIM(RTRIM(v.TC)) IN @Pagos AND ISNULL(v.IDCOMPLEMENTO,0) = 0 AND v.FECHA >= @Desde AND v.FECHA < DATEADD(day, 1, @Hasta)
            ), q AS (
                SELECT b.*, CASE WHEN LEN(b.Nombre) > 1 THEN b.Nombre ELSE ISNULL(LTRIM(RTRIM(p.RAZON_SOCIAL)), b.Nombre) END Proveedor
                FROM b OUTER APPLY (SELECT TOP (1) RAZON_SOCIAL FROM dbo.VT_PROVEEDORES WHERE LTRIM(RTRIM(CODIGO)) = b.Cuenta) p
                WHERE (@IncluirAnulados = 1 OR b.Anulada = 0)
                  AND (@Admin = 1 OR b.UnidadNegocio IN ('', @Unidad))
            ), f AS (
                SELECT q.*, ROW_NUMBER() OVER (ORDER BY q.Fecha DESC, q.Id DESC) Fila, COUNT(*) OVER () Total FROM q
                WHERE (@Texto = '' OR q.Proveedor LIKE @Like ESCAPE '\' OR q.Cuenta LIKE @Like ESCAPE '\' OR q.IdComprobante LIKE @LikeNumero ESCAPE '\')
            )
            SELECT f.*, ISNULL(t.DESCRIPCION, '') TcDescripcion
            FROM f
            OUTER APPLY (SELECT TOP (1) LTRIM(RTRIM(DESCRIPCION)) DESCRIPCION FROM dbo.V_TA_CPTE WHERE LTRIM(RTRIM(CODIGO)) = f.Tc AND LTRIM(RTRIM(SISTEMA)) = 'Compras' ORDER BY Talonario) t
            WHERE f.Fila BETWEEN @Primera AND @Ultima
            ORDER BY f.Fila;
            """, new
        {
            Comprobantes = comprobantes, Pagos = pagos, Desde = desde, Hasta = hasta, filtro.IncluirAnulados, u.Admin, u.Unidad, Texto = texto,
            Like = "%" + Literal(texto) + "%", LikeNumero = "%" + Literal(textoNumero) + "%",
            Primera = (page - 1) * pageSize + 1, Ultima = page * pageSize
        }, commandTimeout: 60, cancellationToken: ct))).ToList();
        return new ComprasAnulacionResultado { Items = filas.Cast<ComprasAnulacionFila>().ToList(), Total = filas.FirstOrDefault()?.Total ?? 0, PageNumber = page, PageSize = pageSize };
    }, ct);

    private sealed class FilaTotal : ComprasAnulacionFila { public int Total { get; set; } public long Fila { get; set; } public string Nombre { get; set; } = string.Empty; }

    private async Task<List<ComprasAnulacionTipo>> TiposPermitidosAsync(SqlConnection cn, CancellationToken ct)
    {
        var tipos = (await cn.QueryAsync<(string Codigo, string Descripcion)>(new CommandDefinition("""
            SELECT LTRIM(RTRIM(CODIGO)), MIN(LTRIM(RTRIM(ISNULL(DESCRIPCION,'')))) FROM dbo.V_TA_CPTE
            WHERE LTRIM(RTRIM(SISTEMA)) = 'Compras' AND LTRIM(RTRIM(CODIGO)) IN @Tipos GROUP BY LTRIM(RTRIM(CODIGO));
            """, new { Tipos = ComprasAnulacionReglas.TiposSoportados }, cancellationToken: ct))).ToList();
        var permitidos = new List<ComprasAnulacionTipo>();
        foreach (var codigo in ComprasAnulacionReglas.TiposSoportados)
        {
            var t = tipos.FirstOrDefault(x => x.Codigo.Equals(codigo, StringComparison.OrdinalIgnoreCase));
            if (t.Codigo is null) continue;
            if (await permissions.HasAccessAsync(ComprasAnulacionReglas.ClavePermiso(codigo), ct)) permitidos.Add(new ComprasAnulacionTipo(codigo, t.Descripcion));
        }
        return permitidos;
    }

    // ── Revisión ─────────────────────────────────────────────────────────────────────────────────

    public Task<ComprasAnulacionRevision> RevisarAsync(string tc, string idComprobante, string cuenta, CancellationToken ct = default) => EjecutarAsync("Revisar", async cn =>
    {
        var (t, id, c) = await ValidarPedidoAsync(tc, idComprobante, cuenta, ct);
        var u = await UsuarioAsync(cn, null, ct);
        var d = await LeerAsync(cn, null, t, id, c, ct);
        return await RevisionAsync(cn, null, d, u, ct);
    }, ct);

    private async Task<(string Tc, string Id, string Cuenta)> ValidarPedidoAsync(string tc, string idComprobante, string cuenta, CancellationToken ct)
    {
        var t = (tc ?? string.Empty).Trim().ToUpperInvariant();
        var id = (idComprobante ?? string.Empty).Trim().ToUpperInvariant();
        var c = (cuenta ?? string.Empty).Trim();
        if (!ComprasAnulacionReglas.EsSoportado(t)) throw new ReglaException($"Los comprobantes {t} todavía no se anulan desde AlfaCore.");
        if (id.Length != 13) throw new ReglaException("El número de comprobante no es válido.");
        if (c.Length == 0) throw new ReglaException("Falta el proveedor del comprobante.");
        if (!await permissions.HasAccessAsync(ComprasAnulacionReglas.ClavePermiso(t), ct)) throw new ReglaException($"Tu usuario no tiene permiso para anular comprobantes {t}.");
        return (t, id, c);
    }

    private static async Task<Datos> LeerAsync(SqlConnection cn, SqlTransaction? tx, string tc, string id, string cuenta, CancellationToken ct)
    {
        var (suc, nro, let) = VentasAnulacionReglas.Partes(id);
        var bloqueo = tx is null ? string.Empty : " WITH (UPDLOCK, HOLDLOCK)";
        var d = new Datos { Tc = tc, Id = id, Cuenta = cuenta, Sucursal = suc, Numero = nro, Letra = let };
        var p = new { Tc = tc, Id = id, Cuenta = cuenta, Suc = suc, Nro = nro, Let = let };
        d.Cabecera = d.EsPago
            ? await cn.QueryFirstOrDefaultAsync<Cabecera>(new CommandDefinition($"""
                SELECT TOP (1) c.ID Id, c.FECHA Fecha, LTRIM(RTRIM(ISNULL(c.NOMBRE,''))) Nombre, ISNULL(c.IMPORTE,0) Importe, CONVERT(bit,ISNULL(c.ANULADA,0)) Anulada,
                       LTRIM(RTRIM(ISNULL(c.UNEGOCIO,''))) Unidad, LTRIM(RTRIM(ISNULL(c.TCORIGEN,''))) TcOrigen, LTRIM(RTRIM(ISNULL(c.COMPROBANTEORIGEN,''))) ComprobanteOrigen
                FROM dbo.V_MV_CPTE c{bloqueo}
                WHERE LTRIM(RTRIM(c.TC)) = @Tc AND c.IDCOMPROBANTE = @Id AND LTRIM(RTRIM(c.CUENTA)) = @Cuenta AND ISNULL(c.IDCOMPLEMENTO,0) = 0
                ORDER BY c.ID;
                """, p, tx, cancellationToken: ct))
            : await cn.QueryFirstOrDefaultAsync<Cabecera>(new CommandDefinition($"""
                SELECT TOP (1) c.ID Id, c.FECHA Fecha, LTRIM(RTRIM(ISNULL(c.NOMBRE,''))) Nombre, ISNULL(c.IMPORTE,0) Importe, CONVERT(bit,ISNULL(c.ANULADA,0)) Anulada,
                       LTRIM(RTRIM(ISNULL(c.UNEGOCIO,''))) Unidad, LTRIM(RTRIM(ISNULL(c.TCORIGEN,''))) TcOrigen, LTRIM(RTRIM(ISNULL(c.COMPROBANTEORIGEN,''))) ComprobanteOrigen
                FROM dbo.C_MV_CPTE c{bloqueo}
                WHERE LTRIM(RTRIM(c.TC)) = @Tc AND c.IDCOMPROBANTE = @Id AND LTRIM(RTRIM(c.CUENTA)) = @Cuenta
                ORDER BY c.ID;
                """, p, tx, cancellationToken: ct));
        const string renglon = """
            SELECT LTRIM(RTRIM(ISNULL(a.CUENTA,''))) Cuenta, LTRIM(RTRIM(ISNULL(a.CABCUENTA,''))) CabCuenta, LTRIM(RTRIM(ISNULL(a.CABNOMBRE,''))) CabNombre,
                   a.FECHA Fecha, ISNULL(a.CABIMPORTE,0) CabImporte, ISNULL(a.CONTABILIZADO,0) Contabilizado, LTRIM(RTRIM(ISNULL(a.PERIODO,''))) Periodo,
                   ISNULL(a.MES_OPERATIVO,0) Mes, ISNULL(a.[NUMERO ASIENTO],0) Asiento, LTRIM(RTRIM(ISNULL(a.IdBanco,''))) IdBanco, LTRIM(RTRIM(ISNULL(a.UNEGOCIO,''))) Unidad
            FROM dbo.MV_ASIENTOS a
            """;
        d.AsientoProveedor = (await cn.QueryAsync<Renglon>(new CommandDefinition(renglon + bloqueo + """

            WHERE a.TC = @Tc AND a.SUCURSAL = @Suc AND a.NUMERO = @Nro AND a.LETRA = @Let AND LTRIM(RTRIM(a.CUENTA)) = @Cuenta
            ORDER BY a.SECUENCIA;
            """, p, tx, commandTimeout: 60, cancellationToken: ct))).ToList();
        // El legacy (TieneConciliacion) mira solo los renglones con CABCUENTA = proveedor, y CABCUENTA solo está cargada en el
        // renglón del proveedor: un pago con el movimiento del banco en una conciliación cerrada se borraba igual. Acá se
        // controlan todos los renglones del asiento que se va a borrar.
        d.AsientoCompleto = (await cn.QueryAsync<Renglon>(new CommandDefinition(renglon + """

            WHERE a.TC = @Tc AND a.SUCURSAL = @Suc AND a.NUMERO = @Nro AND a.LETRA = @Let
              AND EXISTS (SELECT 1 FROM dbo.MV_ASIENTOS p WHERE p.TC = a.TC AND p.SUCURSAL = a.SUCURSAL AND p.NUMERO = a.NUMERO AND p.LETRA = a.LETRA
                          AND p.PERIODO = a.PERIODO AND p.MES_OPERATIVO = a.MES_OPERATIVO AND p.[NUMERO ASIENTO] = a.[NUMERO ASIENTO] AND LTRIM(RTRIM(p.CUENTA)) = @Cuenta)
            ORDER BY a.SECUENCIA;
            """, p, tx, commandTimeout: 60, cancellationToken: ct))).ToList();
        if (!d.EsPago)
        {
            d.Aplicados = (await cn.QueryAsync<(string Tc, string Suc, string Nro, string Let)>(new CommandDefinition("""
                SELECT LTRIM(RTRIM(ISNULL(TC,''))), LTRIM(RTRIM(ISNULL(SUCURSAL,''))), LTRIM(RTRIM(ISNULL(NUMERO,''))), LTRIM(RTRIM(ISNULL(LETRA,'')))
                FROM dbo.MV_APLICACION
                WHERE TCO_ORIGEN = @Tc AND SUCURSAL_ORIGEN = @Suc AND NUMERO_ORIGEN = @Nro AND LETRA_ORIGEN = @Let AND LTRIM(RTRIM(CUENTA)) = @Cuenta
                ORDER BY ID;
                """, p, tx, cancellationToken: ct)))
                .Where(a => ComprasAnulacionReglas.AplicacionAvisa(a.Tc)).Select(a => $"{a.Tc} {a.Suc}-{a.Nro} {a.Let}").Distinct().ToList();
            if (ComprasAnulacionReglas.ControlaNcpe(tc))
                d.Ncpe = await cn.QueryFirstOrDefaultAsync<string?>(new CommandDefinition("""
                    SELECT TOP (1) SUCURSAL + '-' + NUMERO + ' ' + LETRA FROM dbo.MV_ASIENTOS
                    WHERE TC = 'NCPE' AND TC_ORIGEN = @Tc AND CPTE_ORIGEN = @Id AND LTRIM(RTRIM(CUENTA)) = @Cuenta;
                    """, p, tx, cancellationToken: ct)) ?? string.Empty;
            d.Stock = await cn.ExecuteScalarAsync<int>(new CommandDefinition("""
                SELECT COUNT(*) FROM dbo.V_MV_STOCK WHERE TC = @Tc AND IDCOMPROBANTE = @Id AND ISNULL(IDCOMPLEMENTO,0) = 0 AND LTRIM(RTRIM(CUENTAPROVEEDOR)) = @Cuenta;
                """, p, tx, cancellationToken: ct));
        }
        d.TcDescripcion = await cn.ExecuteScalarAsync<string?>(new CommandDefinition("""
            SELECT TOP (1) LTRIM(RTRIM(ISNULL(DESCRIPCION,''))) FROM dbo.V_TA_CPTE WHERE LTRIM(RTRIM(CODIGO)) = @Tc AND LTRIM(RTRIM(SISTEMA)) = 'Compras';
            """, new { Tc = tc }, tx, cancellationToken: ct)) ?? string.Empty;
        return d;
    }

    private static async Task<ComprasAnulacionRevision> RevisionAsync(SqlConnection cn, SqlTransaction? tx, Datos d, Usuario u, CancellationToken ct)
    {
        var bloqueos = new List<string>();
        var numero = $"{d.Tc} {VentasAnulacionReglas.NumeroVisible(d.Id)}";
        if (!d.Existe) bloqueos.Add($"El comprobante {numero} del proveedor {d.Cuenta} no existe.");
        else
        {
            if (!u.Admin && d.Unidad.Length > 0 && !d.Unidad.Equals(u.Unidad, StringComparison.OrdinalIgnoreCase))
                bloqueos.Add($"El comprobante es de la unidad de negocio {d.Unidad} y tu usuario trabaja en {u.Unidad}.");
            if (d.EsPago)
            {
                // ValidaExistenciaComprobanteCompras (PG): anulado o con el asiento ya en cero.
                var primero = d.AsientoProveedor.FirstOrDefault();
                if (d.Cabecera?.Anulada == true || (primero is not null && primero.CabImporte == 0 && primero.IdBanco.Length == 0))
                    bloqueos.Add("El pago ya fue anulado.");
            }
            else
            {
                if (d.Cabecera?.Anulada == true) bloqueos.Add("El comprobante ya fue anulado.");
                if (d.Ncpe.Length > 0)
                    bloqueos.Add($"El comprobante generó la nota de crédito pendiente NCPE {d.Ncpe}. Anulala primero.");
                // ValidacionesCPTE_Compras 2º: incluido en un asiento resumen.
                var contabilizado = d.AsientoProveedor.FirstOrDefault(r => r.Contabilizado != 0);
                if (contabilizado is not null)
                    bloqueos.Add($"El comprobante está incluido en un asiento resumen ({contabilizado.Contabilizado}). Anulá primero el asiento resumen.");
            }
            // TieneConciliacion: una cuenta del asiento en una conciliación bancaria finalizada.
            foreach (var r in d.AsientoCompleto.Where(r => r.Fecha is not null).GroupBy(r => (r.Cuenta, r.Fecha!.Value.Date)).Select(g => g.First()))
            {
                var conc = await cn.QueryFirstOrDefaultAsync<Conciliacion>(new CommandDefinition("""
                    IF OBJECT_ID(N'dbo.VT_CUENTAS_CONC') IS NULL SELECT TOP (0) N'' Id, CONVERT(datetime, NULL) Desde, CONVERT(datetime, NULL) Hasta
                    ELSE SELECT TOP (1) LTRIM(RTRIM(CONVERT(nvarchar(30), IDCONCILIACION))) Id, FECHAD Desde, FECHAH Hasta FROM dbo.VT_CUENTAS_CONC
                         WHERE LTRIM(RTRIM(Cuenta)) = @Cuenta AND @Fecha BETWEEN FECHAD AND FECHAH;
                    """, new { r.Cuenta, Fecha = r.Fecha!.Value.Date }, tx, cancellationToken: ct));
                if (conc is { } c)
                {
                    bloqueos.Add($"La cuenta {r.Cuenta} está en la conciliación {c.Id} ({c.Desde:dd/MM/yyyy} - {c.Hasta:dd/MM/yyyy}), que está finalizada. Pedí que la abran para poder anular.");
                    break;
                }
            }
        }
        var primerRenglon = d.AsientoProveedor.FirstOrDefault();
        return new ComprasAnulacionRevision
        {
            Tc = d.Tc, TcDescripcion = d.TcDescripcion, IdComprobante = d.Id, Cuenta = d.Cuenta,
            Proveedor = d.Cabecera?.Nombre is { Length: > 1 } n ? n : primerRenglon?.CabNombre ?? string.Empty,
            Fecha = d.Cabecera?.Fecha ?? primerRenglon?.Fecha,
            Importe = d.Cabecera?.Importe is { } i && i != 0 ? i : primerRenglon?.CabImporte ?? 0,
            Bloqueos = bloqueos, Aplicados = d.Aplicados, Asociado = d.Asociado,
            Pasos = ComprasAnulacionReglas.Pasos(d.Tc, d.AsientoProveedor.Count > 0, d.Stock > 0, d.Asociado.Length > 0),
            Huella = Huella(d)
        };
    }

    private static string Huella(Datos d)
    {
        var texto = string.Join("|", d.Cabecera?.Id, d.Cabecera?.Anulada, d.Cabecera?.Importe, d.AsientoProveedor.Count, d.AsientoProveedor.Sum(r => r.CabImporte),
            d.AsientoProveedor.Sum(r => r.Contabilizado), string.Join(",", d.Aplicados), d.Ncpe, d.Stock, d.Asociado);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(texto)))[..16];
    }

    // ── Anulación ────────────────────────────────────────────────────────────────────────────────

    public Task<ComprasAnulacionHecha> AnularAsync(ComprasAnulacionPedido pedido, CancellationToken ct = default) => EjecutarAsync("Anular", async cn =>
    {
        var (tc, id, cuenta) = await ValidarPedidoAsync(pedido.Tc, pedido.IdComprobante, pedido.Cuenta, ct);
        var numero = $"{tc} {VentasAnulacionReglas.NumeroVisible(id)}";
        await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var lockResult = await cn.ExecuteScalarAsync<int>(new CommandDefinition("""
            DECLARE @r int; EXEC @r = sys.sp_getapplock @Resource = @Recurso, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 15000; SELECT @r;
            """, new { Recurso = $"ALFACORE_ANULACION_COMPRA:{tc}:{id}:{cuenta}" }, tx, cancellationToken: ct));
        if (lockResult < 0) throw new ReglaException("Otro usuario está anulando este comprobante. Volvé a intentar en un momento.");
        if (await cn.ExecuteScalarAsync<int>(new CommandDefinition(
                "SELECT COUNT(*) FROM dbo.ALFACORE_COMPRA_ANULACION_COPIA WHERE Operacion = @Operacion;", new { pedido.Operacion }, tx, cancellationToken: ct)) > 0)
        {
            await tx.RollbackAsync(ct);
            return new ComprasAnulacionHecha(tc, id, cuenta, $"{numero} anulado con éxito.");
        }

        var u = await UsuarioAsync(cn, tx, ct);
        var d = await LeerAsync(cn, tx, tc, id, cuenta, ct);
        var revision = await RevisionAsync(cn, tx, d, u, ct);
        if (!d.Existe) throw new ReglaException($"{numero} ya no existe: puede que otro usuario lo haya anulado. Actualizá la lista.");
        if (!revision.SePuedeAnular) throw new ReglaException(revision.Bloqueos[0]);
        if (revision.Huella != pedido.Huella) throw new ReglaException("El comprobante cambió desde que lo revisaste. Volvé a abrir la anulación.");
        if (revision.PideConfirmacion && !pedido.Confirma) throw new ReglaException("Confirmá la anulación de los comprobantes vinculados.");

        var copia = await CopiarAsync(cn, tx, d, ct);
        if (d.EsPago) await AnularPagoAsync(cn, tx, d, ct);
        else await AnularComprobanteAsync(cn, tx, d, ct);

        await ComprobanteAcciones.RegistrarAsync(cn, tx, tc, id, ComprobanteAcciones.Baja, u.Nombre, Proceso, ct,
            comentario: "Anulación de Cpte (AlfaCore)", fecha: revision.Fecha, cuenta: cuenta);
        await cn.ExecuteAsync(new CommandDefinition("""
            INSERT INTO dbo.ALFACORE_COMPRA_ANULACION_COPIA (Operacion, TC, IdComprobante, Cuenta, Importe, Usuario, Copia)
            VALUES (@Operacion, @Tc, @Id, @Cuenta, @Importe, @Usuario, @Copia);
            """, new { pedido.Operacion, Tc = tc, Id = id, Cuenta = cuenta, revision.Importe, Usuario = u.Nombre, Copia = copia }, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);

        await events.LogAuditAsync(Modulo, "Anulacion", d.EsPago ? "V_MV_CPTE" : "C_MV_CPTE", $"{tc} {id} {cuenta}",
            $"Anuló {numero} de {revision.Proveedor} ({cuenta}) por {revision.Importe:N2}.",
            new { revision.Aplicados, revision.Asociado, pedido.Operacion }, CancellationToken.None);
        return new ComprasAnulacionHecha(tc, id, cuenta, $"{numero} de {revision.Proveedor} anulado con éxito.");
    }, ct);

    /// <summary>Copia en JSON de todas las filas que la anulación borra o cambia, para poder reconstruir el comprobante.</summary>
    private static async Task<string> CopiarAsync(SqlConnection cn, SqlTransaction tx, Datos d, CancellationToken ct)
    {
        var p = Parametros(d);
        var copia = new Dictionary<string, object>();
        async Task Agregar(string tabla, string where)
        {
            if (!await ExisteTablaAsync(cn, tx, tabla, ct)) return;
            var filas = (await cn.QueryAsync(new CommandDefinition($"SELECT * FROM dbo.{tabla} WHERE {where};", p, tx, commandTimeout: 60, cancellationToken: ct))).ToList();
            if (filas.Count > 0) copia[tabla] = filas;
        }
        await Agregar("MV_ASIENTOS", "TC = @Tc AND SUCURSAL = @Suc AND NUMERO = @Nro AND LETRA = @Let");
        await Agregar("MV_APLICACION", "LTRIM(RTRIM(CUENTA)) = @Cuenta AND ((TC = @Tc AND SUCURSAL = @Suc AND NUMERO = @Nro AND LETRA = @Let) OR (TCO_ORIGEN = @Tc AND SUCURSAL_ORIGEN = @Suc AND NUMERO_ORIGEN = @Nro AND LETRA_ORIGEN = @Let) OR (TC_PRINT = @Tc AND IDCOMPROBANTE_PRINT = @Id))");
        await Agregar("C_MV_CPTE_PERCEPCIONES", "TC = @Tc AND IDCOMPROBANTE = @Id AND LTRIM(RTRIM(CUENTA)) = @Cuenta");
        if (d.EsPago) await Agregar("V_MV_CPTE", "LTRIM(RTRIM(TC)) = @Tc AND IDCOMPROBANTE = @Id AND LTRIM(RTRIM(CUENTA)) = @Cuenta");
        else
        {
            await Agregar("C_MV_CPTE", "LTRIM(RTRIM(TC)) = @Tc AND IDCOMPROBANTE = @Id AND LTRIM(RTRIM(CUENTA)) = @Cuenta");
            await Agregar("C_MV_CPTEINSUMOS", "TC = @Tc AND IDCOMPROBANTE = @Id AND LTRIM(RTRIM(CUENTA)) = @Cuenta");
            await Agregar("C_MV_CPTETAREAS", "TC = @Tc AND IDCOMPROBANTE = @Id AND LTRIM(RTRIM(CUENTA)) = @Cuenta");
            await Agregar("C_MV_CPTE_OBSERV", "TC = @Tc AND IDCOMPROBANTE = @Id AND LTRIM(RTRIM(CUENTA)) = @Cuenta AND TIPO_OBS = 'OC'");
            await Agregar("V_MV_STOCK", "TC = @Tc AND IDCOMPROBANTE = @Id AND ISNULL(IDCOMPLEMENTO,0) = 0 AND LTRIM(RTRIM(CUENTAPROVEEDOR)) = @Cuenta");
        }
        return JsonSerializer.Serialize(copia);
    }

    /// <summary>ProcesoAnulaStockCPTE (rama compras) + ProcesoAnulaCPTE_Compras.</summary>
    private static async Task AnularComprobanteAsync(SqlConnection cn, SqlTransaction tx, Datos d, CancellationToken ct)
    {
        var p = Parametros(d);
        // Lo que hay que liberar se lee antes de borrar las aplicaciones (como el legacy, que arma el SQL antes de ejecutarlo).
        var ordenes = (await cn.QueryAsync<string>(new CommandDefinition("""
            SELECT DISTINCT SUCURSAL_ORIGEN + NUMERO_ORIGEN + LETRA_ORIGEN FROM dbo.MV_APLICACION
            WHERE TC = @Tc AND SUCURSAL = @Suc AND NUMERO = @Nro AND LETRA = @Let AND TCO_ORIGEN = 'OC' AND LTRIM(RTRIM(CUENTA)) = @Cuenta;
            """, p, tx, cancellationToken: ct))).Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
        var origenes = new List<(string Tc, string Id)>();
        if (d.Tc == "FCC" && d.Cabecera is { TcOrigen.Length: > 0, ComprobanteOrigen.Length: > 0 } cab)
        {
            origenes.Add((cab.TcOrigen, cab.ComprobanteOrigen));
            if (cab.TcOrigen is "OC" or "RMC")
                origenes.AddRange(await cn.QueryAsync<(string Tc, string Id)>(new CommandDefinition("""
                    SELECT DISTINCT LTRIM(RTRIM(TCO_ORIGEN)), SUCURSAL_ORIGEN + NUMERO_ORIGEN + LETRA_ORIGEN FROM dbo.MV_APLICACION
                    WHERE TC = @Tc AND SUCURSAL = @Suc AND NUMERO = @Nro AND LETRA = @Let AND LTRIM(RTRIM(CUENTA)) = @Cuenta;
                    """, p, tx, cancellationToken: ct)));
        }

        // Stock: se borra el movimiento del comprobante y se anulan los PE por insumos.
        await cn.ExecuteAsync(new CommandDefinition("""
            DELETE dbo.V_MV_STOCK WHERE TC = @Tc AND IDCOMPROBANTE = @Id AND ISNULL(IDCOMPLEMENTO,0) = 0 AND LTRIM(RTRIM(CUENTAPROVEEDOR)) = @Cuenta;
            UPDATE dbo.V_MV_STOCK SET ANULADO = 1 WHERE TC = 'PE' AND TC_ORIGEN = @Tc AND IDCOMPROBANTE_ORIGEN = @Id;
            """, p, tx, cancellationToken: ct));
        // Fecha de recepción de cada OC: la última recepción que queda, o vacía.
        foreach (var oc in ordenes)
        {
            var otra = await cn.QueryFirstOrDefaultAsync<(DateTime? Fecha, string Id)>(new CommandDefinition("""
                SELECT TOP (1) MAX(FECHA), LTRIM(RTRIM(IDCOMPROBANTE)) FROM dbo.V_MV_STOCK
                WHERE TC_ORIGEN = 'OC' AND IDCOMPROBANTE_ORIGEN = @Oc AND ISNULL(ANULADO,0) = 0
                GROUP BY IDCOMPROBANTE ORDER BY MAX(FECHA) DESC;
                """, new { Oc = oc }, tx, cancellationToken: ct));
            if (otra.Fecha is not null)
                await cn.ExecuteAsync(new CommandDefinition("""
                    UPDATE dbo.C_MV_CPTE SET FechaRecepcion = @Fecha WHERE TC = 'OC' AND IDCOMPROBANTE = @Oc;
                    UPDATE dbo.C_MV_CPTEINSUMOS SET ControladoPor = 'RECEPCIONADO|' + @Recepcion WHERE TC = 'OC' AND IDCOMPROBANTE = @Oc;
                    """, new { otra.Fecha, Recepcion = otra.Id, Oc = oc }, tx, cancellationToken: ct));
            else
                await cn.ExecuteAsync(new CommandDefinition("""
                    UPDATE dbo.C_MV_CPTE SET FechaRecepcion = NULL WHERE TC = 'OC' AND IDCOMPROBANTE = @Oc;
                    UPDATE dbo.C_MV_CPTEINSUMOS SET ControladoPor = '' WHERE TC = 'OC' AND IDCOMPROBANTE = @Oc;
                    """, new { Oc = oc }, tx, cancellationToken: ct));
        }
        if (d.Tc == "FCC")
            await cn.ExecuteAsync(new CommandDefinition(
                "UPDATE dbo.V_MV_STOCK SET NroFCC = NULL WHERE TC = 'IR' AND LTRIM(RTRIM(CUENTAPROVEEDOR)) = @Cuenta AND NroFCC = @Id;", p, tx, cancellationToken: ct));

        // Asiento: se borra el asiento del comprobante (período, mes y número tomados del renglón del proveedor).
        if (d.AsientoProveedor.FirstOrDefault() is { } r)
            await cn.ExecuteAsync(new CommandDefinition("""
                DELETE dbo.MV_ASIENTOS WHERE TC = @Tc AND SUCURSAL = @Suc AND NUMERO = @Nro AND LETRA = @Let
                  AND LTRIM(RTRIM(PERIODO)) = @Periodo AND MES_OPERATIVO = @Mes AND [NUMERO ASIENTO] = @Asiento;
                """, new { p.Tc, p.Suc, p.Nro, p.Let, r.Periodo, r.Mes, r.Asiento }, tx, cancellationToken: ct));
        await cn.ExecuteAsync(new CommandDefinition("""
            DELETE dbo.MV_APLICACION WHERE TC = @Tc AND SUCURSAL = @Suc AND NUMERO = @Nro AND LETRA = @Let AND LTRIM(RTRIM(CUENTA)) = @Cuenta;
            DELETE dbo.MV_APLICACION WHERE TCO_ORIGEN = @Tc AND SUCURSAL_ORIGEN = @Suc AND NUMERO_ORIGEN = @Nro AND LETRA_ORIGEN = @Let AND LTRIM(RTRIM(CUENTA)) = @Cuenta;
            """, p, tx, cancellationToken: ct));

        // El comprobante y su detalle se borran físicamente.
        await BorrarSiExisteAsync(cn, tx, "C_MV_CPTEINSUMOS", "TC = @Tc AND IDCOMPROBANTE = @Id AND LTRIM(RTRIM(CUENTA)) = @Cuenta", p, ct);
        await BorrarSiExisteAsync(cn, tx, "C_MV_CPTETAREAS", "TC = @Tc AND IDCOMPROBANTE = @Id AND LTRIM(RTRIM(CUENTA)) = @Cuenta", p, ct);
        await BorrarSiExisteAsync(cn, tx, "C_MV_CPTE_OBSERV", "TC = @Tc AND IDCOMPROBANTE = @Id AND LTRIM(RTRIM(CUENTA)) = @Cuenta AND TIPO_OBS = 'OC'", p, ct);
        await cn.ExecuteAsync(new CommandDefinition(
            "DELETE dbo.C_MV_CPTE WHERE LTRIM(RTRIM(TC)) = @Tc AND IDCOMPROBANTE = @Id AND LTRIM(RTRIM(CUENTA)) = @Cuenta;", p, tx, cancellationToken: ct));
        await BorrarSiExisteAsync(cn, tx, "C_MV_CPTE_PERCEPCIONES", "TC = @Tc AND IDCOMPROBANTE = @Id AND LTRIM(RTRIM(CUENTA)) = @Cuenta", p, ct);

        // La OC o el remito del que salió la factura vuelve a quedar pendiente.
        foreach (var (otc, oid) in origenes.Where(o => o.Tc.Length > 0 && o.Id.Trim().Length > 0).Distinct())
            await cn.ExecuteAsync(new CommandDefinition(
                "UPDATE dbo.C_MV_CPTE SET Finalizado = 0 WHERE LTRIM(RTRIM(TC)) = @OTc AND IDCOMPROBANTE = @OId AND LTRIM(RTRIM(CUENTA)) = @Cuenta;",
                new { OTc = otc.Trim(), OId = oid.Trim(), p.Cuenta }, tx, cancellationToken: ct));

        // Sistema integrado: la factura del proveedor deja de figurar en el viaje.
        if (d.Tc == "FCC" && await ExisteColumnaAsync(cn, tx, "MV_VIAJES", "Factura_PROVEEDOR", ct) && await ExisteColumnaAsync(cn, tx, "MV_VIAJES", "PROVEEDOR", ct))
            await cn.ExecuteAsync(new CommandDefinition(
                "UPDATE dbo.MV_VIAJES SET Factura_PROVEEDOR = NULL WHERE Factura_PROVEEDOR = @Id AND LTRIM(RTRIM(PROVEEDOR)) = @Corta;",
                new { p.Id, Corta = d.Cuenta.Length > 4 ? d.Cuenta[^4..] : d.Cuenta }, tx, cancellationToken: ct));
    }

    /// <summary>ProcesoAnulaPAGOS: el pago (y el comprobante asociado) quedan anulados; asiento y aplicaciones se borran.</summary>
    private static async Task AnularPagoAsync(SqlConnection cn, SqlTransaction tx, Datos d, CancellationToken ct)
    {
        var p = Parametros(d);
        if (d.Asociado.Length > 0 && d.Cabecera is { } c)
            await cn.ExecuteAsync(new CommandDefinition(
                "UPDATE dbo.V_MV_CPTE SET ANULADA = 1 WHERE LTRIM(RTRIM(TC)) = @OTc AND IDCOMPROBANTE = @OId AND LTRIM(RTRIM(CUENTA)) = @Cuenta;",
                new { OTc = c.TcOrigen, OId = c.ComprobanteOrigen, p.Cuenta }, tx, cancellationToken: ct));
        await cn.ExecuteAsync(new CommandDefinition(
            "UPDATE dbo.V_MV_CPTE SET ANULADA = 1 WHERE LTRIM(RTRIM(TC)) = @Tc AND IDCOMPROBANTE = @Id AND LTRIM(RTRIM(CUENTA)) = @Cuenta;", p, tx, cancellationToken: ct));
        if (d.AsientoProveedor.FirstOrDefault() is { } r)
            await cn.ExecuteAsync(new CommandDefinition("""
                DELETE dbo.MV_ASIENTOS WHERE TC = @Tc AND SUCURSAL = @Suc AND NUMERO = @Nro AND LETRA = @Let
                  AND LTRIM(RTRIM(PERIODO)) = @Periodo AND MES_OPERATIVO = @Mes AND [NUMERO ASIENTO] = @Asiento;
                """, new { p.Tc, p.Suc, p.Nro, p.Let, r.Periodo, r.Mes, r.Asiento }, tx, cancellationToken: ct));
        await cn.ExecuteAsync(new CommandDefinition("""
            DELETE dbo.MV_APLICACION WHERE TC = @Tc AND SUCURSAL = @Suc AND NUMERO = @Nro AND LETRA = @Let AND LTRIM(RTRIM(CUENTA)) = @Cuenta;
            DELETE dbo.MV_APLICACION WHERE TC_PRINT = @Tc AND IDCOMPROBANTE_PRINT = @Id;
            """, p, tx, cancellationToken: ct));
        await BorrarSiExisteAsync(cn, tx, "C_MV_CPTE_PERCEPCIONES", "TC = @Tc AND IDCOMPROBANTE = @Id AND LTRIM(RTRIM(CUENTA)) = @Cuenta", p, ct);
    }

    private static Parametro Parametros(Datos d) => new(d.Tc, d.Id, d.Cuenta, d.Sucursal, d.Numero, d.Letra);

    private sealed record Parametro(string Tc, string Id, string Cuenta, string Suc, string Nro, string Let);

    private static async Task BorrarSiExisteAsync(SqlConnection cn, SqlTransaction tx, string tabla, string where, object p, CancellationToken ct)
    {
        if (await ExisteTablaAsync(cn, tx, tabla, ct))
            await cn.ExecuteAsync(new CommandDefinition($"DELETE dbo.{tabla} WHERE {where};", p, tx, commandTimeout: 60, cancellationToken: ct));
    }

    private static async Task<bool> ExisteTablaAsync(SqlConnection cn, SqlTransaction tx, string tabla, CancellationToken ct)
        => await cn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT CASE WHEN OBJECT_ID(@Tabla, N'U') IS NULL THEN 0 ELSE 1 END;",
            new { Tabla = "dbo." + tabla }, tx, cancellationToken: ct)) == 1;

    private static async Task<bool> ExisteColumnaAsync(SqlConnection cn, SqlTransaction tx, string tabla, string columna, CancellationToken ct)
        => await cn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT CASE WHEN COL_LENGTH(@Tabla, @Columna) IS NULL THEN 0 ELSE 1 END;",
            new { Tabla = "dbo." + tabla, Columna = columna }, tx, cancellationToken: ct)) == 1;

    // ── Usuario y ejecución ──────────────────────────────────────────────────────────────────────

    private async Task<Usuario> UsuarioAsync(SqlConnection cn, SqlTransaction? tx, CancellationToken ct)
    {
        var nombre = users.GetCurrentUserName();
        var u = await cn.QuerySingleOrDefaultAsync<Usuario>(new CommandDefinition("""
            SELECT TOP (1) LTRIM(RTRIM(NOMBRE)) Nombre, LTRIM(RTRIM(ISNULL(UNEGOCIO,''))) Unidad, CONVERT(bit, CASE WHEN ISNULL(AdminCentral,0) <> 0 THEN 1 ELSE 0 END) Admin
            FROM dbo.TA_USUARIOS WHERE UPPER(LTRIM(RTRIM(NOMBRE))) = UPPER(@Usuario);
            """, new { Usuario = nombre }, tx, cancellationToken: ct)) ?? throw new ReglaException("Tu usuario no está definido en la base activa.");
        u.Nombre = nombre;
        return u;
    }

    private async Task<T> EjecutarAsync<T>(string accion, Func<SqlConnection, Task<T>> operacion, CancellationToken ct)
    {
        if (!TenantDataAccessGuard.TryGetAuthorizedSession(sessions, users, out var sesion)) throw new ReglaException("Ingresá en la base activa.");
        try
        {
            if (!await permissions.HasAccessAsync(ComprasAnulacionReglas.MenuKey, ct)) throw new ReglaException("Tu usuario no tiene permiso para Anulación de comprobantes de compras.");
            await using var cn = new SqlConnection(sessions.GetConnectionString());
            await cn.OpenAsync(ct);
            var resultado = await operacion(cn);
            if (!TenantDataAccessGuard.TryGetAuthorizedSession(sessions, users, out var actual) || actual != sesion) throw new OperationCanceledException("La sesión cambió.");
            return resultado;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (ReglaException) { throw; }
        catch (AppUserFacingException) { throw; }
        catch (SqlException ex) when (ErrorTriggerLegacy.Mensaje(ex) is not null)
        {
            // Triggers del Alfa Gestión (fechas cerradas, bloqueos): el mensaje se muestra tal cual.
            throw new ReglaException(ErrorTriggerLegacy.Mensaje(ex)!);
        }
        catch (Exception ex)
        {
            var codigo = await events.LogErrorAsync(Modulo, accion, ex, "No se pudo completar la anulación del comprobante de compras.", ct: ct);
            throw new AppUserFacingException("No se pudo completar la anulación del comprobante de compras.", codigo, ex);
        }
    }
}
