using AlfaCore.Configuration;
using AlfaCore.Models;
using AlfaCore.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using System.Security.Cryptography.X509Certificates;

// Sólo lee la referencia y su valor protegido. No permite guardar, revocar ni generar claves.
internal sealed class ReadOnlyVault : IWhatsAppCredentialVault
{
    private readonly IConfiguration config;
    private readonly WhatsAppEmbeddedSignupOptions options;
    private readonly IWhatsAppCredentialVault lookup;

    public ReadOnlyVault(IConfiguration config, IOptions<WhatsAppEmbeddedSignupOptions> wrapper, WhatsAppEmbeddedSignupOptions options)
    {
        this.config = config;
        this.options = options;
        lookup = new WhatsAppSecureVault(config, wrapper);
    }

    public Task<WhatsAppCredentialReference?> FindActiveCredentialAsync(int idBase, string wabaId, string phoneNumberId, CancellationToken ct = default)
        => lookup.FindActiveCredentialAsync(idBase, wabaId, phoneNumberId, ct);

    public async Task<ReadOnlyMemory<char>> GetAsync(WhatsAppCredentialReference reference, CancellationToken ct = default)
    {
        await using var connection = new SqlConnection(WhatsAppEmbeddedSignupConnection.Resolve(config));
        await connection.OpenAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT ProtectedValue FROM dbo.WhatsAppSecureVault
            WHERE SecretReference=@Reference AND SecretType='CREDENTIAL' AND IdBase=115
              AND PhoneNumberId='1516143798254568' AND RevokedAtUtc IS NULL
              AND (ExpiresAtUtc IS NULL OR ExpiresAtUtc > SYSUTCDATETIME())
            """;
        command.Parameters.AddWithValue("@Reference", reference.Value);
        var protectedValue = await command.ExecuteScalarAsync(ct) as string
            ?? throw new InvalidOperationException("Credencial no disponible.");
        if (!Directory.Exists(options.DataProtectionKeysPath)) throw new DirectoryNotFoundException();
        using var certificate = options.DataProtectionKeyProtection == WhatsAppDataProtectionKeyProtection.Certificate
            ? FindCertificate(options.DataProtectionCertificateThumbprint) : null;
        var provider = DataProtectionProvider.Create(new DirectoryInfo(options.DataProtectionKeysPath), builder =>
        {
            builder.SetApplicationName("AlfaCore.WhatsAppEmbeddedSignup").DisableAutomaticKeyGeneration();
            if (certificate is not null) builder.UnprotectKeysWithAnyCertificate(certificate);
        });
        return provider.CreateProtector("WhatsAppEmbeddedSignup", "Credential", "v1").Unprotect(protectedValue).AsMemory();
    }

    private static X509Certificate2 FindCertificate(string thumbprint)
    {
        var normalized = new string(thumbprint.Where(char.IsLetterOrDigit).ToArray());
        foreach (var location in new[] { StoreLocation.LocalMachine, StoreLocation.CurrentUser })
        {
            using var store = new X509Store(StoreName.My, location);
            store.Open(OpenFlags.ReadOnly);
            var certificate = store.Certificates.Find(X509FindType.FindByThumbprint, normalized, false)
                .OfType<X509Certificate2>().FirstOrDefault(c => c.HasPrivateKey);
            if (certificate is not null) return certificate;
        }
        throw new InvalidOperationException("Certificado privado no disponible para esta identidad.");
    }

    public Task<WhatsAppCredentialReference> StoreAsync(WhatsAppVaultSecretContext context, ReadOnlyMemory<char> secret, CancellationToken ct = default)
        => throw new NotSupportedException();
    public Task RemoveAsync(WhatsAppCredentialReference reference, CancellationToken ct = default) => throw new NotSupportedException();
}
