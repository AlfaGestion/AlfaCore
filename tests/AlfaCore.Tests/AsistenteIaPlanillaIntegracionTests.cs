using System.Reflection;
using AlfaCore.Models;
using AlfaCore.Services;
using AlfaCore.Services.ConsultasIa;
using ClosedXML.Excel;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Xunit;
using Xunit.Abstractions;

namespace AlfaCore.Tests;

/// <summary>
/// Alta de artículos desde una planilla contra una base de PRUEBAS (opt-in): ALFACORE_TEST_ASISTENTE_SQL con la conexión
/// y ALFACORE_TEST_ASISTENTE=1. Prepara la tarea como la prepara el Asistente IA y la ejecuta como el botón Confirmar.
/// Los artículos quedan grabados (códigos QAX*): correr solo contra la base de pruebas.
/// </summary>
public sealed class AsistenteIaPlanillaIntegracionTests(ITestOutputHelper output)
{
    private static T Proxy<T>(Func<MethodInfo, object?[]?, object?>? handler = null) where T : class
    {
        var proxy = DispatchProxy.Create<T, CargaComprobantesUiTests.EventOnlyProxy>();
        ((CargaComprobantesUiTests.EventOnlyProxy)(object)proxy).Handler = handler;
        return proxy;
    }

    private static object? Vacio(MethodInfo m) =>
        m.ReturnType == typeof(Task) ? Task.CompletedTask
        : m.ReturnType == typeof(Task<string>) ? Task.FromResult("PRUEBA")
        : m.ReturnType.IsGenericType && m.ReturnType.GetGenericTypeDefinition() == typeof(Task<>)
            ? typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(m.ReturnType.GetGenericArguments()[0])
                .Invoke(null, [m.ReturnType.GetGenericArguments()[0].IsValueType ? Activator.CreateInstance(m.ReturnType.GetGenericArguments()[0]) : null])
        : null;

