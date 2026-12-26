using AlfaCore.Models;
using AlfaCore.Services;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Data.SqlClient;
using Xunit;

namespace AlfaCore.Tests;

public sealed class GuiaCargaCalculoTests
{
    [Theory]
    [InlineData("RM 1-317 X", null, "RM", "000100000317X")]
    [InlineData("rm0001-00000317x", null, "RM", "000100000317X")]
    [InlineData("FC000600000002B", null, "FC", "000600000002B")]
    [InlineData("0001-00000317 X", "rm", "RM", "000100000317X")]
    public void LeeElComprobanteEscritoOPorCodigoDeBarras(string texto, string? tipo, string tc, string id)
        => Assert.Equal((tc, id), GuiaCargaCalculo.Leer(texto, tipo));

    [Theory]
    [InlineData("")]
    [InlineData("317")]
    [InlineData("0001-00000317 X")]
    [InlineData("RM 1-317")]
    public void LoQueNoSeEntiendeNoSeAdivina(string texto) => Assert.Null(GuiaCargaCalculo.Leer(texto));

    [Fact]
    public void LosTotalesRestanCreditosNoSumanComprasYCuentanUnaVezElImporteDeLasParciales()
    {
        var t = GuiaCargaCalculo.Totales(
        [
            new() { Tc = "FC", Comprobante = "A", Kilos = 10, Bultos = 2, Cantidad = 7, M3 = 1, Importe = 100 },
            new() { Tc = "NC", Comprobante = "B", Kilos = 1, Importe = 30 },
            new() { Tc = "RM", Comprobante = "C", Complemento = 0, Parcial = true, Kilos = 5, Importe = 50 },
            new() { Tc = "RM", Comprobante = "C", Complemento = 1, Parcial = true, Kilos = 6, Importe = 50 },
            new() { Tc = "FC", Comprobante = "D", Kilos = 99, Importe = 999, Compra = true }
        ], false);
        Assert.Equal(new GuiaTotales(5, 22, 2, 1, 120), t);
    }

    [Theory]
    [InlineData("RM", 100, 100, "")]
    [InlineData("FC", 0, 100, "Pago")]
    [InlineData("FC", 40, 100, "Pago parcial")]
    [InlineData("FC", 100, 100, "Impago")]
    public void EstadoDeCobro(string tc, int saldo, int importe, string esperado) => Assert.Equal(esperado, GuiaCargaCalculo.EstadoPago(tc, saldo, importe));

    [Fact]
    public void ReglasSueltas()
    {
        Assert.Equal("0001-00000068 X", GuiaCargaCalculo.Numero("000100000068X"));
        Assert.Equal(new DateTime(2026, 11, 1), GuiaCargaCalculo.DesdePropuesto(new DateTime(2027, 1, 15)));
        Assert.DoesNotContain("NC", GuiaCargaCalculo.TiposPendientes(false));
        Assert.Contains("NCFP", GuiaCargaCalculo.TiposPendientes(true));
        Assert.Null(GuiaCargaCalculo.PatronZona("NORTE"));
        Assert.Equal("NOR%", GuiaCargaCalculo.PatronZona("NOR*"));
        Assert.Equal("V  1", LogisticaMaestrosService.CentroCosto(1));
        Assert.Equal("V123", LogisticaMaestrosService.CentroCosto(123));
    }

    [Fact]
    public void ElConsolidadoSumaPorArticulo()
    {
        var c = GuiaCargaExportador.Consolidar([new() { Articulo = "1", Descripcion = "B", Cantidad = 2 }, new() { Articulo = "2", Descripcion = "A", Cantidad = 1 }, new() { Articulo = "1", Descripcion = "B", Cantidad = 3 }]);
        Assert.Equal(["2", "1"], c.Select(x => x.Articulo));
        Assert.Equal(5, c[1].Cantidad);
    }
}

