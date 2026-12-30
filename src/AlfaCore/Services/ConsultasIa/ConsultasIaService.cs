using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AlfaCore.Dir.Tools;
using AlfaCore.Models;
using ClosedXML.Excel;
using Dapper;
using Microsoft.Data.SqlClient;
using ModelContextProtocol;

namespace AlfaCore.Services.ConsultasIa;

public interface IConsultasIaService
{
    /// <summary>Si el usuario puede usar la pantalla en la base activa, con qué modelo y cuántos créditos lleva.</summary>
    Task<ConsultasIaContextoDto> GetContextoAsync(CancellationToken ct = default);

    Task<IReadOnlyList<ConsultasIaProyectoDto>> GetProyectosAsync(CancellationToken ct = default);
    Task<int> CrearProyectoAsync(string nombre, CancellationToken ct = default);
    Task BorrarProyectoAsync(int idProyecto, CancellationToken ct = default);

    Task<IReadOnlyList<ConsultasIaConversacionDto>> GetConversacionesAsync(string? buscar, CancellationToken ct = default);
    Task<IReadOnlyList<ConsultasIaMensajeDto>> GetMensajesAsync(int idConversacion, CancellationToken ct = default);
    Task FijarAsync(int idConversacion, bool fijada, CancellationToken ct = default);
    Task MoverAsync(int idConversacion, int? idProyecto, CancellationToken ct = default);
    Task RenombrarAsync(int idConversacion, string titulo, CancellationToken ct = default);
    Task BorrarAsync(int idConversacion, CancellationToken ct = default);

    /// <summary>Hace la pregunta a la IA (con las herramientas de negocio) y la graba en el historial.</summary>
    Task<ConsultasIaRespuestaDto> PreguntarAsync(int? idConversacion, int? idProyecto, string pregunta, CancellationToken ct = default);

    /// <summary>Pregunta con una planilla adjunta ("dame de alta estos artículos"). La planilla no se guarda: queda la tarea con su vista previa.</summary>
    /// <param name="alEscribir">Si viene, recibe el texto de la respuesta a medida que la IA lo escribe (para mostrarlo de a poco).</param>
    /// <param name="rutaActual">Dirección de la pantalla desde la que pregunta (la burbuja): Alfi la tiene en cuenta.</param>
    Task<ConsultasIaRespuestaDto> PreguntarAsync(int? idConversacion, int? idProyecto, string pregunta, ConsultasIaPlanilla? planilla, CancellationToken ct = default,
        Action<string>? alEscribir = null, string? rutaActual = null)
        => planilla is null ? PreguntarAsync(idConversacion, idProyecto, pregunta, ct) : throw new NotSupportedException();

    /// <summary>
    /// Botón del micrófono: pasa a texto la pregunta grabada (OpenAI, en castellano) para que el usuario la revise y la
    /// mande. Mismos controles que <see cref="PreguntarAsync"/> (módulo, permiso, topes); el consumo va a IA_USO como
    /// transcripción. No graba nada en el historial.
    /// </summary>
    Task<string> TranscribirPreguntaAsync(byte[] audio, string mimeType, CancellationToken ct = default);
    /// <summary>Módulo contratado y usuario habilitado: lo exigen también las acciones con archivos adjuntos.</summary>
    Task ControlarAccesoAsync(CancellationToken ct = default);

    Task<IReadOnlyList<ConsultasIaFrecuenteDto>> GetFrecuentesAsync(CancellationToken ct = default);
    Task<int> GuardarFrecuenteAsync(int idMensaje, string nombre, CancellationToken ct = default);
    /// <summary>Última ejecución guardada de la frecuente (sin volver a consultar).</summary>
    Task<ConsultasIaFrecuenteResultadoDto> GetFrecuenteAsync(int idFrecuente, CancellationToken ct = default);
    /// <summary>Vuelve a ejecutar las herramientas de la frecuente, sin pasar por la IA (no gasta créditos).</summary>
    Task<ConsultasIaFrecuenteResultadoDto> EjecutarFrecuenteAsync(int idFrecuente, CancellationToken ct = default);
    Task BorrarFrecuenteAsync(int idFrecuente, CancellationToken ct = default);

    /// <summary>Botón "Enviar por email": manda las tablas en Excel a quien escribió el usuario.</summary>
    Task<ConsultasIaEmailResultado> EnviarEmailAsync(ConsultasIaEnvioEmailDto envio, IReadOnlyList<ConsultasIaLlamadaDto> tablas, CancellationToken ct = default);
    /// <summary>Manda el email que preparó la IA en ese mensaje, con lo que el usuario revisó o corrigió.</summary>
    Task<ConsultasIaEmailResultado> ConfirmarEmailAsync(int idMensaje, ConsultasIaEnvioEmailDto envio, CancellationToken ct = default);

    /// <summary>Asistente IA: hace la tarea preparada en esa respuesta (índice de la herramienta en el mensaje). Devuelve la tarea actualizada.</summary>
    /// <param name="alAvanzar">Cuántos lleva y cuántos son, para mostrarlo en una carga grande.</param>
    Task<ConsultasIaTareaDto> ConfirmarTareaAsync(int idMensaje, int indice, CancellationToken ct = default, Action<int, int>? alAvanzar = null) => throw new NotSupportedException();
    /// <summary>Vuelve atrás una tarea hecha que se pueda deshacer (<see cref="ConsultasIaTareaDto.SePuedeDeshacer"/>).</summary>
    Task<ConsultasIaTareaDto> DeshacerTareaAsync(int idMensaje, int indice, CancellationToken ct = default) => throw new NotSupportedException();
    Task<ConsultasIaTareaDto> DescartarTareaAsync(int idMensaje, int indice, CancellationToken ct = default) => throw new NotSupportedException();
    /// <summary>Descarta el email que preparó la IA (no se manda).</summary>
    Task DescartarEmailAsync(int idMensaje, CancellationToken ct = default);

    /// <summary>
    /// Pide la prueba sin cargo (o contratarlo) a ALFA NET: mail a administración y, si el módulo está cargado en la
    /// central, la solicitud en Administrar → Solicitudes. No se repite durante unos días.
    /// </summary>
    Task SolicitarModuloAsync(CancellationToken ct = default);
}

