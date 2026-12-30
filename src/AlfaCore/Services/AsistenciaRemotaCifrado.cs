using Microsoft.AspNetCore.DataProtection;

namespace AlfaCore.Services;

/// <summary>
/// Estado de las llaves de Data Protection de la app (lo fija <c>Program.ConfigurarLlavesDataProtection</c>).
/// Si quedaron en memoria, todo lo cifrado se vuelve ilegible en el próximo reinicio: en ese caso no se cifra nada.
/// </summary>
public static class DataProtectionEstado
{
    public static bool LlavesPersistentes { get; set; }
    public static string RutaLlaves { get; set; } = string.Empty;
}

public interface IAsistenciaRemotaCifrado
{
    /// <summary>true si se puede cifrar sin riesgo de perder las claves en un reinicio.</summary>
    bool Disponible { get; }
    string Cifrar(string clave);
    string Descifrar(string claveCifrada);
}

/// <summary>
/// Cifra las claves de Asistencia remota con el key ring persistente de AlfaCore (App_Data/DataProtectionKeys,
/// protegido con DPAPI de la máquina). El propósito es parte del formato guardado: no cambiarlo.
/// Importante: las llaves quedan atadas al servidor; si se muda AlfaCore hay que llevar esa carpeta (y la
/// protección DPAPI exige la misma máquina o volver a cifrar desde el formato viejo).
/// </summary>
public sealed class AsistenciaRemotaCifrado(IDataProtectionProvider provider) : IAsistenciaRemotaCifrado
{
    public const string Proposito = "AlfaCore.AsistenciaRemota.Credenciales.v1";
    private readonly IDataProtector _protector = provider.CreateProtector(Proposito);

    public bool Disponible => DataProtectionEstado.LlavesPersistentes;

    public string Cifrar(string clave)
    {
        if (!Disponible)
            throw new InvalidOperationException(
                "No se puede cifrar: las llaves de cifrado de AlfaCore no se pudieron guardar en disco y se perderían al reiniciar. Revisá los permisos de App_Data\\DataProtectionKeys.");
        return _protector.Protect(clave ?? string.Empty);
    }

    public string Descifrar(string claveCifrada) => _protector.Unprotect(claveCifrada);
}
