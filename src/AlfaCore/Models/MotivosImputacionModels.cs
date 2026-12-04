namespace AlfaCore.Models;

/// <summary>Tabla de Motivos de Compra (V_TA_MotivoCpra + V_TA_INPUT_COMPRAS) o de Venta (V_TA_MotivoVta + V_TA_INPUT_VENTAS).</summary>
public enum MotivoImputacionTipo { Compras, Ventas }

/// <summary>Una cuenta contable del motivo: columna de V_TA_INPUT_*, cómo se muestra y en qué grupo.</summary>
public sealed record MotivoImputacionCampo(string Columna, string Etiqueta, string Grupo);

public sealed class MotivoImputacionItem
{
    public string Codigo { get; set; } = string.Empty;
    public string Descripcion { get; set; } = string.Empty;
    /// <summary>Cuenta de compras / ventas a imputar por omisión (para la lista).</summary>
    public string CuentaPrincipal { get; set; } = string.Empty;
}

public sealed class MotivoImputacion
{
    public string Codigo { get; set; } = string.Empty;
    public string Descripcion { get; set; } = string.Empty;
    /// <summary>Columna de V_TA_INPUT_* → código de cuenta (vacío = sin cuenta).</summary>
    public Dictionary<string, string> Cuentas { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class MotivoImputacionContexto
{
    public IReadOnlyList<MotivoImputacionItem> Motivos { get; set; } = [];
    /// <summary>Solo las columnas que existen en la base (las viejas no tienen todas).</summary>
    public IReadOnlyList<MotivoImputacionCampo> Campos { get; set; } = [];
    public IReadOnlyList<AsientoCuenta> Cuentas { get; set; } = [];
    public string CodigoSugerido { get; set; } = string.Empty;
}
