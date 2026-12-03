using AlfaCore.Common;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public interface IVendedoresMaestroService
{
    Task<IReadOnlyList<VendedorMaestro>> ListarAsync(CancellationToken ct = default);
    Task<VendedorMaestro> ObtenerAsync(string idVendedor, CancellationToken ct = default);
    Task<VendedorMaestro> GuardarAsync(VendedorMaestro vendedor, bool nuevo, CancellationToken ct = default);
    Task EliminarAsync(string idVendedor, CancellationToken ct = default);
}

public sealed class VendedoresMaestroService(
    ISessionService sessions,
    IAppUserSessionService users,
    IPermissionService permissions,
    IAppEventService events) : IVendedoresMaestroService
{
    private const string PermissionKey = "D30VENDEDORES";

    private const string SelectColumns = """
        SELECT LTRIM(RTRIM(v.IdVendedor)) IdVendedor, LTRIM(RTRIM(ISNULL(v.Nombre,''))) Nombre,
               LTRIM(RTRIM(ISNULL(v.Domicilio,''))) Domicilio, LTRIM(RTRIM(ISNULL(v.Localidad,''))) Localidad,
               LTRIM(RTRIM(ISNULL(v.IdProvincia,''))) IdProvincia, LTRIM(RTRIM(ISNULL(v.CodigoPostal,''))) CodigoPostal,
               LTRIM(RTRIM(ISNULL(v.IdTipoDocumento,''))) IdTipoDocumento, LTRIM(RTRIM(ISNULL(v.NumeroDocumento,''))) NumeroDocumento,
               LTRIM(RTRIM(ISNULL(v.IdCondIva,''))) IdCondIva,
               LTRIM(RTRIM(ISNULL(v.Telefono,''))) Telefono, LTRIM(RTRIM(ISNULL(v.E_Mail,''))) Email,
               LTRIM(RTRIM(ISNULL(v.http,''))) Http,
               CONVERT(decimal(18,4), ISNULL(v.Porc_Venta,0)) PorcVenta,
               CONVERT(decimal(18,4), ISNULL(v.Porc_Cobranza,0)) PorcCobranza,
               LTRIM(RTRIM(ISNULL(v.IDDeposito,''))) IdDeposito, LTRIM(RTRIM(ISNULL(v.IdLista,''))) IdLista,
               CONVERT(decimal(18,4), ISNULL(v.Dto_maximo,0)) DtoMaximo,
               CONVERT(decimal(18,4), ISNULL(v.Dto_MaximoCB,0)) DtoMaximoCB,
               LTRIM(RTRIM(ISNULL(v.clave,''))) Clave,
               LTRIM(RTRIM(ISNULL(CONVERT(nvarchar(max), v.NOTAS),''))) Notas
        """;

    private const string SelectBase = SelectColumns + "        FROM dbo.V_TA_VENDEDORES v\n";

    private const string SelectList = """
        SELECT LTRIM(RTRIM(v.IdVendedor)) IdVendedor, LTRIM(RTRIM(ISNULL(v.Nombre,''))) Nombre,
               LTRIM(RTRIM(ISNULL(v.Localidad,''))) Localidad, LTRIM(RTRIM(ISNULL(v.Telefono,''))) Telefono,
               LTRIM(RTRIM(ISNULL(v.E_Mail,''))) Email,
               CONVERT(decimal(18,4), ISNULL(v.Porc_Venta,0)) PorcVenta,
               CONVERT(decimal(18,4), ISNULL(v.Porc_Cobranza,0)) PorcCobranza
        FROM dbo.V_TA_VENDEDORES v
        """;

    private const string UsageColumn = """
               , CONVERT(bit, CASE WHEN EXISTS (SELECT 1 FROM dbo.MV_ASIENTOS a WHERE LTRIM(RTRIM(ISNULL(a.IdVendedor,''))) = LTRIM(RTRIM(v.IdVendedor)))
                                  OR EXISTS (SELECT 1 FROM dbo.MA_CUENTASADIC a WHERE LTRIM(RTRIM(ISNULL(a.IdVendedor,''))) = LTRIM(RTRIM(v.IdVendedor)))
                                THEN 1 ELSE 0 END) EnUso
        """;

    private const string SelectWithUsage = SelectColumns + UsageColumn + "        FROM dbo.V_TA_VENDEDORES v\n";

    public Task<IReadOnlyList<VendedorMaestro>> ListarAsync(CancellationToken ct = default)
        => EjecutarAsync("Listar", async cn =>
            (IReadOnlyList<VendedorMaestro>)(await cn.QueryAsync<VendedorMaestro>(new CommandDefinition(
                SelectList + " ORDER BY v.Nombre, v.IdVendedor;", commandTimeout: 120, cancellationToken: ct))).ToList(), ct);

    public Task<VendedorMaestro> ObtenerAsync(string idVendedor, CancellationToken ct = default)
        => EjecutarAsync("Obtener", async cn =>
            await cn.QuerySingleOrDefaultAsync<VendedorMaestro>(new CommandDefinition(
                SelectWithUsage + " WHERE LTRIM(RTRIM(v.IdVendedor)) = LTRIM(RTRIM(@IdVendedor));",
                new { IdVendedor = idVendedor.Trim() }, cancellationToken: ct))
            ?? throw new InvalidOperationException("El vendedor ya no existe."), ct);

    public Task<VendedorMaestro> GuardarAsync(VendedorMaestro vendedor, bool nuevo, CancellationToken ct = default)
        => EjecutarAsync("Guardar", async cn =>
        {
            Validar(vendedor);
            var codigo = CodigoPk.Format(vendedor.IdVendedor, 4);
            var args = new
            {
                IdVendedor = codigo,
                vendedor.Nombre,
                vendedor.Domicilio,
                vendedor.Localidad,
                vendedor.IdProvincia,
                vendedor.CodigoPostal,
                vendedor.IdTipoDocumento,
                vendedor.NumeroDocumento,
                vendedor.IdCondIva,
                vendedor.Telefono,
                Email = vendedor.Email,
                vendedor.Http,
                vendedor.PorcVenta,
                vendedor.PorcCobranza,
                vendedor.IdDeposito,
                vendedor.IdLista,
                vendedor.DtoMaximo,
                vendedor.DtoMaximoCB,
                vendedor.Clave,
                vendedor.Notas
            };

            if (nuevo)
            {
                if (await cn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(1) FROM dbo.V_TA_VENDEDORES WHERE LTRIM(RTRIM(IdVendedor)) = LTRIM(RTRIM(@IdVendedor));", args, cancellationToken: ct)) > 0)
                    throw new InvalidOperationException($"Ya existe el vendedor {vendedor.IdVendedor.Trim()}.");
                await cn.ExecuteAsync(new CommandDefinition("""
                    INSERT INTO dbo.V_TA_VENDEDORES
                        (IdVendedor, Nombre, Domicilio, Localidad, IdProvincia, CodigoPostal, IdTipoDocumento, NumeroDocumento, IdCondIva,
                         Telefono, E_Mail, http, Porc_Venta, Porc_Cobranza, IDDeposito, IdLista, Dto_maximo, Dto_MaximoCB, clave, NOTAS, Transmision)
                    VALUES
                        (@IdVendedor, @Nombre, NULLIF(@Domicilio,''), NULLIF(@Localidad,''), NULLIF(@IdProvincia,''),
                         NULLIF(@CodigoPostal,''), NULLIF(@IdTipoDocumento,''), NULLIF(@NumeroDocumento,''), NULLIF(@IdCondIva,''),
                         NULLIF(@Telefono,''), NULLIF(@Email,''), NULLIF(@Http,''), @PorcVenta, @PorcCobranza,
                         NULLIF(@IdDeposito,''), NULLIF(@IdLista,''), @DtoMaximo, @DtoMaximoCB, NULLIF(@Clave,''), NULLIF(@Notas,''), 0);
                    """, args, cancellationToken: ct));
            }
            else
            {
                if (await cn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(1) FROM dbo.V_TA_VENDEDORES WHERE LTRIM(RTRIM(IdVendedor)) = LTRIM(RTRIM(@IdVendedor));", args, cancellationToken: ct)) == 0)
                    throw new InvalidOperationException("El vendedor ya no existe.");
                await cn.ExecuteAsync(new CommandDefinition("""
                    UPDATE dbo.V_TA_VENDEDORES SET Nombre=@Nombre, Domicilio=NULLIF(@Domicilio,''), Localidad=NULLIF(@Localidad,''),
                        IdProvincia=NULLIF(@IdProvincia,''), CodigoPostal=NULLIF(@CodigoPostal,''), IdTipoDocumento=NULLIF(@IdTipoDocumento,''),
                        NumeroDocumento=NULLIF(@NumeroDocumento,''), IdCondIva=NULLIF(@IdCondIva,''), Telefono=NULLIF(@Telefono,''),
                        E_Mail=NULLIF(@Email,''), http=NULLIF(@Http,''), Porc_Venta=@PorcVenta, Porc_Cobranza=@PorcCobranza,
                        IDDeposito=NULLIF(@IdDeposito,''), IdLista=NULLIF(@IdLista,''), Dto_maximo=@DtoMaximo, Dto_MaximoCB=@DtoMaximoCB,
                        clave=NULLIF(@Clave,''), NOTAS=NULLIF(@Notas,'')
                    WHERE LTRIM(RTRIM(IdVendedor)) = LTRIM(RTRIM(@IdVendedor));
                    """, args, cancellationToken: ct));
            }

            await events.LogAuditAsync("Vendedores", nuevo ? "Alta" : "Modificacion", "V_TA_VENDEDORES", vendedor.IdVendedor,
                $"{(nuevo ? "Agregó" : "Modificó")} el vendedor {vendedor.IdVendedor.Trim()} {vendedor.Nombre.Trim()}.", args, CancellationToken.None);
            return (await cn.QuerySingleAsync<VendedorMaestro>(new CommandDefinition(SelectWithUsage + " WHERE LTRIM(RTRIM(v.IdVendedor)) = LTRIM(RTRIM(@IdVendedor));", new { IdVendedor = codigo }, cancellationToken: ct)));
        }, ct);

    public Task EliminarAsync(string idVendedor, CancellationToken ct = default)
        => EjecutarAsync("Eliminar", async cn =>
        {
            var vendedor = await cn.QuerySingleOrDefaultAsync<VendedorMaestro>(new CommandDefinition(SelectWithUsage + " WHERE LTRIM(RTRIM(v.IdVendedor)) = LTRIM(RTRIM(@IdVendedor));", new { IdVendedor = idVendedor.Trim() }, cancellationToken: ct))
                ?? throw new InvalidOperationException("El vendedor ya no existe.");
            if (vendedor.EnUso)
                throw new InvalidOperationException($"El vendedor {vendedor.Nombre} está en uso y no se puede borrar.");
            await cn.ExecuteAsync(new CommandDefinition("DELETE FROM dbo.V_TA_VENDEDORES WHERE LTRIM(RTRIM(IdVendedor)) = LTRIM(RTRIM(@IdVendedor));", new { IdVendedor = vendedor.IdVendedor }, cancellationToken: ct));
            await events.LogAuditAsync("Vendedores", "Eliminar", "V_TA_VENDEDORES", vendedor.IdVendedor, $"Borró el vendedor {vendedor.IdVendedor} {vendedor.Nombre}.", new { vendedor.IdVendedor, vendedor.Nombre }, CancellationToken.None);
        }, ct);

    private static void Validar(VendedorMaestro v)
    {
        v.IdVendedor = (v.IdVendedor ?? string.Empty).Trim().ToUpperInvariant();
        v.Nombre = (v.Nombre ?? string.Empty).Trim();
        if (v.IdVendedor.Length is < 1 or > 4 || !v.IdVendedor.All(char.IsLetterOrDigit)) throw new InvalidOperationException("El código debe tener de 1 a 4 letras o números.");
        if (v.Nombre.Length is < 2 or > 100) throw new InvalidOperationException("El nombre debe tener entre 2 y 100 caracteres.");
        if (v.PorcVenta is < 0 or > 100 || v.PorcCobranza is < 0 or > 100) throw new InvalidOperationException("Los porcentajes deben estar entre 0 y 100.");
    }

    private async Task<T> EjecutarAsync<T>(string accion, Func<SqlConnection, Task<T>> operation, CancellationToken ct)
    {
        if (!TenantDataAccessGuard.TryGetAuthorizedSession(sessions, users, out _)) throw new InvalidOperationException("Ingresá en la base activa.");
        try
        {
            if (!await permissions.HasAccessAsync(PermissionKey, ct)) throw new InvalidOperationException("No tenés permiso para acceder a Vendedores.");
            await using var cn = new SqlConnection(sessions.GetConnectionString());
            await cn.OpenAsync(ct);
            return await operation(cn);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (AppUserFacingException) { throw; }
        catch (InvalidOperationException) { throw; }
        catch (Exception ex)
        {
            var code = await events.LogErrorAsync("Vendedores", accion, ex, "No se pudo completar la operación de vendedores.", ct: ct);
            throw new AppUserFacingException("No se pudo completar la operación de vendedores.", code, ex);
        }
    }
    private Task EjecutarAsync(string accion, Func<SqlConnection, Task> operation, CancellationToken ct)
        => EjecutarAsync<object?>(accion, async cn => { await operation(cn); return null; }, ct);
}
