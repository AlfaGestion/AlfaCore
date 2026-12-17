using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public interface IPedidosTableroService
{
    Task<PedidosTablero> GetTableroAsync(PedidosTableroFiltro filtro, CancellationToken ct = default);
    Task<IReadOnlyList<PedidoEstadoHistorial>> GetHistorialAsync(int idCpte, CancellationToken ct = default);
    /// <summary>Fija el estado de producción de un pedido (Nuevo, Planificado, En producción o Listo). No toca el comprobante.</summary>
    /// <summary>Devuelve un texto para mostrar (resultado del aviso por WhatsApp al pasar a Listo) o null.</summary>
    Task<string?> CambiarEstadoAsync(int idCpte, PedidoEstado estado, string? nota, CancellationToken ct = default);
}

/// <summary>
/// Tablero de pedidos (notas de pedido, TC 'NP') con estado de producción. El comprobante no se modifica: el estado
/// fino vive en PROD_PEDIDO_ESTADO (historial) y Entregado / Anulado salen de FINALIZADA / ANULADA del legacy.
/// </summary>
public sealed class PedidosTableroService(
    ISessionService sessionService, IAppUserSessionService appUserSession,
    IPermissionService permissions, IAppEventService events, IPedidoListoAvisoService aviso) : IPedidosTableroService
{
    public const string MenuKey = "D60-PEDIDOS";
    private const string Modulo = "PedidosTablero";

    public Task<PedidosTablero> GetTableroAsync(PedidosTableroFiltro filtro, CancellationToken ct = default)
        => EjecutarAsync("Tablero", async (cn, token) =>
        {
            var texto = (filtro.Texto ?? "").Trim();
            var cerrados = filtro.IncluirCerrados;
            var cabeceras = (await cn.QueryAsync<PedidoTablero>(new CommandDefinition($"""
                SELECT TOP ({PedidosTableroCalculo.MaxPedidos + 1})
                       c.ID AS Id, LTRIM(RTRIM(c.IDCOMPROBANTE)) AS IdComprobante,
                       LTRIM(RTRIM(ISNULL(c.CUENTA, ''))) AS Cuenta, LTRIM(RTRIM(ISNULL(c.NOMBRE, ''))) AS Cliente,
                       LTRIM(RTRIM(ISNULL(c.TELEFONO, ''))) AS Telefono, c.FECHA AS Fecha, c.FECHAENTREGA AS FechaEntrega,
                       CONVERT(decimal(18,2), ISNULL(c.IMPORTE, 0)) AS Importe,
                       LTRIM(RTRIM(ISNULL(CONVERT(nvarchar(max), c.OBSERVACIONES), N''))) AS Observaciones,
                       CONVERT(bit, ISNULL(c.FINALIZADA, 0)) AS Finalizada, CONVERT(bit, ISNULL(c.ANULADA, 0)) AS Anulada
                FROM dbo.V_MV_CPTE c
                WHERE c.TC = 'NP' AND ISNULL(c.IDCOMPLEMENTO, 0) = 0 AND ISNULL(c.BLOQUEADA, 0) = 0
                  AND (
                        (c.FINALIZADA = 1 AND ISNULL(c.ANULADA, 0) = 0 AND c.FECHAFINALIZACION >= @Hoy)
                     OR (    (@Cerrados = 1 OR (ISNULL(c.ANULADA, 0) = 0 AND ISNULL(c.FINALIZADA, 0) = 0))
                         AND (@Desde IS NULL OR COALESCE(c.FECHAENTREGA, c.FECHA) >= @Desde)
                         AND (@Hasta IS NULL OR COALESCE(c.FECHAENTREGA, c.FECHA) < DATEADD(day, 1, @Hasta)))
                      )
                  AND (@Texto = N'' OR c.NOMBRE LIKE N'%' + @Texto + N'%' OR LTRIM(RTRIM(c.IDCOMPROBANTE)) LIKE N'%' + @Texto + N'%'
                       OR LTRIM(RTRIM(ISNULL(c.CUENTA, ''))) = @Texto)
                ORDER BY COALESCE(c.FECHAENTREGA, c.FECHA), c.ID;
                """, new { Cerrados = cerrados, Hoy = DateTime.Today, Desde = filtro.Desde?.Date, Hasta = filtro.Hasta?.Date, Texto = texto }, commandTimeout: 60, cancellationToken: token))).AsList();

            var recortado = cabeceras.Count > PedidosTableroCalculo.MaxPedidos;
            if (recortado) cabeceras.RemoveAt(cabeceras.Count - 1);
            if (cabeceras.Count == 0) return new PedidosTablero { PuedePlanificar = await TieneAccesoAsync(cn, ProduccionPlanService.MenuKey, token) };

            var ids = cabeceras.Select(x => x.Id).ToArray();
            // Se cruza por el ID del pedido y columna contra columna (sin funciones), para que SQL Server use índices.
            var lineas = (await cn.QueryAsync<(int IdCpte, string Articulo, string Descripcion, decimal Cantidad, string Unidad)>(new CommandDefinition("""
                SELECT c.ID, LTRIM(RTRIM(ISNULL(i.IDARTICULO, ''))), LTRIM(RTRIM(ISNULL(i.DESCRIPCION, ''))),
                       CONVERT(decimal(18,4), ISNULL(i.CANTIDAD, 0)), LTRIM(RTRIM(ISNULL(a.IDUNIDAD, '')))
                FROM dbo.V_MV_CPTE c
                INNER JOIN dbo.V_MV_CPTEINSUMOS i ON i.TC = c.TC AND i.IDCOMPROBANTE = c.IDCOMPROBANTE
                LEFT JOIN dbo.V_MA_ARTICULOS a ON a.IDARTICULO = i.IDARTICULO
                WHERE c.ID IN @Ids AND ISNULL(i.IDCOMPLEMENTO, 0) = 0
                ORDER BY c.ID, ISNULL(i.SECUENCIA, 0), i.ID;
                """, new { Ids = ids }, commandTimeout: 60, cancellationToken: token)))
                .ToLookup(x => x.IdCpte);

            var estados = await EstadosGuardadosAsync(cn, ids, token);
            var anticipos = new Dictionary<int, decimal>();
            try
            {
                anticipos = await NotaPedidoAnticipo.TotalesAsync(cn, cabeceras.Where(x => !x.Anulada && !x.Finalizada).Select(x => x.Id).ToArray(), token);
            }
            catch (SqlException ex)
            {
                // Sin las señas el tablero sigue sirviendo: no se corta, pero queda registrado.
                await events.LogErrorAsync(Modulo, "Anticipos", ex, "No se pudieron leer las señas del tablero de pedidos.", ct: token);
            }

            var sectores = await ProduccionSectorService.PorArticuloAsync(cn, lineas.SelectMany(g => g).Select(x => x.Articulo).Where(x => x.Length > 0).Distinct().ToArray(), token);
            var produccion = await ProduccionVinculos.ResumenAsync(cn, ids, token);
            var ahora = DateTime.Now;
            foreach (var p in cabeceras)
            {
                p.Lineas = lineas[p.Id].Select(x => new PedidoLineaTablero { Articulo = x.Articulo, Descripcion = x.Descripcion, Cantidad = x.Cantidad, Unidad = x.Unidad, Sectores = sectores.GetValueOrDefault(x.Articulo) ?? [] }).ToList();
                p.EstadoGuardado = estados.TryGetValue(p.Id, out var e) ? e : PedidoEstado.Nuevo;
                p.Estado = PedidosTableroCalculo.EstadoVisible(p.Anulada, p.Finalizada, p.EstadoGuardado, p.FechaEntrega, ahora);
                p.Anticipo = anticipos.GetValueOrDefault(p.Id);
                if (produccion.TryGetValue(p.Id, out var v)) { p.Ordenes = v.Ordenes; p.Avance = v.Avance; }
            }
            return new PedidosTablero
            {
                Pedidos = cabeceras, Recortado = recortado,
                PuedePlanificar = await TieneAccesoAsync(cn, ProduccionPlanService.MenuKey, token),
                Sectores = await ProduccionSectorService.LeerSectoresAsync(cn, null, token)
            };
        }, ct);

    public Task<IReadOnlyList<PedidoEstadoHistorial>> GetHistorialAsync(int idCpte, CancellationToken ct = default)
        => EjecutarAsync<IReadOnlyList<PedidoEstadoHistorial>>("Historial", async (cn, token) =>
        {
            if (!await ExisteTablaAsync(cn, token)) return [];
            return (await cn.QueryAsync<PedidoEstadoHistorial>(new CommandDefinition("""
                SELECT FechaHora, Usuario, CONVERT(int, Estado) AS Estado, ISNULL(Nota, N'') AS Nota
                FROM dbo.PROD_PEDIDO_ESTADO WHERE IdCpte = @Id ORDER BY FechaHora DESC, IdEstado DESC;
                """, new { Id = idCpte }, commandTimeout: 30, cancellationToken: token))).AsList();
        }, ct);

    public Task<string?> CambiarEstadoAsync(int idCpte, PedidoEstado estado, string? nota, CancellationToken ct = default)
        => EjecutarAsync<string?>("CambiarEstado", async (cn, token) =>
        {
            if (!PedidosTableroCalculo.EsEstadoManual(estado))
                throw new CargaComprobantesReglaException("Ese estado no se puede fijar a mano: Entregado y Anulado salen del comprobante y Atrasado se calcula.");
            if (!await ExisteTablaAsync(cn, token))
                throw new CargaComprobantesReglaException("La base activa no tiene el historial de estados de pedidos. Aplicá el update 2026-12-11-004.");

            var p = await cn.QuerySingleOrDefaultAsync<(string IdComprobante, bool Anulada, bool Finalizada, string Cliente, string Telefono, DateTime? FechaEntrega)>(new CommandDefinition("""
                SELECT LTRIM(RTRIM(IDCOMPROBANTE)), CONVERT(bit, ISNULL(ANULADA, 0)), CONVERT(bit, ISNULL(FINALIZADA, 0)),
                       LTRIM(RTRIM(ISNULL(NOMBRE, ''))), LTRIM(RTRIM(ISNULL(TELEFONO, ''))), FECHAENTREGA
                FROM dbo.V_MV_CPTE WHERE ID = @Id AND LTRIM(RTRIM(TC)) = 'NP';
                """, new { Id = idCpte }, cancellationToken: token));
            if (string.IsNullOrEmpty(p.IdComprobante)) throw new CargaComprobantesReglaException("No se encontró el pedido.");
            if (p.Anulada) throw new CargaComprobantesReglaException("El pedido está anulado.");
            if (p.Finalizada) throw new CargaComprobantesReglaException("El pedido ya fue entregado o cerrado.");

            var actual = (await EstadosGuardadosAsync(cn, [idCpte], token)).GetValueOrDefault(idCpte, PedidoEstado.Nuevo);
            if (actual == estado) return null;
            var usuario = appUserSession.GetCurrentUserName().Trim();
            await cn.ExecuteAsync(new CommandDefinition("""
                INSERT INTO dbo.PROD_PEDIDO_ESTADO (IdCpte, IdComprobante, Estado, FechaHora, Usuario, Nota)
                VALUES (@IdCpte, @IdComprobante, @Estado, GETDATE(), @Usuario, NULLIF(@Nota, N''));
                """, new { IdCpte = idCpte, p.IdComprobante, Estado = (byte)estado, Usuario = usuario, Nota = (nota ?? "").Trim() }, cancellationToken: token));
            await events.LogAuditAsync(Modulo, "CambiarEstado", "PROD_PEDIDO_ESTADO", p.IdComprobante,
                $"Pedido {p.IdComprobante}: {PedidosTableroCalculo.Texto(actual)} → {PedidosTableroCalculo.Texto(estado)}.",
                new { IdCpte = idCpte, Anterior = actual.ToString(), Nuevo = estado.ToString(), Usuario = usuario }, token);
            return estado == PedidoEstado.Listo ? await aviso.AvisarAsync(cn, p.IdComprobante, p.Cliente, p.Telefono, p.FechaEntrega, token) : null;
        }, ct);

    private static async Task<bool> ExisteTablaAsync(SqlConnection cn, CancellationToken ct)
        => await cn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT CASE WHEN OBJECT_ID(N'dbo.PROD_PEDIDO_ESTADO', N'U') IS NULL THEN 0 ELSE 1 END;", cancellationToken: ct)) == 1;

    /// <summary>Último estado guardado de cada pedido. Si la tabla todavía no existe, ninguno tiene historial.</summary>
    private static async Task<Dictionary<int, PedidoEstado>> EstadosGuardadosAsync(SqlConnection cn, int[] ids, CancellationToken ct)
    {
        if (ids.Length == 0 || !await ExisteTablaAsync(cn, ct)) return [];
        var filas = await cn.QueryAsync<(int IdCpte, int Estado)>(new CommandDefinition("""
            SELECT IdCpte, CONVERT(int, Estado) FROM (
                SELECT IdCpte, Estado, ROW_NUMBER() OVER (PARTITION BY IdCpte ORDER BY FechaHora DESC, IdEstado DESC) AS rn
                FROM dbo.PROD_PEDIDO_ESTADO WHERE IdCpte IN @Ids) x WHERE rn = 1;
            """, new { Ids = ids }, commandTimeout: 30, cancellationToken: ct));
        return filas.ToDictionary(x => x.IdCpte, x => Enum.IsDefined(typeof(PedidoEstado), x.Estado) ? (PedidoEstado)x.Estado : PedidoEstado.Nuevo);
    }

    /// <summary>Tiene la tarea, o es un usuario sin ninguna restricción cargada (ve todo).</summary>
    private Task<bool> TieneAccesoAsync(SqlConnection cn, string clave, CancellationToken ct)
        => TieneAccesoMenuAsync(permissions, appUserSession, cn, clave, ct);

    /// <summary>Lo usan también las pantallas de producción por sector, para no repetir la regla.</summary>
    internal static async Task<bool> TieneAccesoMenuAsync(IPermissionService permissions, IAppUserSessionService appUserSession, SqlConnection cn, string clave, CancellationToken ct)
    {
        if (await permissions.HasAccessAsync(clave, ct)) return true;
        var user = appUserSession.GetCurrentUserName().Trim();
        var system = appUserSession.CurrentUser?.SystemCode ?? string.Empty;
        return await cn.ExecuteScalarAsync<int>(new CommandDefinition("""
            SELECT CASE WHEN EXISTS(SELECT 1 FROM dbo.TA_TAREAS
                WHERE UPPER(LTRIM(RTRIM(USUARIO)))=UPPER(@Usuario) AND UPPER(LTRIM(RTRIM(SISTEMA)))=UPPER(@Sistema) AND ISNULL(TAREA,'')<>'')
                OR EXISTS(SELECT 1 FROM dbo.ALFACORE_TAREAS_WEB
                WHERE UPPER(LTRIM(RTRIM(USUARIO)))=UPPER(@Usuario) AND UPPER(LTRIM(RTRIM(SISTEMA)))=UPPER(@Sistema) AND ISNULL(Clave,'')<>'')
                THEN 1 ELSE 0 END;
            """, new { Usuario = user, Sistema = system }, commandTimeout: 5, cancellationToken: ct)) == 0;
    }

    private async Task<T> EjecutarAsync<T>(string accion, Func<SqlConnection, CancellationToken, Task<T>> operacion, CancellationToken ct)
    {
        if (!TenantDataAccessGuard.TryGetAuthorizedSession(sessionService, appUserSession, out _))
            throw new CargaComprobantesReglaException("Ingresá con un usuario autorizado en la base activa.");
        try
        {
            await using var cn = new SqlConnection(sessionService.GetConnectionString());
            await cn.OpenAsync(ct);
            if (!await TieneAccesoAsync(cn, MenuKey, ct))
                throw new CargaComprobantesReglaException("Tu usuario no tiene acceso a la preparación de pedidos.");
            return await operacion(cn, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (CargaComprobantesReglaException) { throw; }
        catch (AppUserFacingException) { throw; }
        catch (Exception ex)
        {
            const string mensaje = "No se pudo cargar el tablero de pedidos. Volvé a intentar.";
            var code = await events.LogErrorAsync(Modulo, accion, ex, mensaje, ct: ct);
            throw new AppUserFacingException(mensaje, code, ex);
        }
    }
}