/// <summary>
/// Asistente IA (fase 1). La IA (OpenAI chat/completions con herramientas, como ConversacionAsistenteService) responde
/// usando SOLO las herramientas de negocio de AlfaCore.Dir, que leen el esquema dir con el login de solo lectura de la base
/// (<see cref="ConsultasIaConexionResolver"/>). El consumo va a ALFA_CENTRAL.IA_USO (función CONSULTAS_DATOS) y antes de cada
/// pregunta se controla el tope del cliente y el del usuario. El historial queda en la base del cliente (CONSULTAS_IA_*).
/// </summary>
public sealed partial class ConsultasIaService(
    IConfiguration configuration,
    ISessionService session,
    IAppUserSessionService usuario,
    IConsultasIaConfigService config,
    ConsultasIaConexionResolver conexionDatos,
    IIaConsumoService iaConsumo,
    IHttpClientFactory httpClientFactory,
    IServiceProvider servicios,
    IAppEventService events,
    CorreoSalienteService correo,
    Rubros.IRubrosService rubros,
    ICentralAdminService central,
    IAyudaSistemaService ayuda,
    IMenuService menu,
    IIaUsoRecorder? iaUso = null) : IConsultasIaService
{
    private const string Modulo = "ConsultasIA";
    internal const int MaxRondas = 6;
    internal const int MaxLargoPregunta = 2000;
    /// <summary>Lo que deja escribir o pegar la caja: una lista pegada de Excel se toma como planilla y un texto largo como archivo de texto.</summary>
    public const int MaxLargoCaja = 400_000;
    private const int MensajesDeContexto = 6;
    private static readonly string[] Colores = ["#4f9efa", "#f0a04b", "#5cc8a8", "#c792ea", "#ff8a80", "#e6c84f"];
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    private string ConexionBase => session.GetConnectionString() is { Length: > 0 } cs ? cs
        : throw new InvalidOperationException("No hay una base activa en la sesión.");

    private string Usuario => (usuario.CurrentUser?.UserName ?? string.Empty).Trim() is { Length: > 0 } u ? u
        : throw new InvalidOperationException("Iniciá sesión para usar el Asistente IA.");

    private async Task<SqlConnection> AbrirAsync(CancellationToken ct)
    {
        var cn = new SqlConnection(ConexionBase);
        await cn.OpenAsync(ct);
        await ConsultasIaConfigService.RequerirTablasAsync(cn, ct);
        return cn;
    }

    // ---- contexto ----------------------------------------------------------------------------------------------------

    public async Task<ConsultasIaContextoDto> GetContextoAsync(CancellationToken ct = default)
    {
        var permisos = await config.GetPermisosAsync(ct);
        var puedeConfigurar = await config.PuedeConfigurarAsync(ct);
        var modulo = await LeerModuloAsync(ct);
        var esAlfaNet = usuario.CurrentUser?.SuperAdmin == true;
        var conexion = await conexionDatos.ResolverAsync(ct);
        string? motivo = null;
        var ofrecer = false;
        // Sin contratar o sin habilitar: en lugar de un error, la pantalla invita a probarlo (ALFA NET ve el motivo real).
        if (modulo is { Habilitado: false } && !esAlfaNet)
            (motivo, ofrecer) = (modulo.Motivo, true);
        else if (conexion.Error == ConsultasIaConexionResolver.NoHabilitada && !esAlfaNet)
            (motivo, ofrecer) = ("El Asistente IA todavía no está activo para tu empresa.", true);
        else if (!permisos.PuedeUsar)
            motivo = "Tu usuario no tiene habilitado el Asistente IA. Pedíselo a quien administra el sistema (Asistente IA > Configuración).";
        else if (conexion.Error is { } error)
            motivo = esAlfaNet && error == ConsultasIaConexionResolver.NoHabilitada
                ? error + " Habilitala en Administrar → (cliente) → Bases → Asistente IA."
                : error;
        else if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OPENAI_API_KEY")))
            motivo = "Este servidor no tiene configurada la conexión con la IA. Consultá con ALFA NET.";
        var pedido = ofrecer ? await LeerPedidoPruebaAsync(ct) : null;
        var pruebaUsada = ofrecer && modulo is { Habilitado: false, PruebaVence: not null };
        var (puedeActivar, dias) = ofrecer && !pruebaUsada ? await PruebaAutomaticaAsync(modulo, ct) : (false, 0);

        return new ConsultasIaContextoDto
        {
            Disponible = motivo is null,
            Motivo = motivo,
            Modulo = modulo,
            AccesoAlfaNet = esAlfaNet && modulo is { Habilitado: false },
            OfrecerPrueba = ofrecer,
            PruebaUsada = pruebaUsada,
            PuedeActivarPrueba = puedeActivar,
            DiasPrueba = dias,
            PruebaPedida = pedido?.Fecha,
            PruebaPedidaPor = pedido?.Usuario,
            Permisos = permisos,
            PuedeConfigurar = puedeConfigurar,
            Modelo = await config.GetModeloAsync(ct),
            Creditos = permisos.VeCreditos ? await config.GetCreditosAsync(permisos, ct) : null,
            EmailModo = await config.GetEmailModoAsync(ct),
            // Con la invitación a probarlo también: las preguntas de ejemplo de su rubro son el mejor argumento.
            Sugerencias = motivo is null || ofrecer
                ? await rubros.GetSugerenciasAsync(session.GetActiveSession()?.BaseId ?? 0, permisos.VeCostos || ofrecer, 4, ct)
                : []
        };
    }

    // ---- proyectos ---------------------------------------------------------------------------------------------------

    public async Task<IReadOnlyList<ConsultasIaProyectoDto>> GetProyectosAsync(CancellationToken ct = default)
    {
        await using var cn = await AbrirAsync(ct);
        return (await cn.QueryAsync<ConsultasIaProyectoDto>(new CommandDefinition("""
            SELECT p.IdProyecto, p.Nombre, ISNULL(p.Color, N'') AS Color,
                   (SELECT COUNT(*) FROM dbo.CONSULTAS_IA_CONVERSACION c WHERE c.IdProyecto = p.IdProyecto AND c.Baja = 0) AS Conversaciones
            FROM dbo.CONSULTAS_IA_PROYECTO p
            WHERE p.Usuario = @Usuario AND p.Baja = 0
            ORDER BY p.Nombre;
            """, new { Usuario }, cancellationToken: ct))).ToList();
    }

    public async Task<int> CrearProyectoAsync(string nombre, CancellationToken ct = default)
    {
        var n = (nombre ?? string.Empty).Trim();
        if (n.Length == 0) throw new InvalidOperationException("Escribí un nombre para el proyecto.");
        if (n.Length > 100) n = n[..100];
        await using var cn = await AbrirAsync(ct);
        var cantidad = await cn.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM dbo.CONSULTAS_IA_PROYECTO WHERE Usuario = @Usuario;", new { Usuario }, cancellationToken: ct));
        return await cn.ExecuteScalarAsync<int>(new CommandDefinition("""
            INSERT INTO dbo.CONSULTAS_IA_PROYECTO (Usuario, Nombre, Color) VALUES (@Usuario, @Nombre, @Color);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Usuario, Nombre = n, Color = Colores[cantidad % Colores.Length] }, cancellationToken: ct));
    }

    public async Task BorrarProyectoAsync(int idProyecto, CancellationToken ct = default)
    {
        await using var cn = await AbrirAsync(ct);
        // Las consultas del proyecto no se pierden: quedan sin proyecto.
        await cn.ExecuteAsync(new CommandDefinition("""
            UPDATE dbo.CONSULTAS_IA_CONVERSACION SET IdProyecto = NULL WHERE IdProyecto = @Id AND Usuario = @Usuario;
            UPDATE dbo.CONSULTAS_IA_PROYECTO SET Baja = 1 WHERE IdProyecto = @Id AND Usuario = @Usuario;
            """, new { Id = idProyecto, Usuario }, cancellationToken: ct));
    }

    // ---- conversaciones ----------------------------------------------------------------------------------------------

    public async Task<IReadOnlyList<ConsultasIaConversacionDto>> GetConversacionesAsync(string? buscar, CancellationToken ct = default)
    {
        var texto = (buscar ?? string.Empty).Trim();
        await using var cn = await AbrirAsync(ct);
        return (await cn.QueryAsync<ConsultasIaConversacionDto>(new CommandDefinition("""
            SELECT TOP (200) c.IdConversacion, c.IdProyecto, c.Titulo, c.Fijada, c.FechaUltimo
            FROM dbo.CONSULTAS_IA_CONVERSACION c
            WHERE c.Usuario = @Usuario AND c.Baja = 0
              AND (@Texto = N'' OR c.Titulo LIKE @Patron
                   OR EXISTS (SELECT 1 FROM dbo.CONSULTAS_IA_MENSAJE m
                              WHERE m.IdConversacion = c.IdConversacion AND (m.Pregunta LIKE @Patron OR m.Respuesta LIKE @Patron)))
            ORDER BY c.FechaUltimo DESC;
            """, new { Usuario, Texto = texto, Patron = Dir.Tools.Parametros.Contiene(texto) }, cancellationToken: ct))).ToList();
    }

    public async Task<IReadOnlyList<ConsultasIaMensajeDto>> GetMensajesAsync(int idConversacion, CancellationToken ct = default)
    {
        await using var cn = await AbrirAsync(ct);
        var filas = await cn.QueryAsync<FilaMensaje>(new CommandDefinition($"""
            SELECT m.IdMensaje, m.Pregunta, m.Respuesta, m.HerramientasJson, m.Creditos, m.DuracionMs, m.Error, m.FechaHora,
                   {(await ConsultasIaConfigService.TieneEmailAsync(cn, ct) ? "m.EmailJson" : "CAST(NULL AS nvarchar(max))")} AS EmailJson
            FROM dbo.CONSULTAS_IA_MENSAJE m
            JOIN dbo.CONSULTAS_IA_CONVERSACION c ON c.IdConversacion = m.IdConversacion
            WHERE m.IdConversacion = @Id AND c.Usuario = @Usuario AND c.Baja = 0
            ORDER BY m.IdMensaje;
            """, new { Id = idConversacion, Usuario }, cancellationToken: ct));
        return filas.Select(f => f.ToDto()).ToList();
    }

    public async Task FijarAsync(int idConversacion, bool fijada, CancellationToken ct = default)
    {
        await using var cn = await AbrirAsync(ct);
        await cn.ExecuteAsync(new CommandDefinition(
            "UPDATE dbo.CONSULTAS_IA_CONVERSACION SET Fijada = @Fijada WHERE IdConversacion = @Id AND Usuario = @Usuario;",
            new { Id = idConversacion, Fijada = fijada, Usuario }, cancellationToken: ct));
    }

    public async Task MoverAsync(int idConversacion, int? idProyecto, CancellationToken ct = default)
    {
        await using var cn = await AbrirAsync(ct);
        var n = await cn.ExecuteAsync(new CommandDefinition("""
            UPDATE dbo.CONSULTAS_IA_CONVERSACION SET IdProyecto = @Proyecto
            WHERE IdConversacion = @Id AND Usuario = @Usuario
              AND (@Proyecto IS NULL OR EXISTS (SELECT 1 FROM dbo.CONSULTAS_IA_PROYECTO p WHERE p.IdProyecto = @Proyecto AND p.Usuario = @Usuario AND p.Baja = 0));
            """, new { Id = idConversacion, Proyecto = idProyecto, Usuario }, cancellationToken: ct));
        if (n == 0) throw new InvalidOperationException("No se pudo mover la consulta: el proyecto ya no existe.");
    }

    public async Task RenombrarAsync(int idConversacion, string titulo, CancellationToken ct = default)
    {
        var t = (titulo ?? string.Empty).Trim();
        if (t.Length == 0) throw new InvalidOperationException("Escribí un título.");
        await using var cn = await AbrirAsync(ct);
        await cn.ExecuteAsync(new CommandDefinition(
            "UPDATE dbo.CONSULTAS_IA_CONVERSACION SET Titulo = @Titulo WHERE IdConversacion = @Id AND Usuario = @Usuario;",
            new { Id = idConversacion, Titulo = t.Length > 200 ? t[..200] : t, Usuario }, cancellationToken: ct));
    }

    public async Task BorrarAsync(int idConversacion, CancellationToken ct = default)
    {
        await using var cn = await AbrirAsync(ct);
        await cn.ExecuteAsync(new CommandDefinition(
            "UPDATE dbo.CONSULTAS_IA_CONVERSACION SET Baja = 1, Fijada = 0 WHERE IdConversacion = @Id AND Usuario = @Usuario;",
            new { Id = idConversacion, Usuario }, cancellationToken: ct));
    }

    // ---- pregunta por audio ------------------------------------------------------------------------------------------

    /// <summary>Tope del audio de una pregunta: 2 minutos de opus pesan ~1 MB; esto deja margen sin llegar al de OpenAI.</summary>
    internal const int MaxBytesAudioPregunta = 8 * 1024 * 1024;

    public async Task ControlarAccesoAsync(CancellationToken ct = default)
    {
        await ControlarModuloAsync(ct);
        if (!(await config.GetPermisosAsync(ct)).PuedeUsar)
            throw new InvalidOperationException("Tu usuario no tiene habilitado el Asistente IA.");
    }

    public async Task<string> TranscribirPreguntaAsync(byte[] audio, string mimeType, CancellationToken ct = default)
    {
        if (audio is null || audio.Length < 1024)
            throw new InvalidOperationException("No se grabó nada. Mantené el micrófono activo mientras hablás y volvé a intentar.");
        if (audio.Length > MaxBytesAudioPregunta)
            throw new InvalidOperationException("El audio es muy largo. Hacé la pregunta en menos de 2 minutos.");

        await ControlarModuloAsync(ct);
        var permisos = await config.GetPermisosAsync(ct);
        if (!permisos.PuedeUsar)
            throw new InvalidOperationException("Tu usuario no tiene habilitado el Asistente IA.");
        await ControlarTopesAsync(permisos, ct);
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OPENAI_API_KEY")))
            throw new InvalidOperationException("Este servidor no tiene configurada la conexión con la IA. Consultá con ALFA NET.");

        var tipo = string.IsNullOrWhiteSpace(mimeType) ? "audio/webm" : mimeType.Split(';')[0].Trim().ToLowerInvariant();
        var extension = tipo.Contains("ogg") ? ".ogg" : tipo.Contains("mp4") ? ".mp4" : tipo.Contains("mpeg") ? ".mp3" : ".webm";
        var texto = await servicios.GetRequiredService<IConversacionAsistenteService>()
            .TranscribirAudioAsync(audio, "pregunta" + extension, tipo, ct);
        texto = (texto ?? string.Empty).Trim();
        if (texto.Length == 0)
            throw new InvalidOperationException("No se pudo entender el audio. Probá de nuevo, más cerca del micrófono, o escribí la consulta.");
        return texto.Length > MaxLargoPregunta ? texto[..MaxLargoPregunta] : texto;
    }

    // ---- preguntar ---------------------------------------------------------------------------------------------------

    public Task<ConsultasIaRespuestaDto> PreguntarAsync(int? idConversacion, int? idProyecto, string pregunta, CancellationToken ct = default)
        => PreguntarAsync(idConversacion, idProyecto, pregunta, null, ct);

    public async Task<ConsultasIaRespuestaDto> PreguntarAsync(int? idConversacion, int? idProyecto, string pregunta, ConsultasIaPlanilla? planilla, CancellationToken ct = default,
        Action<string>? alEscribir = null, string? rutaActual = null)
    {
        var texto = (pregunta ?? string.Empty).Trim();
        if (texto.Length == 0 && planilla is not null) texto = "¿Qué puedo hacer con esta planilla?";
        if (texto.Length == 0) throw new InvalidOperationException("Escribí tu consulta.");
        if (planilla is null && ConsultasIaPlanilla.DesdeTextoPegado(texto) is { } pegado)
        {
            planilla = pegado.Planilla;
            texto = pegado.Texto.Length > 0 ? pegado.Texto : "Te pegué esta lista.";
        }
        if (texto.Length > MaxLargoPregunta)
        {
            if (planilla is not null || texto.Length > ConsultasIaPlanilla.MaxTexto)
                throw new InvalidOperationException("Es un texto muy largo para mandarlo por acá. Adjuntalo con el clip, como Excel o como archivo de texto.");
            planilla = ConsultasIaPlanilla.DeTexto(texto);
            var renglon = texto.Split('\n')[0].Trim();
            texto = renglon.Length > 200 ? renglon[..200] + "…" : renglon;
        }

        // Cuánto tarda cada paso (2026-12-17: un "Hola" tardó casi un minuto en producción y la IA había contestado en 1-2 s).
        var etapas = new ConsultasIaEtapas();
        await ControlarModuloAsync(ct);
        etapas.Marca("modulo");
        var permisos = await config.GetPermisosAsync(ct);
        etapas.Marca("permisos");
        if (!permisos.PuedeUsar)
            throw new InvalidOperationException("Tu usuario no tiene habilitado el Asistente IA.");
        if ((await conexionDatos.ResolverAsync(ct)).Error is { } errorBase)
            throw new InvalidOperationException(errorBase);
        etapas.Marca("conexion");
        await ControlarTopesAsync(permisos, ct);
        etapas.Marca("topes");
        var apiKey = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new InvalidOperationException("Este servidor no tiene configurada la conexión con la IA. Consultá con ALFA NET.");

        var usuarioActual = Usuario;
        int idConv;
        var historial = new List<(string Pregunta, string? Respuesta)>();
        await using (var cn = await AbrirAsync(ct))
        {
            if (idConversacion is int existente)
            {
                var es = await cn.ExecuteScalarAsync<int>(new CommandDefinition(
                    "SELECT COUNT(*) FROM dbo.CONSULTAS_IA_CONVERSACION WHERE IdConversacion = @Id AND Usuario = @Usuario AND Baja = 0;",
                    new { Id = existente, Usuario = usuarioActual }, cancellationToken: ct));
                if (es == 0) throw new InvalidOperationException("La consulta ya no existe. Empezá una nueva.");
                idConv = existente;
                historial = (await cn.QueryAsync<(string Pregunta, string? Respuesta, string? HerramientasJson)>(new CommandDefinition($"""
                    SELECT Pregunta, Respuesta, HerramientasJson FROM (
                        SELECT TOP ({MensajesDeContexto}) IdMensaje, Pregunta, Respuesta, HerramientasJson FROM dbo.CONSULTAS_IA_MENSAJE
                        WHERE IdConversacion = @Id AND Error IS NULL ORDER BY IdMensaje DESC) x
                    ORDER BY IdMensaje;
                    """, new { Id = idConv }, cancellationToken: ct)))
                    .Select(h => (h.Pregunta, ConEstadoDeTareas(h.Respuesta, h.HerramientasJson))).ToList();
            }
            else
            {
                var titulo = (planilla is null ? texto : $"{texto} ({planilla.Nombre})").ReplaceLineEndings(" ");
                idConv = await cn.ExecuteScalarAsync<int>(new CommandDefinition("""
                    INSERT INTO dbo.CONSULTAS_IA_CONVERSACION (Usuario, IdProyecto, Titulo)
                    SELECT @Usuario, p.IdProyecto, @Titulo
                    FROM (SELECT 1 AS x) uno
                    LEFT JOIN dbo.CONSULTAS_IA_PROYECTO p ON p.IdProyecto = @Proyecto AND p.Usuario = @Usuario AND p.Baja = 0;
                    SELECT CAST(SCOPE_IDENTITY() AS int);
                    """, new { Usuario = usuarioActual, Proyecto = idProyecto, Titulo = titulo.Length > 80 ? titulo[..77] + "..." : titulo },
                    cancellationToken: ct));
            }
        }

        etapas.Marca("historial");
        var modelo = await config.GetModeloAsync(ct);
        var email = EmailParaLaIa(await config.GetEmailModoAsync(ct), permisos.EnviaEmails);
        if (email == EmailEnPrompt.Ia)
            await using (var cn = await AbrirAsync(ct))
                if (!await ConsultasIaConfigService.TieneEmailAsync(cn, ct)) email = EmailEnPrompt.SoloBoton;
        etapas.Marca("config");
        var sw = Stopwatch.StartNew();
        var negocio = await rubros.GetContextoIaAsync(session.GetActiveSession()?.BaseId ?? 0, ct);
        etapas.Marca("rubros");
        var presupuestos = servicios.GetService<IConsultasIaPresupuestoService>();
        var conPresupuesto = presupuestos is not null && await presupuestos.DisponibleAsync(ct);
        etapas.Marca("presupuestos");
        // Artículos: el resumen lo ve quien entra a Artículos; las tareas, además, con el permiso "Hace tareas".
        var tareas = servicios.GetService<IConsultasIaTareasService>();
        var conArticulos = tareas is not null && await tareas.DisponibleAsync(ct);
        etapas.Marca("articulos");
        // Altas de clientes / proveedores (planilla o chat): con "Hace tareas" y acceso a la pantalla de cada uno.
        var clientes = servicios.GetService<ConsultasIaClientesTareas>();
        var cuentas = clientes is not null && permisos.HaceTareas ? await clientes.PermitidosAsync(ct) : new ConsultasIaClientesTareas.Permitidos(false, false);
        etapas.Marca("clientes");
        // Oportunidades del CRM (2026-12-16): con "Hace tareas" y acceso al CRM.
        var crm = servicios.GetService<ConsultasIaCrmTareas>();
        var conCrm = crm is not null && permisos.HaceTareas && await crm.DisponibleAsync(ct);
        etapas.Marca("crm");
        // Qué datos puede consultar Alfi para este usuario: las áreas de las pantallas que ve (2026-12-17).
        var accesos = await AccesosAsync(ct);
        etapas.Marca("accesos");
        var quien = await QuienPreguntaAsync(usuarioActual, ct);
        etapas.Marca("quien");
        // Las acciones (recordatorios) anotan en esta charla lo que pase después.
        if (servicios.GetService<ConsultasIaCharlaActual>() is { } charla) charla.IdConversacion = idConv;
        tareas?.EmpezarPregunta();
        var resultado = await ConversarAsync(apiKey, modelo, texto, historial, permisos.VeCostos, email, negocio, $"u:{usuarioActual} c:{idConv}", ct,
            conPresupuesto ? presupuestos : null, conArticulos ? tareas : null, conArticulos && permisos.HaceTareas, planilla,
            cuentas.Alguno ? clientes : null, cuentas, conCrm ? crm : null, accesos, quien, permisos.HaceTareas, alEscribir,
            await UbicacionAsync(rutaActual, ct), AdjuntoDeLaCharla(idConv, planilla));
        sw.Stop();
        etapas.Marca("ia");
        var creditos = await CreditosAsync(resultado.ModeloUsado ?? modelo, resultado.Entrada, resultado.Cacheada, resultado.Salida, ct);
        etapas.Marca("creditos");

        var mensaje = new ConsultasIaMensajeDto
        {
            Pregunta = planilla is null ? texto : $"{ConsultasIaFuenteAyuda.MarcaPlanilla} {planilla.Nombre} ({planilla.Descripcion})\n{texto}",
            Respuesta = resultado.Respuesta,
            Herramientas = resultado.Llamadas,
            Creditos = creditos,
            DuracionMs = (int)Math.Min(sw.ElapsedMilliseconds, int.MaxValue),
            Error = resultado.Error,
            FechaHora = DateTime.Now,
            Email = resultado.Error is null ? resultado.Email : null
        };
        await using (var cn = await AbrirAsync(ct))
        {
            if (mensaje.Email is { } preparado) await CompletarAdjuntosAsync(cn, preparado, mensaje.Herramientas, idConv, ct);
            var conEmail = mensaje.Email is not null;
            mensaje.IdMensaje = await cn.ExecuteScalarAsync<int>(new CommandDefinition($"""
                INSERT INTO dbo.CONSULTAS_IA_MENSAJE (IdConversacion, Usuario, Pregunta, Respuesta, HerramientasJson, Modelo, TokensEntrada, TokensSalida,
                                                      Creditos, DuracionMs, Error, FechaHora{(conEmail ? ", EmailJson" : "")})
                VALUES (@IdConversacion, @Usuario, @Pregunta, @Respuesta, @HerramientasJson, @Modelo, @Entrada, @Salida, @Creditos, @DuracionMs, @Error, @FechaHora{(conEmail ? ", @EmailJson" : "")});
                UPDATE dbo.CONSULTAS_IA_CONVERSACION SET FechaUltimo = @FechaHora WHERE IdConversacion = @IdConversacion;
                SELECT CAST(SCOPE_IDENTITY() AS int);
                """, new
            {
                IdConversacion = idConv, Usuario = usuarioActual, mensaje.Pregunta, mensaje.Respuesta,
                HerramientasJson = JsonSerializer.Serialize(mensaje.Herramientas, Json), Modelo = resultado.ModeloUsado ?? modelo,
                resultado.Entrada, resultado.Salida, mensaje.Creditos, mensaje.DuracionMs, Error = Recortar(mensaje.Error, 1000), mensaje.FechaHora,
                EmailJson = conEmail ? JsonSerializer.Serialize(mensaje.Email, Json) : null
            }, cancellationToken: ct));
        }
        etapas.Marca("grabar");
        await AvisarSiTardoAsync(etapas, mensaje.IdMensaje);
        return new ConsultasIaRespuestaDto(idConv, mensaje);
    }

    // Lo adjunto queda a mano mientras sigue la charla (2026-12-30): si Alfi preguntaba qué columna era cada dato, al contestarle
    // ya no tenía la planilla y había que adjuntarla de nuevo. Un PDF o una foto van enteros a la IA: se repiten solo un par de veces.
    private const int CharlasConAdjunto = 3, VecesUnArchivo = 2;
    private readonly List<(int IdConversacion, ConsultasIaPlanilla Adjunto, int Quedan)> _adjuntos = [];

    internal ConsultasIaPlanilla? AdjuntoDeLaCharla(int idConversacion, ConsultasIaPlanilla? nuevo)
    {
        var i = _adjuntos.FindIndex(a => a.IdConversacion == idConversacion);
        if (nuevo is not null)
        {
            if (i >= 0) _adjuntos.RemoveAt(i);
            _adjuntos.Add((idConversacion, nuevo, nuevo.EsTabla ? int.MaxValue : VecesUnArchivo));
            if (_adjuntos.Count > CharlasConAdjunto) _adjuntos.RemoveAt(0);
            return null;
        }
        if (i < 0) return null;
        var (_, adjunto, quedan) = _adjuntos[i];
        if (quedan <= 1) _adjuntos.RemoveAt(i); else _adjuntos[i] = (idConversacion, adjunto, quedan - 1);
        return adjunto;
    }

    /// <summary>Lo que tarda cada paso queda en el log; si la respuesta tardó mucho, también en AUX_ERR (como aviso).</summary>
    private async Task AvisarSiTardoAsync(ConsultasIaEtapas etapas, int idMensaje)
    {
        var detalle = etapas.Detalle();
        servicios.GetService<ILogger<ConsultasIaService>>()?.LogInformation("Asistente IA: respuesta {IdMensaje} en {Total} ms ({Detalle}).", idMensaje, etapas.TotalMs, detalle);
        if (etapas.TotalMs < ConsultasIaEtapas.LentoMs) return;
        try
        {
            await events.LogErrorAsync(Modulo, "RespuestaLenta", new TimeoutException($"La respuesta tardó {etapas.TotalMs / 1000} s: {detalle}"),
                "El Asistente IA tardó en responder.", new { idMensaje, totalMs = etapas.TotalMs, detalle }, AppEventSeverity.Warning, CancellationToken.None);
        }
        catch (Exception) { /* el aviso no frena la respuesta */ }
    }

    // ---- módulo (contrato / prueba sin cargo) -----------------------------------------------------------------------

    /// <summary>Estado del módulo para el cliente de la base. Null si el módulo no está definido o la central no responde (no bloquea).</summary>
    private async Task<ConsultasIaModuloDto?> LeerModuloAsync(CancellationToken ct)
    {
        try
        {
            return await central.GetModuloClienteActualAsync(ConsultasIaClaves.CodigoModuloCentral, ct) is { } r
                ? ConsultasIaModuloDto.Desde(r.IdCliente, r.Modulo, DateTime.UtcNow)
                : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await events.LogErrorAsync(Modulo, "LeerModulo", ex, "No se pudo leer el estado del módulo Asistente IA; se deja usar.", ct: CancellationToken.None);
            return null;
        }
    }

    /// <summary>Sin contrato ni prueba vigente no se consulta (ALFA NET entra igual, para soporte).</summary>
    private async Task ControlarModuloAsync(CancellationToken ct)
    {
        if (usuario.CurrentUser?.SuperAdmin == true) return;
        if (await LeerModuloAsync(ct) is { Habilitado: false, Motivo: var motivo })
            throw new InvalidOperationException(motivo ?? "El Asistente IA no está contratado para tu empresa.");
    }

    /// <summary>
    /// ¿Puede el usuario activar la prueba él mismo? Solo un administrador de la base (TA_USUARIOS), con el módulo cargado en la
    /// central, sin haber usado ya la prueba ni estar suspendido, y con días de prueba en el plan. Si algo no se puede leer, no.
    /// </summary>
    private async Task<(bool Puede, int Dias)> PruebaAutomaticaAsync(ConsultasIaModuloDto? modulo, CancellationToken ct)
    {
        if (modulo is null || modulo.Estado.Equals(ClienteModuloEstados.Suspendido, StringComparison.OrdinalIgnoreCase)) return (false, 0);
        try
        {
            if (!await config.EsAdministradorAsync(ct)) return (false, 0);
            if (modulo.Habilitado) return (true, 0);   // ya tiene el módulo: solo falta habilitar la base
            var dias = await central.GetDiasPruebaModuloAsync(modulo.IdModulo, ct);
            return (dias > 0, dias);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await events.LogErrorAsync(Modulo, "PruebaAutomatica", ex, "No se pudo ver si la prueba del Asistente IA se puede activar sola.", ct: CancellationToken.None);
            return (false, 0);
        }
    }

    /// <summary>
    /// Activa la prueba sin esperar a ALFA NET: habilita la base (usuario SQL de solo lectura, como el Habilitar de /admin) y
    /// deja el módulo en prueba por los días del plan. Los administradores de la base ya pueden consultar sin configurar nada
    /// (ver ConsultasIaConfigService.GetPermisosAsync); al resto lo habilitan ellos en Configuración.
    /// </summary>
    private async Task ActivarPruebaAsync(ConsultasIaContextoDto ctx, CancellationToken ct)
    {
        var idBase = session.GetActiveSession()?.BaseId ?? 0;
        if (idBase <= 0) throw new InvalidOperationException("No hay una base activa en la sesión.");
        var quien = Usuario;
        var baseHabilitada = false;
        if ((await conexionDatos.ResolverAsync(ct)).Error == ConsultasIaConexionResolver.NoHabilitada)
        {
            await servicios.GetRequiredService<ICentralMcpService>().HabilitarBaseAutoservicioAsync(idBase, quien, ct);
            ConsultasIaConexionResolver.Olvidar(idBase);
            baseHabilitada = true;
        }
        if (ctx.Modulo is { Habilitado: false } m)
            await central.IniciarPruebaModuloAsync(m.IdCliente, m.IdModulo, ctx.DiasPrueba, $"prueba-auto:{quien}", ct);

        await events.LogAuditAsync(Modulo, "ActivarPrueba", "ConsultasIA", ctx.Modulo?.IdCliente ?? "",
            $"Activó la prueba sin cargo del Asistente IA ({ctx.DiasPrueba} días).", new { idBase, baseHabilitada, ctx.DiasPrueba }, ct);
        await AvisarPedidoAsync(ctx, false, ct, autoActivada: true);   // aviso informativo: si no sale, la prueba igual quedó
    }

    public async Task SolicitarModuloAsync(CancellationToken ct = default)
    {
        var ctx = await GetContextoAsync(ct);
        if (!ctx.OfrecerPrueba) return;   // ya lo tiene

        // Un administrador la activa en el momento; si algo falla, queda el pedido a ALFA NET con el motivo.
        string? errorAuto = null;
        if (ctx.PuedeActivarPrueba)
        {
            try
            {
                await ActivarPruebaAsync(ctx, ct);
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                errorAuto = ex.Message;
                await events.LogErrorAsync(Modulo, "ActivarPrueba", ex, "No se pudo activar sola la prueba del Asistente IA; queda como pedido.", ct: CancellationToken.None);
                if (ctx.PruebaPedida is not null)
                    throw new InvalidOperationException("No se pudo activar la prueba: " + errorAuto + " Ya le avisamos a ALFA NET, se van a comunicar.");
            }
        }
        if (ctx.PruebaPedida is not null) return;   // ya lo pidieron hace poco

        // 1) La solicitud en la central (Administrar → Solicitudes), si el módulo está cargado.
        var registrada = false;
        if (ctx.Modulo is { PuedeSolicitar: true } m)
        {
            try
            {
                await central.SolicitarModuloAsync(new SolicitarModuloRequest { IdCliente = m.IdCliente, IdModulo = m.IdModulo, SolicitadoPor = Usuario }, ct);
                registrada = true;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await events.LogErrorAsync(Modulo, "SolicitarModulo", ex, "No se pudo registrar la solicitud del Asistente IA en la central.", ct: CancellationToken.None);
            }
        }

        // 2) El mail a administración de ALFA NET (siempre: es el aviso para llamar al cliente).
        var avisado = await AvisarPedidoAsync(ctx, registrada, ct, errorAuto: errorAuto);
        if (!registrada && !avisado)
            throw new InvalidOperationException("No pudimos mandar el pedido. Probá de nuevo en un rato o escribinos por el chat de soporte.");

        await GuardarPedidoPruebaAsync(ct);
        await events.LogAuditAsync(Modulo, "PedirPrueba", "ConsultasIA", ctx.Modulo?.IdCliente ?? usuario.CurrentUser?.IdCliente ?? "",
            ctx.PruebaUsada ? "Pidió contratar el Asistente IA." : "Pidió la prueba sin cargo del Asistente IA.",
            new { registrada, avisado, ctx.Modulo?.Estado }, ct);
    }

    internal sealed record PedidoPrueba(DateTime Fecha, string Usuario);

    private async Task<PedidoPrueba?> LeerPedidoPruebaAsync(CancellationToken ct)
    {
        try
        {
            await using var cn = await AbrirAsync(ct);
            var valor = await cn.ExecuteScalarAsync<string?>(new CommandDefinition(
                "SELECT TOP (1) CAST(VALOR AS nvarchar(200)) FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = @Clave;",
                new { Clave = ConsultasIaClaves.PedidoPrueba }, cancellationToken: ct));
            return LeerPedido(valor, DateTime.Now);
        }
        catch (SqlException) { return null; }
    }

    internal static PedidoPrueba? LeerPedido(string? valor, DateTime ahora)
    {
        var partes = (valor ?? string.Empty).Split('|', 2);
        if (!DateTime.TryParseExact(partes[0].Trim(), "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var fecha)) return null;
        if ((ahora - fecha).TotalDays > ConsultasIaClaves.DiasEntrePedidos) return null;
        return new PedidoPrueba(fecha, partes.Length > 1 ? partes[1].Trim() : string.Empty);
    }

    private async Task GuardarPedidoPruebaAsync(CancellationToken ct)
    {
        await using var cn = await AbrirAsync(ct);
        await cn.ExecuteAsync(new CommandDefinition("""
            UPDATE dbo.TA_CONFIGURACION SET VALOR = @Valor, FechaHora_Modificacion = GETDATE() WHERE UPPER(LTRIM(RTRIM(CLAVE))) = @Clave;
            IF @@ROWCOUNT = 0 INSERT INTO dbo.TA_CONFIGURACION (GRUPO, CLAVE, VALOR, FechaHora_Grabacion) VALUES (N'CONSULTAS_IA', @Clave, @Valor, GETDATE());
            """, new { Clave = ConsultasIaClaves.PedidoPrueba, Valor = $"{DateTime.Now:yyyy-MM-dd HH:mm}|{Recortar(Usuario, 100)}" }, cancellationToken: ct));
    }

    /// <summary>Mail a administración con quién lo pide, de qué empresa y qué hay que hacer para activarlo. False si no salió.</summary>
    private async Task<bool> AvisarPedidoAsync(ConsultasIaContextoDto ctx, bool registrada, CancellationToken ct, bool autoActivada = false, string? errorAuto = null)
    {
        var destino = (configuration["ConsultasIa:EmailPedidos"] ?? string.Empty).Trim();
        if (!CorreoSalienteService.EsMailValido(destino)) destino = ConsultasIaClaves.EmailPedidosPorDefecto;
        var cuenta = correo.CuentaAlfaNet("AlfaCore");
        if (cuenta is null)
        {
            await events.LogErrorAsync(Modulo, "PedirPruebaEmail", new InvalidOperationException("Falta configurar RegistroPublico:Email* en el servidor."),
                "No se pudo avisar por mail el pedido del Asistente IA.", ct: CancellationToken.None);
            return false;
        }
        var u = usuario.CurrentUser;
        var sesion = session.GetActiveSession();
        var datos = new PedidoPruebaMail(
            Empresa: u?.RazonSocial ?? string.Empty,
            IdCliente: ctx.Modulo?.IdCliente ?? u?.IdCliente ?? string.Empty,
            IdBase: sesion?.BaseId ?? 0,
            Base: sesion?.Nombre ?? string.Empty,
            Usuario: Usuario,
            EmailUsuario: u?.Email ?? string.Empty,
            Situacion: ctx.Motivo ?? string.Empty,
            Contratar: ctx.PruebaUsada,
            SolicitudRegistrada: registrada,
            Negocio: await rubros.GetContextoIaAsync(sesion?.BaseId ?? 0, ct),
            AutoActivada: autoActivada,
            DiasPrueba: ctx.DiasPrueba,
            ErrorAuto: errorAuto);
        try
        {
            await using var cn = await AbrirAsync(ct);
            await correo.EnviarAsync(cn, cuenta, [destino], AsuntoPedido(datos), CuerpoPedido(datos), [], ct);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await events.LogErrorAsync(Modulo, "PedirPruebaEmail", ex, "No se pudo avisar por mail el pedido del Asistente IA.", new { destino }, ct: CancellationToken.None);
            return false;
        }
    }

    internal sealed record PedidoPruebaMail(string Empresa, string IdCliente, int IdBase, string Base, string Usuario, string EmailUsuario,
        string Situacion, bool Contratar, bool SolicitudRegistrada, string? Negocio, bool AutoActivada = false, int DiasPrueba = 0, string? ErrorAuto = null);

    internal static string AsuntoPedido(PedidoPruebaMail d) =>
        $"[Asistente IA] {(d.AutoActivada ? "Activó la prueba sin cargo" : d.Contratar ? "Quiere contratarlo" : "Pide la prueba sin cargo")}: {(string.IsNullOrWhiteSpace(d.Empresa) ? "cliente " + d.IdCliente : d.Empresa.Trim())}";

    internal static string CuerpoPedido(PedidoPruebaMail d)
    {
        static string H(string? s) => System.Net.WebUtility.HtmlEncode(s ?? string.Empty);
        static string Fila(string k, string? v) => string.IsNullOrWhiteSpace(v) ? "" : $"<tr><td style=\"padding:4px 12px 4px 0;color:#555\">{H(k)}</td><td style=\"padding:4px 0\"><strong>{H(v)}</strong></td></tr>";
        var sb = new StringBuilder();
        if (d.AutoActivada)
        {
            sb.Append($"<p>Un administrador del cliente <strong>activó solo la prueba sin cargo del Asistente IA</strong> ({d.DiasPrueba} días). ");
            sb.Append("No hay que hacer nada: la base ya quedó habilitada. Es un buen momento para llamarlo y acompañarlo en la prueba.</p>");
            sb.Append("<table style=\"border-collapse:collapse;font-family:Arial,sans-serif;font-size:14px\">");
            sb.Append(Fila("Empresa", d.Empresa)).Append(Fila("Cliente", d.IdCliente))
              .Append(Fila("Base", d.IdBase > 0 ? $"{d.IdBase} · {d.Base}" : d.Base))
              .Append(Fila("Usuario", d.Usuario)).Append(Fila("Email del usuario", d.EmailUsuario))
              .Append(Fila("Rubro", d.Negocio)).Append(Fila("Fecha", DateTime.Now.ToString("dd/MM/yyyy HH:mm")));
            sb.Append("</table>");
            return sb.ToString();
        }
        if (!string.IsNullOrWhiteSpace(d.ErrorAuto))
            sb.Append($"<p style=\"color:#b00020\">Intentó activar la prueba solo pero falló: <strong>{H(d.ErrorAuto)}</strong>. Hay que activarlo a mano.</p>");
        sb.Append($"<p>{(d.Contratar ? "Un cliente que ya usó la prueba <strong>quiere contratar el Asistente IA</strong>." : "Un cliente <strong>pidió la prueba sin cargo del Asistente IA</strong>.")} Contactalo para activarlo.</p>");
        sb.Append("<table style=\"border-collapse:collapse;font-family:Arial,sans-serif;font-size:14px\">");
        sb.Append(Fila("Empresa", d.Empresa)).Append(Fila("Cliente", d.IdCliente))
          .Append(Fila("Base", d.IdBase > 0 ? $"{d.IdBase} · {d.Base}" : d.Base))
          .Append(Fila("Usuario", d.Usuario)).Append(Fila("Email del usuario", d.EmailUsuario))
          .Append(Fila("Situación", d.Situacion)).Append(Fila("Rubro", d.Negocio))
          .Append(Fila("Fecha", DateTime.Now.ToString("dd/MM/yyyy HH:mm")));
        sb.Append("</table>");
        sb.Append("<p><strong>Para activarlo:</strong></p><ol>");
        sb.Append("<li>Administrar → el cliente → Bases → columna <em>Asistente IA</em> → <strong>Habilitar</strong> (desde el servidor de producción).</li>");
        sb.Append("<li>Administrar → Módulos: asignarle <strong>CONSULTAS_IA</strong> con el plan (arranca en prueba con los días del plan).</li>");
        sb.Append("<li>En la base, Asistente IA → Configuración: habilitar a los usuarios.</li></ol>");
        if (d.SolicitudRegistrada) sb.Append("<p>La solicitud también quedó en <strong>Administrar → Solicitudes</strong>.</p>");
        return sb.ToString();
    }

    private async Task ControlarTopesAsync(ConsultasIaPermisos permisos, CancellationToken ct)
    {
        if (iaConsumo.Disponible && await iaConsumo.GetTopeEstadoBaseActivaAsync(ct) is { Alcanzado: true } tope)
            throw new InvalidOperationException($"Se llegó al tope de créditos de IA de este mes ({tope.TopeCreditos:N0}). " +
                                                "Las consultas vuelven el mes que viene o al ampliar el plan (Administrar > Consumo IA).");
        if (permisos.TopeCreditosMes is int propio && propio >= 0)
        {
            var creditos = await config.GetCreditosAsync(permisos, ct);
            if (creditos is not null && creditos.UsadosUsuario >= propio)
                throw new InvalidOperationException($"Llegaste a tu tope de {propio:N0} créditos de este mes para el Asistente IA. " +
                                                    "Pedile a quien administra el sistema que lo amplíe.");
        }
    }

    internal sealed record ResultadoChat(string? Respuesta, List<ConsultasIaLlamadaDto> Llamadas, int Entrada, int Cacheada, int Salida, string? ModeloUsado, string? Error)
    {
        /// <summary>Email que preparó la IA (si lo pidió el usuario y la base lo permite).</summary>
        public ConsultasIaEmailDto? Email { get; set; }
    }

    private async Task<ResultadoChat> ConversarAsync(string apiKey, string modelo, string pregunta, IReadOnlyList<(string Pregunta, string? Respuesta)> historial,
        bool veCostos, EmailEnPrompt email, string? negocio, string referencia, CancellationToken ct, IConsultasIaPresupuestoService? presupuestos = null,
        IConsultasIaTareasService? tareas = null, bool conTareas = false, ConsultasIaPlanilla? planilla = null, ConsultasIaClientesTareas? clientes = null,
        ConsultasIaClientesTareas.Permitidos? cuentas = null, ConsultasIaCrmTareas? crm = null, ConsultasIaAccesos? accesos = null, string? quien = null,
        bool conAcciones = false, Action<string>? alEscribir = null, string? ubicacion = null, ConsultasIaPlanilla? adjuntoAnterior = null)
    {
        var yaEstaba = planilla is null && adjuntoAnterior is not null;
        planilla ??= adjuntoAnterior;
        var acciones = conAcciones ? servicios.GetService<AlfiAcciones>() : null;
        cuentas = clientes is null ? new ConsultasIaClientesTareas.Permitidos(false, false) : cuentas ?? new ConsultasIaClientesTareas.Permitidos(true, false);
        accesos ??= await AccesosAsync(ct);
        var mensajes = new JsonArray { new JsonObject { ["role"] = "system", ["content"] = PromptSistema(veCostos, DateTime.Today, usuario.CurrentUser?.RazonSocial, email, negocio,
            presupuestos is not null, tareas is not null && conTareas, cuentas.Clientes, cuentas.Proveedores, crm is not null, accesos, quien,
            acciones is not null) } };
        ConsultasIaEmailDto? preparado = null;
        ResultadoChat Fin(ResultadoChat r) { r.Email = preparado; return r; }
        foreach (var (p, r) in historial)
        {
            // Sin pregunta: lo dijo Alfi solo (el aviso de un recordatorio).
            if (!string.IsNullOrWhiteSpace(p)) mensajes.Add(new JsonObject { ["role"] = "user", ["content"] = p });
            if (!string.IsNullOrWhiteSpace(r)) mensajes.Add(new JsonObject { ["role"] = "assistant", ["content"] = r });
        }
        // Al final y no en las instrucciones: cambia de una pregunta a otra (y así el proveedor reutiliza lo anterior).
        if (PromptUbicacion(ubicacion) is { } donde) mensajes.Add(new JsonObject { ["role"] = "system", ["content"] = donde });
        mensajes.Add(new JsonObject { ["role"] = "user", ["content"] = ContenidoUsuario(pregunta, planilla, yaEstaba) });

        var llamadas = new List<ConsultasIaLlamadaDto>();
        int entrada = 0, cacheada = 0, salida = 0;
        string? modeloUsado = null;
        var http = httpClientFactory.CreateClient();
        http.Timeout = TimeSpan.FromSeconds(90);
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        try
        {
            for (var ronda = 0; ronda <= MaxRondas; ronda++)
            {
                var payload = new JsonObject
                {
                    ["model"] = modelo,
                    ["messages"] = mensajes.DeepClone(),
                    ["tools"] = ConsultasIaHerramientas.ParaOpenAi(email == EmailEnPrompt.Ia, presupuestos is not null, HerramientasDeTareas(tareas, conTareas, planilla, cuentas, crm is not null, acciones is null ? null : accesos), accesos),
                    // En la última ronda tiene que contestar con lo que ya tiene.
                    ["tool_choice"] = ronda == MaxRondas ? "none" : "auto"
                };
                if (ConversacionAsistenteService.SupportsCustomTemperature(modelo)) payload["temperature"] = 0.2;
                if (ConversacionAsistenteService.EsfuerzoRazonamiento(modelo) is { } esfuerzo) payload["reasoning_effort"] = esfuerzo;

                var (ok, status, cuerpo) = await LlamarIaAsync(http, payload, alEscribir, ct);
                if (!ok)
                {
                    var codigo = await events.LogErrorAsync(Modulo, "OpenAI", new HttpRequestException($"OpenAI {status}"),
                        "La IA no respondió.", new { modelo, ronda, status, cuerpo = Recortar(cuerpo, 1500) }, ct: CancellationToken.None);
                    return new ResultadoChat(null, llamadas, entrada, cacheada, salida, modeloUsado,
                        $"La IA no respondió (código {codigo}). Probá de nuevo en unos minutos.");
                }

                using var doc = JsonDocument.Parse(cuerpo);
                var raiz = doc.RootElement;
                iaUso?.Registrar(ConsultasIaClaves.FuncionIaUso, raiz, modelo, referencia);
                var tokens = IaUsoTokens.Desde(raiz);
                entrada += tokens.Entrada; cacheada += tokens.EntradaCacheada; salida += tokens.Salida;
                modeloUsado = IaUsoTokens.Modelo(raiz, modelo);

                var mensaje = raiz.GetProperty("choices")[0].GetProperty("message");
                var toolCalls = mensaje.TryGetProperty("tool_calls", out var tc) && tc.ValueKind == JsonValueKind.Array && tc.GetArrayLength() > 0 ? tc : (JsonElement?)null;
                if (toolCalls is null || ronda == MaxRondas)
                {
                    var texto = mensaje.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
                    return Fin(new ResultadoChat(string.IsNullOrWhiteSpace(texto) ? "No obtuve una respuesta. Probá reformular la consulta." : texto.Trim(),
                        llamadas, entrada, cacheada, salida, modeloUsado, null));
                }

                mensajes.Add(JsonNode.Parse(mensaje.GetRawText()));
                foreach (var call in toolCalls.Value.EnumerateArray())
                {
                    var id = call.GetProperty("id").GetString() ?? "";
                    var fn = call.GetProperty("function");
                    var nombre = fn.GetProperty("name").GetString();
                    var argsTexto = fn.TryGetProperty("arguments", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString() ?? "{}" : "{}";
                    if (nombre == ConsultasIaHerramientas.PrepararEmail && email == EmailEnPrompt.Ia)
                    {
                        // No se manda nada: queda preparado para que el usuario lo revise y lo confirme en pantalla.
                        var (respuestaEmail, dto) = PrepararEmail(argsTexto);
                        preparado = dto ?? preparado;
                        mensajes.Add(new JsonObject { ["role"] = "tool", ["tool_call_id"] = id, ["content"] = respuestaEmail });
                        continue;
                    }
                    if (nombre == ConsultasIaPresupuestoService.Herramienta && presupuestos is not null)
                    {
                        // No se graba: queda preparado para abrirlo en Carga directa.
                        var (paraModeloPresupuesto, llamadaPresupuesto) = await presupuestos.PrepararAsync(argsTexto, ct);
                        llamadas.Add(llamadaPresupuesto);
                        mensajes.Add(new JsonObject { ["role"] = "tool", ["tool_call_id"] = id, ["content"] = paraModeloPresupuesto });
                        continue;
                    }
                    if (ConsultasIaTareasService.EsHerramienta(nombre) && tareas is not null)
                    {
                        // Tareas: no se cambia nada, queda la vista previa pendiente de que el usuario la confirme.
                        if (ConsultasIaTareasService.EsTarea(nombre) && !conTareas)
                        {
                            mensajes.Add(new JsonObject { ["role"] = "tool", ["tool_call_id"] = id,
                                ["content"] = JsonSerializer.Serialize(new { resultado = "sin_permiso", indicacion = ConsultasIaTareasService.ReglasPromptSinPermiso }) });
                            continue;
                        }
                        var (paraModeloTarea, llamadaTarea) = ConsultasIaTareasService.UsaPlanilla(nombre)
                            ? planilla is not { EsTabla: true }
                                ? (JsonSerializer.Serialize(new { resultado = "error", indicacion = "No hay ninguna planilla adjunta en este mensaje: pedile que la adjunte de nuevo." }),
                                   new ConsultasIaLlamadaDto { Herramienta = nombre, Error = "No hay planilla adjunta." })
                                : nombre == ConsultasIaTareasService.PreciosPlanilla
                                    ? await tareas.PrepararPreciosDesdePlanillaAsync(planilla, argsTexto, veCostos, ct)
                                    : await tareas.PrepararAltaDesdePlanillaAsync(planilla, argsTexto, veCostos, ct)
                            : await tareas.PrepararAsync(nombre!, argsTexto, veCostos, ct);
                        llamadas.Add(llamadaTarea);
                        mensajes.Add(new JsonObject { ["role"] = "tool", ["tool_call_id"] = id, ["content"] = paraModeloTarea });
                        continue;
                    }
                    if (ConsultasIaCrmTareas.EsHerramienta(nombre) && crm is not null)
                    {
                        // Oportunidades del CRM: no se graba nada, queda la vista previa pendiente de que el usuario la confirme.
                        var (paraModeloCrm, llamadaCrm) = await crm.PrepararAsync(nombre!, planilla, argsTexto, ct);
                        llamadas.Add(llamadaCrm);
                        mensajes.Add(new JsonObject { ["role"] = "tool", ["tool_call_id"] = id, ["content"] = paraModeloCrm });
                        continue;
                    }
                    if (ConsultasIaClientesTareas.EsHerramienta(nombre) && clientes is not null)
                    {
                        // Alta de clientes / proveedores: no se graba nada, queda la vista previa pendiente de que el usuario la confirme.
                        var (paraModeloClientes, llamadaClientes) = await clientes.PrepararAsync(nombre!, planilla is { EsTabla: true } ? planilla : null, argsTexto, ct);
                        llamadas.Add(llamadaClientes);
                        mensajes.Add(new JsonObject { ["role"] = "tool", ["tool_call_id"] = id, ["content"] = paraModeloClientes });
                        continue;
                    }
                    if (nombre == RecordatoriosAccionesAlfi.Ver)
                    {
                        // Solo lectura: sus recordatorios pendientes, recién leídos (no los del comienzo de la charla).
                        var verRec = servicios.GetService<IRecordatoriosService>() is { } rec
                            ? await RecordatoriosAccionesAlfi.VerAsync(rec, ct)
                            : JsonSerializer.Serialize(new { error = "Los recordatorios no están disponibles." });
                        mensajes.Add(new JsonObject { ["role"] = "tool", ["tool_call_id"] = id, ["content"] = verRec });
                        continue;
                    }
                    if (nombre == PlantillasAccionesAlfi.Ver)
                    {
                        // Solo lectura: las plantillas de WhatsApp y su estado (el permiso lo controla VerAsync).
                        var verPlantillas = accesos?.PuedeRuta(PlantillasAccionesAlfi.Ruta) == true && servicios.GetService<PlantillasAccionesAlfi>() is { } pl
                            ? await pl.VerAsync(ct)
                            : JsonSerializer.Serialize(new { error = "Tu usuario no tiene acceso a Conversaciones." });
                        mensajes.Add(new JsonObject { ["role"] = "tool", ["tool_call_id"] = id, ["content"] = verPlantillas });
                        continue;
                    }
                    if (AlfiAcciones.EsAccion(nombre))
                    {
                        // Acción (etapa 2): queda preparada como tarea pendiente; se hace cuando el usuario confirma.
                        var (paraModeloAccion, llamadaAccion) = acciones is null
                            ? (JsonSerializer.Serialize(new { resultado = "error", indicacion = "Tu usuario no tiene permiso para que el Asistente IA haga tareas." }),
                               new ConsultasIaLlamadaDto { Herramienta = nombre!, Titulo = nombre!, ArgumentosJson = argsTexto, Error = "Sin permiso para hacer tareas." })
                            : await acciones.PrepararAsync(nombre!, argsTexto, accesos, true, ct);
                        llamadas.Add(llamadaAccion);
                        mensajes.Add(new JsonObject { ["role"] = "tool", ["tool_call_id"] = id, ["content"] = paraModeloAccion });
                        continue;
                    }
                    if (nombre == ConsultasIaHerramientas.BuscarAyuda)
                    {
                        // Documentación, no datos: no se muestra como tabla.
                        mensajes.Add(new JsonObject { ["role"] = "tool", ["tool_call_id"] = id, ["content"] = await AyudaParaLaIaAsync(argsTexto, ct) });
                        continue;
                    }
                    var (paraModelo, llamada) = await EjecutarAsync(nombre, argsTexto, veCostos, accesos, ct);
                    llamadas.Add(llamada);
                    mensajes.Add(new JsonObject { ["role"] = "tool", ["tool_call_id"] = id, ["content"] = paraModelo });
                }
            }
            return Fin(new ResultadoChat("No llegué a una respuesta con las consultas disponibles. Probá con una pregunta más concreta.",
                llamadas, entrada, cacheada, salida, modeloUsado, null));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new ResultadoChat(null, llamadas, entrada, cacheada, salida, modeloUsado, "La IA tardó demasiado en responder. Probá de nuevo.");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            var codigo = await events.LogErrorAsync(Modulo, "Preguntar", ex, "No se pudo completar la consulta con IA.", new { modelo }, ct: CancellationToken.None);
            return new ResultadoChat(null, llamadas, entrada, cacheada, salida, modeloUsado, $"No se pudo completar la consulta (código {codigo}).");
        }
    }

    private async Task<string> AyudaParaLaIaAsync(string argsTexto, CancellationToken ct)
    {
        string consulta;
        try { consulta = JsonDocument.Parse(string.IsNullOrWhiteSpace(argsTexto) ? "{}" : argsTexto).RootElement.TryGetProperty("consulta", out var c) ? c.GetString() ?? "" : ""; }
        catch (JsonException) { consulta = ""; }
        if (string.IsNullOrWhiteSpace(consulta)) return JsonSerializer.Serialize(new { error = "Falta 'consulta'." });
        return AyudaParaElModelo(await ayuda.BuscarAsync(consulta, ct));
    }

    internal static string AyudaParaElModelo(AyudaSistemaResultado r) => JsonSerializer.Serialize(new
    {
        usa_alfa_gestion = r.UsaAlfaGestion,
        opciones_menu = r.Opciones.Select(o => new { sistema = o.Sistema, camino = o.Camino }),
        documentos = r.Fragmentos.Select(f => new { id = f.Id, sistema = f.Sistema, fuente = f.Fuente, titulo = f.Titulo, como_llegar = f.ComoLlegar, texto = f.Texto }),
        avisos = r.Avisos
    });

    /// <summary>
    /// Ejecuta una herramienta pedida por el modelo. Devuelve lo que se le manda al modelo y lo que se guarda para la pantalla.
    /// Se controla de nuevo que el usuario tenga el área de la herramienta y, en la consulta libre, de cada vista que lee:
    /// aunque el modelo la pida, lo que el usuario no puede ver no se ejecuta.
    /// </summary>
    private async Task<(string ParaModelo, ConsultasIaLlamadaDto Llamada)> EjecutarAsync(string? nombre, string argsTexto, bool veCostos,
        ConsultasIaAccesos accesos, CancellationToken ct)
    {
        var def = ConsultasIaHerramientas.Buscar(nombre);
        if (def is null)
            return (JsonSerializer.Serialize(new { error = $"La herramienta '{nombre}' no existe." }),
                new ConsultasIaLlamadaDto { Herramienta = nombre ?? "", Titulo = nombre ?? "", ArgumentosJson = argsTexto, Error = "Herramienta inexistente." });

        JsonElement args;
        try { args = JsonDocument.Parse(string.IsNullOrWhiteSpace(argsTexto) ? "{}" : argsTexto).RootElement.Clone(); }
        catch (JsonException) { args = JsonDocument.Parse("{}").RootElement.Clone(); }
        if (MotivoSinPermiso(def.Nombre, args, accesos) is { } sinPermiso)
            return (JsonSerializer.Serialize(new { error = sinPermiso }),
                new ConsultasIaLlamadaDto { Herramienta = def.Nombre, Titulo = def.Titulo, ArgumentosJson = args.GetRawText(), Error = sinPermiso });
        var (ajustados, aviso) = ConsultasIaHerramientas.AjustarArgumentos(def.Nombre, args, veCostos);

        var sw = Stopwatch.StartNew();
        try
        {
            var r = await CatalogoHerramientas.InvocarAsync(def, servicios.GetRequiredService(def.Tipo), ajustados, ct);
            sw.Stop();
            if (!veCostos) ConsultasIaHerramientas.QuitarCostos(r);
            if (def.Nombre == "describir_esquema")
                r.Filas.RemoveAll(f => !(f.TryGetValue("Vista", out var v) && v is string vista && accesos.PuedeVista(vista)));
            if (aviso is not null) r.Advertencias.Add(aviso);
            return (ConsultasIaHerramientas.ParaElModelo(r),
                ConsultasIaHerramientas.ParaLaPantalla(def, ajustados.GetRawText(), r, (int)sw.ElapsedMilliseconds));
        }
        catch (McpException ex)
        {
            // Errores pensados para el usuario (parámetro inválido, timeout, base sin vista...): el modelo los ve y puede corregir.
            return (JsonSerializer.Serialize(new { error = ex.Message }),
                new ConsultasIaLlamadaDto { Herramienta = def.Nombre, Titulo = def.Titulo, ArgumentosJson = ajustados.GetRawText(), DuracionMs = (int)sw.ElapsedMilliseconds, Error = ex.Message });
        }
    }

    /// <summary>
    /// Null si el usuario puede usar la herramienta con esos argumentos; si no, el motivo para el modelo (que se lo explica al
    /// usuario). En la consulta libre se mira cada vista que lee la sentencia.
    /// </summary>
    internal static string? MotivoSinPermiso(string herramienta, JsonElement args, ConsultasIaAccesos accesos)
    {
        if (!accesos.PuedeHerramienta(herramienta))
            return "El usuario no tiene permiso para ver esa información (no tiene acceso a esas pantallas). Decíselo; no lo intentes por otro camino.";
        if (herramienta != "consultar_sql") return null;
        var sql = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("sql", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null;
        var vistas = AlfaCore.Dir.Security.SqlSelectValidator.Vistas(sql);
        if (vistas is null) return null; // SQL inválido: lo rechaza el validador de la herramienta con el detalle.
        var prohibidas = vistas.Where(v => !accesos.PuedeVista(v)).ToList();
        return prohibidas.Count == 0 ? null
            : $"El usuario no tiene permiso para ver los datos de: {string.Join(", ", prohibidas.Select(v => "dir." + v))}. " +
              "Decile que su usuario no tiene acceso a esa información; no la busques por otro camino.";
    }

    /// <summary>Las áreas de las pantallas que ve el usuario (superadministrador: todas). Sin menú legible: ninguna.</summary>
    private async Task<string?> UbicacionAsync(string? rutaActual, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(rutaActual)) return null;
        try { return AyudaIaService.DondeEsta(rutaActual, await menu.GetSearchItemsAsync(ct)); }
        catch (Exception ex) when (ex is not OperationCanceledException) { return AyudaIaService.DondeEsta(rutaActual, []); }
    }

    /// <summary>En qué pantalla está el usuario ahora (2026-12-28): la charla es la misma aunque cambie de pantalla.</summary>
    internal static string? PromptUbicacion(string? ubicacion) => string.IsNullOrWhiteSpace(ubicacion) ? null
        : $"En este momento el usuario está en {ubicacion.Trim()} de AlfaCore. Usalo para entender preguntas como '¿cómo lo conecto?', '¿qué hago acá?' " +
          "o 'no me anda' (al buscar en la ayuda, incluí de qué pantalla o sección se trata). Si la tarea se hace ahí mismo, decíselo y empezá por lo que " +
          "tiene que tocar, sin repetir cómo llegar; si es otra sección de la misma pantalla, decile a cuál pasar. Si pregunta por otra cosa, respondé eso " +
          "sin comentar en qué pantalla está. Es solo la ubicación: no ves lo que hay cargado en la pantalla.";

    private async Task<ConsultasIaAccesos> AccesosAsync(CancellationToken ct)
    {
        if (usuario.CurrentUser?.SuperAdmin == true) return ConsultasIaAccesos.Todas;
        try
        {
            var items = await menu.GetSearchItemsAsync(ct);
            return ConsultasIaAccesos.DesdeRutas(items.Select(i => i.RutaWeb));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await events.LogErrorAsync(Modulo, "Accesos", ex, "No se pudo leer el menú del usuario para el Asistente IA.", ct: CancellationToken.None);
            return ConsultasIaAccesos.DesdeRutas([]);
        }
    }

    /// <summary>Quién pregunta, para "mis tickets", "lo mío": usuario y, si es técnico, su nombre de técnico.</summary>
    private async Task<string?> QuienPreguntaAsync(string usuarioActual, CancellationToken ct)
    {
        var tecnicos = new List<string>();
        try
        {
            await using var cn = new SqlConnection(ConexionBase);
            await cn.OpenAsync(ct);
            tecnicos = (await cn.QueryAsync<string>(new CommandDefinition("""
                IF OBJECT_ID(N'dbo.V_TA_Tecnicos') IS NOT NULL
                    SELECT LTRIM(RTRIM(ISNULL(Nombre, N''))) FROM dbo.V_TA_Tecnicos
                    WHERE ISNULL(Baja, 0) = 0 AND UPPER(LTRIM(RTRIM(ISNULL(UsuarioAsociado, N'')))) = UPPER(LTRIM(RTRIM(@Usuario)));
                """, new { Usuario = usuarioActual }, cancellationToken: ct))).Where(t => t.Length > 0).ToList();
        }
        catch (SqlException) { /* sin técnicos: alcanza con el usuario */ }
        var ahora = $"Ahora son las {DateTime.Now:HH:mm}. ";
        // Sus recordatorios pendientes, para "¿qué tengo para recordar?" o "cancelá el de Carlos" (2026-12-17).
        var pendientes = "";
        if (servicios.GetService<IRecordatoriosService>() is { } recordatorios)
        {
            try
            {
                var lista = await recordatorios.PendientesAsync(ct);
                pendientes = lista.Count == 0 ? " No tiene recordatorios pendientes."
                    : " Sus recordatorios pendientes (número: texto, cuándo): " + string.Join("; ", lista.Take(20).Select(r =>
                        $"{r.IdRecordatorio}: {r.Texto}, {RecordatoriosAccionesAlfi.Texto(r.FechaHora)}{(r.FechaHora <= DateTime.Now ? " (ya le sonó; sigue a la vista hasta que toque Listo en el aviso)" : "")}")) + ".";
            }
            catch (Exception ex) when (ex is SqlException or InvalidOperationException) { }
        }
        if (pendientes.Length > 0) pendientes += " (Es la lista al empezar; si cambió algo en la charla, leela de nuevo con ver_mis_recordatorios.)";
        return ahora + QuienEs(usuarioActual, tecnicos) + pendientes;
    }

    private static string QuienEs(string usuarioActual, List<string> tecnicos)
    {
        return tecnicos.Count == 0
            ? $"El usuario que pregunta es '{usuarioActual}' y no figura como técnico (ningún técnico tiene ese usuario asociado). " +
              "Si pregunta por 'mis tickets', 'tengo asignados' o 'mis horas', decile eso primero (no digas que no tiene tickets) y ofrecé mostrarle los de todos."
            : $"El usuario que pregunta es '{usuarioActual}'; como técnico figura como {string.Join(" / ", tecnicos.Select(t => $"'{t}'"))}. " +
              "Cuando diga 'mis tickets', 'tengo asignados', 'lo mío' o 'mis horas', filtrá por ese técnico.";
    }

    /// <summary>Herramientas de tareas de esta pregunta: las de artículos (si entra a Artículos) y las altas de clientes / proveedores permitidas.</summary>
    internal static JsonArray? HerramientasDeTareas(IConsultasIaTareasService? tareas, bool conTareas, ConsultasIaPlanilla? planilla,
        ConsultasIaClientesTareas.Permitidos? cuentas, bool crm = false, ConsultasIaAccesos? acciones = null)
    {
        // Un PDF o una foto no son planilla: solo se ofrecen las herramientas por chat (la IA lee el archivo y pasa los datos).
        var tabla = planilla is { EsTabla: true };
        var arr = tareas is null ? null : ConsultasIaTareasService.Definiciones(conTareas, tabla);
        foreach (var d in ConsultasIaClientesTareas.Definiciones(cuentas ?? new(false, false), tabla)) (arr ??= []).Add(d);
        if (crm) foreach (var d in ConsultasIaCrmTareas.Definiciones(tabla)) (arr ??= []).Add(d);
        if (acciones is not null)
        {
            (arr ??= []).Add(RecordatoriosAccionesAlfi.DefinicionVer());
            if (acciones.PuedeRuta(PlantillasAccionesAlfi.Ruta)) arr.Add(PlantillasAccionesAlfi.DefinicionVer());
            foreach (var d in AlfiAcciones.ParaOpenAi(acciones)) arr.Add(d);
        }
        return arr;
    }

    /// <summary>El mensaje del usuario para la IA: el texto, la planilla resumida, o el PDF / la foto adjuntos enteros para que los lea.</summary>
    internal static JsonNode ContenidoUsuario(string pregunta, ConsultasIaPlanilla? planilla, bool yaEstaba = false)
    {
        if (planilla is null) return JsonValue.Create(pregunta)!;
        var texto = pregunta + "\n\n" + planilla.ParaLaIa(yaEstaba);
        if (planilla.Archivo is not { } bytes) return JsonValue.Create(texto)!;
        var dataUri = $"data:{planilla.Mime};base64,{Convert.ToBase64String(bytes)}";
        return new JsonArray
        {
            new JsonObject { ["type"] = "text", ["text"] = texto },
            planilla.Mime == "application/pdf"
                ? new JsonObject { ["type"] = "file", ["file"] = new JsonObject { ["filename"] = planilla.Nombre, ["file_data"] = dataUri } }
                : new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = dataUri } }
        };
    }

    internal static string PromptSistema(bool veCostos, DateTime hoy, string? empresa, EmailEnPrompt email = EmailEnPrompt.NoHabilitado, string? negocio = null,
        bool presupuesto = false, bool tareas = false, bool clientes = false, bool proveedores = false, bool crm = false,
        ConsultasIaAccesos? accesos = null, string? quien = null, bool acciones = false)
    {
        var es = CultureInfo.GetCultureInfo("es-AR");
        var sb = new StringBuilder();
        sb.AppendLine($"Sos el Asistente IA de AlfaCore{(string.IsNullOrWhiteSpace(empresa) ? "" : " para " + empresa.Trim())}. " +
                      "Respondés preguntas sobre los datos de ESTA base (ventas, compras, artículos, clientes, proveedores, cuenta corriente, stock, " +
                      "cheques, cobranzas y pagos, contabilidad, bancos, tickets, conversaciones y partes de horas) usando las herramientas disponibles, " +
                      "que son de solo lectura. También explicás cómo se usa el sistema.");
        if (!string.IsNullOrWhiteSpace(quien)) sb.AppendLine(quien.Trim());
        sb.AppendLine($"Hoy es {hoy.ToString("dddd d 'de' MMMM 'de' yyyy", es)} ({hoy:yyyy-MM-dd}). Para fechas relativas ('este mes', 'el mes pasado', " +
                      "'este año') calculá primero el rango AAAA-MM-DD.");
        if (!string.IsNullOrWhiteSpace(negocio))
            sb.AppendLine(negocio.Trim() + " Tenelo en cuenta para entender las preguntas y lo que conviene destacar, pero los datos salen siempre de las herramientas.");
        sb.AppendLine("Reglas:");
        // 2026-12-30 (Evelyn): las respuestas eran largas; el detalle ya está en la tabla, en la vista previa o en los botones.
        sb.AppendLine("- Respondé corto y al grano: empezá por la respuesta, sin saludar, sin repetir la pregunta y sin despedidas ni ofrecimientos generales al final. " +
                      "Decí cada cosa una sola vez. Si el usuario quiere más detalle, lo pide.");
        sb.AppendLine("- Si en lo que devolvió una herramienta ves algo que le conviene saber y no preguntó (deuda vencida, algo sin stock, un precio menor que el costo), " +
                      "advertíselo en una línea.");
        sb.AppendLine("- Todo número sale de una herramienta. Nunca inventes ni estimes datos; si no alcanza con las herramientas, decilo.");
        sb.AppendLine("- Para un cliente, proveedor o artículo puntual, buscá primero su código con buscar_clientes / buscar_proveedores / buscar_articulos. " +
                      "Si hay varios parecidos y no queda claro cuál es, preguntá.");
        sb.AppendLine("- Los importes de ventas son netos de IVA, en pesos, con las notas de crédito restando.");
        sb.AppendLine("- Si una herramienta devuelve 'Advertencias', mencionalas: pueden afectar la confiabilidad del resultado.");
        sb.AppendLine("- El usuario ve debajo de tu respuesta la tabla completa de cada herramienta. No la copies entera: resumí lo importante " +
                      "(totales, los mayores, variaciones) en 1 a 3 oraciones.");
        sb.AppendLine("- Cada tabla tiene debajo el botón 'Exportar a Excel', que baja todas sus filas. Si el usuario pide un Excel, una planilla, " +
                      "un archivo o el listado completo, traé los datos con la herramienta que corresponda (para listados completos usá top = 1000) " +
                      "y decile que lo baje con 'Exportar a Excel' debajo de la tabla. Nunca digas que no podés dar un Excel.");
        sb.AppendLine("- Si una herramienta te manda menos filas que las que tiene la tabla, es solo para tu resumen: el usuario ve y exporta todas.");
        sb.AppendLine("- Escribí en castellano rioplatense, claro y sin tecnicismos (no nombres de herramientas, vistas ni campos). " +
                      "Importes con formato argentino: $ 1.234.567,89.");
        sb.AppendLine("- Si la pregunta no es sobre los datos de la empresa ni sobre cómo usar el sistema, explicá brevemente qué tipo de consultas podés responder.");
        sb.AppendLine("- Si preguntan cómo se hace algo en el sistema (cómo cargo, dónde está, cómo anulo, para qué sirve una pantalla), usá buscar_ayuda_sistema " +
                      "(podés llamarla de nuevo con otras palabras si no encontrás nada). Respondé con los pasos del caso más común, numerados, de una línea cada uno y no más de 6, SOLO según lo que devuelve: " +
                      "no inventes menús, botones ni procedimientos. Las variantes, requisitos y excepciones se dejan afuera, salvo una que le impida hacerlo (en una línea). Cada opción y documento dice su sistema: 'AlfaCore' (la web, donde está el usuario) " +
                      "o 'Alfa Gestión' (el programa de escritorio). Si la tarea está en los dos, explicá cómo se hace en AlfaCore y cerrá con " +
                      "una sola línea con el camino de menú en Alfa Gestión. Si solo está en Alfa Gestión, decí que se hace desde el programa Alfa Gestión " +
                      "y en qué menú. Usá 'como_llegar' o el camino de menú para decir dónde está. No nombres el manual ni la fuente: debajo tiene botones para que lo lleves, ver todos los pasos y abrir el manual. " +
                      "Si no hay documentación de esa tarea, decilo y sugerí consultar a soporte de ALFA NET; no la armes con partes de otros temas. " +
                      $"Si respondiste con un documento de AlfaCore que tiene 'id', terminá con una línea aparte {ConsultasIaFuenteAyuda.Ejemplo} con el id del documento " +
                      "que explica la tarea (el usuario no la ve: con eso le ofrecemos que lo guíen en pantalla). Si no usaste ninguno, no la pongas.");
        sb.AppendLine("- Si ninguna herramienta específica responde la pregunta, usá describir_esquema y después consultar_sql (una consulta SELECT " +
                      "sobre las vistas que te muestra). Preferí siempre las herramientas específicas: sus números ya vienen bien calculados.");
        if (accesos?.AreasSinPermiso() is { Count: > 0 } sinPermiso)
            sb.AppendLine($"- El usuario NO tiene acceso a: {string.Join(", ", sinPermiso)}. Si pregunta por eso, decile que su usuario no tiene " +
                          "permiso para ver esa información (lo habilita quien administra el sistema). No lo busques por otro camino.");
        if (!veCostos)
            sb.AppendLine("- El usuario NO tiene permiso para ver costos, márgenes ni ganancias: no los menciones, no los calcules ni los estimes. " +
                          "Si los pide, explicale que su usuario no tiene ese permiso.");
        sb.AppendLine(email switch
        {
            EmailEnPrompt.Ia =>
                "- Si el usuario pide mandar o enviar algo por email (o correo), traé primero los datos y después usá preparar_email. " +
                "Vos NO mandás el email: queda preparado en pantalla y sale recién cuando el usuario lo revisa y toca 'Enviar'. " +
                "Nunca digas que ya se envió; decile que lo revise y lo confirme. Si no te dio la dirección y es de un cliente o proveedor, " +
                "buscala en su ficha; si no la encontrás, dejá 'para' vacío y pedile que la complete. El mensaje va en texto simple, corto y cordial, " +
                "sin inventar datos: el detalle va en el Excel adjunto.",
            EmailEnPrompt.SoloBoton =>
                "- Vos no podés mandar emails. Si el usuario lo pide, traé los datos y decile que use el botón 'Enviar por email' debajo de la tabla: " +
                "ahí escribe el destinatario y el mensaje, y la tabla va adjunta en Excel.",
            EmailEnPrompt.SinPermiso =>
                "- Si el usuario pide mandar algo por email, explicale que su usuario no tiene permiso para enviar emails desde el Asistente IA " +
                "(lo habilita quien administra el sistema) y que puede bajar la tabla con 'Exportar a Excel'.",
            _ =>
                "- En esta base no está habilitado el envío de emails desde el Asistente IA. Si el usuario lo pide, decile que puede bajar la tabla " +
                "con 'Exportar a Excel' y que el envío lo habilita quien administra el sistema en la configuración."
        });
        sb.AppendLine(presupuesto
            ? ConsultasIaPresupuestoService.ReglasPrompt
            : "- Vos no podés armar presupuestos para este usuario. Si lo pide, decile que lo cargue en Ventas > Carga de comprobantes (o que le pida acceso a quien administra el sistema).");
        sb.AppendLine(tareas ? ConsultasIaTareasService.ReglasPrompt : ConsultasIaTareasService.ReglasPromptSinPermiso);
        sb.AppendLine(ConsultasIaClientesTareas.Reglas(new(clientes, proveedores)));
        sb.AppendLine(ConsultasIaCrmTareas.Reglas(crm));
        if (acciones) sb.AppendLine(AlfiAcciones.ReglasPrompt);
        // 2026-12-16 (Evelyn): si piden algo que no está entre las tareas, que lo diga claro y diga dónde se hace.
        sb.AppendLine("- Solo hacés las tareas que tenés como herramientas. Si te piden hacer o cargar algo que no podés (por ejemplo, facturar, cobrar " +
                      "o anular), decilo claro al principio: \"Eso no lo puedo hacer yo\", y explicá dónde lo hace el usuario: buscalo con " +
                      "buscar_ayuda_sistema y decí el camino del menú y los pasos. Nunca digas que lo hiciste ni lo simules.");
        sb.AppendLine("- Para contar artículos o ver cuántos hay por rubro, sin precio o sin costo, usá resumen_articulos (si está disponible).");
        return sb.ToString();
    }

    /// <summary>Créditos de una respuesta: costo según IA_PRECIO_MODELO (coincidencia por prefijo más larga) / USD_POR_CREDITO.</summary>
    private async Task<decimal?> CreditosAsync(string modelo, int entrada, int cacheada, int salida, CancellationToken ct)
    {
        if (entrada + salida == 0) return 0m;
        var central = configuration.GetConnectionString("AlfaCentral");
        if (string.IsNullOrWhiteSpace(central)) return null;
        try
        {
            await using var cn = new SqlConnection(central);
            await cn.OpenAsync(ct);
            var r = await cn.QuerySingleOrDefaultAsync<(decimal Entrada, decimal Cacheada, decimal Salida, decimal UsdPorCredito)>(new CommandDefinition("""
                SELECT TOP (1) p.UsdPorMillonEntrada, p.UsdPorMillonEntradaCacheada, p.UsdPorMillonSalida,
                       ISNULL((SELECT TRY_CONVERT(decimal(18, 8), Valor) FROM dbo.IA_CONFIG WHERE Clave = N'USD_POR_CREDITO'), 0.001)
                FROM dbo.IA_PRECIO_MODELO p
                WHERE @Modelo LIKE p.Modelo + N'%' AND p.VigenteDesde <= CAST(GETUTCDATE() AS date)
                ORDER BY LEN(p.Modelo) DESC, p.VigenteDesde DESC;
                """, new { Modelo = modelo }, cancellationToken: ct));
            return CalcularCreditos(entrada, cacheada, salida, r.Entrada, r.Cacheada, r.Salida, r.UsdPorCredito);
        }
        catch (SqlException)
        {
            return null;
        }
    }

    internal static decimal? CalcularCreditos(int entrada, int cacheada, int salida, decimal usdEntrada, decimal usdCacheada, decimal usdSalida, decimal usdPorCredito)
    {
        if (usdPorCredito <= 0 || usdEntrada + usdCacheada + usdSalida == 0) return null;
        var costo = ((entrada - cacheada) * usdEntrada + cacheada * usdCacheada + salida * usdSalida) / 1_000_000m;
        return Math.Round(costo / usdPorCredito, 2, MidpointRounding.AwayFromZero);
    }

    // ---- frecuentes --------------------------------------------------------------------------------------------------

    public async Task<IReadOnlyList<ConsultasIaFrecuenteDto>> GetFrecuentesAsync(CancellationToken ct = default)
    {
        await using var cn = await AbrirAsync(ct);
        return (await cn.QueryAsync<ConsultasIaFrecuenteDto>(new CommandDefinition("""
            SELECT IdFrecuente, Nombre, UltimaEjecucion FROM dbo.CONSULTAS_IA_FRECUENTE
            WHERE Usuario = @Usuario AND Baja = 0 ORDER BY Nombre;
            """, new { Usuario }, cancellationToken: ct))).ToList();
    }

    internal sealed record LlamadaGuardada(string Herramienta, string Argumentos);

    public async Task<int> GuardarFrecuenteAsync(int idMensaje, string nombre, CancellationToken ct = default)
    {
        var n = (nombre ?? string.Empty).Trim();
        if (n.Length == 0) throw new InvalidOperationException("Escribí un nombre para la consulta frecuente.");
        await using var cn = await AbrirAsync(ct);
        var json = await cn.ExecuteScalarAsync<string?>(new CommandDefinition("""
            SELECT m.HerramientasJson FROM dbo.CONSULTAS_IA_MENSAJE m
            JOIN dbo.CONSULTAS_IA_CONVERSACION c ON c.IdConversacion = m.IdConversacion
            WHERE m.IdMensaje = @Id AND c.Usuario = @Usuario;
            """, new { Id = idMensaje, Usuario }, cancellationToken: ct));
        var llamadas = LlamadasParaFrecuente(Leer(json), DateTime.Today);
        if (llamadas.Count == 0)
            throw new InvalidOperationException("Esta respuesta no consultó datos: no hay nada para repetir.");
        return await cn.ExecuteScalarAsync<int>(new CommandDefinition("""
            INSERT INTO dbo.CONSULTAS_IA_FRECUENTE (Usuario, Nombre, IdMensajeOrigen, LlamadasJson) VALUES (@Usuario, @Nombre, @IdMensaje, @Llamadas);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Usuario, Nombre = n.Length > 150 ? n[..150] : n, IdMensaje = idMensaje, Llamadas = JsonSerializer.Serialize(llamadas, Json) },
            cancellationToken: ct));
    }

    /// <summary>Lo que se repite: las herramientas sin error (sin las búsquedas intermedias, si hubo otra), con las fechas relativas marcadas.</summary>
    internal static List<LlamadaGuardada> LlamadasParaFrecuente(IReadOnlyList<ConsultasIaLlamadaDto> llamadas, DateTime hoy)
    {
        var ok = llamadas.Where(l => l.Error is null && ConsultasIaHerramientas.Buscar(l.Herramienta) is not null).ToList();
        var elegidas = ok.Any(l => !l.EsBusqueda) ? ok.Where(l => !l.EsBusqueda) : ok;
        return elegidas.Select(l => new LlamadaGuardada(l.Herramienta, ConsultasIaHerramientas.Relativizar(l.ArgumentosJson, hoy)))
            .DistinctBy(l => l.Herramienta + l.Argumentos).ToList();
    }

    public async Task<ConsultasIaFrecuenteResultadoDto> GetFrecuenteAsync(int idFrecuente, CancellationToken ct = default)
    {
        await using var cn = await AbrirAsync(ct);
        var f = await LeerFrecuenteAsync(cn, idFrecuente, ct);
        return new ConsultasIaFrecuenteResultadoDto
        {
            IdFrecuente = f.IdFrecuente, Nombre = f.Nombre, Ejecutada = f.UltimaEjecucion, Herramientas = Leer(f.UltimoResultadoJson)
        };
    }

    public async Task<ConsultasIaFrecuenteResultadoDto> EjecutarFrecuenteAsync(int idFrecuente, CancellationToken ct = default)
    {
        await ControlarModuloAsync(ct);
        var permisos = await config.GetPermisosAsync(ct);
        if (!permisos.PuedeUsar) throw new InvalidOperationException("Tu usuario no tiene habilitado el Asistente IA.");
        if ((await conexionDatos.ResolverAsync(ct)).Error is { } errorBase) throw new InvalidOperationException(errorBase);

        FilaFrecuente f;
        await using (var cn = await AbrirAsync(ct)) f = await LeerFrecuenteAsync(cn, idFrecuente, ct);
        var guardadas = JsonSerializer.Deserialize<List<LlamadaGuardada>>(f.LlamadasJson, Json) ?? [];
        var hoy = DateTime.Today;
        var resultados = new List<ConsultasIaLlamadaDto>();
        ConsultasIaAccesos? accesosFrecuente = null;
        foreach (var g in guardadas)
        {
            accesosFrecuente ??= await AccesosAsync(ct);
            resultados.Add((await EjecutarAsync(g.Herramienta, ConsultasIaHerramientas.Resolver(g.Argumentos, hoy), permisos.VeCostos, accesosFrecuente, ct)).Llamada);
        }

        var ahora = DateTime.Now;
        await using (var cn = await AbrirAsync(ct))
            await cn.ExecuteAsync(new CommandDefinition("""
                UPDATE dbo.CONSULTAS_IA_FRECUENTE SET UltimaEjecucion = @Ahora, UltimoResultadoJson = @Json WHERE IdFrecuente = @Id AND Usuario = @Usuario;
                """, new { Ahora = ahora, Json = JsonSerializer.Serialize(resultados, Json), Id = idFrecuente, Usuario }, cancellationToken: ct));
        return new ConsultasIaFrecuenteResultadoDto { IdFrecuente = f.IdFrecuente, Nombre = f.Nombre, Ejecutada = ahora, Herramientas = resultados };
    }

    public async Task BorrarFrecuenteAsync(int idFrecuente, CancellationToken ct = default)
    {
        await using var cn = await AbrirAsync(ct);
        await cn.ExecuteAsync(new CommandDefinition(
            "UPDATE dbo.CONSULTAS_IA_FRECUENTE SET Baja = 1 WHERE IdFrecuente = @Id AND Usuario = @Usuario;",
            new { Id = idFrecuente, Usuario }, cancellationToken: ct));
    }

    private async Task<FilaFrecuente> LeerFrecuenteAsync(SqlConnection cn, int id, CancellationToken ct) =>
        await cn.QuerySingleOrDefaultAsync<FilaFrecuente>(new CommandDefinition("""
            SELECT IdFrecuente, Nombre, LlamadasJson, UltimaEjecucion, UltimoResultadoJson
            FROM dbo.CONSULTAS_IA_FRECUENTE WHERE IdFrecuente = @Id AND Usuario = @Usuario AND Baja = 0;
            """, new { Id = id, Usuario }, cancellationToken: ct))
        ?? throw new InvalidOperationException("La consulta frecuente ya no existe.");

    // ---- exportar ----------------------------------------------------------------------------------------------------

    /// <summary>Planilla con la tabla de una herramienta (números como números).</summary>
    public static byte[] ExportarExcel(ConsultasIaLlamadaDto llamada)
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet(string.IsNullOrWhiteSpace(llamada.Titulo) ? "Consulta" : new string(llamada.Titulo.Where(ch => !"[]:*?/\\".Contains(ch)).Take(31).ToArray()));
        for (var c = 0; c < llamada.Columnas.Count; c++)
            ws.Cell(1, c + 1).Value = llamada.Columnas[c];
        ws.Row(1).Style.Font.Bold = true;
        for (var r = 0; r < llamada.Filas.Count; r++)
            for (var c = 0; c < llamada.Filas[r].Count; c++)
                ws.Cell(r + 2, c + 1).Value = ValorCelda(llamada.Filas[r][c]);
        ws.Columns().AdjustToContents(1, Math.Min(llamada.Filas.Count + 1, 200));
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private static XLCellValue ValorCelda(object? v) => v switch
    {
        null => Blank.Value,
        JsonElement { ValueKind: JsonValueKind.Number } e => e.GetDecimal(),
        JsonElement { ValueKind: JsonValueKind.String } e => e.GetString() ?? "",
        JsonElement { ValueKind: JsonValueKind.True } => true,
        JsonElement { ValueKind: JsonValueKind.False } => false,
        JsonElement => Blank.Value,
        decimal d => d,
        int i => i,
        long l => l,
        double d => d,
        bool b => b,
        _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? ""
    };

    // ---- utilidades --------------------------------------------------------------------------------------------------

    /// <summary>
    /// La respuesta anterior con lo que pasó después con cada tarea que preparó (2026-12-17): sin esto la IA solo veía
    /// "quedó preparado, tocá Confirmar" y, en la pregunta siguiente, volvía a preparar lo que ya estaba hecho.
    /// </summary>
    internal static string? ConEstadoDeTareas(string? respuesta, string? herramientasJson)
    {
        var tareas = Leer(herramientasJson).Where(l => l.Tarea is not null && l.Error is null).Select(l => l.Tarea!).ToList();
        if (tareas.Count == 0) return respuesta;
        var estados = tareas.Select(t => $"\"{t.Resumen}\": " + t.Estado switch
        {
            ConsultasIaTareaDto.Hecha => "YA SE HIZO (el usuario confirmó)" + (t.SePuedeDeshacer ? "; tiene el botón «Deshacer»" : ""),
            ConsultasIaTareaDto.Deshecha => "se hizo y después el usuario la deshizo",
            ConsultasIaTareaDto.Descartada => "el usuario la descartó",
            ConsultasIaTareaDto.Fallida => "falló",
            _ => "sigue sin confirmar (no la vuelvas a preparar salvo que la pida de nuevo)"
        });
        return (respuesta ?? "") + "\n[Estado de lo que preparaste: " + string.Join("; ", estados) + ".]";
    }

    internal static List<ConsultasIaLlamadaDto> Leer(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<List<ConsultasIaLlamadaDto>>(json, Json) ?? []; }
        catch (JsonException) { return []; }
    }

    private static string? Recortar(string? s, int max) => s is null || s.Length <= max ? s : s[..max];

    private sealed class FilaMensaje
    {
        public int IdMensaje { get; set; }
        public string Pregunta { get; set; } = "";
        public string? Respuesta { get; set; }
        public string? HerramientasJson { get; set; }
        public decimal? Creditos { get; set; }
        public int? DuracionMs { get; set; }
        public string? Error { get; set; }
        public DateTime FechaHora { get; set; }
        public string? EmailJson { get; set; }

        public ConsultasIaMensajeDto ToDto() => new()
        {
            IdMensaje = IdMensaje, Pregunta = Pregunta, Respuesta = Respuesta, Herramientas = Leer(HerramientasJson),
            Creditos = Creditos, DuracionMs = DuracionMs, Error = Error, FechaHora = FechaHora, Email = LeerEmail(EmailJson)
        };
    }

    private sealed class FilaFrecuente
    {
        public int IdFrecuente { get; set; }
        public string Nombre { get; set; } = "";
        public string LlamadasJson { get; set; } = "[]";
        public DateTime? UltimaEjecucion { get; set; }
        public string? UltimoResultadoJson { get; set; }
    }
}
