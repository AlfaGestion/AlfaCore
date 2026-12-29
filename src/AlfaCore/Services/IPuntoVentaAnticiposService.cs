using AlfaCore.Models;

namespace AlfaCore.Services;

public interface IPuntoVentaAnticiposService
{
    Task<PuntoVentaNpPaginaDto> BuscarNotasPedidoAsync(PuntoVentaNpListadoFiltro filtro, CancellationToken ct = default);
    Task<int> ContarPendientesAsync(string tipoComprobante, string sucursal, DateTime? fecha = null, CancellationToken ct = default);
    Task<PuntoVentaNpAnticiposDto?> GetNotaPedidoAsync(string idComprobante, string? cuenta = null, CancellationToken ct = default, string tipoComprobante = "NP");
    Task<PuntoVentaNpAnticiposDto?> GetNotaPedidoParaEditarAsync(string idComprobante, string? cuenta = null, CancellationToken ct = default);
    Task<PuntoVentaNpAnticiposDto?> GetNotaPedidoParaFacturarAsync(string idComprobante, string? cuenta = null, CancellationToken ct = default, string tipoComprobante = "NP");
    Task MarcarEntregadaAsync(int id, string usuario, CancellationToken ct = default);
}
