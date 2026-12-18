using System.Reflection;
using System.Text.Json;
using AlfaCore.Models;
using AlfaCore.Services;
using AlfaCore.Services.ConsultasIa;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>Etapa 2 de Alfi (2026-12-17): el mecanismo de acciones y las de Tickets, con un servicio de Tickets simulado.</summary>
public sealed class AlfiAccionesTests
{
    [Fact]
    public void CadaAccionTieneNombreUnicoPantallaYParametrosDescriptos()
    {
        var nombres = AlfiAcciones.Definiciones.Select(d => d.Nombre).ToList();
        Assert.Contains("cambiar_estado_ticket", nombres);
        Assert.Contains("crear_ticket", nombres);
        Assert.Equal(nombres.Count, nombres.Distinct().Count());
        // No puede chocar con una consulta de datos.
        Assert.Empty(nombres.Intersect(ConsultasIaHerramientas.Definiciones.Select(d => d.Nombre)));
        Assert.All(AlfiAcciones.Definiciones, d =>
        {
            Assert.True(d.Ruta.Length == 0 || d.Ruta.StartsWith('/'), d.Nombre); // vacía = personal (recordatorios)
            Assert.Equal(typeof(Task<AccionPreparada>), d.Metodo.ReturnType);
            Assert.All(d.Parametros, p => Assert.False(string.IsNullOrWhiteSpace(p.Descripcion), $"{d.Nombre}.{p.Nombre} sin descripción"));
            var f = d.ParaOpenAi()["function"]!;
            // Todas avisan si esperan «Confirmar» o se hacen en el momento (solo las personales sin riesgo, como crear un recordatorio).
            Assert.Contains(d.SinConfirmar ? "Se hace en el momento" : "Confirmar", f["description"]!.GetValue<string>());
            if (d.SinConfirmar) Assert.Equal("", d.Ruta);
        });
        var estado = AlfiAcciones.Buscar("cambiar_estado_ticket")!.ParaOpenAi()["function"]!["parameters"]!;
        Assert.Equal("integer", estado["properties"]!["numero"]!["type"]!.GetValue<string>());
        Assert.Equal(["numero", "estado"], estado["required"]!.AsArray().Select(x => x!.GetValue<string>()));
    }

    [Fact]
    public void LasAccionesSeOfrecenSoloSiElUsuarioVeLaPantalla()
    {
        static List<string> N(IEnumerable<System.Text.Json.Nodes.JsonObject> a) => a.Select(x => x["function"]!["name"]!.GetValue<string>()).ToList();
        Assert.Contains("cerrar_ticket".Replace("cerrar", "cambiar_estado"), N(AlfiAcciones.ParaOpenAi(ConsultasIaAccesos.DesdeRutas(["/tickets"]))));
        Assert.Contains("crear_ticket", N(AlfiAcciones.ParaOpenAi(ConsultasIaAccesos.Todas)));
        var sinTickets = N(AlfiAcciones.ParaOpenAi(ConsultasIaAccesos.DesdeRutas(["/ventas", "/tickets-viejos"])));
        Assert.DoesNotContain(sinTickets, n => n.Contains("ticket"));
        // Los recordatorios son personales: los tiene cualquiera, aunque no vea ninguna pantalla.
        Assert.Equal(["cancelar_recordatorio", "crear_recordatorio"], N(AlfiAcciones.ParaOpenAi(ConsultasIaAccesos.DesdeRutas([]))));
        // Sin el permiso "Hace tareas" no se ofrecen (HerramientasDeTareas recibe null).
        Assert.Null(ConsultasIaService.HerramientasDeTareas(null, false, null, null, false, null));
        var conAcciones = N(ConsultasIaService.HerramientasDeTareas(null, false, null, null, false, ConsultasIaAccesos.DesdeRutas(["/tickets"]))!.Cast<System.Text.Json.Nodes.JsonObject>());
        // Para ver sus recordatorios tiene una consulta de solo lectura (sin ella usaba "cancelar" para buscarlos).
        Assert.Contains(RecordatoriosAccionesAlfi.Ver, conAcciones);
        Assert.False(AlfiAcciones.EsAccion(RecordatoriosAccionesAlfi.Ver));
    }

