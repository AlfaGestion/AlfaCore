using AlfaCore.Models;

namespace AlfaCore.Services;

public interface ICuentasComercialesService
{
    Task<PagedResult<CuentaComercialGridItemDto>> SearchAsync(CuentaComercialTipo tipo, CuentaComercialFilters filters, CancellationToken ct = default);
    Task<CuentaComercialDetailDto?> GetByIdAsync(CuentaComercialTipo tipo, string codigo, CancellationToken ct = default);
    Task<string> GetSuggestedCodigoAsync(CuentaComercialTipo tipo, CancellationToken ct = default);
    Task<CuentaComercialLookupDataDto> GetLookupDataAsync(CuentaComercialTipo tipo, CancellationToken ct = default);
    Task<string> SaveAsync(CuentaComercialTipo tipo, CuentaComercialSaveRequest request, CancellationToken ct = default);
    Task<string> CrearProveedorEnSesionAsync(CuentaComercialSaveRequest request, Guid sesionEsperada, CancellationToken ct = default)
        => throw new NotSupportedException("El alta rápida de proveedores no está disponible.");
    Task DeactivateAsync(CuentaComercialTipo tipo, string codigo, CancellationToken ct = default);

    // Clave del Portal Cliente (MA_CUENTASADIC.CLAVE) — acción específica y separada del guardado
    // general de la ficha: nunca se lee ni se muestra la clave existente, y esta operación es la
    // única que la modifica. Solo aplica a Clientes (Proveedores no tienen Portal Cliente).
    Task SetClavePortalClienteAsync(string codigoCliente, string nuevaClave, string usuarioEjecuta, CancellationToken ct = default);
    Task<IReadOnlyList<CuentaComercialContactoDto>> GetContactosAsync(CuentaComercialTipo tipo, string cuentaCodigo, CancellationToken ct = default);
    Task<IReadOnlyList<CuentaComercialContactoCandidateDto>> SearchContactosParaVincularAsync(CuentaComercialTipo tipo, string cuentaCodigo, string texto, CancellationToken ct = default);
    Task<int> CreateContactoAsync(CuentaComercialTipo tipo, CuentaComercialContactoCreateRequest request, CancellationToken ct = default);
    Task LinkContactoAsync(CuentaComercialTipo tipo, CuentaComercialContactoLinkRequest request, CancellationToken ct = default);
    Task UnlinkContactoAsync(CuentaComercialTipo tipo, CuentaComercialContactoUnlinkRequest request, CancellationToken ct = default);
    Task UpdateContactoQuickAsync(CuentaComercialTipo tipo, CuentaComercialContactoQuickUpdateRequest request, CancellationToken ct = default);
    Task<CuentaComercialViewSettingsDto> GetViewSettingsAsync(CuentaComercialTipo tipo, string userName, CancellationToken ct = default);
    Task SaveViewSettingsAsync(CuentaComercialTipo tipo, string userName, CuentaComercialViewSettingsDto settings, CancellationToken ct = default);

    // Vistas fijas de facturación automática (solo clientes), ver CuentaComercialVistaFijaKeys.
    Task<IReadOnlyList<FacturacionAutomaticaVistaFilaDto>> GetFacturacionAutomaticaVistaAsync(string vista, string texto, CancellationToken ct = default);

    // Sucursales de clientes (MA_CUENTASSUC), con UsaSucursalCliente = SI. Sucursal 0 = el cliente.
    Task<IReadOnlyList<CuentaComercialSucursalDto>> GetSucursalesAsync(string codigo, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<CuentaComercialSucursalDto>>([]);
    Task<CuentaComercialSucursalDetalleDto?> GetSucursalAsync(string codigo, int sucursal, CancellationToken ct = default)
        => throw new NotSupportedException();
    /// <summary>Alta o modificación de la sucursal y de su facturación automática; dadaDeBaja la desactiva (no se factura).</summary>
    Task SaveSucursalAsync(string codigo, int sucursal, CuentaComercialSaveRequest request, bool dadaDeBaja, CancellationToken ct = default)
        => throw new NotSupportedException();

    /// <summary>UsaSucursalCliente (sucursales de clientes, como Alfa Gestión) y FACTAUTO-MESES-SIN-AUMENTO.</summary>
    Task<FacturacionAutomaticaOpcionesDto> GetFacturacionAutomaticaOpcionesAsync(CancellationToken ct = default)
        => Task.FromResult(new FacturacionAutomaticaOpcionesDto());

    /// <summary>Detalles de facturación automática que tienen los clientes indicados.</summary>
    Task<IReadOnlyList<FacturacionAutomaticaConceptoUsoDto>> GetConceptosFacturacionAutomaticaAsync(IReadOnlyList<string> codigos, CancellationToken ct = default)
        => throw new NotSupportedException();

    /// <summary>Agrega un concepto a la facturación automática de los clientes indicados (como el lote del VB6).</summary>
    Task<FacturacionAutomaticaLoteResultadoDto> AgregarConceptoFacturacionAutomaticaAsync(IReadOnlyList<string> codigos, string detalle,
        decimal importe, bool esPorcentaje, int cuota, int cuotas, CancellationToken ct = default)
        => throw new NotSupportedException();

    /// <summary>Quita de los clientes indicados los renglones con ese detalle (opcionalmente solo los de cuotas cumplidas).</summary>
    Task<FacturacionAutomaticaLoteResultadoDto> QuitarConceptoFacturacionAutomaticaAsync(IReadOnlyList<string> codigos, string detalle,
        bool soloCumplidos, CancellationToken ct = default)
        => throw new NotSupportedException();

    /// <summary>Aumenta, reduce o redondea los importes de facturación automática. Con aplicar=false solo calcula cómo quedaría.</summary>
    Task<FacturacionAutomaticaAumentoResultadoDto> AumentarFacturacionAutomaticaAsync(FacturacionAutomaticaAumentoPedido pedido, bool aplicar,
        CancellationToken ct = default)
        => throw new NotSupportedException();

    /// <summary>Zonas ya cargadas en los clientes (la zona es texto libre, como en V_MA_Clientes.frm).</summary>
    Task<IReadOnlyList<string>> GetZonasClientesAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<string>>([]);

    /// <summary>Accion por lote sobre los clientes seleccionados: asignar vendedor, zona, lista de precios o condicion de pago.</summary>
    Task<CuentaComercialLoteResultadoDto> AplicarLoteClientesAsync(CuentaComercialLoteRequest request, CancellationToken ct = default)
        => throw new NotSupportedException();
}
