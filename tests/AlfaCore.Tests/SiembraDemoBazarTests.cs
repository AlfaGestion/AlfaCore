using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using AlfaCore.Models;
using AlfaCore.Services;
using Dapper;
using Microsoft.Data.SqlClient;
using Xunit;
using Xunit.Abstractions;

namespace AlfaCore.Tests;

public sealed class SiembraDemoBazarFactAttribute : FactAttribute
{
    public SiembraDemoBazarFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ALFACORE_SIEMBRA_DEMO")))
            Skip = "Siembra de datos de la demo Bazar: requiere ALFACORE_SIEMBRA_DEMO y ALFACORE_TEST_SQL sobre AW_DEMOBAZAR.";
    }
}

/// <summary>
/// Carga clientes, proveedores, compras, ventas, cobranzas, pagos y caja en la demo "Bazar El Andén",
/// con los mismos servicios que usa la aplicación (asientos, stock y cuentas corrientes quedan coherentes).
/// No es una prueba: solo corre a pedido y solo contra AW_DEMOBAZAR. Se puede repetir: cada operación
/// tiene un identificador fijo. Después hay que guardar el estado de la demo (Administrar → Demos),
/// si no la restauración nocturna la vuelve atrás.
/// </summary>
public sealed class SiembraDemoBazarTests(ITestOutputHelper output)
{
    private const string Usuario = "demo.bazar";
    private const string Caja = "111010001", MercadoPago = "111010004", Banco = "111020001";
    private static readonly DateTime Inicio = new(2026, 10, 1);
    private static readonly DateTime Hoy = new(2026, 12, 15);

    private static Guid Id(string clave) => new(MD5.HashData(Encoding.UTF8.GetBytes("demo-bazar|" + clave)));

    private static T Proxy<T>(Func<MethodInfo, object?[]?, object?> f) where T : class
    {
        var p = DispatchProxy.Create<T, CargaComprobantesUiTests.EventOnlyProxy>();
        ((CargaComprobantesUiTests.EventOnlyProxy)(object)p).Handler = f;
        return p;
    }

    private sealed record Ficha(string Nombre, string Calle, string Localidad, string Documento, string TipoDoc, string Iva, string Condicion);
    private sealed record Linea(string Articulo, int Cantidad);
    private sealed record Venta(int N, DateTime Fecha, string Cliente, bool Contado, string Medio, List<Linea> Lineas);

    /// <summary>CUIT ficticio con dígito verificador correcto.</summary>
    private static string Cuit(string diez)
    {
        int[] pesos = [5, 4, 3, 2, 7, 6, 5, 4, 3, 2];
        for (var extra = 0; ; extra++)
        {
            var b = (long.Parse(diez) + extra).ToString();
            var dv = 11 - b.Select((c, i) => (c - '0') * pesos[i]).Sum() % 11;
            if (dv == 11) return b + "0";
            if (dv < 10) return b + dv;
        }
    }

    private static readonly Ficha[] Clientes =
    [
        new("Hotel Costa Azul SRL", "Av. Costanera 1250", "Mar del Plata", Cuit("3071234501"), "1", "1", "3"),
        new("Restaurante Doña Rosa", "San Martín 845", "Tandil", Cuit("2723456701"), "1", "1", "3"),
        new("Cabañas del Bosque SA", "Camino de los Pinos 320", "Villa Gesell", Cuit("3070987601"), "1", "1", "3"),
        new("Cooperativa Escolar Belgrano", "Belgrano 560", "Balcarce", Cuit("3065432101"), "1", "4", "3"),
        new("María Fernanda Gómez", "Alsina 2140", "Mar del Plata", "31245876", "3", "3", "3"),
        new("Carlos Alberto Ruiz", "Rivadavia 1877", "Mar del Plata", "24587123", "3", "3", "3"),
        new("Lucía Benítez", "Mitre 455", "Miramar", "36412985", "3", "3", "1"),
        new("Jorge Daniel Pereyra", "Sarmiento 90", "Necochea", "20345671", "3", "3", "1"),
        new("Silvina Acosta", "Moreno 1320", "Mar del Plata", "29874563", "3", "3", "1"),
        new("Martín Sosa", "Güemes 3012", "Mar del Plata", "33569812", "3", "3", "1"),
    ];