/// <summary>Deja la base de pruebas como estaba: comprobantes, stock, configuración, numeración y las guías que creó la prueba.</summary>
internal sealed class GuiaCargaRestaurador(string connection)
{
    private sealed class Cpte { public string Tc { get; set; } = ""; public string Id { get; set; } = ""; public int? IdReparto { get; set; } public DateTime? FechaEntrega { get; set; } public DateTime? FechaEntCpte { get; set; } public string? IdPalm { get; set; } }
    private sealed class Mov { public int Id { get; set; } public string? ControladoPor { get; set; } }
    private List<Cpte> _cptes = []; private List<Mov> _stock = []; private int? _ultimo; private int _accion;
    private readonly Dictionary<string, string?> _config = [];
    public List<string> Guias { get; } = [];
    private const string Mios = "EXISTS (SELECT 1 FROM dbo.V_MV_CPTE c WHERE c.TC = s.TC AND c.IDCOMPROBANTE = s.IDCOMPROBANTE AND c.IdReparto = -1)";

    public async Task TomarAsync()
    {
        await using var cn = new SqlConnection(connection);
        _cptes = (await cn.QueryAsync<Cpte>("SELECT TC Tc, IDCOMPROBANTE Id, IdReparto, FechaEntrega, FechaEntCpte, IdPalm FROM dbo.V_MV_CPTE WHERE IdReparto = -1")).ToList();
        _stock = (await cn.QueryAsync<Mov>($"SELECT s.ID Id, s.ControladoPor FROM dbo.V_MV_STOCK s WHERE {Mios}")).ToList();
        _accion = await cn.ExecuteScalarAsync<int>("SELECT ISNULL(MAX(ID),0) FROM dbo.V_MV_CPTEACCIONES");
        _ultimo = await cn.ExecuteScalarAsync<int?>("SELECT TOP (1) X_ULTIMO_NRO FROM dbo.V_TA_CPTE WHERE CODIGO = 'VJ' ORDER BY ISNULL(TALONARIO,0)");
    }
    public async Task ConfigAsync(string clave, string valor)
    {
        await using var cn = new SqlConnection(connection);
        if (!_config.ContainsKey(clave)) _config[clave] = await cn.ExecuteScalarAsync<string?>("SELECT TOP (1) VALOR FROM dbo.TA_CONFIGURACION WHERE CLAVE = @clave", new { clave });
        await cn.ExecuteAsync("IF EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION WHERE CLAVE = @clave) UPDATE dbo.TA_CONFIGURACION SET VALOR = @valor WHERE CLAVE = @clave ELSE INSERT INTO dbo.TA_CONFIGURACION (GRUPO, CLAVE, VALOR) VALUES ('PRUEBA', @clave, @valor)", new { clave, valor });
    }
    /// <summary>En la base de pruebas los remitos sin stock no tienen renglones: le copia los de otro para poder probar la descarga.</summary>
    public async Task CopiarRenglonesAsync(string de, string a)
    {
        await using var cn = new SqlConnection(connection);
        Assert.Equal(0, await cn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.V_MV_CPTEINSUMOS WHERE TC='RM' AND IDCOMPROBANTE=@a", new { a }));
        var columnas = string.Join(", ", await cn.QueryAsync<string>("SELECT QUOTENAME(name) FROM sys.columns WHERE object_id = OBJECT_ID('dbo.V_MV_CPTEINSUMOS') AND is_identity = 0 AND is_computed = 0 AND system_type_id <> 189 AND name <> 'IDCOMPROBANTE'"));
        _copiado = a;
        await cn.ExecuteAsync($"INSERT INTO dbo.V_MV_CPTEINSUMOS (IDCOMPROBANTE, {columnas}) SELECT @a, {columnas} FROM dbo.V_MV_CPTEINSUMOS WHERE TC='RM' AND IDCOMPROBANTE=@de", new { a, de });
    }
    private string? _copiado;
    public async Task RestaurarAsync()
    {
        await using var cn = new SqlConnection(connection);
        if (_copiado is not null) await cn.ExecuteAsync("DELETE dbo.V_MV_CPTEINSUMOS WHERE TC='RM' AND IDCOMPROBANTE=@_copiado", new { _copiado });
        foreach (var (clave, valor) in _config)
            await cn.ExecuteAsync(valor is null ? "DELETE dbo.TA_CONFIGURACION WHERE CLAVE = @clave AND GRUPO = 'PRUEBA'" : "UPDATE dbo.TA_CONFIGURACION SET VALOR = @valor WHERE CLAVE = @clave", new { clave, valor });
        // El historial que dejaron las guías de la prueba: solo filas posteriores a la toma.
        await cn.ExecuteAsync("DELETE dbo.V_MV_CPTEACCIONES WHERE ID > @_accion AND Proceso = N'AlfaCore: guía de carga' AND USUARIO = 'Administrador'", new { _accion });
        foreach (var g in Guias)
            await cn.ExecuteAsync("""
                DELETE dbo.MV_APLICACION WHERE TC = 'VJ' AND SUCURSAL + NUMERO + LETRA = @g;
                DELETE dbo.MV_VIAJES WHERE TC = 'VJ' AND IDCOMPROBANTE = @g;
                DELETE dbo.V_MV_CTROL_CPTE WHERE TC = 'VJ' AND SUCURSAL + NUMERO + LETRA = @g;
                DELETE dbo.ALFACORE_LOGISTICA_OPERACION WHERE IdComprobante = @g;
                """, new { g });
        foreach (var c in _cptes)
        {
            await cn.ExecuteAsync("DELETE dbo.V_MV_STOCK WHERE TC = @Tc AND IDCOMPROBANTE = @Id AND ID NOT IN @ids", new { c.Tc, c.Id, ids = _stock.Select(s => s.Id).Append(0) });
            await cn.ExecuteAsync("UPDATE dbo.V_MV_CPTE SET IdReparto = @IdReparto, FechaEntrega = @FechaEntrega, FechaEntCpte = @FechaEntCpte, IdPalm = @IdPalm WHERE TC = @Tc AND IDCOMPROBANTE = @Id", c);
        }
        foreach (var s in _stock) await cn.ExecuteAsync("UPDATE dbo.V_MV_STOCK SET ControladoPor = @ControladoPor WHERE ID = @Id AND ISNULL(ControladoPor,'') <> ISNULL(@ControladoPor,'')", s);
        if (Guias.Count > 0) await cn.ExecuteAsync("UPDATE dbo.V_TA_CPTE SET X_ULTIMO_NRO = @_ultimo WHERE CODIGO = 'VJ' AND ISNULL(TALONARIO,0) = 0", new { _ultimo });
    }
}

[Collection("StockSql")]
public sealed class GuiaCargaSqlTests
{
    private static string Conexion => Environment.GetEnvironmentVariable("LOGISTICA_TEST_SQL")!;
    private static string Repo() => CajaMovimientosSqlTests.Repo();
    internal static void Registrar(IServiceCollection s, string c)
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        void Uno(Type t, object o) => s.Add(new ServiceDescriptor(t, o));
        Uno(typeof(ISessionService), new PlanCuentasAbmSqlTests.Sesion(c)); Uno(typeof(IAppUserSessionService), new PlanCuentasAbmSqlTests.Usuario("Administrador"));
        void Tipo(Type t, Type i) => s.Add(new ServiceDescriptor(t, i, ServiceLifetime.Singleton));
        Tipo(typeof(IPermissionService), typeof(PlanCuentasAbmSqlTests.Permisos)); Tipo(typeof(IAppEventService), typeof(PlanCuentasAbmSqlTests.Eventos));
        Tipo(typeof(IStockComprobanteService), typeof(StockComprobanteService)); Tipo(typeof(IGuiaCargaService), typeof(GuiaCargaService)); Tipo(typeof(ILogisticaMaestrosService), typeof(LogisticaMaestrosService));
    }
    private static T Servicio<T>() where T : notnull
    {
        var s = new ServiceCollection();
        s.AddLogging(); Registrar(s, Conexion);
        return s.BuildServiceProvider().GetRequiredService<T>();
    }