    [Fact]
    public void ElegirSoloAceptaUnaCoincidenciaClara()
    {
        string?[] T(string s) => [s];
        var opciones = new[] { "Juan Pérez", "Juana Gómez", "Pedro" };
        Assert.Equal("Pedro", TicketsAccionesAlfi.Elegir(opciones, "pedro", T));
        Assert.Equal("Juan Pérez", TicketsAccionesAlfi.Elegir(opciones, "juan perez", T));
        Assert.Null(TicketsAccionesAlfi.Elegir(opciones, "juan", T)); // ambiguo
        Assert.Equal("Juana Gómez", TicketsAccionesAlfi.Elegir(opciones, "gomez", T));
        Assert.Null(TicketsAccionesAlfi.Elegir(opciones, "maria", T));
        Assert.Equal(5, AlfiAcciones.Convertir(JsonSerializer.SerializeToElement("5"), typeof(int)));
        Assert.Null(AlfiAcciones.Convertir(JsonSerializer.SerializeToElement("cinco"), typeof(int)));
    }

    // ---- flujo completo con Tickets simulado ---------------------------------------------------------------------------

    private sealed class Fake
    {
        public TicketDetailDto Ticket = new()
        {
            IdTicket = 77, Numero = 12, Titulo = "No imprime", CodigoEstado = TicketEstadoKeys.EnProceso, EstadoNombre = "En proceso",
            Prioridad = 1, IdTecnico = "", TecnicoNombre = "", ClienteNombre = "Sur Distribuidora"
        };
        public readonly List<object> Grabado = [];
        public readonly TicketLookupDto Lookups = new()
        {
            Estados = [new() { CodigoEstado = "EN_PROCESO", Nombre = "En proceso" }, new() { CodigoEstado = "CERRADO", Nombre = "Cerrado", EsCerrado = true }],
            Tecnicos = [new() { IdTecnico = "T1", Nombre = "Fernando Díaz", UsuarioAsociado = "fernando" }, new() { IdTecnico = "T2", Nombre = "Evelyn", UsuarioAsociado = "eve" }]
        };
    }

    private static (AlfiAcciones Acciones, Fake Fake) Armar(string usuario = "eve")
    {
        var fake = new Fake();
        var tickets = DispatchProxy.Create<ITicketsService, CargaComprobantesUiTests.EventOnlyProxy>();
        ((CargaComprobantesUiTests.EventOnlyProxy)(object)tickets).Handler = (m, a) => m.Name switch
        {
            "GetByNumeroAsync" => Task.FromResult<TicketDetailDto?>((int)a![0]! == fake.Ticket.Numero ? fake.Ticket : null),
            "GetLookupsAsync" => Task.FromResult(fake.Lookups),
            "QuickUpdateAsync" or "AddNoteAsync" or "SetSeguimientoAsync" => Grabar(fake, a![0]!),
            _ => throw new NotSupportedException(m.Name)
        };
        var users = DispatchProxy.Create<IAppUserSessionService, CargaComprobantesUiTests.EventOnlyProxy>();
        var info = new AppUserSessionInfo { UserName = usuario };
        ((CargaComprobantesUiTests.EventOnlyProxy)(object)users).Handler = (m, _) => m.Name == "get_CurrentUser" ? info : null;
        var sp = new ServiceCollection().AddSingleton(tickets).AddSingleton(users).AddScoped<TicketsAccionesAlfi>().AddScoped<AlfiAcciones>().BuildServiceProvider();
        return (sp.GetRequiredService<AlfiAcciones>(), fake);
    }

