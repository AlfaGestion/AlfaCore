using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using AlfaCore.Models;
using AlfaCore.Services;
using Dapper;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.SqlClient;
using Xunit;
using Xunit.Abstractions;

namespace AlfaCore.Tests;

public sealed class SiembraDemosFactAttribute : FactAttribute
{
    public SiembraDemosFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ALFACORE_SIEMBRA_DEMOS")))
            Skip = "Siembra de datos de las demos de venta: requiere ALFACORE_SIEMBRA_DEMOS y ALFACORE_TEST_SQL sobre una base AW_DEMO*.";
    }
}

/// <summary>
/// Pone al día y carga con datos de ejemplo una demo de venta (la que indique ALFACORE_TEST_SQL), con los
/// mismos servicios que usa la aplicación. Comercios, bares y distribuidoras: costos, clientes, proveedores,
/// compras, ventas, cobranzas, pagos y gastos. Servicios técnicos: clientes, tickets y partes de horas.
/// No es una prueba: corre solo a pedido. Después hay que guardar el estado de la demo (Administrar → Demos),
/// si no la restauración nocturna la vuelve atrás. La demo Bazar tiene su propio sembrador.
/// </summary>
public sealed class SiembraDemosTests(ITestOutputHelper output)
{
    private const string Caja = "111010001", MercadoPago = "111010004", Banco = "111020001";
    private static readonly DateTime Inicio = new(2026, 11, 2);
    private static readonly DateTime Hoy = new(2026, 12, 16);

    private static readonly string[] Bares = ["BARES", "BAR", "RESTO", "PIZZA", "HELAD", "PANAD"];
    private static readonly string[] Distribuidoras = ["DISTR", "MAYOR", "LIMPI", "CORRA"];
    private static readonly string[] Servicios = ["SERVI", "SOPOR", "TALLE", "ABONO"];

    private static readonly Dictionary<string, string[]> ProveedoresPorDemo = new()
    {
        ["BARES"] = ["Tostadero Del Puerto SA", "Panificados La Estación SRL", "Lácteos Sierra Chica SA", "Bebidas Atlántico SA"],
        ["BAR"] = ["Cervecería Del Sur SA", "Bebidas Atlántico SA", "Frigorífico La Loma SRL", "Panificados La Estación SRL"],
        ["RESTO"] = ["Frigorífico La Loma SRL", "Verdulería Mayorista El Surco", "Bodega Los Álamos SA", "Bebidas Atlántico SA"],
        ["PIZZA"] = ["Molino San Telmo SA", "Lácteos Sierra Chica SA", "Frigorífico La Loma SRL", "Bebidas Atlántico SA"],
        ["HELAD"] = ["Insumos Heladeros Polar SRL", "Lácteos Sierra Chica SA", "Frutas del Valle SRL", "Envases Costa SA"],
        ["PANAD"] = ["Molino San Telmo SA", "Lácteos Sierra Chica SA", "Insumos Pasteleros Dulce SRL", "Envases Costa SA"],
        ["COMER"] = ["Molino San Telmo SA", "Lácteos Sierra Chica SA", "Distribuidora de Almacén Norte SA", "Limpieza Total SRL"],
        ["ROPA"] = ["Textil Avellaneda SA", "Confecciones Once SRL", "Calzados del Oeste SA", "Accesorios Urbanos SRL"],
        ["FERRE"] = ["Herramientas Industriales Quilmes SA", "Pinturas Río SRL", "Bulonera Central SA", "Sanitarios del Plata SRL"],
        ["KIOSC"] = ["Golosinas Mayorista Sur SA", "Bebidas Atlántico SA", "Distribuidora de Cigarrillos Puerto SRL", "Snacks Pampa SRL"],
        ["LIBRE"] = ["Papelera Rosario SA", "Editorial Horizonte SRL", "Útiles Escolares Lanús SA", "Insumos Gráficos Sur SRL"],
        ["ELECT"] = ["Cables Pampeanos SA", "Iluminación Norte SRL", "Materiales Eléctricos Volt SA", "Tableros y Protecciones SRL"],
        ["PETSH"] = ["Alimentos para Mascotas Pampa SA", "Veterinaria Mayorista Sur SRL", "Accesorios Pet SRL", "Acuarios del Litoral"],
        ["DIETE"] = ["Frutos Secos Cuyo SA", "Cereales Integrales SRL", "Naturales del Delta SRL", "Suplementos Andinos SA"],
        ["DISTR"] = ["Embotelladora Pampeana SA", "Cervecería Del Sur SA", "Aguas de la Sierra SA", "Bodega Los Álamos SA"],
        ["MAYOR"] = ["Molino San Telmo SA", "Aceitera del Litoral SA", "Conservas Mar Azul SA", "Lácteos Sierra Chica SA"],
        ["LIMPI"] = ["Química Industrial Berazategui SA", "Papelera Rosario SA", "Plásticos Modelo SRL", "Aerosoles del Sur SRL"],
        ["CORRA"] = ["Cementos del Centro SA", "Hierros Zárate SA", "Cerámica Andina SA", "Arenera La Barranca SRL"],
    };

