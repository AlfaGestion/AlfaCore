using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public sealed partial class CobranzasService
{
    /// <summary>
    /// Lecturas para la bandeja administrativa con las mismas reglas que se aplican al grabar el recibo: facturas pendientes
    /// en pesos de las unidades autorizadas, medios de pago y talonarios CB. No modifica nada.
    /// </summary>
    internal static async Task<IReadOnlyList<CobranzaDocumento>> PendientesAutorizadosAsync(SqlConnection cn,SqlTransaction? tx,
        string cliente,string usuario,CancellationToken ct)
    {
        var user=await UsuarioBandeja(cn,tx,usuario,ct);
        return (await Documentos(cn,cliente.Trim(),tx,ct)).Where(d=>d.Moneda=="1"&&(user.Admin||d.Unidad==user.Unidad)).ToList();
    }

    internal static Task<IReadOnlyList<CobranzaMedio>> MediosBandejaAsync(SqlConnection cn,SqlTransaction? tx,CancellationToken ct)
        => Medios(cn,tx,ct);

    internal static Task<IReadOnlyList<CobranzaTalonario>> TalonariosBandejaAsync(SqlConnection cn,SqlTransaction? tx,string unidad,CancellationToken ct)
        => Talonarios(cn,unidad,tx,ct);

    private static async Task<Usuario> UsuarioBandeja(SqlConnection cn,SqlTransaction? tx,string usuario,CancellationToken ct)
        => await cn.QuerySingleOrDefaultAsync<Usuario>(Cmd("""
            SELECT LTRIM(RTRIM(NOMBRE)) Nombre,LTRIM(RTRIM(ISNULL(UNEGOCIO,''))) Unidad,CONVERT(bit,ISNULL(AdminCentral,0)) Admin,
                LTRIM(RTRIM(ISNULL(IdCaja,''))) Caja FROM dbo.TA_USUARIOS WHERE UPPER(LTRIM(RTRIM(NOMBRE)))=UPPER(@usuario);
            """,new{usuario},tx,ct)) ?? throw new InvalidOperationException("El usuario actual no está definido en la base activa.");
}
