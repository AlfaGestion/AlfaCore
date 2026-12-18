using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>Asientos de Movimientos de caja y bancos como los graba CyB.exe (verificado contra datos reales de FERNANDEZF2).</summary>
public sealed class CajaMovimientosCalculoTests
{
    private static readonly CajaCuenta Efectivo = new("111010001", "Caja efectivo", "EF", "", "1", true);
    private static readonly CajaCuenta Cartera = new("111010002", "Valores a depositar", "CH", "", "1", true);
    private static readonly CajaCuenta Dolares = new("111010003", "Caja dólares", "EF", "", "2", true);
    private static readonly CajaCuenta Banco = new("111020001", "Banco cuenta corriente", "DB", "BC", "1", true);
    private static readonly CajaCuenta Gasto = new("511010001", "Gastos varios", "", "", "1", false);
    private static readonly DateTime Fecha = new(2026, 12, 18);

    private static List<CajaAsientoLinea> Lineas(CajaOperacion op, CajaMovimientosCalculo.Renglon r) => CajaMovimientosCalculo.Lineas(op, r, "Detalle", Fecha);

    [Fact]
    public void IngresoDeEfectivoAlDebe()
    {
        var l = Lineas(CajaOperacion.IngresoCaja, new(Efectivo, Gasto, 100m, 1m, ""));
        Assert.Equal(["D", "H"], l.Select(x => x.Dh));
        Assert.Equal([Efectivo.Codigo, Gasto.Codigo], l.Select(x => x.Cuenta));
        Assert.All(l, x => { Assert.False(x.ConDatosBanco); Assert.Equal("Detalle", x.Detalle); Assert.Equal(100m, x.Importe); });
    }

    [Fact]
    public void EgresoDeEfectivoImputacionPrimero()
    {
        // Credito Caja EF del legacy: D = imputación (seq 1), H = EF (seq 2).
        var l = Lineas(CajaOperacion.EgresoCaja, new(Efectivo, Gasto, 50m, 1m, "Pago luz"));
        Assert.Equal([("D", Gasto.Codigo), ("H", Efectivo.Codigo)], l.Select(x => (x.Dh, x.Cuenta)));
        Assert.All(l, x => Assert.Equal("Pago luz.", x.Detalle));
    }

    [Fact]
    public void IngresoDeChequeQuedaEnCartera()
    {
        var venc = Fecha.AddDays(30);
        var l = Lineas(CajaOperacion.IngresoCaja, new(Cartera, Gasto, 300m, 1m, "", "0011", "A-123", venc, 48, "20123456789"));
        Assert.Equal([("D", Cartera.Codigo), ("H", Gasto.Codigo)], l.Select(x => (x.Dh, x.Cuenta)));
        var ch = l[0];
        Assert.True(ch.ConDatosBanco);
        Assert.False(ch.ChPropio);
        Assert.Equal(("0011", "A-123", 48, venc), (ch.IdBanco, ch.NroCheque, ch.Clearing ?? -1, ch.Vencimiento!.Value));
        Assert.Equal((Gasto.Codigo, Cartera.Codigo), (ch.CuentaOrigen, ch.CuentaDestino));
        Assert.False(l[1].ConDatosBanco);
    }

    [Fact]
    public void EgresoDeChequeDeLaCartera()
    {
        var l = Lineas(CajaOperacion.EgresoCaja, new(Cartera, Gasto, 300m, 1m, "", "0011", "A-123", Fecha, 48, "", "112010099"));
        Assert.Equal([("D", Gasto.Codigo), ("H", Cartera.Codigo)], l.Select(x => (x.Dh, x.Cuenta)));
        Assert.False(l[0].ConDatosBanco);
        Assert.Equal(("112010099", Gasto.Codigo, false), (l[1].CuentaOrigen, l[1].CuentaDestino, l[1].ChPropio));
    }

