using System.Globalization;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public interface IVentanaConsultaService
{
    /// <summary>Configuración de la consulta del tipo para la base activa (columnas, tope, contiene/empieza con).</summary>
    Task<VentanaConsultaConfig> GetConfigAsync(string tipo, CancellationToken ct = default);

    /// <summary>Campos de la vista que se pueden agregar como columnas.</summary>
    Task<IReadOnlyList<string>> GetCamposDisponiblesAsync(string tipo, CancellationToken ct = default);

    /// <summary>Si el usuario puede cambiar las columnas (TA_USUARIOS.AdminCentral, como la configuración de la carga).</summary>
    Task<bool> PuedeConfigurarAsync(CancellationToken ct = default);

    /// <summary>Graba columnas y anchos del tipo. Una lista vacía vuelve a las columnas por defecto.</summary>
    Task GuardarColumnasAsync(string tipo, IReadOnlyList<VentanaConsultaColumna> columnas, CancellationToken ct = default);

    Task<VentanaConsultaResultado> BuscarAsync(VentanaConsultaPedido pedido, CancellationToken ct = default);

    /// <summary>Stock actual (V_MV_STOCK, sin anulados) por artículo, del depósito indicado o de todos. Un artículo sin
    /// movimientos no vuelve (tiene 0). Hasta 100 artículos por llamada.</summary>
    Task<IReadOnlyDictionary<string, decimal>> GetStockAsync(IReadOnlyList<string> articulos, string? deposito, CancellationToken ct = default);
}

/// <summary>
/// Ventana de consulta configurable de artículos, clientes y proveedores (2026-12-18), como Lib_FrmCons3 de Alfa
/// Gestión. Las columnas se guardan en TA_CONFIGURACION CONSULTA-&lt;TIPO&gt;-COLUMNAS (grupo CONSULTAS); el tope y el
/// modo de búsqueda son las claves de Alfa Gestión TopConsArt y UsaConsultaLIKE. El armado de la consulta está en
/// <see cref="VentanaConsultaSql"/>. No es el Diseñador de Consultas (<see cref="IConsultasService"/>).
/// </summary>
public sealed class VentanaConsultaService(ISessionService sesiones, IAppUserSessionService usuarios, IAppEventService eventos) : IVentanaConsultaService
{
    private const string Grupo = "CONSULTAS";
    private static readonly CultureInfo Ar = CultureInfo.GetCultureInfo("es-AR");

    public Task<VentanaConsultaConfig> GetConfigAsync(string tipo, CancellationToken ct = default)
        => EjecutarAsync("Config", async (cn, _) =>
        {
            var def = VentanaConsultaSql.Def(tipo);
            return await ConfigAsync(cn, def, await CamposAsync(cn, def, ct), ct);
        }, ct);

    public Task<IReadOnlyList<string>> GetCamposDisponiblesAsync(string tipo, CancellationToken ct = default)
        => EjecutarAsync<IReadOnlyList<string>>("Campos", async (cn, _) =>
            (await CamposAsync(cn, VentanaConsultaSql.Def(tipo), ct)).Values.Select(c => c.Nombre)
                .OrderBy(c => c, StringComparer.OrdinalIgnoreCase).ToList(), ct);

    public Task<bool> PuedeConfigurarAsync(CancellationToken ct = default)
        => EjecutarAsync("PuedeConfigurar", (cn, usuario) => EsAdministradorAsync(cn, usuario, ct), ct);

