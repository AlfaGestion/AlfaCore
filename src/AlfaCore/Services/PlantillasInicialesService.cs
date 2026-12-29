using System.Collections.Concurrent;
using System.Text.Json;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

/// <summary>Qué pasó con cada plantilla del juego básico.</summary>
public sealed class PlantillasInicialesResultado
{
    /// <summary>No se hizo nada porque la cuenta ya tenía plantillas propias (solo en el alta automática).</summary>
    public bool YaTeniaPropias { get; set; }
    public List<string> Enviadas { get; } = [];
    public List<string> YaEstaban { get; } = [];
    /// <summary>Plantilla y motivo. Si llegó a guardarse, queda como borrador y se reintenta al volver a pedirlas.</summary>
    public List<(string Nombre, string Motivo)> ConError { get; } = [];

    /// <summary>Datos de la empresa sin cargar que alguna plantilla necesita, dicho para el usuario.</summary>
    public string Falta { get; set; } = string.Empty;

    public string Texto()
    {
        if (YaTeniaPropias) return "La cuenta ya tenía plantillas propias: no se creó ninguna.";
        var partes = new List<string>();
        if (Enviadas.Count > 0) partes.Add($"Enviadas a Meta para su aprobación: {string.Join(", ", Enviadas)}.");
        if (YaEstaban.Count > 0) partes.Add($"Ya estaban: {string.Join(", ", YaEstaban)}.");
        if (ConError.Count > 0) partes.Add("No se pudieron enviar: " + string.Join("; ", ConError.Select(x => $"{x.Nombre} ({x.Motivo.TrimEnd('.')})")) + ".");
        if (Falta.Length > 0) partes.Add(Falta);
        return string.Join(" ", partes);
    }
}

public interface IPlantillasInicialesService
{
    /// <summary>Crea las plantillas básicas que falten en la cuenta de ese número y las manda a aprobar. Se puede repetir: no duplica.</summary>
    /// <param name="soloSiNoTienePropias">Alta automática: si la cuenta ya tiene plantillas propias, no agrega nada.</param>
    Task<PlantillasInicialesResultado> CrearYEnviarAsync(int idNumero, bool soloSiNoTienePropias = false, CancellationToken ct = default);

    /// <summary>Guarda una plantilla y la manda a aprobar. Devuelve null si salió bien, o el motivo (queda como borrador).</summary>
    Task<string?> GuardarYEnviarAsync(ConversacionPlantillaSaveRequest plantilla, int idNumero, CancellationToken ct = default);

    /// <summary>CONV_PLANTILLAS_INICIALES_AUTO: crear el juego básico solo al conectar un número (de fábrica, sí).</summary>
    Task<bool> AlConectarHabilitadoAsync(CancellationToken ct = default);

    /// <summary>Aviso si la empresa no cargó su forma de pago (la usa el recordatorio de saldo), o vacío.</summary>
    Task<string> FaltaFormaPagoAsync(CancellationToken ct = default);
}