    [Fact]
    public void DepositoLlevaElChequeEnLosDosRenglones()
    {
        var l = Lineas(CajaOperacion.DepositoCheques, new(Cartera, Banco, 300m, 1m, "", "0011", "A-123", Fecha.AddDays(3), 48, "", "112010099"));
        Assert.Equal([("D", Banco.Codigo), ("H", Cartera.Codigo)], l.Select(x => (x.Dh, x.Cuenta)));
        Assert.All(l, x =>
        {
            Assert.True(x.ConDatosBanco); Assert.False(x.ChPropio);
            Assert.Equal(("0011", "A-123", "112010099", Banco.Codigo), (x.IdBanco, x.NroCheque, x.CuentaOrigen, x.CuentaDestino));
            Assert.Equal(Fecha.AddDays(3), x.Vencimiento);
        });
    }

    [Fact]
    public void EmisionEsChequePropioAlHaber()
    {
        var l = Lineas(CajaOperacion.EmisionCheques, new(Banco, Gasto, 800m, 1m, "", "0007", "B-1001", Fecha.AddDays(15), 0));
        Assert.Equal([("D", Gasto.Codigo), ("H", Banco.Codigo)], l.Select(x => (x.Dh, x.Cuenta)));
        Assert.True(l[1].ChPropio);
        Assert.Equal((Banco.Codigo, Gasto.Codigo, "B-1001"), (l[1].CuentaOrigen, l[1].CuentaDestino, l[1].NroCheque));
        Assert.False(l[0].ConDatosBanco);
    }

    [Fact]
    public void MovimientosBancariosMarcanElBancoSinNumero()
    {
        var ing = Lineas(CajaOperacion.IngresoBanco, new(Banco, Gasto, 10m, 1m, "", "0007"));
        Assert.Equal([("D", Banco.Codigo), ("H", Gasto.Codigo)], ing.Select(x => (x.Dh, x.Cuenta)));
        Assert.Equal(("0007", "", 0), (ing[0].IdBanco, ing[0].NroCheque, ing[0].Clearing ?? -1));
        var egr = Lineas(CajaOperacion.EgresoBanco, new(Banco, Gasto, 10m, 1m, ""));
        Assert.Equal([("D", Gasto.Codigo), ("H", Banco.Codigo)], egr.Select(x => (x.Dh, x.Cuenta)));
        Assert.All(egr, x => Assert.False(x.ConDatosBanco));
    }

    [Fact]
    public void MonedaExtranjeraYCentrosSoloEnSuRenglon()
    {
        var centros = new List<AsientoCentro> { new() { CCosto = "0001", Porcentaje = 100m } };
        var l = Lineas(CajaOperacion.IngresoCaja, new(Dolares, Gasto, CajaMovimientosCalculo.Pesos(10m, 1050.5m), 1050.5m, "", Centros: centros));
        Assert.Equal(10505m, l[0].Importe);
        Assert.Equal(("2", 1050.5m), (l[0].Moneda, l[0].Cotizacion));
        Assert.Equal(("1", 1m), (l[1].Moneda, l[1].Cotizacion));
        Assert.Empty(l[0].Centros);
        Assert.Single(l[1].Centros);
    }

    [Fact]
    public void MediosPorOperacion()
    {
        var chequeras = new List<CajaChequera> { new(1, "0007", "B", 1000, 1049, Banco.Codigo, "") };
        Assert.True(CajaMovimientosCalculo.MedioValido(CajaOperacion.IngresoCaja, Cartera, chequeras));
        Assert.False(CajaMovimientosCalculo.MedioValido(CajaOperacion.IngresoCaja, Banco, chequeras));
        Assert.True(CajaMovimientosCalculo.MedioValido(CajaOperacion.DepositoCheques, Cartera, chequeras));
        Assert.False(CajaMovimientosCalculo.MedioValido(CajaOperacion.DepositoCheques, Efectivo, chequeras));
        Assert.True(CajaMovimientosCalculo.MedioValido(CajaOperacion.EgresoBanco, Banco, chequeras));
        Assert.True(CajaMovimientosCalculo.MedioValido(CajaOperacion.EmisionCheques, Banco, chequeras));
        Assert.False(CajaMovimientosCalculo.MedioValido(CajaOperacion.EmisionCheques, Banco, []));
        Assert.True(CajaMovimientosCalculo.UsaCartera(CajaOperacion.EgresoCaja, Cartera));
        Assert.False(CajaMovimientosCalculo.UsaCartera(CajaOperacion.EgresoCaja, Efectivo));
    }

