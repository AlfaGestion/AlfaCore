using AlfaCore.Models;

namespace AlfaCore.Services;

/// <summary>Prepara la conexión de una base para los pedidos servidor-servidor de Alfa GO.</summary>
public sealed class AlfaGoServerPdfContextService(
    ICentralClientesService clientes,
    ICentralBasesService bases,
    ISessionService sessions)
{
    public async Task<bool> ActivateAsync(string licenciaPrincipal, string nombreBase, CancellationToken ct = default)
    {
        var cliente = await clientes.GetByLicenciaPrincipalAsync(licenciaPrincipal.Trim(), ct);
        if (cliente is null)
            return false;

        var candidatas = await bases.GetByClienteAsync(cliente.IdCliente.Trim(), ct: ct);
        var baseInfo = candidatas.FirstOrDefault(x =>
            string.Equals(x.Nombre.Trim(), nombreBase.Trim(), StringComparison.OrdinalIgnoreCase));
        if (baseInfo is null || string.IsNullOrWhiteSpace(baseInfo.DbServer) || string.IsNullOrWhiteSpace(baseInfo.DbName))
            return false;

        sessions.SetWebhookOverride(new SessionDto
        {
            Id = SessionDto.BuildGuidFromBaseId(baseInfo.IdBase),
            BaseId = baseInfo.IdBase,
            Nombre = baseInfo.Nombre.Trim(),
            Servidor = baseInfo.DbServer.Trim(),
            BaseDatos = baseInfo.DbName.Trim(),
            Usuario = baseInfo.DbUser.Trim(),
            Password = baseInfo.DbPassword,
            TrustServerCertificate = true,
            Activa = true
        });
        return true;
    }
}