    [Fact]
    public async Task PlanillaDeArticulos_PreparaSaltaLosExistentesYGraba()
    {
        var cs = Environment.GetEnvironmentVariable("ALFACORE_TEST_ASISTENTE_SQL");
        if (Environment.GetEnvironmentVariable("ALFACORE_TEST_ASISTENTE") != "1" || string.IsNullOrWhiteSpace(cs)) return;

        var sesiones = Proxy<ISessionService>((m, _) => m.Name == "GetConnectionString" ? cs : Vacio(m));
        var articulos = new ArticulosService(new ConfigurationBuilder().Build(), sesiones, Proxy<IAppEventService>((m, _) => Vacio(m)),
            Proxy<IArticuloImagenFtpService>((m, _) => Vacio(m)), Proxy<ICentralBasesService>((m, _) => Vacio(m)));
        // Usuario con acceso a Artículos (sin acceso, la tarea no se hace: lo controla EjecutarAsync).
        var menu = Proxy<IMenuService>((m, _) => m.Name == nameof(IMenuService.GetNodeByRouteAsync)
            ? Task.FromResult<ShellMenuNodeDto?>(new ShellMenuNodeDto()) : Vacio(m));
        var tareas = new ConsultasIaTareasService(menu, articulos, sesiones);

        await using var cn = new SqlConnection(cs);
        await cn.OpenAsync();
        var existente = await cn.QueryFirstAsync<(string Codigo, string Descripcion)>(
            "SELECT TOP (1) LTRIM(RTRIM(IDARTICULO)), LTRIM(RTRIM(DESCRIPCION)) FROM dbo.V_MA_ARTICULOS WHERE ISNULL(DESCRIPCION,'') <> '' AND IDARTICULO <> '*' ORDER BY IDARTICULO");
        var sufijo = DateTime.Now.ToString("HHmmss");
        byte[] bytes;
        using (var wb = new XLWorkbook())
        {
            var ws = wb.AddWorksheet("Lista");
            ws.Cell(1, 1).Value = "Lista de productos para cargar";
            string[] titulos = ["Cod. interno", "Producto", "Categoria", "Precio venta", "Costo"];
            for (var i = 0; i < titulos.Length; i++) ws.Cell(3, i + 1).Value = titulos[i];
            object?[][] filas =
            [
                [$"QAX{sufijo}1", $"Prueba IA yerba 1 kg {sufijo}", "ALMACEN", 3500, 2100],
                [$"QAX{sufijo}2", $"Prueba IA azucar 1 kg {sufijo}", "ALMACEN", "1.250", 800],
                ["", $"Prueba IA esponja {sufijo}", "LIMPIEZA", 450, null],
                [existente.Codigo, existente.Descripcion, "", 999, null],
                ["QAXSINDESC", "", "", 100, null]
            ];
            for (var r = 0; r < filas.Length; r++)
                for (var c = 0; c < filas[r].Length; c++)
                    if (filas[r][c] is { } v) ws.Cell(4 + r, c + 1).Value = v is string s ? s : Convert.ToDouble(v);
            using var ms = new MemoryStream();
            wb.SaveAs(ms);
            bytes = ms.ToArray();
        }

        var planilla = ConsultasIaPlanilla.Leer("articulos-prueba.xlsx", bytes);
        const string args = """{"columna_codigo":"Cod. interno","columna_descripcion":"Producto","columna_codigo_barra":"","columna_rubro":"Categoria","columna_unidad":"","columna_costo":"Costo","columna_precio":"Precio venta","rubro_para_todos":""}""";
        var (paraModelo, llamada) = await tareas.PrepararAltaDesdePlanillaAsync(planilla, args, veCostos: true);
        output.WriteLine(paraModelo);
        foreach (var a in llamada.Advertencias) output.WriteLine("Aviso: " + a);
        Assert.Null(llamada.Error);
        var tarea = Assert.IsType<ConsultasIaTareaDto>(llamada.Tarea);
        Assert.Equal(3, tarea.Altas!.Count);
        Assert.Contains(llamada.Advertencias, a => a.Contains("ya existen y no se tocan") && a.Contains(existente.Codigo));
        Assert.Contains(llamada.Advertencias, a => a.Contains("sin descripción"));
        Assert.Equal(1250m, tarea.Altas.Single(a => a.Codigo == $"QAX{sufijo}2").Precio);
        Assert.False(string.IsNullOrWhiteSpace(tarea.Altas.Single(a => a.Descripcion.Contains("ESPONJA")).Codigo));

        if (Environment.GetEnvironmentVariable("ALFACORE_TEST_ASISTENTE_GRABAR") != "1") return;
        var resultado = await tareas.EjecutarAsync(tarea);
        output.WriteLine(resultado);
        var codigos = tarea.Altas.Select(a => a.Codigo).ToArray();
        var grabados = (await cn.QueryAsync<(string Codigo, string Descripcion, decimal Costo)>(
            "SELECT LTRIM(RTRIM(IDARTICULO)), LTRIM(RTRIM(DESCRIPCION)), CONVERT(decimal(19,4), ISNULL(COSTO,0)) FROM dbo.V_MA_ARTICULOS WHERE LTRIM(RTRIM(IDARTICULO)) IN @codigos",
            new { codigos })).ToList();
        foreach (var g in grabados) output.WriteLine($"Grabado: {g.Codigo} {g.Descripcion} costo {g.Costo}");
        Assert.Equal(3, grabados.Count);
        Assert.Equal(2100m, grabados.Single(g => g.Codigo == $"QAX{sufijo}1").Costo);
    }

