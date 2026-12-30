using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

/// <summary>
/// Endpoints para el puesto de SOPORTE (Claude en NMC_CONT_DEV\Soporte, herramienta
/// herramientas\tickets.py). Cada caso atendido deja su informe en un ticket de la base de
/// Alfa Gestion (ConnectionStrings:AlfaGestion = ALFANET2007): como NOTA si el tecnico da el
/// numero de ticket, o como ticket nuevo si no hay.
///
/// Autenticacion: usuario y clave del tecnico en TA_USUARIOS de esa base (los mismos de AlfaCore),
/// en cada pedido. No hay sesion: la conexion se fija con SetWebhookOverride antes de tocar tablas.
/// Si falta la cadena AlfaGestion, las rutas responden 404 como si no existieran.
/// </summary>
public static class SoporteTicketsEndpoints
{
    private const int MaxInforme = 60000;

    public sealed class SoporteAuthRequest
    {
        public string Usuario { get; set; } = string.Empty;
        public string Clave { get; set; } = string.Empty;
    }

    public sealed class SoporteClientesRequest
    {
        public string Usuario { get; set; } = string.Empty;
        public string Clave { get; set; } = string.Empty;
        public string Texto { get; set; } = string.Empty;
    }

    public sealed class SoporteTicketRequest
    {
        public string Usuario { get; set; } = string.Empty;
        public string Clave { get; set; } = string.Empty;
        public int? Numero { get; set; }
        public string? ClienteCodigo { get; set; }
        public string Titulo { get; set; } = string.Empty;
        public string Informe { get; set; } = string.Empty;
    }

    /// <summary>
    /// Tramo de una sesion de IA (Claude Code / Codex) del puesto de soporte. Lo arma
    /// herramientas\partes.py desde los hooks de la sesion y lo reenvia mientras la sesion sigue:
    /// ClaveExterna identifica el tramo y el parte se actualiza (no se duplica) mientras siga en BORRADOR.
    /// </summary>
    public sealed class SoporteParteHorasRequest
    {
        public string Usuario { get; set; } = string.Empty;
        public string Clave { get; set; } = string.Empty;
        public string Origen { get; set; } = string.Empty;
        public string ClaveExterna { get; set; } = string.Empty;
        public string Tecnico { get; set; } = string.Empty;
        public string? ClienteCodigo { get; set; }
        public int? NumeroTicket { get; set; }
        public string TipoTrabajo { get; set; } = ParteHoraTipoTrabajoKeys.Soporte;
        public DateTime Desde { get; set; }
        public DateTime Hasta { get; set; }
        public int Minutos { get; set; }
        public string Descripcion { get; set; } = string.Empty;
    }

    /// <summary>
    /// Datos de conexión a la base SQL de un cliente (ALFA_CENTRAL.bases), para tickets.py conexion / sqlcmd.
    /// La clave solo viaja con ConClave = true y una base elegida, y queda registrada.
    /// </summary>
    public sealed class SoporteConexionRequest
    {
        public string Usuario { get; set; } = string.Empty;
        public string Clave { get; set; } = string.Empty;
        public string Cliente { get; set; } = string.Empty;
        public int? IdBase { get; set; }
        public bool ConClave { get; set; }
        public int? NumeroTicket { get; set; }
    }

    private static readonly string[] OrigenesIa = ["CLAUDE", "CODEX"];
    private const int MaxDescripcionParte = 1000;

    public static void MapSoporteTicketsEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/soporte").AllowAnonymous().DisableAntiforgery();

        group.MapPost("/tecnicos", async (SoporteAuthRequest body, HttpContext http, IServiceProvider sp, CancellationToken ct) =>
        {
            var (error, _) = await AutenticarAsync(http, sp, body.Usuario, body.Clave, ct);
            if (error is not null)
                return error;

            var lookups = await sp.GetRequiredService<IPartesHorasService>().GetLookupsAsync(ct);
            return Results.Json(new
            {
                ok = true,
                tecnicos = lookups.Tecnicos.Select(t => new { codigo = t.Codigo, nombre = t.Titulo, usuario = t.Subtitulo })
            });
        });

