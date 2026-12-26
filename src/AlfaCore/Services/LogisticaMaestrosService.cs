using AlfaCore.Common;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public interface ILogisticaMaestrosService
{
    Task<LogisticaListas> ListasAsync(bool choferes, CancellationToken ct = default);
    Task<IReadOnlyList<LogisticaOpcion>> BuscarProveedoresAsync(bool choferes, string texto, CancellationToken ct = default);
    Task<IReadOnlyList<ChoferDatos>> ChoferesAsync(CancellationToken ct = default);
    Task<string> GuardarChoferAsync(ChoferDatos chofer, bool nuevo, CancellationToken ct = default);
    Task EliminarChoferAsync(string codigo, CancellationToken ct = default);
    Task<IReadOnlyList<VehiculoDatos>> VehiculosAsync(CancellationToken ct = default);
    Task<string> GuardarVehiculoAsync(VehiculoDatos vehiculo, bool nuevo, CancellationToken ct = default);
    Task EliminarVehiculoAsync(string patente, CancellationToken ct = default);
}

/// <summary>
/// Maestros de la guía de carga: choferes (MA_CHOF.frm → MA_CHOFERES) y vehículos (MA_VEHIC.frm → MA_VEHICULOS). No son los de Carga de
/// viajes, que usa TA_CHOFERES. Igual que el legacy, cada vehículo tiene su centro de costo ('V' + ID) en TA_CCOSTO. A diferencia del
/// legacy, no deja borrar un chofer o un vehículo que ya está en alguna guía.
/// </summary>
public sealed class LogisticaMaestrosService(ISessionService sessions, IAppUserSessionService users, IPermissionService permissions, IAppEventService events)
    : LogisticaEjecutor(sessions, users, permissions, events), ILogisticaMaestrosService
{
    internal const string MenuChoferes = "D010180-CHOFERES";
    internal const string MenuVehiculos = "D010180-VEHICULOS";
    private static string Menu(bool choferes) => choferes ? MenuChoferes : MenuVehiculos;

    public Task<LogisticaListas> ListasAsync(bool choferes, CancellationToken ct = default) => EjecutarAsync(Menu(choferes), "Listas", async cn =>
    {
        async Task<IReadOnlyList<LogisticaOpcion>> Tabla(string tabla) => !await ExisteTablaAsync(cn, null, tabla, ct) ? [] :
            (await cn.QueryAsync<LogisticaOpcion>(Cmd($"SELECT LTRIM(RTRIM(CODIGO)) Codigo, LTRIM(RTRIM(ISNULL(DESCRIPCION,''))) Descripcion FROM dbo.{tabla} ORDER BY DESCRIPCION;", null, null, ct))).ToList();
        var listas = new LogisticaListas { TiposDocumento = await Tabla("TA_TIPODOCUMENTO"), TiposVehiculo = await Tabla("TA_TIPOVEHICULO"), Marcas = await Tabla("TA_MARCAVEHICULO") };
        var vehiculos = (await cn.QueryAsync<(string Patente, string Modelo, string Tipo)>(Cmd("SELECT LTRIM(RTRIM(PATENTE)), LTRIM(RTRIM(ISNULL(MODELO,''))), LTRIM(RTRIM(TIPO)) FROM dbo.MA_VEHICULOS ORDER BY PATENTE;", null, null, ct))).ToList();
        listas.Vehiculos = vehiculos.Select(v => new LogisticaOpcion(v.Patente, v.Modelo)).ToList();
        listas.Semis = vehiculos.Where(v => v.Tipo.Equals("S", StringComparison.OrdinalIgnoreCase)).Select(v => new LogisticaOpcion(v.Patente, v.Modelo)).ToList();
        if (choferes) listas.ProximoChofer = (await ProximoChoferAsync(cn, null, ct)).ToString();
        return listas;
    }, ct);

    public Task<IReadOnlyList<LogisticaOpcion>> BuscarProveedoresAsync(bool choferes, string texto, CancellationToken ct = default) => EjecutarAsync(Menu(choferes), "Buscar proveedores", async cn =>
        (IReadOnlyList<LogisticaOpcion>)(await cn.QueryAsync<LogisticaOpcion>(Cmd("""
            SELECT TOP (20) LTRIM(RTRIM(CODIGO)) Codigo, LTRIM(RTRIM(RAZON_SOCIAL)) Descripcion FROM dbo.VT_PROVEEDORES
            WHERE ISNULL(Dada_De_Baja,0) = 0 AND (CODIGO LIKE @codigo OR RAZON_SOCIAL LIKE @texto) ORDER BY RAZON_SOCIAL;
            """, new { codigo = texto.Trim() + "%", texto = $"%{texto.Trim().Replace(' ', '%')}%" }, null, ct))).ToList(), ct);

    private static async Task<string?> ProveedorAsync(SqlConnection cn, SqlTransaction tx, string cuenta, CancellationToken ct)
    {
        if (cuenta.Trim().Length == 0) return null;
        return await cn.ExecuteScalarAsync<string?>(Cmd("SELECT TOP (1) CODIGO FROM dbo.VT_PROVEEDORES WHERE LTRIM(RTRIM(CODIGO)) = @c;", new { c = cuenta.Trim() }, tx, ct))
            ?? throw Regla("El proveedor informado no existe.");
    }

    // ── Choferes ────────────────────────────────────────────────────────────────────────────────

    public Task<IReadOnlyList<ChoferDatos>> ChoferesAsync(CancellationToken ct = default) => EjecutarAsync(MenuChoferes, "Choferes", async cn =>
        (IReadOnlyList<ChoferDatos>)(await cn.QueryAsync<ChoferDatos>(Cmd("""
            SELECT LTRIM(RTRIM(c.CODIGO)) Codigo, LTRIM(RTRIM(c.APELLIDO)) Apellido, ISNULL(c.NOMBRES,'') Nombres, LTRIM(RTRIM(ISNULL(c.TIPO_DOC,''))) TipoDocumento, ISNULL(c.NRO_DOCUMENTO,'') Documento,
                   ISNULL(c.LIBRETA_SANITARIA,'') LibretaSanitaria, ISNULL(c.REGISTRO,'') Registro, c.VENCIMIENTO_REGISTRO VencimientoRegistro, ISNULL(c.SEGURO,'') Seguro, c.VENCIMIENTO_SEGURO VencimientoSeguro,
                   ISNULL(c.DOMICILIO,'') Domicilio, ISNULL(c.LOCALIDAD,'') Localidad, LTRIM(RTRIM(ISNULL(c.VEHICULO,''))) Vehiculo, LTRIM(RTRIM(ISNULL(c.CUENTAPROVEEDOR,''))) CuentaProveedor,
                   ISNULL(p.DESCRIPCION,'') ProveedorNombre, ISNULL(c.TEL_PARTICULAR,'') TelParticular, ISNULL(c.TEL_CELULAR,'') TelCelular, ISNULL(c.SKYCOP,'') Skycop, ISNULL(c.SAP,'') Sap,
                   ISNULL(c.MOVILINK,'') Movilink, c.ACTIVO Activo, c.DISPONIBLE Disponible
            FROM dbo.MA_CHOFERES c LEFT JOIN dbo.MA_CUENTAS p ON p.CODIGO = c.CUENTAPROVEEDOR ORDER BY c.APELLIDO, c.NOMBRES;
            """, null, null, ct))).ToList(), ct);

    /// <summary>Último código numérico + 1, que es el que sugiere el legacy.</summary>
    private static async Task<int> ProximoChoferAsync(SqlConnection cn, SqlTransaction? tx, CancellationToken ct) => 1 + await cn.ExecuteScalarAsync<int>(Cmd($"""
        SELECT ISNULL(MAX(CASE WHEN LTRIM(RTRIM(CODIGO)) NOT LIKE '%[^0-9]%' AND LTRIM(RTRIM(CODIGO)) <> '' THEN CONVERT(int, LTRIM(RTRIM(CODIGO))) END),0) FROM dbo.MA_CHOFERES{(tx is null ? "" : " WITH (UPDLOCK, HOLDLOCK)")};
        """, null, tx, ct));

    public Task<string> GuardarChoferAsync(ChoferDatos c, bool nuevo, CancellationToken ct = default) => EjecutarAsync(MenuChoferes, "Guardar chofer", async cn =>
    {
        if (c.Apellido.Trim().Length == 0) throw Regla("Cargá el apellido del chofer.");
        await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(ct);
        var codigo = c.Codigo.Trim();
        if (nuevo && codigo.Length == 0) codigo = (await ProximoChoferAsync(cn, tx, ct)).ToString();
        if (codigo.Length is 0 or > 4) throw Regla("El código del chofer tiene hasta 4 letras o números.");
        var existente = await cn.ExecuteScalarAsync<string?>(Cmd("SELECT CODIGO FROM dbo.MA_CHOFERES WITH (UPDLOCK, HOLDLOCK) WHERE LTRIM(RTRIM(CODIGO)) = @codigo;", new { codigo }, tx, ct));
        if (nuevo && existente is not null) throw Regla($"Ya existe el chofer {codigo}.");
        if (!nuevo && existente is null) throw Regla($"El chofer {codigo} ya no existe.");
        string? vehiculo = null, tipo = null;
        if (c.Vehiculo.Trim().Length > 0)
            vehiculo = await cn.ExecuteScalarAsync<string?>(Cmd("SELECT PATENTE FROM dbo.MA_VEHICULOS WHERE LTRIM(RTRIM(PATENTE)) = @v;", new { v = c.Vehiculo.Trim() }, tx, ct)) ?? throw Regla("El vehículo informado no existe.");
        if (c.TipoDocumento.Trim().Length > 0)
            tipo = await cn.ExecuteScalarAsync<string?>(Cmd("SELECT CODIGO FROM dbo.TA_TIPODOCUMENTO WHERE LTRIM(RTRIM(CODIGO)) = @t;", new { t = c.TipoDocumento.Trim() }, tx, ct)) ?? throw Regla("El tipo de documento no existe.");
        var p = new
        {
            codigo = existente ?? CodigoPk.Format(codigo, 4), apellido = Corto(c.Apellido, 50), nombres = Nulo(c.Nombres, 50), tipo, documento = Nulo(c.Documento, 15), libreta = Nulo(c.LibretaSanitaria, 20),
            registro = Nulo(c.Registro, 20), vtoRegistro = c.VencimientoRegistro?.Date, seguro = Nulo(c.Seguro, 20), vtoSeguro = c.VencimientoSeguro?.Date, domicilio = Nulo(c.Domicilio, 50),
            localidad = Nulo(c.Localidad, 50), vehiculo, proveedor = await ProveedorAsync(cn, tx, c.CuentaProveedor, ct), telParticular = Nulo(c.TelParticular, 50), telCelular = Nulo(c.TelCelular, 50),
            skycop = Nulo(c.Skycop, 50), sap = Nulo(c.Sap, 50), movilink = Nulo(c.Movilink, 50), c.Activo, c.Disponible
        };
        await cn.ExecuteAsync(Cmd(nuevo ? """
            INSERT INTO dbo.MA_CHOFERES (CODIGO, APELLIDO, NOMBRES, TIPO_DOC, NRO_DOCUMENTO, LIBRETA_SANITARIA, REGISTRO, VENCIMIENTO_REGISTRO, SEGURO, VENCIMIENTO_SEGURO, DOMICILIO, LOCALIDAD, VEHICULO,
                CUENTAPROVEEDOR, TEL_PARTICULAR, TEL_CELULAR, SKYCOP, SAP, MOVILINK, ACTIVO, DISPONIBLE)
            VALUES (@codigo, @apellido, @nombres, @tipo, @documento, @libreta, @registro, @vtoRegistro, @seguro, @vtoSeguro, @domicilio, @localidad, @vehiculo,
                @proveedor, @telParticular, @telCelular, @skycop, @sap, @movilink, @Activo, @Disponible);
            """ : """
            UPDATE dbo.MA_CHOFERES SET APELLIDO = @apellido, NOMBRES = @nombres, TIPO_DOC = @tipo, NRO_DOCUMENTO = @documento, LIBRETA_SANITARIA = @libreta, REGISTRO = @registro, VENCIMIENTO_REGISTRO = @vtoRegistro,
                SEGURO = @seguro, VENCIMIENTO_SEGURO = @vtoSeguro, DOMICILIO = @domicilio, LOCALIDAD = @localidad, VEHICULO = @vehiculo, CUENTAPROVEEDOR = @proveedor, TEL_PARTICULAR = @telParticular,
                TEL_CELULAR = @telCelular, SKYCOP = @skycop, SAP = @sap, MOVILINK = @movilink, ACTIVO = @Activo, DISPONIBLE = @Disponible
            WHERE CODIGO = @codigo;
            """, p, tx, ct));
        await tx.CommitAsync(ct);
        return codigo;
    }, ct);

    public Task EliminarChoferAsync(string codigo, CancellationToken ct = default) => EjecutarAsync(MenuChoferes, "Eliminar chofer", async cn =>
    {
        codigo = codigo.Trim();
        if (await cn.ExecuteScalarAsync<int>(Cmd("SELECT COUNT(*) FROM dbo.MV_VIAJES WHERE LTRIM(RTRIM(CHOFER)) = @codigo;", new { codigo }, null, ct)) is var n && n > 0)
            throw Regla($"El chofer está en {n} {(n == 1 ? "guía" : "guías")}: no se puede eliminar. Destildá «Activo» para que no se ofrezca más.");
        await cn.ExecuteAsync(Cmd("DELETE dbo.MA_CHOFERES WHERE LTRIM(RTRIM(CODIGO)) = @codigo;", new { codigo }, null, ct));
        return true;
    }, ct);

    // ── Vehículos ───────────────────────────────────────────────────────────────────────────────

    public Task<IReadOnlyList<VehiculoDatos>> VehiculosAsync(CancellationToken ct = default) => EjecutarAsync(MenuVehiculos, "Vehículos", async cn =>
        (IReadOnlyList<VehiculoDatos>)(await cn.QueryAsync<VehiculoDatos>(Cmd("""
            SELECT LTRIM(RTRIM(v.PATENTE)) Patente, LTRIM(RTRIM(ISNULL(v.TIPO_VEHICULO,''))) TipoVehiculo, LTRIM(RTRIM(ISNULL(v.MARCA_VEHICULO,''))) Marca, ISNULL(t.DESCRIPCION,'') TipoNombre, ISNULL(m.DESCRIPCION,'') MarcaNombre,
                   ISNULL(v.MODELO,'') Modelo, v.ANIO Anio, ISNULL(v.VTV,'') Vtv, v.VTO_VTV VencimientoVtv, ISNULL(v.C_VERDE,'') CedulaVerde, v.VTO_C_VERDE VencimientoCedulaVerde, ISNULL(v.SEGURO,'') Seguro,
                   v.VTO_SEGURO VencimientoSeguro, ISNULL(v.H_SUST_ALIM,'') HabilitacionAlimentos, UPPER(LTRIM(RTRIM(v.TIPO))) Tipo, LTRIM(RTRIM(ISNULL(v.SEMI_ASOCIADO,''))) SemiAsociado,
                   LTRIM(RTRIM(ISNULL(v.CUENTAPROVEEDOR,''))) CuentaProveedor, ISNULL(p.DESCRIPCION,'') ProveedorNombre, v.CARGA_LATERAL CargaLateral, v.CARGA_FRONTAL CargaFrontal,
                   v.CAP_KILOS CapKilos, v.CAP_M3 CapM3, v.CAP_PALLETS CapPallets, v.DISPONIBLE Disponible, v.FLOTA_BASE FlotaBase, v.PUBLICIDAD Publicidad
            FROM dbo.MA_VEHICULOS v LEFT JOIN dbo.TA_TIPOVEHICULO t ON t.CODIGO = v.TIPO_VEHICULO LEFT JOIN dbo.TA_MARCAVEHICULO m ON m.CODIGO = v.MARCA_VEHICULO
                 LEFT JOIN dbo.MA_CUENTAS p ON p.CODIGO = v.CUENTAPROVEEDOR ORDER BY v.PATENTE;
            """, null, null, ct))).ToList(), ct);

    /// <summary>Centro de costo del vehículo: 'V' y el ID a tres posiciones, alineado a la derecha ("V  1").</summary>
    internal static string CentroCosto(int id) => "V" + CodigoPk.Format(id.ToString(), 3);

    public Task<string> GuardarVehiculoAsync(VehiculoDatos v, bool nuevo, CancellationToken ct = default) => EjecutarAsync(MenuVehiculos, "Guardar vehículo", async cn =>
    {
        var patente = v.Patente.Trim().ToUpperInvariant();
        if (patente.Length is 0 or > 7) throw Regla("Cargá la patente (hasta 7 letras y números).");
        if (v.Tipo is not ("T" or "S" or "C")) throw Regla("Elegí si es tractor, semi o camión.");
        await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(ct);
        var existente = await cn.ExecuteScalarAsync<string?>(Cmd("SELECT PATENTE FROM dbo.MA_VEHICULOS WITH (UPDLOCK, HOLDLOCK) WHERE LTRIM(RTRIM(PATENTE)) = @patente;", new { patente }, tx, ct));
        if (nuevo && existente is not null) throw Regla($"Ya existe el vehículo {patente}.");
        if (!nuevo && existente is null) throw Regla($"El vehículo {patente} ya no existe.");
        var semi = v.SemiAsociado.Trim();
        if (semi.Length > 0)
        {
            if (semi.Equals(patente, StringComparison.OrdinalIgnoreCase)) throw Regla("El semi asociado no puede ser el mismo vehículo.");
            semi = await cn.ExecuteScalarAsync<string?>(Cmd("SELECT PATENTE FROM dbo.MA_VEHICULOS WHERE LTRIM(RTRIM(PATENTE)) = @semi AND UPPER(TIPO) = 'S';", new { semi }, tx, ct)) ?? throw Regla("El semi informado no existe.");
        }
        async Task<string?> Codigo(string tabla, string valor, string nombre) => valor.Trim().Length == 0 ? null
            : await cn.ExecuteScalarAsync<string?>(Cmd($"SELECT CODIGO FROM dbo.{tabla} WHERE LTRIM(RTRIM(CODIGO)) = @c;", new { c = valor.Trim() }, tx, ct)) ?? throw Regla($"{nombre} no existe.");
        var columnas = await ColumnasAsync(cn, tx, "MA_VEHICULOS", ct);
        // En bases viejas ID no existe (sin ID no hay centro de costo del vehículo).
        var conId = columnas.Contains("ID");
        var valores = new Dictionary<string, object?>
        {
            ["TIPO_VEHICULO"] = await Codigo("TA_TIPOVEHICULO", v.TipoVehiculo, "El tipo de vehículo"), ["MARCA_VEHICULO"] = await Codigo("TA_MARCAVEHICULO", v.Marca, "La marca"),
            ["MODELO"] = Nulo(v.Modelo, 50), ["ANIO"] = v.Anio, ["VTV"] = Nulo(v.Vtv, 50), ["VTO_VTV"] = v.VencimientoVtv?.Date, ["C_VERDE"] = Nulo(v.CedulaVerde, 50),
            ["VTO_C_VERDE"] = v.VencimientoCedulaVerde?.Date, ["SEGURO"] = Nulo(v.Seguro, 50), ["VTO_SEGURO"] = v.VencimientoSeguro?.Date, ["H_SUST_ALIM"] = Nulo(v.HabilitacionAlimentos, 50),
            ["CARGA_LATERAL"] = v.CargaLateral, ["CARGA_FRONTAL"] = v.CargaFrontal, ["CAP_PALLETS"] = v.CapPallets, ["CAP_KILOS"] = v.CapKilos, ["CAP_M3"] = v.CapM3, ["TIPO"] = v.Tipo,
            ["SEMI_ASOCIADO"] = Nulo(semi, 7), ["DISPONIBLE"] = v.Disponible, ["FLOTA_BASE"] = v.FlotaBase, ["PUBLICIDAD"] = v.Publicidad,
            ["CUENTAPROVEEDOR"] = await ProveedorAsync(cn, tx, v.CuentaProveedor, ct)
        };
        var p = new DynamicParameters();
        p.Add("patente", existente ?? patente);
        foreach (var (columna, valor) in valores) p.Add(columna, valor);
        int? id = null;
        if (conId)
        {
            id = nuevo ? null : await cn.ExecuteScalarAsync<int?>(Cmd("SELECT ID FROM dbo.MA_VEHICULOS WHERE PATENTE = @existente;", new { existente }, tx, ct));
            var identidad = await cn.ExecuteScalarAsync<int>(Cmd("SELECT ISNULL(COLUMNPROPERTY(OBJECT_ID(N'dbo.MA_VEHICULOS'), N'ID', 'IsIdentity'),0);", null, tx, ct)) == 1;
            if (id is null && !identidad)
            {
                id = 1 + await cn.ExecuteScalarAsync<int>(Cmd("SELECT ISNULL(MAX(ID),0) FROM dbo.MA_VEHICULOS WITH (UPDLOCK, HOLDLOCK);", null, tx, ct));
                valores["ID"] = id; p.Add("ID", id);
            }
        }
        await cn.ExecuteAsync(Cmd(nuevo
            ? $"INSERT INTO dbo.MA_VEHICULOS (PATENTE, {string.Join(", ", valores.Keys)}) VALUES (@patente, {string.Join(", ", valores.Keys.Select(k => "@" + k))});"
            : $"UPDATE dbo.MA_VEHICULOS SET {string.Join(", ", valores.Keys.Select(k => $"{k} = @{k}"))} WHERE PATENTE = @patente;", p, tx, ct));
        if (conId) id ??= await cn.ExecuteScalarAsync<int?>(Cmd("SELECT ID FROM dbo.MA_VEHICULOS WHERE PATENTE = @p;", new { p = existente ?? patente }, tx, ct));
        if (id is { } i) await CentroDeCostoAsync(cn, tx, CentroCosto(i), patente, ct);
        await tx.CommitAsync(ct);
        return patente;
    }, ct);

    /// <summary>El centro de costo del vehículo y su asignación a las cuentas de CUENTAS_VEHICULOS_&lt;base&gt;, como MA_VEHIC.</summary>
    private static async Task CentroDeCostoAsync(SqlConnection cn, SqlTransaction tx, string centro, string patente, CancellationToken ct)
    {
        if (!await ExisteTablaAsync(cn, tx, "TA_CCOSTO", ct)) return;
        await cn.ExecuteAsync(Cmd("IF NOT EXISTS (SELECT 1 FROM dbo.TA_CCOSTO WHERE CODIGO = @centro) INSERT INTO dbo.TA_CCOSTO (CODIGO, DESCRIPCION, FechaHora_Grabacion) VALUES (@centro, @patente, GETDATE());",
            new { centro, patente }, tx, ct));
        if (!(await ColumnasAsync(cn, tx, "TA_CONFIGURACION", ct)).Contains("ValorAux") || !await ExisteTablaAsync(cn, tx, "MA_CUENTASCCOSTO", ct)) return;
        var cuentas = await cn.ExecuteScalarAsync<string?>(Cmd("SELECT TOP (1) CONVERT(nvarchar(max), ValorAux) FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = UPPER(N'CUENTAS_VEHICULOS_' + DB_NAME());", null, tx, ct));
        foreach (var cuenta in (cuentas ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct())
            await cn.ExecuteAsync(Cmd("""
                IF EXISTS (SELECT 1 FROM dbo.MA_CUENTAS WHERE CODIGO = @cuenta) AND NOT EXISTS (SELECT 1 FROM dbo.MA_CUENTASCCOSTO WHERE CODIGO = @cuenta AND CCOSTO = @centro)
                    INSERT INTO dbo.MA_CUENTASCCOSTO (CODIGO, CCOSTO, PORCENTAJE, FechaHora_Grabacion) VALUES (@cuenta, @centro, 0, GETDATE());
                """, new { cuenta, centro }, tx, ct));
    }

    public Task EliminarVehiculoAsync(string patente, CancellationToken ct = default) => EjecutarAsync(MenuVehiculos, "Eliminar vehículo", async cn =>
    {
        patente = patente.Trim();
        await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(ct);
        if (await cn.ExecuteScalarAsync<int>(Cmd("SELECT COUNT(*) FROM dbo.MV_VIAJES WHERE LTRIM(RTRIM(VEHICULO)) = @patente;", new { patente }, tx, ct)) is var n && n > 0)
            throw Regla($"El vehículo está en {n} {(n == 1 ? "guía" : "guías")}: no se puede eliminar.");
        if (await cn.ExecuteScalarAsync<string?>(Cmd("SELECT TOP (1) LTRIM(RTRIM(APELLIDO)) FROM dbo.MA_CHOFERES WHERE LTRIM(RTRIM(VEHICULO)) = @patente;", new { patente }, tx, ct)) is { } chofer)
            throw Regla($"El vehículo está asignado al chofer {chofer}. Cambiáselo antes de eliminarlo.");
        int? id = (await ColumnasAsync(cn, tx, "MA_VEHICULOS", ct)).Contains("ID")
            ? await cn.ExecuteScalarAsync<int?>(Cmd("SELECT ID FROM dbo.MA_VEHICULOS WHERE LTRIM(RTRIM(PATENTE)) = @patente;", new { patente }, tx, ct)) : null;
        await cn.ExecuteAsync(Cmd("DELETE dbo.MA_VEHICULOS WHERE LTRIM(RTRIM(PATENTE)) = @patente;", new { patente }, tx, ct));
        // El centro de costo se borra solo si no tiene movimientos.
        if (id is { } i && await ExisteTablaAsync(cn, tx, "TA_CCOSTO", ct) && await ExisteTablaAsync(cn, tx, "MV_ASIENTOSCCOSTO", ct))
            await cn.ExecuteAsync(Cmd("""
                IF NOT EXISTS (SELECT 1 FROM dbo.MV_ASIENTOSCCOSTO WHERE CCOSTO = @centro)
                BEGIN
                    IF OBJECT_ID(N'dbo.MA_CUENTASCCOSTO') IS NOT NULL DELETE dbo.MA_CUENTASCCOSTO WHERE CCOSTO = @centro;
                    DELETE dbo.TA_CCOSTO WHERE CODIGO = @centro;
                END
                """, new { centro = CentroCosto(i) }, tx, ct));
        await tx.CommitAsync(ct);
        return true;
    }, ct);
}
