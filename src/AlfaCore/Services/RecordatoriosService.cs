using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

/// <summary>Un recordatorio personal ("recordame mañana a las 9 mandarle un mensaje a Carlos").</summary>
public sealed class RecordatorioDto
{
    public long IdRecordatorio { get; set; }
    public string Usuario { get; set; } = string.Empty;
    public string Texto { get; set; } = string.Empty;
    public DateTime FechaHora { get; set; }
    public string Estado { get; set; } = RecordatorioEstados.Pendiente;
    /// <summary>Charla de Alfi donde se pidió: ahí quedan el aviso y lo que marcó el usuario. Null si no vino de Alfi.</summary>
    public int? IdConversacionIa { get; set; }
}

public static class RecordatorioEstados
{
    public const string Pendiente = "PENDIENTE";
    /// <summary>Ya llegó la hora y se mandó la notificación; sigue a la vista hasta que el usuario lo marque Listo.</summary>
    public const string Avisado = "AVISADO";
    public const string Hecho = "HECHO";
    public const string Cancelado = "CANCELADO";
}

/// <summary>Cómo avisa la burbuja: con sonido o no, y cada cuánto revisa (TA_CONFIGURACION, grupo AYUDA).</summary>
public sealed record RecordatoriosConfig(bool Sonido, int RevisarCadaSeg);

public interface IRecordatoriosService
{
    /// <summary>Crea un recordatorio del usuario de la sesión. La fecha tiene que ser futura.</summary>
    Task<long> CrearAsync(string texto, DateTime fechaHora, int? idConversacionIa = null, CancellationToken ct = default);
    /// <summary>Los del usuario que todavía no marcó Listo ni canceló (los vencidos primero).</summary>
    Task<IReadOnlyList<RecordatorioDto>> PendientesAsync(CancellationToken ct = default);
    /// <summary>Los del usuario cuya hora ya llegó y no marcó Listo: los que la burbuja tiene que avisar.</summary>
    Task<IReadOnlyList<RecordatorioDto>> VencidosAsync(CancellationToken ct = default);
    Task MarcarHechoAsync(long idRecordatorio, CancellationToken ct = default);
    Task PosponerAsync(long idRecordatorio, DateTime nuevaFechaHora, CancellationToken ct = default);
    Task CancelarAsync(long idRecordatorio, CancellationToken ct = default);
    Task<RecordatoriosConfig> ConfigAsync(CancellationToken ct = default);
    /// <summary>Job: manda la notificación de los vencidos de la base activa y los marca avisados. Devuelve cuántos.</summary>
    Task<int> ProcesarVencidosAsync(CancellationToken ct = default);
}

