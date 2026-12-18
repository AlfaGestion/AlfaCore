using System.Globalization;
using AlfaCore.Models;

namespace AlfaCore.Services;

/// <summary>
/// Detección automática de "Requiere revisión manual" en el Monitor de Clientes (2026-12-18). Sin base de
/// datos: marca las filas en crítico o aviso cuyo problema no se arregla solo ni reintentando y obliga a
/// conectarse al servidor del cliente (permisos de Windows, disco lleno, certificado ARCA vencido...).
/// Qué se detecta se configura en MON_CONFIG (ALFANET2007):
/// <list type="bullet">
/// <item><c>REVISION_MANUAL_TEXTOS</c>: textos separados por <c>|</c>; si el mensaje que manda el cliente
/// contiene alguno (sin distinguir mayúsculas ni acentos), la fila requiere revisión manual.</item>
/// <item><c>REVISION_MANUAL_CONTROLES</c>: códigos de control separados por coma que, si no están OK, siempre
/// requieren revisión manual.</item>
/// </list>
/// Una clave vacía apaga esa regla. Si la clave no existe se usan los valores por defecto de abajo (los mismos
/// que siembra <see cref="MonitorClientesSchema"/>).
/// </summary>
public static class MonitorRevisionManual
{
    public const string ClaveTextos = "REVISION_MANUAL_TEXTOS";
    public const string ClaveControles = "REVISION_MANUAL_CONTROLES";

    public const string TextosPorDefecto =
        "no hay permiso|acceso denegado|access is denied|permission denied|espacio en disco|no hay espacio|not enough space|disk full|disco lleno";

    public const string ControlesPorDefecto = "DISCO,CERT_ARCA";

    private static readonly CompareInfo Comparador = CultureInfo.GetCultureInfo("es-AR").CompareInfo;
    private const CompareOptions SinMayusculasNiAcentos = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;

    public static IReadOnlyList<string> Textos(string? valor)
        => (valor ?? string.Empty).Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static IReadOnlyList<string> Controles(string? valor)
        => (valor ?? string.Empty).Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>Completa <see cref="MonitorFilaDto.RevisionManualAutomatica"/> con el motivo en las filas que la requieren.</summary>
    public static void Detectar(IEnumerable<MonitorFilaDto> filas, IReadOnlyList<string> textos, IReadOnlyList<string> controles)
    {
        ArgumentNullException.ThrowIfNull(filas);
        foreach (var f in filas)
        {
            f.RevisionManualAutomatica = null;
            if (f.Estado is not (MonitorEstado.Critico or MonitorEstado.Aviso))
                continue;

            if (controles.Contains(f.TipoCodigo, StringComparer.OrdinalIgnoreCase))
            {
                f.RevisionManualAutomatica = $"{f.TipoNombre} no se resuelve solo";
                continue;
            }

            if (string.IsNullOrWhiteSpace(f.Mensaje))
                continue;
            var texto = textos.FirstOrDefault(t => Comparador.IndexOf(f.Mensaje, t, SinMayusculasNiAcentos) >= 0);
            if (texto is not null)
                f.RevisionManualAutomatica = $"el error dice «{texto}»";
        }
    }
}
