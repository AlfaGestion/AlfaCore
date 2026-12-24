using AlfaCore.Models;

namespace AlfaCore.Services;

/// <summary>Cobrado hoy en una cuenta (efectivo, Mercado Pago, etc.).</summary>
public sealed record ResumenDiaMedio(string Nombre, decimal Importe);

/// <summary>Franja "Hoy" del Inicio. Un valor en null significa que ese dato no se pudo o no se puede mostrar.</summary>
public sealed record ResumenDia
{
    public DateTime Fecha { get; init; }
    public decimal? Vendido { get; init; }
    public int Comprobantes { get; init; }
    public decimal? VendidoSemanaAnterior { get; init; }
    public decimal? Cobrado { get; init; }
    public IReadOnlyList<ResumenDiaMedio> Medios { get; init; } = [];
    public decimal? EfectivoEnCaja { get; init; }
    public int? ArticulosParaReponer { get; init; }
    public int ArticulosSinStock { get; init; }
}

public interface IResumenDiaService
{
    /// <summary>Resumen del día, o null si el usuario no tiene "Ver resumen del día".</summary>
    Task<ResumenDia?> ObtenerAsync(CancellationToken ct = default);
}

/// <summary>
/// No tiene consultas propias: usa las del Dashboard de ventas, el Cierre de caja y el Dashboard de stock para que
/// los números del Inicio coincidan con esas pantallas. El permiso se controla antes de consultar nada.
/// </summary>
public sealed class ResumenDiaService(
    IPermissionService permisos,
    IGestionDashboardService gestion,
    ICierreCajaService cierre,
    IAppEventService events,
    ICentralAdminService centralAdmin) : IResumenDiaService
{
    /// <summary>Raíces de menú de gestión (ventas, compras/caja): sin ninguna activa el resumen no tiene qué mostrar.</summary>
    private static readonly string[] ClavesGestion = ["D60", "D6000", "D75", "D50", "D80"];

    public async Task<ResumenDia?> ObtenerAsync(CancellationToken ct = default)
    {
        if (!await permisos.HasAccessAsync(PermisosWebCatalogo.ResumenDelDia, ct))
            return null;

        // Un cliente que solo contrató otros módulos (ej. Conversaciones) no ve ventas/caja/stock en cero.
        var filtro = await centralAdmin.GetModuloMenuFiltroParaClienteActualAsync(ct);
        if (filtro is not null && !ClavesGestion.Any(k => filtro.MenuKeysActivos.Contains(k) || filtro.OpcionesIncluidasActivas.Contains(k)))
            return null;

        var hoy = DateTime.Today;
        var resumen = new ResumenDia { Fecha = hoy };

        // Cada tarjeta por separado: si una falla, las demás se muestran igual.
        await IntentarAsync("Ventas", async () =>
        {
            var actual = await gestion.GetVentasComparativoPeriodoAsync(new VentasDashboardFilters { FechaDesde = hoy, FechaHasta = hoy }, ct);
            var semana = await gestion.GetVentasComparativoPeriodoAsync(new VentasDashboardFilters { FechaDesde = hoy.AddDays(-7), FechaHasta = hoy.AddDays(-7) }, ct);
            resumen = resumen with
            {
                Vendido = actual.Actual.TotalFacturado,
                Comprobantes = actual.Actual.Comprobantes,
                VendidoSemanaAnterior = semana.Actual.TotalFacturado
            };
        }, ct);

        // El Cierre de caja tiene su propio permiso: sin él no se muestran cobranzas ni efectivo.
        if (await permisos.HasAccessAsync(CierreCajaSecciones.MenuKey, ct))
        {
            var filtros = new CierreCajaFiltros { Fecha = hoy, SaldoInicial = true };
            await IntentarAsync("Cobranzas", async () =>
            {
                var medios = MediosCobrados((await cierre.ConsultarAsync(filtros, "consolidado", 1, 200, ct)).Filas);
                resumen = resumen with { Cobrado = medios.Sum(m => m.Importe), Medios = medios };
            }, ct);
            await IntentarAsync("Efectivo", async () =>
            {
                var filas = (await cierre.ConsultarAsync(filtros, "efectivo", 1, 50, ct)).Filas;
                resumen = resumen with { EfectivoEnCaja = EfectivoEnCaja(filas) };
            }, ct);
        }

        await IntentarAsync("Stock", async () =>
        {
            var stock = await gestion.GetStockAsync(new StockDashboardFilters(), ct);
            resumen = resumen with { ArticulosParaReponer = stock.BajoPuntoPedido, ArticulosSinStock = stock.SinStock };
        }, ct);

        return resumen;
    }

    /// <summary>Cobranzas del consolidado de caja agrupadas por cuenta, de mayor a menor.</summary>
    internal static IReadOnlyList<ResumenDiaMedio> MediosCobrados(IEnumerable<IReadOnlyDictionary<string, object?>> filas)
        => filas
            .GroupBy(f => Texto(f, "descripcion"), StringComparer.OrdinalIgnoreCase)
            .Select(g => new ResumenDiaMedio(g.Key, g.Sum(f => Numero(f, "cobranzas"))))
            .Where(m => m.Importe != 0)
            .OrderByDescending(m => m.Importe)
            .ToArray();

    /// <summary>
    /// Sección "Detalle efectivo" del cierre, en su orden fijo: fondo inicial, efectivo cobrado, ingresos,
    /// egresos (sin transferencias) y transferencias.
    /// </summary>
    internal static decimal? EfectivoEnCaja(IReadOnlyList<IReadOnlyDictionary<string, object?>> filas)
        => filas.Count < 5
            ? null
            : Numero(filas[0], "importe") + Numero(filas[1], "importe") + Numero(filas[2], "importe")
              - Numero(filas[3], "importe") - Numero(filas[4], "importe");

    private static decimal Numero(IReadOnlyDictionary<string, object?> fila, string campo)
        => fila.TryGetValue(campo, out var valor) && valor is not null and not DBNull ? Convert.ToDecimal(valor) : 0m;

    private static string Texto(IReadOnlyDictionary<string, object?> fila, string campo)
        => fila.TryGetValue(campo, out var valor) ? Convert.ToString(valor)?.Trim() ?? string.Empty : string.Empty;

    private async Task IntentarAsync(string tarjeta, Func<Task> consulta, CancellationToken ct)
    {
        try
        {
            await consulta();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            await events.LogErrorAsync("Inicio", $"ResumenDelDia{tarjeta}", ex,
                "No se pudo calcular un dato del resumen del día.", severity: AppEventSeverity.Warning, ct: ct);
        }
    }
}