    public Task GuardarColumnasAsync(string tipo, IReadOnlyList<VentanaConsultaColumna> columnas, CancellationToken ct = default)
        => EjecutarAsync("GuardarColumnas", async (cn, usuario) =>
        {
            var def = VentanaConsultaSql.Def(tipo);
            if (!await EsAdministradorAsync(cn, usuario, ct))
                throw new AppUserFacingException("Solo un administrador puede cambiar las columnas de la consulta.", string.Empty);
            var disponibles = await CamposAsync(cn, def, ct);
            var validas = columnas.Where(c => disponibles.ContainsKey(c.Campo))
                .Select(c => new VentanaConsultaColumna { Campo = disponibles[c.Campo].Nombre, Ancho = Math.Clamp(c.Ancho, 0, 1200) })
                .DistinctBy(c => c.Campo, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var clave = VentanaConsultaSql.ClaveColumnas(def.Tipo);
            await ConfiguracionSql.GrabarLargoAsync(cn, null, clave, VentanaConsultaSql.SerializarColumnas(validas), Grupo,
                $"Columnas consulta {VentanaConsultaTipo.Titulo(def.Tipo)}", ct);
            await eventos.LogAuditAsync("VentanaConsulta", "GuardarColumnas", "TA_CONFIGURACION", clave,
                $"Columnas de la consulta de {VentanaConsultaTipo.Titulo(def.Tipo)} actualizadas.", new { def.Tipo, Columnas = validas, Usuario = usuario }, ct);
            return true;
        }, ct);

    public Task<VentanaConsultaResultado> BuscarAsync(VentanaConsultaPedido pedido, CancellationToken ct = default)
        => EjecutarAsync("Buscar", async (cn, usuario) =>
        {
            ArgumentNullException.ThrowIfNull(pedido);
            var def = VentanaConsultaSql.Def(pedido.Tipo);
            var disponibles = await CamposAsync(cn, def, ct);
            var config = await ConfigAsync(cn, def, disponibles, ct);
            var vendedor = def.CampoVendedor is null ? null : await VendedorDelUsuarioAsync(cn, usuario, ct);
            var consulta = VentanaConsultaSql.Armar(def, config.Columnas, pedido.Filtros, disponibles, config.Contiene, config.Tope, vendedor);

            var filas = (await cn.QueryAsync(new CommandDefinition(consulta.Sql, consulta.Parametros, commandTimeout: 60, cancellationToken: ct)))
                .Cast<IDictionary<string, object?>>()
                .ToList();
            var resultado = new VentanaConsultaResultado
            {
                Columnas = consulta.Columnas,
                Tope = config.Tope,
                Contiene = config.Contiene,
                Truncado = filas.Count > config.Tope
            };
            foreach (var f in filas.Take(config.Tope))
            {
                resultado.Filas.Add(new VentanaConsultaFila
                {
                    Clave = Texto(f[VentanaConsultaSql.Consulta.AliasClave]),
                    Descripcion = Texto(f[VentanaConsultaSql.Consulta.AliasDescripcion]),
                    PuntoPedido = f.TryGetValue(VentanaConsultaSql.Consulta.AliasPuntoPedido, out var pp) && pp is not null and not DBNull
                        ? Convert.ToDecimal(pp, CultureInfo.InvariantCulture) : null,
                    Bloqueado = f.TryGetValue(VentanaConsultaSql.Consulta.AliasBloqueado, out var bl) && bl is true,
                    Valores = Enumerable.Range(0, consulta.Columnas.Count)
                        .Select(i => Formatear(f[VentanaConsultaSql.Consulta.AliasColumna(i)])).ToList()
                });
            }
            return resultado;
        }, ct);

    public Task<IReadOnlyDictionary<string, decimal>> GetStockAsync(IReadOnlyList<string> articulos, string? deposito, CancellationToken ct = default)
        => EjecutarAsync<IReadOnlyDictionary<string, decimal>>("Stock", async (cn, _) =>
        {
            var ids = articulos.Select(x => (x ?? "").Trim()).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(100).ToArray();
            if (ids.Length == 0) return new Dictionary<string, decimal>();
            var filas = await cn.QueryAsync<(string Articulo, decimal Stock)>(new CommandDefinition("""
                SELECT LTRIM(RTRIM(s.IDArticulo)) Articulo, SUM(ISNULL(s.Cantidad,0)) Stock
                FROM dbo.V_MV_STOCK s
                WHERE LTRIM(RTRIM(s.IDArticulo)) IN @Ids AND ISNULL(s.Anulado,0)=0
                    AND (@Deposito IS NULL OR LTRIM(RTRIM(s.IdDeposito))=@Deposito)
                GROUP BY LTRIM(RTRIM(s.IDArticulo));
                """, new { Ids = ids, Deposito = string.IsNullOrWhiteSpace(deposito) ? null : deposito.Trim() }, cancellationToken: ct));
            return filas.ToDictionary(x => x.Articulo, x => x.Stock, StringComparer.OrdinalIgnoreCase);
        }, ct);

    // ---------------------------------------------------------------------------------------------

    private static async Task<VentanaConsultaConfig> ConfigAsync(SqlConnection cn, VentanaConsultaSql.Definicion def,
        IReadOnlyDictionary<string, VentanaConsultaSql.Campo> disponibles, CancellationToken ct)
    {
        var cfg = await ConfiguracionSql.LeerAsync(cn, null, ["TopConsArt", "UsaConsultaLIKE"], ct);
        var configuradas = VentanaConsultaSql.ParsearColumnas(await ConfiguracionSql.LeerLargoAsync(cn, null, VentanaConsultaSql.ClaveColumnas(def.Tipo), ct));
        var (columnas, porDefecto) = VentanaConsultaSql.ResolverColumnas(def, configuradas, disponibles);
        var tope = int.TryParse(ConfiguracionSql.Valor(cfg, "TopConsArt"), out var t) && t > 0 ? t : 1000;
        return new VentanaConsultaConfig
        {
            Tipo = def.Tipo,
            Columnas = columnas,
            PorDefecto = porDefecto,
            Tope = Math.Clamp(tope, 1, 5000),
            Contiene = ConfiguracionSql.EsSi(cfg, "UsaConsultaLIKE")
        };
    }

    private static async Task<Dictionary<string, VentanaConsultaSql.Campo>> CamposAsync(SqlConnection cn, VentanaConsultaSql.Definicion def, CancellationToken ct)
    {
        var filas = await cn.QueryAsync<(string Nombre, string Tipo)>(new CommandDefinition("""
            SELECT c.name, t.name FROM sys.columns c
            INNER JOIN sys.types t ON t.user_type_id = c.user_type_id
            WHERE c.object_id = OBJECT_ID(@Vista)
              AND t.name NOT IN (N'image', N'varbinary', N'binary', N'timestamp', N'xml', N'sql_variant', N'geography', N'geometry', N'hierarchyid', N'text', N'ntext');
            """, new { Vista = "dbo." + def.Vista }, cancellationToken: ct));
        var r = new Dictionary<string, VentanaConsultaSql.Campo>(StringComparer.OrdinalIgnoreCase);
        foreach (var (nombre, tipo) in filas)
            r[nombre] = new VentanaConsultaSql.Campo(nombre, tipo is "date" or "datetime" or "datetime2" or "smalldatetime" or "datetimeoffset");
        if (r.Count == 0)
            throw new AppUserFacingException($"La base no tiene la vista {def.Vista}.", string.Empty);
        return r;
    }

    private Task<bool> EsAdministradorAsync(SqlConnection cn, string usuario, CancellationToken ct)
        => ConfiguracionCargaComprobantesService.EsAdministradorAsync(cn, usuario, null, ct, usuarios.CurrentUser?.SystemCode?.Trim());

    /// <summary>Como DatosUsuario de V_mv_vta: si el usuario tiene vendedor asociado, la consulta de clientes muestra solo los suyos.</summary>
    internal static async Task<string?> VendedorDelUsuarioAsync(SqlConnection cn, string usuario, CancellationToken ct)
    {
        var tieneColumna = await cn.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT CASE WHEN COL_LENGTH(N'dbo.TA_USUARIOS', N'IdVendedor') IS NULL THEN 0 ELSE 1 END;", cancellationToken: ct));
        if (tieneColumna == 0 || string.IsNullOrWhiteSpace(usuario))
            return null;
        var vendedor = await cn.ExecuteScalarAsync<string?>(new CommandDefinition("""
            SELECT TOP (1) LTRIM(RTRIM(ISNULL(CONVERT(nvarchar(50), IdVendedor), ''))) FROM dbo.TA_USUARIOS
            WHERE UPPER(LTRIM(RTRIM(NOMBRE))) = UPPER(@Usuario);
            """, new { Usuario = usuario.Trim() }, cancellationToken: ct));
        return string.IsNullOrWhiteSpace(vendedor) ? null : vendedor;
    }

    private static string Texto(object? valor) => Convert.ToString(valor, CultureInfo.InvariantCulture)?.Trim() ?? string.Empty;

    internal static string Formatear(object? valor) => valor switch
    {
        null or DBNull => string.Empty,
        // Solo la fecha, como se ve la columna en la consulta de Alfa (la hora ocupa lugar y no ayuda a elegir).
        DateTime d => d.ToString("dd/MM/yyyy", Ar),
        decimal m => m.ToString("#,##0.##", Ar),
        double m => m.ToString("#,##0.##", Ar),
        float m => m.ToString("#,##0.##", Ar),
        bool b => b ? "Sí" : "No",
        _ => Texto(valor)
    };

    private async Task<T> EjecutarAsync<T>(string accion, Func<SqlConnection, string, Task<T>> operacion, CancellationToken ct)
    {
        if (!TenantDataAccessGuard.TryGetAuthorizedSession(sesiones, usuarios, out var sesion))
            throw new AppUserFacingException("Ingresá con un usuario autorizado en la base activa.", string.Empty);
        var usuario = usuarios.GetCurrentUserName().Trim();
        try
        {
            await using var cn = new SqlConnection(sesiones.GetConnectionString());
            await cn.OpenAsync(ct);
            var resultado = await operacion(cn, usuario);
            if (!TenantDataAccessGuard.TryGetAuthorizedSession(sesiones, usuarios, out var actual) || actual != sesion)
                throw new OperationCanceledException("Cambió la sesión.");
            return resultado;
        }
        catch (OperationCanceledException) { throw; }
        catch (AppUserFacingException) { throw; }
        catch (Exception ex)
        {
            const string mensaje = "No se pudo completar la consulta. Volvé a intentar.";
            var codigo = await eventos.LogErrorAsync("VentanaConsulta", accion, ex, mensaje, ct: CancellationToken.None);
            throw new AppUserFacingException(mensaje, codigo, ex);
        }
    }
}
