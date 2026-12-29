using AlfaCore.Models;

namespace AlfaCore.Services;

/// <summary>
/// Validaciones puras de una nota de pedido (NP). Las usan el servidor (antes de grabar) y el
/// formulario del punto de venta (para marcar el campo), así el mensaje es el mismo en ambos lados.
/// </summary>
public static class PuntoVentaNpValidacion
{
    public const string CampoNombre = "nombre";
    public const string CampoTelefono = "telefono";
    public const string CampoAnticipo = "anticipo";
    public const string CampoNotaPedido = "notaPedido";
    public const string CampoHoraEntrega = "horaEntrega";
    public const string CampoFechaEntrega = "fechaEntrega";

    /// <summary>Clave de TA_CONFIGURACION con la cantidad mínima de dígitos del teléfono de una NP.</summary>
    public const string ClaveTelefonoMinDigitos = "NP_TELEFONO_MIN_DIGITOS";

    /// <summary>Valor por defecto cuando la clave no existe o no es válida.</summary>
    public const int TelefonoMinDigitosPorDefecto = 6;

    public static int ParseTelefonoMinDigitos(string? valor)
        => int.TryParse(valor?.Trim(), out var n) && n >= 0 ? n : TelefonoMinDigitosPorDefecto;

    public static int ContarDigitos(string? texto)
        => string.IsNullOrEmpty(texto) ? 0 : texto.Count(char.IsDigit);

    /// <summary>Nombre y teléfono obligatorios. Un placeholder como "." no cuenta como teléfono.</summary>
    public static ValidationResult ValidarContacto(string? nombre, string? telefono, int minDigitosTelefono)
    {
        var resultado = new ValidationResult();
        if (string.IsNullOrWhiteSpace(nombre))
            resultado.Add(CampoNombre, "Para generar una nota de pedido ingresá el nombre y apellido del cliente.");

        if (string.IsNullOrWhiteSpace(telefono))
            resultado.Add(CampoTelefono, "Para generar una nota de pedido ingresá el teléfono del cliente.");
        else if (ContarDigitos(telefono) < Math.Max(minDigitosTelefono, 1))
            resultado.Add(CampoTelefono, $"El teléfono del cliente debe tener al menos {Math.Max(minDigitosTelefono, 1)} dígitos.");

        return resultado;
    }

    /// <summary>La fecha de entrega es obligatoria: sin ella la producción no ve el pedido.</summary>
    public static ValidationResult ValidarFechaEntrega(DateTime? fechaEntrega)
    {
        var resultado = new ValidationResult();
        if (!fechaEntrega.HasValue)
            resultado.Add(CampoFechaEntrega, "Para generar una nota de pedido ingresá la fecha de entrega.");
        return resultado;
    }

    /// <summary>La seña no puede superar el total de la nota de pedido.</summary>
    public static ValidationResult ValidarAnticipo(decimal totalNotaPedido, decimal anticipo)
    {
        var resultado = new ValidationResult();
        if (anticipo > 0m && decimal.Round(anticipo, 2) > decimal.Round(totalNotaPedido, 2) + 0.01m)
            resultado.Add(CampoAnticipo,
                $"La seña (${anticipo:N2}) no puede superar el total de la nota de pedido (${totalNotaPedido:N2}).");
        return resultado;
    }

    /// <summary>
    /// Reparte las señas disponibles contra el total a facturar, en orden, sin pasarse del total.
    /// Cada seña se aplica una sola vez (por su identificador) y nunca por más de lo que falta cubrir:
    /// así una seña mayor al total no genera "pagos aplicados" de más ni vuelto sobre la seña.
    /// </summary>
    /// <returns>Importe a aplicar por cada seña (mismo orden). Las repetidas o sin saldo devuelven 0.</returns>
    public static IReadOnlyList<decimal> RepartirAnticipos(decimal totalAFacturar, IReadOnlyList<(int Id, decimal Disponible)> anticipos)
    {
        var restante = decimal.Round(Math.Max(totalAFacturar, 0m), 2);
        var vistos = new HashSet<int>();
        var resultado = new List<decimal>(anticipos.Count);
        foreach (var (id, disponible) in anticipos)
        {
            if (id > 0 && !vistos.Add(id))
            {
                resultado.Add(0m);
                continue;
            }

            var aplicar = decimal.Round(Math.Min(Math.Max(disponible, 0m), restante), 2);
            resultado.Add(aplicar);
            restante -= aplicar;
        }

        return resultado;
    }

    /// <summary>Rechazo de negocio con un solo mensaje para el usuario (no es un error técnico).</summary>
    public static AppValidationException Rechazo(string campo, string mensaje)
    {
        var resultado = new ValidationResult();
        resultado.Add(campo, mensaje);
        return new AppValidationException(mensaje, resultado);
    }

    public static string Mensaje(ValidationResult resultado)
        => string.Join(" ", resultado.Issues.Select(x => x.Message));
}
