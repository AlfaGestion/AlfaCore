namespace AlfaCore.Models;

public sealed class VendedorMaestro
{
    public string IdVendedor { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;
    public string Domicilio { get; set; } = string.Empty;
    public string Localidad { get; set; } = string.Empty;
    public string IdProvincia { get; set; } = string.Empty;
    public string CodigoPostal { get; set; } = string.Empty;
    public string Telefono { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public decimal PorcVenta { get; set; }
    public decimal PorcCobranza { get; set; }
    public string IdDeposito { get; set; } = string.Empty;
    public string IdLista { get; set; } = string.Empty;
    public string Notas { get; set; } = string.Empty;
    public bool EnUso { get; set; }
}
