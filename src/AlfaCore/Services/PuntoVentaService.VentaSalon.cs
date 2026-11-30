using System.Security.Cryptography;
using System.Text.Json;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public sealed partial class PuntoVentaService
{
    private async Task<VentaSalonGrabada?> GrabarComprobanteSalonAsync(
        SqlConnection cn, PuntoVentaSaleRequestDto request, IReadOnlyList<PuntoVentaCartItemDto> items,
        Func<SqlTransaction, Task<ComprobanteCreadoRow>> crearCabecera, CancellationToken ct)
    {
        var tieneOpciones = items.Any(i => i.Adicionales.Count > 0 || i.IdLineaPedidoSalon is > 0);
        if (request.IdPedidoSalon is not > 0)
        {
            if (tieneOpciones)
                throw new InvalidOperationException("Volvé a abrir el cobro desde la mesa para conservar los adicionales.");
            return null;
        }

        if (!await PuntoVentaAdicionalesService.HayTablaDetalleAsync(cn, null, ct))
        {
            if (tieneOpciones)
                throw new InvalidOperationException("Falta la actualización de adicionales para poder cobrar esta mesa.");
            return null;
        }

        var idPedido = request.IdPedidoSalon.Value;
        await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(ct);
        var estado = await cn.ExecuteScalarAsync<string?>(new CommandDefinition("""
            SELECT ESTADO FROM dbo.POS_PEDIDO WITH (UPDLOCK, HOLDLOCK) WHERE ID = @Id AND MODALIDAD = 'SALON';
            """, new { Id = idPedido }, tx, cancellationToken: ct));
        if (estado is null)
            throw new InvalidOperationException("No se encontró la mesa indicada para el cobro.");

        var previo = await cn.QuerySingleOrDefaultAsync<OperacionSalonAnterior>(new CommandDefinition("""
            SELECT o.ETAPA AS Etapa, LTRIM(RTRIM(c.TC)) AS Tc, LTRIM(RTRIM(c.IDCOMPROBANTE)) AS Comprobante
            FROM dbo.POS_VENTA_OPERACION o
            LEFT JOIN dbo.V_MV_CPTE c ON c.ID = o.IDCPTE
            WHERE o.IDPEDIDO = @Pedido;
            """, new { Pedido = idPedido }, tx, cancellationToken: ct));
        if (previo is not null)
        {
            var referencia = string.Join(' ', new[] { previo.Tc, previo.Comprobante }.Where(s => !string.IsNullOrWhiteSpace(s)));
            throw new InvalidOperationException(previo.Etapa == "COMPLETA"
                ? $"La mesa ya se cobró. Consultá el comprobante {referencia}."
                : $"El comprobante {referencia} de esta mesa ya se generó. Revisá el estado del cobro antes de volver a cobrar.");
        }

        if (!PuntoVentaSalonMesaEstadoKeys.Abiertos.Contains(estado.Trim()))
            throw new InvalidOperationException("La mesa ya fue cobrada o liberada. Actualizá el salón.");

        var renglones = (await cn.QueryAsync<PuntoVentaPedidoItemDto>(new CommandDefinition("""
            SELECT d.ID, LTRIM(RTRIM(d.IDARTICULO)) AS IdArticulo,
                CAST(d.CANTIDAD AS decimal(18,4)) AS Cantidad, d.PRECIO AS Precio, d.TASAIVA AS TasaIva, d.EXENTO AS Exento
            FROM dbo.POS_PEDIDO_DET d
            WHERE d.IDPEDIDO = @Pedido AND ISNULL(d.ESTADO, '') <> 'ANULADO'
              AND EXISTS (SELECT 1 FROM dbo.POS_PEDIDO_DET_OPC o WHERE o.IDLINEA = d.ID);
            """, new { Pedido = idPedido }, tx, cancellationToken: ct))).ToDictionary(i => i.Id);
        if (!tieneOpciones && renglones.Count == 0)
        {
            await tx.CommitAsync(ct);
            return null;
        }

        var adicionales = await PuntoVentaAdicionalesService.CargarAplicadosAsync(cn, tx, renglones.Keys, ct);
        var procesadas = new HashSet<int>();
        foreach (var item in items.Where(i => i.IdLineaPedidoSalon is > 0 || i.Adicionales.Count > 0))
        {
            if (item.IdLineaPedidoSalon is not > 0
                || !procesadas.Add(item.IdLineaPedidoSalon.Value)
                || !renglones.TryGetValue(item.IdLineaPedidoSalon.Value, out var guardada)
                || !string.Equals(item.IdArticulo.Trim(), guardada.IdArticulo.Trim(), StringComparison.OrdinalIgnoreCase)
                || item.Cantidad != guardada.Cantidad || item.PrecioUnitario != guardada.Precio
                || item.TasaIva != guardada.TasaIva || item.Exento != guardada.Exento
                || PuntoVentaAdicionalesService.ClaveCombinacion(item.Adicionales)
                    != PuntoVentaAdicionalesService.ClaveCombinacion(adicionales[guardada.Id].ToArray()))
                throw new InvalidOperationException("Cambió una línea con adicionales. Volvé al salón y abrí de nuevo el cobro de la mesa.");
        }
        if (procesadas.Count != renglones.Count)
            throw new InvalidOperationException("Faltan artículos con adicionales de la mesa. Volvé a abrir el cobro desde el salón.");

        var comprobante = await crearCabecera(tx);
        if (request.ClienteEventual is not null)
            await ApplyEventualCustomerDataAsync(cn, comprobante.IdComprobanteTexto, comprobante.Tc, request.ClienteEventual, ct, tx);

        var idOperacion = Guid.NewGuid();
        var hash = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            comprobante.Tc, comprobante.Sucursal,
            items = items.Select(i => new { i.IdArticulo, i.Cantidad, i.PrecioUnitario, i.TasaIva, i.Exento, i.IdLineaPedidoSalon }),
            request.Pagos
        }));
        await cn.ExecuteAsync(new CommandDefinition("""
            INSERT dbo.POS_VENTA_OPERACION (IDOPERACION, IDPEDIDO, HASH_SOLICITUD, IDCPTE, ETAPA)
            VALUES (@Operacion, @Pedido, @Hash, @Comprobante, N'FINALIZANDO');
            """, new { Operacion = idOperacion, Pedido = idPedido, Hash = hash, Comprobante = comprobante.IdComprobante },
            tx, cancellationToken: ct));

        for (var indice = 0; indice < items.Count; indice++)
        {
            var item = items[indice];
            var idLinea = await AddReceiptItemAsync(cn, comprobante.IdComprobante, item, ct, tx);
            await GrabarTrazaLineaSalonAsync(cn, tx, comprobante, idOperacion, indice + 1, idLinea, item,
                adicionales[item.IdLineaPedidoSalon.GetValueOrDefault()].ToArray(), ct);
        }

        await tx.CommitAsync(ct);
        return new VentaSalonGrabada(idOperacion, idPedido, comprobante);
    }

    private static async Task GrabarTrazaLineaSalonAsync(SqlConnection cn, SqlTransaction tx,
        ComprobanteCreadoRow comprobante, Guid idOperacion, int posicion, int idLinea, PuntoVentaCartItemDto item,
        IReadOnlyList<PuntoVentaAdicionalAplicado> adicionales, CancellationToken ct)
    {
        var observaciones = item.Observaciones.Trim();
        var linea = await cn.QuerySingleOrDefaultAsync<int?>(new CommandDefinition("""
            INSERT dbo.POS_CPTE_LINEA (IDLINEA_CPTE, IDOPERACION, POSICION, IDCPTE, TC, IDCOMPROBANTE,
                IDCOMPLEMENTO, IDARTICULO, SECUENCIA, IDLINEA_PEDIDO, OBSERVACIONES)
            OUTPUT INSERTED.IDLINEA_CPTE
            SELECT d.ID, @Operacion, @Posicion, c.ID, LTRIM(RTRIM(d.TC)), d.IDCOMPROBANTE,
                d.IDCOMPLEMENTO, d.IDARTICULO, d.SECUENCIA, @IdLineaPedido, @Observaciones
            FROM dbo.V_MV_CPTEINSUMOS d
            JOIN dbo.V_MV_CPTE c ON c.TC = d.TC AND c.IDCOMPROBANTE = d.IDCOMPROBANTE AND c.IDCOMPLEMENTO = d.IDCOMPLEMENTO
            WHERE c.ID = @Comprobante AND d.ID = @IdLinea
              AND LTRIM(RTRIM(d.IDARTICULO)) = LTRIM(RTRIM(dbo.FN_FMT_LEERCODIGO(@Articulo, 25)));
            """, new
        {
            Operacion = idOperacion, Posicion = posicion, Comprobante = comprobante.IdComprobante, IdLinea = idLinea,
            IdLineaPedido = item.IdLineaPedidoSalon, Articulo = item.IdArticulo.Trim(),
            Observaciones = observaciones.Length <= 250 ? observaciones : observaciones[..250]
        }, tx, cancellationToken: ct));
        if (linea is null)
            throw new InvalidOperationException("No se pudo asociar el renglón de venta con su detalle. Revisá la actualización de adicionales.");
        if (adicionales.Count == 0)
            return;

        await cn.ExecuteAsync(new CommandDefinition("""
            INSERT dbo.POS_CPTE_LINEA_OPC (IDLINEA_CPTE, IDITEM, GRUPO, DESCRIPCION, ACCION, PRECIO_APLICADO,
                IDARTICULO_VINCULADO, CANTIDAD_VINCULADA, ORDEN)
            VALUES (@IdLinea, @IdItem, @Grupo, @Descripcion, @Accion, @PrecioAplicado,
                @IdArticuloVinculado, @CantidadVinculada, @Orden);
            """, adicionales.Select(a => new
        {
            IdLinea = idLinea, a.IdItem, a.Grupo, a.Descripcion, a.Accion, a.PrecioAplicado,
            a.IdArticuloVinculado, a.CantidadVinculada, a.Orden
        }), tx, cancellationToken: ct));
    }

    private async Task CompletarVentaSalonAsync(SqlConnection cn, VentaSalonGrabada venta, int idCobranza, CancellationToken ct)
    {
        await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(ct);
        var cerrada = await cn.ExecuteScalarAsync<int?>(new CommandDefinition("""
            UPDATE dbo.POS_PEDIDO
            SET TC = @Tc, IDCOMPROBANTE = @Comprobante, ESTADO = N'ENTREGADO',
                USUARIO = @Usuario, FECHAHORA_MODIFICACION = GETDATE()
            OUTPUT INSERTED.ID
            WHERE ID = @Pedido AND MODALIDAD = N'SALON' AND ESTADO IN (N'ABIERTA', N'CUENTA');
            """, new
        {
            Pedido = venta.IdPedido, Tc = venta.Comprobante.Tc.Trim(), Comprobante = venta.Comprobante.IdComprobanteTexto,
            Usuario = appUserSession.GetCurrentUserName(string.Empty)
        }, tx, cancellationToken: ct));
        if (cerrada is null)
            throw new InvalidOperationException("El comprobante se generó pero la mesa cambió de estado. Revisá el cobro antes de continuar.");

        await cn.ExecuteAsync(new CommandDefinition("""
            UPDATE dbo.POS_VENTA_OPERACION
            SET ETAPA = N'COMPLETA', IDCOBRANZA = NULLIF(@Cobranza, 0)
            WHERE IDOPERACION = @Operacion;
            """, new { Operacion = venta.Id, Cobranza = idCobranza }, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);
    }

    private sealed record VentaSalonGrabada(Guid Id, int IdPedido, ComprobanteCreadoRow Comprobante);

    private sealed class OperacionSalonAnterior
    {
        public string Etapa { get; init; } = string.Empty;
        public string? Tc { get; init; }
        public string? Comprobante { get; init; }
    }
}
