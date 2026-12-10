using System.Globalization;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

/// <summary>
/// «Ajustar redondeos» de Sumas y saldos: a cada asiento del período que no balancea por una diferencia dentro de la
/// tolerancia (TA_CONFIGURACION ToleranciaRedondeo, por defecto $1) le agrega una línea por la diferencia en la cuenta de
/// redondeo (CuentaRedondeoAsientos, si no está CompraCuentaRedondeo; la misma que usan ventas y compras del legacy).
/// Las diferencias mayores no se tocan: hay que revisar el comprobante. Respeta el ejercicio cerrado, la fecha operativa
/// y el libro diario rubricado; cada asiento va en su propia transacción (si el trigger rechaza uno, siguen los demás).
/// </summary>
public sealed partial class ContabilidadReportesService
{
    private sealed record ConfigRedondeo(string? Cuenta, decimal Tolerancia);

    private sealed class AsientoARedondear
    {
        public string Periodo { get; set; } = "";
        public int Mes { get; set; }
        public int Agrupa { get; set; }          // 0 = se agrupa por comprobante; si no, número de asiento
        public int NumeroAsiento { get; set; }   // asiento al que se agrega la línea
        public string TipoReg { get; set; } = "";
        public string Tc { get; set; } = "";
        public string Sucursal { get; set; } = "";
        public string Numero { get; set; } = "";
        public string Letra { get; set; } = "";
        public DateTime Fecha { get; set; }
        public decimal Diferencia { get; set; }
    }

    private static async Task<ConfigRedondeo> ConfigRedondeoAsync(SqlConnection cn, CancellationToken ct)
    {
        var cfg = (await cn.QueryAsync<(string Clave, string Valor)>(new CommandDefinition("""
            SELECT UPPER(LTRIM(RTRIM(CLAVE))), LTRIM(RTRIM(ISNULL(VALOR,''))) FROM dbo.TA_CONFIGURACION
            WHERE UPPER(LTRIM(RTRIM(CLAVE))) IN ('CUENTAREDONDEOASIENTOS','COMPRACUENTAREDONDEO','TOLERANCIAREDONDEO');
            """, cancellationToken: ct))).GroupBy(x => x.Clave).ToDictionary(g => g.Key, g => g.First().Valor);
        var cuenta = new[] { "CUENTAREDONDEOASIENTOS", "COMPRACUENTAREDONDEO" }.Select(k => cfg.GetValueOrDefault(k, "")).FirstOrDefault(v => v.Length > 0);
        if (cuenta is not null && await cn.ExecuteScalarAsync<int>(new CommandDefinition(
                "SELECT COUNT(*) FROM dbo.MA_CUENTAS WHERE LTRIM(RTRIM(CODIGO)) = @Cuenta AND ISNULL(TITULO,0) = 0;", new { Cuenta = cuenta }, cancellationToken: ct)) == 0)
            cuenta = null;
        var tolerancia = decimal.TryParse(cfg.GetValueOrDefault("TOLERANCIAREDONDEO", "").Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var t) && t > 0 ? t : 1m;
        return new ConfigRedondeo(cuenta, tolerancia);
    }

    private async Task<bool> PuedeModificarAsientosAsync(SqlConnection cn, CancellationToken ct)
        => await permissions.HasAccessAsync(AsientosService.MenuAsientos, ct)
           && await cn.ExecuteScalarAsync<bool>(new CommandDefinition("""
               SELECT TOP (1) CONVERT(bit, CASE WHEN ISNULL(AstModificar,0) <> 0 OR ISNULL(Administrador,0) <> 0 THEN 1 ELSE 0 END)
               FROM dbo.TA_USUARIOS WHERE UPPER(LTRIM(RTRIM(NOMBRE))) = UPPER(@Usuario);
               """, new { Usuario = users.GetCurrentUserName() }, cancellationToken: ct));

