using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public interface IRepartoChoferService
{
    /// <summary>El reparto del enlace, o null si no existe, se anuló o ya pasó.</summary>
    Task<RepartoDatos?> VerAsync(string idWeb, string clave, CancellationToken ct = default);
    /// <summary>Graba los avisos del teléfono. Null si el enlace ya no sirve; si no, los que no se pudieron aplicar (por posición en la lista).</summary>
    Task<IReadOnlyList<int>?> RegistrarAsync(string idWeb, string clave, IReadOnlyList<RepartoEvento> eventos, CancellationToken ct = default);
}

/// <summary>
/// Lado público del seguimiento: entra sin usuario y lo único que autoriza es la clave del enlace (ALFA_PUBLIC_LINK, tipo REPARTO), que resuelve
/// la base y la guía. Solo deja ver esa guía, sin importes, y marcar sus entregas.
/// </summary>
public sealed class RepartoChoferService(ICentralPublicLinkService enlaces, ICentralBasesService bases) : IRepartoChoferService
{
    public const int MaximoEventos = 200;
    /// <summary>Días que el enlace sigue abriendo después de la fecha del reparto (o de haberlo compartido, si fue más tarde).</summary>
    private const int DiasVigente = 7;

    private async Task<(SqlConnection Cn, string Guia, bool Abierta, string Empresa)?> AbrirAsync(string idWeb, string clave, CancellationToken ct)
    {
        if (await enlaces.ResolveAsync(idWeb, PublicLinkTipos.Reparto, clave, ct) is not { } enlace || await bases.GetByIdAsync(enlace.IdBase, ct) is not { } b) return null;
        var cn = new SqlConnection(new SqlConnectionStringBuilder { DataSource = b.DbServer, InitialCatalog = b.DbName, UserID = b.DbUser, Password = b.DbPassword, TrustServerCertificate = true }.ConnectionString);
        try
        {
            await cn.OpenAsync(ct);
            var g = await cn.QueryFirstOrDefaultAsync<(string Guia, bool Cerrada)>(new CommandDefinition("""
                SELECT s.IdComprobante, CONVERT(bit, CASE WHEN v.FECHA_FINALIZACION IS NULL THEN 0 ELSE 1 END)
                FROM dbo.ALFACORE_LOGISTICA_SEGUIMIENTO s JOIN dbo.MV_VIAJES v ON v.TC = @tc AND v.IDCOMPROBANTE = s.IdComprobante
                WHERE s.Id = @id AND v.ANULADO = 0 AND DATEDIFF(day, CASE WHEN v.FECHA > s.FechaHora THEN v.FECHA ELSE s.FechaHora END, GETDATE()) <= @dias;
                """, new { tc = GuiaCargaCalculo.Tc, id = enlace.IdReferencia, dias = DiasVigente }, cancellationToken: ct));
            if (g.Guia is not null) return (cn, g.Guia, !g.Cerrada, b.Nombre);
        }
        catch { await cn.DisposeAsync(); throw; }
        await cn.DisposeAsync();
        return null;
    }

    public async Task<RepartoDatos?> VerAsync(string idWeb, string clave, CancellationToken ct = default)
    {
        if (await AbrirAsync(idWeb, clave, ct) is not { } a) return null;
        await using var cn = a.Cn;
        var d = await GuiaCargaService.LeerAsync(cn, a.Guia, ct);
        var r = await GuiaRecorridoService.LeerAsync(cn, d, ct);
        r.BultosPorCantidad = string.IsNullOrWhiteSpace(await cn.ExecuteScalarAsync<string?>(new CommandDefinition("SELECT TOP 1 VALOR FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = 'UNIDADDEMEDIDA_BL';", cancellationToken: ct)));
        return GuiaSeguimientoCalculo.ParaElChofer(r, a.Empresa, a.Abierta);
    }

    public async Task<IReadOnlyList<int>?> RegistrarAsync(string idWeb, string clave, IReadOnlyList<RepartoEvento> eventos, CancellationToken ct = default)
    {
        if (await AbrirAsync(idWeb, clave, ct) is not { } a) return null;
        await using var cn = a.Cn;
        // Con la guía finalizada en la oficina ya no se marca nada.
        if (!a.Abierta) return Enumerable.Range(0, eventos.Count).ToList();
        HashSet<string> paradas = [];
        if (eventos.Any(e => e.Tipo == RepartoEvento.Entrega))
        {
            var d = await GuiaCargaService.LeerAsync(cn, a.Guia, ct);
            paradas = (await GuiaRecorridoService.LeerAsync(cn, d, ct)).Paradas.Select(p => p.Clave).ToHashSet();
        }
        var (validos, rechazados) = (new List<RepartoEvento>(), new List<int>());
        for (var i = 0; i < eventos.Count; i++)
        {
            if (GuiaSeguimientoCalculo.Valido(eventos[i], paradas)) validos.Add(eventos[i]); else rechazados.Add(i);
        }
        await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(ct);
        await GuiaSeguimientoDatos.RegistrarAsync(cn, tx, a.Guia, validos, ct);
        await tx.CommitAsync(ct);
        return rechazados;
    }
}
