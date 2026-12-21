using System.Security.Cryptography;
using System.Text;

namespace AlfaCore.Compartido;

/// <summary>
/// Clave del login de SOLO LECTURA de cada base habilitada para el MCP (ALFA_CENTRAL.MCP_BASE.ClaveCifrada).
/// Archivo COMPARTIDO: lo compilan AlfaCore (que crea el login y guarda la clave desde /admin) y AlfaCore.Mcp (que la lee).
/// <para><b>Llave común (2026-12-21, decisión de Alberto):</b> si el servidor tiene la variable de entorno de máquina
/// <see cref="VariableLlaveComun"/> (32 bytes en base64, el MISMO valor en todos los servidores web), la clave se cifra con
/// AES-256-GCM y queda "aes:…": la lee cualquier servidor que tenga esa llave. La llave nunca va al repo ni a la base; su
/// copia de respaldo la guarda Alberto. Sin la variable se sigue usando DPAPI de la máquina ("dpapi:…"), que solo puede
/// leer el servidor donde se habilitó la base (habilitarla desde otro servidor dejaba al primero sin Asistente IA).
/// Las claves "dpapi:" que ya existen se siguen leyendo; pasan a "aes:" al volver a habilitar la base desde Administrar.</para>
/// </summary>
public static class ClaveBaseMcp
{
    public const string Prefijo = "dpapi:";
    public const string PrefijoAes = "aes:";
    /// <summary>Variable de entorno (de máquina) con la llave común en base64. Ver docs/CONFIGURACION_GLOBAL.md.</summary>
    public const string VariableLlaveComun = "ALFACORE_LLAVE_COMUN";
    private const int LargoLlave = 32, LargoNonce = 12, LargoTag = 16;
    private static readonly byte[] Entropia = Encoding.UTF8.GetBytes("AlfaCore.Mcp/MCP_BASE/v1");

    // Sin comillas, corchetes ni caracteres que haya que escapar en T-SQL: la clave se puede embeber en CREATE LOGIN sin riesgo.
    private const string Mayusculas = "ABCDEFGHJKLMNPQRSTUVWXYZ";
    private const string Minusculas = "abcdefghijkmnopqrstuvwxyz";
    private const string Digitos = "23456789";
    private const string Simbolos = "#%*+-=?@^_~";

    public static bool EstaCifradaConDpapi(string? valor) => valor is not null && valor.StartsWith(Prefijo, StringComparison.Ordinal);
    public static bool EstaCifradaConLlaveComun(string? valor) => valor is not null && valor.StartsWith(PrefijoAes, StringComparison.Ordinal);
    /// <summary>La generó AlfaCore desde Administrar, con cualquiera de los dos cifrados.</summary>
    public static bool EstaCifrada(string? valor) => EstaCifradaConDpapi(valor) || EstaCifradaConLlaveComun(valor);

    /// <summary>La llave común de este servidor, o null si no está cargada.</summary>
    /// <exception cref="InvalidOperationException">Si la variable existe pero no es una llave válida.</exception>
    public static byte[]? LlaveComun()
    {
        var texto = Environment.GetEnvironmentVariable(VariableLlaveComun);
        if (string.IsNullOrWhiteSpace(texto)) return null;
        byte[] llave;
        try { llave = Convert.FromBase64String(texto.Trim()); }
        catch (FormatException) { throw new InvalidOperationException($"La variable {VariableLlaveComun} no es base64 válido."); }
        return llave.Length == LargoLlave ? llave
            : throw new InvalidOperationException($"La variable {VariableLlaveComun} tiene que tener {LargoLlave} bytes (tiene {llave.Length}).");
    }

    /// <summary>Con la llave común del servidor si la hay; si no, DPAPI de la máquina.</summary>
    public static string Cifrar(string clave) => Cifrar(clave, LlaveComun());

    internal static string Cifrar(string clave, byte[]? llaveComun)
    {
        if (llaveComun is not null) return PrefijoAes + CifrarAes(Encoding.UTF8.GetBytes(clave), llaveComun);
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("El cifrado de claves del MCP requiere Windows (DPAPI).");
        var datos = ProtectedData.Protect(Encoding.UTF8.GetBytes(clave), Entropia, DataProtectionScope.LocalMachine);
        return Prefijo + Convert.ToBase64String(datos);
    }

