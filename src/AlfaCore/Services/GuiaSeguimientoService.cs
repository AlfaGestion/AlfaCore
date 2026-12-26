using AlfaCore.Common;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public interface IGuiaSeguimientoService
{
    /// <summary>Clave del enlace del chofer para la guía («/{empresa}/reparto/{clave}»); la crea la primera vez. Con <paramref name="renovar"/>, el enlace anterior deja de servir.</summary>
    Task<string> EnlaceAsync(string guia, bool renovar, CancellationToken ct = default);
    /// <summary>Vuelve a leer cómo va el reparto, sin tocar el orden ni lo que el usuario esté editando.</summary>
    Task ActualizarAsync(GuiaRecorrido r, CancellationToken ct = default);
}

/// <summary>Seguimiento del reparto visto desde la oficina. Lo que manda el chofer entra por <see cref="RepartoChoferService"/>.</summary>
public sealed class GuiaSeguimientoService(ISessionService sessions, IAppUserSessionService users, IPermissionService permissions, IAppEventService events,
    ICentralPublicLinkService enlaces) : LogisticaEjecutor(sessions, users, permissions, events), IGuiaSeguimientoService
{
    private readonly ISessionService _sessions = sessions;
    private readonly IAppUserSessionService _users = users;

    public Task<string> EnlaceAsync(string guia, bool renovar, CancellationToken ct = default) => EjecutarAsync(GuiaCargaService.MenuKey, "Enlace del chofer", async cn =>
    {
        if (!await ExisteTablaAsync(cn, null, GuiaSeguimientoDatos.Tabla, ct))
            throw Regla("Falta actualizar la base para el seguimiento (ALFACORE_LOGISTICA_SEGUIMIENTO). Reiniciá AlfaCore para aplicar la actualización.");
        var idWeb = _users.CurrentUser?.IdWeb?.Trim() ?? ""; var idBase = _sessions.GetActiveSession()?.BaseId ?? 0;
        if (idWeb.Length == 0 || idBase <= 0) throw Regla("Para compartir el reparto hay que entrar a AlfaCore con el usuario de la empresa.");
        int id;
        await using (var tx = (SqlTransaction)await cn.BeginTransactionAsync(ct))
        {
            await GuiaCargaService.BloquearGuiaAsync(cn, tx, guia, ct);
            if (await cn.ExecuteScalarAsync<int>(Cmd("SELECT COUNT(*) FROM dbo.ALFACORE_LOGISTICA_RECORRIDO_PARADA WHERE IdComprobante = @guia;", new { guia }, tx, ct)) == 0)
                throw Regla("Grabá el recorrido antes de mandárselo al chofer.");
            id = await cn.ExecuteScalarAsync<int>(Cmd("""
                IF NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_LOGISTICA_SEGUIMIENTO WHERE IdComprobante = @guia)
                    INSERT INTO dbo.ALFACORE_LOGISTICA_SEGUIMIENTO (IdComprobante, Usuario) VALUES (@guia, @usuario);
                SELECT Id FROM dbo.ALFACORE_LOGISTICA_SEGUIMIENTO WHERE IdComprobante = @guia;
                """, new { guia, usuario = Corto(Usuario, 50) }, tx, ct));
            await tx.CommitAsync(ct);
        }
        var enlace = await enlaces.GetOrCreateAsync(idWeb, idBase, PublicLinkTipos.Reparto, id, null, ct);
        if (renovar) enlace = await enlaces.RegenerateAsync(enlace.IdPublicLink, ct);
        return $"{Uri.EscapeDataString(idWeb)}/reparto/{enlace.Token}";
    }, ct);

    public Task ActualizarAsync(GuiaRecorrido r, CancellationToken ct = default) => EjecutarAsync(GuiaCargaService.MenuKey, "Seguimiento", async cn =>
    {
        await GuiaSeguimientoDatos.CargarAsync(cn, r, ct);
        return true;
    }, ct);
}