    [Theory]
    [InlineData("EF", "", "EF")]
    [InlineData("ch", "", "CH")]
    [InlineData("CH", "BC", "BC")]      // cheques propios diferidos: cuenta bancaria
    [InlineData("DB", "BC", "BC")]
    [InlineData("", "BC", "BC")]
    [InlineData("TJ", "", "TJ")]
    [InlineData("DC", "", "DC")]
    [InlineData("RB", "", "RT")]
    [InlineData("RI", "", "RT")]
    [InlineData("MP", "", "OT")]
    [InlineData("", "", "")]
    [InlineData(null, null, "")]
    public void GrupoDeMedioDePago(string? medio, string? vista, string esperado)
    {
        Assert.Equal(esperado, CajaMovimientosCalculo.GrupoMedio(medio, vista));
        Assert.True(esperado.Length == 0 || CajaMovimientosCalculo.GruposMedio.Any(g => g.Clave == esperado));
    }

    [Fact]
    public void ProximoChequeDeLaChequera()
    {
        var q = new CajaChequera(1, "0007", "B", 1000, 1002, Banco.Codigo, "");
        Assert.Equal(1000, CajaMovimientosCalculo.ProximoCheque(q, []));
        Assert.Equal(1002, CajaMovimientosCalculo.ProximoCheque(q, ["B-1000", "B-1001", "A-5000", "B-99999"]));
        Assert.Null(CajaMovimientosCalculo.ProximoCheque(q, ["B-1002"]));
        Assert.Equal(15, CajaMovimientosCalculo.NumeroCheque(" b - 15 ", "B"));
        Assert.Null(CajaMovimientosCalculo.NumeroCheque("15", "B"));
    }

    [Fact]
    public void MotivosParaNoAnular()
    {
        static (string, string, bool, bool, bool, string, string, string, string) L(string tc = "CJA", string liva = "", bool conc = false, string origen = "", string caja = "0001")
            => (tc, liva, conc, false, false, "", origen, caja, tc + "0001000000011X");
        string[] tcs = ["CJA"];
        Assert.Equal("", CajaMovimientosService.MotivoNoAnulable([L(), L()], tcs, true));
        Assert.Contains("permiso", CajaMovimientosService.MotivoNoAnulable([L(), L()], tcs, false));
        Assert.Contains("no existe", CajaMovimientosService.MotivoNoAnulable([], tcs, true));
        Assert.Contains("no es de movimientos", CajaMovimientosService.MotivoNoAnulable([L("FC"), L("FC")], tcs, true));
        Assert.Contains("conciliados", CajaMovimientosService.MotivoNoAnulable([L(), L(conc: true)], tcs, true));
        Assert.Contains("IVA", CajaMovimientosService.MotivoNoAnulable([L(liva: "V"), L()], tcs, true));
        Assert.Contains("otro proceso", CajaMovimientosService.MotivoNoAnulable([L(origen: "0001"), L()], tcs, true));
        Assert.Contains("transferencia", CajaMovimientosService.MotivoNoAnulable([L(), L(caja: "0002")], tcs, true));
    }
}