    private static Task Grabar(Fake f, object pedido)
    {
        f.Grabado.Add(pedido);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task PrepararNoGrabaYConfirmarHaceLoMismoQueLaPantalla()
    {
        var (acciones, fake) = Armar();
        var tickets = ConsultasIaAccesos.DesdeRutas(["/tickets"]);
        var (paraModelo, llamada) = await acciones.PrepararAsync("cambiar_estado_ticket", """{"numero":12,"estado":"cerrado","nota":"Se resolvió por teléfono"}""", tickets, true, default);

        Assert.Null(llamada.Error);
        Assert.Empty(fake.Grabado); // preparar no graba
        Assert.Contains("\"hecho\":false", paraModelo);
        var tarea = llamada.Tarea!;
        Assert.Equal(ConsultasIaTareaDto.TipoAccion, tarea.Tipo);
        Assert.Equal(ConsultasIaTareaDto.Pendiente, tarea.Estado);
        Assert.Contains("Cerrar el ticket 12", tarea.Resumen);
        Assert.Contains(llamada.Filas, f => (string)f[0]! == "Estado" && (string)f[1]! == "En proceso → Cerrado");

        var resultado = await acciones.EjecutarAsync(tarea, tickets, default);
        Assert.StartsWith("Listo", resultado);
        var cambio = Assert.IsType<TicketQuickUpdateRequest>(fake.Grabado[0]);
        Assert.Equal((77L, "CERRADO", "eve"), (cambio.IdTicket, cambio.CodigoEstado, cambio.UsuarioAccion));
        Assert.Equal("Se resolvió por teléfono", Assert.IsType<TicketNotaRequest>(fake.Grabado[1]).Texto);
    }

    [Fact]
    public async Task AlConfirmarSeVuelveAValidarConLosDatosYPermisosDeAhora()
    {
        var (acciones, fake) = Armar();
        var tickets = ConsultasIaAccesos.DesdeRutas(["/tickets"]);
        var (_, llamada) = await acciones.PrepararAsync("cambiar_estado_ticket", """{"numero":12,"estado":"Cerrado"}""", tickets, true, default);

        // Lo cerró otro mientras tanto: no se graba nada.
        fake.Ticket.CodigoEstado = "CERRADO";
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => acciones.EjecutarAsync(llamada.Tarea!, tickets, default));
        Assert.Contains("ya está en 'Cerrado'", ex.Message);
        // Le sacaron el acceso a Tickets.
        fake.Ticket.CodigoEstado = "EN_PROCESO";
        await Assert.ThrowsAsync<InvalidOperationException>(() => acciones.EjecutarAsync(llamada.Tarea!, ConsultasIaAccesos.DesdeRutas(["/ventas"]), default));
        Assert.Empty(fake.Grabado);
    }

    [Fact]
    public async Task SinPermisoOConDatosMalosNoQuedaTarea()
    {
        var (acciones, _) = Armar();
        var tickets = ConsultasIaAccesos.DesdeRutas(["/tickets"]);
        async Task<ConsultasIaLlamadaDto> P(string n, string a, ConsultasIaAccesos acc, bool hace = true) => (await acciones.PrepararAsync(n, a, acc, hace, default)).Llamada;

        Assert.Contains("no tiene acceso a la pantalla", (await P("agregar_nota_ticket", """{"numero":12,"texto":"x"}""", ConsultasIaAccesos.DesdeRutas(["/ventas"]))).Error);
        Assert.Contains("no tiene permiso", (await P("agregar_nota_ticket", """{"numero":12,"texto":"x"}""", tickets, hace: false)).Error);
        Assert.Contains("No existe el ticket número 99", (await P("agregar_nota_ticket", """{"numero":99,"texto":"x"}""", tickets)).Error);
        Assert.Contains("No existe el estado", (await P("cambiar_estado_ticket", """{"numero":12,"estado":"Volando"}""", tickets)).Error);
        Assert.Contains("Falta el dato 'texto'", (await P("agregar_nota_ticket", """{"numero":12}""", tickets)).Error);
        Assert.Contains("ya tiene prioridad Baja", (await P("cambiar_prioridad_ticket", """{"numero":12,"prioridad":"baja"}""", tickets)).Error);
        var l = await P("recordar_ticket", """{"numero":12,"fecha":"2020-01-01"}""", tickets);
        Assert.Contains("futura", l.Error);
        Assert.Null(l.Tarea);
    }