/// <summary>
/// Juego básico de plantillas de WhatsApp (2026-12-29, pedido de Evelyn: que el cliente que conecta su número no tenga que armar
/// nada). Graba y envía con las mismas rutinas de la pantalla de Plantillas (<see cref="IConversacionesService"/>).
/// </summary>
public sealed class PlantillasInicialesService(
    IConversacionesService conversaciones,
    IConversacionesConfigService config,
    ISessionService sesion,
    IAppUserSessionService usuario) : IPlantillasInicialesService
{
    public const string ClaveAlConectar = "CONV_PLANTILLAS_INICIALES_AUTO";

    // Una corrida por base: el alta automática y el botón a la vez crearían dos veces la misma plantilla en Meta.
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> EnCurso = new(StringComparer.OrdinalIgnoreCase);

    public async Task<PlantillasInicialesResultado> CrearYEnviarAsync(int idNumero, bool soloSiNoTienePropias = false, CancellationToken ct = default)
    {
        var numero = await config.GetWhatsAppNumeroAsync(idNumero, ct)
            ?? throw new InvalidOperationException("El WhatsApp seleccionado ya no está disponible.");
        var activa = sesion.GetActiveSession();
        var turno = EnCurso.GetOrAdd($"{activa?.Servidor}|{activa?.BaseDatos}", _ => new SemaphoreSlim(1, 1));
        await turno.WaitAsync(ct);
        try
        {
            // Primero lo que ya hay en Meta: una plantilla creada desde otro lado no se repite.
            await conversaciones.SyncTemplatesCatalogFromMetaAsync(idNumero, null, ct);
            var existentes = await conversaciones.GetTemplatesAsync(new ConversacionPlantillaFilters { IdNumeroWhatsApp = idNumero, IncluirInactivas = true }, ct);
            var r = new PlantillasInicialesResultado();
            if (soloSiNoTienePropias && existentes.Any(e => !EsDeMuestra(e)))
            {
                r.YaTeniaPropias = true;
                return r;
            }

            foreach (var p in PlantillasInicialesCatalogo.Todas)
            {
                ct.ThrowIfCancellationRequested();
                var ya = existentes.FirstOrDefault(e => string.Equals(e.NombreMeta, p.NombreMeta, StringComparison.OrdinalIgnoreCase));
                if (ya is not null && !EsBorradorSinEnviar(ya))
                {
                    r.YaEstaban.Add(p.NombreVisible);
                    continue;
                }
                var error = ya is null
                    ? await GuardarYEnviarAsync(PlantillasInicialesCatalogo.Compilar(p, numero.Nombre), idNumero, ct)
                    : await EnviarAsync(ya.IdPlantilla, idNumero, ct);
                if (error is null) r.Enviadas.Add(p.NombreVisible);
                else r.ConError.Add((p.NombreVisible, error));
            }
            r.Falta = await FaltaFormaPagoAsync(ct);
            return r;
        }
        finally { turno.Release(); }
    }

    public async Task<string?> GuardarYEnviarAsync(ConversacionPlantillaSaveRequest plantilla, int idNumero, CancellationToken ct = default)
    {
        plantilla.IdNumeroWhatsApp = idNumero;
        plantilla.UsuarioAccion = Usuario;
        plantilla.SistemaAccion = Sistema;
        long id;
        try { id = await conversaciones.SaveTemplateDraftAsync(plantilla, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { return Motivo(ex); }
        return await EnviarAsync(id, idNumero, ct);
    }

    private async Task<string?> EnviarAsync(long idPlantilla, int idNumero, CancellationToken ct)
    {
        try
        {
            await conversaciones.SubmitTemplateForApprovalAsync(new ConversacionPlantillaSubmitRequest
            { IdPlantilla = idPlantilla, IdNumeroWhatsApp = idNumero, UsuarioAccion = Usuario, SistemaAccion = Sistema }, ct);
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { return Motivo(ex); }
    }

    public async Task<bool> AlConectarHabilitadoAsync(CancellationToken ct = default)
    {
        await using var cn = new SqlConnection(sesion.GetConnectionString());
        var valor = await cn.ExecuteScalarAsync<string>(new CommandDefinition(
            "SELECT TOP (1) LTRIM(RTRIM(ISNULL(VALOR, ''))) FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = @Clave;",
            new { Clave = ClaveAlConectar }, cancellationToken: ct));
        return EstaHabilitado(valor);
    }

    internal const string AvisoFormaPago = "Para que el recordatorio de saldo salga completo falta la forma de pago de la empresa: " +
        "decile a Alfi tu alias o CBU y a nombre de quién está, y la carga; o completala en Ventas → Reclamo de saldos → Mensaje y configuración.";

    public async Task<string> FaltaFormaPagoAsync(CancellationToken ct = default)
    {
        // Es solo un aviso: si no se puede leer, no tiene que tapar el resultado de las plantillas que ya se enviaron.
        try
        {
            await using var cn = new SqlConnection(sesion.GetConnectionString());
            var cargadas = await cn.ExecuteScalarAsync<int>(new CommandDefinition("""
                SELECT COUNT(1) FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) IN (N'RECLAMO-SALDOS-FORMA-PAGO', N'CONV_COBRANZA_FORMA_PAGO')
                    AND (LTRIM(RTRIM(ISNULL(VALOR,''))) <> '' OR ISNULL(CONVERT(nvarchar(max),ValorAux),'') <> '');
                """, cancellationToken: ct));
            return cargadas > 0 ? string.Empty : AvisoFormaPago;
        }
        catch (Exception ex) when (ex is SqlException or InvalidOperationException) { return string.Empty; }
    }

    internal static bool EstaHabilitado(string? valor) => (valor ?? string.Empty).Trim().ToUpperInvariant() is not ("N" or "NO" or "0" or "FALSE");

    /// <summary>Las que Meta pone sola en una cuenta nueva.</summary>
    internal static bool EsDeMuestra(ConversacionPlantillaDto p)
        => string.Equals(p.NombreMeta, "hello_world", StringComparison.OrdinalIgnoreCase) || p.NombreMeta.StartsWith("sample_", StringComparison.OrdinalIgnoreCase);

    internal static bool EsBorradorSinEnviar(ConversacionPlantillaDto p)
        => p.Activa && !p.EsMetaRemota && string.IsNullOrWhiteSpace(p.MetaTemplateId)
           && (string.IsNullOrWhiteSpace(p.EstadoMeta) || string.Equals(p.EstadoMeta, "DRAFT", StringComparison.OrdinalIgnoreCase));

    /// <summary>El motivo que da Meta (viene en JSON dentro del error) o el mensaje del sistema.</summary>
    internal static string Motivo(Exception ex)
    {
        for (var e = ex; e is not null; e = e.InnerException)
        {
            var desde = e is HttpRequestException ? e.Message.IndexOf('{') : -1;
            if (desde < 0) continue;
            try
            {
                using var doc = JsonDocument.Parse(e.Message[desde..]);
                if (!doc.RootElement.TryGetProperty("error", out var error)) continue;
                foreach (var campo in new[] { "error_user_msg", "message" })
                    if (error.TryGetProperty(campo, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s) return s;
            }
            catch (JsonException) { }
        }
        return ex is AppUserFacingException { InnerException: InvalidOperationException causa } and not { InnerException: AppUserFacingException } ? causa.Message
            : ex is AppUserFacingException u ? $"{u.UserMessage} (incidente {u.ErrorCode})" : ex.Message;
    }

    private string Usuario => usuario.CurrentUser?.UserName?.Trim() is { Length: > 0 } u ? u : "ALFI";
    private string? Sistema => usuario.CurrentUser?.SystemCode;
}

public interface IPlantillasInicialesDisparador
{
    /// <summary>Al conectar un número nuevo: crea y manda a aprobar el juego básico, en segundo plano. Nunca demora ni rompe el alta.</summary>
    void AlConectar(int idBase, IReadOnlyCollection<int> idNumeros);
}

public sealed class PlantillasInicialesDisparador(IServiceScopeFactory scopes, ILogger<PlantillasInicialesDisparador> logger) : IPlantillasInicialesDisparador
{
    public void AlConectar(int idBase, IReadOnlyCollection<int> idNumeros)
    {
        if (idBase > 0 && idNumeros.Count > 0) _ = Task.Run(() => EjecutarAsync(idBase, idNumeros));
    }

    internal async Task EjecutarAsync(int idBase, IReadOnlyCollection<int> idNumeros)
    {
        try
        {
            // Scope propio con la base fijada: el alta puede venir del proceso de fondo (sin sesión) o de una pantalla que se cierra.
            using var scope = scopes.CreateScope();
            var b = await scope.ServiceProvider.GetRequiredService<ICentralBasesService>().GetByIdAsync(idBase)
                ?? throw new InvalidOperationException($"La base {idBase} no existe.");
            scope.ServiceProvider.GetRequiredService<ISessionService>().SetWebhookOverride(new SessionDto
            {
                BaseId = b.IdBase, Nombre = b.Nombre, Servidor = b.DbServer, BaseDatos = b.DbName,
                Usuario = b.DbUser, Password = b.DbPassword, TrustServerCertificate = true
            });
            var eventos = scope.ServiceProvider.GetRequiredService<IAppEventService>();
            var servicio = scope.ServiceProvider.GetRequiredService<IPlantillasInicialesService>();
            if (!await servicio.AlConectarHabilitadoAsync()) return;
            foreach (var id in idNumeros)
            {
                try
                {
                    var r = await servicio.CrearYEnviarAsync(id, soloSiNoTienePropias: true);
                    await eventos.LogAuditAsync("Conversaciones", "PlantillasIniciales", "CONV_PLANTILLAS", id.ToString(), r.Texto(),
                        new { IdNumero = id, r.Enviadas, r.YaEstaban, ConError = r.ConError.Select(x => $"{x.Nombre}: {x.Motivo}") }, CancellationToken.None);
                }
                catch (Exception ex)
                {
                    await eventos.LogErrorAsync("Conversaciones", "PlantillasIniciales", ex,
                        "No se pudieron crear las plantillas básicas del WhatsApp recién conectado.", new { IdNumero = id }, ct: CancellationToken.None);
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "No se pudieron crear las plantillas básicas en la base {IdBase}.", idBase);
        }
    }
}