/// <summary>
/// Graba y anula movimientos de prueba en una base de pruebas (CAJA_MOV_TEST_SQL): ingreso de efectivo, cheque que entra a la cartera,
/// depósito de ese cheque, emisión de un cheque propio y egreso de banco. Todo lo grabado se anula al final.
/// </summary>
[Collection("StockSql")]
public sealed class CajaMovimientosSqlTests
{
    /// <summary>Raíz del repo: subiendo desde la salida o, si se compiló en otra carpeta (--artifacts-path), desde este archivo.</summary>
    internal static string Repo([System.Runtime.CompilerServices.CallerFilePath] string archivo = "")
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AlfaCore.sln"))) dir = dir.Parent;
        return dir?.FullName ?? Path.GetFullPath(Path.Combine(Path.GetDirectoryName(archivo)!, "..", ".."));
    }

    [CajaMovimientosSqlFact]
    public async Task GrabaYAnulaComoCyB()
    {
        var connection = Environment.GetEnvironmentVariable("CAJA_MOV_TEST_SQL")!;
        var usuario = Environment.GetEnvironmentVariable("CAJA_MOV_TEST_USER") is { Length: > 0 } u ? u : "Administrador";
        await using (var cn = new Microsoft.Data.SqlClient.SqlConnection(connection))
        {
            var sql = await File.ReadAllTextAsync(Path.Combine(Repo(), "src/AlfaCore/App_Data/updates/2026-12-18-001__caja_movimientos_menu_web.sql"));
            await Dapper.SqlMapper.ExecuteAsync(cn, sql); await Dapper.SqlMapper.ExecuteAsync(cn, sql);   // idempotente
            Assert.Equal("/caja-bancos/movimientos", await Dapper.SqlMapper.ExecuteScalarAsync<string>(cn, "SELECT RutaWeb FROM dbo.ALFACORE_MENU_WEB WHERE Menu='ALFA' AND Clave='D75-MOVCAJA'"));
        }

        var service = new CajaMovimientosService(new PlanCuentasAbmSqlTests.Sesion(connection), new PlanCuentasAbmSqlTests.Usuario(usuario),
            new PlanCuentasAbmSqlTests.Permisos(), new PlanCuentasAbmSqlTests.Eventos());
        var ctx = await service.GetContextoAsync();
        var caja = ctx.Caja.Length > 0 ? ctx.Caja : ctx.Cajas[0].Codigo;
        var unidad = ctx.Unidad.Length > 0 ? ctx.Unidad : ctx.Unidades[0].Codigo;
        var efectivo = ctx.Cuentas.First(c => c.EsMedioCaja && c.MedioDePago == "EF" && !c.EnMonedaExtranjera);
        var cartera = ctx.Cuentas.First(c => c.EsChequesTerceros);
        var chequera = ctx.Chequeras.First(q => ctx.Cuentas.Any(c => c.Codigo == q.CuentaBanco && c.EsBancaria));
        var banco = ctx.Cuentas.First(c => c.Codigo == chequera.CuentaBanco);
        var gasto = ctx.Imputaciones.Where(c => c.MedioDePago.Trim().Length == 0 && c.TipoVista.Trim().Length == 0 && c.Moneda.Trim() is "" or "1"
            && ctx.CentrosPorCuenta.All(x => x.Cuenta != c.Codigo)).OrderBy(c => c.Codigo.StartsWith('5') ? 0 : 1).First();
        var fecha = DateTime.Today;
        CajaMovimientoBorrador Borrador(CajaOperacion op, params CajaMovimientoRenglon[] r) => new()
        {
            Operacion = op, Fecha = fecha, Unidad = unidad, Caja = caja, Detalle = "PRUEBA ALFACORE " + CajaMovimientosCalculo.ConceptoLegacy(op), Renglones = r.ToList()
        };
        var creados = new List<CajaMovimientoResultado>();
        async Task<CajaMovimientoResultado> Grabar(CajaMovimientoBorrador b)
        {
            var g = Guid.NewGuid();
            var r = await service.GrabarAsync(b, g);
            creados.Add(r);
            var otra = await service.GrabarAsync(b, g);   // misma operación: no graba de nuevo
            Assert.Equal(r.Comprobante, otra.Comprobante);
            return r;
        }
        async Task Anular(CajaMovimientoResultado r)
        {
            var d = await service.VerAsync(r.Clave!);
            Assert.True(d.Anulable, d.MotivoNoAnulable);
            await service.AnularAsync(r.Clave!, d.Huella, Guid.NewGuid());
            creados.Remove(r);
        }
        try
        {
            // 1. Ingreso de efectivo: D efectivo / H imputación, en la caja y con el TC de EQU_CYB_DebitoCaja.
            var ing = await Grabar(Borrador(CajaOperacion.IngresoCaja, new CajaMovimientoRenglon { Medio = efectivo.Codigo, Imputacion = gasto.Codigo, Importe = 123.45m }));
            var vista = await service.VerAsync(ing.Clave!);
            Assert.Equal([("D", efectivo.Codigo), ("H", gasto.Codigo)], vista.Lineas.Select(l => (l.Dh, l.Cuenta)));
            Assert.Equal(123.45m, vista.Total);
            Assert.Equal(ctx.Operaciones.Single(o => o.Operacion == CajaOperacion.IngresoCaja).Tc, ing.Tc);
            var porImporte = await service.ListarAsync(new CajaMovimientoFiltro { Desde = fecha, Hasta = fecha, Texto = "123,45" });
            var fila = Assert.Single(porImporte.Filas, f => f.Comprobante == ing.Comprobante);
            Assert.Equal((123.45m, 0m, "EF"), (fila.Ingresos, fila.Egresos, fila.MediosClaves));
            Assert.Contains(porImporte.Medios, t => t.Clave == "EF" && t.Ingresos >= 123.45m);
            Assert.Contains((await service.ListarAsync(new CajaMovimientoFiltro { Desde = fecha, Hasta = fecha, Texto = "123,45", Medios = ["EF"], SoloCajaYBancos = true })).Filas,
                f => f.Comprobante == ing.Comprobante);
            Assert.DoesNotContain((await service.ListarAsync(new CajaMovimientoFiltro { Desde = fecha, Hasta = fecha, Texto = "123,45", Medios = ["BC"] })).Filas,
                f => f.Comprobante == ing.Comprobante);

            // 2. Entra un cheque de terceros: queda en la cartera.
            var numero = (DateTime.Now.Ticks % 90000000 + 10000000).ToString();
            var chIng = await Grabar(Borrador(CajaOperacion.IngresoCaja, new CajaMovimientoRenglon
            {
                Medio = cartera.Codigo, Imputacion = gasto.Codigo, Importe = 777m,
                Cheque = new CajaCheque { IdBanco = ctx.Bancos[0].IdBanco, Serie = "Z", Numero = numero, Vencimiento = fecha.AddDays(10), Clearing = 48 }
            }));
            var enCartera = (await service.CarteraAsync(cartera.Codigo, unidad)).Single(x => x.NroComprobante == $"Z-{numero}");
            Assert.Equal(777m, enCartera.Importe);

            // 3. Se deposita: sale de la cartera; el ingreso ya no se puede anular.
            var dep = await Grabar(Borrador(CajaOperacion.DepositoCheques, new CajaMovimientoRenglon
            {
                Medio = cartera.Codigo, Imputacion = banco.Codigo, Importe = enCartera.Importe,
                Cheque = new CajaCheque { IdBanco = enCartera.IdBanco, NroCartera = enCartera.NroComprobante, ImporteCartera = enCartera.Importe, Vencimiento = enCartera.Vencimiento, Clearing = enCartera.Clearing }
            }));
            Assert.DoesNotContain(await service.CarteraAsync(cartera.Codigo, unidad), x => x.NroComprobante == $"Z-{numero}");
            var depVista = await service.VerAsync(dep.Clave!);
            Assert.All(depVista.Lineas, l => Assert.Equal($"Z-{numero}", l.NroCheque));
            await Assert.ThrowsAnyAsync<Exception>(async () =>
            {
                var d = await service.VerAsync(chIng.Clave!);
                await service.AnularAsync(chIng.Clave!, d.Huella, Guid.NewGuid());
            });

            // 4. Emisión de un cheque propio con el número propuesto.
            var prox = await service.ProximoChequeAsync(banco.Codigo, chequera.Serie);
            Assert.False(string.IsNullOrEmpty(prox.Numero), prox.Aviso);
            var emi = await Grabar(Borrador(CajaOperacion.EmisionCheques, new CajaMovimientoRenglon
            {
                Medio = banco.Codigo, Imputacion = gasto.Codigo, Importe = 55m,
                Cheque = new CajaCheque { IdBanco = chequera.IdBanco, Serie = prox.Serie, Numero = prox.Numero, Vencimiento = fecha.AddDays(5), Clearing = 0 }
            }));
            var emiVista = await service.VerAsync(emi.Clave!);
            Assert.True(emiVista.Lineas.Single(l => l.Dh == "H").ChPropio);
            Assert.NotEqual(prox.Numero, (await service.ProximoChequeAsync(banco.Codigo, chequera.Serie)).Numero);

            // 5. Egreso de banco.
            var egr = await Grabar(Borrador(CajaOperacion.EgresoBanco, new CajaMovimientoRenglon { Medio = banco.Codigo, Imputacion = gasto.Codigo, Importe = 9.99m }));
            Assert.Equal([("D", gasto.Codigo), ("H", banco.Codigo)], (await service.VerAsync(egr.Clave!)).Lineas.Select(l => (l.Dh, l.Cuenta)));
            var bancos = await service.ListarAsync(new CajaMovimientoFiltro { Desde = fecha, Hasta = fecha, Texto = "9,99", Medios = ["BC"] });
            Assert.Equal((0m, 9.99m), bancos.Filas.Where(f => f.Comprobante == egr.Comprobante).Select(f => (f.Ingresos, f.Egresos)).Single());
            Assert.True(bancos.TotalEgresos >= 9.99m);
            // Por cuenta de medio, por imputación (también por su título = prefijo) y con la imputación a la vista.
            var porCuenta = await service.ListarAsync(new CajaMovimientoFiltro { Desde = fecha, Hasta = fecha, Texto = "9,99", Cuentas = [banco.Codigo] });
            Assert.Contains(porCuenta.Filas, f => f.Comprobante == egr.Comprobante);
            Assert.DoesNotContain((await service.ListarAsync(new CajaMovimientoFiltro { Desde = fecha, Hasta = fecha, Texto = "9,99", Cuentas = [efectivo.Codigo] })).Filas,
                f => f.Comprobante == egr.Comprobante);
            var porGasto = await service.ListarAsync(new CajaMovimientoFiltro
            {
                Desde = fecha, Hasta = fecha, Texto = "9,99", Imputaciones = [gasto.Codigo[..Math.Max(1, gasto.Codigo.Length - 1)]], MostrarImputacion = true
            });
            var conImp = porGasto.Filas.Single(f => f.Comprobante == egr.Comprobante);
            Assert.Contains(conImp.Imputacion, l => l.Cuenta == gasto.Codigo && l.Debe == 9.99m && l.Haber == 0m);
            Assert.DoesNotContain(conImp.Imputacion, l => l.Cuenta == banco.Codigo);
            Assert.True(porGasto.TotalImputado >= 9.99m);
            Assert.True(porGasto.Medios.Single(t => t.Clave == "BC").Egresos >= 9.99m);
            Assert.DoesNotContain((await service.ListarAsync(new CajaMovimientoFiltro { Desde = fecha, Hasta = fecha, Texto = "9,99", Imputaciones = [efectivo.Codigo] })).Filas,
                f => f.Comprobante == egr.Comprobante);
            var filtroExp = new CajaMovimientoFiltro { Desde = fecha, Hasta = fecha, Texto = "9,99", MostrarImputacion = true };
            var xlsx = await service.ExportarAsync(filtroExp, false, "prueba");
            Assert.EndsWith(".xlsx", xlsx.Nombre); Assert.True(xlsx.Contenido.Length > 1000);
            QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;   // la app la fija al arrancar (Program.cs)
            var pdf = await service.ExportarAsync(filtroExp, true, "prueba");
            Assert.EndsWith(".pdf", pdf.Nombre); Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf.Contenido, 0, 4));

            // Anular en orden inverso: el depósito devuelve el cheque a la cartera y después se puede anular su ingreso.
            await Anular(egr); await Anular(emi); await Anular(dep);
            Assert.Contains(await service.CarteraAsync(cartera.Codigo, unidad), x => x.NroComprobante == $"Z-{numero}");
            await Anular(chIng); await Anular(ing);
            await Assert.ThrowsAnyAsync<Exception>(() => service.VerAsync(ing.Clave!));   // ya no existe
        }
        finally
        {
            for (var i = creados.Count - 1; i >= 0; i--)
            {
                try { var d = await service.VerAsync(creados[i].Clave!); if (d.Lineas.Count > 0) await service.AnularAsync(creados[i].Clave!, d.Huella, Guid.NewGuid()); }
                catch { /* se informa por la falla principal */ }
            }
        }
    }
}

public sealed class CajaMovimientosSqlFactAttribute : FactAttribute
{
    public CajaMovimientosSqlFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CAJA_MOV_TEST_SQL")))
            Skip = "Requiere una base de pruebas con comprobantes EQU_CYB_* y chequeras en CAJA_MOV_TEST_SQL; graba y anula movimientos de prueba.";
    }
}