    [Fact]
    public async Task AsignarAMiUsaElTecnicoDelUsuario()
    {
        var (acciones, fake) = Armar("FERNANDO");
        var tickets = ConsultasIaAccesos.DesdeRutas(["/tickets"]);
        var (_, llamada) = await acciones.PrepararAsync("asignar_ticket", """{"numero":12,"tecnico":"a mí"}""", tickets, true, default);
        Assert.Null(llamada.Error);
        Assert.Contains("Fernando Díaz", llamada.Tarea!.Resumen);
        await acciones.EjecutarAsync(llamada.Tarea, tickets, default);
        Assert.Equal("T1", Assert.IsType<TicketQuickUpdateRequest>(fake.Grabado[0]).IdTecnico);

        var (sinTecnico, _) = Armar("alguien");
        var (_, otra) = await sinTecnico.PrepararAsync("asignar_ticket", """{"numero":12,"tecnico":"yo"}""", tickets, true, default);
        Assert.Contains("no está asociado a ningún técnico", otra.Error);
    }

    // ---- recordatorios -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task RecordatorioSeCreaEnElMomentoSinConfirmar()
    {
        var creados = new List<(string Texto, DateTime Cuando, int? Charla)>();
        var svc = DispatchProxy.Create<IRecordatoriosService, CargaComprobantesUiTests.EventOnlyProxy>();
        ((CargaComprobantesUiTests.EventOnlyProxy)(object)svc).Handler = (m, a) => m.Name switch
        {
            "CrearAsync" => Crear(creados, (string)a![0]!, (DateTime)a[1]!, (int?)a[2]),
            _ => throw new NotSupportedException(m.Name)
        };
        var sp = new ServiceCollection().AddSingleton(svc).AddScoped<ConsultasIaCharlaActual>().AddScoped<RecordatoriosAccionesAlfi>().AddScoped<AlfiAcciones>().BuildServiceProvider();
        var acciones = sp.GetRequiredService<AlfiAcciones>();
        sp.GetRequiredService<ConsultasIaCharlaActual>().IdConversacion = 77;
        var manana = DateTime.Today.AddDays(1);
        var nadie = ConsultasIaAccesos.DesdeRutas([]);

        var (paraModelo, l) = await acciones.PrepararAsync("crear_recordatorio",
            $$"""{"texto":"Mandarle un mensaje a Carlos","fecha":"{{manana:yyyy-MM-dd}}","hora":"9:00"}""", nadie, true, default);
        Assert.Null(l.Error);
        // Crear un recordatorio es rápido: se crea ya, en la charla donde se pidió, y queda como tarea hecha.
        Assert.Equal(("Mandarle un mensaje a Carlos", manana.AddHours(9), (int?)77), creados.Single());
        Assert.Contains("\"hecho\":true", paraModelo);
        Assert.Equal(ConsultasIaTareaDto.Hecha, l.Tarea!.Estado);
        Assert.StartsWith("Listo", l.Tarea.Resultado);
        Assert.Contains("Mandarle un mensaje a Carlos", l.Tarea.Resumen);
        Assert.Contains(l.Filas, f => (string)f[0]! == "Cuándo" && ((string)f[1]!).Contains("a las 09:00"));

        // Hora pasada o mal escrita: no queda tarea.
        var ayer = DateTime.Today.AddDays(-1);
        Assert.Contains("ya pasó", (await acciones.PrepararAsync("crear_recordatorio",
            $$"""{"texto":"x","fecha":"{{ayer:yyyy-MM-dd}}","hora":"10:00"}""", nadie, true, default)).Llamada.Error);
        Assert.Contains("HH:MM", (await acciones.PrepararAsync("crear_recordatorio",
            $$"""{"texto":"x","fecha":"{{manana:yyyy-MM-dd}}","hora":"9 de la mañana"}""", nadie, true, default)).Llamada.Error);
        Assert.Throws<InvalidOperationException>(() => RecordatoriosAccionesAlfi.FechaHora("2026-12-18", "24:00"));
        Assert.Equal(new DateTime(2026, 12, 18, 15, 30, 0), RecordatoriosAccionesAlfi.FechaHora("2026-12-18", "15:30"));
    }

