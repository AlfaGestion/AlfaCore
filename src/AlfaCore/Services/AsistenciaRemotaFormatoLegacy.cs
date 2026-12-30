using System.Text;

namespace AlfaCore.Services;

/// <summary>
/// Lee y escribe el formato en que la Mesa de Ayuda VB6 (TimerTareas, frmConfiguracionCuenta.CnnABM) guarda las
/// conexiones de un cliente en TA_CONFIGURACION. Los dos programas comparten esos datos, así que cualquier cambio
/// acá tiene que seguir siendo legible por el VB6:
/// <list type="bullet">
/// <item><c>CONN_&lt;cuenta&gt;</c>.ValorAux: una línea por equipo (CRLF), campos separados por «¦»:
/// <c>nombre¦teamId;teamClave¦anyId;anyClave¦rustId;rustClave¦ipEscritorioRemoto;</c></item>
/// <item><c>CONNTEXT_&lt;cuenta&gt;</c>.ValorAux: notas en texto plano, <c>nombre¦notas</c> separados por Chr(254).</item>
/// <item><c>CONNTEXTRTF_&lt;cuenta&gt;</c>: una fila por equipo (GRUPO = nombre), notas RTF en ValorAux.</item>
/// <item><c>&lt;cuenta&gt;_NOMBRESERVER</c>: una fila por equipo servidor principal (GRUPO = nombre), VALOR = «servidor | nombre».</item>
/// </list>
/// El VB6 compara los nombres sin distinguir mayúsculas (Option Compare Text) y con Trim.
/// </summary>
public static class AsistenciaRemotaFormatoLegacy
{
    public const char SeparadorCampos = '¦';
    public const char SeparadorNotas = (char)254;
    public const int LargoMaximoNombre = 20;

    public sealed class Linea
    {
        public string Nombre { get; set; } = string.Empty;
        public string TeamViewerId { get; set; } = string.Empty;
        public string TeamViewerClave { get; set; } = string.Empty;
        public string AnyDeskId { get; set; } = string.Empty;
        public string AnyDeskClave { get; set; } = string.Empty;
        public string RustDeskId { get; set; } = string.Empty;
        public string RustDeskClave { get; set; } = string.Empty;
        public string EscritorioRemoto { get; set; } = string.Empty;
    }

