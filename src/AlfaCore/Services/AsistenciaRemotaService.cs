using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;
using System.Data;

namespace AlfaCore.Services;

/// <summary>
/// Tickets &gt; Asistencia remota (fase 1). Lee y graba los equipos de cada cliente en el mismo formato que la Mesa
/// de Ayuda VB6 (ver <see cref="AsistenciaRemotaFormatoLegacy"/>), así los dos programas ven lo mismo. Las claves se
/// guardan además cifradas en ASIS_CREDENCIALES; con <c>ASISREM_CLAVES_SOLO_CIFRADAS = 1</c> dejan de escribirse en
/// texto plano en TA_CONFIGURACION (activar recién cuando el VB6 las lea desde AlfaCore). Las credenciales
/// adicionales (Windows, SQL, router...) viven solo cifradas. Cada vez que alguien ve, copia o usa una clave queda
/// registrado en ASIS_CONEXIONES_LOG.
/// </summary>
public sealed class AsistenciaRemotaService(
    ISessionService sessionService,
    IAppUserSessionService appUserSession,
    IPermissionService permissions,
    IAppEventService appEvents,
    IAsistenciaRemotaCifrado cifrado) : IAsistenciaRemotaService
{
    private const string ModuleName = "AsistenciaRemota";
    public const string ClaveConfigSoloCifradas = "ASISREM_CLAVES_SOLO_CIFRADAS";
    private const string PermisoVerClaves = PermisosWebCatalogo.AsistenciaRemotaClaves;
    private const string PermisoCifrar = PermisosWebCatalogo.AsistenciaRemotaCifrar;
    private const int TopHistorial = 30;

    private string ConnectionString
    {
        get
        {
            var cs = sessionService.GetConnectionString();
            return string.IsNullOrWhiteSpace(cs)
                ? throw new InvalidOperationException("No hay una base activa. Volvé a ingresar.")
                : cs;
        }
    }

    private string Usuario => Recortar(appUserSession.GetCurrentUserName(Environment.UserName), 100);

    // ---------------------------------------------------------------- lectura

    public Task<List<AsistenciaRemotaClienteResumenDto>> BuscarClientesAsync(string? texto, CancellationToken ct = default)
        => LoggedAsync("BuscarClientes", async token =>
        {
            texto = (texto ?? string.Empty).Trim();
            await using var cn = new SqlConnection(ConnectionString);
            const string equipos = """
                OUTER APPLY (SELECT COUNT(*) AS Equipos FROM dbo.TA_CONFIGURACION k WITH (NOLOCK)
                             WHERE k.CLAVE = N'CONNTEXTRTF_' + LTRIM(RTRIM(c.CODIGO))) e
                """;
            string sql;
            if (texto.Length == 0)
            {
                sql = $"""
                    SELECT TOP (30) LTRIM(RTRIM(c.CODIGO)) AS Codigo, ISNULL(c.RAZON_SOCIAL, N'') AS RazonSocial,
                           ISNULL(c.CONTACTO, N'') AS Contacto, e.Equipos
                    FROM dbo.VT_CLIENTES c
                    INNER JOIN (SELECT LTRIM(RTRIM(CUENTA)) AS Cuenta, MAX(FECHA) AS Ultima
                                FROM dbo.V_MV_CPTE WITH (NOLOCK)
                                WHERE TC = N'OT' AND FECHA >= DATEADD(day, -30, GETDATE())
                                GROUP BY LTRIM(RTRIM(CUENTA))) ot ON ot.Cuenta = LTRIM(RTRIM(c.CODIGO))
                    {equipos}
                    WHERE e.Equipos > 0
                    ORDER BY ot.Ultima DESC;
                    """;
            }
            else
            {
                sql = $"""
                    SELECT TOP (50) LTRIM(RTRIM(c.CODIGO)) AS Codigo, ISNULL(c.RAZON_SOCIAL, N'') AS RazonSocial,
                           ISNULL(c.CONTACTO, N'') AS Contacto, e.Equipos
                    FROM dbo.VT_CLIENTES c
                    {equipos}
                    WHERE ISNULL(c.Dada_De_Baja, 0) = 0
                      AND (c.RAZON_SOCIAL LIKE @Like OR LTRIM(RTRIM(c.CODIGO)) = @Texto OR c.CONTACTO LIKE @Like)
                    ORDER BY CASE WHEN e.Equipos > 0 THEN 0 ELSE 1 END, c.RAZON_SOCIAL;
                    """;
            }

            var filas = await cn.QueryAsync<AsistenciaRemotaClienteResumenDto>(new CommandDefinition(sql,
                new { Texto = texto, Like = "%" + EscaparLike(texto) + "%" }, cancellationToken: token));
            return filas.ToList();
        }, "No se pudieron buscar los clientes.", ct);

    public Task<AsistenciaRemotaClienteDto?> GetClienteAsync(string codigo, CancellationToken ct = default)
        => LoggedAsync("GetCliente", async token =>
        {
            var cuenta = NormalizarCuenta(codigo);
            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);

            var cliente = await cn.QuerySingleOrDefaultAsync<AsistenciaRemotaClienteDto>(new CommandDefinition("""
                SELECT TOP (1) LTRIM(RTRIM(CODIGO)) AS Codigo, ISNULL(RAZON_SOCIAL, N'') AS RazonSocial,
                       ISNULL(CONTACTO, N'') AS Contacto, ISNULL(TELEFONO, N'') AS Telefono,
                       ISNULL(FAX, N'') AS Celular, ISNULL(MAIL, N'') AS Mail
                FROM dbo.VT_CLIENTES WHERE LTRIM(RTRIM(CODIGO)) = @Cuenta;
                """, new { Cuenta = cuenta }, cancellationToken: token));
            if (cliente is null)
                return null;

            var datos = await LeerDatosLegacyAsync(cn, null, cuenta, token);
            cliente.RutaDocumentos = datos.RutaDocumentos;
            var credenciales = await LeerCredencialesAsync(cn, cuenta, token);
            cliente.Equipos = ArmarEquipos(datos, credenciales);
            return cliente;
        }, "No se pudo leer la información del cliente.", ct);

    public Task<List<AsistenciaRemotaHistorialDto>> GetHistorialAsync(string codigo, string equipo, CancellationToken ct = default)
        => LoggedAsync("GetHistorial", async token =>
        {
            var cuenta = NormalizarCuenta(codigo);
            await using var cn = new SqlConnection(ConnectionString);
            // Igual que la Mesa de Ayuda: las OT del cliente con MATRICULA = nombre de la conexión.
            const string sql = """
                SELECT TOP (@Top) a.FechaEstInicio AS Fecha, LTRIM(RTRIM(a.IDCOMPROBANTE)) AS IdComprobante,
                       ISNULL(a.DescripcionAdicional, N'') AS Detalle, ISNULL(a.DESCRIPCION, N'') AS Asunto,
                       ISNULL(t.Nombre, ISNULL(a.IdTecnico, N'')) AS Tecnico,
                       ISNULL((SELECT TOP (1) CAST(s.OBSERVACIONES AS nvarchar(200)) FROM dbo.V_MV_STATUS s WITH (NOLOCK)
                               WHERE s.IdComprobante = a.IDCOMPROBANTE AND s.TC = N'OT' ORDER BY s.FechaHora DESC), N'') AS Estado
                FROM dbo.V_MV_CPTETAREAS a WITH (NOLOCK)
                INNER JOIN dbo.V_MV_CPTE b WITH (NOLOCK) ON a.TC = b.TC AND a.IDCOMPROBANTE = b.IDCOMPROBANTE
                LEFT JOIN dbo.V_TA_TECNICOS t ON a.IdTecnico = t.IdTecnico
                WHERE b.TC = N'OT' AND b.CUENTA = @Cuenta AND LTRIM(RTRIM(b.MATRICULA)) = @Equipo
                ORDER BY a.FechaEstInicio DESC, a.IDCOMPROBANTE DESC;
                """;
            var filas = (await cn.QueryAsync<AsistenciaRemotaHistorialDto>(new CommandDefinition(sql,
                new { Top = TopHistorial, Cuenta = cuenta, Equipo = (equipo ?? string.Empty).Trim() }, cancellationToken: token))).ToList();
            foreach (var f in filas)
                f.Detalle = Recortar(TextoEnriquecidoCompat.NormalizarComoTextoPlano(f.Detalle), 300);
            return filas;
        }, "No se pudo leer el historial de conexiones.", ct);

    public Task<List<AsistenciaRemotaRegistroDto>> GetRegistroAsync(string codigo, string equipo, CancellationToken ct = default)
        => LoggedAsync("GetRegistro", async token =>
        {
            await using var cn = new SqlConnection(ConnectionString);
            if (!await ExisteTablaAsync(cn, "ASIS_CONEXIONES_LOG", token))
                return [];
            var filas = await cn.QueryAsync<AsistenciaRemotaRegistroDto>(new CommandDefinition("""
                SELECT TOP (30) FechaHora, Usuario, Accion, Programa, Detalle
                FROM dbo.ASIS_CONEXIONES_LOG
                WHERE Cuenta = @Cuenta AND Equipo = @Equipo
                ORDER BY FechaHora DESC, IdLog DESC;
                """, new { Cuenta = NormalizarCuenta(codigo), Equipo = (equipo ?? string.Empty).Trim() }, cancellationToken: token));
            return filas.ToList();
        }, "No se pudo leer el registro de conexiones.", ct);

    // ---------------------------------------------------------------- claves

    public Task<string> ObtenerClaveAsync(string codigo, string equipo, string programa, string accion, int? idTicket = null, CancellationToken ct = default)
        => LoggedAsync("ObtenerClave", async token =>
        {
            await ExigirAsync(PermisoVerClaves, "No tenés permiso para ver las claves de asistencia remota.", token);
            var cuenta = NormalizarCuenta(codigo);
            equipo = (equipo ?? string.Empty).Trim();
            if (!AsistenciaRemotaProgramas.ConClave.Contains(programa))
                throw new InvalidOperationException("Programa de conexión inválido.");

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);

            var clave = string.Empty;
            InvalidOperationException? errorDescifrado = null;
            if (await ExisteTablaAsync(cn, "ASIS_CREDENCIALES", token))
            {
                var cifrada = await cn.QueryFirstOrDefaultAsync<string>(new CommandDefinition("""
                    SELECT TOP (1) ClaveCifrada FROM dbo.ASIS_CREDENCIALES
                    WHERE Cuenta = @Cuenta AND Equipo = @Equipo AND Tipo = @Tipo AND Activo = 1
                    ORDER BY IdCredencial DESC;
                    """, new { Cuenta = cuenta, Equipo = equipo, Tipo = programa }, cancellationToken: token));
                if (!string.IsNullOrEmpty(cifrada))
                {
                    try
                    {
                        clave = Descifrar(cifrada);
                    }
                    catch (InvalidOperationException ex)
                    {
                        // Llaves de otro servidor: si la Mesa de Ayuda todavía la tiene en su formato, se usa esa.
                        errorDescifrado = ex;
                    }
                }
            }

            if (clave.Length == 0)
            {
                var datos = await LeerDatosLegacyAsync(cn, null, cuenta, token);
                var linea = datos.Lineas.FirstOrDefault(l => AsistenciaRemotaFormatoLegacy.MismoNombre(l.Nombre, equipo));
                clave = programa switch
                {
                    AsistenciaRemotaProgramas.AnyDesk => linea?.AnyDeskClave,
                    AsistenciaRemotaProgramas.TeamViewer => linea?.TeamViewerClave,
                    AsistenciaRemotaProgramas.RustDesk => linea?.RustDeskClave,
                    _ => null
                } ?? string.Empty;
                if (clave.Length == 0 && errorDescifrado is not null)
                    throw errorDescifrado;
            }

            await RegistrarAsync(cn, null, cuenta, equipo, NormalizarAccion(accion), programa, idTicket, string.Empty, token);
            return clave;
        }, "No se pudo obtener la clave.", ct);

    public Task<string> ObtenerClaveCredencialAsync(string codigo, int idCredencial, string accion, CancellationToken ct = default)
        => LoggedAsync("ObtenerClaveCredencial", async token =>
        {
            await ExigirAsync(PermisoVerClaves, "No tenés permiso para ver las claves de asistencia remota.", token);
            var cuenta = NormalizarCuenta(codigo);
            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            var fila = await cn.QuerySingleOrDefaultAsync<(string Equipo, string Descripcion, string? ClaveCifrada)>(new CommandDefinition("""
                SELECT Equipo, Descripcion, ClaveCifrada FROM dbo.ASIS_CREDENCIALES
                WHERE IdCredencial = @Id AND Cuenta = @Cuenta AND Activo = 1;
                """, new { Id = idCredencial, Cuenta = cuenta }, cancellationToken: token));
            if (fila.Equipo is null)
                throw new InvalidOperationException("La credencial ya no existe.");
            var clave = string.IsNullOrEmpty(fila.ClaveCifrada) ? string.Empty : Descifrar(fila.ClaveCifrada);
            await RegistrarAsync(cn, null, cuenta, fila.Equipo, NormalizarAccion(accion), AsistenciaRemotaProgramas.Otra, null,
                Recortar(fila.Descripcion, 300), token);
            return clave;
        }, "No se pudo obtener la clave.", ct);

    public Task RegistrarConexionAsync(string codigo, string equipo, string programa, int? idTicket = null, CancellationToken ct = default)
        => LoggedAsync("RegistrarConexion", async token =>
        {
            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            await RegistrarAsync(cn, null, NormalizarCuenta(codigo), (equipo ?? string.Empty).Trim(), AsistenciaRemotaAcciones.Conectar,
                AsistenciaRemotaProgramas.EsValido(programa) ? programa : string.Empty, idTicket, string.Empty, token);
            return true;
        }, "No se pudo registrar la conexión.", ct);

    // ---------------------------------------------------------------- grabación

    public Task GuardarEquipoAsync(string codigo, AsistenciaRemotaEquipoEdicion edicion, CancellationToken ct = default)
        => LoggedAsync("GuardarEquipo", async token =>
        {
            var cuenta = NormalizarCuenta(codigo);
            var nombre = (edicion.Nombre ?? string.Empty).Trim();
            var original = (edicion.NombreOriginal ?? string.Empty).Trim();
            var esNuevo = original.Length == 0;
            ValidarEquipo(edicion, nombre, original);

            var tocaClaves = edicion.ClaveAnyDesk is not null || edicion.ClaveTeamViewer is not null || edicion.ClaveRustDesk is not null;
            if (tocaClaves)
                await ExigirAsync(PermisoVerClaves, "No tenés permiso para cambiar claves de asistencia remota.", token);

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            var hayAlmacen = await ExisteTablaAsync(cn, "ASIS_CREDENCIALES", token);
            var soloCifradas = await LeerSoloCifradasAsync(cn, token);
            if (tocaClaves && soloCifradas && !(hayAlmacen && cifrado.Disponible))
                throw new InvalidOperationException("El cifrado de claves no está disponible en este servidor; no se puede grabar la clave.");

            await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
            // UPDLOCK sobre las filas del cliente: dos personas grabando a la vez ya no se pisan (antes el VB6 reescribía
            // todo el texto del cliente con lo que tenía en pantalla).
            var datos = await LeerDatosLegacyAsync(cn, tx, cuenta, token, bloquear: true);
            var existentes = datos.Nombres();
            if (esNuevo && existentes.Any(n => AsistenciaRemotaFormatoLegacy.MismoNombre(n, nombre)))
                throw new InvalidOperationException($"El cliente ya tiene un equipo llamado «{nombre}».");
            if (!esNuevo && !existentes.Any(n => AsistenciaRemotaFormatoLegacy.MismoNombre(n, original)))
                throw new InvalidOperationException("El equipo ya no existe (alguien lo borró o renombró). Recargá el cliente.");

            var anterior = datos.Lineas.FirstOrDefault(l => AsistenciaRemotaFormatoLegacy.MismoNombre(l.Nombre, esNuevo ? nombre : original))
                           ?? new AsistenciaRemotaFormatoLegacy.Linea();

            string ClaveLegacy(string? nueva, string vieja) => soloCifradas ? string.Empty : (nueva ?? vieja);
            var linea = new AsistenciaRemotaFormatoLegacy.Linea
            {
                Nombre = nombre,
                TeamViewerId = edicion.TeamViewerId?.Trim() ?? string.Empty,
                TeamViewerClave = ClaveLegacy(edicion.ClaveTeamViewer, anterior.TeamViewerClave),
                AnyDeskId = edicion.AnyDeskId?.Trim() ?? string.Empty,
                AnyDeskClave = ClaveLegacy(edicion.ClaveAnyDesk, anterior.AnyDeskClave),
                RustDeskId = edicion.RustDeskId?.Trim() ?? string.Empty,
                RustDeskClave = ClaveLegacy(edicion.ClaveRustDesk, anterior.RustDeskClave),
                EscritorioRemoto = edicion.EscritorioRemoto?.Trim() ?? string.Empty
            };

            var nombreCuenta = await LeerNombreCuentaAsync(cn, tx, cuenta, token);
            var ahora = DateTime.Now;

            await GrabarConfigAsync(cn, tx, "CONN_" + cuenta, "DATOS", nombreCuenta,
                AsistenciaRemotaFormatoLegacy.ReemplazarConexion(datos.Conexiones, original, linea), ahora, token);

            var notasTexto = edicion.NotasModificadas || esNuevo
                ? edicion.Notas ?? string.Empty
                : TextoEnriquecidoCompat.NormalizarComoTextoPlano(datos.NotasRtf.GetValueOrDefault(original) ?? datos.NotasTexto.GetValueOrDefault(original) ?? string.Empty);
            await GrabarConfigAsync(cn, tx, "CONNTEXT_" + cuenta, "DATOS", nombreCuenta,
                AsistenciaRemotaFormatoLegacy.ReemplazarNotas(datos.NotasTextoCrudo, original, nombre, notasTexto), ahora, token);

            if (edicion.NotasModificadas || esNuevo || !datos.NotasRtf.ContainsKey(original))
                await GrabarConfigAsync(cn, tx, "CONNTEXTRTF_" + cuenta, nombre, nombreCuenta,
                    AsistenciaRemotaFormatoLegacy.TextoARtf(notasTexto), ahora, token);

            if (edicion.EsServidorPrincipal)
            {
                var servidor = string.IsNullOrWhiteSpace(edicion.NombreServidor) ? "SERVER" : edicion.NombreServidor.Trim();
                await GrabarConfigAsync(cn, tx, cuenta + "_NOMBRESERVER", nombre, Recortar($"{servidor} | {nombre}", 1000), null, ahora, token);
            }
            else
            {
                await cn.ExecuteAsync(new CommandDefinition(
                    "DELETE dbo.TA_CONFIGURACION WHERE CLAVE = @Clave AND GRUPO = @Grupo;",
                    new { Clave = cuenta + "_NOMBRESERVER", Grupo = nombre }, tx, cancellationToken: token));
            }

            var cifradas = 0;
            if (hayAlmacen && cifrado.Disponible)
            {
                cifradas += await GuardarClaveProgramaAsync(cn, tx, cuenta, nombre, AsistenciaRemotaProgramas.AnyDesk, linea.AnyDeskId, edicion.ClaveAnyDesk, token);
                cifradas += await GuardarClaveProgramaAsync(cn, tx, cuenta, nombre, AsistenciaRemotaProgramas.TeamViewer, linea.TeamViewerId, edicion.ClaveTeamViewer, token);
                cifradas += await GuardarClaveProgramaAsync(cn, tx, cuenta, nombre, AsistenciaRemotaProgramas.RustDesk, linea.RustDeskId, edicion.ClaveRustDesk, token);
            }

            await RegistrarAsync(cn, tx, cuenta, nombre, AsistenciaRemotaAcciones.Grabar, string.Empty, null,
                esNuevo ? "Alta del equipo" : (cifradas > 0 ? "Modificación (claves cambiadas)" : "Modificación"), token);
            await tx.CommitAsync(token);
            return true;
        }, "No se pudo grabar el equipo.", ct);

    public async Task AsignarIdAnyDeskAsync(string codigo, string equipo, string anyDeskId, CancellationToken ct = default)
    {
        var id = AsistenciaRemotaConector.SoloId(anyDeskId);
        if (id.Length == 0)
            throw new InvalidOperationException("Falta el ID de AnyDesk.");
        var nombre = (equipo ?? string.Empty).Trim();
        var cliente = await GetClienteAsync(codigo, ct) ?? throw new InvalidOperationException("No se encontró el cliente.");
        var existente = cliente.Equipos.FirstOrDefault(e => AsistenciaRemotaFormatoLegacy.MismoNombre(e.Nombre, nombre));
        var edicion = existente is null
            ? new AsistenciaRemotaEquipoEdicion { Nombre = nombre, AnyDeskId = id }
            : new AsistenciaRemotaEquipoEdicion
            {
                NombreOriginal = existente.Nombre,
                Nombre = existente.Nombre,
                EsServidorPrincipal = existente.EsServidorPrincipal,
                NombreServidor = existente.NombreServidor,
                TeamViewerId = existente.TeamViewerId,
                AnyDeskId = id,
                RustDeskId = existente.RustDeskId,
                EscritorioRemoto = existente.EscritorioRemoto
            };
        await GuardarEquipoAsync(codigo, edicion, ct);
    }

    public Task GuardarCredencialAsync(string codigo, string equipo, AsistenciaRemotaCredencialEdicion edicion, CancellationToken ct = default)
        => LoggedAsync("GuardarCredencial", async token =>
        {
            await ExigirAsync(PermisoVerClaves, "No tenés permiso para cargar claves de asistencia remota.", token);
            if (!cifrado.Disponible)
                throw new InvalidOperationException("El cifrado de claves no está disponible en este servidor.");
            var cuenta = NormalizarCuenta(codigo);
            equipo = (equipo ?? string.Empty).Trim();
            var descripcion = (edicion.Descripcion ?? string.Empty).Trim();
            if (descripcion.Length == 0)
                throw new InvalidOperationException("Poné una descripción (por ejemplo: Usuario de Windows, SQL sa, Router).");
            if (edicion.IdCredencial <= 0 && string.IsNullOrEmpty(edicion.Clave))
                throw new InvalidOperationException("Cargá la clave.");

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            await ExigirTablasAsync(cn, token);
            var usuario = Usuario;
            if (edicion.IdCredencial <= 0)
            {
                await cn.ExecuteAsync(new CommandDefinition("""
                    INSERT dbo.ASIS_CREDENCIALES (Cuenta, Equipo, Tipo, Descripcion, Usuario, ClaveCifrada, Activo, FechaAlta, UsuarioAlta)
                    VALUES (@Cuenta, @Equipo, N'OTRA', @Descripcion, @Usu, @Clave, 1, GETDATE(), @UsuarioAlta);
                    """, new
                {
                    Cuenta = cuenta, Equipo = equipo, Descripcion = Recortar(descripcion, 100),
                    Usu = Recortar(edicion.Usuario?.Trim() ?? string.Empty, 150),
                    Clave = cifrado.Cifrar(edicion.Clave!), UsuarioAlta = usuario
                }, cancellationToken: token));
            }
            else
            {
                var filas = await cn.ExecuteAsync(new CommandDefinition("""
                    UPDATE dbo.ASIS_CREDENCIALES
                    SET Descripcion = @Descripcion, Usuario = @Usu,
                        ClaveCifrada = CASE WHEN @CambiaClave = 1 THEN @Clave ELSE ClaveCifrada END,
                        FechaModificacion = GETDATE(), UsuarioModificacion = @UsuarioMod
                    WHERE IdCredencial = @Id AND Cuenta = @Cuenta AND Tipo = N'OTRA' AND Activo = 1;
                    """, new
                {
                    Id = edicion.IdCredencial, Cuenta = cuenta, Descripcion = Recortar(descripcion, 100),
                    Usu = Recortar(edicion.Usuario?.Trim() ?? string.Empty, 150),
                    CambiaClave = edicion.Clave is null ? 0 : 1,
                    Clave = edicion.Clave is null ? null : cifrado.Cifrar(edicion.Clave), UsuarioMod = usuario
                }, cancellationToken: token));
                if (filas == 0)
                    throw new InvalidOperationException("La credencial ya no existe.");
            }

            await RegistrarAsync(cn, null, cuenta, equipo, AsistenciaRemotaAcciones.Grabar, AsistenciaRemotaProgramas.Otra, null,
                Recortar("Credencial: " + descripcion, 300), token);
            return true;
        }, "No se pudo grabar la credencial.", ct);

    public Task BorrarCredencialAsync(string codigo, int idCredencial, CancellationToken ct = default)
        => LoggedAsync("BorrarCredencial", async token =>
        {
            await ExigirAsync(PermisoVerClaves, "No tenés permiso para borrar claves de asistencia remota.", token);
            var cuenta = NormalizarCuenta(codigo);
            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            await ExigirTablasAsync(cn, token);
            var fila = await cn.QuerySingleOrDefaultAsync<(string Equipo, string Descripcion)>(new CommandDefinition("""
                UPDATE dbo.ASIS_CREDENCIALES SET Activo = 0, FechaModificacion = GETDATE(), UsuarioModificacion = @Usuario
                OUTPUT inserted.Equipo, inserted.Descripcion
                WHERE IdCredencial = @Id AND Cuenta = @Cuenta AND Tipo = N'OTRA' AND Activo = 1;
                """, new { Id = idCredencial, Cuenta = cuenta, Usuario }, cancellationToken: token));
            if (fila.Equipo is not null)
                await RegistrarAsync(cn, null, cuenta, fila.Equipo, AsistenciaRemotaAcciones.Grabar, AsistenciaRemotaProgramas.Otra, null,
                    Recortar("Credencial borrada: " + fila.Descripcion, 300), token);
            return true;
        }, "No se pudo borrar la credencial.", ct);

    public Task<AsistenciaRemotaCifradoResultado> CifrarClavesExistentesAsync(CancellationToken ct = default)
        => LoggedAsync("CifrarClavesExistentes", async token =>
        {
            if (!await PuedeCifrarAsync(token))
                throw new InvalidOperationException("No tenés permiso para cifrar las claves de asistencia remota.");
            if (!cifrado.Disponible)
                throw new InvalidOperationException("El cifrado de claves no está disponible en este servidor: las llaves de AlfaCore no se guardan en disco.");

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            await ExigirTablasAsync(cn, token);
            var soloCifradas = await LeerSoloCifradasAsync(cn, token);
            var resultado = new AsistenciaRemotaCifradoResultado { QuitadasDelFormatoViejo = soloCifradas };

            var cuentas = (await cn.QueryAsync<string>(new CommandDefinition(
                "SELECT SUBSTRING(CLAVE, 6, 50) FROM dbo.TA_CONFIGURACION WHERE CLAVE LIKE N'CONN[_]%' AND ValorAux IS NOT NULL;",
                cancellationToken: token))).Select(c => c.Trim()).Where(c => c.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

            foreach (var cuenta in cuentas)
            {
                token.ThrowIfCancellationRequested();
                await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(token);
                var datos = await LeerDatosLegacyAsync(cn, tx, cuenta, token, bloquear: true);
                var activas = (await cn.QueryAsync<(string Equipo, string Tipo)>(new CommandDefinition("""
                    SELECT Equipo, Tipo FROM dbo.ASIS_CREDENCIALES WHERE Cuenta = @Cuenta AND Activo = 1 AND Tipo <> N'OTRA';
                    """, new { Cuenta = cuenta }, tx, cancellationToken: token)))
                    .Select(x => (x.Equipo.Trim().ToUpperInvariant(), x.Tipo)).ToHashSet();

                var nuevas = 0;
                var lineasConClave = 0;
                foreach (var l in datos.Lineas)
                {
                    foreach (var (programa, id, clave) in new[]
                             {
                                 (AsistenciaRemotaProgramas.AnyDesk, l.AnyDeskId, l.AnyDeskClave),
                                 (AsistenciaRemotaProgramas.TeamViewer, l.TeamViewerId, l.TeamViewerClave),
                                 (AsistenciaRemotaProgramas.RustDesk, l.RustDeskId, l.RustDeskClave)
                             })
                    {
                        if (string.IsNullOrEmpty(clave))
                            continue;
                        lineasConClave++;
                        if (activas.Contains((l.Nombre.Trim().ToUpperInvariant(), programa)))
                        {
                            resultado.YaCifradas++;
                            continue;
                        }

                        await InsertarClaveProgramaAsync(cn, tx, cuenta, l.Nombre, programa, id, clave, token);
                        activas.Add((l.Nombre.Trim().ToUpperInvariant(), programa));
                        nuevas++;
                    }
                }

                if (soloCifradas && lineasConClave > 0)
                {
                    var texto = datos.Conexiones;
                    foreach (var l in datos.Lineas.Where(x => x.AnyDeskClave.Length + x.TeamViewerClave.Length + x.RustDeskClave.Length > 0))
                    {
                        var sinClaves = new AsistenciaRemotaFormatoLegacy.Linea
                        {
                            Nombre = l.Nombre, TeamViewerId = l.TeamViewerId, AnyDeskId = l.AnyDeskId,
                            RustDeskId = l.RustDeskId, EscritorioRemoto = l.EscritorioRemoto
                        };
                        texto = AsistenciaRemotaFormatoLegacy.ReemplazarConexion(texto, l.Nombre, sinClaves);
                    }

                    await cn.ExecuteAsync(new CommandDefinition("""
                        UPDATE dbo.TA_CONFIGURACION SET ValorAux = @ValorAux, FechaHora_Modificacion = GETDATE()
                        WHERE CLAVE = @Clave;
                        """, new { Clave = "CONN_" + cuenta, ValorAux = new DbString { Value = texto, IsAnsi = false, Length = -1 } }, tx, cancellationToken: token));
                }

                if (nuevas > 0)
                {
                    resultado.Clientes++;
                    resultado.ClavesCifradas += nuevas;
                    await RegistrarAsync(cn, tx, cuenta, string.Empty, AsistenciaRemotaAcciones.Cifrar, string.Empty, null,
                        $"{nuevas} clave(s) pasadas al almacén cifrado", token);
                }

                await tx.CommitAsync(token);
            }

            return resultado;
        }, "No se pudieron cifrar las claves.", ct);

    public Task<AsistenciaRemotaPermisos> GetPermisosAsync(CancellationToken ct = default)
        => LoggedAsync("GetPermisos", async token =>
        {
            var ver = await permissions.HasAccessAsync(PermisoVerClaves, token);
            var cifrar = await PuedeCifrarAsync(token);
            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            var almacen = await ExisteTablaAsync(cn, "ASIS_CREDENCIALES", token);
            return new AsistenciaRemotaPermisos(ver, cifrar, almacen && cifrado.Disponible, await LeerSoloCifradasAsync(cn, token));
        }, "No se pudieron leer los permisos.", ct);

    // ---------------------------------------------------------------- formato VB6

    private sealed class DatosLegacy
    {
        public string Conexiones { get; set; } = string.Empty;
        public List<AsistenciaRemotaFormatoLegacy.Linea> Lineas { get; set; } = [];
        public string NotasTextoCrudo { get; set; } = string.Empty;
        public Dictionary<string, string> NotasTexto { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> NotasRtf { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> OrdenRtf { get; set; } = [];
        public Dictionary<string, string> Servidores { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public string RutaDocumentos { get; set; } = string.Empty;

        public List<string> Nombres()
        {
            var nombres = new List<string>(OrdenRtf);
            foreach (var l in Lineas)
                if (!nombres.Any(n => AsistenciaRemotaFormatoLegacy.MismoNombre(n, l.Nombre)))
                    nombres.Add(l.Nombre);
            return nombres;
        }
    }

    private static async Task<DatosLegacy> LeerDatosLegacyAsync(SqlConnection cn, SqlTransaction? tx, string cuenta, CancellationToken ct, bool bloquear = false)
    {
        var hint = bloquear ? "WITH (UPDLOCK, HOLDLOCK)" : "WITH (NOLOCK)";
        var sql = $"""
            SELECT UPPER(LTRIM(RTRIM(CLAVE))) AS Clave, LTRIM(RTRIM(ISNULL(GRUPO, N''))) AS Grupo, ISNULL(VALOR, N'') AS Valor,
                   CAST(ValorAux AS nvarchar(max)) AS ValorAux
            FROM dbo.TA_CONFIGURACION {hint}
            WHERE CLAVE IN (@Conn, @Text, @Ruta) OR CLAVE = @Rtf OR CLAVE = @Server
            ORDER BY ID;
            """;
        var filas = await cn.QueryAsync<(string Clave, string Grupo, string Valor, string? ValorAux)>(new CommandDefinition(sql, new
        {
            Conn = "CONN_" + cuenta,
            Text = "CONNTEXT_" + cuenta,
            Ruta = "RUTA_DOCUMENTOS_" + cuenta,
            Rtf = "CONNTEXTRTF_" + cuenta,
            Server = cuenta + "_NOMBRESERVER"
        }, tx, cancellationToken: ct));

        var datos = new DatosLegacy();
        var claveConn = ("CONN_" + cuenta).ToUpperInvariant();
        var claveText = ("CONNTEXT_" + cuenta).ToUpperInvariant();
        var claveRtf = ("CONNTEXTRTF_" + cuenta).ToUpperInvariant();
        var claveServer = (cuenta + "_NOMBRESERVER").ToUpperInvariant();
        foreach (var f in filas)
        {
            if (f.Clave == claveConn)
                datos.Conexiones = f.ValorAux ?? string.Empty;
            else if (f.Clave == claveText)
                datos.NotasTextoCrudo = f.ValorAux ?? string.Empty;
            else if (f.Clave == claveRtf && f.Grupo.Length > 0)
            {
                if (!datos.NotasRtf.ContainsKey(f.Grupo))
                    datos.OrdenRtf.Add(f.Grupo);
                datos.NotasRtf[f.Grupo] = f.ValorAux ?? string.Empty;
            }
            else if (f.Clave == claveServer && f.Grupo.Length > 0 && !string.Equals(f.Grupo, "DATOS", StringComparison.OrdinalIgnoreCase))
                datos.Servidores[f.Grupo] = AsistenciaRemotaFormatoLegacy.NombreServidorDesdeValor(f.Valor);
            else if (f.Clave.StartsWith("RUTA_DOCUMENTOS_", StringComparison.Ordinal))
                datos.RutaDocumentos = f.Valor.Trim();
        }

        datos.Lineas = AsistenciaRemotaFormatoLegacy.LeerConexiones(datos.Conexiones);
        datos.NotasTexto = AsistenciaRemotaFormatoLegacy.LeerNotas(datos.NotasTextoCrudo);
        datos.OrdenRtf.Sort(StringComparer.OrdinalIgnoreCase);
        return datos;
    }

    private static List<AsistenciaRemotaEquipoDto> ArmarEquipos(DatosLegacy datos, List<CredencialFila> credenciales)
    {
        var equipos = new List<AsistenciaRemotaEquipoDto>();
        foreach (var nombre in datos.Nombres())
        {
            var linea = datos.Lineas.FirstOrDefault(l => AsistenciaRemotaFormatoLegacy.MismoNombre(l.Nombre, nombre)) ?? new AsistenciaRemotaFormatoLegacy.Linea();
            var propias = credenciales.Where(c => AsistenciaRemotaFormatoLegacy.MismoNombre(c.Equipo, nombre)).ToList();
            bool Cifrada(string programa) => propias.Any(c => c.Tipo == programa && c.TieneClave);

            var notasCrudas = datos.NotasRtf.GetValueOrDefault(nombre) ?? datos.NotasTexto.GetValueOrDefault(nombre) ?? string.Empty;
            equipos.Add(new AsistenciaRemotaEquipoDto
            {
                Nombre = nombre,
                EsServidorPrincipal = datos.Servidores.ContainsKey(nombre),
                NombreServidor = datos.Servidores.GetValueOrDefault(nombre) ?? string.Empty,
                TeamViewerId = linea.TeamViewerId,
                AnyDeskId = linea.AnyDeskId,
                RustDeskId = linea.RustDeskId,
                EscritorioRemoto = linea.EscritorioRemoto,
                TieneClaveTeamViewer = linea.TeamViewerClave.Length > 0 || Cifrada(AsistenciaRemotaProgramas.TeamViewer),
                TieneClaveAnyDesk = linea.AnyDeskClave.Length > 0 || Cifrada(AsistenciaRemotaProgramas.AnyDesk),
                TieneClaveRustDesk = linea.RustDeskClave.Length > 0 || Cifrada(AsistenciaRemotaProgramas.RustDesk),
                ClavesCifradas = AsistenciaRemotaProgramas.ConClave.Where(Cifrada).ToList(),
                Notas = TextoEnriquecidoCompat.NormalizarComoTextoPlano(notasCrudas),
                NotasConFormato = TextoEnriquecidoCompat.EsRtf(notasCrudas),
                Credenciales = propias.Where(c => c.Tipo == AsistenciaRemotaProgramas.Otra)
                    .Select(c => new AsistenciaRemotaCredencialDto
                    {
                        IdCredencial = c.IdCredencial, Descripcion = c.Descripcion, Usuario = c.Usuario, TieneClave = c.TieneClave
                    }).ToList()
            });
        }

        return equipos;
    }

    private sealed class CredencialFila
    {
        public int IdCredencial { get; set; }
        public string Equipo { get; set; } = string.Empty;
        public string Tipo { get; set; } = string.Empty;
        public string Descripcion { get; set; } = string.Empty;
        public string Usuario { get; set; } = string.Empty;
        public bool TieneClave { get; set; }
    }

    private static async Task<List<CredencialFila>> LeerCredencialesAsync(SqlConnection cn, string cuenta, CancellationToken ct)
    {
        if (!await ExisteTablaAsync(cn, "ASIS_CREDENCIALES", ct))
            return [];
        var filas = await cn.QueryAsync<CredencialFila>(new CommandDefinition("""
            SELECT IdCredencial, LTRIM(RTRIM(Equipo)) AS Equipo, Tipo, Descripcion, Usuario,
                   CAST(CASE WHEN ISNULL(DATALENGTH(ClaveCifrada), 0) > 0 THEN 1 ELSE 0 END AS bit) AS TieneClave
            FROM dbo.ASIS_CREDENCIALES
            WHERE Cuenta = @Cuenta AND Activo = 1
            ORDER BY Descripcion, IdCredencial;
            """, new { Cuenta = cuenta }, cancellationToken: ct));
        return filas.ToList();
    }

    /// <summary>Clave nueva (o borrada) de un programa: da de baja la anterior y guarda la nueva cifrada.</summary>
    private async Task<int> GuardarClaveProgramaAsync(SqlConnection cn, SqlTransaction tx, string cuenta, string equipo, string programa,
        string id, string? clave, CancellationToken ct)
    {
        if (clave is null)
        {
            // La clave no cambió: si cambió el ID, se actualiza en la fila cifrada.
            await cn.ExecuteAsync(new CommandDefinition("""
                UPDATE dbo.ASIS_CREDENCIALES SET Usuario = @Id
                WHERE Cuenta = @Cuenta AND Equipo = @Equipo AND Tipo = @Tipo AND Activo = 1 AND Usuario <> @Id;
                """, new { Cuenta = cuenta, Equipo = equipo, Tipo = programa, Id = Recortar(id, 150) }, tx, cancellationToken: ct));
            return 0;
        }

        await cn.ExecuteAsync(new CommandDefinition("""
            UPDATE dbo.ASIS_CREDENCIALES SET Activo = 0, FechaModificacion = GETDATE(), UsuarioModificacion = @Usuario
            WHERE Cuenta = @Cuenta AND Equipo = @Equipo AND Tipo = @Tipo AND Activo = 1;
            """, new { Cuenta = cuenta, Equipo = equipo, Tipo = programa, Usuario }, tx, cancellationToken: ct));
        if (clave.Length > 0)
            await InsertarClaveProgramaAsync(cn, tx, cuenta, equipo, programa, id, clave, ct);
        return 1;
    }

    private async Task InsertarClaveProgramaAsync(SqlConnection cn, SqlTransaction tx, string cuenta, string equipo, string programa,
        string id, string clave, CancellationToken ct)
        => await cn.ExecuteAsync(new CommandDefinition("""
            INSERT dbo.ASIS_CREDENCIALES (Cuenta, Equipo, Tipo, Descripcion, Usuario, ClaveCifrada, Activo, FechaAlta, UsuarioAlta)
            VALUES (@Cuenta, @Equipo, @Tipo, @Descripcion, @Id, @Clave, 1, GETDATE(), @UsuarioAlta);
            """, new
        {
            Cuenta = cuenta, Equipo = Recortar(equipo.Trim(), 100), Tipo = programa,
            Descripcion = AsistenciaRemotaProgramas.Nombre(programa), Id = Recortar(id, 150),
            Clave = cifrado.Cifrar(clave), UsuarioAlta = Usuario
        }, tx, cancellationToken: ct));

    /// <summary>Upsert en TA_CONFIGURACION como GrabaCfg del VB6 (CLAVE en mayúsculas; con GRUPO si no es DATOS).</summary>
    private static async Task GrabarConfigAsync(SqlConnection cn, SqlTransaction tx, string clave, string grupo, string valor,
        string? valorAux, DateTime ahora, CancellationToken ct)
    {
        clave = clave.Trim().ToUpperInvariant();
        var porGrupo = !string.Equals(grupo, "DATOS", StringComparison.OrdinalIgnoreCase);
        var filtro = porGrupo ? "CLAVE = @Clave AND GRUPO = @Grupo" : "CLAVE = @Clave";
        var sql = $"""
            UPDATE dbo.TA_CONFIGURACION
            SET VALOR = @Valor, ValorAux = CASE WHEN @CambiaAux = 1 THEN @ValorAux ELSE ValorAux END, FechaHora_Modificacion = @Ahora
            WHERE {filtro};
            IF @@ROWCOUNT = 0
                INSERT dbo.TA_CONFIGURACION (GRUPO, CLAVE, VALOR, ValorAux, PoliticaNegocio, FechaHora_Grabacion, FechaHora_Modificacion)
                VALUES (@Grupo, @Clave, @Valor, @ValorAux, 0, @Ahora, @Ahora);
            """;
        await cn.ExecuteAsync(new CommandDefinition(sql, new
        {
            Clave = clave,
            Grupo = Recortar(grupo, 100),
            Valor = Recortar(valor, 1000),
            CambiaAux = valorAux is null ? 0 : 1,
            ValorAux = new DbString { Value = valorAux, IsAnsi = false, Length = -1 },
            Ahora = ahora
        }, tx, cancellationToken: ct));
    }

    private static async Task<string> LeerNombreCuentaAsync(SqlConnection cn, SqlTransaction tx, string cuenta, CancellationToken ct)
    {
        var fila = await cn.QuerySingleOrDefaultAsync<(string? Razon, string? Contacto)>(new CommandDefinition(
            "SELECT TOP (1) RAZON_SOCIAL, CONTACTO FROM dbo.VT_CLIENTES WHERE LTRIM(RTRIM(CODIGO)) = @Cuenta;",
            new { Cuenta = cuenta }, tx, cancellationToken: ct));
        return Recortar($"{(fila.Razon ?? string.Empty).Trim()} / {(fila.Contacto ?? string.Empty).Trim()}", 150).Trim();
    }

    private static async Task<bool> LeerSoloCifradasAsync(SqlConnection cn, CancellationToken ct)
    {
        var valor = await cn.QueryFirstOrDefaultAsync<string>(new CommandDefinition(
            "SELECT TOP (1) LTRIM(RTRIM(VALOR)) FROM dbo.TA_CONFIGURACION WHERE CLAVE = @Clave;",
            new { Clave = ClaveConfigSoloCifradas }, cancellationToken: ct));
        return valor is "1" or "S" or "SI" or "s" or "si";
    }

    // ---------------------------------------------------------------- helpers

    private async Task RegistrarAsync(SqlConnection cn, SqlTransaction? tx, string cuenta, string equipo, string accion, string programa,
        int? idTicket, string detalle, CancellationToken ct)
    {
        if (!await ExisteTablaAsync(cn, "ASIS_CONEXIONES_LOG", ct, tx))
            return;
        await cn.ExecuteAsync(new CommandDefinition("""
            INSERT dbo.ASIS_CONEXIONES_LOG (FechaHora, Usuario, Cuenta, Equipo, Accion, Programa, IdTicket, Detalle)
            VALUES (GETDATE(), @Usuario, @Cuenta, @Equipo, @Accion, @Programa, @IdTicket, @Detalle);
            """, new
        {
            Usuario, Cuenta = Recortar(cuenta, 20), Equipo = Recortar(equipo, 100), Accion = accion,
            Programa = Recortar(programa, 20), IdTicket = idTicket, Detalle = Recortar(detalle, 300)
        }, tx, cancellationToken: ct));
    }

    private static async Task<bool> ExisteTablaAsync(SqlConnection cn, string tabla, CancellationToken ct, SqlTransaction? tx = null)
        => await cn.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT CASE WHEN OBJECT_ID(@Tabla, N'U') IS NULL THEN 0 ELSE 1 END;", new { Tabla = "dbo." + tabla }, tx, cancellationToken: ct)) == 1;

    private static async Task ExigirTablasAsync(SqlConnection cn, CancellationToken ct)
    {
        if (!await ExisteTablaAsync(cn, "ASIS_CREDENCIALES", ct))
            throw new InvalidOperationException("Falta la actualización de Asistencia remota en esta base (tabla ASIS_CREDENCIALES).");
    }

    /// <summary>Permiso explícito de cifrar, o administrador del sistema (TA_USUARIOS.Administrador), como en Consultas IA.</summary>
    private async Task<bool> PuedeCifrarAsync(CancellationToken ct)
    {
        if (await permissions.HasAccessAsync(PermisoCifrar, ct))
            return true;
        var u = appUserSession.CurrentUser;
        if (u is null || string.IsNullOrWhiteSpace(u.UserName))
            return false;
        await using var cn = new SqlConnection(ConnectionString);
        return await cn.ExecuteScalarAsync<int>(new CommandDefinition("""
            IF OBJECT_ID(N'dbo.TA_USUARIOS', N'U') IS NULL OR COL_LENGTH(N'dbo.TA_USUARIOS', N'Administrador') IS NULL SELECT 0;
            ELSE SELECT COUNT(*) FROM dbo.TA_USUARIOS
                 WHERE UPPER(LTRIM(RTRIM(ISNULL(NOMBRE, N'')))) = UPPER(@Usuario) AND UPPER(LTRIM(RTRIM(ISNULL(SISTEMA, N'')))) = UPPER(@Sistema)
                   AND ISNULL(Administrador, 0) <> 0;
            """, new { Usuario = u.UserName.Trim(), Sistema = (u.SystemCode ?? string.Empty).Trim() }, cancellationToken: ct)) > 0;
    }

    private async Task ExigirAsync(string permiso, string mensaje, CancellationToken ct)
    {
        if (!await permissions.HasAccessAsync(permiso, ct))
            throw new InvalidOperationException(mensaje);
    }

    private string Descifrar(string cifrada)
    {
        try
        {
            return cifrado.Descifrar(cifrada);
        }
        catch (System.Security.Cryptography.CryptographicException ex)
        {
            throw new InvalidOperationException(
                "No se pudo descifrar la clave: las llaves de cifrado de este servidor no son las que la cifraron. Volvé a cargarla.", ex);
        }
    }

    private static void ValidarEquipo(AsistenciaRemotaEquipoEdicion e, string nombre, string original)
    {
        if (nombre.Length == 0)
            throw new InvalidOperationException("Poné el nombre de la conexión.");
        if (nombre.Length > AsistenciaRemotaFormatoLegacy.LargoMaximoNombre)
            throw new InvalidOperationException($"El nombre no puede superar los {AsistenciaRemotaFormatoLegacy.LargoMaximoNombre} caracteres (lo usa la Mesa de Ayuda en las OT).");
        if (original.Length > 0 && !AsistenciaRemotaFormatoLegacy.MismoNombre(nombre, original))
            throw new InvalidOperationException("Para renombrar una conexión usá la Mesa de Ayuda: también cambia el nombre en las OT.");

        foreach (var (campo, valor) in new[]
                 {
                     ("el nombre", nombre), ("el ID de TeamViewer", e.TeamViewerId), ("el ID de AnyDesk", e.AnyDeskId),
                     ("el ID de RustDesk", e.RustDeskId), ("la dirección de Escritorio remoto", e.EscritorioRemoto),
                     ("la clave de TeamViewer", e.ClaveTeamViewer), ("la clave de AnyDesk", e.ClaveAnyDesk), ("la clave de RustDesk", e.ClaveRustDesk)
                 })
        {
            if (string.IsNullOrEmpty(valor))
                continue;
            if (valor.IndexOfAny([AsistenciaRemotaFormatoLegacy.SeparadorCampos, ';', '\r', '\n', AsistenciaRemotaFormatoLegacy.SeparadorNotas]) >= 0)
                throw new InvalidOperationException($"En {campo} no se puede usar «;», «¦» ni saltos de línea (la Mesa de Ayuda no lo leería bien).");
        }
    }

    private static string NormalizarAccion(string? accion) => accion switch
    {
        AsistenciaRemotaAcciones.Conectar => AsistenciaRemotaAcciones.Conectar,
        AsistenciaRemotaAcciones.CopiarClave => AsistenciaRemotaAcciones.CopiarClave,
        _ => AsistenciaRemotaAcciones.VerClave
    };

    private static string NormalizarCuenta(string? codigo)
    {
        var cuenta = (codigo ?? string.Empty).Trim();
        if (cuenta.Length == 0 || cuenta.Length > 20)
            throw new InvalidOperationException("Elegí un cliente.");
        return cuenta;
    }

    private static string EscaparLike(string texto)
        => texto.Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]");

    private static string Recortar(string? valor, int largo)
    {
        var texto = valor ?? string.Empty;
        return texto.Length <= largo ? texto : texto[..largo];
    }

    private async Task<T> LoggedAsync<T>(string action, Func<CancellationToken, Task<T>> operation, string userMessage, CancellationToken ct)
    {
        try
        {
            return await operation(ct);
        }
        catch (InvalidOperationException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            var incidentId = await appEvents.LogErrorAsync(ModuleName, action, ex, userMessage, null, AppEventSeverity.Error, ct);
            throw new AppUserFacingException(userMessage, incidentId, ex);
        }
    }

    private async Task LoggedAsync(string action, Func<CancellationToken, Task<bool>> operation, string userMessage, CancellationToken ct)
        => await LoggedAsync<bool>(action, operation, userMessage, ct);
}
