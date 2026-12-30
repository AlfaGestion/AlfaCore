using System.Globalization;
using System.Text.Json;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services.ConsultasIa;

/// <summary>
/// Confirmación de las tareas del Asistente IA. La tarea vive dentro de CONSULTAS_IA_MENSAJE.HerramientasJson (en la llamada
/// que la preparó). Al confirmar se marca "en curso" con bloqueo de la fila, para que un doble clic o dos pestañas no la hagan
/// dos veces; después se ejecuta con el permiso del usuario de ese momento y queda el resultado.
/// </summary>
public sealed partial class ConsultasIaService
{
    /// <summary>Una tarea preparada hace más de este tiempo no se confirma: los precios o los códigos pudieron cambiar.</summary>
    internal static readonly TimeSpan VigenciaTarea = TimeSpan.FromHours(24);

    public async Task<ConsultasIaTareaDto> ConfirmarTareaAsync(int idMensaje, int indice, CancellationToken ct = default, Action<int, int>? alAvanzar = null)
    {
        await ControlarModuloAsync(ct);
        var permisos = await config.GetPermisosAsync(ct);
        if (!permisos.PuedeUsar || !permisos.HaceTareas)
            throw new InvalidOperationException("Tu usuario no tiene permiso para que el Asistente IA haga tareas. Pedíselo a quien administra el sistema (Asistente IA > Configuración).");
        var tareas = servicios.GetService<IConsultasIaTareasService>();

        ConsultasIaTareaDto tarea;
        List<ConsultasIaLlamadaDto> llamadas;
        await using (var cn = await AbrirAsync(ct))
        await using (var tx = (SqlTransaction)await cn.BeginTransactionAsync(ct))
        {
            var fila = await LeerMensajeConTareasAsync(cn, tx, idMensaje, ct);
            llamadas = fila.Llamadas;
            tarea = TareaEn(llamadas, indice);
            if (!tarea.EstaPendiente)
                throw new InvalidOperationException(tarea.Estado switch
                {
                    ConsultasIaTareaDto.Hecha => "Esta tarea ya se hizo.",
                    ConsultasIaTareaDto.EnCurso => "Esta tarea ya se está haciendo.",
                    ConsultasIaTareaDto.Deshecha => "Esta tarea se deshizo. Pedísela de nuevo al asistente.",
                    _ => "Esta tarea se descartó."
                });
            if (DateTime.Now - fila.FechaHora > VigenciaTarea)
                throw new InvalidOperationException("Esta tarea se preparó hace más de un día y los datos pudieron cambiar. Pedísela de nuevo al asistente.");
            tarea.Estado = ConsultasIaTareaDto.EnCurso;
            await GuardarTareasAsync(cn, tx, idMensaje, llamadas, ct);
            await tx.CommitAsync(ct);
        }

        try
        {
            tarea.Resultado = tarea.Tipo == ConsultasIaTareaDto.TipoAccion
                // Acción genérica (etapa 2): se vuelve a controlar la pantalla con los permisos de ahora y se rearma con los datos de ahora.
                ? await (servicios.GetService<AlfiAcciones>() ?? throw new InvalidOperationException("Las acciones del Asistente IA no están disponibles."))
                    .EjecutarAsync(tarea, await AccesosAsync(ct), ct)
                : await (tareas ?? throw new InvalidOperationException("Las tareas del Asistente IA no están disponibles.")).EjecutarAsync(tarea, ct, alAvanzar);
            tarea.Estado = ConsultasIaTareaDto.Hecha;
            tarea.FechaHecha = DateTime.Now;
            tarea.HechaPor = Usuario;
            await events.LogAuditAsync(Modulo, "ConfirmarTarea", "CONSULTAS_IA_MENSAJE", idMensaje.ToString(CultureInfo.InvariantCulture),
                $"Tarea del Asistente IA confirmada por el usuario: {tarea.Resumen}",
                new { tarea.Tipo, tarea.Resumen, tarea.Resultado, tarea.Accion, tarea.ArgumentosAccion, Precios = tarea.Precios is null ? null : new { tarea.Precios.Accion, tarea.Precios.Porcentaje, tarea.Precios.AplicarA, tarea.Precios.Utilidad, tarea.Precios.Redondeo, Cantidad = tarea.Precios.Codigos.Count },
                      Altas = tarea.Altas?.Select(a => a.Codigo) }, CancellationToken.None);
        }
        catch (Exception ex) when (ex is InvalidOperationException or AppUserFacingException)
        {
            // Nada quedó hecho (el lote es una sola transacción; el alta solo falla si no grabó ninguno): se puede reintentar.
            tarea.Estado = ConsultasIaTareaDto.Pendiente;
            tarea.Resultado = ex.Message;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var codigo = await events.LogErrorAsync(Modulo, "ConfirmarTarea", ex, "No se pudo hacer la tarea del Asistente IA.", new { idMensaje, indice, tarea.Tipo }, ct: CancellationToken.None);
            tarea.Estado = ConsultasIaTareaDto.Fallida;
            tarea.Resultado = $"No se pudo hacer la tarea (código {codigo}). Revisá en la pantalla correspondiente si quedó algo cambiado antes de volver a pedirla.";
        }

        await using (var cn = await AbrirAsync(CancellationToken.None))
            await GuardarTareasAsync(cn, null, idMensaje, llamadas, CancellationToken.None);
        return tarea;
    }

