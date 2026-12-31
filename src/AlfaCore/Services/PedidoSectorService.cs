using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public interface IPedidoSectorService
{
    /// <summary>Pedidos abiertos que se entregan ese día, con lo que cada sector tiene que preparar y su cierre.</summary>
    Task<IReadOnlyList<PedidoSectorPedido>> ListarAsync(DateTime fecha, CancellationToken ct = default);
    /// <summary>Busca por número de pedido (completo o últimos dígitos) o por el texto del QR de una comanda.</summary>
    Task<PedidoSectorBusqueda> BuscarAsync(string texto, CancellationToken ct = default);
    /// <summary>Marca un sector como terminado. Devuelve un aviso para mostrar (por ejemplo el resultado del WhatsApp de «pedido listo») o null.</summary>
    Task<string?> CerrarAsync(string idComprobante, string sector, int bultos, string ubicacion, string operario, CancellationToken ct = default);
    /// <summary>Quien arma el pedido confirma que ya tiene en la mano los bultos de ese sector (F9).</summary>
    Task ReunirAsync(string idComprobante, string sector, CancellationToken ct = default);
    /// <summary>Deshace el cierre de un sector mientras sus bultos no se hayan reunido.</summary>
    Task ReabrirAsync(string idComprobante, string sector, CancellationToken ct = default);
    /// <summary>Nombre de la empresa para encabezar las comandas.</summary>
    Task<string> GetEmpresaAsync(CancellationToken ct = default);
    /// <summary>Pedidos internos del día: lo que cada sector le prepara a otro, agrupado por ruta (origen → destino).</summary>
    Task<IReadOnlyList<PedidoInternoRuta>> ListarInternosAsync(DateTime fecha, CancellationToken ct = default);
    /// <summary>Marca como enviado (lo hace el sector que lo prepara) o recibido (lo hace el que lo necesita). Devuelve cuántos cambiaron.</summary>
    Task<int> AvanzarInternosAsync(IReadOnlyList<PedidoInternoClave> claves, PedidoInternoAccion accion, CancellationToken ct = default);
}