    private static readonly Ficha[] Proveedores =
    [
        new("Acero Sur SA", "Parque Industrial Lote 12", "Mar del Plata", Cuit("3068111201"), "1", "1", "3"),
        new("Cristalería San Carlos SA", "Ruta 6 km 41", "San Carlos", Cuit("3054222301"), "1", "1", "3"),
        new("Mates del Litoral SRL", "Urquiza 1533", "Paraná", Cuit("3071333401"), "1", "1", "3"),
        new("Cerámica Andina SA", "Av. San Martín 4500", "Godoy Cruz", Cuit("3069444501"), "1", "1", "3"),
        new("Plásticos Modelo SRL", "Calle 7 n° 2231", "La Plata", Cuit("3070555601"), "1", "1", "3"),
        new("Maderas del Monte SRL", "Av. Libertad 880", "Resistencia", Cuit("3071666701"), "1", "1", "3"),
        new("Termos Patagonia SA", "Av. Argentina 210", "Neuquén", Cuit("3068777801"), "1", "1", "3"),
        new("Importadora Bazar Center SA", "Av. Corrientes 5320", "CABA", Cuit("3070888901"), "1", "1", "3"),
        new("Utensilios La Forja SRL", "Godoy Cruz 1140", "Rosario", Cuit("3065999001"), "1", "1", "3"),
        new("Textil y Canastos Hogar SRL", "Lavalle 765", "Luján", Cuit("3071101101"), "1", "1", "3"),
    ];

