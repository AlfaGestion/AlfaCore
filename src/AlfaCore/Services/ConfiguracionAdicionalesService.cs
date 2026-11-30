using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AlfaCore.Common;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public sealed class ConfiguracionAdicionalesService(
    ISessionService sesiones, IAppUserSessionService usuarios, IAppEventService eventos)
{
    private const string Modulo = "Adicionales";
    private const string ClaveHabilitado = PuntoVentaAdicionalesService.ClaveHabilitado;

    public Task<(bool Disponible, bool Habilitado, bool PuedeEditar)> EstadoAsync(CancellationToken ct = default)
        => EjecutarAsync("Estado", async (cn, _, usuario) =>
        {
            var disponible = await PuntoVentaAdicionalesService.HayTablaDetalleAsync(cn, null, ct);
            return (disponible, await PuntoVentaAdicionalesService.HabilitadoAsync(cn, null, ct),
                disponible && await PuedeEditarAsync(cn, null, usuario, ct));
        }, ct);

    public Task<PagedResult<GrupoAdicionalListado>> ListarAsync(string texto, int pagina, int tamano, bool agruparPorModo, CancellationToken ct = default)
        => EjecutarAsync("Listar", async (cn, _, _) =>
        {
            tamano = Math.Clamp(tamano, 1, 200);
            pagina = Math.Clamp(pagina, 1, int.MaxValue / tamano);
            using var filas = await cn.QueryMultipleAsync(new CommandDefinition("""
                SELECT g.ID AS Id, g.NOMBRE AS Nombre, g.MODO AS Modo, g.ACTIVO AS Activo,
                    (SELECT COUNT(*) FROM dbo.POS_OPC_ITEM i WHERE i.IDGRUPO = g.ID AND i.ACTIVO = 1) AS Opciones,
                    (SELECT COUNT(*) FROM dbo.POS_ARTICULO_OPC_GRUPO a WHERE a.IDGRUPO = g.ID) AS Articulos
                FROM dbo.POS_OPC_GRUPO g
                WHERE @Texto = '' OR CHARINDEX(@Texto, g.NOMBRE) > 0
                ORDER BY CASE WHEN @Agrupar = 1 THEN g.MODO END, g.NOMBRE, g.ID
                OFFSET @Omitir ROWS FETCH NEXT @Tamano ROWS ONLY;

                SELECT COUNT(*) FROM dbo.POS_OPC_GRUPO WHERE @Texto = '' OR CHARINDEX(@Texto, NOMBRE) > 0;
                """, new { Texto = texto.Trim(), Agrupar = agruparPorModo, Omitir = (pagina - 1) * tamano, Tamano = tamano },
                cancellationToken: ct));
            return new PagedResult<GrupoAdicionalListado>
            {
                Items = (await filas.ReadAsync<GrupoAdicionalListado>()).AsList(),
                Total = await filas.ReadSingleAsync<int>(), PageNumber = pagina, PageSize = tamano
            };
        }, ct);

    public Task<GrupoAdicionalConfiguracion> ObtenerAsync(int id, CancellationToken ct = default)
        => EjecutarAsync("Obtener", (cn, _, _) => LeerGrupoAsync(cn, null, id, ct), ct);

    public Task<IReadOnlyList<ArticuloAdicionalConfiguracion>> BuscarArticulosAsync(string texto, CancellationToken ct = default)
        => EjecutarAsync<IReadOnlyList<ArticuloAdicionalConfiguracion>>("BuscarArticulos", async (cn, _, _) =>
        {
            if (string.IsNullOrWhiteSpace(texto))
                return [];
            return (await cn.QueryAsync<ArticuloAdicionalConfiguracion>(new CommandDefinition("""
                SELECT TOP (30) LTRIM(RTRIM(IDARTICULO)) AS Codigo, DESCRIPCION AS Descripcion
                FROM dbo.V_MA_ARTICULOS
                WHERE CHARINDEX(@Texto, LTRIM(RTRIM(IDARTICULO))) > 0 OR CHARINDEX(@Texto, DESCRIPCION) > 0
                ORDER BY CASE WHEN LTRIM(RTRIM(IDARTICULO)) = @Texto THEN 0 ELSE 1 END, DESCRIPCION, IDARTICULO;
                """, new { Texto = texto.Trim() }, cancellationToken: ct))).AsList();
        }, ct);

    public Task<int> GuardarGrupoAsync(GrupoAdicionalConfiguracion grupo, CancellationToken ct = default)
        => EjecutarAsync("GuardarGrupo", async (cn, sesion, usuario) =>
        {
            Validar(grupo);
            await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            await ExigirEdicionAsync(cn, tx, usuario, ct);
            var id = grupo.Id;
            if (id > 0)
            {
                await cn.ExecuteScalarAsync<int?>(new CommandDefinition(
                    "SELECT ID FROM dbo.POS_OPC_GRUPO WITH (UPDLOCK) WHERE ID = @Id;", new { Id = id }, tx, cancellationToken: ct));
                var actual = await LeerGrupoAsync(cn, tx, id, ct);
                if (grupo.Version != actual.Version)
                    throw new ReglaAdicionalesException("Otro usuario cambió el grupo. Volvé a abrirlo para revisar los cambios.");
                if (!actual.Opciones.Select(o => o.Id).ToHashSet().SetEquals(grupo.Opciones.Where(o => o.Id > 0).Select(o => o.Id)))
                    throw new ReglaAdicionalesException("Desactivá las opciones guardadas que ya no quieras ofrecer.");
            }
            else if (grupo.Opciones.Any(o => o.Id != 0))
            {
                throw new ReglaAdicionalesException("Un grupo nuevo solo puede contener opciones nuevas.");
            }

            var articulos = await ResolverCodigosAsync(cn, tx, grupo, ct);
            var cabecera = new { Id = id, Nombre = grupo.Nombre.Trim(), grupo.Tipo, grupo.Modo, grupo.Minimo, grupo.Maximo, grupo.Activo };
            if (id > 0)
            {
                await cn.ExecuteAsync(new CommandDefinition("""
                    UPDATE dbo.POS_OPC_GRUPO SET NOMBRE=@Nombre, TIPO=@Tipo, MODO=@Modo, MINIMO=@Minimo, MAXIMO=@Maximo, ACTIVO=@Activo
                    WHERE ID=@Id;
                    """, cabecera, tx, cancellationToken: ct));
            }
            else
            {
                id = await cn.ExecuteScalarAsync<int>(new CommandDefinition("""
                    INSERT dbo.POS_OPC_GRUPO (NOMBRE,TIPO,MODO,MINIMO,MAXIMO,ACTIVO)
                    OUTPUT INSERTED.ID VALUES (@Nombre,@Tipo,@Modo,@Minimo,@Maximo,@Activo);
                    """, cabecera, tx, cancellationToken: ct));
            }

            for (var orden = 0; orden < grupo.Opciones.Count; orden++)
            {
                var opcion = grupo.Opciones[orden];
                var vinculada = string.IsNullOrWhiteSpace(opcion.ArticuloVinculado) ? null : articulos[opcion.ArticuloVinculado.Trim()];
                await cn.ExecuteAsync(new CommandDefinition("""
                    IF @Id > 0
                        UPDATE dbo.POS_OPC_ITEM SET DESCRIPCION=@Descripcion, PRECIO_ADICIONAL=@Precio,
                            PREDETERMINADO=@Predeterminado, IDARTICULO_VINCULADO=@Vinculado, CANTIDAD_VINCULADA=@Cantidad,
                            ORDEN=@Orden, ACTIVO=@Activo
                        WHERE ID=@Id AND IDGRUPO=@Grupo;
                    ELSE
                        INSERT dbo.POS_OPC_ITEM (IDGRUPO,DESCRIPCION,PRECIO_ADICIONAL,PREDETERMINADO,IDARTICULO_VINCULADO,CANTIDAD_VINCULADA,ORDEN,ACTIVO)
                        VALUES (@Grupo,@Descripcion,@Precio,@Predeterminado,@Vinculado,@Cantidad,@Orden,@Activo);
                    """, new
                {
                    opcion.Id, Grupo = id, Descripcion = opcion.Descripcion.Trim(),
                    Precio = grupo.Modo == "QUITAR" ? 0m : opcion.Precio,
                    Predeterminado = grupo.Modo == "AGREGAR" && opcion.Predeterminado,
                    Vinculado = vinculada, Cantidad = opcion.CantidadVinculada, Orden = orden, opcion.Activo
                }, tx, cancellationToken: ct));
            }

            await cn.ExecuteAsync(new CommandDefinition("DELETE dbo.POS_ARTICULO_OPC_GRUPO WHERE IDGRUPO=@Id;",
                new { Id = id }, tx, cancellationToken: ct));
            if (grupo.Articulos.Count > 0)
            {
                await cn.ExecuteAsync(new CommandDefinition("""
                    INSERT dbo.POS_ARTICULO_OPC_GRUPO (IDARTICULO,IDGRUPO,ORDEN) VALUES (@Articulo,@Id,@Orden);
                    """, grupo.Articulos.Select(a => new { Articulo = articulos[a.Codigo.Trim()], Id = id, a.Orden }), tx, cancellationToken: ct));
            }
            await eventos.WriteAuditAsync(new AuditWriteRequest
            {
                Module = Modulo, EntityType = AuditEntityTypes.Configuracion, RecordId = $"POS_OPC_GRUPO/{id}",
                Operation = grupo.Id > 0 ? AuditOperations.Update : AuditOperations.Create,
                Message = $"Guardado el grupo de adicionales «{grupo.Nombre.Trim()}»."
            }, cn, tx, ct);
            AsegurarContexto(sesion, usuario);
            await tx.CommitAsync(ct);
            return id;
        }, ct);

    public Task<bool> GuardarHabilitacionAsync(bool habilitar, bool valorAnterior, CancellationToken ct = default)
        => EjecutarAsync("GuardarHabilitacion", async (cn, sesion, usuario) =>
        {
            await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            await ExigirEdicionAsync(cn, tx, usuario, ct);
            if (!await PuntoVentaAdicionalesService.HayTablaDetalleAsync(cn, tx, ct))
                throw new ReglaAdicionalesException("Aplicá las actualizaciones de adicionales antes de habilitarlos.");
            if (await PuntoVentaAdicionalesService.HabilitadoAsync(cn, tx, ct) != valorAnterior)
                throw new ReglaAdicionalesException("Cambió la habilitación. Recargá y revisá el estado actual.");
            await ConfiguracionSql.GrabarAsync(cn, tx, ClaveHabilitado, habilitar ? "SI" : "NO",
                "VENTAS", "Habilita los adicionales en Salón", ct);
            await eventos.WriteAuditAsync(new AuditWriteRequest
            {
                Module = Modulo, EntityType = AuditEntityTypes.Configuracion, RecordId = ClaveHabilitado,
                Operation = AuditOperations.Update, Message = habilitar ? "Adicionales habilitados." : "Adicionales deshabilitados."
            }, cn, tx, ct);
            AsegurarContexto(sesion, usuario);
            await tx.CommitAsync(ct);
            return habilitar;
        }, ct);

    public Task<VistaAdicionales> ObtenerVistaAsync(CancellationToken ct = default)
        => EjecutarAsync("ObtenerVista", async (cn, _, usuario) =>
        {
            var clave = ClaveVista(usuario);
            var valor = ConfiguracionSql.Valor(await ConfiguracionSql.LeerAsync(cn, null, [clave], ct), clave);
            var partes = valor.Split('|');
            return NormalizarVista(new VistaAdicionales(partes[0].Split(','), partes.Length > 1 && partes[1] == "modo"));
        }, ct);

    public Task<VistaAdicionales> GuardarVistaAsync(VistaAdicionales vista, CancellationToken ct = default)
        => EjecutarAsync("GuardarVista", async (cn, sesion, usuario) =>
        {
            vista = NormalizarVista(vista);
            await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            await ConfiguracionSql.GrabarAsync(cn, tx, ClaveVista(usuario),
                string.Join(',', vista.Columnas) + (vista.AgruparPorModo ? "|modo" : ""), "VENTAS", "Vista de grupos de adicionales", ct);
            AsegurarContexto(sesion, usuario);
            await tx.CommitAsync(ct);
            return vista;
        }, ct);

    private static VistaAdicionales NormalizarVista(VistaAdicionales vista)
    {
        var columnas = vista.Columnas.Where(VistaAdicionales.ColumnasDisponibles.Contains).Distinct().ToArray();
        return vista with { Columnas = columnas.Length > 0 ? columnas : VistaAdicionales.ColumnasDisponibles };
    }

    private static string ClaveVista(string usuario)
        => "USUVIEW-ADICIONALES-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(usuario.ToUpperInvariant())))[..24];

    private static async Task<GrupoAdicionalConfiguracion> LeerGrupoAsync(SqlConnection cn, SqlTransaction? tx, int id, CancellationToken ct)
    {
        using var filas = await cn.QueryMultipleAsync(new CommandDefinition("""
            SELECT ID AS Id, NOMBRE AS Nombre, TIPO AS Tipo, MODO AS Modo, MINIMO AS Minimo, MAXIMO AS Maximo, ACTIVO AS Activo
            FROM dbo.POS_OPC_GRUPO WHERE ID=@Id;
            SELECT ID AS Id, DESCRIPCION AS Descripcion, PRECIO_ADICIONAL AS Precio, PREDETERMINADO AS Predeterminado,
                ACTIVO AS Activo, LTRIM(RTRIM(IDARTICULO_VINCULADO)) AS ArticuloVinculado, CANTIDAD_VINCULADA AS CantidadVinculada
            FROM dbo.POS_OPC_ITEM WHERE IDGRUPO=@Id ORDER BY ORDEN, ID;
            SELECT LTRIM(RTRIM(g.IDARTICULO)) AS Codigo, COALESCE(a.Descripcion,'') AS Descripcion, g.ORDEN AS Orden
            FROM dbo.POS_ARTICULO_OPC_GRUPO g
            OUTER APPLY (SELECT TOP (1) DESCRIPCION AS Descripcion FROM dbo.V_MA_ARTICULOS
                WHERE LTRIM(RTRIM(IDARTICULO))=LTRIM(RTRIM(g.IDARTICULO)) ORDER BY IDARTICULO) a
            WHERE g.IDGRUPO=@Id ORDER BY g.ORDEN, g.IDARTICULO;
            """, new { Id = id }, tx, cancellationToken: ct));
        var grupo = await filas.ReadSingleOrDefaultAsync<GrupoAdicionalConfiguracion>()
            ?? throw new ReglaAdicionalesException("El grupo ya no está disponible.");
        grupo.Opciones = (await filas.ReadAsync<OpcionAdicionalConfiguracion>()).AsList();
        grupo.Articulos = (await filas.ReadAsync<ArticuloAdicionalConfiguracion>()).AsList();
        grupo.Version = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            grupo.Nombre, grupo.Tipo, grupo.Modo, grupo.Minimo, grupo.Maximo, grupo.Activo, grupo.Opciones,
            Articulos = grupo.Articulos.Select(a => new { a.Codigo, a.Orden })
        })));
        return grupo;
    }

    private static async Task<Dictionary<string, string>> ResolverCodigosAsync(
        SqlConnection cn, SqlTransaction tx, GrupoAdicionalConfiguracion grupo, CancellationToken ct)
    {
        var solicitados = grupo.Articulos.Select(a => a.Codigo)
            .Concat(grupo.Opciones.Select(o => o.ArticuloVinculado ?? ""))
            .Select(c => c.Trim()).Where(c => c.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase);
        var encontrados = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var codigo in solicitados)
        {
            var real = await cn.QuerySingleOrDefaultAsync<string>(new CommandDefinition("""
                SELECT LTRIM(RTRIM(IDARTICULO)) FROM dbo.V_MA_ARTICULOS WHERE LTRIM(RTRIM(IDARTICULO))=@Codigo;
                """, new { Codigo = codigo }, tx, cancellationToken: ct));
            if (real is null)
                throw new ReglaAdicionalesException($"No se encontró el artículo «{codigo}».");
            encontrados.Add(codigo, CodigoPk.Format(real, 25));
        }
        if (grupo.Articulos.Select(a => encontrados[a.Codigo.Trim()]).Distinct(StringComparer.OrdinalIgnoreCase).Count() != grupo.Articulos.Count)
            throw new ReglaAdicionalesException("Hay artículos repetidos.");
        return encontrados;
    }

    internal static void Validar(GrupoAdicionalConfiguracion grupo)
    {
        var nombre = grupo.Nombre.Trim();
        if (nombre.Length is < 1 or > 100)
            throw new ReglaAdicionalesException("Ingresá un nombre de hasta 100 caracteres.");
        if (grupo.Tipo is not ("UNICA" or "MULTIPLE") || grupo.Modo is not ("AGREGAR" or "QUITAR")
            || grupo.Minimo < 0 || grupo.Maximo < Math.Max(1, grupo.Minimo) || grupo.Maximo > short.MaxValue
            || (grupo.Tipo == "UNICA" && grupo.Maximo != 1))
            throw new ReglaAdicionalesException("Revisá el mínimo y el máximo de opciones.");
        if (grupo.Opciones.Count > short.MaxValue
            || grupo.Opciones.Where(o => o.Id > 0).GroupBy(o => o.Id).Any(g => g.Count() > 1))
            throw new ReglaAdicionalesException("La lista contiene opciones repetidas o excede el límite.");
        var activas = grupo.Opciones.Count(o => o.Activo);
        if (grupo.Activo && (activas == 0 || grupo.Minimo > activas
            || (grupo.Modo == "AGREGAR" && grupo.Opciones.Count(o => o.Activo && o.Predeterminado) > grupo.Maximo)))
            throw new ReglaAdicionalesException("El grupo activo debe tener opciones suficientes y sus valores iniciales deben respetar el máximo.");
        foreach (var opcion in grupo.Opciones)
        {
            var codigo = opcion.ArticuloVinculado?.Trim();
            if (opcion.Id < 0 || opcion.Descripcion.Trim().Length is < 1 or > 120
                || (grupo.Modo == "AGREGAR" && (opcion.Precio is < 0 or >= 1_000_000_000_000_000m
                    || decimal.Round(opcion.Precio, 4) != opcion.Precio)))
                throw new ReglaAdicionalesException("Ingresá una descripción de hasta 120 caracteres y un precio válido por opción.");
            if (string.IsNullOrEmpty(codigo) != !opcion.CantidadVinculada.HasValue || codigo?.Length > 25
                || opcion.CantidadVinculada is <= 0 or >= 100_000_000_000_000m
                || (opcion.CantidadVinculada is { } cantidad && decimal.Round(cantidad, 4) != cantidad))
                throw new ReglaAdicionalesException("Si vinculás un artículo a una opción, ingresá una cantidad mayor que cero.");
        }
        if (grupo.Articulos.Any(a => a.Codigo.Trim().Length is < 1 or > 25 || a.Orden < 0))
            throw new ReglaAdicionalesException("Revisá los códigos y el orden de los artículos asignados.");
    }

    private Task<bool> PuedeEditarAsync(SqlConnection cn, SqlTransaction? tx, string usuario, CancellationToken ct)
        => usuarios.CurrentUser?.SuperAdmin == true ? Task.FromResult(true)
            : ConfiguracionCargaComprobantesService.EsAdministradorAsync(cn, usuario, tx, ct, usuarios.CurrentUser?.SystemCode.Trim());

    private async Task ExigirEdicionAsync(SqlConnection cn, SqlTransaction tx, string usuario, CancellationToken ct)
    {
        if (!await PuedeEditarAsync(cn, tx, usuario, ct))
            throw new ReglaAdicionalesException("Se requiere un administrador central para modificar adicionales.");
    }

    private void AsegurarContexto(Guid id, string usuario)
    {
        if (!TenantDataAccessGuard.TryGetAuthorizedSession(sesiones, usuarios, out var actual)
            || actual != id || usuarios.GetCurrentUserName().Trim() != usuario)
            throw new ReglaAdicionalesException("Cambió la sesión. Volvé a abrir la configuración en la base correcta.");
    }

    private async Task<T> EjecutarAsync<T>(string accion, Func<SqlConnection, Guid, string, Task<T>> operacion, CancellationToken ct)
    {
        if (!TenantDataAccessGuard.TryGetAuthorizedSession(sesiones, usuarios, out var sesion))
            throw new ReglaAdicionalesException("Ingresá en la base activa para consultar su configuración.");

        var usuario = usuarios.GetCurrentUserName().Trim();
        try
        {
            var cadena = sesiones.GetConnectionString();
            AsegurarContexto(sesion, usuario);
            await using var cn = new SqlConnection(cadena);
            await cn.OpenAsync(ct);
            var resultado = await operacion(cn, sesion, usuario);
            AsegurarContexto(sesion, usuario);
            return resultado;
        }
        catch (Exception ex) when (ex is not (ReglaAdicionalesException or OperationCanceledException))
        {
            const string mensaje = "No se pudo completar la configuración de adicionales.";
            var incidente = await eventos.LogErrorAsync(Modulo, accion, ex, mensaje, ct: ct);
            throw new AppUserFacingException(mensaje, incidente, ex);
        }
    }

    private sealed class ReglaAdicionalesException(string mensaje) : InvalidOperationException(mensaje);
}