    /// <exception cref="CryptographicException">Si se cifró en otra máquina (DPAPI) o con otra llave común.</exception>
    /// <exception cref="InvalidOperationException">Si es "aes:" y este servidor no tiene la llave común.</exception>
    public static string Descifrar(string valor) => Descifrar(valor, EstaCifradaConLlaveComun(valor) ? LlaveComun() : null);

    internal static string Descifrar(string valor, byte[]? llaveComun)
    {
        if (EstaCifradaConLlaveComun(valor))
        {
            if (llaveComun is null)
                throw new InvalidOperationException($"La clave se cifró con la llave común y este servidor no tiene la variable {VariableLlaveComun}.");
            return Encoding.UTF8.GetString(DescifrarAes(valor[PrefijoAes.Length..], llaveComun));
        }
        if (!EstaCifradaConDpapi(valor)) throw new ArgumentException("La clave no tiene un formato conocido.", nameof(valor));
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("El cifrado de claves del MCP requiere Windows (DPAPI).");
        return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(valor[Prefijo.Length..]), Entropia, DataProtectionScope.LocalMachine));
    }

    // nonce (12) + texto cifrado + tag (16), en base64. La entropía va como dato asociado: ata el texto a este uso.
    private static string CifrarAes(byte[] texto, byte[] llave)
    {
        var salida = new byte[LargoNonce + texto.Length + LargoTag];
        var nonce = salida.AsSpan(0, LargoNonce);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(llave, LargoTag);
        aes.Encrypt(nonce, texto, salida.AsSpan(LargoNonce, texto.Length), salida.AsSpan(LargoNonce + texto.Length, LargoTag), Entropia);
        return Convert.ToBase64String(salida);
    }

    private static byte[] DescifrarAes(string base64, byte[] llave)
    {
        var datos = Convert.FromBase64String(base64);
        if (datos.Length < LargoNonce + LargoTag) throw new CryptographicException("La clave cifrada está incompleta.");
        var largo = datos.Length - LargoNonce - LargoTag;
        var texto = new byte[largo];
        using var aes = new AesGcm(llave, LargoTag);
        aes.Decrypt(datos.AsSpan(0, LargoNonce), datos.AsSpan(LargoNonce, largo), datos.AsSpan(LargoNonce + largo, LargoTag), texto, Entropia);
        return texto;
    }

    /// <summary>Clave aleatoria de 32 caracteres con mayusculas, minusculas, digitos y simbolos (cumple CHECK_POLICY).</summary>
    public static string NuevaClave()
    {
        const string todos = Mayusculas + Minusculas + Digitos + Simbolos;
        var c = new char[32];
        c[0] = Mayusculas[RandomNumberGenerator.GetInt32(Mayusculas.Length)];
        c[1] = Minusculas[RandomNumberGenerator.GetInt32(Minusculas.Length)];
        c[2] = Digitos[RandomNumberGenerator.GetInt32(Digitos.Length)];
        c[3] = Simbolos[RandomNumberGenerator.GetInt32(Simbolos.Length)];
        for (var i = 4; i < c.Length; i++) c[i] = todos[RandomNumberGenerator.GetInt32(todos.Length)];
        RandomNumberGenerator.Shuffle(c.AsSpan());
        return new string(c);
    }

    /// <summary>Un login propio por base: si se filtrara su clave, solo abre esa base (y solo el esquema dir).</summary>
    public static string NombreLogin(int idBase) =>
        idBase > 0 ? "mcp_ro_" + idBase.ToString(System.Globalization.CultureInfo.InvariantCulture) : throw new ArgumentOutOfRangeException(nameof(idBase));

    /// <summary>Solo caracteres seguros para usar entre corchetes y comillas en T-SQL dinamico.</summary>
    public static bool EsSeguroParaSql(string valor) =>
        valor.Length is > 0 and <= 128 && valor.All(ch => char.IsAsciiLetterOrDigit(ch) || "#%*+-=?@^_~".Contains(ch));
}
