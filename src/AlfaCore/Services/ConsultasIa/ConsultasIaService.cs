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

    Task<IReadOnlyList<ConsultasIaFrecuenteDto>> GetFrecuentesAsync(CancellationToken ct = default);
    Task<int> GuardarFrecuenteAsync(int idMensaje, string nombre, CancellationToken ct = default);
    /// <summary>Última ejecución guardada de la frecuente (sin volver a consultar).</summary>
    Task<ConsultasIaFrecuenteResultadoDto> GetFrecuenteAsync(int idFrecuente, CancellationToken ct = default);
    /// <summary>Vuelve a ejecutar las herramientas de la frecuente, sin pasar por la IA (no gasta créditos).</summary>
    Task<ConsultasIaFrecuenteResultadoDto> EjecutarFrecuenteAsync(int idFrecuente, CancellationToken ct = default);
    Task BorrarFrecuenteAsync(int idFrecuente, CancellationToken ct = default);
}

/// <summary>
/// Consultas con IA (fase 1). La IA (OpenAI chat/completions con herramientas, como ConversacionAsistenteService) responde
/// usando SOLO las herramientas de negocio de AlfaCore.Dir, que leen el esquema dir con el login de solo lectura de la base
/// (<see cref="ConsultasIaConexionResolver"/>). El consumo va a ALFA_CENTRAL.IA_USO (función CONSULTAS_DATOS) y antes de cada
/// pregunta se controla el tope del cliente y el del usuario. El historial queda en la base del cliente (CONSULTAS_IA_*).
/// </summary>
public sealed class ConsultasIaService(
    IConfiguration configuration,
    ISessionService session,
    IAppUserSessionService usuario,
    IConsultasIaConfigService config,
    ConsultasIaConexionResolver conexionDatos,
    IIaConsumoService iaConsumo,
    IHttpClientFactory httpClientFactory,
    IServiceProvider servicios,
    IAppEventService events,
    IIaUsoRecorder? iaUso = null) : IConsultasIaService
{
    private const string Modulo = "ConsultasIA";
    internal const int MaxRondas = 6;
    internal const int MaxLargoPregunta = 2000;
    private const int MensajesDeContexto = 6;
    private static readonly string[] Colores = ["#4f9efa", "#f0a04b", "#5cc8a8", "#c792ea", "#ff8a80", "#e6c84f"];
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    private string ConexionBase => session.GetConnectionString() is { Length: > 0 } cs ? cs
        : throw new InvalidOperationException("No hay una base activa en la sesión.");

    private string Usuario => (usuario.CurrentUser?.UserName ?? string.Empty).Trim() is { Length: > 0 } u ? u
        : throw new InvalidOperationException("Iniciá sesión para usar las consultas con IA.");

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
        string? motivo = null;
        if (!permisos.PuedeUsar)
            motivo = "Tu usuario no tiene habilitadas las consultas con IA. Pedíselo a quien administra el sistema (Consultas IA > Configuración).";
        else if ((await conexionDatos.ResolverAsync(ct)).Error is { } error)
            motivo = error;
        else if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OPENAI_API_KEY")))
            motivo = "Este servidor no tiene configurada la conexión con la IA. Consultá con ALFA NET.";

        return new ConsultasIaContextoDto
        {
            Disponible = motivo is null,
            Motivo = motivo,
            Permisos = permisos,
            PuedeConfigurar = puedeConfigurar,
            Modelo = await config.GetModeloAsync(ct),
            Creditos = permisos.VeCreditos ? await config.GetCreditosAsync(permisos, ct) : null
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
        var filas = await cn.QueryAsync<FilaMensaje>(new CommandDefinition("""
            SELECT m.IdMensaje, m.Pregunta, m.Respuesta, m.HerramientasJson, m.Creditos, m.DuracionMs, m.Error, m.FechaHora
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

    // ---- preguntar ---------------------------------------------------------------------------------------------------

    public async Task<ConsultasIaRespuestaDto> PreguntarAsync(int? idConversacion, int? idProyecto, string pregunta, CancellationToken ct = default)
    {
        var texto = (pregunta ?? string.Empty).Trim();
        if (texto.Length == 0) throw new InvalidOperationException("Escribí tu consulta.");
        if (texto.Length > MaxLargoPregunta) throw new InvalidOperationException($"La consulta es muy larga (máximo {MaxLargoPregunta} caracteres).");

        var permisos = await config.GetPermisosAsync(ct);
        if (!permisos.PuedeUsar)
            throw new InvalidOperationException("Tu usuario no tiene habilitadas las consultas con IA.");
        if ((await conexionDatos.ResolverAsync(ct)).Error is { } errorBase)
            throw new InvalidOperationException(errorBase);
        await ControlarTopesAsync(permisos, ct);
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
                historial = (await cn.QueryAsync<(string Pregunta, string? Respuesta)>(new CommandDefinition($"""
                    SELECT Pregunta, Respuesta FROM (
                        SELECT TOP ({MensajesDeContexto}) IdMensaje, Pregunta, Respuesta FROM dbo.CONSULTAS_IA_MENSAJE
                        WHERE IdConversacion = @Id AND Error IS NULL ORDER BY IdMensaje DESC) x
                    ORDER BY IdMensaje;
                    """, new { Id = idConv }, cancellationToken: ct))).ToList();
            }
            else
            {
                var titulo = texto.ReplaceLineEndings(" ");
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

        var modelo = await config.GetModeloAsync(ct);
        var sw = Stopwatch.StartNew();
        var resultado = await ConversarAsync(apiKey, modelo, texto, historial, permisos.VeCostos, $"u:{usuarioActual} c:{idConv}", ct);
        sw.Stop();
        var creditos = await CreditosAsync(resultado.ModeloUsado ?? modelo, resultado.Entrada, resultado.Cacheada, resultado.Salida, ct);

        var mensaje = new ConsultasIaMensajeDto
        {
            Pregunta = texto,
            Respuesta = resultado.Respuesta,
            Herramientas = resultado.Llamadas,
            Creditos = creditos,
            DuracionMs = (int)Math.Min(sw.ElapsedMilliseconds, int.MaxValue),
            Error = resultado.Error,
            FechaHora = DateTime.Now
        };
        await using (var cn = await AbrirAsync(ct))
        {
            mensaje.IdMensaje = await cn.ExecuteScalarAsync<int>(new CommandDefinition("""
                INSERT INTO dbo.CONSULTAS_IA_MENSAJE (IdConversacion, Usuario, Pregunta, Respuesta, HerramientasJson, Modelo, TokensEntrada, TokensSalida,
                                                      Creditos, DuracionMs, Error, FechaHora)
                VALUES (@IdConversacion, @Usuario, @Pregunta, @Respuesta, @HerramientasJson, @Modelo, @Entrada, @Salida, @Creditos, @DuracionMs, @Error, @FechaHora);
                UPDATE dbo.CONSULTAS_IA_CONVERSACION SET FechaUltimo = @FechaHora WHERE IdConversacion = @IdConversacion;
                SELECT CAST(SCOPE_IDENTITY() AS int);
                """, new
            {
                IdConversacion = idConv, Usuario = usuarioActual, mensaje.Pregunta, mensaje.Respuesta,
                HerramientasJson = JsonSerializer.Serialize(mensaje.Herramientas, Json), Modelo = resultado.ModeloUsado ?? modelo,
                resultado.Entrada, resultado.Salida, mensaje.Creditos, mensaje.DuracionMs, Error = Recortar(mensaje.Error, 1000), mensaje.FechaHora
            }, cancellationToken: ct));
        }
        return new ConsultasIaRespuestaDto(idConv, mensaje);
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
                throw new InvalidOperationException($"Llegaste a tu tope de {propio:N0} créditos de este mes para las consultas con IA. " +
                                                    "Pedile a quien administra el sistema que lo amplíe.");
        }
    }

    internal sealed record ResultadoChat(string? Respuesta, List<ConsultasIaLlamadaDto> Llamadas, int Entrada, int Cacheada, int Salida, string? ModeloUsado, string? Error);

    private async Task<ResultadoChat> ConversarAsync(string apiKey, string modelo, string pregunta, IReadOnlyList<(string Pregunta, string? Respuesta)> historial,
        bool veCostos, string referencia, CancellationToken ct)
    {
        var mensajes = new JsonArray { new JsonObject { ["role"] = "system", ["content"] = PromptSistema(veCostos, DateTime.Today, usuario.CurrentUser?.RazonSocial) } };
        foreach (var (p, r) in historial)
        {
            mensajes.Add(new JsonObject { ["role"] = "user", ["content"] = p });
            if (!string.IsNullOrWhiteSpace(r)) mensajes.Add(new JsonObject { ["role"] = "assistant", ["content"] = r });
        }
        mensajes.Add(new JsonObject { ["role"] = "user", ["content"] = pregunta });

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
                    ["tools"] = ConsultasIaHerramientas.ParaOpenAi(),
                    // En la última ronda tiene que contestar con lo que ya tiene.
                    ["tool_choice"] = ronda == MaxRondas ? "none" : "auto"
                };
                if (ConversacionAsistenteService.SupportsCustomTemperature(modelo)) payload["temperature"] = 0.2;
                if (ConversacionAsistenteService.EsfuerzoRazonamiento(modelo) is { } esfuerzo) payload["reasoning_effort"] = esfuerzo;

                using var contenido = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json");
                using var resp = await http.PostAsync("https://api.openai.com/v1/chat/completions", contenido, ct);
                var cuerpo = await resp.Content.ReadAsStringAsync(ct);
                if (!resp.IsSuccessStatusCode)
                {
                    var codigo = await events.LogErrorAsync(Modulo, "OpenAI", new HttpRequestException($"OpenAI {(int)resp.StatusCode}"),
                        "La IA no respondió.", new { modelo, ronda, status = (int)resp.StatusCode, cuerpo = Recortar(cuerpo, 1500) }, ct: CancellationToken.None);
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
                    return new ResultadoChat(string.IsNullOrWhiteSpace(texto) ? "No obtuve una respuesta. Probá reformular la consulta." : texto.Trim(),
                        llamadas, entrada, cacheada, salida, modeloUsado, null);
                }

                mensajes.Add(JsonNode.Parse(mensaje.GetRawText()));
                foreach (var call in toolCalls.Value.EnumerateArray())
                {
                    var id = call.GetProperty("id").GetString() ?? "";
                    var fn = call.GetProperty("function");
                    var nombre = fn.GetProperty("name").GetString();
                    var argsTexto = fn.TryGetProperty("arguments", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString() ?? "{}" : "{}";
                    var (paraModelo, llamada) = await EjecutarAsync(nombre, argsTexto, veCostos, ct);
                    llamadas.Add(llamada);
                    mensajes.Add(new JsonObject { ["role"] = "tool", ["tool_call_id"] = id, ["content"] = paraModelo });
                }
            }
            return new ResultadoChat("No llegué a una respuesta con las consultas disponibles. Probá con una pregunta más concreta.",
                llamadas, entrada, cacheada, salida, modeloUsado, null);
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

    /// <summary>
    /// Ejecuta una herramienta pedida por el modelo. Devuelve lo que se le manda al modelo y lo que se guarda para la pantalla.
    /// Solo existen las herramientas de negocio: cualquier otro nombre (soporte, SQL) se rechaza.
    /// </summary>
    private async Task<(string ParaModelo, ConsultasIaLlamadaDto Llamada)> EjecutarAsync(string? nombre, string argsTexto, bool veCostos, CancellationToken ct)
    {
        var def = ConsultasIaHerramientas.Buscar(nombre);
        if (def is null)
            return (JsonSerializer.Serialize(new { error = $"La herramienta '{nombre}' no existe." }),
                new ConsultasIaLlamadaDto { Herramienta = nombre ?? "", Titulo = nombre ?? "", ArgumentosJson = argsTexto, Error = "Herramienta inexistente." });

        JsonElement args;
        try { args = JsonDocument.Parse(string.IsNullOrWhiteSpace(argsTexto) ? "{}" : argsTexto).RootElement.Clone(); }
        catch (JsonException) { args = JsonDocument.Parse("{}").RootElement.Clone(); }
        var (ajustados, aviso) = ConsultasIaHerramientas.AjustarArgumentos(def.Nombre, args, veCostos);

        var sw = Stopwatch.StartNew();
        try
        {
            var r = await CatalogoHerramientas.InvocarAsync(def, servicios.GetRequiredService(def.Tipo), ajustados, ct);
            sw.Stop();
            if (!veCostos) ConsultasIaHerramientas.QuitarCostos(r);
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

    internal static string PromptSistema(bool veCostos, DateTime hoy, string? empresa)
    {
        var es = CultureInfo.GetCultureInfo("es-AR");
        var sb = new StringBuilder();
        sb.AppendLine($"Sos el asistente de consultas de datos de AlfaCore{(string.IsNullOrWhiteSpace(empresa) ? "" : " para " + empresa.Trim())}. " +
                      "Respondés preguntas sobre ventas, compras, artículos, clientes, proveedores, cuenta corriente y stock de ESTA base de datos, " +
                      "usando las herramientas disponibles, que son de solo lectura.");
        sb.AppendLine($"Hoy es {hoy.ToString("dddd d 'de' MMMM 'de' yyyy", es)} ({hoy:yyyy-MM-dd}). Para fechas relativas ('este mes', 'el mes pasado', " +
                      "'este año') calculá primero el rango AAAA-MM-DD.");
        sb.AppendLine("Reglas:");
        sb.AppendLine("- Todo número sale de una herramienta. Nunca inventes ni estimes datos; si no alcanza con las herramientas, decilo.");
        sb.AppendLine("- Para un cliente, proveedor o artículo puntual, buscá primero su código con buscar_clientes / buscar_proveedores / buscar_articulos. " +
                      "Si hay varios parecidos y no queda claro cuál es, preguntá.");
        sb.AppendLine("- Los importes de ventas son netos de IVA, en pesos, con las notas de crédito restando.");
        sb.AppendLine("- Si una herramienta devuelve 'Advertencias', mencionalas: pueden afectar la confiabilidad del resultado.");
        sb.AppendLine("- El usuario ve debajo de tu respuesta la tabla completa de cada herramienta. No la copies entera: resumí lo importante " +
                      "(totales, los mayores, variaciones) en 2 a 5 oraciones.");
        sb.AppendLine("- Escribí en castellano rioplatense, claro y sin tecnicismos (no nombres de herramientas, vistas ni campos). " +
                      "Importes con formato argentino: $ 1.234.567,89.");
        sb.AppendLine("- Si la pregunta no es sobre los datos de la empresa, explicá brevemente qué tipo de consultas podés responder.");
        if (!veCostos)
            sb.AppendLine("- El usuario NO tiene permiso para ver costos, márgenes ni ganancias: no los menciones, no los calcules ni los estimes. " +
                          "Si los pide, explicale que su usuario no tiene ese permiso.");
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
        var permisos = await config.GetPermisosAsync(ct);
        if (!permisos.PuedeUsar) throw new InvalidOperationException("Tu usuario no tiene habilitadas las consultas con IA.");
        if ((await conexionDatos.ResolverAsync(ct)).Error is { } errorBase) throw new InvalidOperationException(errorBase);

        FilaFrecuente f;
        await using (var cn = await AbrirAsync(ct)) f = await LeerFrecuenteAsync(cn, idFrecuente, ct);
        var guardadas = JsonSerializer.Deserialize<List<LlamadaGuardada>>(f.LlamadasJson, Json) ?? [];
        var hoy = DateTime.Today;
        var resultados = new List<ConsultasIaLlamadaDto>();
        foreach (var g in guardadas)
            resultados.Add((await EjecutarAsync(g.Herramienta, ConsultasIaHerramientas.Resolver(g.Argumentos, hoy), permisos.VeCostos, ct)).Llamada);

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

        public ConsultasIaMensajeDto ToDto() => new()
        {
            IdMensaje = IdMensaje, Pregunta = Pregunta, Respuesta = Respuesta, Herramientas = Leer(HerramientasJson),
            Creditos = Creditos, DuracionMs = DuracionMs, Error = Error, FechaHora = FechaHora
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