    [Fact]
    public async Task PlanillaDeClientes_PreparaSaltaLosExistentesYGraba()
    {
        var cs = Environment.GetEnvironmentVariable("ALFACORE_TEST_ASISTENTE_SQL");
        if (Environment.GetEnvironmentVariable("ALFACORE_TEST_ASISTENTE") != "1" || string.IsNullOrWhiteSpace(cs)) return;

        var sesiones = Proxy<ISessionService>((m, _) => m.Name == "GetConnectionString" ? cs : Vacio(m));
        var eventos = Proxy<IAppEventService>((m, _) => Vacio(m));
        var cuentas = new CuentasComercialesService(new ConfigurationBuilder().Build(), sesiones, eventos,
            new CuentasComercialesValidator(new ConfigurationBuilder().Build(), sesiones));
        var menu = Proxy<IMenuService>((m, _) => m.Name == nameof(IMenuService.GetNodeByRouteAsync)
            ? Task.FromResult<ShellMenuNodeDto?>(new ShellMenuNodeDto()) : Vacio(m));
        var clientes = new ConsultasIaClientesTareas(menu, cuentas, sesiones);

        await using var cn = new SqlConnection(cs);
        await cn.OpenAsync();
        var existente = await cn.QueryFirstAsync<string>(
            "SELECT TOP (1) LTRIM(RTRIM(RAZON_SOCIAL)) FROM dbo.VT_CLIENTES WHERE ISNULL(RAZON_SOCIAL,'') <> '' AND RAZON_SOCIAL NOT LIKE '%CONSUMIDOR%' ORDER BY CODIGO");
        var n = DateTime.Now.ToString("HHmmss");
        var cuit = AsistenteIaClientesPlanillaTests.Cuit("2" + n[..1] + n.PadLeft(8, '7')[..8]);
        var dni = "4" + n + "1";
        var csv = $"Cliente;CUIT/DNI;Direccion;Ciudad;Cond IVA;Telefono\n" +
                  $"Prueba IA Kiosco {n};{cuit};Mitre 123;Rosario;RI;341 555-0001\n" +
                  $"Prueba IA Juan {n};{dni};Sarmiento 45;Funes;;\n" +
                  $"{existente};;Calle 1;Rosario;;\n" +
                  $"Prueba IA Sin direccion {n};{dni[..7]}9;;;;\n";
        var planilla = ConsultasIaPlanilla.Leer("clientes.csv", System.Text.Encoding.UTF8.GetBytes(csv));
        const string args = """{"columna_razon_social":"Cliente","columna_documento":"CUIT/DNI","columna_calle":"Direccion","columna_numero":"","columna_localidad":"Ciudad","columna_provincia":"","columna_codigo_postal":"","columna_condicion_iva":"Cond IVA","columna_telefono":"Telefono","columna_email":"","columna_contacto":"","localidad_para_todos":"","provincia_para_todos":""}""";
        var (paraModelo, llamada) = await clientes.PrepararAsync(planilla, args);
        output.WriteLine(paraModelo);
        Assert.Null(llamada.Error);
        var tarea = Assert.IsType<ConsultasIaTareaDto>(llamada.Tarea);
        Assert.Equal(2, tarea.Clientes!.Count);
        Assert.Contains(llamada.Advertencias, a => a.Contains("ya existen y no se tocan"));
        Assert.Contains(llamada.Advertencias, a => a.Contains("no se cargan") && a.Contains("Sin direccion"));

        if (Environment.GetEnvironmentVariable("ALFACORE_TEST_ASISTENTE_GRABAR") != "1") return;
        var resultado = await clientes.EjecutarAsync(tarea.Clientes);
        output.WriteLine(resultado);
        var grabados = (await cn.QueryAsync<(string Codigo, string Razon, string Doc, string Calle)>(
            "SELECT LTRIM(RTRIM(CODIGO)), LTRIM(RTRIM(RAZON_SOCIAL)), LTRIM(RTRIM(NUMERO_DOCUMENTO)), LTRIM(RTRIM(CALLE)) FROM dbo.VT_CLIENTES WHERE RAZON_SOCIAL LIKE @r",
            new { r = $"Prueba IA % {n}" })).ToList();
        foreach (var g in grabados) output.WriteLine($"Grabado: {g.Codigo} {g.Razon} {g.Doc} {g.Calle}");
        Assert.Equal(2, grabados.Count);
    }

