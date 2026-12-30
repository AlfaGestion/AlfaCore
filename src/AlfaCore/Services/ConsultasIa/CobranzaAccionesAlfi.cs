using System.ComponentModel;
using System.Text.RegularExpressions;

namespace AlfaCore.Services.ConsultasIa;

/// <summary>
/// Datos de cobranza que el usuario le dice a Alfi (2026-12-29): la forma de pago que completan los recordatorios de saldo.
/// Se guarda con la rutina de Ventas → Reclamo de saldos, que también controla el permiso.
/// </summary>
public sealed class CobranzaAccionesAlfi(ReclamoSaldosService reclamos)
{
    public const string CargarFormaPago = "cargar_forma_de_pago";
    private const int Maximo = 500;

    [AccionAlfi(CargarFormaPago, "Cargar la forma de pago", "/ventas/reclamo-saldos")]
    [Description("Guarda cómo le pagan los clientes a la empresa (alias, CBU, titular, efectivo, tarjeta...). Es lo que sale en las plantillas de WhatsApp " +
                 "donde dice 'forma de pago' y en el Reclamo de saldos. Reemplaza lo que había.")]
    public async Task<AccionPreparada> CargarFormaDePago(
        [Description("Texto completo para mostrarle al cliente, en una frase (ej. 'transferencia al alias MI.EMPRESA, a nombre de Mi Empresa SRL, o efectivo en el local'). " +
                     "Copiá alias, CBU y titular EXACTAMENTE como los escribió el usuario; nunca los inventes, completes ni corrijas.")] string texto,
        CancellationToken ct = default)
    {
        var nuevo = Validar(texto);
        var actual = (await reclamos.ConfigAsync(ct)).FormaPago.Trim();
        var avisos = new List<string> { "Revisá bien el alias o CBU: es lo que van a ver tus clientes para pagarte." };
        if (AvisoCbu(nuevo) is { } cbu) avisos.Add(cbu);
        return new AccionPreparada
        {
            Resumen = "Guardar la forma de pago de la empresa.",
            Datos = [("Forma de pago nueva", nuevo), ("La que hay ahora", actual.Length > 0 ? actual : "(vacía)")],
            Avisos = avisos,
            Hacer = async c =>
            {
                await reclamos.GuardarFormaPagoAsync(nuevo, c);
                return "Listo: la forma de pago quedó guardada. Ya se completa sola en el recordatorio de saldo.";
            },
            Reversa = () => actual.Length > 0 ? (CargarFormaPago, new { texto = actual }) : null
        };
    }

    internal static string Validar(string? texto)
    {
        var t = ReclamoSaldosPlantilla.LimpiarParaWhatsApp(texto ?? string.Empty, int.MaxValue).TrimEnd('.');
        if (t.Length == 0) throw new InvalidOperationException("Falta la forma de pago: pedile al usuario el alias o CBU y a nombre de quién está.");
        if (t.Length > Maximo) throw new InvalidOperationException($"La forma de pago tiene {t.Length} caracteres y el máximo es {Maximo}: hay que acortarla.");
        return t;
    }

    /// <summary>Un CBU/CVU tiene 22 números: si hay uno parecido con otro largo, se avisa.</summary>
    internal static string? AvisoCbu(string texto)
        => Regex.Matches(texto, @"\d(?:[ -]?\d){15,}").Select(m => m.Value.Count(char.IsDigit)).FirstOrDefault(n => n != 22) is > 0 and var largo
            ? $"El CBU o CVU tiene que tener 22 números y este tiene {largo}: revisalo." : null;
}