    private sealed record Ficha(string Nombre, string Calle, string Localidad, string Documento, string TipoDoc, string Iva, string Condicion);
    private sealed record Linea(string Articulo, int Cantidad);
    private sealed record Venta(int N, DateTime Fecha, string Cliente, bool Contado, string Medio, List<Linea> Lineas);
    private sealed record Articulo(string Codigo, decimal Precio, string Rubro);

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

    private static readonly Ficha[] Particulares =
    [
        new("María Fernanda Gómez", "Alsina 2140", "Mar del Plata", "31245876", "3", "3", "1"),
        new("Carlos Alberto Ruiz", "Rivadavia 1877", "Mar del Plata", "24587123", "3", "3", "1"),
        new("Lucía Benítez", "Mitre 455", "Miramar", "36412985", "3", "3", "1"),
        new("Jorge Daniel Pereyra", "Sarmiento 90", "Necochea", "20345671", "3", "3", "1"),
        new("Silvina Acosta", "Moreno 1320", "Mar del Plata", "29874563", "3", "3", "1"),
        new("Martín Sosa", "Güemes 3012", "Mar del Plata", "33569812", "3", "3", "1"),
    ];

    private static readonly Ficha[] Empresas =
    [
        new("Hotel Costa Azul SRL", "Av. Costanera 1250", "Mar del Plata", Cuit("3071234501"), "1", "1", "3"),
        new("Restaurante Doña Rosa", "San Martín 845", "Tandil", Cuit("2723456701"), "1", "1", "3"),
        new("Cabañas del Bosque SA", "Camino de los Pinos 320", "Villa Gesell", Cuit("3070987601"), "1", "1", "3"),
        new("Cooperativa Escolar Belgrano", "Belgrano 560", "Balcarce", Cuit("3065432101"), "1", "4", "3"),
        new("Estudio Contable Ferrari", "Independencia 1544", "Mar del Plata", Cuit("2025888901"), "1", "1", "3"),
        new("Constructora Los Robles SA", "Av. Champagnat 2100", "Mar del Plata", Cuit("3070112201"), "1", "1", "3"),
    ];