/// <summary>
/// Recordatorios personales (2026-12-17). Cada usuario ve y toca solo los suyos. A la hora indicada el job manda la
/// notificación al celular o la PC (las que el usuario activó, con el mismo servicio de los avisos de la campana) y la
/// burbuja de Alfi lo muestra con sonido y movimiento hasta que lo marque Listo o lo posponga.
/// </summary>
public sealed class RecordatoriosService(
    ISessionService sessionService,
    IConfiguration configuration,
    IAppModeService appMode,
    IAppUserSessionService usuarios,
    INotificacionesPushService push,
    IAppEventService eventos) : IRecordatoriosService
{
    private const string Modulo = "Recordatorios";
    internal const string ClaveSonido = "ALFI_RECORDATORIOS_SONIDO";
    internal const string ClaveRevisar = "ALFI_RECORDATORIOS_REVISAR_SEG";
    internal const int MaxTexto = 500;

    private string ConnectionString => TenantConnectionGuard.Resolve(sessionService, configuration, appMode, Modulo);

    private string Usuario => (usuarios.CurrentUser?.UserName ?? string.Empty).Trim() is { Length: > 0 } u ? u
        : throw new InvalidOperationException("Iniciá sesión para usar los recordatorios.");

    private async Task<SqlConnection?> AbrirAsync(CancellationToken ct)
    {
        var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct);
        if (await cn.ExecuteScalarAsync<int>(new CommandDefinition(
                "SELECT CASE WHEN OBJECT_ID(N'dbo.ALFACORE_RECORDATORIOS', N'U') IS NULL THEN 0 ELSE 1 END;", cancellationToken: ct)) == 1)
            return cn;
        await cn.DisposeAsync();
        return null;
    }

    private async Task<SqlConnection> RequerirAsync(CancellationToken ct) =>
        await AbrirAsync(ct) ?? throw new InvalidOperationException("Los recordatorios todavía no están disponibles en esta base (falta aplicar la actualización).");

    public async Task<long> CrearAsync(string texto, DateTime fechaHora, int? idConversacionIa = null, CancellationToken ct = default)
    {
        var t = (texto ?? string.Empty).Trim();
        if (t.Length == 0) throw new InvalidOperationException("Falta qué hay que recordar.");
        if (t.Length > MaxTexto) t = t[..MaxTexto];
        if (fechaHora <= DateTime.Now) throw new InvalidOperationException("La hora del recordatorio tiene que ser futura.");
        await using var cn = await RequerirAsync(ct);
        var id = await cn.ExecuteScalarAsync<long>(new CommandDefinition("""
            INSERT INTO dbo.ALFACORE_RECORDATORIOS (Usuario, Texto, FechaHora, IdConversacionIa) VALUES (@Usuario, @Texto, @FechaHora, @Conv);
            SELECT CAST(SCOPE_IDENTITY() AS bigint);
            """, new { Usuario, Texto = t, FechaHora = fechaHora, Conv = idConversacionIa }, cancellationToken: ct));
        await eventos.LogAuditAsync(Modulo, "Crear", "ALFACORE_RECORDATORIOS", id.ToString(), "Recordatorio creado.", new { fechaHora }, ct);
        return id;
    }

    public async Task<IReadOnlyList<RecordatorioDto>> PendientesAsync(CancellationToken ct = default)
    {
        await using var cn = await AbrirAsync(ct);
        if (cn is null) return [];
        return (await cn.QueryAsync<RecordatorioDto>(new CommandDefinition("""
            SELECT TOP (50) IdRecordatorio, Usuario, Texto, FechaHora, Estado, IdConversacionIa FROM dbo.ALFACORE_RECORDATORIOS
            WHERE Usuario = @Usuario AND Estado IN ('PENDIENTE', 'AVISADO') ORDER BY FechaHora;
            """, new { Usuario }, cancellationToken: ct))).AsList();
    }

    public async Task<IReadOnlyList<RecordatorioDto>> VencidosAsync(CancellationToken ct = default)
    {
        await using var cn = await AbrirAsync(ct);
        if (cn is null) return [];
        var vencidos = (await cn.QueryAsync<RecordatorioDto>(new CommandDefinition("""
            SELECT TOP (20) IdRecordatorio, Usuario, Texto, FechaHora, Estado, IdConversacionIa FROM dbo.ALFACORE_RECORDATORIOS
            WHERE Usuario = @Usuario AND Estado IN ('PENDIENTE', 'AVISADO') AND FechaHora <= GETDATE() ORDER BY FechaHora;
            """, new { Usuario }, cancellationToken: ct))).AsList();
        // Si el job no corrió todavía (o está apagado), el aviso igual queda en la charla al mostrarlo la burbuja.
        foreach (var r in vencidos) await AnotarAvisoAsync(cn, r, ct);
        return vencidos;
    }

    public async Task MarcarHechoAsync(long idRecordatorio, CancellationToken ct = default)
    {
        await using var cn = await RequerirAsync(ct);
        var r = await CambiarAsync(cn, idRecordatorio, "Estado = 'HECHO', FechaHoraCierre = GETDATE()", null, ct);
        await AnotarEnCharlaAsync(cn, r, "Listo", "Listo, lo marqué como hecho.", ct);
    }

    public async Task PosponerAsync(long idRecordatorio, DateTime nuevaFechaHora, CancellationToken ct = default)
    {
        if (nuevaFechaHora <= DateTime.Now) throw new InvalidOperationException("La nueva hora tiene que ser futura.");
        await using var cn = await RequerirAsync(ct);
        // Vuelve a sonar a la nueva hora: el aviso se anota otra vez en la charla.
        var r = await CambiarAsync(cn, idRecordatorio,
            "Estado = 'PENDIENTE', FechaHora = @Nueva, FechaHoraAviso = NULL, PushEnviados = NULL, AvisoEnCharla = 0", nuevaFechaHora, ct);
        var minutos = (int)Math.Round((nuevaFechaHora - DateTime.Now).TotalMinutes);
        var pedido = minutos >= 55 && minutos <= 65 ? "Recordámelo en 1 hora" : $"Recordámelo en {Math.Max(1, minutos)} min";
        await AnotarEnCharlaAsync(cn, r, pedido, $"Dale, te lo vuelvo a recordar el {ConsultasIa.RecordatoriosAccionesAlfi.Texto(nuevaFechaHora)}.", ct);
    }

    public async Task CancelarAsync(long idRecordatorio, CancellationToken ct = default)
    {
        await using var cn = await RequerirAsync(ct);
        await CambiarAsync(cn, idRecordatorio, "Estado = 'CANCELADO', FechaHoraCierre = GETDATE()", null, ct);
    }

    private async Task<RecordatorioDto> CambiarAsync(SqlConnection cn, long id, string set, DateTime? nueva, CancellationToken ct)
    {
        // Solo los propios y abiertos: nadie toca el recordatorio de otro.
        var n = await cn.ExecuteAsync(new CommandDefinition($"""
            UPDATE dbo.ALFACORE_RECORDATORIOS SET {set}
            WHERE IdRecordatorio = @Id AND Usuario = @Usuario AND Estado IN ('PENDIENTE', 'AVISADO');
            """, new { Id = id, Usuario, Nueva = nueva }, cancellationToken: ct));
        if (n == 0) throw new InvalidOperationException("Ese recordatorio ya no está pendiente.");
        return await cn.QuerySingleAsync<RecordatorioDto>(new CommandDefinition(
            "SELECT IdRecordatorio, Usuario, Texto, FechaHora, Estado, IdConversacionIa FROM dbo.ALFACORE_RECORDATORIOS WHERE IdRecordatorio = @Id;",
            new { Id = id }, cancellationToken: ct));
    }

    /// <summary>"Te recuerdo: ..." en la charla de Alfi donde se pidió, una sola vez por cada vez que suena.</summary>
    private Task AnotarAvisoAsync(SqlConnection cn, RecordatorioDto r, CancellationToken ct) =>
        AnotarEnCharlaAsync(cn, r, "", AvisoEnCharla(r), ct, soloUnaVez: true);

    internal static string AvisoEnCharla(RecordatorioDto r) =>
        $"⏰ **Te recuerdo:** {r.Texto} (era para el {ConsultasIa.RecordatoriosAccionesAlfi.Texto(r.FechaHora)}).";

    /// <summary>
    /// Agrega un mensaje a la charla de Alfi del recordatorio (si vino de una y sigue siendo del usuario). Pregunta vacía: lo dice
    /// Alfi solo (el aviso). Nunca frena el recordatorio: si no se puede anotar, se registra y sigue.
    /// </summary>
    private async Task AnotarEnCharlaAsync(SqlConnection cn, RecordatorioDto r, string pregunta, string respuesta, CancellationToken ct, bool soloUnaVez = false)
    {
        if (r.IdConversacionIa is not int conv) return;
        // El aviso se anota una sola vez por cada vez que suena (la burbuja revisa seguido y el job también lo toma).
        var unaVez = soloUnaVez
            ? "UPDATE dbo.ALFACORE_RECORDATORIOS SET AvisoEnCharla = 1 WHERE IdRecordatorio = @Id AND AvisoEnCharla = 0; IF @@ROWCOUNT = 1"
            : "";
        try
        {
            await cn.ExecuteAsync(new CommandDefinition($"""
                IF OBJECT_ID(N'dbo.CONSULTAS_IA_MENSAJE', N'U') IS NOT NULL
                   AND EXISTS (SELECT 1 FROM dbo.CONSULTAS_IA_CONVERSACION WHERE IdConversacion = @Conv AND Usuario = @Usuario AND Baja = 0)
                BEGIN
                    {unaVez}
                    BEGIN
                        INSERT INTO dbo.CONSULTAS_IA_MENSAJE (IdConversacion, Usuario, Pregunta, Respuesta, FechaHora)
                        VALUES (@Conv, @Usuario, @Pregunta, @Respuesta, GETDATE());
                        UPDATE dbo.CONSULTAS_IA_CONVERSACION SET FechaUltimo = GETDATE() WHERE IdConversacion = @Conv;
                    END
                END
                """, new { Conv = conv, r.Usuario, Id = r.IdRecordatorio, Pregunta = pregunta, Respuesta = respuesta }, cancellationToken: ct));
        }
        catch (SqlException ex)
        {
            await eventos.LogErrorAsync(Modulo, "Charla", ex, "No se pudo anotar el recordatorio en la charla de Alfi.",
                new { r.IdRecordatorio }, AppEventSeverity.Warning, ct);
        }
    }

    public async Task<RecordatoriosConfig> ConfigAsync(CancellationToken ct = default)
    {
        var sonido = true;
        var cada = 30;
        try
        {
            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(ct);
            var filas = await cn.QueryAsync<(string Clave, string Valor)>(new CommandDefinition("""
                IF OBJECT_ID(N'dbo.TA_CONFIGURACION', N'U') IS NOT NULL
                    SELECT UPPER(LTRIM(RTRIM(CLAVE))), LTRIM(RTRIM(ISNULL(VALOR, ''))) FROM dbo.TA_CONFIGURACION
                    WHERE UPPER(LTRIM(RTRIM(CLAVE))) IN (@Sonido, @Revisar);
                """, new { Sonido = ClaveSonido, Revisar = ClaveRevisar }, cancellationToken: ct));
            foreach (var (clave, valor) in filas)
            {
                if (clave == ClaveSonido) sonido = !valor.StartsWith('N') && !valor.StartsWith('n');
                if (clave == ClaveRevisar && int.TryParse(valor, out var s)) cada = Math.Clamp(s, 10, 600);
            }
        }
        catch (SqlException) { /* con los valores por defecto */ }
        return new RecordatoriosConfig(sonido, cada);
    }

    public async Task<int> ProcesarVencidosAsync(CancellationToken ct = default)
    {
        await using var cn = await AbrirAsync(ct);
        if (cn is null) return 0;
        var vencidos = (await cn.QueryAsync<RecordatorioDto>(new CommandDefinition("""
            SELECT TOP (200) IdRecordatorio, Usuario, Texto, FechaHora, Estado, IdConversacionIa FROM dbo.ALFACORE_RECORDATORIOS
            WHERE Estado = 'PENDIENTE' AND FechaHora <= GETDATE() ORDER BY FechaHora;
            """, cancellationToken: ct))).AsList();
        foreach (var r in vencidos)
        {
            // Se marca antes de mandar: si dos servidores lo toman a la vez, uno solo lo avisa.
            var tomado = await cn.ExecuteAsync(new CommandDefinition("""
                UPDATE dbo.ALFACORE_RECORDATORIOS SET Estado = 'AVISADO', FechaHoraAviso = GETDATE()
                WHERE IdRecordatorio = @Id AND Estado = 'PENDIENTE';
                """, new { Id = r.IdRecordatorio }, cancellationToken: ct));
            if (tomado == 0) continue;
            await AnotarAvisoAsync(cn, r, ct);
            var enviados = 0;
            try
            {
                var res = await push.NotifyAvisoAsync([r.Usuario], "⏰ Recordatorio", r.Texto, "/", ct);
                enviados = res.SuccessCount;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Sin notificación igual queda avisado: la burbuja lo muestra al entrar.
                await eventos.LogErrorAsync(Modulo, "Push", ex, "No se pudo mandar la notificación del recordatorio.",
                    new { r.IdRecordatorio }, AppEventSeverity.Warning, ct);
            }
            await cn.ExecuteAsync(new CommandDefinition("UPDATE dbo.ALFACORE_RECORDATORIOS SET PushEnviados = @N WHERE IdRecordatorio = @Id;",
                new { N = enviados, Id = r.IdRecordatorio }, cancellationToken: ct));
        }
        return vencidos.Count;
    }
}