/// <summary>Lectura y escritura del seguimiento, comunes a la oficina y al chofer.</summary>
internal static class GuiaSeguimientoDatos
{
    public const string Tabla = "ALFACORE_LOGISTICA_SEGUIMIENTO";
    /// <summary>Una marca que llega después de esto no se cree: el reloj del teléfono cambió o el dato es basura.</summary>
    private const long MaximoAtraso = 7L * 24 * 3600 * 1000;

    private static CommandDefinition Cmd(string sql, object? p, SqlTransaction? tx, CancellationToken ct) => new(sql, p, tx, commandTimeout: 30, cancellationToken: ct);

    private sealed class Fila
    {
        public DateTime? Inicio { get; set; } public DateTime? Fin { get; set; } public double? Latitud { get; set; } public double? Longitud { get; set; }
        public DateTime? PosicionFecha { get; set; } public DateTime Ahora { get; set; }
    }
    private sealed class FilaEntrega
    {
        public string Cuenta { get; set; } = ""; public string ClaveDomicilio { get; set; } = ""; public string Estado { get; set; } = ""; public string Motivo { get; set; } = "";
        public string Recibio { get; set; } = ""; public string Observacion { get; set; } = ""; public double? Latitud { get; set; } public double? Longitud { get; set; }
        public int? PrecisionMetros { get; set; } public DateTime FechaHora { get; set; }
    }

    public static async Task CargarAsync(SqlConnection cn, GuiaRecorrido r, CancellationToken ct)
    {
        if (await cn.ExecuteScalarAsync<int?>(Cmd("SELECT OBJECT_ID(N'dbo.ALFACORE_LOGISTICA_SEGUIMIENTO_ENTREGA');", null, null, ct)) is null) return;
        var guia = r.Guia.Comprobante;
        using var g = await cn.QueryMultipleAsync(Cmd("""
            SELECT Inicio, Fin, Latitud, Longitud, PosicionFecha, GETDATE() Ahora FROM dbo.ALFACORE_LOGISTICA_SEGUIMIENTO WHERE IdComprobante = @guia;
            SELECT Cuenta, ClaveDomicilio, Estado, Motivo, Recibio, Observacion, Latitud, Longitud, PrecisionMetros, FechaHora
            FROM dbo.ALFACORE_LOGISTICA_SEGUIMIENTO_ENTREGA WHERE IdComprobante = @guia AND Estado <> '';
            """, new { guia }, null, ct));
        var f = await g.ReadFirstOrDefaultAsync<Fila>();
        var entregas = (await g.ReadAsync<FilaEntrega>()).ToDictionary(e => $"{e.Cuenta}|{e.ClaveDomicilio}");
        r.Seguimiento = f is null ? null : new() { Inicio = f.Inicio, Fin = f.Fin, Punto = GuiaRecorridoCalculo.Punto(f.Latitud, f.Longitud), PosicionFecha = f.PosicionFecha, Ahora = f.Ahora };
        foreach (var p in r.Paradas)
            p.Entrega = !entregas.TryGetValue(p.Clave, out var e) ? null : new()
            {
                Estado = e.Estado, Motivo = e.Motivo, Recibio = e.Recibio, Observacion = e.Observacion, FechaHora = e.FechaHora,
                Punto = GuiaRecorridoCalculo.Punto(e.Latitud, e.Longitud), Precision = e.PrecisionMetros
            };
    }