    [LogisticaSqlFact]
    public async Task CircuitoCompletoDeLaGuia()
    {
        await using var cn = new SqlConnection(Conexion);
        var script = await File.ReadAllTextAsync(Path.Combine(Repo(), "src/AlfaCore/App_Data/updates/2026-12-26-001__logistica_guia_carga_menu_web.sql"));
        await cn.ExecuteAsync(script); await cn.ExecuteAsync(script);
        Assert.Equal("/logistica/guias-carga", await cn.ExecuteScalarAsync<string>("SELECT RutaWeb FROM dbo.ALFACORE_MENU_WEB WHERE Menu='ALFA' AND Clave='D010180-GUIAS'"));
        Task<int> Reparto(string id) => cn.ExecuteScalarAsync<int>("SELECT IdReparto FROM dbo.V_MV_CPTE WHERE TC='RM' AND IDCOMPROBANTE=@id", new { id });
        Task<int> Movs(string id) => cn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.V_MV_STOCK WHERE TC='RM' AND IDCOMPROBANTE=@id", new { id });

        var s = Servicio<IGuiaCargaService>();
        var r = new GuiaCargaRestaurador(Conexion); await r.TomarAsync();
        try
        {
            await r.CopiarRenglonesAsync("000100000318X", "000100000101R");
            var ctx = await s.GetContextoAsync();
            Assert.Equal("", ctx.Aviso);
            var todos = (await s.PendientesAsync(new())).Filas;
            var con = todos.First(f => f.Comprobante == "000100000318X").Clave; var sin = todos.First(f => f.Comprobante == "000100000101R").Clave;
            Assert.False(con.Parcial);
            Assert.Equal(0, await Movs(sin.Comprobante));
            await Assert.ThrowsAnyAsync<InvalidOperationException>(() => s.GrabarAsync(new(), Guid.NewGuid()));

            // Alta, dos veces con la misma operación: una sola guía.
            var op = Guid.NewGuid(); var chofer = ctx.Choferes.First(c => c.Activo); var vehiculo = ctx.Vehiculos[0];
            var borrador = new GuiaBorrador { Fecha = DateTime.Today, Chofer = chofer.Codigo, Vehiculo = vehiculo.Patente, Precinto = "P1", Observaciones = "PRUEBA", Comprobantes = [con, sin] };
            var a = (await s.GrabarAsync(borrador, op)).Comprobante; r.Guias.Add(a);
            Assert.Equal(ctx.ProximoNumero, a);
            Assert.Equal(a, (await s.GrabarAsync(borrador, op)).Comprobante);
            Assert.Equal(-2, await Reparto(con.Comprobante)); Assert.Equal(-2, await Reparto(sin.Comprobante));
            // El que no había bajado stock lo baja con la fecha del reparto y la marca de la guía; el otro no se descarga de nuevo.
            Assert.Equal(5, await Movs(con.Comprobante));
            Assert.True(await Movs(sin.Comprobante) > 0);
            Assert.Equal((DateTime.Today, $"VJ {a}"), await cn.QueryFirstAsync<(DateTime, string)>("SELECT FECHA, ControladoPor FROM dbo.V_MV_STOCK WHERE TC='RM' AND IDCOMPROBANTE=@c", new { c = sin.Comprobante }));
            Assert.True(await cn.ExecuteScalarAsync<decimal>("SELECT SUM(Cantidad) FROM dbo.V_MV_STOCK WHERE TC='RM' AND IDCOMPROBANTE=@c", new { c = sin.Comprobante }) < 0);
            var d = await s.VerAsync(a); 
            Assert.Equal(2, d.Comprobantes.Count); Assert.True(d.Editable); Assert.Equal(chofer.Codigo, d.Chofer); Assert.Equal(3m, d.Kilos); Assert.Equal(11151.70m, d.Importe);
            Assert.DoesNotContain((await s.PendientesAsync(new())).Filas, f => f.Comprobante == con.Comprobante);
            await Assert.ThrowsAnyAsync<InvalidOperationException>(() => s.GrabarAsync(new() { Comprobantes = [con] }, Guid.NewGuid()));
            Assert.Contains((await s.ListarAsync(new() { Texto = "0001-00000318 X" })).Filas, g => g.Comprobante == a && g.Cantidad == 2);

            // Segunda guía: mover, traer de otra, zona y pendiente.
            var b = (await s.GrabarAsync(new() { Fecha = DateTime.Today, Comprobantes = [todos.First(f => f.Comprobante == "000100000097R").Clave] }, Guid.NewGuid())).Comprobante; r.Guias.Add(b);
            await s.MoverAsync(a, [con], b);
            Assert.Single((await s.VerAsync(a)).Comprobantes); Assert.Equal(2, (await s.VerAsync(b)).Comprobantes.Count);
            Assert.Equal(b, (await s.BuscarComprobanteAsync("RM", con.Comprobante)).GuiaActual);
            await Assert.ThrowsAnyAsync<InvalidOperationException>(() => s.AgregarAsync(a, [con], false));
            // Varios juntos: si uno no puede entrar, no entra ninguno.
            var libre = todos.First(f => f.Comprobante == "000100000100R").Clave;
            await Assert.ThrowsAnyAsync<InvalidOperationException>(() => s.AgregarAsync(a, [libre, con], false));
            Assert.Equal(-1, await Reparto(libre.Comprobante)); Assert.Single((await s.VerAsync(a)).Comprobantes);
            await s.AgregarAsync(a, [con], true);
            Assert.Equal(3m, (await s.VerAsync(a)).Kilos);
            await s.QuitarAsync(a, [con], "ZPRUEBA");
            Assert.Equal(-1, await Reparto(con.Comprobante));
            var pz = await s.PendientesAsync(new() { Zona = "ZPRU*" });
            Assert.Equal(con.Comprobante, Assert.Single(pz.Filas).Comprobante); Assert.Contains(pz.Zonas, z => z is { Zona: "ZPRUEBA", Cantidad: 1 });
            await s.CambiarZonaAsync([con], "ZPRUEBA2");
            Assert.Empty((await s.PendientesAsync(new() { Zona = "ZPRUEBA" })).Filas);

            foreach (var pdf in new[] { true, false })
            {
                var f = await s.ReporteAsync(a, GuiaReporte.Guia | GuiaReporte.Consolidado | GuiaReporte.CuentaCorriente, true, pdf);
                Assert.True(f.Contenido.Length > 2000);
                if (Environment.GetEnvironmentVariable("LOGISTICA_UI_SHOTS") is { Length: > 0 } dir) { Directory.CreateDirectory(dir); await File.WriteAllBytesAsync(Path.Combine(dir, pdf ? "reporte.pdf" : "reporte.xlsx"), f.Contenido); }
            }

            // Anular sin descarga por reparto: vuelve a pendiente y el stock queda (como el legacy).
            await Assert.ThrowsAnyAsync<InvalidOperationException>(() => s.FinalizarAsync(b));
            await s.AnularAsync(a);
            Assert.Equal(-1, await Reparto(sin.Comprobante)); Assert.True(await Movs(sin.Comprobante) > 0);
            Assert.Empty((await s.VerAsync(a)).Comprobantes);
            await Assert.ThrowsAnyAsync<InvalidOperationException>(() => s.AnularAsync(a));
            // Con DescargaStockxReparto = SI, al anular vuelve el stock.
            await r.ConfigAsync("DESCARGASTOCKXREPARTO", "SI");
            var c2 = (await s.GrabarAsync(new() { Fecha = DateTime.Today, Comprobantes = [sin] }, Guid.NewGuid())).Comprobante; r.Guias.Add(c2);
            await s.AnularAsync(c2);
            Assert.Equal(0, await Movs(sin.Comprobante));
            await r.ConfigAsync("DESCARGASTOCKXREPARTO", "NO");

            // Entregas parciales: 100+500 pedidas y entregadas en tres veces; el comprobante cierra con la última.
            await r.ConfigAsync("INCLUIRENTREGAPARCIALENREPARTO", "SI");
            var filas = (await s.PendientesAsync(new())).Filas.Where(f => f.Comprobante == "000100000318X").ToList();
            Assert.True(filas[0].TieneParciales);
            Assert.Equal([0, 1, 2], filas.Where(f => f.Parcial).Select(f => f.Complemento));
            var p = (await s.GrabarAsync(new() { Fecha = DateTime.Today, Comprobantes = [filas[1].Clave, filas[2].Clave] }, Guid.NewGuid())).Comprobante; r.Guias.Add(p);
            Assert.Equal(-1, await Reparto("000100000318X"));
            Assert.Equal(400m, (await s.VerAsync(p)).Comprobantes.Sum(f => f.Cantidad));
            Assert.Equal([2], (await s.PendientesAsync(new())).Filas.Where(f => f.Comprobante == "000100000318X" && f.Parcial).Select(f => f.Complemento));
            await s.AgregarAsync(p, [filas[3].Clave], false);
            Assert.Equal(-2, await Reparto("000100000318X"));
            Assert.Equal(11000m, (await s.VerAsync(p)).Importe);
        }
        finally { await r.RestaurarAsync(); }
        Assert.Equal(0, await Movs("000100000101R"));
    }