    private static Task<long> Crear(List<(string, DateTime, int?)> creados, string texto, DateTime cuando, int? charla)
    {
        creados.Add((texto, cuando, charla));
        return Task.FromResult((long)creados.Count);
    }

    [Fact]
    public void ElHistorialLeDiceALaIaQuePasoConLoQuePreparo()
    {
        var llamadas = new List<ConsultasIaLlamadaDto>
        {
            new() { Herramienta = "crear_recordatorio", Tarea = new() { Tipo = ConsultasIaTareaDto.TipoAccion, Resumen = "Recordarte \"Tomar agua\"", Estado = ConsultasIaTareaDto.Hecha } },
            new() { Herramienta = "asignar_ticket", Tarea = new() { Tipo = ConsultasIaTareaDto.TipoAccion, Resumen = "Asignar el ticket 3", Estado = ConsultasIaTareaDto.Descartada } },
            new() { Herramienta = "ventas_resumen" }
        };
        var r = ConsultasIaService.ConEstadoDeTareas("Quedó preparado.", JsonSerializer.Serialize(llamadas));
        Assert.StartsWith("Quedó preparado.", r);
        Assert.Contains("Tomar agua\"\": YA SE HIZO", r);
        Assert.Contains("Asignar el ticket 3\": el usuario la descartó", r);
        // Sin tareas, la respuesta queda igual.
        Assert.Equal("Hola", ConsultasIaService.ConEstadoDeTareas("Hola", JsonSerializer.Serialize(new[] { llamadas[2] })));
        Assert.Equal("Hola", ConsultasIaService.ConEstadoDeTareas("Hola", null));
    }

    [Fact]
    public async Task LaRespuestaEnVivoSeArmaIgualQueLaNormal()
    {
        // Texto en pedacitos: se avisa a medida que llega y queda igual que una respuesta completa (con el consumo).
        var flujo = string.Join("\n", [
            """data: {"model":"gpt-x","choices":[{"index":0,"delta":{"role":"assistant","content":"¡Ho"}}]}""",
            """data: {"model":"gpt-x","choices":[{"index":0,"delta":{"content":"la!"},"finish_reason":"stop"}]}""",
            """data: {"model":"gpt-x","choices":[],"usage":{"prompt_tokens":100,"completion_tokens":3,"prompt_tokens_details":{"cached_tokens":80}}}""",
            "data: [DONE]"]);
        var vistos = new List<string>();
        var cuerpo = await ConsultasIaService.ArmarDesdeFlujoAsync(new StringReader(flujo), vistos.Add, default);
        Assert.Equal(["¡Ho", "¡Hola!"], vistos);
        using var doc = System.Text.Json.JsonDocument.Parse(cuerpo);
        Assert.Equal("¡Hola!", doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString());
        Assert.Equal(100, doc.RootElement.GetProperty("usage").GetProperty("prompt_tokens").GetInt32());

        // Pedido de herramientas en pedacitos: se arma entero y no se muestra como respuesta.
        var conHerramienta = string.Join("\n", [
            """data: {"choices":[{"index":0,"delta":{"tool_calls":[{"index":0,"id":"c1","type":"function","function":{"name":"ver_mis_recordatorios","arguments":"{\"a"}}]}}]}""",
            """data: {"choices":[{"index":0,"delta":{"tool_calls":[{"index":0,"function":{"arguments":"\":1}"}}]},"finish_reason":"tool_calls"}]}""",
            "data: [DONE]"]);
        vistos.Clear();
        using var doc2 = System.Text.Json.JsonDocument.Parse(await ConsultasIaService.ArmarDesdeFlujoAsync(new StringReader(conHerramienta), vistos.Add, default));
        Assert.Empty(vistos);
        var llamada = doc2.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("tool_calls")[0];
        Assert.Equal("c1", llamada.GetProperty("id").GetString());
        Assert.Equal("ver_mis_recordatorios", llamada.GetProperty("function").GetProperty("name").GetString());
        Assert.Equal("{\"a\":1}", llamada.GetProperty("function").GetProperty("arguments").GetString());
    }
}
