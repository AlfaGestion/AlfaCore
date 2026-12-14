using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

/// <summary>Reglas del cobro de suscripciones por adelantado con link de pago. Ver docs/modulos/cobro-suscripciones.md.</summary>
public static class CobroSuscripcionesReglas
{
    private const string PrefijoReferencia = "AC-CARGO-";

    /// <summary>Vencimiento de un cargo adelantado: el día siguiente al inicio del período, o a hoy si se genera atrasado.</summary>
    public static DateTime VencimientoAdelantado(DateTime periodoDesde, DateTime hoyUtc)
        => (periodoDesde.Date > hoyUtc.Date ? periodoDesde.Date : hoyUtc.Date).AddDays(1);

    public static string Referencia(int idCargo) => PrefijoReferencia + idCargo.ToString(CultureInfo.InvariantCulture);

    public static int? IdCargoDeReferencia(string? referencia)
        => referencia is not null
           && referencia.StartsWith(PrefijoReferencia, StringComparison.Ordinal)
           && int.TryParse(referencia.AsSpan(PrefijoReferencia.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var id)
           && id > 0
            ? id
            : null;

    /// <summary>Token del link público de pago: el id del cargo firmado, para que no se puedan recorrer cargos ajenos.</summary>
    public static string CrearToken(int idCargo, string clave)
    {
        var firma = HMACSHA256.HashData(Encoding.UTF8.GetBytes(clave), Encoding.UTF8.GetBytes(Referencia(idCargo)));
        var texto = Convert.ToBase64String(firma, 0, 18).Replace('+', '-').Replace('/', '_');
        return $"{idCargo.ToString(CultureInfo.InvariantCulture)}.{texto}";
    }

    public static int? LeerToken(string? token, string clave)
    {
        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(clave))
            return null;
        var punto = token.IndexOf('.');
        if (punto <= 0 || !int.TryParse(token.AsSpan(0, punto), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
            return null;
        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(CrearToken(id, clave)), Encoding.UTF8.GetBytes(token))
            ? id
            : null;
    }

    /// <summary>
    /// Si el plan cobra por adelantado. Devuelve false mientras no se haya corrido el script
    /// 2026-12-14-002 en ALFA_CENTRAL, así el resto de la facturación sigue igual.
    /// </summary>
    internal static async Task<bool> EsAdelantadoAsync(SqlConnection cn, int idPlan, CancellationToken ct, SqlTransaction? tx = null)
    {
        if (!await EsquemaListoAsync(cn, ct, tx).ConfigureAwait(false))
            return false;
        return await cn.ExecuteScalarAsync<bool?>(new CommandDefinition(
            "SELECT CobroAdelantado FROM dbo.Planes WHERE Id = @IdPlan;", new { IdPlan = idPlan }, tx, cancellationToken: ct)).ConfigureAwait(false) == true;
    }

    internal static async Task<bool> EsquemaListoAsync(SqlConnection cn, CancellationToken ct, SqlTransaction? tx = null)
        => await cn.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT CASE WHEN COL_LENGTH(N'dbo.Planes', N'CobroAdelantado') IS NOT NULL AND COL_LENGTH(N'dbo.Cargos', N'AvisoVencimientoUtc') IS NOT NULL THEN 1 ELSE 0 END;",
            transaction: tx, cancellationToken: ct)).ConfigureAwait(false) == 1;
}
