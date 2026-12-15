namespace AlfaCore.Models;

public sealed class ProduccionPlanFiltro
{
    public DateTime Fecha { get; set; } = DateTime.Today.AddDays(1);
    /// <summary>Cuántos días después de la fecha también se toman pedidos (0 = solo los de esa fecha y los atrasados).</summary>
    public int DiasAnticipo { get; set; }
    public bool UsaVentaEsperada { get; set; } = true;
    public int SemanasVentaEsperada { get; set; } = 4;
    public string Sector { get; set; } = "";
}

public sealed class ProduccionPlanLinea
{
    public string Articulo { get; set; } = "";
    public string Descripcion { get; set; } = "";
    public string Unidad { get; set; } = "";
    /// <summary>Sector que vale para el plan: el propio del artículo o, si no tiene, el de su rubro.</summary>
    public string Sector { get; set; } = "";
    public string SectorPropio { get; set; } = "";
    public string SectorRubro { get; set; } = "";
    /// <summary>Lo que piden las notas de pedido de este artículo, directo o dentro de un pack.</summary>
    public decimal Pedidos { get; set; }
    /// <summary>Lo que necesitan otras recetas que se van a producir (la prepizza de la pizza).</summary>
    public decimal ParaOtros { get; set; }
    public decimal VentaEsperada { get; set; }
    public decimal Minimo { get; set; }
    public decimal Stock { get; set; }
    public decimal OpPendientes { get; set; }
    public decimal Tanda { get; set; }
    public decimal Necesidad { get; set; }
    /// <summary>Lo que se propone fabricar (redondeado a la tanda); el usuario lo puede corregir.</summary>
    public decimal AProducir { get; set; }
    public bool StockNegativo => Stock < 0;
}

public sealed class ProduccionPlanInsumo
{
    public string Articulo { get; set; } = "";
    public string Descripcion { get; set; } = "";
    public string Unidad { get; set; } = "";
    public decimal Necesario { get; set; }
    public decimal Stock { get; set; }
    public decimal Falta => Necesario > Stock ? Necesario - Math.Max(Stock, 0m) : 0m;
    /// <summary>Tiene fórmula propia: se prepara en la casa y no va a la lista de Compras.</summary>
    public bool SeElabora { get; set; }
    public string Aviso { get; set; } = "";
}

public sealed class ProduccionPlan
{
    public DateTime Fecha { get; set; }
    public List<ProduccionPlanLinea> Lineas { get; set; } = [];
    public List<ProduccionPlanInsumo> Insumos { get; set; } = [];
    public List<string> Avisos { get; set; } = [];
}

public sealed class ProduccionArticuloConfig
{
    public string Articulo { get; set; } = "";
    public decimal Tanda { get; set; }
    public string Sector { get; set; } = "";
}
