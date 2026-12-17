using AlfaCore.ConciliacionBancaria.Infrastructure;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

/// <summary>Resultado de evaluar un movimiento: con recibo si era seguro, o con el motivo por el que queda para revisión.</summary>
public sealed record CobranzaAutomatica(long MovimientoId, string Cliente, string Factura, decimal Importe,
    CobranzaResultado? Recibo, string? Motivo);

public sealed partial class CobranzasService
{
    /// <summary>Ingresos pendientes que la propuesta marca como coincidencia exacta, desde la fecha indicada.</summary>
    public static async Task<IReadOnlyList<long>> CandidatosAutomaticosAsync(SqlConnection cn, SqlTransaction? tx, DateTime desde,
        CancellationToken ct = default)
        => (await cn.QueryAsync<long>(Cmd("""
            SELECT m.MovimientoId
            FROM dbo.BK_ExtractoMovimiento m
            WHERE m.Importe>0 AND m.FechaMovimiento>=@desde AND ISNULL(m.EstadoRevision,'') IN ('','Pendiente')
              AND (SELECT TOP 1 TipoMovimiento FROM dbo.BK_MovimientoClasificado c WHERE c.MovimientoId=m.MovimientoId ORDER BY ClasificacionId DESC)='Cobranza'
              AND (SELECT TOP 1 TipoMatch FROM dbo.BK_MovimientoMatch p WHERE p.MovimientoId=m.MovimientoId ORDER BY MatchId DESC)='Exacto'
            ORDER BY m.FechaMovimiento,m.MovimientoId;
            """, new { desde }, tx, ct))).AsList();

    /// <summary>
    /// Registra el recibo de un candidato solo si no hay lugar a dudas: cliente identificado por CUIT, una única factura
    /// pendiente con exactamente ese saldo, emitida antes del pago, sin cobro parecido ya registrado y un solo talonario.
    /// Usa la misma grabación que la pantalla. No confirma la transacción: la decide quien llama.
    /// </summary>
    public static async Task<CobranzaAutomatica> CobrarSiEsSeguraAsync(SqlConnection cn, SqlTransaction tx, long movimientoId,
        string usuario, CancellationToken ct = default)
    {
        var user = await UsuarioBandeja(cn, tx, usuario, ct);
        var mov = await LeerMovimiento(cn, movimientoId, tx, ct);
        CobranzaAutomatica Revisar(string motivo, string factura = "") => new(movimientoId, mov.Cliente, factura, mov.Importe, null, motivo);

        var porCuit = await cn.ExecuteScalarAsync<bool>(Cmd("""
            SELECT CONVERT(bit,CASE WHEN EvidenciaJson LIKE '%"clientResolution":"CUIT_MATCH"%'
                OR EvidenciaJson LIKE '%"clientResolution":"DB_CUIT_MATCH"%' THEN 1 ELSE 0 END)
            FROM (SELECT TOP 1 EvidenciaJson FROM dbo.BK_MovimientoMatch WHERE MovimientoId=@movimientoId ORDER BY MatchId DESC) p;
            """, new { movimientoId }, tx, ct));
        if (!porCuit) return Revisar("el cliente no se identificó por CUIT");

        var exactas = (await Documentos(cn, mov.Cliente, tx, ct))
            .Where(d => d.Moneda == "1" && d.Saldo == mov.Importe && (user.Admin || d.Unidad == user.Unidad)).ToList();
        if (exactas.Count == 0) return Revisar("no hay una factura con exactamente ese saldo");
        if (exactas.Count > 1) return Revisar($"hay {exactas.Count} facturas con ese mismo importe");
        var factura = exactas[0];
        var nombre = $"{factura.Tc} {factura.Comprobante}";
        if (factura.Fecha.Date > mov.Fecha.Date) return Revisar("la factura es posterior al pago", nombre);
        if (await new ConciliacionRepository(cn, tx).HasRecentlyRegisteredPaymentAsync(mov.Cliente, mov.Importe, mov.Fecha, ct))
            return Revisar("el cliente ya tiene un cobro por ese importe en fechas cercanas", nombre);
        var talonarios = await Talonarios(cn, factura.Unidad, tx, ct);
        if (talonarios.Count != 1) return Revisar("no hay un único talonario CB para la unidad", nombre);

        var solicitud = new CobranzaSolicitud(Guid.NewGuid(), factura.Id, mov.Fecha.Date, talonarios[0].Talonario,
            [new CobranzaPago(mov.Cuenta, mov.Importe)], movimientoId);
        var recibo = await GrabarAsync(cn, tx, solicitud, user, ct);
        return new(movimientoId, factura.Nombre, nombre, mov.Importe, recibo, null);
    }
}