    [SiembraDemosFact]
    public async Task Sembrar()
    {
        var cs = Environment.GetEnvironmentVariable("ALFACORE_TEST_SQL")!;
        using var runtime = new CargaComprobantesArcaRuntime();
        await using var cn = new SqlConnection(cs);
        await cn.OpenAsync();
        var baseDatos = (await cn.ExecuteScalarAsync<string>("SELECT DB_NAME()"))!;
        Assert.StartsWith("AW_DEMO", baseDatos);
        Assert.NotEqual("AW_DEMOBAZAR", baseDatos);
        Assert.Equal("SI", await cn.ExecuteScalarAsync<string>("SELECT LTRIM(RTRIM(VALOR)) FROM TA_CONFIGURACION WHERE CLAVE='VENTA_DEMO'"));
        var demo = baseDatos["AW_DEMO".Length..];
        Guid Id(string clave) => new(MD5.HashData(Encoding.UTF8.GetBytes($"demo-{demo}|{clave}")));

        var usuario = (await cn.ExecuteScalarAsync<string>("SELECT TOP 1 LTRIM(RTRIM(NOMBRE)) FROM TA_USUARIOS WHERE NOMBRE LIKE 'demo.%'"))!;
        var sesion = new SessionDto();
        var info = await cn.QuerySingleAsync<AppUserSessionInfo>("SELECT LTRIM(RTRIM(NOMBRE)) UserName,LTRIM(RTRIM(SISTEMA)) SystemCode FROM TA_USUARIOS WHERE NOMBRE=@usuario", new { usuario });
        var sessions = Proxy<ISessionService>((m, _) => m.Name switch { "GetActiveSession" => sesion, "GetConnectionString" => cs, _ => null });
        var users = Proxy<IAppUserSessionService>((m, _) => m.Name switch { "get_IsAuthenticated" => true, "IsAuthorizedForSession" => true, "GetCurrentUserName" => info.UserName, "get_CurrentUser" => info, _ => null });
        var perms = Proxy<IPermissionService>((_, _) => Task.FromResult(true));

        await PonerAlDiaAsync(cn, runtime, sessions, cs, usuario);

        var cuentas = new CuentasComercialesService(runtime.Configuration, sessions, runtime.Events, new CuentasComercialesValidator(runtime.Configuration, sessions), users, perms);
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

        var esDistribuidora = Distribuidoras.Contains(demo);
        var esBar = Bares.Contains(demo);
        var clientes = new List<(string Codigo, Ficha Ficha)>();
        foreach (var f in esDistribuidora ? Empresas.Concat(Particulares.Take(2)) : Particulares.Concat(Empresas.Take(Servicios.Contains(demo) ? 6 : 3)))
            clientes.Add((await CuentaAsync(CuentaComercialTipo.Cliente, f, "1"), f));

        if (Servicios.Contains(demo))
        {
            await SembrarServiciosAsync(cn, demo, runtime, sessions, usuario, clientes.Select(c => (c.Codigo, c.Ficha.Nombre)).ToList());
            return;
        }

        var proveedores = new List<string>();
        var n = 0;
        foreach (var nombre in ProveedoresPorDemo[demo])
        {
            n++;
            proveedores.Add(await CuentaAsync(CuentaComercialTipo.Proveedor,
                new(nombre, $"Ruta 2 km {20 + n * 7}", "Mar del Plata", Cuit($"30{Math.Abs(nombre.Sum(c => c) * 7919 % 100000000):00000000}"), "1", "1", "3"), "2"));
        }
        output.WriteLine($"{demo}: clientes {clientes.Count} · proveedores {proveedores.Count}");

        // La plantilla trae filas repetidas y a medio cargar en TA_CUENTASIVA, y con ellas las compras no abren.
        // Se quitan solo las que no tienen cuentas de compras y coinciden en IVA con una fila completa.
        var repetidas = await cn.ExecuteAsync("""
            DELETE p FROM TA_CUENTASIVA p
            WHERE p.C_CFI_CTACPRA IS NULL AND p.C_CFI_PERCIB IS NULL AND p.C_CFI_PERCIVA IS NULL
              AND EXISTS (SELECT 1 FROM TA_CUENTASIVA c WHERE c.C_CFI_CTACPRA IS NOT NULL
                          AND c.CFI_IVARI=p.CFI_IVARI AND c.CFI_RETPERC=p.CFI_RETPERC AND c.DFI_IVARI=p.DFI_IVARI)
            """);
        if (repetidas > 0) output.WriteLine($"TA_CUENTASIVA: {repetidas} filas repetidas quitadas");

        // ---- Costos y punto de pedido: la plantilla solo trae precios de venta ----
        await cn.ExecuteAsync("UPDATE V_MA_ARTICULOS SET COSTO=ROUND(PRECIO1/1.21*0.6,0) WHERE ISNULL(COSTO,0)=0 AND ISNULL(PRECIO1,0)>0");
        await cn.ExecuteAsync("UPDATE V_MA_ARTICULOS SET PUNTOPEDIDO=8 WHERE ISNULL(PUNTOPEDIDO,0)=0 AND ISNULL(PRECIO1,0)>0");
        await cn.ExecuteAsync("UPDATE V_MV_Stock SET FECHA=@f WHERE TC='IR' AND FECHA>=@f", new { f = Inicio.AddDays(-1) });

        var repo = new CargaComprobantesRepository();
        var planner = new CargaComprobantesPlanificador(repo);
        var sender = new CargaComprobantesElectronicaEmisor(runtime.Config, runtime.Wsaa, runtime.Wsfe, runtime.Events);
        var emision = new CargaComprobantesEmisionService(planner, new(planner, new()), sender, runtime.Config, runtime.Events);
        var ventas = new CargaComprobantesService(sessions, users, perms, runtime.Events, repo, new(runtime.Config, runtime.Wsaa, runtime.Wsfe), sender, emision, null!, null!, null, null!);
        var compras = new CompraCargaService(sessions, users, perms, runtime.Events, null!);
        var cobranzas = new CobranzasService(sessions, users, perms, runtime.Events);
        var pagos = new OrdenPagoService(sessions, users, perms, runtime.Events);
        var asientos = new AsientosService(sessions, users, perms, runtime.Events);

        var talonario = (await ventas.GetContextoAsync()).TalonariosDirecta.First(t => t.Tc == "FP");
        const string deposito = "1";
        var contextoCompras = await compras.ContextoAsync();

        // ---- Plan de ventas (determinístico) ----
        var articulos = (await cn.QueryAsync<Articulo>("SELECT LTRIM(RTRIM(IDARTICULO)) Codigo, CONVERT(decimal(18,2),PRECIO1) Precio, LTRIM(RTRIM(ISNULL(IDRUBRO,''))) Rubro FROM V_MA_ARTICULOS WHERE ISNULL(PRECIO1,0)>0 ORDER BY IDARTICULO")).ToList();
        var azar = new Random(BitConverter.ToInt32(MD5.HashData(Encoding.UTF8.GetBytes(demo))));
        var cuentaCorriente = clientes.Where(c => c.Ficha.Condicion != "1").ToList();
        var contados = clientes.Where(c => c.Ficha.Condicion == "1").ToList();
        var plan = new List<Venta>();
        var numero = 0;
        for (var dia = Inicio; dia <= Hoy; dia = dia.AddDays(1))
        {
            if (dia.DayOfWeek == DayOfWeek.Sunday && !esBar) continue;
            var cantidad = esBar ? azar.Next(4, 7) : esDistribuidora ? azar.Next(1, 4) : azar.Next(2, 4);
            if (dia.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) cantidad += 2;
            if (dia == Hoy) cantidad = Math.Max(cantidad, 4);
            for (var i = 0; i < cantidad; i++)
            {
                numero++;
                var cliente = "112010001";
                var contado = true;
                if (esDistribuidora && numero % 5 != 0)
                {
                    var c = cuentaCorriente[azar.Next(cuentaCorriente.Count)];
                    cliente = c.Codigo; contado = false;
                }
                else if (!esBar && numero % 7 == 0)
                {
                    var c = numero % 14 == 0 ? cuentaCorriente[azar.Next(cuentaCorriente.Count)] : contados[azar.Next(contados.Count)];
                    cliente = c.Codigo; contado = c.Ficha.Condicion == "1";
                }
                var lineas = new List<Linea>();
                var renglones = Math.Min(articulos.Count, contado ? azar.Next(1, 4) : azar.Next(3, 6));
                while (lineas.Count < renglones)
                {
                    var a = articulos[azar.Next(articulos.Count)];
                    if (lineas.Any(l => l.Articulo == a.Codigo)) continue;
                    // Lo caro se vende de a uno; lo barato, de a varios.
                    var tope = a.Precio > 50_000 ? 2 : contado ? 3 : 8;
                    lineas.Add(new(a.Codigo, contado || a.Precio > 50_000 ? azar.Next(1, tope) : azar.Next(2, tope)));
                }
                var medio = azar.Next(100) switch { < 55 => Caja, < 80 => MercadoPago, _ => Banco };
                plan.Add(new(numero, dia, cliente, contado, medio, lineas));
            }
        }
        output.WriteLine($"Plan: {plan.Count} ventas");

        // ---- Aportes iniciales: alcanzan para pagar la primera reposición ----
        var catalogo = await asientos.CatalogoAsync();
        async Task AsientoAsync(DateTime fecha, string detalle, string debe, string haber, decimal importe)
        {
            if (await cn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM MV_ASIENTOS WHERE FECHA=@fecha AND LTRIM(RTRIM(DETALLE))=@detalle", new { fecha, detalle }) > 0) return;
            await asientos.GuardarAsync(new AsientoDetalle
            {
                Fecha = fecha, Tc = catalogo.Talonarios.Any(t => t.Codigo.Trim() == "CJA") ? "CJA" : catalogo.Talonarios[0].Codigo, Detalle = detalle,
                Renglones = [new() { Cuenta = debe, Debe = importe }, new() { Cuenta = haber, Haber = importe }]
            });
        }
        var costoTotal = Math.Ceiling(plan.SelectMany(v => v.Lineas).Sum(l => l.Cantidad * articulos.First(a => a.Codigo == l.Articulo).Precio) * 0.6m / 100_000) * 100_000;
        await AsientoAsync(Inicio.AddDays(-1), "Aporte inicial en efectivo", Caja, "21301", 400_000);
        await AsientoAsync(Inicio.AddDays(-1), "Aporte inicial en banco", Banco, "21301", costoTotal + 3_000_000);

        // ---- Compras: cada quincena se repone lo que se va a vender ----
        DateTime[] reposiciones = [Inicio, new(2026, 11, 16), new(2026, 12, 1), new(2026, 12, 9)];
        var stock = articulos.ToDictionary(a => a.Codigo, _ => 0);
        // Algunos quedan bajo el punto de pedido: alimentan "para reponer" del dashboard de stock.
        var sinReposicion = articulos.Where((_, i) => i % 6 == 1).Select(a => a.Codigo).ToHashSet();
        var rubros = articulos.Select(a => a.Rubro).Distinct().OrderBy(r => r).ToList();
        var numeroFactura = 0;
        var compradas = await cn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM C_MV_Cpte WHERE TC='FCC'") > 0;
        for (var r = 0; !compradas && r < reposiciones.Length; r++)
        {
            var desde = reposiciones[r];
            var hasta = r + 1 < reposiciones.Length ? reposiciones[r + 1] : Hoy.AddDays(1);
            var ultima = r == reposiciones.Length - 1;
            var pedido = new List<(int Proveedor, string Articulo, int Cantidad)>();
            foreach (var a in articulos)
            {
                var demanda = plan.Where(v => v.Fecha >= desde && v.Fecha < hasta).SelectMany(v => v.Lineas).Where(l => l.Articulo == a.Codigo).Sum(l => l.Cantidad);
                var minimo = ultima && sinReposicion.Contains(a.Codigo) ? 3 : a.Precio > 50_000 ? 10 : 16;
                var comprar = Math.Max(0, demanda + minimo - stock[a.Codigo]);
                stock[a.Codigo] += comprar - demanda;
                if (comprar == 0) continue;
                pedido.Add(((rubros.IndexOf(a.Rubro) + (r % 2)) % proveedores.Count, a.Codigo, comprar));
            }
            foreach (var grupo in pedido.GroupBy(p => p.Proveedor).OrderBy(g => g.Key))
            {
                numeroFactura++;
                var disponibles = await compras.BuscarArticulosAsync("", contextoCompras.Unidad, deposito);
                var borrador = new CompraCargaBorrador
                {
                    Tipo = "FCC", Proveedor = proveedores[grupo.Key], Unidad = contextoCompras.Unidad, Motivo = contextoCompras.Motivo, Letra = "A",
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
                await compras.RegistrarAsync(new CompraCargaRegistroSolicitud(Id($"compra-{numeroFactura}"), sesion.Id, borrador, vista.Huella));
            }
        }
        output.WriteLine($"Compras: {numeroFactura}");

        // ---- Ventas ----
        var grabadas = 0;
        foreach (var v in plan)
        {
            var directa = new CargaComprobantesDirecta
            {
                Borrador = Id($"venta-borrador-{v.N}"), Tc = "FP", Cliente = v.Cliente, UnidadNegocio = "1", Deposito = deposito, Fecha = v.Fecha,
                Lineas = [.. v.Lineas.Select(l => new CargaComprobantesDirectaLinea { Articulo = l.Articulo, Cantidad = l.Cantidad })],
                Pagos = v.Contado ? [new() { CodigoMedioPago = v.Medio }] : []
            };
            if (await cn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM ALFACORE_VENTAS_CARGA_OPERACION WHERE Operacion=@o", new { o = Id($"venta-{v.N}") }) > 0) continue;
            var previsto = await ventas.ValidarDirectaAsync(directa, talonario.Talonario);
            var resultado = await ventas.GrabarDirectaAsync(directa, talonario.Talonario, Id($"venta-{v.N}"), previsto.Huella);
            Assert.Equal("GRABADA", resultado.Estado);
            grabadas++;
        }
        output.WriteLine($"Ventas grabadas: {grabadas}");

        // ---- Cobranzas de cuenta corriente: la mayoría de lo viejo, una parte de lo reciente ----
        var cobradas = 0;
        foreach (var cliente in cuentaCorriente)
        {
            var preparada = await cobranzas.PrepararDirectaAsync(cliente.Codigo, "1");
            var indice = 0;
            foreach (var doc in preparada.Documentos.OrderBy(d => d.Id))
            {
                indice++;
                var fechaFactura = await cn.ExecuteScalarAsync<DateTime>("SELECT FECHA FROM V_MV_CPTE WHERE ID=@Id", new { doc.Id });
                var fecha = fechaFactura.Date.AddDays(10 + indice % 4 * 4);
                if (fecha > Hoy || (fechaFactura.Month == 12 && indice % 3 != 0) || indice % 7 == 0) continue;
                var importe = indice % 6 == 0 ? Math.Round(doc.Saldo / 2, 2) : doc.Saldo;
                await cobranzas.CobrarAsync(new CobranzaSolicitud(Id($"cobro-{cliente.Codigo}-{doc.Id}"), doc.Id, fecha, preparada.Talonarios[0].Talonario,
                    [new CobranzaPago(indice % 2 == 0 ? Banco : Caja, importe)]));
                cobradas++;
            }
        }
        output.WriteLine($"Cobranzas: {cobradas}");

        // ---- Pagos a proveedores: la primera reposición ----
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

        // ---- Gastos del mes ----
        foreach (var mes in new[] { 11, 12 })
        {
            await AsientoAsync(new DateTime(2026, mes, 5), $"Alquiler del local {mes:00}/2026", "42206", Banco, 650_000);
            await AsientoAsync(new DateTime(2026, mes, 10), $"Luz {mes:00}/2026", "422070004", Banco, 98_400 + mes * 1_250);
            await AsientoAsync(new DateTime(2026, mes, 12), $"Teléfono e internet {mes:00}/2026", "422070001", Banco, 46_900);
            await AsientoAsync(new DateTime(2026, mes, 3), $"Artículos de limpieza {mes:00}/2026", "421020003", Caja, 28_500);
            await AsientoAsync(new DateTime(2026, mes, 8), $"Fletes y repartos {mes:00}/2026", "42215", Caja, 54_000);
        }
    }

    /// <summary>Actualizaciones de base y menú completo para el usuario demo, igual que al crear la demo.</summary>
    private async Task PonerAlDiaAsync(SqlConnection cn, CargaComprobantesArcaRuntime runtime, ISessionService sessions, string cs, string usuario)
    {
        var raiz = new DirectoryInfo(AppContext.BaseDirectory);
        while (raiz is not null && !Directory.Exists(Path.Combine(raiz.FullName, "src", "AlfaCore"))) raiz = raiz.Parent;
        var web = Path.Combine(raiz!.FullName, "src", "AlfaCore");
        var env = Proxy<IWebHostEnvironment>((m, _) => m.Name switch { "get_ContentRootPath" => web, "get_EnvironmentName" => "Development", _ => null });
        var actualizaciones = new ActualizacionesService(runtime.Configuration, sessions, env, runtime.Events,
            new SqlServerEngineCheckService(sessions, runtime.Configuration), new DatabaseUpdatesRuntimeState());
        var pendientes = await actualizaciones.ExecutePendingAsync(new ActualizacionesRunRequest
        { UsuarioAccion = "demo:siembra", PcAccion = Environment.MachineName, ForzarRutaLocal = true, EsEjecucionAutomatica = true });
        var salteados = await actualizaciones.AplicarSalteadosAsync("demo:siembra", Environment.MachineName);
        output.WriteLine($"Actualizaciones: {pendientes.CantidadAplicada} + {salteados.CantidadAplicada} salteadas");

        var tipo = typeof(VentaDemoAdminService);
        var admin = new VentaDemoAdminService(runtime.Configuration, null!, null!, null!, null!, null!, runtime.Events);
        var filaTipo = tipo.GetNestedType("FilaBase", BindingFlags.NonPublic)!;
        var fila = Activator.CreateInstance(filaTipo)!;
        var partes = new SqlConnectionStringBuilder(cs);
        foreach (var (nombre, valor) in new[] { ("DbServer", partes.DataSource), ("DbName", partes.InitialCatalog), ("DbUser", partes.UserID), ("DbPassword", partes.Password) })
            filaTipo.GetProperty(nombre)!.SetValue(fila, valor);
        var negocio = await cn.ExecuteScalarAsync<string>("SELECT LTRIM(RTRIM(VALOR)) FROM TA_CONFIGURACION WHERE CLAVE='NOMBRE'");
        await (Task)tipo.GetMethod("PrepararBaseDemoAsync", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(admin, [fila, usuario, negocio, CancellationToken.None])!;
    }

    private async Task SembrarServiciosAsync(SqlConnection cn, string demo, CargaComprobantesArcaRuntime runtime, ISessionService sessions,
        string usuario, List<(string Codigo, string Nombre)> clientes)
    {
        string[] trabajos = demo switch
        {
            "TALLE" => ["Service de los 20.000 km", "Ruido en el tren delantero", "Cambio de pastillas y discos", "No arranca en frío",
                "Luz de motor encendida", "Alineación y balanceo", "Cambio de correa de distribución", "Aire acondicionado no enfría",
                "Revisión antes de un viaje", "Cambio de batería", "Pérdida de líquido refrigerante", "Embrague duro"],
            "ABONO" => ["La alarma se dispara sola", "Cámara del depósito sin imagen", "Alta de usuario en el monitoreo", "Sensor de la puerta trasera sin respuesta",
                "Cambio de batería de la central", "Instalación de dos cámaras nuevas", "No llegan las notificaciones al celular", "Mantenimiento preventivo del mes",
                "Sirena exterior dañada por el granizo", "Cambio de clave de la central", "Revisión de grabaciones", "Control remoto perdido"],
            _ => ["La PC enciende muy lento", "Sin conexión a la impresora de red", "Configurar el correo en una notebook nueva", "El sistema de facturación no abre",
                "Wifi inestable en la oficina", "Recuperar archivos borrados", "Backup nocturno con error", "Instalar antivirus en los puestos",
                "Cambio de disco por uno SSD", "Pantalla azul al iniciar", "Alta de usuario en el dominio", "Migrar correo a la nube"],
        };
        var tickets = new TicketsService(runtime.Configuration, sessions, runtime.Events, null!);
        var tecnicos = (await cn.QueryAsync<string>("SELECT DISTINCT LTRIM(RTRIM(IdTecnico)) FROM TICK_TICKETS WHERE ISNULL(IdTecnico,'')<>''")).ToList();
        if (tecnicos.Count == 0) tecnicos = ["T01", "T02", "T03"];
        var azar = new Random(BitConverter.ToInt32(MD5.HashData(Encoding.UTF8.GetBytes(demo))));
        var creados = new List<(long Id, string Cliente, string Tecnico, DateTime Alta, string Titulo)>();
        for (var i = 0; i < 24; i++)
        {
            // La segunda vuelta de trabajos cae en otro cliente, así no se repiten títulos.
            var cliente = clientes[(i * 5 + 1 + i / trabajos.Length) % clientes.Count];
            var titulo = $"{trabajos[i % trabajos.Length]} — {cliente.Nombre}";
            if (await cn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM TICK_TICKETS WHERE Titulo=@titulo", new { titulo }) > 0) continue;
            var antiguedad = 23 - i; // del más viejo al más nuevo
            var estado = antiguedad > 8 ? "CERRADO" : (i % 4) switch { 0 => "NUEVO", 1 => "EN_PROCESO", 2 => "EN_ESPERA", _ => "EN_PROCESO" };
            var tecnico = tecnicos[i % tecnicos.Count];
            var id = await tickets.CreateAsync(new TicketCreateRequest
            {
                Titulo = titulo, Descripcion = $"{trabajos[i % trabajos.Length]}. Pedido de {cliente.Nombre}.", CodigoEstado = estado,
                Prioridad = azar.Next(0, 4), IdTecnico = tecnico, ClienteCodigo = cliente.Codigo, UsuarioAccion = usuario
            });
            var alta = Hoy.AddDays(-antiguedad * 2).AddHours(9 + i % 8).AddMinutes(azar.Next(60));
            if (alta.Date >= Hoy) alta = Hoy.AddHours(9).AddMinutes(azar.Next(90));
            var cierre = estado == "CERRADO" ? alta.AddDays(azar.Next(0, 3)).AddHours(2) : (DateTime?)null;
            await cn.ExecuteAsync("""
                UPDATE TICK_TICKETS SET FechaHoraAlta=@alta, FechaHoraModificacion=ISNULL(@cierre,@alta), FechaHoraCierre=@cierre WHERE IdTicket=@id;
                UPDATE TICK_ACTIVIDAD SET FechaHora=@alta WHERE IdTicket=@id;
                UPDATE TICK_ESTADOS_HIST SET FechaHora=@alta WHERE IdTicket=@id;
                """, new { id, alta, cierre });
            creados.Add((id, cliente.Codigo, tecnico, alta, trabajos[i % trabajos.Length]));
        }

        var partes = new PartesHorasService(runtime.Configuration, sessions, runtime.Events);
        var horas = 0;
        foreach (var t in creados)
            for (var k = 0; k < 2; k++)
            {
                var fecha = t.Alta.Date.AddDays(k);
                if (fecha > Hoy) continue;
                await partes.SaveAsync(new ParteHoraSaveRequest
                {
                    Fecha = fecha, ClienteCodigo = t.Cliente, IdTicket = t.Id, IdTecnico = t.Tecnico, Usuario = usuario,
                    Minutos = 30 * azar.Next(1, 7), Facturable = azar.Next(5) > 0,
                    Estado = fecha < Hoy.AddDays(-14) ? ParteHoraEstadoKeys.Aprobado : fecha < Hoy.AddDays(-5) ? ParteHoraEstadoKeys.Presentado : ParteHoraEstadoKeys.Borrador,
                    Descripcion = k == 0 ? $"Diagnóstico: {t.Titulo}" : $"Resolución: {t.Titulo}", UsuarioAccion = usuario
                });
                horas++;
            }
        output.WriteLine($"Tickets: {creados.Count} · partes de horas: {horas}");
    }

    private static T Proxy<T>(Func<MethodInfo, object?[]?, object?> f) where T : class
    {
        var p = DispatchProxy.Create<T, CargaComprobantesUiTests.EventOnlyProxy>();
        ((CargaComprobantesUiTests.EventOnlyProxy)(object)p).Handler = f;
        return p;
    }
}