    [Fact]
    public async Task PlanillaDePrecios_CambiaElPrecioYLoDejaComoEstaba()
    {
        var cs = Environment.GetEnvironmentVariable("ALFACORE_TEST_ASISTENTE_SQL");
        if (Environment.GetEnvironmentVariable("ALFACORE_TEST_ASISTENTE") != "1" || string.IsNullOrWhiteSpace(cs)) return;
        var sesiones = Proxy<ISessionService>((m, _) => m.Name == "GetConnectionString" ? cs : Vacio(m));
        var articulos = new ArticulosService(new ConfigurationBuilder().Build(), sesiones, Proxy<IAppEventService>((m, _) => Vacio(m)),
            Proxy<IArticuloImagenFtpService>((m, _) => Vacio(m)), Proxy<ICentralBasesService>((m, _) => Vacio(m)));
        var menu = Proxy<IMenuService>((m, _) => m.Name == nameof(IMenuService.GetNodeByRouteAsync)
            ? Task.FromResult<ShellMenuNodeDto?>(new ShellMenuNodeDto()) : Vacio(m));
        var tareas = new ConsultasIaTareasService(menu, articulos, sesiones);

        await using var cn = new SqlConnection(cs);
        await cn.OpenAsync();
        // Solo artículos de prueba del asistente (QAX*).
        var clase = (await articulos.GetLookupDataAsync()).ClasePrecioVenta;
        var art = await cn.QueryFirstOrDefaultAsync<(string Codigo, string Descripcion, decimal Precio)>(
            $"SELECT TOP (1) LTRIM(RTRIM(IDARTICULO)), LTRIM(RTRIM(DESCRIPCION)), CONVERT(decimal(19,2), ISNULL(PRECIO{clase},0)) FROM dbo.V_MA_ARTICULOS WHERE IDARTICULO LIKE 'QAX%' AND ISNULL(PRECIO{clase},0) > 0 ORDER BY IDARTICULO");
        if (art.Codigo is null) return;
        var nuevo = art.Precio + 10;
        var csv = $"Codigo;Producto;Precio\n{art.Codigo};{art.Descripcion};{nuevo.ToString(System.Globalization.CultureInfo.GetCultureInfo("es-AR"))}\nNOEXISTE99;Algo nuevo;100\n";
        var planilla = ConsultasIaPlanilla.Leer("precios.csv", System.Text.Encoding.UTF8.GetBytes(csv));
        var (paraModelo, llamada) = await tareas.PrepararPreciosDesdePlanillaAsync(planilla,
            """{"columna_codigo":"Codigo","columna_codigo_barra":"","columna_descripcion":"Producto","columna_precio":"Precio","columna_costo":""}""", veCostos: true);
        output.WriteLine(paraModelo);
        Assert.Null(llamada.Error);
        var tarea = Assert.IsType<ConsultasIaTareaDto>(llamada.Tarea);
        Assert.Equal(nuevo, Assert.Single(tarea.Precios!.Valores).Precio);
        Assert.Contains(llamada.Advertencias, a => a.Contains("no se encontraron") && a.Contains("Algo nuevo"));

        if (Environment.GetEnvironmentVariable("ALFACORE_TEST_ASISTENTE_GRABAR") != "1") return;
        var hayBorrador = await cn.ExecuteScalarAsync<int>("SELECT CASE WHEN OBJECT_ID(N'dbo.V_MA_PRECIOS_BORRADOR', N'U') IS NULL THEN 0 ELSE 1 END") == 1;
        var ultimoBorrador = hayBorrador ? await cn.ExecuteScalarAsync<int>("SELECT ISNULL(MAX(ID), 0) FROM dbo.V_MA_PRECIOS_BORRADOR") : 0;
        try
        {
            var resultado = await tareas.EjecutarAsync(tarea);
            output.WriteLine(resultado);
            var grabado = await cn.ExecuteScalarAsync<decimal>($"SELECT CONVERT(decimal(19,2), ISNULL(PRECIO{clase},0)) FROM dbo.V_MA_ARTICULOS WHERE LTRIM(RTRIM(IDARTICULO)) = @c", new { c = art.Codigo });
            output.WriteLine($"{art.Codigo}: {art.Precio} -> {grabado}");
            // Con el borrador de precios activo el precio real no cambia: queda pendiente en el borrador.
            Assert.True(grabado == nuevo || resultado.Contains("Borrador de precios", StringComparison.Ordinal));
        }
        finally
        {
            // Lo deja como estaba, por el mismo camino.
            await articulos.AplicarLoteAsync(new ArticuloLoteRequest
            {
                Accion = ArticuloLoteAcciones.Valores,
                Valores = [new ArticuloLoteValor { Codigo = art.Codigo, Precio = art.Precio }]
            });
            // Con borrador: se descarta lo que agregó la prueba (como el botón Descartar, sin tocar las filas del maestro).
            if (hayBorrador)
                await cn.ExecuteAsync("DELETE FROM dbo.V_MA_PRECIOS_BORRADOR WHERE ID > @ultimo AND LTRIM(RTRIM(IdArticulo)) = @c AND UPPER(ISNULL(TipoLista, '')) <> 'M'",
                    new { ultimo = ultimoBorrador, c = art.Codigo });
        }
    }