    public static bool MismoNombre(string? a, string? b)
        => string.Equals((a ?? string.Empty).Trim(), (b ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>Líneas de CONN_. Las que no tienen al menos un «¦» se ignoran, igual que en el VB6.</summary>
    public static List<Linea> LeerConexiones(string? valorAux)
    {
        var resultado = new List<Linea>();
        foreach (var renglon in (valorAux ?? string.Empty).Split("\r\n"))
        {
            var campos = renglon.Split(SeparadorCampos);
            if (campos.Length < 2)
                continue;

            var linea = new Linea { Nombre = campos[0].Trim() };
            (linea.TeamViewerId, linea.TeamViewerClave) = Par(campos, 1);
            (linea.AnyDeskId, linea.AnyDeskClave) = Par(campos, 2);
            (linea.RustDeskId, linea.RustDeskClave) = Par(campos, 3);
            linea.EscritorioRemoto = Par(campos, 4).Id;
            resultado.Add(linea);
        }

        return resultado;
    }

    public static string FormatearLinea(Linea linea)
        => string.Concat(
            Limpiar(linea.Nombre).Trim(), SeparadorCampos,
            Limpiar(linea.TeamViewerId), ";", Limpiar(linea.TeamViewerClave), SeparadorCampos,
            Limpiar(linea.AnyDeskId), ";", Limpiar(linea.AnyDeskClave), SeparadorCampos,
            Limpiar(linea.RustDeskId), ";", Limpiar(linea.RustDeskClave), SeparadorCampos,
            Limpiar(linea.EscritorioRemoto), ";");

    /// <summary>
    /// Reemplaza (o agrega al final) la línea del equipo <paramref name="nombreOriginal"/>; conserva las demás tal
    /// cual estaban, incluso los renglones que el VB6 ignora.
    /// </summary>
    public static string ReemplazarConexion(string? valorAux, string nombreOriginal, Linea? nueva)
    {
        var sb = new StringBuilder();
        var reemplazada = false;
        foreach (var renglon in (valorAux ?? string.Empty).Split("\r\n"))
        {
            var campos = renglon.Split(SeparadorCampos);
            if (campos.Length < 2)
                continue;

            if (!string.IsNullOrWhiteSpace(nombreOriginal) && MismoNombre(campos[0], nombreOriginal))
            {
                if (nueva is not null && !reemplazada)
                    sb.Append(FormatearLinea(nueva)).Append("\r\n");
                reemplazada = true;
                continue;
            }

            sb.Append(renglon).Append("\r\n");
        }

        if (nueva is not null && !reemplazada)
            sb.Append(FormatearLinea(nueva)).Append("\r\n");

        return sb.ToString();
    }

    public static Dictionary<string, string> LeerNotas(string? valorAux)
    {
        var resultado = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var registro in (valorAux ?? string.Empty).Split(SeparadorNotas))
        {
            var corte = registro.IndexOf(SeparadorCampos);
            if (corte <= 0)
                continue;
            resultado[registro[..corte].Trim()] = registro[(corte + 1)..];
        }

        return resultado;
    }

    public static string ReemplazarNotas(string? valorAux, string nombreOriginal, string nombreNuevo, string? notas)
    {
        var sb = new StringBuilder();
        foreach (var registro in (valorAux ?? string.Empty).Split(SeparadorNotas))
        {
            var corte = registro.IndexOf(SeparadorCampos);
            if (corte <= 0)
                continue;
            var nombre = registro[..corte];
            if (MismoNombre(nombre, nombreOriginal) || MismoNombre(nombre, nombreNuevo))
                continue;
            sb.Append(registro).Append(SeparadorNotas);
        }

        if (notas is not null)
            sb.Append(nombreNuevo.Trim()).Append(SeparadorCampos).Append((notas ?? string.Empty).Replace(SeparadorNotas, ' ')).Append(SeparadorNotas);

        return sb.ToString();
    }

    /// <summary>Texto plano a RTF mínimo, legible por el RichTextBox del VB6 (cp1252, acentos como \'xx).</summary>
    public static string TextoARtf(string? texto)
    {
        var sb = new StringBuilder(@"{\rtf1\ansi\ansicpg1252\deff0{\fonttbl{\f0\fnil\fcharset0 Arial;}}" + "\r\n" + @"\viewkind4\uc1\pard\lang3082\fs17 ");
        var normalizado = (texto ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n');
        foreach (var c in normalizado)
        {
            switch (c)
            {
                case '\\': sb.Append(@"\\"); break;
                case '{': sb.Append(@"\{"); break;
                case '}': sb.Append(@"\}"); break;
                case '\n': sb.Append("\\par\r\n"); break;
                case '\t': sb.Append(@"\tab "); break;
                default:
                    if (c < 128)
                        sb.Append(c);
                    else if (TryCp1252(c, out var b))
                        sb.Append(@"\'").Append(b.ToString("x2"));
                    else
                        sb.Append(@"\u").Append((short)c).Append('?');
                    break;
            }
        }

        sb.Append("\\par\r\n}\r\n");
        return sb.ToString();
    }

    public static string NombreServidorDesdeValor(string? valor)
    {
        var texto = (valor ?? string.Empty).Trim();
        var corte = texto.IndexOf('|');
        return (corte >= 0 ? texto[..corte] : texto).Trim();
    }

    private static (string Id, string Clave) Par(string[] campos, int indice)
    {
        if (indice >= campos.Length)
            return (string.Empty, string.Empty);
        var valor = campos[indice];
        var corte = valor.IndexOf(';');
        return corte < 0
            ? (valor.Trim(), string.Empty)
            : (valor[..corte].Trim(), valor[(corte + 1)..].Trim());
    }

    // Un «¦», «;» o salto de línea dentro de un dato rompería la línea para el VB6.
    private static string Limpiar(string? valor)
        => (valor ?? string.Empty).Replace(SeparadorCampos, ' ').Replace(';', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();

    private static readonly Encoding? Cp1252 = CrearCp1252();

    private static Encoding? CrearCp1252()
    {
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(1252, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        }
        catch
        {
            return null;
        }
    }

    private static bool TryCp1252(char c, out byte b)
    {
        b = 0;
        if (Cp1252 is null)
            return false;
        try
        {
            var bytes = Cp1252.GetBytes(new[] { c });
            if (bytes.Length != 1)
                return false;
            b = bytes[0];
            return true;
        }
        catch (EncoderFallbackException)
        {
            return false;
        }
    }
}
