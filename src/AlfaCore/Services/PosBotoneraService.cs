using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public sealed record PosDiseno(Dictionary<string, List<PosBoton>> Grupos, PosVistaConfig Vista, Dictionary<string, int> Colores,
    IReadOnlyList<PosGrupo> GruposRubros);

/// <summary>
/// Distribución gráfica, vista y colores de la botonera táctil por punto de venta (tablas POS_PUNTOVENTA_BOTON,
/// _VISTA y _COLOR). Es común a todas sus terminales y usuarios; escribir exige el permiso «Editar botonera táctil».
/// </summary>
public sealed class PosBotoneraService(
    IConfiguration configuration,
    ISessionService sessionService,
    IAppUserSessionService appUserSession,
    IPermissionService permissions,
    IPuntoVentaService puntoVenta,
    IAppEventService appEvents)
{
    private const string ModuleName = "PuntoVentaBotonera";

    private string ConnectionString => sessionService.GetConnectionString().Length > 0
        ? sessionService.GetConnectionString()
        : configuration.GetConnectionString("AlfaGestion")
          ?? throw new InvalidOperationException("No se configuró la cadena de conexión 'ConnectionStrings:AlfaGestion'.");

    public Task<bool> PuedeEditarAsync(CancellationToken ct = default)
        => permissions.HasAccessAsync(PermisosWebCatalogo.PuntoVentaBotonera, ct);

    /// <summary>Distribución, vista y colores del punto de venta. Sin nada guardado, los valores de siempre.</summary>
    public Task<PosDiseno> GetDisenoAsync(int idPuntoVenta, CancellationToken ct = default)
        => EjecutarAsync("Get", async () =>
        {
            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(ct);
            return new PosDiseno(
                await LeerAsync(cn, null, idPuntoVenta, ct),
                await LeerVistaAsync(cn, null, idPuntoVenta, ct) ?? new PosVistaConfig(),
                await LeerColoresAsync(cn, null, idPuntoVenta, ct),
                await LeerGruposAsync(cn, null, idPuntoVenta, ct));
        }, "No se pudo leer la distribución de la botonera.", ct);

    /// <summary>
    /// Guarda las opciones de vista. Al activar el Top propio por primera vez, la lista arranca con
    /// <paramref name="topInicial"/> (lo que el punto de venta veía); después es independiente.
    /// </summary>
    public Task GuardarVistaAsync(int idPuntoVenta, PosVistaConfig vista, IReadOnlyList<string> topInicial, CancellationToken ct = default)
        => EjecutarAsync("GuardarVista", async () =>
        {
            await ExigirPermisoAsync(ct);
            if (idPuntoVenta <= 0)
                throw new InvalidOperationException("Elegí un punto de venta para guardar sus opciones.");

            var v = vista.Normalizada();
            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(ct);
            await ExigirTablaAsync(cn, ct);
            await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
            await ReemplazarVistaAsync(cn, tx, idPuntoVenta, v, ct);
            if (v.TopPropio)
            {
                var grupos = await LeerAsync(cn, tx, idPuntoVenta, ct);
                if (!grupos.ContainsKey(PosBotonera.GrupoTopPropio))
                {
                    var grilla = PosBotonera.Armar(topInicial, grupos.GetValueOrDefault(PosBotonera.GrupoTop));
                    await InsertarAsync(cn, tx, idPuntoVenta, PosBotonera.GrupoTopPropio,
                        PosBotonera.AFilas(grilla.Take(v.TopCapacidad).ToList(), []), ct);
                }
            }
            await tx.CommitAsync(ct);

            await appEvents.LogAuditAsync(ModuleName, "GuardarVista", "POS_PUNTOVENTA_VISTA", idPuntoVenta.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "Cambió las opciones de vista del punto de venta.", new { idPuntoVenta, v }, CancellationToken.None);
            return true;
        }, "No se pudieron guardar las opciones del punto de venta.", ct);

    /// <summary>
    /// Reemplaza los grupos informados y aplica los cambios de color (clave de <see cref="PosColores.Clave"/>;
    /// null = volver al color heredado), todo junto. Lo demás no se toca.
    /// </summary>
    public Task GuardarAsync(int idPuntoVenta, IReadOnlyDictionary<string, List<PosBoton>> grupos,
        IReadOnlyDictionary<string, int?> colores, CancellationToken ct = default)
        => EjecutarAsync("Guardar", async () =>
        {
            await ExigirPermisoAsync(ct);
            if (idPuntoVenta <= 0)
                throw new InvalidOperationException("Elegí un punto de venta para guardar la botonera.");
            if (grupos.Count == 0 && colores.Count == 0)
                return false;

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(ct);
            await ExigirTablaAsync(cn, ct);
            await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(ct);
            foreach (var (grupo, filas) in grupos)
            {
                await cn.ExecuteAsync(new CommandDefinition(
                    "DELETE FROM dbo.POS_PUNTOVENTA_BOTON WHERE IDPUNTOVENTA = @Id AND GRUPO = @Grupo;",
                    new { Id = idPuntoVenta, Grupo = grupo }, tx, cancellationToken: ct));
                await InsertarAsync(cn, tx, idPuntoVenta, grupo, filas, ct);
            }
            foreach (var (clave, color) in colores)
            {
                var partes = clave.Split('|', 2);
                await cn.ExecuteAsync(new CommandDefinition(
                    "DELETE FROM dbo.POS_PUNTOVENTA_COLOR WHERE IDPUNTOVENTA = @Id AND TIPO = @Tipo AND CODIGO = @Codigo;",
                    new { Id = idPuntoVenta, Tipo = partes[0], Codigo = partes[1] }, tx, cancellationToken: ct));
                if (color is { } valor)
                    await InsertarColorAsync(cn, tx, idPuntoVenta, partes[0], partes[1], valor, ct);
            }
            await tx.CommitAsync(ct);

            await appEvents.LogAuditAsync(ModuleName, "Guardar", "POS_PUNTOVENTA_BOTON", idPuntoVenta.ToString(System.Globalization.CultureInfo.InvariantCulture),
                $"Cambió la botonera: {grupos.Count} grupo(s) y {colores.Count} color(es).", new { idPuntoVenta, grupos = grupos.Keys.ToArray() }, CancellationToken.None);
            return true;
        }, "No se pudo guardar la distribución de la botonera.", ct);

    /// <summary>¿El punto de venta ya tiene botonera, opciones o colores propios?</summary>
    public async Task<bool> TieneConfiguracionAsync(int idPuntoVenta, CancellationToken ct = default)
    {
        var diseno = await GetDisenoAsync(idPuntoVenta, ct);
        return diseno.Grupos.Count > 0 || diseno.Colores.Count > 0 || diseno.GruposRubros.Count > 0 || diseno.Vista != new PosVistaConfig();
    }

    /// <summary>
    /// Deja en <paramref name="destino"/> una copia independiente de la botonera de <paramref name="origen"/>
    /// (barra de rubros tal como se ve, distribución de cada grupo, opciones de vista y colores). No cambia
    /// ningún otro dato.
    /// </summary>
    public Task CopiarAsync(int origen, int destino, CancellationToken ct = default)
        => EjecutarAsync("Copiar", async () =>
        {
            await ExigirPermisoAsync(ct);
            if (origen <= 0 || destino <= 0)
                throw new InvalidOperationException("Elegí el punto de venta de origen y el de destino.");
            if (origen == destino)
                throw new InvalidOperationException("El origen y el destino tienen que ser distintos.");

            // La barra de rubros del origen puede venir de su configuración y no de la botonera: se copia lo que se ve.
            var rubrosOrigen = (await puntoVenta.GetRubrosAsync(origen, ct)).Select(x => x.IdRubro.Trim()).ToList();
            var rubrosDestino = (await puntoVenta.GetRubrosAsync(destino, ct)).Select(x => x.IdRubro.Trim()).ToList();

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(ct);
            await ExigirTablaAsync(cn, ct);
            await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
            var grupos = await LeerAsync(cn, tx, origen, ct);
            var barra = PosBotonera.Armar(rubrosOrigen, grupos.GetValueOrDefault(PosBotonera.GrupoRubros));
            grupos[PosBotonera.GrupoRubros] = PosBotonera.AFilas(barra, rubrosDestino);

            await cn.ExecuteAsync(new CommandDefinition(
                "DELETE FROM dbo.POS_PUNTOVENTA_BOTON WHERE IDPUNTOVENTA = @Id;", new { Id = destino }, tx, cancellationToken: ct));
            foreach (var (grupo, filas) in grupos)
                await InsertarAsync(cn, tx, destino, grupo, filas, ct);
            await ReemplazarVistaAsync(cn, tx, destino, await LeerVistaAsync(cn, tx, origen, ct), ct);
            var colores = await LeerColoresAsync(cn, tx, origen, ct);
            await cn.ExecuteAsync(new CommandDefinition(
                "DELETE FROM dbo.POS_PUNTOVENTA_COLOR WHERE IDPUNTOVENTA = @Id;", new { Id = destino }, tx, cancellationToken: ct));
            foreach (var (clave, color) in colores)
            {
                var partes = clave.Split('|', 2);
                await InsertarColorAsync(cn, tx, destino, partes[0], partes[1], color, ct);
            }
            await ReemplazarGruposAsync(cn, tx, destino, await LeerGruposAsync(cn, tx, origen, ct), ct);
            await tx.CommitAsync(ct);

            await appEvents.LogAuditAsync(ModuleName, "Copiar", "POS_PUNTOVENTA_BOTON", destino.ToString(System.Globalization.CultureInfo.InvariantCulture),
                $"Copió la botonera del punto de venta {origen} al {destino}.", new { origen, destino }, CancellationToken.None);
            return true;
        }, "No se pudo copiar la botonera.", ct);

    private async Task ExigirPermisoAsync(CancellationToken ct)
    {
        if (!await PuedeEditarAsync(ct))
            throw new InvalidOperationException("No tenés permiso para editar la botonera táctil.");
    }

    /// <summary>Reemplaza los grupos del punto de venta y sus rubros; borra la distribución de los grupos que ya no están.</summary>
    public Task GuardarGruposAsync(int idPuntoVenta, IReadOnlyList<PosGrupo> grupos, CancellationToken ct = default)
        => EjecutarAsync("GuardarGrupos", async () =>
        {
            await ExigirPermisoAsync(ct);
            if (idPuntoVenta <= 0)
                throw new InvalidOperationException("Elegí un punto de venta para guardar los grupos.");

            var limpios = PosGrupos.Normalizar(grupos);
            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(ct);
            await ExigirTablaAsync(cn, ct);
            await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
            var anteriores = await LeerGruposAsync(cn, tx, idPuntoVenta, ct);
            await ReemplazarGruposAsync(cn, tx, idPuntoVenta, limpios, ct);
            var quitados = anteriores.Where(a => !limpios.Any(x => x.Id.Equals(a.Id, StringComparison.OrdinalIgnoreCase)))
                .Select(a => PosGrupos.Clave(a.Id)).ToList();
            if (quitados.Count > 0)
                await cn.ExecuteAsync(new CommandDefinition(
                    "DELETE FROM dbo.POS_PUNTOVENTA_BOTON WHERE IDPUNTOVENTA = @Id AND GRUPO IN @Quitados;",
                    new { Id = idPuntoVenta, Quitados = quitados }, tx, cancellationToken: ct));
            await tx.CommitAsync(ct);

            await appEvents.LogAuditAsync(ModuleName, "GuardarGrupos", "POS_PUNTOVENTA_GRUPO", idPuntoVenta.ToString(System.Globalization.CultureInfo.InvariantCulture),
                $"Cambió los grupos de la botonera ({limpios.Count}).", new { idPuntoVenta, grupos = limpios.Select(x => x.Nombre).ToArray() }, CancellationToken.None);
            return true;
        }, "No se pudieron guardar los grupos de la botonera.", ct);

    private static async Task<List<PosGrupo>> LeerGruposAsync(SqlConnection cn, SqlTransaction? tx, int idPuntoVenta, CancellationToken ct)
    {
        if (idPuntoVenta <= 0 || !await ExisteTablaAsync(cn, tx, ct, "POS_PUNTOVENTA_GRUPO_RUBRO"))
            return [];
        var grupos = (await cn.QueryAsync<(string Id, string Nombre, int? Color)>(new CommandDefinition("""
            SELECT LTRIM(RTRIM(IDGRUPO)), LTRIM(RTRIM(NOMBRE)), COLOR
            FROM dbo.POS_PUNTOVENTA_GRUPO WHERE IDPUNTOVENTA = @Id ORDER BY ORDEN, IDGRUPO;
            """, new { Id = idPuntoVenta }, tx, cancellationToken: ct))).ToList();
        var rubros = (await cn.QueryAsync<(string Grupo, string Rubro)>(new CommandDefinition("""
            SELECT LTRIM(RTRIM(IDGRUPO)), LTRIM(RTRIM(IDRUBRO))
            FROM dbo.POS_PUNTOVENTA_GRUPO_RUBRO WHERE IDPUNTOVENTA = @Id;
            """, new { Id = idPuntoVenta }, tx, cancellationToken: ct))).ToLookup(x => x.Grupo, x => x.Rubro, StringComparer.OrdinalIgnoreCase);
        return grupos.Select(g => new PosGrupo(g.Id, g.Nombre, g.Color, rubros[g.Id].ToList())).ToList();
    }

    private async Task ReemplazarGruposAsync(SqlConnection cn, SqlTransaction tx, int idPuntoVenta, IReadOnlyList<PosGrupo> grupos, CancellationToken ct)
    {
        await cn.ExecuteAsync(new CommandDefinition("""
            DELETE FROM dbo.POS_PUNTOVENTA_GRUPO_RUBRO WHERE IDPUNTOVENTA = @Id;
            DELETE FROM dbo.POS_PUNTOVENTA_GRUPO WHERE IDPUNTOVENTA = @Id;
            """, new { Id = idPuntoVenta }, tx, cancellationToken: ct));
        for (var i = 0; i < grupos.Count; i++)
        {
            var grupo = grupos[i];
            await cn.ExecuteAsync(new CommandDefinition("""
                INSERT INTO dbo.POS_PUNTOVENTA_GRUPO (IDPUNTOVENTA, IDGRUPO, NOMBRE, COLOR, ORDEN, USUARIO)
                VALUES (@Id, @Grupo, @Nombre, @Color, @Orden, @Usuario);
                """, new { Id = idPuntoVenta, Grupo = grupo.Id, grupo.Nombre, grupo.Color, Orden = i, Usuario = UsuarioActual }, tx, cancellationToken: ct));
            foreach (var rubro in grupo.Rubros)
                await cn.ExecuteAsync(new CommandDefinition(
                    "INSERT INTO dbo.POS_PUNTOVENTA_GRUPO_RUBRO (IDPUNTOVENTA, IDRUBRO, IDGRUPO) VALUES (@Id, @Rubro, @Grupo);",
                    new { Id = idPuntoVenta, Rubro = rubro, Grupo = grupo.Id }, tx, cancellationToken: ct));
        }
    }

    private static async Task<bool> ExisteTablaAsync(SqlConnection cn, SqlTransaction? tx, CancellationToken ct, string tabla = "POS_PUNTOVENTA_BOTON")
        => await cn.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT CASE WHEN OBJECT_ID(@Tabla, N'U') IS NULL THEN 0 ELSE 1 END;", new { Tabla = "dbo." + tabla }, tx, cancellationToken: ct)) == 1;

    /// <summary>null = el punto de venta no guardó opciones.</summary>
    private static async Task<PosVistaConfig?> LeerVistaAsync(SqlConnection cn, SqlTransaction? tx, int idPuntoVenta, CancellationToken ct)
    {
        if (idPuntoVenta <= 0 || !await ExisteTablaAsync(cn, tx, ct, "POS_PUNTOVENTA_VISTA"))
            return null;
        var vista = await cn.QuerySingleOrDefaultAsync<PosVistaConfig>(new CommandDefinition("""
            SELECT PRESENTACION AS Presentacion, MOSTRAR_FOTOS AS MostrarFotos, BUSCAR_EN_TODO AS BuscarEnTodo,
                   NAVEGAR_GRUPOS AS NavegarPorGrupos, TOP_PROPIO AS TopPropio, TOP_CAPACIDAD AS TopCapacidad, PANTALLA_INICIAL AS PantallaInicial,
                   COLUMNAS_ARTICULOS AS ColumnasArticulos, COLUMNAS_RUBROS AS ColumnasRubros
            FROM dbo.POS_PUNTOVENTA_VISTA
            WHERE IDPUNTOVENTA = @Id;
            """, new { Id = idPuntoVenta }, tx, cancellationToken: ct));
        return vista?.Normalizada();
    }

    private async Task ReemplazarVistaAsync(SqlConnection cn, SqlTransaction tx, int idPuntoVenta, PosVistaConfig? vista, CancellationToken ct)
    {
        await cn.ExecuteAsync(new CommandDefinition(
            "DELETE FROM dbo.POS_PUNTOVENTA_VISTA WHERE IDPUNTOVENTA = @Id;", new { Id = idPuntoVenta }, tx, cancellationToken: ct));
        if (vista is null)
            return;
        await cn.ExecuteAsync(new CommandDefinition("""
            INSERT INTO dbo.POS_PUNTOVENTA_VISTA
                (IDPUNTOVENTA, PRESENTACION, MOSTRAR_FOTOS, BUSCAR_EN_TODO, NAVEGAR_GRUPOS, TOP_PROPIO, TOP_CAPACIDAD, PANTALLA_INICIAL, COLUMNAS_ARTICULOS, COLUMNAS_RUBROS, USUARIO)
            VALUES
                (@Id, @Presentacion, @MostrarFotos, @BuscarEnTodo, @NavegarPorGrupos, @TopPropio, @TopCapacidad, @PantallaInicial, @ColumnasArticulos, @ColumnasRubros, @Usuario);
            """, new
        {
            Id = idPuntoVenta, vista.Presentacion, vista.MostrarFotos, vista.BuscarEnTodo, vista.NavegarPorGrupos, vista.TopPropio, vista.TopCapacidad,
            vista.PantallaInicial, vista.ColumnasArticulos, vista.ColumnasRubros, Usuario = UsuarioActual
        }, tx, cancellationToken: ct));
    }

    private static async Task<Dictionary<string, int>> LeerColoresAsync(SqlConnection cn, SqlTransaction? tx, int idPuntoVenta, CancellationToken ct)
    {
        if (idPuntoVenta <= 0 || !await ExisteTablaAsync(cn, tx, ct, "POS_PUNTOVENTA_COLOR"))
            return [];
        var filas = await cn.QueryAsync<(string Tipo, string Codigo, int Color)>(new CommandDefinition(
            "SELECT LTRIM(RTRIM(TIPO)), LTRIM(RTRIM(CODIGO)), COLOR FROM dbo.POS_PUNTOVENTA_COLOR WHERE IDPUNTOVENTA = @Id;",
            new { Id = idPuntoVenta }, tx, cancellationToken: ct));
        return filas.GroupBy(x => PosColores.Clave(x.Tipo, x.Codigo)).ToDictionary(g => g.Key, g => g.First().Color);
    }

    private Task InsertarColorAsync(SqlConnection cn, SqlTransaction tx, int idPuntoVenta, string tipo, string codigo, int color, CancellationToken ct)
        => cn.ExecuteAsync(new CommandDefinition("""
            INSERT INTO dbo.POS_PUNTOVENTA_COLOR (IDPUNTOVENTA, TIPO, CODIGO, COLOR, USUARIO)
            VALUES (@Id, @Tipo, @Codigo, @Color, @Usuario);
            """, new { Id = idPuntoVenta, Tipo = tipo, Codigo = codigo, Color = color, Usuario = UsuarioActual }, tx, cancellationToken: ct));

    private string UsuarioActual => appUserSession.CurrentUser?.UserName?.Trim() ?? string.Empty;

    private static async Task ExigirTablaAsync(SqlConnection cn, CancellationToken ct)
    {
        if (!await ExisteTablaAsync(cn, null, ct) || !await ExisteTablaAsync(cn, null, ct, "POS_PUNTOVENTA_VISTA")
            || !await ExisteTablaAsync(cn, null, ct, "POS_PUNTOVENTA_COLOR") || !await ExisteTablaAsync(cn, null, ct, "POS_PUNTOVENTA_GRUPO_RUBRO"))
            throw new InvalidOperationException("La base activa todavía no tiene la actualización de la botonera táctil.");
    }

    private static async Task<Dictionary<string, List<PosBoton>>> LeerAsync(SqlConnection cn, SqlTransaction? tx, int idPuntoVenta, CancellationToken ct)
    {
        if (idPuntoVenta <= 0 || !await ExisteTablaAsync(cn, tx, ct))
            return new(StringComparer.OrdinalIgnoreCase);

        var filas = await cn.QueryAsync<(string Grupo, string Codigo, int? Posicion, bool Agregado)>(new CommandDefinition("""
            SELECT LTRIM(RTRIM(GRUPO)), LTRIM(RTRIM(CODIGO)), POSICION, AGREGADO
            FROM dbo.POS_PUNTOVENTA_BOTON
            WHERE IDPUNTOVENTA = @Id;
            """, new { Id = idPuntoVenta }, tx, cancellationToken: ct));
        return filas.GroupBy(x => x.Grupo, StringComparer.OrdinalIgnoreCase).ToDictionary(
            g => g.Key,
            g => g.Select(x => new PosBoton(x.Codigo, x.Posicion, x.Agregado)).ToList(),
            StringComparer.OrdinalIgnoreCase);
    }

    private async Task InsertarAsync(SqlConnection cn, SqlTransaction tx, int idPuntoVenta, string grupo, IReadOnlyList<PosBoton> filas, CancellationToken ct)
    {
        var usuario = UsuarioActual;
        foreach (var fila in filas)
            await cn.ExecuteAsync(new CommandDefinition("""
                INSERT INTO dbo.POS_PUNTOVENTA_BOTON (IDPUNTOVENTA, GRUPO, CODIGO, POSICION, AGREGADO, USUARIO)
                VALUES (@Id, @Grupo, @Codigo, @Posicion, @Agregado, @Usuario);
                """, new { Id = idPuntoVenta, Grupo = grupo, fila.Codigo, fila.Posicion, fila.Agregado, Usuario = usuario }, tx, cancellationToken: ct));
    }

    private async Task<T> EjecutarAsync<T>(string accion, Func<Task<T>> operacion, string mensaje, CancellationToken ct)
    {
        try
        {
            return await operacion();
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or InvalidOperationException or AppUserFacingException))
        {
            var incidente = await appEvents.LogErrorAsync(ModuleName, accion, ex, mensaje, null, AppEventSeverity.Error, ct);
            throw new AppUserFacingException(mensaje, incidente, ex);
        }
    }
}
