using System.Data;
using AlfaCore.Common;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public interface IMotivosImputacionService
{
    Task<MotivoImputacionContexto> ContextoAsync(MotivoImputacionTipo tipo, CancellationToken ct = default);
    Task<MotivoImputacion> ObtenerAsync(MotivoImputacionTipo tipo, string codigo, CancellationToken ct = default);
    Task GuardarAsync(MotivoImputacionTipo tipo, MotivoImputacion motivo, bool nuevo, CancellationToken ct = default);
    Task EliminarAsync(MotivoImputacionTipo tipo, string codigo, CancellationToken ct = default);
}

/// <summary>
/// «Tabla de Motivos de Compra / de Venta» del legacy (V_TA_IMPUTCtas, TAImput.frm): el motivo (código y descripción) y un juego
/// de cuentas contables por omisión. Como el legacy, las cuentas se graban repetidas en V_TA_INPUT_* una fila por cada condición
/// de IVA de TA_CONDIVA, y Repuestos / Servicios / Otros llevan la cuenta principal (compatibilidad con versiones anteriores).
/// </summary>
public sealed class MotivosImputacionService(ISessionService sessions, IAppUserSessionService users, IPermissionService permissions,
    IAppEventService events) : IMotivosImputacionService
{
    /// <summary>Claves del menú del legacy: Tabla de Motivos de Venta / de Compra.</summary>
    public const string PermisoVentas = "D010320", PermisoCompras = "D010330";

    private const string GrupoFacturas = "Facturas, créditos y débitos";

    private static readonly IReadOnlyList<MotivoImputacionCampo> CamposCompras =
    [
        new("C_CFI_CTACPRA", "Cuenta de compras a imputar por omisión", GrupoFacturas),
        new("C_CFI_DESCUENTO", "Descuentos obtenidos", GrupoFacturas),
        new("C_CFI_IMPINT", "Impuestos internos", GrupoFacturas),
        new("C_CFI_IMPITC", "Impuestos ITC", GrupoFacturas),
        new("CFI_IVARI", "Cuenta de IVA", GrupoFacturas),
        new("C_CFI_PERCIVA", "Percepción IVA", GrupoFacturas),
        new("C_CFI_PERCIB", "Percepción Ingresos Brutos", GrupoFacturas),
        new("C_CFI_PERCGAN", "Percepción Ganancias", GrupoFacturas),
        new("CFI_IVARNI", "IVA recargo", GrupoFacturas),
        new("CFI_IVARI1", "Cuenta de IVA (adicional 1)", GrupoFacturas),
        new("CFI_IVARI2", "Cuenta de IVA (adicional 2)", GrupoFacturas),
        new("PG_DESCUENTO", "Descuentos obtenidos", "Pagos y órdenes de pago"),
        new("PG_RETIVA", "Retención IVA", "Pagos y órdenes de pago"),
        new("PG_RETIB", "Retención Ingresos Brutos", "Pagos y órdenes de pago"),
        new("PG_RETGAN", "Retención Ganancias", "Pagos y órdenes de pago"),
    ];

    private static readonly IReadOnlyList<MotivoImputacionCampo> CamposVentas =
    [
        new("V_DFI_CTAVTA", "Cuenta de ventas a imputar por omisión", GrupoFacturas),
        new("V_DFI_DESCUENTO", "Descuentos otorgados", GrupoFacturas),
        new("V_DFI_IMPINT", "Impuestos internos", GrupoFacturas),
        new("V_DFI_IMPITC", "Impuestos ITC", GrupoFacturas),
        new("DFI_IVARI", "Cuenta de IVA", GrupoFacturas),
        new("V_DFI_PERCIVA", "Percepción IVA", GrupoFacturas),
        new("V_DFI_PERCIB", "Percepción Ingresos Brutos", GrupoFacturas),
        new("V_DFI_PERCGAN", "Percepción Ganancias", GrupoFacturas),
        new("DFI_IVARNI", "IVA recargo", GrupoFacturas),
        new("COSTO_MERCADERIA", "Costo de mercadería vendida", GrupoFacturas),
        new("CB_DESCUENTO", "Descuentos otorgados", "Cobranzas"),
        new("CB_RETIVA", "Retención IVA", "Cobranzas"),
        new("CB_RETIB", "Retención Ingresos Brutos", "Cobranzas"),
        new("CB_RETGAN", "Retención Ganancias", "Cobranzas"),
    ];

    private sealed record Def(string TablaMotivo, string TablaInput, string Columna, string Permiso, string Nombre, IReadOnlyList<MotivoImputacionCampo> Campos)
    {
        public string Principal => Campos[0].Columna;
    }

    private static Def Definicion(MotivoImputacionTipo tipo) => tipo == MotivoImputacionTipo.Compras
        ? new("V_TA_MotivoCpra", "V_TA_INPUT_COMPRAS", "IdMotivoCpra", PermisoCompras, "motivo de compra", CamposCompras)
        : new("V_TA_MotivoVta", "V_TA_INPUT_VENTAS", "IdMotivoVta", PermisoVentas, "motivo de venta", CamposVentas);

    public Task<MotivoImputacionContexto> ContextoAsync(MotivoImputacionTipo tipo, CancellationToken ct = default)
        => EjecutarAsync(tipo, "Contexto", async (cn, d) =>
        {
            var campos = await CamposExistentesAsync(cn, null, d, ct);
            var motivos = (await cn.QueryAsync<MotivoImputacionItem>(new CommandDefinition($"""
                SELECT LTRIM(RTRIM(m.{d.Columna})) Codigo, LTRIM(RTRIM(ISNULL(m.Descripcion,''))) Descripcion,
                       ISNULL((SELECT TOP (1) LTRIM(RTRIM(ISNULL(i.{d.Principal},''))) FROM dbo.{d.TablaInput} i
                               WHERE LTRIM(RTRIM(i.{d.Columna}))=LTRIM(RTRIM(m.{d.Columna})) ORDER BY i.CondIva),'') CuentaPrincipal
                FROM dbo.{d.TablaMotivo} m WHERE ISNULL(LTRIM(RTRIM(m.{d.Columna})),'')<>''
                ORDER BY CASE WHEN ISNUMERIC(LTRIM(RTRIM(m.{d.Columna})))=1 THEN 0 ELSE 1 END, LEN(LTRIM(RTRIM(m.{d.Columna}))), LTRIM(RTRIM(m.{d.Columna}));
                """, cancellationToken: ct))).ToList();
            var cuentas = (await cn.QueryAsync<(string Codigo, string Descripcion)>(new CommandDefinition("""
                SELECT LTRIM(RTRIM(c.CODIGO)), LTRIM(RTRIM(ISNULL(c.DESCRIPCION,''))) FROM dbo.MA_CUENTAS c
                WHERE ISNULL(c.TITULO,0)=0 AND ISNULL(c.Dada_De_Baja,0)=0
                  AND NOT EXISTS(SELECT 1 FROM dbo.VT_CLIENTES x WHERE x.CODIGO=c.CODIGO)
                  AND NOT EXISTS(SELECT 1 FROM dbo.VT_PROVEEDORES x WHERE x.CODIGO=c.CODIGO)
                ORDER BY c.CODIGO;
                """, cancellationToken: ct))).Select(c => new AsientoCuenta(c.Codigo, c.Descripcion, "", false)).ToList();
            // Como el legacy (BuscaMaximo + 1): el mayor código numérico más uno.
            var maximo = motivos.Select(m => int.TryParse(m.Codigo, out var n) ? n : 0).DefaultIfEmpty(0).Max();
            return new MotivoImputacionContexto { Motivos = motivos, Campos = campos, Cuentas = cuentas, CodigoSugerido = (maximo + 1).ToString() };
        }, ct);

    public Task<MotivoImputacion> ObtenerAsync(MotivoImputacionTipo tipo, string codigo, CancellationToken ct = default)
        => EjecutarAsync(tipo, "Obtener", async (cn, d) =>
        {
            var motivo = await cn.QueryFirstOrDefaultAsync<MotivoImputacion>(new CommandDefinition($"""
                SELECT LTRIM(RTRIM({d.Columna})) Codigo, LTRIM(RTRIM(ISNULL(Descripcion,''))) Descripcion
                FROM dbo.{d.TablaMotivo} WHERE LTRIM(RTRIM({d.Columna}))=@c;
                """, new { c = (codigo ?? "").Trim() }, cancellationToken: ct)) ?? throw new InvalidOperationException($"El {d.Nombre} ya no existe.");
            var campos = await CamposExistentesAsync(cn, null, d, ct);
            // Primera fila por condición de IVA (todas llevan las mismas cuentas cuando se graban desde acá o desde el legacy).
            var fila = (await cn.QueryAsync(new CommandDefinition($"""
                SELECT TOP (1) {string.Join(", ", campos.Select(c => $"LTRIM(RTRIM(ISNULL([{c.Columna}],''))) [{c.Columna}]"))}, LTRIM(RTRIM(ISNULL(Repuestos,''))) [__Repuestos]
                FROM dbo.{d.TablaInput} WHERE LTRIM(RTRIM({d.Columna}))=@c ORDER BY CondIva;
                """, new { c = motivo.Codigo }, cancellationToken: ct))).FirstOrDefault() as IDictionary<string, object?>;
            foreach (var c in campos)
                motivo.Cuentas[c.Columna] = fila?.TryGetValue(c.Columna, out var v) == true ? Convert.ToString(v) ?? "" : "";
            // Datos viejos con la cuenta principal solo en Repuestos (el legacy la toma de ahí).
            if (motivo.Cuentas.GetValueOrDefault(d.Principal, "").Length == 0 && fila?.TryGetValue("__Repuestos", out var r) == true)
                motivo.Cuentas[d.Principal] = Convert.ToString(r) ?? "";
            return motivo;
        }, ct);

    public Task GuardarAsync(MotivoImputacionTipo tipo, MotivoImputacion motivo, bool nuevo, CancellationToken ct = default)
        => EjecutarAsync<object?>(tipo, "Guardar", async (cn, d) =>
        {
            ArgumentNullException.ThrowIfNull(motivo);
            var codigo = (motivo.Codigo ?? "").Trim().ToUpperInvariant();
            var descripcion = (motivo.Descripcion ?? "").Trim();
            if (codigo.Length is < 1 or > 4 || !codigo.All(char.IsLetterOrDigit)) throw new InvalidOperationException("El código debe tener de 1 a 4 letras o números.");
            if (descripcion.Length is < 1 or > 50) throw new InvalidOperationException("La descripción es obligatoria (hasta 50 caracteres).");

            using var tx = cn.BeginTransaction(IsolationLevel.Serializable);
            var campos = await CamposExistentesAsync(cn, tx, d, ct);
            var cuentas = campos.ToDictionary(c => c.Columna, c => (motivo.Cuentas.GetValueOrDefault(c.Columna) ?? "").Trim(), StringComparer.OrdinalIgnoreCase);
            if (cuentas[d.Principal].Length == 0) throw new InvalidOperationException($"Elegí la {campos[0].Etiqueta.ToLowerInvariant()}.");
            foreach (var c in campos.Where(c => cuentas[c.Columna].Length > 0))
                if (await cn.ExecuteScalarAsync<int>(new CommandDefinition(
                        "SELECT COUNT(*) FROM dbo.MA_CUENTAS WHERE LTRIM(RTRIM(CODIGO))=@c AND ISNULL(TITULO,0)=0 AND ISNULL(Dada_De_Baja,0)=0;",
                        new { c = cuentas[c.Columna] }, tx, cancellationToken: ct)) == 0)
                    throw new InvalidOperationException($"{c.Etiqueta} ({c.Grupo}): la cuenta {cuentas[c.Columna]} no existe o no es imputable.");

            var codigoPk = CodigoPk.Format(codigo, 4);
            var existe = await cn.ExecuteScalarAsync<int>(new CommandDefinition(
                $"SELECT COUNT(*) FROM dbo.{d.TablaMotivo} WITH (UPDLOCK, HOLDLOCK) WHERE LTRIM(RTRIM({d.Columna}))=@c;", new { c = codigo }, tx, cancellationToken: ct)) > 0;
            if (nuevo && existe) throw new InvalidOperationException($"Ya existe el {d.Nombre} {codigo}.");
            if (!nuevo && !existe) throw new InvalidOperationException($"El {d.Nombre} ya no existe.");
            if (nuevo)
                await cn.ExecuteAsync(new CommandDefinition($"INSERT INTO dbo.{d.TablaMotivo} ({d.Columna}, Descripcion) VALUES (@codigoPk, @descripcion);",
                    new { codigoPk, descripcion }, tx, cancellationToken: ct));
            else
                await cn.ExecuteAsync(new CommandDefinition($"UPDATE dbo.{d.TablaMotivo} SET Descripcion=@descripcion WHERE LTRIM(RTRIM({d.Columna}))=@codigo;",
                    new { codigo, descripcion }, tx, cancellationToken: ct));

            // Como el legacy: se borran las filas del motivo y se graba una por cada condición de IVA, todas con las mismas cuentas.
            var codigoInput = nuevo ? codigoPk : await cn.QuerySingleAsync<string>(new CommandDefinition(
                $"SELECT TOP (1) {d.Columna} FROM dbo.{d.TablaMotivo} WHERE LTRIM(RTRIM({d.Columna}))=@codigo;", new { codigo }, tx, cancellationToken: ct));
            await cn.ExecuteAsync(new CommandDefinition($"DELETE FROM dbo.{d.TablaInput} WHERE LTRIM(RTRIM({d.Columna}))=@codigo;", new { codigo }, tx, cancellationToken: ct));
            var p = new DynamicParameters();
            p.Add("motivo", codigoInput);
            foreach (var (c, i) in campos.Select((c, i) => (c, i))) p.Add($"p{i}", cuentas[c.Columna].Length == 0 ? null : cuentas[c.Columna]);
            p.Add("principal", cuentas[d.Principal]);
            var columnas = string.Join(", ", campos.Select(c => $"[{c.Columna}]"));
            var valores = string.Join(", ", campos.Select((_, i) => $"@p{i}"));
            await cn.ExecuteAsync(new CommandDefinition($"""
                INSERT INTO dbo.{d.TablaInput} ({d.Columna}, CondIva, Repuestos, Servicios, Otros, {columnas})
                SELECT @motivo, c.CODIGO, @principal, @principal, @principal, {valores}
                FROM dbo.TA_CONDIVA c WHERE ISNULL(LTRIM(RTRIM(c.CODIGO)),'')<>'';
                """, p, tx, cancellationToken: ct));
            tx.Commit();

            await events.LogAuditAsync("MotivosImputacion", nuevo ? "Alta" : "Modificacion", d.TablaMotivo, codigo,
                $"{(nuevo ? "Agregó" : "Modificó")} el {d.Nombre} {codigo} {descripcion}.", new { codigo, descripcion, cuentas }, CancellationToken.None);
            return null;
        }, ct);

    public Task EliminarAsync(MotivoImputacionTipo tipo, string codigo, CancellationToken ct = default)
        => EjecutarAsync<object?>(tipo, "Eliminar", async (cn, d) =>
        {
            var c = (codigo ?? "").Trim();
            if (c.Length == 0) throw new InvalidOperationException($"Falta indicar qué {d.Nombre} borrar.");
            // Proveedores / clientes que lo tienen asignado (MA_CUENTASADIC no tiene FK al motivo).
            var cuentas = await cn.ExecuteScalarAsync<int>(new CommandDefinition(
                $"SELECT COUNT(*) FROM dbo.MA_CUENTASADIC WHERE LTRIM(RTRIM(ISNULL({d.Columna},'')))=@c;", new { c }, cancellationToken: ct));
            if (cuentas > 0)
                throw new InvalidOperationException($"No se puede borrar: lo usan {cuentas} {(tipo == MotivoImputacionTipo.Compras ? "proveedores" : "clientes")}.");
            using var tx = cn.BeginTransaction();
            try
            {
                await cn.ExecuteAsync(new CommandDefinition($"DELETE FROM dbo.{d.TablaInput} WHERE LTRIM(RTRIM({d.Columna}))=@c;", new { c }, tx, cancellationToken: ct));
                if (await cn.ExecuteAsync(new CommandDefinition($"DELETE FROM dbo.{d.TablaMotivo} WHERE LTRIM(RTRIM({d.Columna}))=@c;", new { c }, tx, cancellationToken: ct)) == 0)
                    throw new InvalidOperationException($"El {d.Nombre} ya no existe.");
                tx.Commit();
            }
            catch (SqlException ex) when (ex.Number == 547)
            {
                throw new InvalidOperationException("No se puede borrar: hay comprobantes cargados con este motivo.");
            }
            await events.LogAuditAsync("MotivosImputacion", "Eliminar", d.TablaMotivo, c, $"Borró el {d.Nombre} {c}.", new { codigo = c }, CancellationToken.None);
            return null;
        }, ct);

    /// <summary>Los campos del legacy que existen en esta base (en las viejas faltan, por ejemplo, ITC o las cuentas de IVA adicionales).</summary>
    private static async Task<IReadOnlyList<MotivoImputacionCampo>> CamposExistentesAsync(SqlConnection cn, SqlTransaction? tx, Def d, CancellationToken ct)
    {
        var existentes = (await cn.QueryAsync<string>(new CommandDefinition(
            "SELECT COLUMN_NAME FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA='dbo' AND TABLE_NAME=@t;", new { t = d.TablaInput }, tx, cancellationToken: ct)))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return d.Campos.Where(c => existentes.Contains(c.Columna)).ToList();
    }

    private async Task<T> EjecutarAsync<T>(MotivoImputacionTipo tipo, string accion, Func<SqlConnection, Def, Task<T>> operacion, CancellationToken ct)
    {
        var d = Definicion(tipo);
        if (!TenantDataAccessGuard.TryGetAuthorizedSession(sessions, users, out _)) throw new InvalidOperationException("Ingresá en la base activa.");
        try
        {
            if (!await permissions.HasAccessAsync(d.Permiso, ct))
                throw new InvalidOperationException($"No tenés permiso para la tabla de {(tipo == MotivoImputacionTipo.Compras ? "motivos de compra" : "motivos de venta")}.");
            await using var cn = new SqlConnection(sessions.GetConnectionString());
            await cn.OpenAsync(ct);
            return await operacion(cn, d);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (AppUserFacingException) { throw; }
        catch (InvalidOperationException) { throw; }
        catch (Exception ex)
        {
            var codigo = await events.LogErrorAsync("MotivosImputacion", accion, ex, $"No se pudo completar la operación con la tabla de {d.Nombre}s.", ct: ct);
            throw new AppUserFacingException($"No se pudo completar la operación con la tabla de {d.Nombre}s.", codigo, ex);
        }
    }
}
