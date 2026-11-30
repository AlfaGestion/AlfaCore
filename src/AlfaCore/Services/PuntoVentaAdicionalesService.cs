using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public sealed class PuntoVentaAdicionalesService(
    IConfiguration configuration, ISessionService sessions, IAppEventService events)
{
    internal const string ClaveHabilitado = "POS-ADICIONALES-HABILITADO";

    public async Task<IReadOnlyList<PuntoVentaGrupoAdicional>> GetGruposAsync(string articulo, CancellationToken ct = default)
    {
        try
        {
            var cadena = sessions.GetConnectionString();
            await using var cn = new SqlConnection(string.IsNullOrWhiteSpace(cadena)
                ? configuration.GetConnectionString("AlfaGestion")
                : cadena);
            await cn.OpenAsync(ct);
            return await CargarGruposAsync(cn, null, articulo, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            const string mensaje = "No se pudieron consultar los adicionales del artículo.";
            await events.LogErrorAsync("PuntoVenta", "CargarAdicionales", ex, mensaje, null, AppEventSeverity.Error, ct);
            throw new InvalidOperationException(mensaje, ex);
        }
    }

    internal static async Task<bool> HabilitadoAsync(SqlConnection cn, SqlTransaction? tx, CancellationToken ct)
        => ConfiguracionSql.EsSi(await ConfiguracionSql.LeerAsync(cn, tx, [ClaveHabilitado], ct), ClaveHabilitado);

    internal static async Task<IReadOnlyList<PuntoVentaGrupoAdicional>> CargarGruposAsync(
        SqlConnection cn, SqlTransaction? tx, string articulo, CancellationToken ct, bool? habilitado = null)
    {
        if (!(habilitado ?? await HabilitadoAsync(cn, tx, ct)))
            return [];

        var filas = await cn.QueryAsync<FilaGrupo>(new CommandDefinition("""
            SELECT g.ID AS IdGrupo, g.NOMBRE AS Nombre, g.TIPO AS Tipo, g.MODO AS Modo,
                g.MINIMO AS Minimo, g.MAXIMO AS Maximo, i.ID AS IdItem,
                i.DESCRIPCION AS Descripcion, i.PRECIO_ADICIONAL AS Precio, i.PREDETERMINADO AS Predeterminado,
                i.IDARTICULO_VINCULADO AS IdArticuloVinculado, i.CANTIDAD_VINCULADA AS CantidadVinculada
            FROM dbo.POS_ARTICULO_OPC_GRUPO a
            INNER JOIN dbo.POS_OPC_GRUPO g ON g.ID = a.IDGRUPO AND g.ACTIVO = 1
            LEFT JOIN dbo.POS_OPC_ITEM i ON i.IDGRUPO = g.ID AND i.ACTIVO = 1
            WHERE LTRIM(RTRIM(a.IDARTICULO)) = @Articulo
            ORDER BY a.ORDEN, g.ID, i.ORDEN, i.ID;
            """, new { Articulo = articulo.Trim() }, tx, cancellationToken: ct));

        return filas.GroupBy(f => new { f.IdGrupo, f.Nombre, f.Tipo, f.Modo, f.Minimo, f.Maximo })
            .Select(g => new PuntoVentaGrupoAdicional(g.Key.IdGrupo, g.Key.Nombre, g.Key.Tipo == "UNICA",
                g.Key.Modo == "QUITAR", g.Key.Minimo, g.Key.Maximo,
                g.Where(i => i.IdItem.HasValue)
                    .Select(i => new PuntoVentaOpcionAdicional(i.IdItem!.Value, i.Descripcion, i.Precio,
                        i.Predeterminado, i.IdArticuloVinculado, i.CantidadVinculada)).ToArray()))
            .ToArray();
    }

    public static bool TryResolver(IReadOnlyList<PuntoVentaGrupoAdicional> grupos, IEnumerable<int> ids,
        out IReadOnlyList<PuntoVentaAdicionalAplicado> aplicados, out string error)
    {
        aplicados = [];
        var solicitados = new HashSet<int>();
        foreach (var id in ids)
        {
            if (!solicitados.Add(id))
            {
                error = "Hay opciones repetidas.";
                return false;
            }
        }

        var resultado = new List<PuntoVentaAdicionalAplicado>();
        foreach (var grupo in grupos)
        {
            var opciones = grupo.Opciones.Where(o => solicitados.Contains(o.Id)).ToArray();
            if (opciones.Length < grupo.Minimo || opciones.Length > grupo.Maximo)
            {
                error = grupo.Minimo == grupo.Maximo
                    ? $"Elegí exactamente {grupo.Minimo} para «{grupo.Nombre}»."
                    : $"Elegí entre {grupo.Minimo} y {grupo.Maximo} opciones para «{grupo.Nombre}».";
                return false;
            }

            foreach (var opcion in opciones)
            {
                resultado.Add(new PuntoVentaAdicionalAplicado
                {
                    IdItem = opcion.Id,
                    Grupo = grupo.Nombre,
                    Descripcion = opcion.Descripcion,
                    Accion = grupo.EsQuitar ? "QUITAR" : "AGREGAR",
                    PrecioAplicado = grupo.EsQuitar ? 0m : opcion.Precio,
                    IdArticuloVinculado = opcion.IdArticuloVinculado,
                    CantidadVinculada = opcion.CantidadVinculada,
                    Orden = resultado.Count
                });
            }
        }

        if (resultado.Count != solicitados.Count)
        {
            error = "Hay opciones que ya no están disponibles para este artículo.";
            return false;
        }
        aplicados = resultado;
        error = string.Empty;
        return true;
    }

    internal static async Task<ILookup<int, PuntoVentaAdicionalAplicado>> CargarAplicadosAsync(
        SqlConnection cn, SqlTransaction? tx, IEnumerable<int> ids, CancellationToken ct)
    {
        var lineas = ids.Distinct().ToArray();
        var filas = new List<PuntoVentaAdicionalAplicado>();
        if (lineas.Length == 0 || !await HayTablaDetalleAsync(cn, tx, ct))
            return filas.ToLookup(a => a.IdLinea);

        foreach (var lote in lineas.Chunk(1000))
        {
            filas.AddRange(await cn.QueryAsync<PuntoVentaAdicionalAplicado>(new CommandDefinition("""
                SELECT IDLINEA AS IdLinea, IDITEM AS IdItem, GRUPO AS Grupo, DESCRIPCION AS Descripcion,
                    ACCION AS Accion, PRECIO_APLICADO AS PrecioAplicado, IDARTICULO_VINCULADO AS IdArticuloVinculado,
                    CANTIDAD_VINCULADA AS CantidadVinculada, ORDEN AS Orden
                FROM dbo.POS_PEDIDO_DET_OPC
                WHERE IDLINEA IN @Ids
                ORDER BY IDLINEA, ORDEN, IDITEM;
                """, new { Ids = lote }, tx, cancellationToken: ct)));
        }
        return filas.ToLookup(a => a.IdLinea);
    }

    internal static Task<bool> HayTablaDetalleAsync(SqlConnection cn, SqlTransaction? tx, CancellationToken ct)
        => cn.ExecuteScalarAsync<bool>(new CommandDefinition("""
            SELECT CONVERT(bit, CASE WHEN OBJECT_ID(N'dbo.POS_PEDIDO_DET_OPC', N'U') IS NULL THEN 0 ELSE 1 END);
            """, transaction: tx, cancellationToken: ct));

    internal static Task GuardarAplicadosAsync(SqlConnection cn, SqlTransaction tx, int idLinea,
        IReadOnlyList<PuntoVentaAdicionalAplicado> adicionales, CancellationToken ct)
        => cn.ExecuteAsync(new CommandDefinition("""
            INSERT dbo.POS_PEDIDO_DET_OPC (IDLINEA, IDITEM, GRUPO, DESCRIPCION, ACCION, PRECIO_APLICADO,
                IDARTICULO_VINCULADO, CANTIDAD_VINCULADA, ORDEN)
            VALUES (@IdLinea, @IdItem, @Grupo, @Descripcion, @Accion, @PrecioAplicado,
                @IdArticuloVinculado, @CantidadVinculada, @Orden);
            """, adicionales.Select(a => new
            {
                IdLinea = idLinea, a.IdItem, a.Grupo, a.Descripcion, a.Accion, a.PrecioAplicado,
                a.IdArticuloVinculado, a.CantidadVinculada, a.Orden
            }), tx, cancellationToken: ct));

    public static string ClaveCombinacion(IReadOnlyList<PuntoVentaAdicionalAplicado> adicionales)
        => adicionales.Count == 0 ? string.Empty : System.Text.Json.JsonSerializer.Serialize(adicionales.OrderBy(a => a.IdItem).Select(a => new
        {
            a.IdItem, a.Grupo, a.Descripcion, a.Accion, a.PrecioAplicado, a.IdArticuloVinculado, a.CantidadVinculada
        }));

    private sealed class FilaGrupo
    {
        public int IdGrupo { get; set; }
        public string Nombre { get; set; } = string.Empty;
        public string Tipo { get; set; } = string.Empty;
        public string Modo { get; set; } = string.Empty;
        public short Minimo { get; set; }
        public short Maximo { get; set; }
        public int? IdItem { get; set; }
        public string Descripcion { get; set; } = string.Empty;
        public decimal Precio { get; set; }
        public bool Predeterminado { get; set; }
        public string? IdArticuloVinculado { get; set; }
        public decimal? CantidadVinculada { get; set; }
    }
}