        group.MapPost("/parte-horas", async (SoporteParteHorasRequest body, HttpContext http, IServiceProvider sp, ILogger<SoporteTicketsLog> logger, CancellationToken ct) =>
        {
            var (error, usuario) = await AutenticarAsync(http, sp, body.Usuario, body.Clave, ct);
            if (error is not null)
                return error;

            try
            {
                return await RegistrarParteHorasAsync(body, usuario, sp, logger, ct);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (AppValidationException ex)
            {
                return Results.Json(new { ok = false, error = ex.Message }, statusCode: StatusCodes.Status400BadRequest);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Soporte: no se pudo registrar el parte de horas {Clave} (usuario {Usuario}).", body.ClaveExterna, usuario);
                return Results.Json(new { ok = false, error = ex.Message }, statusCode: StatusCodes.Status500InternalServerError);
            }
        });

        group.MapPost("/conexion", async (SoporteConexionRequest body, HttpContext http, IServiceProvider sp, ILogger<SoporteTicketsLog> logger, CancellationToken ct) =>
        {
            var (error, usuario, sistema) = await AutenticarConSistemaAsync(http, sp, body.Usuario, body.Clave, ct);
            if (error is not null)
                return error;

            try
            {
                return await ConexionAsync(body, usuario, sistema, sp, logger, ct);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (InvalidOperationException ex)
            {
                return Rechazo(ex.Message);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Soporte: no se pudieron leer los datos de conexion del cliente {Cliente} (usuario {Usuario}).", body.Cliente, usuario);
                return Results.Json(new { ok = false, error = "No se pudieron leer los datos de conexion." }, statusCode: StatusCodes.Status500InternalServerError);
            }
        });

        group.MapPost("/login", async (SoporteAuthRequest body, HttpContext http, IServiceProvider sp, CancellationToken ct) =>
        {
            var (error, usuario) = await AutenticarAsync(http, sp, body.Usuario, body.Clave, ct);
            return error ?? Results.Json(new { ok = true, usuario });
        });

        group.MapPost("/ticket", async (SoporteTicketRequest body, HttpContext http, IServiceProvider sp, CancellationToken ct) =>
        {
            var (error, usuario) = await AutenticarAsync(http, sp, body.Usuario, body.Clave, ct);
            if (error is not null)
                return error;

            var numero = body.Numero ?? 0;
            if (numero <= 0)
                return Results.Json(new { ok = false, error = "Falta el numero de ticket." }, statusCode: StatusCodes.Status400BadRequest);

            var tickets = sp.GetRequiredService<ITicketsService>();
            var t = await tickets.GetByNumeroAsync(numero, ct);
            if (t is null)
                return Results.Json(new { ok = false, error = $"No existe el ticket {numero}." }, statusCode: StatusCodes.Status404NotFound);

            return Results.Json(new
            {
                ok = true,
                t.IdTicket,
                t.Numero,
                t.Titulo,
                t.ClienteCodigo,
                t.ClienteNombre,
                Estado = t.EstadoNombre,
                Tecnico = t.TecnicoNombre,
                t.FechaHoraAlta
            });
        });

        group.MapPost("/clientes", async (SoporteClientesRequest body, HttpContext http, IServiceProvider sp, CancellationToken ct) =>
        {
            var (error, _) = await AutenticarAsync(http, sp, body.Usuario, body.Clave, ct);
            if (error is not null)
                return error;

            if (string.IsNullOrWhiteSpace(body.Texto) || body.Texto.Trim().Length < 2)
                return Results.Json(new { ok = false, error = "Escribir al menos 2 letras del cliente." }, statusCode: StatusCodes.Status400BadRequest);

            var rows = await sp.GetRequiredService<ITicketsService>().SearchClientesAsync(body.Texto.Trim(), ct);
            return Results.Json(new { ok = true, clientes = rows.Take(20) });
        });

        group.MapPost("/ticket-informe", async (SoporteTicketRequest body, HttpContext http, IServiceProvider sp, ILogger<SoporteTicketsLog> logger, CancellationToken ct) =>
        {
            var (error, usuario) = await AutenticarAsync(http, sp, body.Usuario, body.Clave, ct);
            if (error is not null)
                return error;

            var informe = (body.Informe ?? string.Empty).Replace("\r\n", "\n").Trim();
            if (informe.Length == 0)
                return Results.Json(new { ok = false, error = "El informe esta vacio." }, statusCode: StatusCodes.Status400BadRequest);
            if (informe.Length > MaxInforme)
                return Results.Json(new { ok = false, error = $"El informe supera {MaxInforme} caracteres." }, statusCode: StatusCodes.Status400BadRequest);

            var tickets = sp.GetRequiredService<ITicketsService>();
            try
            {
                if (body.Numero is > 0)
                {
                    var t = await tickets.GetByNumeroAsync(body.Numero.Value, ct);
                    if (t is null)
                        return Results.Json(new { ok = false, error = $"No existe el ticket {body.Numero}." }, statusCode: StatusCodes.Status404NotFound);

                    await tickets.AddNoteAsync(new TicketNotaRequest
                    {
                        IdTicket = t.IdTicket,
                        Texto = informe,
                        UsuarioAccion = usuario
                    }, ct);

                    logger.LogInformation("Soporte: informe agregado como nota al ticket {Numero} por {Usuario}.", t.Numero, usuario);
                    return Results.Json(new { ok = true, creado = false, t.IdTicket, t.Numero, t.Titulo });
                }

                var titulo = (body.Titulo ?? string.Empty).Trim();
                if (titulo.Length == 0)
                    return Results.Json(new { ok = false, error = "Para crear un ticket nuevo hace falta el titulo." }, statusCode: StatusCodes.Status400BadRequest);

                var clienteCodigo = string.IsNullOrWhiteSpace(body.ClienteCodigo) ? null : body.ClienteCodigo.Trim();
                var idTicket = await tickets.CreateAsync(new TicketCreateRequest
                {
                    Titulo = titulo,
                    Descripcion = informe,
                    ClienteCodigo = clienteCodigo,
                    UsuarioAccion = usuario
                }, ct);

                var nuevo = await tickets.GetByIdAsync(idTicket, ct);
                logger.LogInformation("Soporte: ticket {Numero} creado con el informe por {Usuario}.", nuevo?.Numero, usuario);
                return Results.Json(new { ok = true, creado = true, IdTicket = idTicket, nuevo?.Numero, Titulo = titulo });
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Soporte: no se pudo registrar el informe (usuario {Usuario}).", usuario);
                return Results.Json(new { ok = false, error = ex.Message }, statusCode: StatusCodes.Status500InternalServerError);
            }
        });
    }

    private sealed class TecnicoRow
    {
        public string IdTecnico { get; set; } = string.Empty;
        public string Nombre { get; set; } = string.Empty;
        public string UsuarioAsociado { get; set; } = string.Empty;
    }

    private sealed class ParteExistenteRow
    {
        public long IdParteHora { get; set; }
        public string Estado { get; set; } = string.Empty;
    }

    private static IResult Rechazo(string mensaje)
        => Results.Json(new { ok = false, error = mensaje }, statusCode: StatusCodes.Status400BadRequest);

    private static async Task<IResult> RegistrarParteHorasAsync(
        SoporteParteHorasRequest body, string usuario, IServiceProvider sp, ILogger logger, CancellationToken ct)
    {
        var origen = (body.Origen ?? string.Empty).Trim().ToUpperInvariant();
        if (!OrigenesIa.Contains(origen))
            return Rechazo("Origen invalido (CLAUDE o CODEX).");

        var claveExterna = (body.ClaveExterna ?? string.Empty).Trim();
        if (claveExterna.Length == 0 || claveExterna.Length > 120)
            return Rechazo("Falta la clave del tramo de sesion (hasta 120 caracteres).");
        claveExterna = origen + ":" + claveExterna;
        if (claveExterna.Length > 120)
            claveExterna = claveExterna[..120];

        if (body.Minutos <= 0)
            return Results.Json(new { ok = true, registrado = false, motivo = "Sin minutos para registrar." });
        if (body.Minutos > 24 * 60)
            return Rechazo("Un tramo no puede superar 24 horas.");

        var tipo = (body.TipoTrabajo ?? string.Empty).Trim().ToUpperInvariant();
        if (!ParteHoraTipoTrabajoKeys.All.Contains(tipo))
            return Rechazo("Tipo de trabajo invalido.");

        var descripcion = (body.Descripcion ?? string.Empty).Replace("\r\n", "\n").Trim();
        if (descripcion.Length == 0)
            return Rechazo("Falta la descripcion del trabajo.");
        if (descripcion.Length > MaxDescripcionParte)
            descripcion = descripcion[..(MaxDescripcionParte - 3)] + "...";

        var cs = sp.GetRequiredService<IConfiguration>().GetConnectionString("AlfaGestion")!;
        await using var cn = new SqlConnection(cs);
        await cn.OpenAsync(ct);

        // Tecnico: por codigo o por nombre (sin distinguir mayusculas ni acentos); tiene que ser uno solo.
        var tecnicoTexto = (body.Tecnico ?? string.Empty).Trim();
        if (tecnicoTexto.Length == 0)
            return Rechazo("Falta el tecnico.");
        var tecnicos = (await cn.QueryAsync<TecnicoRow>(new CommandDefinition("""
            SELECT LTRIM(RTRIM(ISNULL(IdTecnico, ''))) AS IdTecnico,
                   LTRIM(RTRIM(ISNULL(Nombre, ''))) AS Nombre,
                   LTRIM(RTRIM(ISNULL(UsuarioAsociado, ''))) AS UsuarioAsociado
            FROM dbo.V_TA_Tecnicos
            WHERE ISNULL(Baja, 0) = 0
              AND (LTRIM(RTRIM(IdTecnico)) = @Texto
                   OR LTRIM(RTRIM(Nombre)) COLLATE Latin1_General_CI_AI = @Texto
                   OR LTRIM(RTRIM(ISNULL(UsuarioAsociado, ''))) COLLATE Latin1_General_CI_AI = @Texto);
            """, new { Texto = tecnicoTexto }, cancellationToken: ct))).ToList();
        if (tecnicos.Count != 1)
            return Rechazo(tecnicos.Count == 0
                ? $"No existe el tecnico '{tecnicoTexto}'."
                : $"Hay mas de un tecnico que coincide con '{tecnicoTexto}': usar el codigo.");
        var tecnico = tecnicos[0];

        long? idTicket = null;
        var cliente = (body.ClienteCodigo ?? string.Empty).Trim().ToUpperInvariant();
        if (body.NumeroTicket is > 0)
        {
            var t = await sp.GetRequiredService<ITicketsService>().GetByNumeroAsync(body.NumeroTicket.Value, ct);
            if (t is null)
                return Rechazo($"No existe el ticket {body.NumeroTicket}.");
            idTicket = t.IdTicket;
            if (cliente.Length == 0)
                cliente = (t.ClienteCodigo ?? string.Empty).Trim().ToUpperInvariant();
        }

        if (cliente.Length > 0)
        {
            var existe = await cn.ExecuteScalarAsync<int>(new CommandDefinition(
                "SELECT COUNT(1) FROM dbo.VT_CLIENTES WHERE UPPER(LTRIM(RTRIM(CODIGO))) = @Cliente;",
                new { Cliente = cliente }, cancellationToken: ct));
            if (existe == 0)
                return Rechazo($"No existe el cliente '{cliente}'.");
        }
        else if (tipo != ParteHoraTipoTrabajoKeys.Interno)
        {
            return Rechazo("Falta el cliente (o usar tipo INTERNO).");
        }

        var existente = await cn.QueryFirstOrDefaultAsync<ParteExistenteRow>(new CommandDefinition("""
            SELECT IdParteHora, ISNULL(Estado, '') AS Estado
            FROM dbo.ALFACORE_PARTES_HORAS
            WHERE ClaveExterna = @Clave AND ISNULL(Baja, 0) = 0;
            """, new { Clave = claveExterna }, cancellationToken: ct));

        // Ya revisado por el responsable: no se pisa.
        if (existente is not null && existente.Estado != ParteHoraEstadoKeys.Borrador)
            return Results.Json(new { ok = true, registrado = false, existente.IdParteHora, motivo = $"El parte ya esta {existente.Estado}." });

        var desde = body.Desde == default ? DateTime.Now : body.Desde;
        var hasta = body.Hasta == default || body.Hasta < desde ? desde : body.Hasta;

        var id = await sp.GetRequiredService<IPartesHorasService>().SaveAsync(new ParteHoraSaveRequest
        {
            IdParteHora = existente?.IdParteHora,
            Fecha = desde.Date,
            ClienteCodigo = cliente,
            IdTicket = idTicket,
            IdTecnico = tecnico.IdTecnico,
            Usuario = tecnico.UsuarioAsociado.Length > 0 ? tecnico.UsuarioAsociado : tecnico.Nombre,
            TipoTrabajo = tipo,
            Minutos = body.Minutos,
            Facturable = tipo != ParteHoraTipoTrabajoKeys.Interno,
            Estado = ParteHoraEstadoKeys.Borrador,
            Descripcion = descripcion,
            UsuarioAccion = usuario,
            RegistrarActividadTicket = existente is null
        }, ct);

        await cn.ExecuteAsync(new CommandDefinition("""
            UPDATE dbo.ALFACORE_PARTES_HORAS
            SET Origen = @Origen, ClaveExterna = @Clave, FechaHoraDesde = @Desde, FechaHoraHasta = @Hasta
            WHERE IdParteHora = @Id;
            """, new { Origen = origen, Clave = claveExterna, Desde = desde, Hasta = hasta, Id = id }, cancellationToken: ct));

        logger.LogInformation("Soporte: parte de horas {Id} ({Clave}) {Minutos} min tecnico {Tecnico} cliente {Cliente} por {Usuario}.",
            id, claveExterna, body.Minutos, tecnico.IdTecnico, cliente, usuario);
        return Results.Json(new
        {
            ok = true,
            registrado = true,
            creado = existente is null,
            IdParteHora = id,
            Tecnico = tecnico.Nombre,
            ClienteCodigo = cliente,
            body.Minutos
        });
    }

    private static async Task<IResult> ConexionAsync(
        SoporteConexionRequest body, string usuario, string sistema, IServiceProvider sp, ILogger logger, CancellationToken ct)
    {
        var config = sp.GetRequiredService<IConfiguration>();
        var gestionCs = config.GetConnectionString("AlfaGestion")!;
        var centralCs = config.GetConnectionString("AlfaCentral");
        if (string.IsNullOrWhiteSpace(centralCs))
            return Results.Json(new { ok = false, error = "Este servidor no tiene configurada la base central." }, statusCode: StatusCodes.Status404NotFound);

        var cuenta = (body.Cliente ?? string.Empty).Trim();
        if (cuenta.Length == 0 || cuenta.Length > 20)
            return Rechazo("Falta el codigo de cliente.");

        // Mismos permisos que la pantalla Tickets > Asistencia remota.
        var claves = body.ConClave
            ? new[] { "D010185-WEB-TICKETS-ASISREM", PermisosWebCatalogo.AsistenciaRemotaClaves }
            : new[] { "D010185-WEB-TICKETS-ASISREM" };
        if (!await TieneTareasWebAsync(gestionCs, usuario, sistema, claves, ct))
            return Results.Json(new { ok = false, error = body.ConClave
                ? "Tu usuario no tiene permiso para ver claves de asistencia remota."
                : "Tu usuario no tiene habilitada la pantalla de Asistencia remota." }, statusCode: StatusCodes.Status403Forbidden);

        string razonSocial;
        await using (var cn = new SqlConnection(gestionCs))
        {
            razonSocial = await cn.ExecuteScalarAsync<string?>(new CommandDefinition(
                "SELECT TOP (1) ISNULL(RAZON_SOCIAL, N'') FROM dbo.VT_CLIENTES WHERE LTRIM(RTRIM(CODIGO)) = @Cuenta;",
                new { Cuenta = cuenta }, cancellationToken: ct)) ?? string.Empty;
        }

        if (body.ConClave)
        {
            if (body.IdBase is not > 0)
                return Rechazo("Para pedir la clave hay que indicar la base (--base <id>).");
            var (b, clave) = await AsistenciaRemotaBasesService.LeerClaveAsync(centralCs, cuenta, body.IdBase.Value, ct);
            int? idTicket = null;
            if (body.NumeroTicket is > 0 && await sp.GetRequiredService<ITicketsService>().GetByNumeroAsync(body.NumeroTicket.Value, ct) is { } t)
                idTicket = AsistenciaRemotaConector.TicketParaRegistro(t.IdTicket);
            await AsistenciaRemotaBasesService.RegistrarAsync(gestionCs, usuario, cuenta, b, AsistenciaRemotaAcciones.ClaveSoporte, idTicket, ct);
            logger.LogInformation("Soporte: clave de la base {IdBase} del cliente {Cliente} entregada a {Usuario}.", b.IdBase, cuenta, usuario);
            return Results.Json(new { ok = true, b.IdBase, servidor = b.Servidor, baseDatos = b.BaseDatos, usuario = b.Usuario, clave });
        }

        var bases = await AsistenciaRemotaBasesService.LeerBasesAsync(centralCs, gestionCs, cuenta, ct);
        return Results.Json(new
        {
            ok = true,
            cliente = cuenta,
            razonSocial,
            bases = bases.Select(b => new
            {
                b.IdBase,
                b.Nombre,
                b.Servidor,
                b.BaseDatos,
                b.Usuario,
                clave = b.ClaveDescripcion,
                b.ClaveIgualBase,
                b.Principal,
                b.PrincipalMarcada,
                b.EsWireGuard,
                tunel = b.Tunel is null ? null : new { b.Tunel.Nombre, b.Tunel.Activo, b.Tunel.UltimoContacto }
            })
        });
    }

    /// <summary>
    /// Regla de <see cref="PermissionService"/> para opciones comunes, sin sesión web: si el usuario no tiene ningún
    /// permiso web cargado ve todo; si tiene, tienen que estar todas las claves pedidas.
    /// </summary>
    private static async Task<bool> TieneTareasWebAsync(string cs, string usuario, string sistema, string[] claves, CancellationToken ct)
    {
        await using var cn = new SqlConnection(cs);
        var rows = (await cn.QueryAsync<string>(new CommandDefinition("""
            IF OBJECT_ID(N'dbo.ALFACORE_TAREAS_WEB', N'U') IS NULL
                SELECT CAST(N'' AS nvarchar(100)) WHERE 1 = 0;
            ELSE
                SELECT DISTINCT UPPER(LTRIM(RTRIM(Clave)))
                FROM dbo.ALFACORE_TAREAS_WEB
                WHERE UPPER(LTRIM(RTRIM(USUARIO))) = @Usuario AND UPPER(LTRIM(RTRIM(SISTEMA))) = @Sistema
                  AND ISNULL(Clave, N'') <> N'';
            """, new { Usuario = usuario.Trim().ToUpperInvariant(), Sistema = sistema.Trim().ToUpperInvariant() },
            commandTimeout: 5, cancellationToken: ct))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return rows.Count == 0 || claves.All(rows.Contains);
    }

    /// <summary>
    /// Fija la base de Alfa Gestion para este request y valida usuario/clave contra su TA_USUARIOS.
    /// Devuelve (resultado de error, null) o (null, nombre del usuario validado).
    /// </summary>
    private static async Task<(IResult? Error, string Usuario)> AutenticarAsync(
        HttpContext http, IServiceProvider sp, string? usuario, string? clave, CancellationToken ct)
    {
        var (error, nombre, _) = await AutenticarConSistemaAsync(http, sp, usuario, clave, ct);
        return (error, nombre);
    }

    /// <summary>Igual que <see cref="AutenticarAsync"/>, y además el sistema del usuario (para sus permisos web).</summary>
    private static async Task<(IResult? Error, string Usuario, string Sistema)> AutenticarConSistemaAsync(
        HttpContext http, IServiceProvider sp, string? usuario, string? clave, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";

        var config = sp.GetRequiredService<IConfiguration>();
        var cs = config.GetConnectionString("AlfaGestion");
        if (string.IsNullOrWhiteSpace(cs))
            return (Results.NotFound(), string.Empty, string.Empty);

        if (string.IsNullOrWhiteSpace(usuario) || string.IsNullOrWhiteSpace(clave))
            return (Results.Json(new { ok = false, error = "Faltan usuario y clave." }, statusCode: StatusCodes.Status401Unauthorized), string.Empty, string.Empty);

        var b = new SqlConnectionStringBuilder(cs);
        sp.GetRequiredService<ISessionService>().SetWebhookOverride(new SessionDto
        {
            Nombre = "Soporte",
            Servidor = b.DataSource,
            BaseDatos = b.InitialCatalog,
            Usuario = b.UserID,
            Password = b.Password,
            TrustServerCertificate = b.TrustServerCertificate,
            Activa = true
        });

        try
        {
            var info = await sp.GetRequiredService<ILegacyBaseUserSessionService>()
                .LoginAsync(usuario.Trim(), clave, cs, null, ct);
            return (null, string.IsNullOrWhiteSpace(info.UserName) ? usuario.Trim() : info.UserName.Trim(), (info.SystemCode ?? string.Empty).Trim());
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            // No distinguir "no existe" de "clave invalida".
            await Task.Delay(800, ct);
            return (Results.Json(new { ok = false, error = "Usuario o clave invalidos." }, statusCode: StatusCodes.Status401Unauthorized), string.Empty, string.Empty);
        }
    }
}

public sealed class SoporteTicketsLog;