    /// <summary>
    /// Graba lo que manda el teléfono, en orden. La hora la pone la base restando lo que el aviso estuvo esperando señal: no depende del reloj
    /// del teléfono. Repetir un aviso no cambia nada, y uno viejo no pisa a uno más nuevo.
    /// </summary>
    public static async Task RegistrarAsync(SqlConnection cn, SqlTransaction tx, string guia, IReadOnlyList<RepartoEvento> eventos, CancellationToken ct)
    {
        // Dos envíos a la vez (el enlace abierto en dos pestañas) van de a uno.
        await cn.ExecuteScalarAsync<int?>(Cmd("SELECT Id FROM dbo.ALFACORE_LOGISTICA_SEGUIMIENTO WITH (UPDLOCK, HOLDLOCK) WHERE IdComprobante = @guia;", new { guia }, tx, ct));
        foreach (var e in eventos)
        {
            var hace = Math.Clamp(e.Hace, 0, MaximoAtraso);
            var punto = GuiaRecorridoCalculo.Punto(e.Lat, e.Lng);
            var corte = e.Clave.IndexOf('|');
            var p = new
            {
                guia, segundos = (int)(hace / 1000), ms = (int)(hace % 1000), lat = punto?.Lat, lng = punto?.Lng, precision = e.Precision is { } m && double.IsFinite(m) ? (int?)Math.Ceiling(Math.Clamp(m, 0, 100000)) : null,
                cuenta = corte < 0 ? "" : e.Clave[..corte], domicilio = corte < 0 ? "" : e.Clave[(corte + 1)..],
                estado = e.Estado, motivo = e.Estado == GuiaEntrega.No ? Corto(e.Motivo, 60) : "", recibio = e.Estado is GuiaEntrega.No or "" ? "" : Corto(e.Recibio, 60), observacion = e.Estado == "" ? "" : Corto(e.Observacion, 200)
            };
            const string hora = "DECLARE @fecha datetime; SET @fecha = DATEADD(millisecond, -@ms, DATEADD(second, -@segundos, GETDATE()));\n";
            switch (e.Tipo)
            {
                case RepartoEvento.Inicio:
                    await cn.ExecuteAsync(Cmd(hora + "UPDATE dbo.ALFACORE_LOGISTICA_SEGUIMIENTO SET Inicio = ISNULL(Inicio, @fecha), Fin = NULL WHERE IdComprobante = @guia;", p, tx, ct));
                    break;
                case RepartoEvento.Fin:
                    await cn.ExecuteAsync(Cmd(hora + "UPDATE dbo.ALFACORE_LOGISTICA_SEGUIMIENTO SET Inicio = ISNULL(Inicio, @fecha), Fin = @fecha WHERE IdComprobante = @guia;", p, tx, ct));
                    break;
                case RepartoEvento.Entrega:
                    await cn.ExecuteAsync(Cmd(hora + """
                        UPDATE dbo.ALFACORE_LOGISTICA_SEGUIMIENTO SET Inicio = @fecha WHERE IdComprobante = @guia AND Inicio IS NULL;
                        UPDATE dbo.ALFACORE_LOGISTICA_SEGUIMIENTO_ENTREGA SET Estado = @estado, Motivo = @motivo, Recibio = @recibio, Observacion = @observacion,
                               Latitud = @lat, Longitud = @lng, PrecisionMetros = @precision, FechaHora = @fecha
                        WHERE IdComprobante = @guia AND Cuenta = @cuenta AND ClaveDomicilio = @domicilio AND FechaHora <= @fecha;
                        IF @@ROWCOUNT = 0 AND NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_LOGISTICA_SEGUIMIENTO_ENTREGA WHERE IdComprobante = @guia AND Cuenta = @cuenta AND ClaveDomicilio = @domicilio)
                            INSERT INTO dbo.ALFACORE_LOGISTICA_SEGUIMIENTO_ENTREGA (IdComprobante, Cuenta, ClaveDomicilio, Estado, Motivo, Recibio, Observacion, Latitud, Longitud, PrecisionMetros, FechaHora)
                            VALUES (@guia, @cuenta, @domicilio, @estado, @motivo, @recibio, @observacion, @lat, @lng, @precision, @fecha);
                        """, p, tx, ct));
                    break;
            }
            // La posición se guarda solo mientras dura el reparto, y solo la última.
            if (punto is not null)
                await cn.ExecuteAsync(Cmd(hora + """
                    UPDATE dbo.ALFACORE_LOGISTICA_SEGUIMIENTO SET Latitud = @lat, Longitud = @lng, PrecisionMetros = @precision, PosicionFecha = @fecha
                    WHERE IdComprobante = @guia AND Inicio IS NOT NULL AND (Fin IS NULL OR @fecha <= Fin) AND (PosicionFecha IS NULL OR PosicionFecha <= @fecha);
                    """, p, tx, ct));
        }
    }

    private static string Corto(string? texto, int max) { var v = (texto ?? "").Trim(); return v.Length <= max ? v : v[..max]; }
}