/// <summary>
/// Comandas por sector y cierre con bultos. Reutiliza el tablero de pedidos (líneas, sectores y estado) y guarda solo el
/// cierre de cada sector en PROD_PEDIDO_SECTOR. Cuando todos los sectores terminan, el pedido pasa a Listo.
/// </summary>
public sealed class PedidoSectorService(
    ISessionService sessionService, IAppUserSessionService appUserSession, IPermissionService permissions,
    IAppEventService events, IPedidosTableroService tablero) : IPedidoSectorService
{
    public const string MenuKey = "D60-PEDSECTOR";
    public const string ClaveHoraCorte = "PROD_HORA_CORTE_TURNO";
    public const string ClaveInternosBloquean = "PROD_INTERNOS_BLOQUEAN_CIERRE";
    private const string Modulo = "PedidoSector";

    public Task<IReadOnlyList<PedidoSectorPedido>> ListarAsync(DateTime fecha, CancellationToken ct = default)
        => EjecutarAsync<IReadOnlyList<PedidoSectorPedido>>("Listar", async (cn, token) =>
        {
            var t = await tablero.GetTableroAsync(new PedidosTableroFiltro { Desde = fecha.Date, Hasta = fecha.Date }, token);
            var pedidos = t.Pedidos.Where(x => !x.Anulada && !x.Finalizada && x.FechaEntrega?.Date == fecha.Date).ToList();
            return await ArmarAsync(cn, pedidos, t.Sectores, token);
        }, ct);

    public Task<PedidoSectorBusqueda> BuscarAsync(string texto, CancellationToken ct = default)
        => EjecutarAsync("Buscar", async (cn, token) =>
        {
            var (comprobante, sector) = PedidoSectorCalculo.LeerEntrada(texto);
            if (comprobante.Length == 0) return new PedidoSectorBusqueda(null, "", "Escribí el número del pedido o escaneá el QR de la comanda.");
            var p = await CargarAsync(cn, comprobante, token);
            if (p.Pedido is null) return new PedidoSectorBusqueda(null, "", p.Aviso);
            if (sector.Length > 0 && p.Pedido.Partes.All(x => !string.Equals(x.Sector, sector, StringComparison.CurrentCultureIgnoreCase)))
                return new PedidoSectorBusqueda(p.Pedido, "", $"Ese pedido no tiene nada para preparar en {sector}.");
            return new PedidoSectorBusqueda(p.Pedido, sector, "");
        }, ct);

    public Task<string?> CerrarAsync(string idComprobante, string sector, int bultos, string ubicacion, string operario, CancellationToken ct = default)
        => EjecutarAsync<string?>("Cerrar", async (cn, token) =>
        {
            var error = PedidoSectorCalculo.ValidarCierre(bultos, ubicacion, operario);
            if (error is not null) throw new CargaComprobantesReglaException(error);
            var (pedido, parte) = await PedidoYParteAsync(cn, idComprobante, sector, token);
            if (parte.Reunido) throw new CargaComprobantesReglaException($"Los bultos de {parte.Sector} ya fueron reunidos.");
            if (await InternosBloqueanAsync(cn, token) && PedidoInternoCalculo.FaltaRecibir(pedido.Entrantes(parte.Sector)) is { } falta)
                throw new CargaComprobantesReglaException(falta);
            var usuario = appUserSession.GetCurrentUserName().Trim();
            await cn.ExecuteAsync(new CommandDefinition("""
                UPDATE dbo.PROD_PEDIDO_SECTOR SET Bultos = @Bultos, Ubicacion = @Ubicacion, Operario = @Operario, FechaHora = GETDATE(), Usuario = @Usuario
                WHERE IdCpte = @IdCpte AND Sector = @Sector;
                IF @@ROWCOUNT = 0 INSERT INTO dbo.PROD_PEDIDO_SECTOR (IdCpte, IdComprobante, Sector, Bultos, Ubicacion, Operario, FechaHora, Usuario)
                    VALUES (@IdCpte, @IdComprobante, @Sector, @Bultos, @Ubicacion, @Operario, GETDATE(), @Usuario);
                """, new { IdCpte = pedido.Id, pedido.IdComprobante, Sector = parte.Sector, Bultos = bultos, Ubicacion = ubicacion.Trim(), Operario = operario.Trim(), Usuario = usuario },
                commandTimeout: 30, cancellationToken: token));
            await events.LogAuditAsync(Modulo, "Cerrar", "PROD_PEDIDO_SECTOR", pedido.IdComprobante,
                $"Pedido {pedido.IdComprobante}: {parte.Sector} terminó con {bultos} bulto(s) en {ubicacion.Trim()}.",
                new { pedido.Id, Sector = parte.Sector, Bultos = bultos, Ubicacion = ubicacion.Trim(), Operario = operario.Trim(), Usuario = usuario }, token);

            // Si todos los sectores terminaron el pedido queda Listo; si recién empieza a cerrarse, pasa a En producción.
            var todos = pedido.Partes.All(x => x.Terminado || string.Equals(x.Sector, parte.Sector, StringComparison.CurrentCultureIgnoreCase));
            if (todos && pedido.EstadoGuardado != PedidoEstado.Listo)
                return await tablero.CambiarEstadoAsync(pedido.Id, PedidoEstado.Listo, "Todos los sectores terminaron.", token);
            if (!todos && pedido.EstadoGuardado is PedidoEstado.Nuevo or PedidoEstado.Planificado)
                await tablero.CambiarEstadoAsync(pedido.Id, PedidoEstado.EnProduccion, $"Terminó {parte.Sector}.", token);
            return null;
        }, ct);

    public Task ReunirAsync(string idComprobante, string sector, CancellationToken ct = default)
        => EjecutarAsync("Reunir", async (cn, token) =>
        {
            var (pedido, parte) = await PedidoYParteAsync(cn, idComprobante, sector, token);
            if (!parte.Terminado) throw new CargaComprobantesReglaException($"{parte.Sector} todavía no cerró su parte del pedido.");
            if (parte.Reunido) return true;
            await cn.ExecuteAsync(new CommandDefinition("""
                UPDATE dbo.PROD_PEDIDO_SECTOR SET Reunido = 1, FechaReunion = GETDATE() WHERE IdCpte = @IdCpte AND Sector = @Sector;
                """, new { IdCpte = pedido.Id, Sector = parte.Sector }, commandTimeout: 30, cancellationToken: token));
            await events.LogAuditAsync(Modulo, "Reunir", "PROD_PEDIDO_SECTOR", pedido.IdComprobante,
                $"Pedido {pedido.IdComprobante}: bultos de {parte.Sector} reunidos.", new { pedido.Id, Sector = parte.Sector, Usuario = appUserSession.GetCurrentUserName().Trim() }, token);
            return true;
        }, ct);

    public Task ReabrirAsync(string idComprobante, string sector, CancellationToken ct = default)
        => EjecutarAsync("Reabrir", async (cn, token) =>
        {
            var (pedido, parte) = await PedidoYParteAsync(cn, idComprobante, sector, token);
            if (!parte.Terminado) return true;
            if (parte.Reunido) throw new CargaComprobantesReglaException($"Los bultos de {parte.Sector} ya fueron reunidos: no se puede reabrir.");
            await cn.ExecuteAsync(new CommandDefinition("DELETE FROM dbo.PROD_PEDIDO_SECTOR WHERE IdCpte = @IdCpte AND Sector = @Sector;",
                new { IdCpte = pedido.Id, Sector = parte.Sector }, commandTimeout: 30, cancellationToken: token));
            await events.LogAuditAsync(Modulo, "Reabrir", "PROD_PEDIDO_SECTOR", pedido.IdComprobante,
                $"Pedido {pedido.IdComprobante}: se reabrió {parte.Sector}.", new { pedido.Id, Sector = parte.Sector, Usuario = appUserSession.GetCurrentUserName().Trim() }, token);
            if (pedido.EstadoGuardado == PedidoEstado.Listo)
                await tablero.CambiarEstadoAsync(pedido.Id, PedidoEstado.EnProduccion, $"Se reabrió {parte.Sector}.", token);
            return true;
        }, ct);

    public Task<string> GetEmpresaAsync(CancellationToken ct = default)
        => EjecutarAsync("Empresa", async (cn, token) =>
            await cn.ExecuteScalarAsync<string>(new CommandDefinition("""
                SELECT TOP (1) LTRIM(RTRIM(CASE WHEN ISNULL(LTRIM(RTRIM(VALOR)), '') <> '' THEN VALOR ELSE CONVERT(nvarchar(max), ValorAux) END))
                FROM dbo.TA_CONFIGURACION
                WHERE UPPER(LTRIM(RTRIM(CLAVE))) IN (N'NOMBREEMPRESA', N'NOMBRE', N'RAZONSOCIAL', N'RAZON_SOCIAL')
                  AND (ISNULL(LTRIM(RTRIM(VALOR)), '') <> '' OR ISNULL(CONVERT(nvarchar(max), ValorAux), '') <> '')
                ORDER BY CASE UPPER(LTRIM(RTRIM(CLAVE))) WHEN N'NOMBREEMPRESA' THEN 0 WHEN N'NOMBRE' THEN 1 ELSE 2 END;
                """, cancellationToken: token)) ?? "", ct);

    public Task<IReadOnlyList<PedidoInternoRuta>> ListarInternosAsync(DateTime fecha, CancellationToken ct = default)
        => EjecutarAsync<IReadOnlyList<PedidoInternoRuta>>("Internos", async (cn, token) =>
        {
            var t = await tablero.GetTableroAsync(new PedidosTableroFiltro { Desde = fecha.Date, Hasta = fecha.Date }, token);
            var pedidos = await ArmarAsync(cn, t.Pedidos.Where(x => !x.Anulada && !x.Finalizada && x.FechaEntrega?.Date == fecha.Date).ToList(), t.Sectores, token);
            return PedidoInternoCalculo.Rutas(pedidos.SelectMany(p => p.Internos), t.Sectores);
        }, ct);

    public Task<int> AvanzarInternosAsync(IReadOnlyList<PedidoInternoClave> claves, PedidoInternoAccion accion, CancellationToken ct = default)
        => EjecutarAsync("AvanzarInternos", async (cn, token) =>
        {
            var usuario = appUserSession.GetCurrentUserName().Trim();
            var cambiados = 0;
            foreach (var grupo in claves.GroupBy(x => x.IdComprobante, StringComparer.OrdinalIgnoreCase))
            {
                var (pedido, aviso) = await CargarAsync(cn, grupo.Key, token);
                if (pedido is null) throw new CargaComprobantesReglaException(aviso);
                foreach (var clave in grupo)
                {
                    var linea = pedido.Internos.FirstOrDefault(x => string.Equals(x.Origen, clave.Origen, StringComparison.CurrentCultureIgnoreCase)
                        && string.Equals(x.Destino, clave.Destino, StringComparison.CurrentCultureIgnoreCase) && string.Equals(x.Articulo, clave.Articulo, StringComparison.OrdinalIgnoreCase))
                        ?? throw new CargaComprobantesReglaException($"El pedido {pedido.IdComprobante} no necesita ese pedido interno.");
                    if (accion == PedidoInternoAccion.Enviar)
                    {
                        if (linea.Estado != PedidoInternoEstado.Pendiente) continue;
                        await cn.ExecuteAsync(new CommandDefinition("""
                            UPDATE dbo.PROD_PEDIDO_INTERNO SET Cantidad = @Cantidad, Estado = 1, FechaEnvio = GETDATE(), UsuarioEnvio = @Usuario
                            WHERE IdCpte = @IdCpte AND Origen = @Origen AND Destino = @Destino AND Articulo = @Articulo;
                            IF @@ROWCOUNT = 0 INSERT INTO dbo.PROD_PEDIDO_INTERNO (IdCpte, Origen, Destino, Articulo, IdComprobante, Cantidad, Estado, FechaEnvio, UsuarioEnvio)
                                VALUES (@IdCpte, @Origen, @Destino, @Articulo, @IdComprobante, @Cantidad, 1, GETDATE(), @Usuario);
                            """, new { linea.IdCpte, linea.Origen, linea.Destino, linea.Articulo, linea.IdComprobante, linea.Cantidad, Usuario = usuario }, commandTimeout: 30, cancellationToken: token));
                    }
                    else
                    {
                        if (linea.Estado == PedidoInternoEstado.Recibido) continue;
                        if (linea.Estado == PedidoInternoEstado.Pendiente)
                            throw new CargaComprobantesReglaException($"{linea.Descripcion} del pedido {linea.IdComprobante} todavía no fue enviado por {linea.Origen}.");
                        await cn.ExecuteAsync(new CommandDefinition("""
                            UPDATE dbo.PROD_PEDIDO_INTERNO SET Estado = 2, FechaRecepcion = GETDATE(), UsuarioRecepcion = @Usuario
                            WHERE IdCpte = @IdCpte AND Origen = @Origen AND Destino = @Destino AND Articulo = @Articulo;
                            """, new { linea.IdCpte, linea.Origen, linea.Destino, linea.Articulo, Usuario = usuario }, commandTimeout: 30, cancellationToken: token));
                    }
                    cambiados++;
                    await events.LogAuditAsync(Modulo, accion == PedidoInternoAccion.Enviar ? "EnviarInterno" : "RecibirInterno", "PROD_PEDIDO_INTERNO", pedido.IdComprobante,
                        $"Pedido {pedido.IdComprobante}: {linea.Cantidad:0.##} {linea.Descripcion} de {linea.Origen} a {linea.Destino} ({(accion == PedidoInternoAccion.Enviar ? "enviado" : "recibido")}).",
                        new { linea.IdCpte, linea.Origen, linea.Destino, linea.Articulo, Usuario = usuario }, token);
                }
            }
            return cambiados;
        }, ct);

    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>Un pedido por número exacto o por últimos dígitos; si hay varios que coinciden pide más dígitos.</summary>
    private async Task<(PedidoSectorPedido? Pedido, string Aviso)> CargarAsync(SqlConnection cn, string comprobante, CancellationToken ct)
    {
        var t = await tablero.GetTableroAsync(new PedidosTableroFiltro { Texto = comprobante }, ct);
        var abiertos = t.Pedidos.Where(x => !x.Anulada && !x.Finalizada).ToList();
        var exactos = abiertos.Where(x => string.Equals(x.IdComprobante, comprobante, StringComparison.OrdinalIgnoreCase)).ToList();
        var candidatos = exactos.Count > 0 ? exactos : abiertos;
        if (candidatos.Count == 0) return (null, "No se encontró un pedido abierto con ese número.");
        if (candidatos.Count > 1) return (null, $"Hay {candidatos.Count} pedidos que coinciden. Escribí más dígitos del número.");
        var armados = await ArmarAsync(cn, candidatos, t.Sectores, ct);
        return (armados[0], "");
    }

    private async Task<(PedidoSectorPedido Pedido, PedidoSectorParte Parte)> PedidoYParteAsync(SqlConnection cn, string idComprobante, string sector, CancellationToken ct)
    {
        var (pedido, aviso) = await CargarAsync(cn, idComprobante, ct);
        if (pedido is null) throw new CargaComprobantesReglaException(aviso);
        if (!string.Equals(pedido.IdComprobante, idComprobante.Trim(), StringComparison.OrdinalIgnoreCase))
            throw new CargaComprobantesReglaException("Usá el número completo del pedido.");
        var parte = pedido.Partes.FirstOrDefault(x => string.Equals(x.Sector, sector.Trim(), StringComparison.CurrentCultureIgnoreCase))
            ?? throw new CargaComprobantesReglaException($"Ese pedido no tiene nada para preparar en {sector}.");
        if (PedidoSectorCalculo.EsSectorSinAsignar(parte.Sector))
            throw new CargaComprobantesReglaException("Hay artículos sin sector asignado. Configurá el sector de producción del artículo antes de cerrar la comanda.");
        return (pedido, parte);
    }

    private async Task<IReadOnlyList<PedidoSectorPedido>> ArmarAsync(SqlConnection cn, List<PedidoTablero> pedidos, IReadOnlyList<string> sectores, CancellationToken ct)
    {
        if (pedidos.Count == 0) return [];
        var cierres = await LeerCierresAsync(cn, pedidos.Select(x => x.Id).ToArray(), ct);
        var corte = await HoraCorteAsync(cn, ct);
        var internos = await InternosAsync(cn, pedidos, ct);
        var lista = new List<PedidoSectorPedido>();
        foreach (var p in pedidos)
        {
            var partes = PedidoSectorCalculo.Partes(p.Lineas, sectores);
            foreach (var parte in partes) parte.Cierre = cierres.GetValueOrDefault((p.Id, parte.Sector.ToUpperInvariant()));
            lista.Add(new PedidoSectorPedido
            {
                Id = p.Id, IdComprobante = p.IdComprobante, Cliente = p.Cliente, Telefono = p.Telefono, FechaEntrega = p.FechaEntrega,
                Turno = PedidoSectorCalculo.Turno(p.FechaEntrega, corte), Estado = p.Estado, EstadoGuardado = p.EstadoGuardado,
                Cerrado = p.Anulada || p.Finalizada, Observaciones = p.Observaciones, Partes = partes,
                Internos = internos.Where(x => x.IdCpte == p.Id).Select(x => { x.Turno = PedidoSectorCalculo.Turno(p.FechaEntrega, corte); return x; }).ToList()
            });
        }
        return PedidoSectorCalculo.OrdenarPedidos(lista).ToList();
    }

    private static async Task<Dictionary<(int, string), PedidoSectorCierre>> LeerCierresAsync(SqlConnection cn, int[] ids, CancellationToken ct)
    {
        if (await cn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT CASE WHEN OBJECT_ID(N'dbo.PROD_PEDIDO_SECTOR', N'U') IS NULL THEN 0 ELSE 1 END;", cancellationToken: ct)) != 1)
            throw new CargaComprobantesReglaException("La base activa no tiene el cierre por sector. Aplicá el update 2026-12-17-100.");
        var filas = await cn.QueryAsync<(int IdCpte, string Sector, int Bultos, string Ubicacion, string Operario, DateTime FechaHora, bool Reunido, DateTime? FechaReunion)>(new CommandDefinition("""
            SELECT IdCpte, LTRIM(RTRIM(Sector)), Bultos, ISNULL(Ubicacion, N''), ISNULL(Operario, N''), FechaHora, CONVERT(bit, ISNULL(Reunido, 0)), FechaReunion
            FROM dbo.PROD_PEDIDO_SECTOR WHERE IdCpte IN @Ids;
            """, new { Ids = ids }, commandTimeout: 30, cancellationToken: ct));
        return filas.ToDictionary(x => (x.IdCpte, x.Sector.ToUpperInvariant()),
            x => new PedidoSectorCierre { Bultos = x.Bultos, Ubicacion = x.Ubicacion, Operario = x.Operario, FechaHora = x.FechaHora, Reunido = x.Reunido, FechaReunion = x.FechaReunion });
    }

    /// <summary>Transferencias entre sectores de los pedidos (según sus fórmulas) con el estado guardado de cada una.</summary>
    private static async Task<List<PedidoInternoLinea>> InternosAsync(SqlConnection cn, List<PedidoTablero> pedidos, CancellationToken ct)
    {
        var lineas = pedidos.SelectMany(p => p.Lineas).Select(x => x.Articulo).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (lineas.Length == 0) return [];
        // Fórmulas nivel por nivel hasta que no aparezcan artículos nuevos.
        var renglones = new List<FormulaRenglon>();
        var leidos = new HashSet<string>(lineas, StringComparer.OrdinalIgnoreCase);
        var pendientes = lineas;
        for (var nivel = 0; pendientes.Length > 0 && nivel < PedidoInternoCalculo.MaxNiveles; nivel++)
        {
            var filas = await ProduccionPlanService.LeerFormulasAsync(cn, pendientes, ct);
            renglones.AddRange(filas);
            pendientes = filas.Select(x => x.Insumo).Where(leidos.Add).ToArray();
        }
        if (renglones.Count == 0) return [];

        var ids = leidos.Where(x => !x.StartsWith('*')).ToArray();
        var datos = new Dictionary<string, (string Descripcion, string Unidad, bool Produccion)>(StringComparer.OrdinalIgnoreCase);
        foreach (var lote in ids.Chunk(1000))
            foreach (var a in await cn.QueryAsync<(string Id, string Descripcion, string Unidad, bool Produccion)>(new CommandDefinition("""
                SELECT LTRIM(RTRIM(IDARTICULO)), LTRIM(RTRIM(ISNULL(DESCRIPCION, ''))), LTRIM(RTRIM(ISNULL(IDUNIDAD, ''))),
                       CONVERT(bit, CASE WHEN UPPER(LTRIM(RTRIM(ISNULL(PROCEDENCIA, '')))) = 'PRODUCCION' THEN 1 ELSE 0 END)
                FROM dbo.V_MA_ARTICULOS WHERE LTRIM(RTRIM(IDARTICULO)) IN @Ids;
                """, new { Ids = lote }, commandTimeout: 60, cancellationToken: ct)))
                datos[a.Id] = (a.Descripcion, a.Unidad, a.Produccion);
        var sectores = await ProduccionSectorService.PorArticuloAsync(cn, datos.Where(x => x.Value.Produccion).Select(x => x.Key).ToArray(), ct);
        var articulos = datos.ToDictionary(x => x.Key, x => new ArticuloProduccion(x.Value.Unidad, x.Value.Produccion, sectores.GetValueOrDefault(x.Key)?.FirstOrDefault() ?? ""), StringComparer.OrdinalIgnoreCase);
        var equivalencias = await ProduccionPlanService.LeerEquivalenciasAsync(cn, ids, ct);

        var estados = await LeerInternosGuardadosAsync(cn, pedidos.Select(x => x.Id).ToArray(), ct);
        var resultado = new List<PedidoInternoLinea>();
        foreach (var p in pedidos)
        {
            var necesidad = PedidoInternoCalculo.Calcular(p.Lineas.Where(x => x.Articulo.Length > 0).Select(x => (x.Articulo, x.Cantidad)), renglones, articulos, equivalencias);
            foreach (var t in necesidad)
            {
                var l = new PedidoInternoLinea
                {
                    IdCpte = p.Id, IdComprobante = p.IdComprobante, Cliente = p.Cliente, FechaEntrega = p.FechaEntrega, Origen = t.Origen, Destino = t.Destino,
                    Articulo = t.Articulo, Descripcion = datos.GetValueOrDefault(t.Articulo).Descripcion ?? t.Articulo, Unidad = articulos[t.Articulo].Unidad, Cantidad = t.Cantidad
                };
                if (estados.TryGetValue((p.Id, t.Origen.ToUpperInvariant(), t.Destino.ToUpperInvariant(), t.Articulo.ToUpperInvariant()), out var g))
                {
                    l.Estado = g.Estado; l.FechaEnvio = g.FechaEnvio; l.UsuarioEnvio = g.UsuarioEnvio; l.FechaRecepcion = g.FechaRecepcion; l.UsuarioRecepcion = g.UsuarioRecepcion;
                }
                resultado.Add(l);
            }
        }
        return resultado;
    }

    private static async Task<Dictionary<(int, string, string, string), (PedidoInternoEstado Estado, DateTime? FechaEnvio, string UsuarioEnvio, DateTime? FechaRecepcion, string UsuarioRecepcion)>> LeerInternosGuardadosAsync(SqlConnection cn, int[] ids, CancellationToken ct)
    {
        if (await cn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT CASE WHEN OBJECT_ID(N'dbo.PROD_PEDIDO_INTERNO', N'U') IS NULL THEN 0 ELSE 1 END;", cancellationToken: ct)) != 1)
            throw new CargaComprobantesReglaException("La base activa no tiene los pedidos internos. Aplicá el update 2026-12-17-101.");
        var filas = await cn.QueryAsync<(int IdCpte, string Origen, string Destino, string Articulo, int Estado, DateTime? FechaEnvio, string UsuarioEnvio, DateTime? FechaRecepcion, string UsuarioRecepcion)>(new CommandDefinition("""
            SELECT IdCpte, LTRIM(RTRIM(Origen)), LTRIM(RTRIM(Destino)), LTRIM(RTRIM(Articulo)), CONVERT(int, Estado), FechaEnvio, ISNULL(UsuarioEnvio, N''), FechaRecepcion, ISNULL(UsuarioRecepcion, N'')
            FROM dbo.PROD_PEDIDO_INTERNO WHERE IdCpte IN @Ids;
            """, new { Ids = ids }, commandTimeout: 30, cancellationToken: ct));
        return filas.ToDictionary(x => (x.IdCpte, x.Origen.ToUpperInvariant(), x.Destino.ToUpperInvariant(), x.Articulo.ToUpperInvariant()),
            x => ((PedidoInternoEstado)Math.Clamp(x.Estado, 0, 2), x.FechaEnvio, x.UsuarioEnvio, x.FechaRecepcion, x.UsuarioRecepcion));
    }

    private static async Task<bool> InternosBloqueanAsync(SqlConnection cn, CancellationToken ct)
    {
        var v = await cn.ExecuteScalarAsync<string>(new CommandDefinition(
            "SELECT TOP (1) LTRIM(RTRIM(VALOR)) FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = @Clave;", new { Clave = ClaveInternosBloquean }, cancellationToken: ct));
        return !string.Equals(v, "NO", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<int> HoraCorteAsync(SqlConnection cn, CancellationToken ct)
    {
        var v = await cn.ExecuteScalarAsync<string>(new CommandDefinition(
            "SELECT TOP (1) LTRIM(RTRIM(VALOR)) FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = @Clave;", new { Clave = ClaveHoraCorte }, cancellationToken: ct));
        return int.TryParse(v, out var h) && h is >= 1 and <= 23 ? h : PedidoSectorCalculo.HoraCorteTurnoPorDefecto;
    }

    private async Task<T> EjecutarAsync<T>(string accion, Func<SqlConnection, CancellationToken, Task<T>> operacion, CancellationToken ct)
    {
        if (!TenantDataAccessGuard.TryGetAuthorizedSession(sessionService, appUserSession, out _))
            throw new CargaComprobantesReglaException("Ingresá con un usuario autorizado en la base activa.");
        try
        {
            await using var cn = new SqlConnection(sessionService.GetConnectionString());
            await cn.OpenAsync(ct);
            if (!await PedidosTableroService.TieneAccesoMenuAsync(permissions, appUserSession, cn, MenuKey, ct))
                throw new CargaComprobantesReglaException("Tu usuario no tiene acceso a las comandas por sector.");
            return await operacion(cn, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (CargaComprobantesReglaException) { throw; }
        catch (AppUserFacingException) { throw; }
        catch (Exception ex)
        {
            const string mensaje = "No se pudo completar la operación de comandas por sector. Volvé a intentar.";
            var code = await events.LogErrorAsync(Modulo, accion, ex, mensaje, ct: ct);
            throw new AppUserFacingException(mensaje, code, ex);
        }
    }
}
