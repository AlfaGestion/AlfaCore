using AlfaCore.Services;

namespace AlfaCore.Models;

public enum OpEstado { Planificada = 0, EnProduccion = 1, Confirmada = 2, Anulada = 3 }

public sealed class OpLinea
{
    public string Articulo { get; set; } = "";
    public string Descripcion { get; set; } = "";
    public string Unidad { get; set; } = "";
    public decimal CantidadPlan { get; set; }
    /// <summary>Lo realmente producido; null mientras no se confirma (al confirmar se propone la planificada).</summary>
    public decimal? CantidadReal { get; set; }
}

public sealed class OpResumen
{
    public int IdOp { get; set; }
    public DateTime Fecha { get; set; }
    public string Sector { get; set; } = "";
    /// <summary>"Mañana", "Tarde" o vacío (sin turno).</summary>
    public string Turno { get; set; } = "";
    public OpEstado Estado { get; set; }
    public string Responsable { get; set; } = "";
    public string Observaciones { get; set; } = "";
    public string UsuarioAlta { get; set; } = "";
    public DateTime FechaAlta { get; set; }
    public DateTime? FechaInicio { get; set; }
    public DateTime? FechaFin { get; set; }
    public string CpteIngreso { get; set; } = "";
    public string CpteEgreso { get; set; } = "";
    public int Items { get; set; }
    public decimal TotalPlan { get; set; }
    /// <summary>Resultado de actualizar los pedidos al confirmar (avisos de WhatsApp o un problema al vincular).</summary>
    public string Aviso { get; set; } = "";
}

/// <summary>Cantidad de una orden que va para un pedido.</summary>
public sealed class OpDestino
{
    public string IdComprobante { get; set; } = "";
    public string Cliente { get; set; } = "";
    public DateTime? Entrega { get; set; }
    public string Articulo { get; set; } = "";
    public decimal Cantidad { get; set; }
}

public sealed class OpDetalle
{
    public OpResumen Cabecera { get; set; } = new();
    public List<OpLinea> Lineas { get; set; } = [];
    public List<ProduccionPlanInsumo> Insumos { get; set; } = [];
    public List<OpDestino> Destinos { get; set; } = [];
}

public sealed class OpFiltro
{
    public DateTime? Desde { get; set; }
    public DateTime? Hasta { get; set; }
    /// <summary>Vacío = las abiertas (planificadas y en producción).</summary>
    public OpEstado? Estado { get; set; }
    public bool SoloAbiertas { get; set; } = true;
    /// <summary>Vacío = todos los turnos.</summary>
    public string Turno { get; set; } = "";
}

/// <summary>Rendimiento de un artículo en las órdenes confirmadas de un período: lo planificado contra lo realmente producido.</summary>
public sealed class OpRendimiento
{
    public string Articulo { get; set; } = "";
    public string Descripcion { get; set; } = "";
    public string Unidad { get; set; } = "";
    public int Ordenes { get; set; }
    public decimal Planificado { get; set; }
    public decimal Real { get; set; }
    public decimal Diferencia => Real - Planificado;
    /// <summary>Diferencia sobre lo planificado, en %. Negativa = se produjo menos (merma).</summary>
    public decimal Porcentaje => ProduccionOpCalculo.PorcentajeDiferencia(Planificado, Real);
}
