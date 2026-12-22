using AlfaCore.Services.MercadoPagoPoint;
using AlfaCore.Services.MercadoPagoPoint.Models;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public sealed class MercadoPagoPointPosService(
    IMercadoPagoPointConfigService configService,
    IOrdersService ordersService,
    ISessionService sessionService,
    IConfiguration configuration,
    IAppEventService appEvents,
    ILogger<PaymentFlowController> flowLogger) : IMercadoPagoPointPosService
{
    private const string ModuleName = "MercadoPagoPoint";
    private const string DescripcionOrden = "Venta Punto de Venta AlfaCore";

    private PaymentFlowController? _controladorActivo;

    private string ConnectionString => sessionService.GetConnectionString().Length > 0
        ? sessionService.GetConnectionString()
        : configuration.GetConnectionString("AlfaGestion")
          ?? throw new InvalidOperationException("No se configuró la cadena de conexión 'ConnectionStrings:AlfaGestion'.");

    public async Task<PaymentResult> CobrarAsync(decimal importe, string externalReference, Action<string> onStatusChanged, CancellationToken ct = default, int idPuntoVenta = 0, string? terminalId = null, AlfaCore.Models.PuntoVentaPaymentMethodDto? medio = null)
    {
        MercadoPagoPointOptions options;
        try
        {
            options = await configService.ResolveOptionsForPuntoVentaAsync(idPuntoVenta, ct)
                ?? throw new InvalidOperationException("Mercado Pago Point no está configurado para esta base (falta el Access Token).");

            if (!string.IsNullOrWhiteSpace(terminalId))
                options.TerminalId = terminalId.Trim();

            if (string.IsNullOrWhiteSpace(options.TerminalId))
                throw new InvalidOperationException("Esta caja no tiene un lector Point asignado. Asignale uno en Ventas → Configuración → Mercado Pago Point → Terminales Point. No se envió la orden.");

            options.Validate();
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            await appEvents.LogErrorAsync(ModuleName, "PrepararCobro", ex, "No se pudo preparar el cobro Point.",
                new { externalReference, idPuntoVenta, importe, Codigo = medio?.Codigo, CodigoOpcional = medio?.CodigoOpcional }, ct: ct);
            throw;
        }

        var tipoMedio = options.Medios?.Resolver(medio?.Codigo, medio?.CodigoOpcional);
        var controller = new PaymentFlowController(options, ordersService, flowLogger, importe, externalReference, DescripcionOrden, tipoMedio);
        _controladorActivo = controller;

        var interaction = new BlazorPaymentFlowInteraction(this, onStatusChanged, ct);

        try
        {
            PaymentResult result;
            try
            {
                result = await controller.RunAsync(interaction, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                await appEvents.LogErrorAsync(ModuleName, "ConsultarCobro", ex, "No se pudo confirmar el estado del cobro Point.",
                    new { externalReference, interaction.IdOrderMp, importe, tipoMedio }, ct: ct);
                throw;
            }
            if (result.ResultCode == ResultadoPago.Error && result.Status != "canceled")
            {
                await appEvents.LogErrorAsync(ModuleName, result.Error is null ? "ResultadoCobro" : "CrearOrden",
                    result.Error ?? new MercadoPagoException(result.Message), "Mercado Pago Point no confirmó el cobro.",
                    new { externalReference, result.OrderId, importe, tipoMedio, result.Status, result.StatusDetail,
                        HttpStatus = (result.Error as MercadoPagoException)?.StatusCode }, ct: ct);
            }
            await PersistirResultadoFinalAsync(interaction.IdOrderMp, externalReference, importe, result, ct);

            await appEvents.LogAuditAsync(ModuleName, "Cobrar", "MP_POINT_ORDENES", interaction.IdOrderMp ?? externalReference,
                result.Approved ? "Cobro aprobado por Mercado Pago Point." : $"Cobro no aprobado ({result.Status}).",
                new { ExternalReference = externalReference, Importe = importe, result.Status, result.PaymentId }, ct);

            return result;
        }
        finally
        {
            _controladorActivo = null;
        }
    }

    public void SolicitarCancelacion() => _controladorActivo?.RequestCancel();

    public async Task ActualizarDesdeWebhookAsync(string idOrderMp, CancellationToken ct = default)
    {
        var options = await configService.ResolveOptionsAsync(ct);
        if (options is null)
            return;

        // Nunca se confía en el body del webhook -- siempre se vuelve a pedir el estado real a la
        // API antes de actualizar nada (mismo criterio que alfampoint/webhooks.py).
        var order = await ordersService.GetOrderAsync(options, idOrderMp, ct);
        var result = new PaymentResult
        {
            OrderId = order.Id,
            Status = order.Status,
            Approved = ordersService.IsApprovedStatus(order.Status),
            PaymentId = order.PaymentId,
            PaymentMethodType = order.PaymentMethodType,
            CardType = order.CardType,
            PaymentMethodId = order.PaymentMethodId,
            Installments = order.Installments,
            ApprovedAmount = order.ApprovedAmount,
            StatusDetail = order.StatusDetail,
            RawResponse = order.Raw?.ToJsonString() ?? string.Empty
        };

        await PersistirResultadoFinalAsync(order.Id, order.ExternalReference, (decimal)order.ApprovedAmount, result, ct);
    }

    public async Task VincularComprobanteAsync(string externalReference, int idComprobante, CancellationToken ct = default)
    {
        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct);
        await using var cmd = new SqlCommand("""
            UPDATE dbo.MP_POINT_ORDENES SET IdComprobante = @IdComprobante, FechaActualizacionUtc = GETUTCDATE()
            WHERE ExternalReference = @ExternalReference;
            """, cn);
        cmd.Parameters.AddWithValue("@IdComprobante", idComprobante);
        cmd.Parameters.AddWithValue("@ExternalReference", externalReference);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private async Task PersistirOrdenCreadaAsync(string idOrderMp, string externalReference, decimal importe, string estado, CancellationToken ct)
    {
        try
        {
            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(ct);
            await using var cmd = new SqlCommand("""
                IF NOT EXISTS (SELECT 1 FROM dbo.MP_POINT_ORDENES WHERE IdOrderMp = @IdOrderMp)
                    INSERT INTO dbo.MP_POINT_ORDENES (IdOrderMp, ExternalReference, Estado, Importe)
                    VALUES (@IdOrderMp, @ExternalReference, @Estado, @Importe);
                """, cn);
            cmd.Parameters.AddWithValue("@IdOrderMp", idOrderMp);
            cmd.Parameters.AddWithValue("@ExternalReference", externalReference);
            cmd.Parameters.AddWithValue("@Estado", estado);
            cmd.Parameters.AddWithValue("@Importe", importe);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        catch (Exception ex)
        {
            await appEvents.LogErrorAsync(ModuleName, "PersistirOrdenCreada", ex, "No se pudo registrar la orden de Mercado Pago Point.", new { IdOrderMp = idOrderMp, ExternalReference = externalReference }, ct: ct);
        }
    }

    private async Task PersistirResultadoFinalAsync(string? idOrderMp, string externalReference, decimal importe, PaymentResult result, CancellationToken ct)
    {
        try
        {
            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(ct);
            await using var cmd = new SqlCommand("""
                IF EXISTS (SELECT 1 FROM dbo.MP_POINT_ORDENES WHERE ExternalReference = @ExternalReference)
                    UPDATE dbo.MP_POINT_ORDENES
                    SET Estado = @Estado, PaymentId = @PaymentId, MedioPago = @MedioPago, MedioPagoId = @MedioPagoId,
                        TipoTarjeta = @TipoTarjeta, Cuotas = @Cuotas, ImporteAprobado = @ImporteAprobado,
                        StatusDetail = @StatusDetail, RawUltimaRespuesta = @RawUltimaRespuesta,
                        FechaActualizacionUtc = GETUTCDATE()
                    WHERE ExternalReference = @ExternalReference;
                ELSE
                    INSERT INTO dbo.MP_POINT_ORDENES
                        (IdOrderMp, ExternalReference, Estado, Importe, PaymentId, MedioPago, MedioPagoId,
                         TipoTarjeta, Cuotas, ImporteAprobado, StatusDetail, RawUltimaRespuesta)
                    VALUES
                        (@IdOrderMp, @ExternalReference, @Estado, @Importe, @PaymentId, @MedioPago, @MedioPagoId,
                         @TipoTarjeta, @Cuotas, @ImporteAprobado, @StatusDetail, @RawUltimaRespuesta);
                """, cn);
            cmd.Parameters.AddWithValue("@IdOrderMp", (object?)idOrderMp ?? externalReference);
            cmd.Parameters.AddWithValue("@ExternalReference", externalReference);
            cmd.Parameters.AddWithValue("@Estado", result.Status ?? result.ResultCode.ToString());
            cmd.Parameters.AddWithValue("@Importe", importe);
            cmd.Parameters.AddWithValue("@PaymentId", (object?)result.PaymentId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@MedioPago", (object?)result.PaymentMethodType ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@MedioPagoId", (object?)result.PaymentMethodId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@TipoTarjeta", (object?)result.CardType ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@Cuotas", result.Installments);
            cmd.Parameters.AddWithValue("@ImporteAprobado", result.ApprovedAmount);
            cmd.Parameters.AddWithValue("@StatusDetail", (object?)result.StatusDetail ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@RawUltimaRespuesta", (object?)result.RawResponse ?? DBNull.Value);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        catch (Exception ex)
        {
            await appEvents.LogErrorAsync(ModuleName, "PersistirResultadoFinal", ex, "No se pudo actualizar el resultado del cobro con Mercado Pago Point.", new { ExternalReference = externalReference }, ct: ct);
        }
    }

    /// <summary>Adapta el state machine de polling (pensado originalmente para diálogos WinForms
    /// bloqueantes) a un consumidor headless: nunca da un cobro por perdido solo, sigue esperando ante
    /// timeout salvo que el cajero ya haya pedido cancelar explícitamente (nunca reintenta un cobro
    /// rechazado sin que el cajero lo pida de nuevo -- evita re-cobrar sin que el cajero lo decida).</summary>
    private sealed class BlazorPaymentFlowInteraction(MercadoPagoPointPosService owner, Action<string> onStatusChanged, CancellationToken ct)
        : IPaymentFlowInteraction
    {
        public string? IdOrderMp { get; private set; }

        public void OnOrderCreated(Order order, decimal amount)
        {
            IdOrderMp = order.Id;
            onStatusChanged("Esperando pago en la terminal...");
            _ = owner.PersistirOrdenCreadaAsync(order.Id, order.ExternalReference, amount, order.Status, ct);
        }

        public void OnStatusChanged(string status) => onStatusChanged(status);

        public Task ShowApprovedAsync()
        {
            onStatusChanged("Pago aprobado.");
            return Task.CompletedTask;
        }

        public Task<FailureDecision> PromptFailureAsync(string message)
        {
            onStatusChanged(message);
            return Task.FromResult(FailureDecision.Cancel);
        }

        public Task<TimeoutDecision> PromptTimeoutAsync(string message)
        {
            onStatusChanged(message);
            return Task.FromResult(TimeoutDecision.ContinueWaiting);
        }
    }
}