    [LogisticaSqlFact]
    public async Task ChoferesYVehiculos()
    {
        await using var cn = new SqlConnection(Conexion);
        var s = Servicio<ILogisticaMaestrosService>();
        const string patente = "ZZTEST1", semi = "ZZTEST2";
        var codigo = "";
        async Task Limpiar()
        {
            if (codigo.Length > 0) await s.EliminarChoferAsync(codigo);
            foreach (var p in new[] { patente, semi }) await s.EliminarVehiculoAsync(p);
        }
        try
        {
            await s.GuardarVehiculoAsync(new() { Patente = semi, Tipo = "S" }, true);
            await Assert.ThrowsAnyAsync<InvalidOperationException>(() => s.GuardarVehiculoAsync(new() { Patente = patente, Tipo = "T", SemiAsociado = "ABC 122X" }, true));
            await s.GuardarVehiculoAsync(new() { Patente = patente.ToLowerInvariant(), Tipo = "T", SemiAsociado = semi, CapKilos = 1000, CapM3 = 20, Anio = 2020 }, true);
            await Assert.ThrowsAnyAsync<InvalidOperationException>(() => s.GuardarVehiculoAsync(new() { Patente = patente, Tipo = "T" }, true));
            var v = (await s.VehiculosAsync()).Single(x => x.Patente == patente);
            Assert.Equal((semi, 1000m, 2020), (v.SemiAsociado, v.CapKilos, v.Anio));
            Assert.Equal(1, await cn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.TA_CCOSTO WHERE DESCRIPCION = @patente AND CODIGO LIKE 'V%'", new { patente }));
            v.Modelo = "MODELO"; await s.GuardarVehiculoAsync(v, false);
            Assert.Equal("MODELO", (await s.VehiculosAsync()).Single(x => x.Patente == patente).Modelo);

            var propuesto = (await s.ListasAsync(true)).ProximoChofer;
            codigo = await s.GuardarChoferAsync(new() { Codigo = propuesto, Apellido = "PRUEBA", Nombres = "ALFACORE", Vehiculo = patente, VencimientoRegistro = DateTime.Today }, true);
            Assert.Equal(propuesto, codigo);
            var c = (await s.ChoferesAsync()).Single(x => x.Codigo == codigo);
            Assert.Equal((patente, true), (c.Vehiculo, c.Activo));
            Assert.Equal(4, await cn.ExecuteScalarAsync<int>("SELECT DATALENGTH(CONVERT(varchar(10),CODIGO)) FROM dbo.MA_CHOFERES WHERE LTRIM(RTRIM(CODIGO)) = @codigo", new { codigo }));
            c.Activo = false; await s.GuardarChoferAsync(c, false);
            Assert.False((await s.ChoferesAsync()).Single(x => x.Codigo == codigo).Activo);
            await Assert.ThrowsAnyAsync<InvalidOperationException>(() => s.EliminarVehiculoAsync(patente));
            await Assert.ThrowsAnyAsync<InvalidOperationException>(() => s.GuardarChoferAsync(new() { Codigo = "9999" }, true));
            Assert.NotNull(await s.BuscarProveedoresAsync(true, "a"));
        }
        finally { await Limpiar(); }
        Assert.Equal(0, await cn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.TA_CCOSTO WHERE DESCRIPCION IN (@patente,@semi)", new { patente, semi }));
        Assert.DoesNotContain(await s.ChoferesAsync(), x => x.Apellido == "PRUEBA");
    }
}

public sealed class LogisticaSqlFactAttribute : FactAttribute
{
    public LogisticaSqlFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LOGISTICA_TEST_SQL")))
            Skip = "Requiere en LOGISTICA_TEST_SQL la base de pruebas ALFANET (remitos 0001-0000097 y 101 R y 318 X pendientes de reparto); graba, anula y restaura.";
    }
}
