using System.Data;
using System.Security.Cryptography;
using System.Text;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public interface IVentasAnulacionService
{
    Task<VentasAnulacionContexto> GetContextoAsync(CancellationToken ct = default);
    Task<VentasAnulacionResultado> BuscarAsync(VentasAnulacionFiltro filtro, CancellationToken ct = default);
    Task<VentasAnulacionRevision> RevisarAsync(string tc, string idComprobante, CancellationToken ct = default);
    Task<VentasAnulacionHecha> AnularAsync(VentasAnulacionPedido pedido, CancellationToken ct = default);
}

/// <summary>
/// Ventas → Anulación de comprobantes: port de FrmAnulCpteVta.frm (V_MV_ANULACIONES.vbp) del Alfa Gestión.
/// Mismas validaciones y mismos cambios en la base que el legacy (marca de anulado, asiento en cero o contraasiento
/// con ComprobanteCNAnulaciones, aplicaciones, stock, origen y tablas auxiliares). Diferencias a propósito:
/// todo va en una sola transacción, una cobranza ya anulada no se vuelve a anular y las órdenes de trabajo solo se
/// liberan al anular una factura. Las facturas electrónicas no se anulan (se cancelan con nota de crédito).
/// </summary>
public sealed class VentasAnulacionService(ISessionService sessions, IAppUserSessionService users, IPermissionService permissions, IAppEventService events)
    : IVentasAnulacionService
{
    private const string Modulo = "VentasAnulacion";
    private const string Proceso = "AlfaCore: anulación de comprobantes";
    private const string ClaveContraasiento = "ComprobanteCNAnulaciones";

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
        public string Cuenta { get; set; } = string.Empty;
        public string Nombre { get; set; } = string.Empty;
        public decimal Importe { get; set; }
        public bool Anulada { get; set; }
        public string Unidad { get; set; } = string.Empty;
        public string TcOrigen { get; set; } = string.Empty;
        public string ComprobanteOrigen { get; set; } = string.Empty;
        public int Anticipo { get; set; }
        public string NroAnticipo { get; set; } = string.Empty;
    }

    private sealed class Renglon
    {
        public string Cuenta { get; set; } = string.Empty;
        public int Secuencia { get; set; }
        public DateTime? Fecha { get; set; }
        public string Dh { get; set; } = string.Empty;
        public decimal Importe { get; set; }
        public decimal CabImporte { get; set; }
        public string CabNombre { get; set; } = string.Empty;
        public string CabCuenta { get; set; } = string.Empty;
        public string Detalle { get; set; } = string.Empty;
        public string LivaTipo { get; set; } = string.Empty;
        public int Contabilizado { get; set; }
        public string Periodo { get; set; } = string.Empty;
        public string TipoReg { get; set; } = string.Empty;
        public string IdBanco { get; set; } = string.Empty;
        public string NroComprobanteBancario { get; set; } = string.Empty;
        public DateTime? Vencimiento { get; set; }
        public string TcOrigen { get; set; } = string.Empty;
        public string CpteOrigen { get; set; } = string.Empty;
        public string Unidad { get; set; } = string.Empty;
        public bool Cheque { get; set; }
    }

    private sealed class Datos
    {
        public string Tc { get; init; } = string.Empty;
        public string Id { get; init; } = string.Empty;
        public string Sucursal { get; init; } = string.Empty;
        public string Numero { get; init; } = string.Empty;
        public string Letra { get; init; } = string.Empty;
        public string TcDescripcion { get; set; } = string.Empty;
        public Cabecera? Cabecera { get; set; }
        public List<Renglon> Asiento { get; set; } = [];
        public List<string> Aplicados { get; set; } = [];
        public bool Electronico { get; set; }
        public string Contraasiento { get; set; } = string.Empty;
        public bool Existe => Cabecera is not null || Asiento.Count > 0;
        public bool AfectaLibroIva => Asiento.Any(r => r.LivaTipo.Length > 0);
        public decimal ImporteTotal => Asiento.Select(r => r.CabImporte).FirstOrDefault(x => x != 0);
        public string Unidad => Cabecera?.Unidad is { Length: > 0 } u ? u : Asiento.Select(r => r.Unidad).FirstOrDefault(u => u.Length > 0) ?? string.Empty;
    }

    // ── Contexto y búsqueda ──────────────────────────────────────────────────────────────────────

    public Task<VentasAnulacionContexto> GetContextoAsync(CancellationToken ct = default) => EjecutarAsync("Contexto", async cn =>
    {
        var tipos = await TiposPermitidosAsync(cn, ct);
        var cn_ = await LeerConfigAsync(cn, null, ct);
        return new VentasAnulacionContexto { Tipos = tipos, ComprobanteContraasiento = cn_ };
    }, ct);

    public Task<VentasAnulacionResultado> BuscarAsync(VentasAnulacionFiltro filtro, CancellationToken ct = default) => EjecutarAsync("Buscar", async cn =>
    {
        var tipos = (await TiposPermitidosAsync(cn, ct)).Select(t => t.Codigo).ToList();
        var tc = (filtro.Tc ?? string.Empty).Trim().ToUpperInvariant();
        if (tc.Length > 0 && !tipos.Contains(tc, StringComparer.OrdinalIgnoreCase)) throw new ReglaException($"Tu usuario no tiene permiso para anular comprobantes {tc}.");
        var lista = tc.Length > 0 ? [tc] : tipos;
        var pageSize = Math.Clamp(filtro.PageSize, 10, 200);
        var page = Math.Max(1, filtro.PageNumber);
        if (lista.Count == 0) return new VentasAnulacionResultado { PageNumber = 1, PageSize = pageSize };

        var hasta = (filtro.FechaHasta ?? DateTime.Today).Date;
        var desde = (filtro.FechaDesde ?? hasta.AddDays(-30)).Date;
        if (desde > hasta) (desde, hasta) = (hasta, desde);
        if ((hasta - desde).TotalDays > 3700) throw new ReglaException("Elegí un período de hasta 10 años.");
        var u = await UsuarioAsync(cn, null, ct);
        var texto = (filtro.Busqueda ?? string.Empty).Trim();
        static string Literal(string s) => s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_").Replace("[", "\\[");
        var textoNumero = new string(texto.Where(char.IsLetterOrDigit).ToArray());
        var filas = (await cn.QueryAsync<FilaTotal>(new CommandDefinition("""
            WITH q AS (
                SELECT c.ID Id, LTRIM(RTRIM(c.TC)) Tc, LTRIM(RTRIM(c.IDCOMPROBANTE)) IdComprobante, ISNULL(c.IDCOMPLEMENTO,0) IdComplemento,
                    c.FECHA Fecha, LTRIM(RTRIM(ISNULL(c.CUENTA,''))) Cuenta, ISNULL(c.NOMBRE,'') Cliente, ISNULL(c.IMPORTE,0) Importe,
                    CONVERT(bit,ISNULL(c.ANULADA,0)) Anulada, LTRIM(RTRIM(ISNULL(c.UNEGOCIO,''))) UnidadNegocio, LTRIM(RTRIM(ISNULL(c.Usuario,''))) Usuario,
                    ROW_NUMBER() OVER (ORDER BY c.FECHA DESC, c.ID DESC) Fila, COUNT(*) OVER () Total
                FROM dbo.V_MV_CPTE c
                WHERE c.FECHA >= @Desde AND c.FECHA < DATEADD(day, 1, @Hasta) AND ISNULL(c.IDCOMPLEMENTO,0) = 0
                  AND LTRIM(RTRIM(c.TC)) IN @Tipos
                  AND (@IncluirAnulados = 1 OR ISNULL(c.ANULADA,0) = 0)
                  AND (@Admin = 1 OR LTRIM(RTRIM(ISNULL(c.UNEGOCIO,''))) IN ('', @Unidad))
                  AND (@Texto = '' OR c.NOMBRE LIKE @Like ESCAPE '\' OR LTRIM(RTRIM(c.CUENTA)) LIKE @Like ESCAPE '\'
                       OR c.IDCOMPROBANTE LIKE @LikeNumero ESCAPE '\')
            )
            SELECT q.*, ISNULL(LTRIM(RTRIM(t.DESCRIPCION)),'') TcDescripcion, ISNULL(e.CAE,'') Cae
            FROM q
            OUTER APPLY (SELECT TOP (1) DESCRIPCION FROM dbo.V_TA_CPTE WHERE LTRIM(RTRIM(CODIGO)) = q.Tc AND LTRIM(RTRIM(SISTEMA)) = 'Ventas' ORDER BY Talonario) t
            OUTER APPLY (SELECT TOP (1) ISNULL(NULLIF(LTRIM(RTRIM(CAE)),''), N'Sí') CAE FROM dbo.V_MV_CPTE_ELECTRONICOS WHERE TC = q.Tc AND IdComprobante = q.IdComprobante) e
            WHERE q.Fila BETWEEN @Primera AND @Ultima
            ORDER BY q.Fila;
            """, new
        {
            Desde = desde, Hasta = hasta, Tipos = lista, filtro.IncluirAnulados, u.Admin, u.Unidad, Texto = texto,
            Like = "%" + Literal(texto) + "%", LikeNumero = "%" + Literal(textoNumero) + "%",
            Primera = (page - 1) * pageSize + 1, Ultima = page * pageSize
        }, commandTimeout: 60, cancellationToken: ct))).ToList();
        return new VentasAnulacionResultado { Items = filas.Cast<VentasAnulacionFila>().ToList(), Total = filas.FirstOrDefault()?.Total ?? 0, PageNumber = page, PageSize = pageSize };
    }, ct);

    private sealed class FilaTotal : VentasAnulacionFila { public int Total { get; set; } public long Fila { get; set; } }

    private sealed class Conciliacion { public string Id { get; set; } = string.Empty; public DateTime? Desde { get; set; } public DateTime? Hasta { get; set; } }

    private async Task<List<VentasAnulacionTipo>> TiposPermitidosAsync(SqlConnection cn, CancellationToken ct)
    {
        var tipos = (await cn.QueryAsync<(string Codigo, string Descripcion)>(new CommandDefinition("""
            SELECT LTRIM(RTRIM(CODIGO)), MIN(LTRIM(RTRIM(ISNULL(DESCRIPCION,'')))) FROM dbo.V_TA_CPTE
            WHERE LTRIM(RTRIM(SISTEMA)) = 'Ventas' AND LTRIM(RTRIM(CODIGO)) IN @Tipos GROUP BY LTRIM(RTRIM(CODIGO));
            """, new { Tipos = VentasAnulacionReglas.TiposSoportados }, cancellationToken: ct))).ToList();
        var permitidos = new List<VentasAnulacionTipo>();
        foreach (var codigo in VentasAnulacionReglas.TiposSoportados)
        {
            var t = tipos.FirstOrDefault(x => x.Codigo.Equals(codigo, StringComparison.OrdinalIgnoreCase));
            if (t.Codigo is null) continue;
            if (await permissions.HasAccessAsync(VentasAnulacionReglas.ClavePermiso(codigo), ct)) permitidos.Add(new VentasAnulacionTipo(codigo, t.Descripcion));
        }
        return permitidos;
    }

    // ── Revisión ─────────────────────────────────────────────────────────────────────────────────

    public Task<VentasAnulacionRevision> RevisarAsync(string tc, string idComprobante, CancellationToken ct = default) => EjecutarAsync("Revisar", async cn =>
    {
        var (t, id) = await ValidarPedidoAsync(tc, idComprobante, ct);
        var u = await UsuarioAsync(cn, null, ct);
        var d = await LeerAsync(cn, null, t, id, ct);
        return await RevisionAsync(cn, null, d, u, ct);
    }, ct);

    private async Task<(string Tc, string Id)> ValidarPedidoAsync(string tc, string idComprobante, CancellationToken ct)
    {
        var t = (tc ?? string.Empty).Trim().ToUpperInvariant();
        var id = (idComprobante ?? string.Empty).Trim().ToUpperInvariant();
        if (!VentasAnulacionReglas.EsSoportado(t)) throw new ReglaException($"Los comprobantes {t} todavía no se anulan desde AlfaCore.");
        if (id.Length != 13) throw new ReglaException("El número de comprobante no es válido.");
        if (!await permissions.HasAccessAsync(VentasAnulacionReglas.ClavePermiso(t), ct)) throw new ReglaException($"Tu usuario no tiene permiso para anular comprobantes {t}.");
        return (t, id);
    }

    private static async Task<Datos> LeerAsync(SqlConnection cn, SqlTransaction? tx, string tc, string id, CancellationToken ct)
    {
        var (suc, nro, let) = VentasAnulacionReglas.Partes(id);
        var bloqueo = tx is null ? string.Empty : " WITH (UPDLOCK, HOLDLOCK)";
        var d = new Datos { Tc = tc, Id = id, Sucursal = suc, Numero = nro, Letra = let };
        d.Cabecera = await cn.QueryFirstOrDefaultAsync<Cabecera>(new CommandDefinition($"""
            SELECT TOP (1) c.ID Id, c.FECHA Fecha, LTRIM(RTRIM(ISNULL(c.CUENTA,''))) Cuenta, LTRIM(RTRIM(ISNULL(c.NOMBRE,''))) Nombre,
                   ISNULL(c.IMPORTE,0) Importe, CONVERT(bit, ISNULL(c.ANULADA,0)) Anulada, LTRIM(RTRIM(ISNULL(c.UNEGOCIO,''))) Unidad,
                   LTRIM(RTRIM(ISNULL(c.TCORIGEN,''))) TcOrigen, LTRIM(RTRIM(ISNULL(c.COMPROBANTEORIGEN,''))) ComprobanteOrigen,
                   ISNULL(c.Anticipo,0) Anticipo, LTRIM(RTRIM(ISNULL(c.NroAnticipo,''))) NroAnticipo
            FROM dbo.V_MV_CPTE c{bloqueo}
            WHERE LTRIM(RTRIM(c.TC)) = @Tc AND c.IDCOMPROBANTE = @Id AND ISNULL(c.IDCOMPLEMENTO,0) = 0
            ORDER BY c.ID;
            """, new { Tc = tc, Id = id }, tx, cancellationToken: ct));
        d.Asiento = (await cn.QueryAsync<Renglon>(new CommandDefinition($"""
            SELECT LTRIM(RTRIM(ISNULL(a.CUENTA,''))) Cuenta, ISNULL(a.SECUENCIA,0) Secuencia, a.FECHA Fecha, UPPER(LTRIM(RTRIM(ISNULL(a.[DEBE-HABER],'')))) Dh,
                   ISNULL(a.IMPORTE,0) Importe, ISNULL(a.CABIMPORTE,0) CabImporte, LTRIM(RTRIM(ISNULL(a.CABNOMBRE,''))) CabNombre,
                   LTRIM(RTRIM(ISNULL(a.CABCUENTA,''))) CabCuenta, LTRIM(RTRIM(ISNULL(a.DETALLE,''))) Detalle, LTRIM(RTRIM(ISNULL(a.LIVA_TIPO,''))) LivaTipo,
                   ISNULL(a.CONTABILIZADO,0) Contabilizado, LTRIM(RTRIM(ISNULL(a.PERIODO,''))) Periodo, ISNULL(a.TIPO_REG,'') TipoReg,
                   LTRIM(RTRIM(ISNULL(a.IdBanco,''))) IdBanco, LTRIM(RTRIM(ISNULL(a.NroComprobanteBancario,''))) NroComprobanteBancario, a.VENCIMIENTO Vencimiento,
                   LTRIM(RTRIM(ISNULL(a.Tc_Origen,''))) TcOrigen, LTRIM(RTRIM(ISNULL(a.Cpte_Origen,''))) CpteOrigen, LTRIM(RTRIM(ISNULL(a.UNEGOCIO,''))) Unidad,
                   CONVERT(bit, CASE WHEN UPPER(LTRIM(RTRIM(ISNULL(m.MedioDePago,'')))) = 'CH' THEN 1 ELSE 0 END) Cheque
            FROM dbo.MV_ASIENTOS a{bloqueo}
            LEFT JOIN dbo.MA_CUENTAS m ON LTRIM(RTRIM(m.CODIGO)) = LTRIM(RTRIM(a.CUENTA))
            WHERE a.TC = @Tc AND a.SUCURSAL = @Suc AND a.NUMERO = @Nro AND a.LETRA = @Let
            ORDER BY a.SECUENCIA;
            """, new { Tc = tc, Suc = suc, Nro = nro, Let = let }, tx, commandTimeout: 60, cancellationToken: ct))).ToList();
        d.Electronico = await cn.ExecuteScalarAsync<int>(new CommandDefinition("""
            IF OBJECT_ID(N'dbo.V_MV_CPTE_ELECTRONICOS', N'U') IS NULL SELECT 0
            ELSE SELECT COUNT(*) FROM dbo.V_MV_CPTE_ELECTRONICOS WHERE TC = @Tc AND IDCOMPROBANTE = @Id;
            """, new { Tc = tc, Id = id }, tx, cancellationToken: ct)) > 0;
        if (!VentasAnulacionReglas.EsCobranza(tc))
        {
            var aplicados = await cn.QueryAsync<(string Tc, string Suc, string Nro, string Let)>(new CommandDefinition("""
                SELECT LTRIM(RTRIM(ISNULL(TC,''))), LTRIM(RTRIM(ISNULL(SUCURSAL,''))), LTRIM(RTRIM(ISNULL(NUMERO,''))), LTRIM(RTRIM(ISNULL(LETRA,'')))
                FROM dbo.MV_APLICACION
                WHERE TCO_ORIGEN = @Tc AND SUCURSAL_ORIGEN = @Suc AND NUMERO_ORIGEN = @Nro AND LETRA_ORIGEN = @Let
                ORDER BY ID;
                """, new { Tc = tc, Suc = suc, Nro = nro, Let = let }, tx, cancellationToken: ct));
            d.Aplicados = aplicados.Where(a => VentasAnulacionReglas.AplicacionBloquea(tc, a.Tc))
                .Select(a => $"{a.Tc} {a.Suc}-{a.Nro} {a.Let}").Distinct().ToList();
        }
        d.TcDescripcion = await cn.ExecuteScalarAsync<string?>(new CommandDefinition("""
            SELECT TOP (1) LTRIM(RTRIM(ISNULL(DESCRIPCION,''))) FROM dbo.V_TA_CPTE WHERE LTRIM(RTRIM(CODIGO)) = @Tc AND LTRIM(RTRIM(SISTEMA)) = 'Ventas';
            """, new { Tc = tc }, tx, cancellationToken: ct)) ?? string.Empty;
        d.Contraasiento = await LeerConfigAsync(cn, tx, ct);
        return d;
    }

    private static async Task<string> LeerConfigAsync(SqlConnection cn, SqlTransaction? tx, CancellationToken ct)
        => (await cn.ExecuteScalarAsync<string?>(new CommandDefinition("""
            SELECT TOP (1) LTRIM(RTRIM(ISNULL(VALOR,''))) FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = UPPER(@Clave);
            """, new { Clave = ClaveContraasiento }, tx, cancellationToken: ct)) ?? string.Empty).Trim().ToUpperInvariant();

    private static async Task<VentasAnulacionRevision> RevisionAsync(SqlConnection cn, SqlTransaction? tx, Datos d, Usuario u, CancellationToken ct)
    {
        var bloqueos = new List<string>();
        var cobranza = VentasAnulacionReglas.EsCobranza(d.Tc);
        var numero = $"{d.Tc} {VentasAnulacionReglas.NumeroVisible(d.Id)}";
        if (!d.Existe) bloqueos.Add($"El comprobante {numero} no existe.");
        else
        {
            if (!u.Admin && d.Unidad.Length > 0 && !d.Unidad.Equals(u.Unidad, StringComparison.OrdinalIgnoreCase))
                bloqueos.Add($"El comprobante es de la unidad de negocio {d.Unidad} y tu usuario trabaja en {u.Unidad}.");
            if (d.Electronico)
                bloqueos.Add("El comprobante es electrónico (tiene CAE): no puede anularse. Para cancelarlo emití una nota de crédito.");
            if (YaAnulado(d)) bloqueos.Add(cobranza ? "La cobranza ya fue anulada." : "El comprobante ya fue anulado.");
            if (!cobranza)
            {
                // ValidacionesCPTE 4º: es un anticipo descontado en otro comprobante vigente.
                var afectados = (await cn.QueryAsync<string>(new CommandDefinition("""
                    SELECT LTRIM(RTRIM(TC)) + ' ' + LTRIM(RTRIM(IDCOMPROBANTE)) FROM dbo.V_MV_CPTE
                    WHERE NroAnticipo = @Id AND ISNULL(IDCOMPLEMENTO,0) = 0 AND ISNULL(ANULADA,0) = 0;
                    """, new { d.Id }, tx, cancellationToken: ct))).ToList();
                if (afectados.Count > 0)
                    bloqueos.Add($"Es un anticipo que afecta a: {string.Join(", ", afectados)}. Anulá primero esos comprobantes.");
                // ValidacionesCPTE 5º: un remito incluido en un informe de recepción.
                if (d.Tc == "RM")
                {
                    var ir = await cn.QueryFirstOrDefaultAsync<string?>(new CommandDefinition("""
                        SELECT TOP (1) LTRIM(RTRIM(TC)) + ' ' + LTRIM(RTRIM(IDCOMPROBANTE)) FROM dbo.V_MV_STOCK
                        WHERE TC_ORIGEN = @Tc AND IDCOMPROBANTE_ORIGEN = @Id AND ISNULL(ANULADO,0) = 0 AND LTRIM(RTRIM(TC)) = 'IR';
                        """, new { d.Tc, d.Id }, tx, cancellationToken: ct));
                    if (ir is not null) bloqueos.Add($"El remito está incluido en el informe de recepción {ir}: no se puede anular.");
                }
            }
            // TieneConciliacion: una cuenta del asiento en una conciliación bancaria finalizada.
            foreach (var r in d.Asiento.Where(r => r.Fecha is not null).GroupBy(r => (r.Cuenta, r.Fecha!.Value.Date)).Select(g => g.First()))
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
            var contabilizado = d.Asiento.FirstOrDefault(r => r.Contabilizado != 0);
            if (!cobranza && contabilizado is not null)
                bloqueos.Add($"El comprobante está incluido en un asiento resumen ({contabilizado.Contabilizado}). Anulá primero el asiento resumen.");
            if (cobranza)
            {
                // ValidacionesCOBR: los cheques recibidos tienen que seguir en cartera.
                foreach (var r in d.Asiento.Where(r => r.Cheque && r.NroComprobanteBancario.Length > 0))
                {
                    var enCartera = await cn.ExecuteScalarAsync<int>(new CommandDefinition("""
                        SELECT COUNT(*) FROM dbo.V_ChequesEnCartera
                        WHERE LTRIM(RTRIM(IdBanco)) = @Banco AND LTRIM(RTRIM(NroComprobanteBancario)) = @Nro AND (@Vto IS NULL OR VENCIMIENTO = @Vto);
                        """, new { Banco = r.IdBanco, Nro = r.NroComprobanteBancario, Vto = r.Vencimiento }, tx, cancellationToken: ct));
                    if (enCartera == 0)
                        bloqueos.Add($"El cheque {r.NroComprobanteBancario} ya no está en cartera (se entregó en un pago o se depositó). Anulá primero esos movimientos.");
                }
            }
        }
        var tieneOrigen = d.Cabecera is { TcOrigen.Length: > 0, ComprobanteOrigen.Length: > 0 };
        return new VentasAnulacionRevision
        {
            Tc = d.Tc, TcDescripcion = d.TcDescripcion, IdComprobante = d.Id, Fecha = d.Cabecera?.Fecha ?? d.Asiento.FirstOrDefault()?.Fecha,
            Cuenta = d.Cabecera?.Cuenta ?? d.Asiento.FirstOrDefault()?.CabCuenta ?? string.Empty,
            Cliente = d.Cabecera?.Nombre is { Length: > 0 } n ? n : d.Asiento.FirstOrDefault()?.CabNombre ?? string.Empty,
            Importe = d.Cabecera?.Importe ?? d.ImporteTotal,
            Bloqueos = bloqueos, Aplicados = d.Aplicados,
            Pasos = VentasAnulacionReglas.Pasos(d.Tc, d.Asiento.Count > 0, d.AfectaLibroIva, d.Contraasiento, tieneOrigen),
            Huella = Huella(d)
        };
    }

    private static bool YaAnulado(Datos d)
    {
        if (VentasAnulacionReglas.EsCobranza(d.Tc))
            return d.Cabecera?.Anulada == true || (d.Asiento.Count > 0 && d.Asiento[0].CabImporte == 0 && d.Asiento[0].IdBanco.Length == 0);
        if (d.Cabecera is not null) return d.Cabecera.Anulada && !VentasAnulacionReglas.PermiteReanular(d.Tc);
        return d.Asiento.Count > 0 && d.Asiento[0].CabImporte == 0;
    }

    private static string Huella(Datos d)
    {
        var texto = string.Join("|", d.Cabecera?.Anulada, d.Cabecera?.Importe, d.Asiento.Count, d.Asiento.Sum(r => r.CabImporte), d.Asiento.Sum(r => r.Importe),
            string.Join(",", d.Aplicados), d.Asiento.Sum(r => r.Contabilizado), d.Contraasiento);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(texto)))[..16];
    }

    // ── Anulación ────────────────────────────────────────────────────────────────────────────────

    public Task<VentasAnulacionHecha> AnularAsync(VentasAnulacionPedido pedido, CancellationToken ct = default) => EjecutarAsync("Anular", async cn =>
    {
        var (tc, id) = await ValidarPedidoAsync(pedido.Tc, pedido.IdComprobante, ct);
        await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var lockResult = await cn.ExecuteScalarAsync<int>(new CommandDefinition("""
            DECLARE @r int; EXEC @r = sys.sp_getapplock @Resource = @Recurso, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 15000; SELECT @r;
            """, new { Recurso = $"ALFACORE_ANULACION_VENTA:{tc}:{id}" }, tx, cancellationToken: ct));
        if (lockResult < 0) throw new ReglaException("Otro usuario está anulando este comprobante. Volvé a intentar en un momento.");
        var hecha = await cn.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM dbo.ALFACORE_VENTA_ANULACION WHERE Operacion = @Operacion;", new { pedido.Operacion }, tx, cancellationToken: ct));
        if (hecha > 0)
        {
            await tx.RollbackAsync(ct);
            return new VentasAnulacionHecha(tc, id, $"{tc} {VentasAnulacionReglas.NumeroVisible(id)} anulado con éxito.");
        }

        var u = await UsuarioAsync(cn, tx, ct);
        var d = await LeerAsync(cn, tx, tc, id, ct);
        var revision = await RevisionAsync(cn, tx, d, u, ct);
        if (revision.Huella != pedido.Huella) throw new ReglaException("El comprobante cambió desde que lo revisaste. Volvé a abrir la anulación.");
        if (!revision.SePuedeAnular) throw new ReglaException(revision.Bloqueos[0]);
        if (revision.Aplicados.Count > 0 && !pedido.AceptaAplicados) throw new ReglaException("Confirmá que querés anular el comprobante aunque tenga comprobantes aplicados.");

        string? contraasiento = null;
        if (VentasAnulacionReglas.EsCobranza(tc)) await AnularCobranzaAsync(cn, tx, d, ct);
        else contraasiento = await AnularComprobanteAsync(cn, tx, d, ct);

        var fecha = revision.Fecha;
        await ComprobanteAcciones.RegistrarAsync(cn, tx, tc, id, ComprobanteAcciones.Baja, u.Nombre, Proceso, ct,
            comentario: "Anulación de Cpte (AlfaCore)", fecha: fecha, cuenta: revision.Cuenta.Length == 0 ? null : revision.Cuenta);
        await cn.ExecuteAsync(new CommandDefinition("""
            INSERT INTO dbo.ALFACORE_VENTA_ANULACION (Operacion, TC, IdComprobante, Importe, Contraasiento, Usuario)
            VALUES (@Operacion, @Tc, @Id, @Importe, @Contraasiento, @Usuario);
            """, new { pedido.Operacion, Tc = tc, Id = id, revision.Importe, Contraasiento = contraasiento, Usuario = u.Nombre }, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);

        await events.LogAuditAsync(Modulo, "Anulacion", "V_MV_CPTE", $"{tc} {id}",
            $"Anuló {tc} {VentasAnulacionReglas.NumeroVisible(id)} de {revision.Cliente} por {revision.Importe:N2}.",
            new { revision.Aplicados, contraasiento, asiento = d.Asiento.Select(r => new { r.Cuenta, r.Dh, r.Importe, r.Detalle }) }, CancellationToken.None);
        var extra = contraasiento is null ? string.Empty : $" Se generó el contraasiento {contraasiento}.";
        return new VentasAnulacionHecha(tc, id, $"{tc} {VentasAnulacionReglas.NumeroVisible(id)} anulado con éxito.{extra}");
    }, ct);

    /// <summary>ProcesoAnulaCOBR: asiento en cero con leyenda, cobranza anulada y aplicaciones borradas.</summary>
    private static async Task AnularCobranzaAsync(SqlConnection cn, SqlTransaction tx, Datos d, CancellationToken ct)
    {
        var p = new { d.Tc, d.Id, Suc = d.Sucursal, Nro = d.Numero, Let = d.Letra };
        if (d.Asiento.Count > 0)
        {
            var primero = d.Asiento[0];
            await cn.ExecuteAsync(new CommandDefinition("""
                UPDATE dbo.MV_ASIENTOS SET DETALLE = @Detalle, IMPORTE = 0, NroComprobanteBancario = NULL, IdBanco = NULL, VENCIMIENTO = NULL, CABIMPORTE = 0
                WHERE TC = @Tc AND SUCURSAL = @Suc AND NUMERO = @Nro AND LETRA = @Let;
                """, new { p.Tc, p.Suc, p.Nro, p.Let, Detalle = VentasAnulacionReglas.DetalleCobranzaAnulada(primero.NroComprobanteBancario, primero.CabImporte, primero.Detalle) },
                tx, cancellationToken: ct));
        }
        await cn.ExecuteAsync(new CommandDefinition("""
            UPDATE dbo.V_MV_CPTE SET ANULADA = 1 WHERE TC = @Tc AND IDCOMPROBANTE = @Id;
            DELETE dbo.MV_APLICACION WHERE TC = @Tc AND SUCURSAL = @Suc AND NUMERO = @Nro AND LETRA = @Let;
            DELETE dbo.MV_APLICACION WHERE TC_PRINT = @Tc AND IdComprobante_Print = @Id;
            """, p, tx, cancellationToken: ct));
    }

    /// <summary>ValidacionesCPTE ya hechas: ProcesoRestauracionPreparacion, ProcesoAnulaCPTE, stock y tablas auxiliares.</summary>
    private static async Task<string?> AnularComprobanteAsync(SqlConnection cn, SqlTransaction tx, Datos d, CancellationToken ct)
    {
        var tc = d.Tc;
        var p = new { Tc = tc, d.Id, Suc = d.Sucursal, Nro = d.Numero, Let = d.Letra };
        var origenTc = d.Cabecera?.TcOrigen ?? string.Empty;
        var origenId = d.Cabecera?.ComprobanteOrigen ?? string.Empty;
        var insumos = (await cn.QueryAsync<(string Articulo, decimal Cantidad)>(new CommandDefinition("""
            SELECT IDARTICULO, ISNULL(CANTIDAD,0) FROM dbo.V_MV_CPTEINSUMOS WHERE TC = @Tc AND IDCOMPROBANTE = @Id ORDER BY ID;
            """, p, tx, cancellationToken: ct))).ToList();

        // ProcesoRestauracionPreparacion: el remito o la factura de un pedido (NP) o presupuesto (PR) devuelve lo preparado.
        if ((tc is "RM" or "FC") && (origenTc is "NP" or "PR"))
            foreach (var i in insumos)
                await cn.ExecuteAsync(new CommandDefinition("""
                    UPDATE dbo.V_MV_CPTEINSUMOS SET CANTIDADAFACTURAR = CANTIDADAFACTURAR + @Cantidad, CANTIDADPREPARADA = CANTIDADPREPARADA - @Cantidad, Recepcion = 0
                    WHERE TC = @OrigenTc AND IDCOMPROBANTE = @OrigenId AND IDARTICULO = @Articulo;
                    """, new { i.Cantidad, i.Articulo, OrigenTc = origenTc, OrigenId = origenId }, tx, cancellationToken: ct));

        // Lo que la factura liberaba se lee antes de borrar sus aplicaciones (como el legacy, que arma el lote antes de ejecutarlo).
        var origenesFactura = new List<(string Tc, string Id)>();
        if (VentasAnulacionReglas.EsFactura(tc) && origenTc.Length > 0 && origenId.Length > 0 && origenTc == "RM")
            origenesFactura = (await cn.QueryAsync<(string Tc, string Id)>(new CommandDefinition("""
                SELECT LTRIM(RTRIM(ISNULL(TCO_ORIGEN,''))),
                       ISNULL(NULLIF(LTRIM(RTRIM(IDComprobante_Origen)),''), ISNULL(SUCURSAL_ORIGEN,'') + ISNULL(NUMERO_ORIGEN,'') + ISNULL(LETRA_ORIGEN,''))
                FROM dbo.MV_APLICACION WHERE TC = @Tc AND (IDComprobante = @Id OR (SUCURSAL = @Suc AND NUMERO = @Nro AND LETRA = @Let)) ORDER BY ID;
                """, p, tx, cancellationToken: ct))).ToList();

        // ND de un débito a proveedor (NCPE): libera la NCPE y borra su contraasiento.
        var primero = d.Asiento.FirstOrDefault();
        if (tc == "ND" && primero is not null && primero.TcOrigen == "NCPE" && primero.CpteOrigen.Length == 13)
        {
            var (s, n, l) = VentasAnulacionReglas.Partes(primero.CpteOrigen);
            await cn.ExecuteAsync(new CommandDefinition("""
                UPDATE dbo.MV_ASIENTOS SET Conciliado = 0 WHERE TC = 'NCPE' AND SUCURSAL = @S AND NUMERO = @N AND LETRA = @L;
                DELETE dbo.MV_ASIENTOS WHERE TC = 'NCPE' AND Tc_Origen = 'NCPE' AND Cpte_Origen = @Cpte;
                """, new { S = s, N = n, L = l, Cpte = primero.CpteOrigen }, tx, cancellationToken: ct));
        }

        // Asiento: contraasiento (si está configurado y el comprobante va al Libro de IVA) o importes en cero.
        string? contraasiento = null;
        var cn_ = d.Contraasiento;
        var nombre = VentasAnulacionReglas.NombreAnulado(d.Asiento.Select(r => r.CabNombre).FirstOrDefault(x => x.Length > 0) ?? string.Empty);
        var detalle = VentasAnulacionReglas.DetalleAnulado(d.ImporteTotal, d.Asiento.Select(r => r.Detalle).FirstOrDefault(x => x.Length > 0) ?? string.Empty);
        var nombres = new { p.Tc, p.Suc, p.Nro, p.Let, d.Id, Nombre = nombre, Detalle = detalle };
        if (d.Asiento.Count > 0 && d.AfectaLibroIva && cn_.Length > 0)
            contraasiento = await GenerarContraasientoAsync(cn, tx, d, cn_, ct);
        if ((d.AfectaLibroIva || tc is "FP" or "NCFP") && cn_.Length == 0)
            await cn.ExecuteAsync(new CommandDefinition($"""
                UPDATE dbo.MV_ASIENTOS SET IMPORTE = 0, CABIMPORTE = 0, {LivaEnCero}, CABNOMBRE = @Nombre, DETALLE = @Detalle
                WHERE TC = @Tc AND SUCURSAL = @Suc AND NUMERO = @Nro AND LETRA = @Let;
                UPDATE dbo.MV_ASIENTOS SET IMPORTE = 0, CABIMPORTE = 0, {LivaEnCero}, CABNOMBRE = @Nombre, DETALLE = @Detalle
                WHERE TC = 'CMV' AND Tc_Origen = @Tc AND Cpte_Origen = @Id;
                """, nombres, tx, cancellationToken: ct));
        if (!d.AfectaLibroIva)
            await cn.ExecuteAsync(new CommandDefinition($"""
                UPDATE dbo.MV_ASIENTOS SET {LivaEnCero}, CABNOMBRE = @Nombre, DETALLE = @Detalle
                WHERE TC = @Tc AND SUCURSAL = @Suc AND NUMERO = @Nro AND LETRA = @Let;
                """, nombres, tx, cancellationToken: ct));
        else if (cn_.Length > 0)
            await cn.ExecuteAsync(new CommandDefinition("""
                UPDATE dbo.MV_ASIENTOS SET CABNOMBRE = @Nombre, DETALLE = @Detalle WHERE TC = @Tc AND SUCURSAL = @Suc AND NUMERO = @Nro AND LETRA = @Let;
                """, nombres, tx, cancellationToken: ct));

        // Aplicaciones: lo que cancelaba y lo que tenía aplicado.
        await cn.ExecuteAsync(new CommandDefinition("""
            DELETE dbo.MV_APLICACION WHERE TC = @Tc AND SUCURSAL = @Suc AND NUMERO = @Nro AND LETRA = @Let;
            DELETE dbo.MV_APLICACION WHERE TCO_ORIGEN = @Tc AND SUCURSAL_ORIGEN = @Suc AND NUMERO_ORIGEN = @Nro AND LETRA_ORIGEN = @Let;
            """, p, tx, cancellationToken: ct));
        var cabCuenta = d.Asiento.Select(r => r.CabCuenta).FirstOrDefault(x => x.Length > 0) ?? string.Empty;
        if (contraasiento is not null && cabCuenta.Length > 0)
            await cn.ExecuteAsync(new CommandDefinition("""
                INSERT INTO dbo.MV_APLICACION (CUENTA, TC, SUCURSAL, NUMERO, LETRA, TCO_ORIGEN, SUCURSAL_ORIGEN, NUMERO_ORIGEN, LETRA_ORIGEN, IMPORTE)
                VALUES (@Cuenta, @Cn, @Suc, @Nro, 'X', @Tc, @Suc, @Nro, @Let, @Importe);
                """, new { Cuenta = cabCuenta, Cn = cn_, p.Suc, p.Nro, p.Tc, p.Let, Importe = d.ImporteTotal }, tx, cancellationToken: ct));

        // El comprobante y su origen.
        if (tc == "RM")
        {
            if (origenTc.Length > 0 && origenId.Length > 0)
                await cn.ExecuteAsync(new CommandDefinition(
                    "UPDATE dbo.V_MV_CPTE SET FINALIZADA = 0 WHERE TC = @OTc AND IDCOMPROBANTE = @OId AND ISNULL(IDCOMPLEMENTO,0) = 0;",
                    new { OTc = origenTc, OId = origenId }, tx, cancellationToken: ct));
            await cn.ExecuteAsync(new CommandDefinition("""
                UPDATE dbo.V_MV_STOCK SET ANULADO = 1 WHERE TC = @Tc AND IDCOMPROBANTE = @Id AND ISNULL(IDCOMPLEMENTO,0) = 0;
                UPDATE dbo.V_MV_CPTE SET ANULADA = 1, FINALIZADA = 1 WHERE TC = @Tc AND IDCOMPROBANTE = @Id AND ISNULL(IDCOMPLEMENTO,0) = 0;
                """, p, tx, cancellationToken: ct));
        }
        else if (VentasAnulacionReglas.EsFactura(tc))
        {
            var oTc = origenTc; var oId = origenId;
            if (oTc.Length > 0 && oId.Length > 0)
            {
                foreach (var o in origenesFactura)
                {
                    (oTc, oId) = o;
                    await cn.ExecuteAsync(new CommandDefinition("UPDATE dbo.V_MV_CPTE SET FINALIZADA = 0 WHERE TC = @OTc AND IDCOMPROBANTE = @OId;",
                        new { OTc = oTc, OId = oId }, tx, cancellationToken: ct));
                }
                if (oTc == "NP")
                    foreach (var i in insumos)
                        await cn.ExecuteAsync(new CommandDefinition("""
                            UPDATE dbo.V_MV_CPTEINSUMOS SET CANTIDADPREPARADA = CANTIDADPREPARADA - @Cantidad WHERE TC = @OTc AND IDCOMPROBANTE = @OId AND IDARTICULO = @Articulo;
                            UPDATE dbo.V_MV_CPTEINSUMOS SET CANTIDADPREPARADA = 0 WHERE TC = @OTc AND IDCOMPROBANTE = @OId AND IDARTICULO = @Articulo AND CANTIDADPREPARADA < 0;
                            """, new { i.Cantidad, i.Articulo, OTc = oTc, OId = oId }, tx, cancellationToken: ct));
                await cn.ExecuteAsync(new CommandDefinition("""
                    UPDATE dbo.V_MV_CPTE SET FINALIZADA = 0 WHERE TC = @OTc AND IDCOMPROBANTE = @OId;
                    UPDATE dbo.V_MV_CPTE SET FINALIZADA = 0 WHERE TC = @OTc AND IDCOMPROBANTE = @OId AND ISNULL(IDCOMPLEMENTO,0) = 0;
                    """, new { OTc = oTc, OId = oId }, tx, cancellationToken: ct));
            }
            await cn.ExecuteAsync(new CommandDefinition("UPDATE dbo.V_MV_CPTE SET ANULADA = 1 WHERE TC = @Tc AND IDCOMPROBANTE = @Id AND ISNULL(IDCOMPLEMENTO,0) = 0;", p, tx, cancellationToken: ct));
        }
        else
            await cn.ExecuteAsync(new CommandDefinition("UPDATE dbo.V_MV_CPTE SET ANULADA = 1 WHERE TC = @Tc AND IDCOMPROBANTE = @Id AND ISNULL(IDCOMPLEMENTO,0) = 0;", p, tx, cancellationToken: ct));

        // Anticipos: la factura que descontaba un anticipo lo libera; la factura anticipo pierde la marca.
        if (d.Cabecera is { } c)
        {
            if (c.NroAnticipo.Length > 0)
                await cn.ExecuteAsync(new CommandDefinition(
                    "UPDATE dbo.V_MV_CPTE SET Anticipo = 1, NroAnticipo = NULL WHERE TC = 'FC' AND IDCOMPROBANTE = @Anticipo AND ISNULL(IDCOMPLEMENTO,0) = 0;",
                    new { Anticipo = c.NroAnticipo }, tx, cancellationToken: ct));
            else if (c.Anticipo != 0)
                await cn.ExecuteAsync(new CommandDefinition("UPDATE dbo.V_MV_CPTE SET Anticipo = 0 WHERE TC = @Tc AND IDCOMPROBANTE = @Id AND ISNULL(IDCOMPLEMENTO,0) = 0;", p, tx, cancellationToken: ct));
        }

        // ProcesoAnulaStockCPTE (incluye los PE por insumos).
        await cn.ExecuteAsync(new CommandDefinition("""
            UPDATE dbo.V_MV_STOCK SET ANULADO = 1 WHERE TC = @Tc AND IDCOMPROBANTE = @Id AND ISNULL(IDCOMPLEMENTO,0) = 0;
            UPDATE dbo.V_MV_STOCK SET ANULADO = 1 WHERE TC = 'PE' AND TC_ORIGEN = @Tc AND IDCOMPROBANTE_ORIGEN = @Id;
            """, p, tx, cancellationToken: ct));

        // Tablas de otros módulos: solo si existen en la base.
        await SiExisteAsync(cn, tx, ["V_MV_BONOS:TC", "V_MV_BONOS:IDCOMPROBANTE"],
            "UPDATE dbo.V_MV_BONOS SET TC = NULL, IDCOMPROBANTE = NULL WHERE TC = @Tc AND IDCOMPROBANTE = @Id;", p, ct);
        if (tc == "NC")
            await SiExisteAsync(cn, tx, ["V_MV_BONOS_DETALLE:IDNC"], "UPDATE dbo.V_MV_BONOS_DETALLE SET IDNC = NULL WHERE IDNC = @Id;", p, ct);
        if (tc == "FC")
            await SiExisteAsync(cn, tx, ["V_MV_MUTUALES:FACTURA"], "UPDATE dbo.V_MV_MUTUALES SET FACTURA = NULL WHERE FACTURA = @Id;", p, ct);
        if (primero is not null && primero.CpteOrigen.Length == 13 && primero.TcOrigen.Length > 0)
        {
            // ProcesoAnulaAstMutuales: el asiento de mutuales que generó la facturación.
            var (s, n, l) = VentasAnulacionReglas.Partes(primero.CpteOrigen);
            await cn.ExecuteAsync(new CommandDefinition($"""
                UPDATE dbo.MV_ASIENTOS SET IMPORTE = 0, CABIMPORTE = 0, {LivaEnCero}, CABNOMBRE = @Nombre,
                       DETALLE = LEFT(NCHAR(255) + NCHAR(255) + N'Anulado ** Importe (' + CONVERT(nvarchar(30), IMPORTE) + N') ** ' + ISNULL(DETALLE, N''), 200)
                WHERE TC = @OTc AND SUCURSAL = @S AND NUMERO = @N AND LETRA = @L AND Tc_Origen = 'MUTL';
                """, new { Nombre = nombre, OTc = primero.TcOrigen, S = s, N = n, L = l }, tx, cancellationToken: ct));
        }
        await SiExisteAsync(cn, tx, ["V_MV_RESERVAS:TC", "V_MV_RESERVAS:IDCOMPROBANTE"], "DELETE dbo.V_MV_RESERVAS WHERE TC = @Tc AND IDCOMPROBANTE = @Id;", p, ct);
        await SiExisteAsync(cn, tx, ["V_MV_COMANDA:TCG", "V_MV_COMANDA:IDCOMPROBANTEG", "V_MV_COMANDA:ESTADO"],
            "UPDATE dbo.V_MV_COMANDA SET ESTADO = 'A' WHERE TCG = @Tc AND IDCOMPROBANTEG = @Id;", p, ct);
        if (VentasAnulacionReglas.EsFactura(tc))
            await SiExisteAsync(cn, tx, ["V_MV_CPTETAREAS:TC", "V_MV_CPTETAREAS:NROFACTURA"],
                "UPDATE dbo.V_MV_CPTETAREAS SET NROFACTURA = '' WHERE TC = 'OT' AND NROFACTURA = @Id;", p, ct);
        if (tc == "RM")
        {
            await SiExisteAsync(cn, tx, ["V_MV_TROPA_STOCK:NROREMITO"], "UPDATE dbo.V_MV_TROPA_STOCK SET NROREMITO = NULL WHERE NROREMITO = @Id;", p, ct);
            foreach (var tabla in new[] { "V_MV_TROPA_MENUDENCIAS", "V_MV_TROPA_CUARTEODESP", "V_MV_TROPA_EMPAQUE" })
                await SiExisteAsync(cn, tx, [$"{tabla}:TC", $"{tabla}:IDCOMPROBANTE"],
                    $"UPDATE dbo.{tabla} SET TC = NULL, IDCOMPROBANTE = NULL WHERE IDCOMPROBANTE = @Id AND TC = 'RM';", p, ct);
        }
        await SiExisteAsync(cn, tx, ["V_MV_TROPA_STOCK:TC", "V_MV_TROPA_STOCK:IDCOMPROBANTE"],
            "UPDATE dbo.V_MV_TROPA_STOCK SET TC = NULL, IDCOMPROBANTE = NULL WHERE TC = @Tc AND IDCOMPROBANTE = @Id;", p, ct);
        return contraasiento;
    }

    private const string LivaEnCero = """
        LIVA_ImpNetoGrav = 0, LIVA_ImpNetoNGrav = 0, LIVA_EXENTO = 0, LIVA_ImpIVA = 0, LIVA_ImpIva2 = 0, LIVA_ImpIVA3 = 0, LIVA_ImpIVA4 = 0,
        LIVA_ImpIVARec = 0, LIVA_Ret_Perc = 0, LIVA_Ret_IBtos = 0, LIVA_Ret_Ganancias = 0, LIVA_ITC = 0, LIVA_TOTAL = 0
        """;

    private static readonly HashSet<string> LivaNegados = new(StringComparer.OrdinalIgnoreCase)
    {
        "LIVA_ImpNetoGrav", "LIVA_ImpNetoNGrav", "LIVA_EXENTO", "LIVA_ImpIVA", "LIVA_ImpIVA2", "LIVA_ImpIVA3", "LIVA_ImpIVA4",
        "LIVA_ImpIVARec", "LIVA_Ret_Perc", "LIVA_Ret_IBtos", "LIVA_Ret_Ganancias", "LIVA_TOTAL"
    };

    /// <summary>
    /// GeneraContraAsiento: copia el asiento de atrás para adelante con Debe y Haber invertidos, TC = ComprobanteCNAnulaciones,
    /// letra X, mismo número, asiento nuevo y el Libro de IVA en negativo. Las columnas se leen de la base (varían entre versiones).
    /// </summary>
    private static async Task<string> GenerarContraasientoAsync(SqlConnection cn, SqlTransaction tx, Datos d, string tcContra, CancellationToken ct)
    {
        var primero = d.Asiento[0];
        var fecha = primero.Fecha ?? throw new ReglaException("El asiento del comprobante no tiene fecha.");
        var asiento = await NumeracionAsiento.SiguienteAsync(cn, tx, primero.Periodo, fecha.Month, primero.TipoReg, ct);
        var columnas = (await cn.QueryAsync<string>(new CommandDefinition("""
            SELECT c.name FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id
            WHERE c.object_id = OBJECT_ID(N'dbo.MV_ASIENTOS') AND c.is_identity = 0 AND c.is_computed = 0 AND t.name NOT IN ('timestamp', 'rowversion')
            ORDER BY c.column_id;
            """, transaction: tx, cancellationToken: ct))).ToList();
        string Valor(string col) => col.ToUpperInvariant() switch
        {
            "NUMERO ASIENTO" => "@Asiento",
            "DEBE-HABER" => "CASE WHEN a.[DEBE-HABER] = 'D' THEN 'H' WHEN a.[DEBE-HABER] = 'H' THEN 'D' ELSE a.[DEBE-HABER] END",
            "TC" => "@Contra",
            "LETRA" => "'X'",
            "DETALLE" => "LEFT(N'(Por Anulación de Cpte: ' + a.TC + N' ' + a.SUCURSAL + a.NUMERO + a.LETRA + N') ' + ISNULL(a.DETALLE, N''), 200)",
            "SECUENCIA" => "ROW_NUMBER() OVER (ORDER BY a.SECUENCIA DESC)",
            _ when LivaNegados.Contains(col) => $"ISNULL(a.[{col}], 0) * -1",
            _ => $"a.[{col}]"
        };
        var lista = string.Join(", ", columnas.Select(c => $"[{c}]"));
        var valores = string.Join(", ", columnas.Select(Valor));
        await cn.ExecuteAsync(new CommandDefinition($"""
            INSERT INTO dbo.MV_ASIENTOS ({lista})
            SELECT {valores} FROM dbo.MV_ASIENTOS a
            WHERE a.TC = @Tc AND a.SUCURSAL = @Suc AND a.NUMERO = @Nro AND a.LETRA = @Let;
            """, new { Asiento = asiento, Contra = tcContra, d.Tc, Suc = d.Sucursal, Nro = d.Numero, Let = d.Letra }, tx, commandTimeout: 60, cancellationToken: ct));
        return $"{tcContra} {d.Sucursal}-{d.Numero} X (asiento {asiento})";
    }

    /// <summary>Ejecuta una sentencia solo si la tabla y las columnas existen (son de módulos que no todas las bases tienen).</summary>
    private static async Task SiExisteAsync(SqlConnection cn, SqlTransaction tx, string[] columnas, string sql, object parametros, CancellationToken ct)
    {
        foreach (var c in columnas)
        {
            var partes = c.Split(':');
            var existe = await cn.ExecuteScalarAsync<int>(new CommandDefinition(
                "SELECT CASE WHEN OBJECT_ID(@Tabla, N'U') IS NOT NULL AND COL_LENGTH(@Tabla, @Columna) IS NOT NULL THEN 1 ELSE 0 END;",
                new { Tabla = "dbo." + partes[0], Columna = partes[1] }, tx, cancellationToken: ct));
            if (existe == 0) return;
        }
        await cn.ExecuteAsync(new CommandDefinition(sql, parametros, tx, cancellationToken: ct));
    }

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
            if (!await permissions.HasAccessAsync(VentasAnulacionReglas.MenuKey, ct)) throw new ReglaException("Tu usuario no tiene permiso para Anulación de comprobantes.");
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
            var codigo = await events.LogErrorAsync(Modulo, accion, ex, "No se pudo completar la anulación del comprobante.", ct: ct);
            throw new AppUserFacingException("No se pudo completar la anulación del comprobante.", codigo, ex);
        }
    }
}