    [SiembraDemoBazarFact]
    public async Task Sembrar()
    {
        var soloProbar = Environment.GetEnvironmentVariable("ALFACORE_SIEMBRA_DEMO") == "probar";
        var cs = Environment.GetEnvironmentVariable("ALFACORE_TEST_SQL")!;
        using var runtime = new CargaComprobantesArcaRuntime();
        await using var cn = new SqlConnection(cs);
        await cn.OpenAsync();
        Assert.Equal("AW_DEMOBAZAR", await cn.ExecuteScalarAsync<string>("SELECT DB_NAME()"));
        Assert.Equal("SI", await cn.ExecuteScalarAsync<string>("SELECT LTRIM(RTRIM(VALOR)) FROM TA_CONFIGURACION WHERE CLAVE='VENTA_DEMO'"));

        var sesion = new SessionDto();
        var info = await cn.QuerySingleAsync<AppUserSessionInfo>("SELECT LTRIM(RTRIM(NOMBRE)) UserName,LTRIM(RTRIM(SISTEMA)) SystemCode FROM TA_USUARIOS WHERE NOMBRE=@Usuario", new { Usuario });
        var sessions = Proxy<ISessionService>((m, _) => m.Name switch { "GetActiveSession" => sesion, "GetConnectionString" => cs, _ => null });
        var users = Proxy<IAppUserSessionService>((m, _) => m.Name switch { "get_IsAuthenticated" => true, "IsAuthorizedForSession" => true, "GetCurrentUserName" => info.UserName, "get_CurrentUser" => info, _ => null });
        var perms = Proxy<IPermissionService>((_, _) => Task.FromResult(true));

        var cuentas = new CuentasComercialesService(runtime.Configuration, sessions, runtime.Events, new CuentasComercialesValidator(runtime.Configuration, sessions), users, perms);
        var repo = new CargaComprobantesRepository();
        var planner = new CargaComprobantesPlanificador(repo);
        var sender = new CargaComprobantesElectronicaEmisor(runtime.Config, runtime.Wsaa, runtime.Wsfe, runtime.Events);
        var emision = new CargaComprobantesEmisionService(planner, new(planner, new()), sender, runtime.Config, runtime.Events);
        var ventas = new CargaComprobantesService(sessions, users, perms, runtime.Events, repo, new(runtime.Config, runtime.Wsaa, runtime.Wsfe), sender, emision, null!, null!, null, null!);
        var compras = new CompraCargaService(sessions, users, perms, runtime.Events, null!);
        var cobranzas = new CobranzasService(sessions, users, perms, runtime.Events);
        var pagos = new OrdenPagoService(sessions, users, perms, runtime.Events);
        var asientos = new AsientosService(sessions, users, perms, runtime.Events);

        // ---- Clientes y proveedores ----
        async Task<string> CuentaAsync(CuentaComercialTipo tipo, Ficha f, string prefijo)
        {
            var existente = await cn.ExecuteScalarAsync<string?>("SELECT TOP 1 LTRIM(RTRIM(CODIGO)) FROM MA_CUENTAS WHERE LTRIM(RTRIM(DESCRIPCION))=@Nombre AND CODIGO LIKE @Prefijo", new { f.Nombre, Prefijo = prefijo + "%" });
            if (existente is not null) return existente;
            var esProveedor = tipo == CuentaComercialTipo.Proveedor;
            return await cuentas.SaveAsync(tipo, new CuentaComercialSaveRequest
            {
                RazonSocial = f.Nombre, Calle = f.Calle, Localidad = f.Localidad, ProvinciaCodigo = "1", PaisCodigo = "1",
                DocumentoTipoCodigo = f.TipoDoc, NumeroDocumento = f.Documento, IvaCodigo = f.Iva, CondicionComercialCodigo = f.Condicion,
                MotivoVentaCodigo = esProveedor ? "" : "1", MotivoCompraCodigo = esProveedor ? "1" : "",
                Telefono = "223-" + (4000000 + Math.Abs(f.Nombre.Sum(c => c) * 733 % 999999)),
                FacturaCompraSinOc = esProveedor ? true : null
            }, default);
        }

        var clientes = new List<(string Codigo, Ficha Ficha)>();
        foreach (var f in Clientes) clientes.Add((await CuentaAsync(CuentaComercialTipo.Cliente, f, "1"), f));
        var proveedores = new List<string>();
        foreach (var f in Proveedores) proveedores.Add(await CuentaAsync(CuentaComercialTipo.Proveedor, f, "2"));
        output.WriteLine($"Clientes {string.Join(",", clientes.Select(c => c.Codigo))} · Proveedores {string.Join(",", proveedores)}");

        var contexto = await ventas.GetContextoAsync();
        var talonario = contexto.TalonariosDirecta.First(t => t.Tc == "FP");
        var deposito = "1";
        var contextoCompras = await compras.ContextoAsync();
        var tipoFcc = contextoCompras.Tipos.FirstOrDefault(t => t.ToString()!.Contains("FCC"));
        output.WriteLine($"Talonario FP {talonario.Talonario} · compras: tipo {tipoFcc}");

        // ---- Plan de ventas (determinístico) ----
        var articulos = (await cn.QueryAsync<(string Codigo, decimal Costo, string Rubro)>("SELECT LTRIM(RTRIM(IDARTICULO)), COSTO, LTRIM(RTRIM(ISNULL(IDRUBRO,''))) FROM V_MA_ARTICULOS WHERE LTRIM(RTRIM(IDARTICULO)) LIKE 'BAZ%' ORDER BY IDARTICULO")).ToList();
        var azar = new Random(20261215);
        var plan = new List<Venta>();
        var numero = 0;
        for (var dia = Inicio; dia <= Hoy; dia = dia.AddDays(1))
        {
            if (dia.DayOfWeek == DayOfWeek.Sunday) continue;
            var cantidad = dia.Month == 12 ? azar.Next(4, 7) : azar.Next(2, 4);
            if (dia.DayOfWeek == DayOfWeek.Saturday) cantidad += 2;
            for (var i = 0; i < cantidad; i++)
            {
                numero++;
                var cliente = "112010001";
                var contado = true;
                // Cada tanto compra un cliente identificado; los de cuenta corriente llevan más unidades.
                Ficha? ficha = null;
                if (numero % 5 == 0)
                {
                    var c = clientes[numero / 5 % clientes.Count];
                    cliente = c.Codigo; ficha = c.Ficha; contado = c.Ficha.Condicion == "1";
                }
                var lineas = new List<Linea>();
                var renglones = contado ? azar.Next(1, 4) : azar.Next(3, 6);
                while (lineas.Count < renglones)
                {
                    var a = articulos[azar.Next(articulos.Count)];
                    if (lineas.Any(l => l.Articulo == a.Codigo)) continue;
                    lineas.Add(new(a.Codigo, contado ? (azar.Next(10) < 8 ? 1 : 2) : azar.Next(2, 7)));
                }
                var medio = azar.Next(100) switch { < 55 => Caja, < 80 => MercadoPago, _ => Banco };
                plan.Add(new(numero, dia, cliente, contado, medio, lineas));
            }
        }
        output.WriteLine($"Plan: {plan.Count} ventas, {plan.Sum(v => v.Lineas.Sum(l => l.Cantidad))} unidades");

        // El stock inicial de la demo estaba fechado hoy: pasa al día anterior al primer movimiento.
        if (!soloProbar)
        {
            await cn.ExecuteAsync("UPDATE V_MV_Stock SET FECHA=@f WHERE TC='IR' AND FECHA>=@f", new { f = Inicio.AddDays(-1) });
            await cn.ExecuteAsync("UPDATE V_MA_ARTICULOS SET PUNTOPEDIDO=8 WHERE LTRIM(RTRIM(IDARTICULO)) LIKE 'BAZ%'");
        }

        // ---- Aportes iniciales en caja y banco ----
        var catalogo = await asientos.CatalogoAsync();
        output.WriteLine("Talonarios contables: " + string.Join(",", catalogo.Talonarios.Select(t => t.Codigo)));
        async Task AsientoAsync(DateTime fecha, string detalle, string debe, string haber, decimal importe)
        {
            if (await cn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM MV_ASIENTOS WHERE FECHA=@fecha AND LTRIM(RTRIM(DETALLE))=@detalle", new { fecha, detalle }) > 0) return;
            await asientos.GuardarAsync(new AsientoDetalle
            {
                Fecha = fecha, Tc = catalogo.Talonarios.Any(t => t.Codigo.Trim() == "CJA") ? "CJA" : catalogo.Talonarios[0].Codigo, Detalle = detalle,
                Renglones = [new() { Cuenta = debe, Debe = importe }, new() { Cuenta = haber, Haber = importe }]
            });
        }
        if (!soloProbar)
        {
            await AsientoAsync(Inicio.AddDays(-1), "Aporte inicial en efectivo", Caja, "21301", 600_000);
            await AsientoAsync(Inicio.AddDays(-1), "Aporte inicial en banco", Banco, "21301", 9_000_000);
        }

        // ---- Compras: cada quincena se repone lo que se va a vender, por proveedor según rubro ----
        var porRubro = new Dictionary<string, int[]> { ["0002"] = [2, 6], ["0003"] = [0, 8, 5], ["0004"] = [1, 3], ["0005"] = [4, 9, 7] };
        DateTime[] reposiciones = [new(2026, 10, 1), new(2026, 10, 15), new(2026, 11, 2), new(2026, 11, 16), new(2026, 12, 1), new(2026, 12, 9)];
        var stock = articulos.ToDictionary(a => a.Codigo, _ => 12);
        // Estos quedan sin reponer en la última compra: alimentan "para reponer" del dashboard de stock.
        var sinReposicion = new[] { "BAZ001", "BAZ004", "BAZ101", "BAZ202", "BAZ304" };
        var numeroFactura = 0;
        var unidad = contextoCompras.Unidad;
        for (var r = 0; r < reposiciones.Length; r++)
        {
            var desde = reposiciones[r];
            var hasta = r + 1 < reposiciones.Length ? reposiciones[r + 1] : Hoy.AddDays(1);
            var pedido = new List<(int Proveedor, string Articulo, int Cantidad)>();
            foreach (var a in articulos)
            {
                var demanda = plan.Where(v => v.Fecha >= desde && v.Fecha < hasta).SelectMany(v => v.Lineas).Where(l => l.Articulo == a.Codigo).Sum(l => l.Cantidad);
                var minimo = r == reposiciones.Length - 1 && sinReposicion.Contains(a.Codigo) ? 2 : 14;
                var comprar = Math.Max(0, demanda + minimo - stock[a.Codigo]);
                if (r == reposiciones.Length - 1 && sinReposicion.Contains(a.Codigo)) comprar = Math.Max(0, demanda + 2 - stock[a.Codigo]);
                stock[a.Codigo] += comprar - demanda;
                if (comprar == 0) continue;
                var opciones = porRubro.GetValueOrDefault(a.Rubro, [7]);
                pedido.Add((opciones[r % opciones.Length], a.Codigo, comprar));
            }
            foreach (var grupo in pedido.GroupBy(p => p.Proveedor).OrderBy(g => g.Key))
            {
                numeroFactura++;
                var disponibles = await compras.BuscarArticulosAsync("", unidad, deposito);
                var borrador = new CompraCargaBorrador
                {
                    Tipo = "FCC", Proveedor = proveedores[grupo.Key], Unidad = unidad, Motivo = contextoCompras.Motivo, Letra = "A",
                    Sucursal = (grupo.Key + 2).ToString().PadLeft(4, '0'), Numero = (1500 + numeroFactura).ToString().PadLeft(8, '0'),
                    Fecha = desde, FechaContable = desde, Vencimiento = desde.AddDays(30), Deposito = deposito, ServiciosGastosConfirmados = true,
                };
                foreach (var p in grupo)
                {
                    var a = disponibles.Single(x => x.Codigo.Trim() == p.Articulo);
                    borrador.Lineas.Add(new CompraCargaLinea
                    {
                        Descripcion = a.Descripcion, Articulo = a.Codigo, UnidadArticulo = a.Unidad, ArticuloHuella = a.Huella, Cantidad = p.Cantidad,
                        CostoUnitario = a.Costo, Neto = Math.Round(a.Costo * p.Cantidad, 2), Tasa = 21, Tratamiento = "Gravado", Cuenta = ""
                    });
                }
                borrador.TotalDocumento = borrador.Lineas.Sum(l => l.Neto) + borrador.Lineas.Sum(l => Math.Round(l.Neto * l.Tasa / 100, 2));
                var vista = await compras.PrepararAsync(borrador);
                Assert.True(vista.Errores.Count == 0, $"Compra {numeroFactura}: {string.Join(" | ", vista.Errores)}");
                if (soloProbar) break;
                await compras.RegistrarAsync(new CompraCargaRegistroSolicitud(Id($"compra-{numeroFactura}"), sesion.Id, borrador, vista.Huella));
            }
            if (soloProbar) break;
        }
        output.WriteLine($"Compras: {numeroFactura}");

        // ---- Ventas ----
        var grabadas = 0;
        foreach (var v in soloProbar ? plan.Where(x => x.Contado).Take(1).Concat(plan.Where(x => !x.Contado).Take(1)) : plan)
        {
            var directa = new CargaComprobantesDirecta
            {
                Borrador = Id($"venta-borrador-{v.N}"), Tc = "FP", Cliente = v.Cliente, UnidadNegocio = "1", Deposito = deposito, Fecha = v.Fecha,
                Lineas = [.. v.Lineas.Select(l => new CargaComprobantesDirectaLinea { Articulo = l.Articulo, Cantidad = l.Cantidad })],
                Pagos = v.Contado ? [new() { CodigoMedioPago = v.Medio }] : []
            };
            if (await cn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM ALFACORE_VENTAS_CARGA_OPERACION WHERE Operacion=@o", new { o = Id($"venta-{v.N}") }) > 0) continue;
            var previsto = await ventas.ValidarDirectaAsync(directa, talonario.Talonario);
            if (soloProbar) { output.WriteLine($"Venta de prueba {v.N} ({(v.Contado ? "contado" : "cta cte")}) validada"); continue; }
            var resultado = await ventas.GrabarDirectaAsync(directa, talonario.Talonario, Id($"venta-{v.N}"), previsto.Huella);
            Assert.Equal("GRABADA", resultado.Estado);
            grabadas++;
        }
        output.WriteLine($"Ventas grabadas: {grabadas}");
        if (soloProbar) return;

        // ---- Cobranzas de cuenta corriente: octubre y noviembre casi todo, diciembre una parte ----
        var cobradas = 0;
        foreach (var cliente in clientes.Where(c => c.Ficha.Condicion != "1"))
        {
            var preparada = await cobranzas.PrepararDirectaAsync(cliente.Codigo, "1");
            var indice = 0;
            foreach (var doc in preparada.Documentos.OrderBy(d => d.Id))
            {
                indice++;
                var fechaFactura = await cn.ExecuteScalarAsync<DateTime>("SELECT FECHA FROM V_MV_CPTE WHERE ID=@Id", new { doc.Id });
                var fecha = fechaFactura.Date.AddDays(12 + indice % 4 * 4);
                if (fecha > Hoy || (fechaFactura.Month == 12 && indice % 3 != 0) || indice % 7 == 0) continue;
                var importe = indice % 6 == 0 ? Math.Round(doc.Saldo / 2, 2) : doc.Saldo;
                await cobranzas.CobrarAsync(new CobranzaSolicitud(Id($"cobro-{cliente.Codigo}-{doc.Id}"), doc.Id, fecha, preparada.Talonarios[0].Talonario,
                    [new CobranzaPago(indice % 2 == 0 ? Banco : Caja, importe)]));
                cobradas++;
            }
        }
        output.WriteLine($"Cobranzas: {cobradas}");

        // ---- Pagos a proveedores: lo de octubre y la primera quincena de noviembre ----
        var pagadas = 0;
        foreach (var proveedor in proveedores)
        {
            var preparado = await pagos.PrepararAsync(proveedor, false);
            foreach (var doc in preparado.Comprobantes.Where(d => d.Fecha < new DateTime(2026, 11, 20)).OrderBy(d => d.Fecha))
            {
                var fecha = doc.Fecha.Date.AddDays(24);
                if (fecha > Hoy) continue;
                await pagos.GrabarAsync(new OrdenPagoSolicitud
                {
                    Operacion = Id($"pago-{proveedor}-{doc.Numero}"), Proveedor = proveedor, Fecha = fecha,
                    Comprobantes = [new(doc.Clave, doc.Saldo)], Medios = [new() { Cuenta = Banco, Importe = doc.Saldo }]
                });
                pagadas++;
            }
        }
        output.WriteLine($"Órdenes de pago: {pagadas}");

        // ---- Gastos del mes y depósitos semanales de la caja al banco ----
        foreach (var mes in new[] { 10, 11, 12 })
        {
            await AsientoAsync(new DateTime(2026, mes, 5), $"Alquiler del local {mes:00}/2026", "42206", Banco, 650_000);
            await AsientoAsync(new DateTime(2026, mes, 10), $"Luz {mes:00}/2026", "422070004", Banco, 98_400 + mes * 1_250);
            await AsientoAsync(new DateTime(2026, mes, 12), $"Teléfono e internet {mes:00}/2026", "422070001", Banco, 46_900);
            await AsientoAsync(new DateTime(2026, mes, 3), $"Artículos de limpieza {mes:00}/2026", "421020003", Caja, 28_500);
            await AsientoAsync(new DateTime(2026, mes, 8), $"Fletes y repartos {mes:00}/2026", "42215", Caja, 54_000);
        }
        for (var viernes = new DateTime(2026, 10, 9); viernes <= Hoy; viernes = viernes.AddDays(7))
        {
            var saldo = await cn.ExecuteScalarAsync<decimal>("SELECT ISNULL(SUM(CASE WHEN [DEBE-HABER]='D' THEN IMPORTE ELSE -IMPORTE END),0) FROM MV_ASIENTOS WHERE LTRIM(RTRIM(CUENTA))=@Caja AND FECHA<=@viernes", new { Caja, viernes });
            var deposito_ = Math.Floor((saldo - 200_000) / 10_000) * 10_000;
            if (deposito_ > 0) await AsientoAsync(viernes, $"Depósito de efectivo {viernes:dd/MM}", Banco, Caja, deposito_);
        }
    }
}
