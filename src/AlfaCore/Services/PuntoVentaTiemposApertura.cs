namespace AlfaCore.Services;

/// <summary>
/// Cuánto tardó cada paso al abrir el POS, en milisegundos, en App_Data/diagnosticos/pos-apertura.log.
/// Solo nombres de paso y tiempos; si no se puede escribir, se ignora.
/// </summary>
public static class PuntoVentaTiemposApertura
{
    private const long MaximoBytes = 1_000_000;
    private static readonly object Candado = new();

    public static void Registrar(long totalMs, IEnumerable<string> pasos)
    {
        try
        {
            var carpeta = Path.Combine(AppContext.BaseDirectory, "App_Data", "diagnosticos");
            var archivo = Path.Combine(carpeta, "pos-apertura.log");
            lock (Candado)
            {
                Directory.CreateDirectory(carpeta);
                if (File.Exists(archivo) && new FileInfo(archivo).Length > MaximoBytes)
                    File.Delete(archivo);
                File.AppendAllText(archivo, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} total={totalMs} {string.Join(' ', pasos)}{Environment.NewLine}");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // El registro de tiempos nunca debe impedir abrir el POS.
        }
    }
}