    /// <summary>Vuelve atrás una tarea hecha (2026-12-30), con el mismo bloqueo que al confirmar y los permisos de este momento.</summary>
    public async Task<ConsultasIaTareaDto> DeshacerTareaAsync(int idMensaje, int indice, CancellationToken ct = default)
    {
        await ControlarModuloAsync(ct);
        var permisos = await config.GetPermisosAsync(ct);
        if (!permisos.PuedeUsar || !permisos.HaceTareas)
            throw new InvalidOperationException("Tu usuario no tiene permiso para que el Asistente IA haga tareas. Pedíselo a quien administra el sistema (Asistente IA > Configuración).");
        ConsultasIaTareaDto tarea;
        List<ConsultasIaLlamadaDto> llamadas;
        await using (var cn = await AbrirAsync(ct))
        await using (var tx = (SqlTransaction)await cn.BeginTransactionAsync(ct))
        {
            var fila = await LeerMensajeConTareasAsync(cn, tx, idMensaje, ct);
            llamadas = fila.Llamadas;
            tarea = TareaEn(llamadas, indice);
            if (!tarea.SePuedeDeshacer)
                throw new InvalidOperationException(tarea.Estado switch
                {
                    ConsultasIaTareaDto.Deshecha => "Esta tarea ya se deshizo.",
                    ConsultasIaTareaDto.EnCurso => "Esta tarea se está haciendo o deshaciendo.",
                    ConsultasIaTareaDto.Hecha when tarea.Deshacer is not null => "Pasó más de un día: ya no se puede deshacer desde acá.",
                    _ => "Esta tarea no se puede deshacer."
                });
            tarea.Estado = ConsultasIaTareaDto.EnCurso;
            await GuardarTareasAsync(cn, tx, idMensaje, llamadas, ct);
            await tx.CommitAsync(ct);
        }

        var antes = tarea.Resultado;
        InvalidOperationException? motivo = null;
        try
        {
            tarea.Resultado = tarea.Tipo == ConsultasIaTareaDto.TipoAccion
                ? "Se deshizo. " + await (servicios.GetService<AlfiAcciones>() ?? throw new InvalidOperationException("Las acciones del Asistente IA no están disponibles."))
                    .DeshacerAsync(tarea, await AccesosAsync(ct), ct)
                : await (servicios.GetService<IConsultasIaTareasService>() ?? throw new InvalidOperationException("Las tareas del Asistente IA no están disponibles.")).DeshacerAsync(tarea, ct);
            tarea.Estado = ConsultasIaTareaDto.Deshecha;
            tarea.Deshacer = null;
            await events.LogAuditAsync(Modulo, "DeshacerTarea", "CONSULTAS_IA_MENSAJE", idMensaje.ToString(CultureInfo.InvariantCulture),
                $"Tarea del Asistente IA deshecha por el usuario: {tarea.Resumen}", new { tarea.Tipo, tarea.Resumen, tarea.Resultado, Usuario }, CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // Sigue hecha: se puede volver a intentar.
            tarea.Estado = ConsultasIaTareaDto.Hecha;
            tarea.Resultado = antes;
            motivo = ex switch
            {
                AppUserFacingException u => new InvalidOperationException(u.UserMessage),
                InvalidOperationException i => i,
                _ => new InvalidOperationException($"No se pudo deshacer (código {await events.LogErrorAsync(Modulo, "DeshacerTarea", ex, "No se pudo deshacer la tarea del Asistente IA.", new { idMensaje, indice, tarea.Tipo }, ct: CancellationToken.None)}).")
            };
        }
        await using (var cn = await AbrirAsync(CancellationToken.None))
            await GuardarTareasAsync(cn, null, idMensaje, llamadas, CancellationToken.None);
        return motivo is null ? tarea : throw motivo;
    }

    public async Task<ConsultasIaTareaDto> DescartarTareaAsync(int idMensaje, int indice, CancellationToken ct = default)
    {
        await using var cn = await AbrirAsync(ct);
        await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(ct);
        var fila = await LeerMensajeConTareasAsync(cn, tx, idMensaje, ct);
        var tarea = TareaEn(fila.Llamadas, indice);
        if (tarea.EstaPendiente)
        {
            tarea.Estado = ConsultasIaTareaDto.Descartada;
            await GuardarTareasAsync(cn, tx, idMensaje, fila.Llamadas, ct);
        }
        await tx.CommitAsync(ct);
        return tarea;
    }

    internal static ConsultasIaTareaDto TareaEn(IReadOnlyList<ConsultasIaLlamadaDto> llamadas, int indice) =>
        indice >= 0 && indice < llamadas.Count && llamadas[indice].Tarea is { } t && llamadas[indice].Error is null
            ? t
            : throw new InvalidOperationException("Esta respuesta no tiene esa tarea.");

    private sealed record MensajeConTareas(List<ConsultasIaLlamadaDto> Llamadas, DateTime FechaHora);

    private async Task<MensajeConTareas> LeerMensajeConTareasAsync(SqlConnection cn, SqlTransaction tx, int idMensaje, CancellationToken ct)
    {
        var fila = await cn.QuerySingleOrDefaultAsync<(string? HerramientasJson, DateTime FechaHora)>(new CommandDefinition("""
            SELECT m.HerramientasJson, m.FechaHora FROM dbo.CONSULTAS_IA_MENSAJE m WITH (UPDLOCK, ROWLOCK)
            JOIN dbo.CONSULTAS_IA_CONVERSACION c ON c.IdConversacion = m.IdConversacion
            WHERE m.IdMensaje = @Id AND c.Usuario = @Usuario AND c.Baja = 0;
            """, new { Id = idMensaje, Usuario }, tx, cancellationToken: ct));
        if (fila.HerramientasJson is null) throw new InvalidOperationException("Esta respuesta no tiene tareas.");
        return new MensajeConTareas(Leer(fila.HerramientasJson), fila.FechaHora);
    }

    private static Task GuardarTareasAsync(SqlConnection cn, SqlTransaction? tx, int idMensaje, List<ConsultasIaLlamadaDto> llamadas, CancellationToken ct) =>
        cn.ExecuteAsync(new CommandDefinition("UPDATE dbo.CONSULTAS_IA_MENSAJE SET HerramientasJson = @Json WHERE IdMensaje = @Id;",
            new { Json = JsonSerializer.Serialize(llamadas, Json), Id = idMensaje }, tx, cancellationToken: ct));
}