    [Fact]
    public async Task ProveedoresPorPlanillaYClientePorChat_SePreparanYGraban()
    {
        var cs = Environment.GetEnvironmentVariable("ALFACORE_TEST_ASISTENTE_SQL");
        if (Environment.GetEnvironmentVariable("ALFACORE_TEST_ASISTENTE") != "1" || string.IsNullOrWhiteSpace(cs)) return;
        var sesiones = Proxy<ISessionService>((m, _) => m.Name == "GetConnectionString" ? cs : Vacio(m));
        var eventos = Proxy<IAppEventService>((m, _) => Vacio(m));
        var cuentas = new CuentasComercialesService(new ConfigurationBuilder().Build(), sesiones, eventos,
            new CuentasComercialesValidator(new ConfigurationBuilder().Build(), sesiones));
        var menu = Proxy<IMenuService>((m, _) => m.Name == nameof(IMenuService.GetNodeByRouteAsync)
            ? Task.FromResult<ShellMenuNodeDto?>(new ShellMenuNodeDto()) : Vacio(m));
        var servicio = new ConsultasIaClientesTareas(menu, cuentas, sesiones);
        var n = DateTime.Now.ToString("HHmmss");

        var csv = $"Proveedor;CUIT;Domicilio;Localidad\nPrueba IA Prov {n};{AsistenteIaClientesPlanillaTests.Cuit("30" + n + "21")};Ruta 9 km 5;Funes\nPrueba IA Prov sin cuit {n};;Mitre 1;Rosario\n";
        var planilla = ConsultasIaPlanilla.Leer("proveedores.csv", System.Text.Encoding.UTF8.GetBytes(csv));
        var (_, prov) = await servicio.PrepararAsync(ConsultasIaClientesTareas.HerramientaProveedores, planilla,
            """{"columna_razon_social":"Proveedor","columna_documento":"CUIT","columna_calle":"Domicilio","columna_numero":"","columna_localidad":"Localidad","columna_provincia":"","columna_codigo_postal":"","columna_condicion_iva":"","columna_telefono":"","columna_email":"","columna_contacto":"","localidad_para_todos":"","provincia_para_todos":""}""");
        foreach (var a in prov.Advertencias) output.WriteLine("Aviso: " + a);
        Assert.Null(prov.Error);
        var tareaProv = Assert.IsType<ConsultasIaTareaDto>(prov.Tarea);
        Assert.Equal(ConsultasIaTareaDto.TipoAltaProveedores, tareaProv.Tipo);
        Assert.Single(tareaProv.Clientes!);
        Assert.Contains(prov.Advertencias, a => a.Contains("no tiene CUIT ni DNI"));

        var dni = "3" + n + "7";
        var (_, cli) = await servicio.PrepararAsync(ConsultasIaClientesTareas.HerramientaChat, null,
            "{\"tipo\":\"cliente\",\"cuentas\":[{\"razon_social\":\"Prueba IA Chat " + n + "\",\"documento\":\"" + dni + "\",\"calle\":\"Belgrano 50\",\"numero\":\"\",\"localidad\":\"Rosario\",\"provincia\":\"\",\"codigo_postal\":\"\",\"condicion_iva\":\"\",\"telefono\":\"\",\"email\":\"\",\"contacto\":\"\"}]}");
        Assert.Null(cli.Error);
        var tareaCli = Assert.IsType<ConsultasIaTareaDto>(cli.Tarea);
        Assert.Equal(ConsultasIaTareaDto.TipoAltaClientes, tareaCli.Tipo);
        Assert.Contains("CONSUMIDOR", Assert.Single(tareaCli.Clientes!).IvaDescripcion, StringComparison.OrdinalIgnoreCase);

        if (Environment.GetEnvironmentVariable("ALFACORE_TEST_ASISTENTE_GRABAR") != "1") return;
        var tareas = new ConsultasIaTareasService(menu, Proxy<IArticulosService>(), sesiones, servicio);
        output.WriteLine(await tareas.EjecutarAsync(tareaProv));
        output.WriteLine(await tareas.EjecutarAsync(tareaCli));
        await using var cn = new SqlConnection(cs);
        Assert.Equal(1, await cn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.VT_PROVEEDORES WHERE RAZON_SOCIAL = @r", new { r = $"Prueba IA Prov {n}" }));
        Assert.Equal(1, await cn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.VT_CLIENTES WHERE RAZON_SOCIAL = @r", new { r = $"Prueba IA Chat {n}" }));
    }
}