    public Task<AjusteRedondeoResultado> AjustarRedondeosAsync(ContabilidadFiltro filtro, CancellationToken ct = default)
        => EjecutarAsync(MenuSumasSaldos, "AjustarRedondeos", async cn =>
        {
            if (!await PuedeModificarAsientosAsync(cn, ct))
                throw new ReglaContableException("Tu usuario no tiene permiso para modificar asientos (Carga de asientos).");
            var cfg = await ConfigRedondeoAsync(cn, ct);
            if (cfg.Cuenta is null)
                throw new ReglaContableException("No está configurada la cuenta de redondeo (CuentaRedondeoAsientos o CompraCuentaRedondeo) o es una cuenta título.");
            var (ejercicio, p, where) = await PrepararAsync(cn, filtro, ct);
            if (ejercicio.Cerrado) throw new ReglaContableException("El ejercicio está cerrado: no se pueden modificar sus asientos.");

            var candidatos = (await cn.QueryAsync<AsientoARedondear>(new CommandDefinition($"""
                SELECT a.PERIODO Periodo, CONVERT(int,a.MES_OPERATIVO) Mes,
                       CONVERT(int, CASE WHEN {EsComprobanteContableSql} THEN 0 ELSE a.[NUMERO ASIENTO] END) Agrupa,
                       CONVERT(int,COALESCE(MAX(CASE WHEN LTRIM(RTRIM(ISNULL(a.CABCUENTA,''))) <> '' THEN a.[NUMERO ASIENTO] END),MAX(a.[NUMERO ASIENTO]))) NumeroAsiento,
                       a.TIPO_REG TipoReg, a.TC Tc, a.SUCURSAL Sucursal, a.NUMERO Numero, a.LETRA Letra, MIN(a.FECHA) Fecha,
                       SUM(CASE WHEN a.[DEBE-HABER] = 'D' THEN a.IMPORTE ELSE -a.IMPORTE END) Diferencia
                FROM dbo.MV_ASIENTOS a WHERE {where} AND a.FECHA >= @Desde
                GROUP BY a.PERIODO, a.MES_OPERATIVO, CASE WHEN {EsComprobanteContableSql} THEN 0 ELSE a.[NUMERO ASIENTO] END, a.TIPO_REG, a.TC, a.SUCURSAL, a.NUMERO, a.LETRA
                HAVING ABS(SUM(CASE WHEN a.[DEBE-HABER] = 'D' THEN a.IMPORTE ELSE -a.IMPORTE END)) >= 0.005;
                """, p, commandTimeout: 120, cancellationToken: ct))).ToList();

            var fechas = (await cn.QueryAsync<(string Clave, string Valor)>(new CommandDefinition("""
                SELECT UPPER(LTRIM(RTRIM(CLAVE))), LTRIM(RTRIM(ISNULL(VALOR,''))) FROM dbo.TA_CONFIGURACION
                WHERE UPPER(LTRIM(RTRIM(CLAVE))) IN ('FECHAOPERDESDE','FECHAOPERHASTA');
                """, cancellationToken: ct))).GroupBy(x => x.Clave).ToDictionary(g => g.Key, g => g.First().Valor);
            DateTime? F(string k) => DateTime.TryParseExact(fechas.GetValueOrDefault(k, ""), ["dd/MM/yyyy", "d/M/yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.Date : null;
            var operDesde = F("FECHAOPERDESDE");
            var operHasta = F("FECHAOPERHASTA");
            var rubricados = (await cn.QueryAsync<string>(new CommandDefinition("""
                IF OBJECT_ID(N'dbo.TA_ARCHIVOLEGAL', N'U') IS NULL SELECT TOP 0 N'' ELSE SELECT DISTINCT LTRIM(RTRIM(PERIODO)) FROM dbo.TA_ARCHIVOLEGAL WHERE LTRIM(RTRIM(TIPO)) = 'DG';
                """, cancellationToken: ct))).ToHashSet(StringComparer.Ordinal);

            var usuario = users.GetCurrentUserName() ?? "AlfaCore";
            usuario = usuario.Length > 50 ? usuario[..50] : usuario;
            int ajustados = 0, fueraTolerancia = 0, fueraFecha = 0;
            decimal total = 0;
            var rechazados = new List<string>();
            foreach (var c in candidatos.OrderBy(c => c.Fecha))
            {
                if (Math.Abs(c.Diferencia) > cfg.Tolerancia) { fueraTolerancia++; continue; }
                if (operDesde is { } od && c.Fecha.Date < od || operHasta is { } oh && c.Fecha.Date > oh
                    || rubricados.Contains(c.Fecha.ToString("MM/yyyy", CultureInfo.InvariantCulture))) { fueraFecha++; continue; }
                await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(ct);
                try
                {
                    // La diferencia se recalcula dentro de la transacción: si otro la corrigió en el medio, no se duplica.
                    var agregadas = await cn.ExecuteScalarAsync<int>(new CommandDefinition("""
                        DECLARE @Dif money = (
                            SELECT SUM(CASE WHEN a.[DEBE-HABER] = 'D' THEN a.IMPORTE ELSE -a.IMPORTE END) FROM dbo.MV_ASIENTOS a WITH (UPDLOCK, HOLDLOCK)
                            WHERE a.PERIODO = @Periodo AND a.MES_OPERATIVO = @Mes AND a.TIPO_REG = @TipoReg AND a.TC = @Tc AND a.SUCURSAL = @Sucursal
                              AND a.NUMERO = @Numero AND a.LETRA = @Letra AND (@Agrupa = 0 OR a.[NUMERO ASIENTO] = @Agrupa));
                        IF ABS(ISNULL(@Dif, 0)) < 0.005 OR ABS(@Dif) > @Tolerancia
                            SELECT 0;
                        ELSE
                        BEGIN
                            INSERT INTO dbo.MV_ASIENTOS
                                (CUENTA, SECUENCIA, MES_OPERATIVO, [NUMERO ASIENTO], FECHA, DETALLE, TC, SUCURSAL, NUMERO, LETRA,
                                 [DEBE-HABER], IMPORTE, MONEDA, COTIZACION, PERIODO, CABIMPORTE, TIPO_REG, CONTABILIZADO,
                                 FechaHora_Grabacion, FechaSubdiario, USUARIO_LOGEADO, EsResumen, ES_SALDO_APERTURA, UNEGOCIO)
                            SELECT TOP (1) @Cuenta,
                                   (SELECT MAX(x.SECUENCIA) FROM dbo.MV_ASIENTOS x WHERE x.PERIODO = t.PERIODO AND x.MES_OPERATIVO = t.MES_OPERATIVO
                                       AND x.[NUMERO ASIENTO] = t.[NUMERO ASIENTO] AND x.TIPO_REG = t.TIPO_REG AND x.TC = t.TC AND x.SUCURSAL = t.SUCURSAL
                                       AND x.NUMERO = t.NUMERO AND x.LETRA = t.LETRA) + 1,
                                   t.MES_OPERATIVO, t.[NUMERO ASIENTO], t.FECHA, LEFT(N'Ajuste redondeo ' + ISNULL(t.DETALLE, N''), 200),
                                   t.TC, t.SUCURSAL, t.NUMERO, t.LETRA, CASE WHEN @Dif > 0 THEN 'H' ELSE 'D' END, ABS(@Dif),
                                   t.MONEDA, ISNULL(t.COTIZACION, 1), t.PERIODO, t.CABIMPORTE, t.TIPO_REG, ISNULL(t.CONTABILIZADO, 0),
                                   GETDATE(), t.FechaSubdiario, @Usuario, 0, 0, t.UNEGOCIO
                            FROM dbo.MV_ASIENTOS t
                            WHERE t.PERIODO = @Periodo AND t.MES_OPERATIVO = @Mes AND t.TIPO_REG = @TipoReg AND t.TC = @Tc AND t.SUCURSAL = @Sucursal
                              AND t.NUMERO = @Numero AND t.LETRA = @Letra AND (@Agrupa = 0 OR t.[NUMERO ASIENTO] = @Agrupa)
                            ORDER BY CASE WHEN t.[NUMERO ASIENTO] = @NumeroAsiento THEN 0 ELSE 1 END, t.SECUENCIA DESC;
                            SELECT @@ROWCOUNT;
                        END
                        """, new { c.Periodo, c.Mes, c.Agrupa, c.NumeroAsiento, c.TipoReg, c.Tc, c.Sucursal, c.Numero, c.Letra,
                                   cfg.Cuenta, cfg.Tolerancia, Usuario = usuario }, tx, cancellationToken: ct));
                    await tx.CommitAsync(ct);
                    if (agregadas > 0) { ajustados++; total += c.Diferencia; }
                }
                catch (SqlException ex)
                {
                    try { await tx.RollbackAsync(CancellationToken.None); } catch (InvalidOperationException) { }
                    rechazados.Add($"{c.Tc.Trim()} {c.Sucursal.Trim()}-{c.Numero.Trim()} {c.Letra.Trim()} ({c.Fecha:dd/MM/yyyy}): {ex.Message}");
                }
            }
            if (ajustados > 0)
                await events.LogAuditAsync("ContabilidadReportes", "AjustarRedondeos", "MV_ASIENTOS", $"{filtro.Periodo}",
                    $"{ajustados} asiento(s) ajustados por redondeo en la cuenta {cfg.Cuenta}: total {total:N2} ({filtro.Desde:dd/MM/yyyy} al {filtro.Hasta:dd/MM/yyyy}).",
                    new { ajustados, total, cfg.Cuenta, cfg.Tolerancia, fueraTolerancia, fueraFecha, rechazados = rechazados.Count }, ct);
            return new AjusteRedondeoResultado(ajustados, total, cfg.Cuenta, cfg.Tolerancia, fueraTolerancia, fueraFecha, rechazados);
        }, ct);
}
