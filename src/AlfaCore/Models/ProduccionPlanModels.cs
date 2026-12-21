namespace AlfaCore.Models;

public sealed class ProduccionPlanFiltro
{
    public DateTime Fecha { get; set; } = DateTime.Today.AddDays(1);
    /// <summary>Cuántos días después de la fecha también se toman pedidos (0 = solo los de esa fecha y los atrasados).</summary>
    public int DiasAnticipo { get; set; }
    public bool UsaVentaEsperada { get; set; } = true;
    public int SemanasVentaEsperada { get; set; } = 4;
    /// <summary>El promedio de semanas deja afuera las ventas que salieron de un pedido, para no contar dos veces los encargos.</summary>
    public bool MostradorSinEncargos { get; set; } = true;
    /// <summary>Devuelve todos los artículos de producción aunque no tengan demanda (lo usa la planificación de mostrador).</summary>
    public bool IncluirTodos { get; set; }
    public string Sector { get; set; } = "";
    /// <summary>"" = el día entero; "Mañana" o "Tarde" (la tarde parte de lo que sobra de la mañana).</summary>
    public string Turno { get; set; } = "";
}

public sealed class ProduccionEvento
{
    public int IdEvento { get; set; }
    public string Nombre { get; set; } = "";
    public DateTime Desde { get; set; } = DateTime.Today;
    public DateTime Hasta { get; set; } = DateTime.Today;
    /// <summary>Primer día del mismo evento el año anterior; la venta de ese día reemplaza al promedio de semanas.</summary>
    public DateTime RefDesde { get; set; } = DateTime.Today.AddYears(-1);
    public decimal Porcentaje { get; set; }
    public bool Activo { get; set; } = true;
}

public sealed class ProduccionMostradorFiltro
{
    public DateTime Fecha { get; set; } = DateTime.Today.AddDays(1);
    public int DiasAnticipo { get; set; }
    public int Semanas { get; set; } = 4;
    /// <summary>0 = el evento que cubre la fecha, si hay.</summary>
    public int IdEvento { get; set; }
}

public sealed class ProduccionMostradorFila
{
    public string Articulo { get; set; } = "";
    public string Descripcion { get; set; } = "";
    public string Unidad { get; set; } = "";
    public string Sector { get; set; } = "";
    /// <summary>Lo que piden los pedidos (y las recetas que se producen) para la fecha.</summary>
    public decimal Encargos { get; set; }
    /// <summary>Venta de mostrador (sin encargos) del mismo evento del año anterior.</summary>
    public decimal BaseEvento { get; set; }
    /// <summary>Venta total (con encargos) del mismo evento del año anterior.</summary>
    public decimal BaseTotalEvento { get; set; }
    /// <summary>Promedio de los últimos días equivalentes, sin encargos.</summary>
    public decimal BasePromedio { get; set; }
    /// <summary>Stock libre más órdenes ya generadas.</summary>
    public decimal Stock { get; set; }
    public decimal Tanda { get; set; }
}

public sealed class ProduccionMostrador
{
    public DateTime Fecha { get; set; }
    public int IdEvento { get; set; }
    public string Evento { get; set; } = "";
    public decimal Porcentaje { get; set; }
    public DateTime? Referencia { get; set; }
    public List<ProduccionEvento> Eventos { get; set; } = [];
    public List<ProduccionMostradorFila> Filas { get; set; } = [];
    public List<string> Avisos { get; set; } = [];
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
    public string Turno { get; set; } = "";
    /// <summary>Hora de la base en que se calculó el plan: sirve para no generar órdenes dos veces sobre un plan desactualizado.</summary>
    public DateTime? CalculadoEn { get; set; }
    /// <summary>Evento que cubre la fecha (venta esperada del año anterior); vacío si se usa el promedio de semanas.</summary>
    public string Evento { get; set; } = "";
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
