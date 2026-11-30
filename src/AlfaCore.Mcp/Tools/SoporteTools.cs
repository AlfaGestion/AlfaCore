using System.ComponentModel;
using AlfaCore.Mcp.Infra;
using ModelContextProtocol.Server;

namespace AlfaCore.Mcp.Tools;

/// <summary>
/// Soporte y atencion al cliente: tickets, conversaciones (WhatsApp, web, redes), encuestas de satisfaccion y partes de horas.
/// Requieren el update 2026-11-30-041 (dir.vw_Tickets, vw_TicketsHistorial, vw_Conversaciones, vw_ConversacionesMensajes,
/// vw_Encuestas, vw_PartesHoras). SQL parametrizado; lo unico que se arma con texto son nombres de parametro y listas cerradas.
/// </summary>
[McpServerToolType]
public sealed class SoporteTools(ToolRunner runner, SqlExecutor sql)
{
    private const string NotaTiempos =
        "Tiempos de respuesta en minutos de RELOJ (cuentan noches, fines de semana y feriados): preferir la mediana y el % respondido en 1 hora / en el día. " +
        "Consulta = primer mensaje del cliente después de una respuesta nuestra; respuesta = primer mensaje de una persona del equipo (no del bot).";
    private const string DescDesde = "Fecha inicial inclusive, AAAA-MM-DD.";
    private const string DescHasta = "Fecha final inclusive, AAAA-MM-DD.";
    private const string DescCliente = "Opcional: código exacto de UN cliente (obtenerlo con buscar_clientes).";

    private static string[] EstadosTicket => ["abiertos", "cerrados", "todos"];
    private static string[] AgruparHoras => ["cliente", "tecnico", "tipo", "mes", "ticket", "estado"];

    // ------------------------------------------------------------------------------------------------------------------
    [McpServerTool(Name = "soporte_resumen", Title = "Estado del servicio de soporte", ReadOnly = true, Idempotent = true)]
    [Description("Tablero del servicio de atención al cliente en un período: tickets creados / cerrados / abiertos hoy (por estado y sin asignar) y horas " +
                 "promedio de resolución; consultas recibidas por WhatsApp/web/redes, % respondidas, mediana y % respondidas en 1 hora y en el día, " +
                 "conversaciones esperando respuesta ahora; encuestas de satisfacción (Muy bien / Regular / Mal) y horas trabajadas. " +
                 "Usarla para '¿cómo está el soporte?', '¿cómo atendimos este mes?', '¿cuántos tickets hay abiertos?'.")]
    public Task<ToolResponse> SoporteResumen(
        [Description(DescDesde)] string desde,
        [Description(DescHasta)] string hasta,
        CancellationToken ct = default)
        => runner.RunAsync("soporte_resumen", new { desde, hasta }, async cfg =>
        {
            var (d, h) = Parametros.Rango(desde, hasta);
            var p = new Dictionary<string, object?> { ["D"] = d, ["H"] = h };
            var r = new ToolResponse
            {
                Criterio = "Tickets creados/cerrados y consultas = dentro del período; 'Abiertos', 'SinAsignar' y 'EsperandoRespuesta' = situación de AHORA. " +
                           "HorasPromedioResolucion = horas de reloj entre alta y cierre de los tickets cerrados en el período. " + NotaTiempos
            };

            var tickets = (await sql.QueryAsync(cfg, """
                SELECT SUM(CASE WHEN FechaAlta >= @D AND FechaAlta < @H THEN 1 ELSE 0 END) AS TicketsCreados,
                       SUM(CASE WHEN Cerrado = 1 AND FechaCierre >= @D AND FechaCierre < @H THEN 1 ELSE 0 END) AS TicketsCerrados,
                       SUM(CASE WHEN Cerrado = 0 THEN 1 ELSE 0 END) AS TicketsAbiertosAhora,
                       SUM(CASE WHEN Cerrado = 0 AND TecnicoCodigo = N'' THEN 1 ELSE 0 END) AS TicketsAbiertosSinAsignar,
                       CAST(AVG(CASE WHEN Cerrado = 1 AND FechaCierre >= @D AND FechaCierre < @H THEN HorasCorridas END) AS decimal(10,1)) AS HorasPromedioResolucion
                FROM dir.vw_Tickets
                """, p, ct)).Filas.Single();

            var consultas = (await sql.QueryAsync(cfg, """
                SELECT COUNT(*) AS Consultas,
                       SUM(CASE WHEN MinutosHastaRespuesta IS NOT NULL THEN 1 ELSE 0 END) AS RespondidasPorPersona,
                       SUM(CASE WHEN MinutosHastaRespuesta IS NULL AND MinutosHastaRespuestaCualquiera IS NOT NULL THEN 1 ELSE 0 END) AS SoloRespuestaAutomatica,
                       SUM(CASE WHEN MinutosHastaRespuesta <= 60 THEN 1 ELSE 0 END) AS RespondidasEn1Hora,
                       SUM(CASE WHEN MinutosHastaRespuesta <= 1440 THEN 1 ELSE 0 END) AS RespondidasEn24Horas,
                       COUNT(DISTINCT IdConversacion) AS ConversacionesConConsultas
                FROM dir.vw_ConversacionesMensajes
                WHERE InicioConsulta = 1 AND FechaHora >= @D AND FechaHora < @H
                """, p, ct)).Filas.Single();
            var mediana = (await sql.QueryAsync(cfg, """
                SELECT CAST(AVG(CAST(x.M AS float)) AS decimal(10,1)) AS MedianaMinutosRespuesta
                FROM (SELECT MinutosHastaRespuesta AS M,
                             ROW_NUMBER() OVER (ORDER BY MinutosHastaRespuesta) AS Rn,
                             COUNT(*) OVER () AS N
                      FROM dir.vw_ConversacionesMensajes
                      WHERE InicioConsulta = 1 AND FechaHora >= @D AND FechaHora < @H AND MinutosHastaRespuesta IS NOT NULL) x
                WHERE x.Rn IN ((x.N + 1) / 2, (x.N + 2) / 2)
                """, p, ct)).Filas.Single();
            var mensajes = (await sql.QueryAsync(cfg, """
                SELECT SUM(CASE WHEN Direccion = N'ENTRANTE' AND Origen <> N'ENCUESTA' THEN 1 ELSE 0 END) AS MensajesDeClientes,
                       SUM(CASE WHEN Direccion = N'SALIENTE' AND Automatico = 0 THEN 1 ELSE 0 END) AS MensajesDelEquipo,
                       SUM(CASE WHEN Direccion = N'SALIENTE' AND Automatico = 1 THEN 1 ELSE 0 END) AS MensajesAutomaticos
                FROM dir.vw_ConversacionesMensajes
                WHERE FechaHora >= @D AND FechaHora < @H
                """, p, ct)).Filas.Single();
            var esperando = (await sql.QueryAsync(cfg, """
                SELECT COUNT(*) AS ConversacionesEsperandoRespuestaAhora,
                       MIN(UltimoMensajeCliente) AS EsperaMasVieja
                FROM dir.vw_Conversaciones
                WHERE EsperandoRespuesta = 1 AND Cerrada = 0 AND Archivada = 0
                """, p, ct)).Filas.Single();
            var encuestas = (await sql.QueryAsync(cfg, """
                SELECT SUM(CASE WHEN FechaEnvio >= @D AND FechaEnvio < @H THEN 1 ELSE 0 END) AS EncuestasEnviadas,
                       SUM(CASE WHEN FechaRespuesta >= @D AND FechaRespuesta < @H AND Calificacion IS NOT NULL THEN 1 ELSE 0 END) AS EncuestasRespondidas,
                       SUM(CASE WHEN FechaRespuesta >= @D AND FechaRespuesta < @H AND Calificacion = 3 THEN 1 ELSE 0 END) AS MuyBien,
                       SUM(CASE WHEN FechaRespuesta >= @D AND FechaRespuesta < @H AND Calificacion = 2 THEN 1 ELSE 0 END) AS Regular,
                       SUM(CASE WHEN FechaRespuesta >= @D AND FechaRespuesta < @H AND Calificacion = 1 THEN 1 ELSE 0 END) AS Mal
                FROM dir.vw_Encuestas
                """, p, ct)).Filas.Single();
            var horas = (await sql.QueryAsync(cfg, """
                SELECT CAST(ISNULL(SUM(Horas), 0) AS decimal(10,1)) AS HorasTrabajadas,
                       CAST(ISNULL(SUM(CASE WHEN Facturable = 1 THEN Horas END), 0) AS decimal(10,1)) AS HorasFacturables
                FROM dir.vw_PartesHoras
                WHERE Fecha >= @D AND Fecha < @H
                """, p, ct)).Filas.Single();

            r.Totales = new Dictionary<string, object?>();
            foreach (var bloque in new[] { tickets, consultas, mediana, mensajes, esperando, encuestas, horas })
                foreach (var kv in bloque) r.Totales[kv.Key] = kv.Value;
            var c = Convert.ToInt64(consultas["Consultas"] ?? 0);
            if (c > 0)
            {
                r.Totales["PctRespondidas"] = Math.Round(100m * Convert.ToInt64(consultas["RespondidasPorPersona"] ?? 0) / c, 1);
                r.Totales["PctRespondidasEn1Hora"] = Math.Round(100m * Convert.ToInt64(consultas["RespondidasEn1Hora"] ?? 0) / c, 1);
            }
            var resp = Convert.ToInt64(encuestas["EncuestasRespondidas"] ?? 0);
            if (resp > 0) r.Totales["PctMuyBien"] = Math.Round(100m * Convert.ToInt64(encuestas["MuyBien"] ?? 0) / resp, 1);

            var porEstado = await sql.QueryAsync(cfg, """
                SELECT N'Tickets abiertos por estado' AS Seccion, Estado AS Grupo, COUNT(*) AS Cantidad,
                       CAST(AVG(HorasCorridas) AS decimal(10,1)) AS HorasPromedioAbierto
                FROM dir.vw_Tickets WHERE Cerrado = 0 GROUP BY Estado ORDER BY COUNT(*) DESC
                """, p, ct);
            r.Filas = porEstado.Filas;
            if (Convert.ToInt64(esperando["ConversacionesEsperandoRespuestaAhora"] ?? 0) > 0)
                r.Advertencias.Add("Hay conversaciones esperando respuesta ahora: verlas con conversaciones_listado (solo_esperando = true).");
            return r;
        }, ct);

    // ------------------------------------------------------------------------------------------------------------------
    [McpServerTool(Name = "soporte_por_tecnico", Title = "Soporte por técnico", ReadOnly = true, Idempotent = true)]
    [Description("Desempeño de cada persona del equipo de soporte en un período: tickets cerrados, tickets abiertos asignados ahora, mensajes enviados a clientes, " +
                 "horas trabajadas (partes de horas) y encuestas de satisfacción de lo que atendió. Usarla para '¿quién atendió más?' o 'carga de trabajo por técnico'.")]
    public Task<ToolResponse> SoportePorTecnico(
        [Description(DescDesde)] string desde,
        [Description(DescHasta)] string hasta,
        CancellationToken ct = default)
        => runner.RunAsync("soporte_por_tecnico", new { desde, hasta }, async cfg =>
        {
            var (d, h) = Parametros.Rango(desde, hasta);
            var p = new Dictionary<string, object?> { ["D"] = d, ["H"] = h };
            var r = new ToolResponse
            {
                Criterio = "Una fila por persona. TicketsAbiertosAsignados = situación de AHORA; el resto, dentro del período. " +
                           "MensajesEnviados = mensajes escritos por esa persona (sin los automáticos). Encuestas = las de conversaciones que atendió."
            };
            var res = await sql.QueryAsync(cfg, """
                SELECT Tecnico,
                       SUM(TicketsCerrados) AS TicketsCerrados, SUM(TicketsAbiertos) AS TicketsAbiertosAsignados,
                       SUM(Mensajes) AS MensajesEnviados, CAST(SUM(Horas) AS decimal(10,1)) AS HorasTrabajadas,
                       SUM(EncResp) AS EncuestasRespondidas, SUM(EncMuyBien) AS EncuestasMuyBien, SUM(EncMal) AS EncuestasMal
                FROM (
                    SELECT TecnicoNombre AS Tecnico, CASE WHEN Cerrado = 1 AND FechaCierre >= @D AND FechaCierre < @H THEN 1 ELSE 0 END AS TicketsCerrados,
                           CASE WHEN Cerrado = 0 THEN 1 ELSE 0 END AS TicketsAbiertos, 0 AS Mensajes, CAST(0 AS decimal(10,2)) AS Horas, 0 AS EncResp, 0 AS EncMuyBien, 0 AS EncMal
                    FROM dir.vw_Tickets WHERE Cerrado = 0 OR (FechaCierre >= @D AND FechaCierre < @H)
                    UNION ALL
                    SELECT ISNULL(Autor, N'Sin identificar'), 0, 0, 1, 0, 0, 0, 0
                    FROM dir.vw_ConversacionesMensajes WHERE Direccion = N'SALIENTE' AND Automatico = 0 AND FechaHora >= @D AND FechaHora < @H
                    UNION ALL
                    SELECT TecnicoNombre, 0, 0, 0, Horas, 0, 0, 0 FROM dir.vw_PartesHoras WHERE Fecha >= @D AND Fecha < @H
                    UNION ALL
                    SELECT TecnicoNombre, 0, 0, 0, 0, 1, CASE WHEN Calificacion = 3 THEN 1 ELSE 0 END, CASE WHEN Calificacion = 1 THEN 1 ELSE 0 END
                    FROM dir.vw_Encuestas WHERE Calificacion IS NOT NULL AND FechaRespuesta >= @D AND FechaRespuesta < @H
                ) x
                GROUP BY Tecnico
                ORDER BY SUM(Mensajes) + SUM(TicketsCerrados) * 10 DESC, Tecnico
                """, p, ct);
            r.Filas = res.Filas;
            r.Truncado = res.Truncado;
            return r;
        }, ct);

    // ------------------------------------------------------------------------------------------------------------------
    [McpServerTool(Name = "tickets_listado", Title = "Listado de tickets", ReadOnly = true, Idempotent = true)]
    [Description("Lista tickets de soporte: abiertos (por defecto, primero los de mayor prioridad y más viejos), cerrados o todos; con filtros de fechas, cliente, " +
                 "técnico y texto. Usarla para '¿qué tickets hay abiertos?', 'tickets de X', 'tickets cerrados esta semana', 'tickets sobre factura electrónica'. " +
                 "Para la historia completa de uno, usar ticket_detalle con su Numero.")]
    public Task<ToolResponse> TicketsListado(
        [Description("abiertos, cerrados o todos. Por defecto: abiertos.")] string? estado = null,
        [Description("Opcional: fecha inicial AAAA-MM-DD (alta del ticket; con estado=cerrados, fecha de cierre).")] string? desde = null,
        [Description("Opcional: fecha final inclusive AAAA-MM-DD.")] string? hasta = null,
        [Description(DescCliente)] string? cliente = null,
        [Description("Opcional: parte del nombre del técnico asignado.")] string? tecnico = null,
        [Description("Opcional: palabras a buscar en título, descripción, cliente o etiquetas.")] string? texto = null,
        [Description("Cuántos tickets devolver (por defecto 20).")] int? top = null,
        CancellationToken ct = default)
        => runner.RunAsync("tickets_listado", new { estado, desde, hasta, cliente, tecnico, texto, top }, async cfg =>
        {
            var est = Parametros.Opcion(estado, "estado", EstadosTicket, "abiertos");
            var r = new ToolResponse
            {
                Criterio = "HorasCorridas = horas de reloj desde el alta (hasta el cierre o hasta ahora). PlazoResolucionHorasHabiles = plazo según prioridad, en horas hábiles. " +
                           "Prioridad: número más alto = más urgente."
            };
            var t = Parametros.Top(top ?? 20, cfg, r);
            var p = new Dictionary<string, object?> { ["Max"] = t + 1 };
            var cond = new List<string> { est switch { "abiertos" => "Cerrado = 0", "cerrados" => "Cerrado = 1", _ => "1 = 1" } };
            var campoFecha = est == "cerrados" ? "FechaCierre" : "FechaAlta";
            AgregarRango(desde, hasta, campoFecha, p, cond);
            if (Parametros.CodigoOpcional(cliente, "cliente") is { } c) { p["Cliente"] = c; cond.Add("ClienteCodigo = @Cliente"); }
            if (!string.IsNullOrWhiteSpace(tecnico)) { p["Tec"] = Parametros.Contiene(tecnico.Trim()); cond.Add("TecnicoNombre LIKE @Tec"); }
            AgregarPalabras(texto, p, cond, "Titulo", "Descripcion", "ClienteNombre", "ContactoNombre", "Etiquetas");
            var where = string.Join(" AND ", cond);
            var orden = est == "abiertos" ? "Prioridad DESC, FechaAlta" : $"{campoFecha} DESC";
            var res = await sql.QueryAsync(cfg, $"""
                SELECT TOP (@Max) Numero, Titulo, Estado, Prioridad, TecnicoNombre, ClienteCodigo, ClienteNombre, ContactoNombre,
                       FechaAlta, FechaCierre, FechaSeguimiento, HorasCorridas, PlazoResolucionHorasHabiles, MinutosTrabajados, MensajesVinculados, Etiquetas
                FROM dir.vw_Tickets
                WHERE {where}
                ORDER BY {orden}
                """, p, ct, maxFilas: t);
            r.Filas = res.Filas;
            r.Truncado = res.Truncado;
            r.Totales = (await sql.QueryAsync(cfg, $"""
                SELECT COUNT(*) AS Tickets, SUM(CASE WHEN Cerrado = 0 THEN 1 ELSE 0 END) AS Abiertos,
                       CAST(ISNULL(SUM(MinutosTrabajados), 0) / 60.0 AS decimal(10,1)) AS HorasTrabajadas
                FROM dir.vw_Tickets WHERE {where}
                """, p, ct)).Filas.Single();
            if (res.Truncado) r.Advertencias.Add($"Hay más de {t} tickets: la lista está recortada (los totales son de todos).");
            return r;
        }, ct);

    // ------------------------------------------------------------------------------------------------------------------
    [McpServerTool(Name = "ticket_detalle", Title = "Detalle de un ticket", ReadOnly = true, Idempotent = true)]
    [Description("Historia completa de UN ticket por su número: datos, línea de tiempo (alta, notas, cambios de estado, mensajes del cliente y respuestas, " +
                 "informes) y partes de horas. Usarla para '¿qué pasó con el ticket 123?' o 'resumime el ticket de X'.")]
    public Task<ToolResponse> TicketDetalle(
        [Description("Número del ticket (columna Numero de tickets_listado).")] int numero,
        CancellationToken ct = default)
        => runner.RunAsync("ticket_detalle", new { numero }, async cfg =>
        {
            var p = new Dictionary<string, object?> { ["N"] = numero };
            var datos = (await sql.QueryAsync(cfg, "SELECT * FROM dir.vw_Tickets WHERE Numero = @N", p, ct)).Filas.FirstOrDefault()
                ?? throw new ToolUserException($"No existe el ticket número {numero}. Buscarlo con tickets_listado.");
            var r = new ToolResponse { Criterio = "Totales = datos del ticket; Filas = línea de tiempo en orden cronológico. Texto vacío = la base no permite a la IA leer textos (IA_MCP_SOPORTE_TEXTOS = NO)." };
            var hist = await sql.QueryAsync(cfg, """
                SELECT FechaHora, Tipo, Usuario, Detalle FROM dir.vw_TicketsHistorial WHERE Numero = @N ORDER BY FechaHora
                """, p, ct);
            var partes = await sql.QueryAsync(cfg, """
                SELECT Fecha, TecnicoNombre, TipoTrabajo, Horas, Facturable, Estado, Descripcion FROM dir.vw_PartesHoras WHERE TicketNumero = @N ORDER BY Fecha
                """, p, ct);
            datos["PartesHoras"] = partes.Filas;
            r.Totales = datos;
            r.Filas = hist.Filas;
            r.Truncado = hist.Truncado;
            if (hist.Truncado) r.Advertencias.Add($"La línea de tiempo tiene más de {cfg.MaxFilas} eventos: se muestran los primeros.");
            return r;
        }, ct);

    // ------------------------------------------------------------------------------------------------------------------
    [McpServerTool(Name = "conversaciones_listado", Title = "Listado de conversaciones", ReadOnly = true, Idempotent = true)]
    [Description("Lista conversaciones con clientes (WhatsApp, chat web, Facebook, Instagram, Mercado Libre), de la más reciente a la más vieja: canal, cliente, " +
                 "estado, quién la atiende, cantidad de mensajes y si está esperando respuesta. Filtros: fechas (último mensaje), cliente, técnico, texto y " +
                 "solo_esperando (clientes que escribieron y no tienen respuesta). Para leer los mensajes, conversacion_detalle con su IdConversacion.")]
    public Task<ToolResponse> ConversacionesListado(
        [Description("Opcional: fecha inicial AAAA-MM-DD (último mensaje desde).")] string? desde = null,
        [Description("Opcional: fecha final inclusive AAAA-MM-DD.")] string? hasta = null,
        [Description(DescCliente)] string? cliente = null,
        [Description("Opcional: parte del nombre de quien la atiende.")] string? tecnico = null,
        [Description("true = solo conversaciones abiertas cuyo último mensaje es del cliente (sin responder).")] bool? solo_esperando = null,
        [Description("Opcional: palabras a buscar en el contacto, el cliente o el último mensaje.")] string? texto = null,
        [Description("Cuántas devolver (por defecto 20).")] int? top = null,
        CancellationToken ct = default)
        => runner.RunAsync("conversaciones_listado", new { desde, hasta, cliente, tecnico, solo_esperando, texto, top }, async cfg =>
        {
            var r = new ToolResponse { Criterio = "Orden: último mensaje más reciente primero. Mensajes = totales de toda la conversación. EsperandoRespuesta = el último mensaje es del cliente." };
            var t = Parametros.Top(top ?? 20, cfg, r);
            var p = new Dictionary<string, object?> { ["Max"] = t + 1 };
            var cond = new List<string> { "1 = 1" };
            AgregarRango(desde, hasta, "FechaUltimoMensaje", p, cond);
            if (Parametros.CodigoOpcional(cliente, "cliente") is { } c) { p["Cliente"] = c; cond.Add("ClienteCodigo = @Cliente"); }
            if (!string.IsNullOrWhiteSpace(tecnico)) { p["Tec"] = Parametros.Contiene(tecnico.Trim()); cond.Add("TecnicoNombre LIKE @Tec"); }
            if (solo_esperando == true) cond.Add("EsperandoRespuesta = 1 AND Cerrada = 0 AND Archivada = 0");
            AgregarPalabras(texto, p, cond, "Contacto", "ClienteNombre", "UltimoMensaje");
            var where = string.Join(" AND ", cond);
            var res = await sql.QueryAsync(cfg, $"""
                SELECT TOP (@Max) IdConversacion, CanalNombre AS Canal, Contacto, ClienteCodigo, ClienteNombre, Estado, TecnicoNombre,
                       FechaPrimerMensaje, FechaUltimoMensaje, UltimoMensajeCliente, UltimaRespuesta, EsperandoRespuesta,
                       MensajesCliente, RespuestasPersona, RespuestasAutomaticas, NotasInternas, UltimoMensaje
                FROM dir.vw_Conversaciones
                WHERE {where}
                ORDER BY FechaUltimoMensaje DESC
                """, p, ct, maxFilas: t);
            r.Filas = res.Filas;
            r.Truncado = res.Truncado;
            r.Totales = (await sql.QueryAsync(cfg, $"""
                SELECT COUNT(*) AS Conversaciones, SUM(EsperandoRespuesta) AS EsperandoRespuesta FROM dir.vw_Conversaciones WHERE {where}
                """, p, ct)).Filas.Single();
            if (res.Truncado) r.Advertencias.Add($"Hay más de {t} conversaciones: la lista está recortada (los totales son de todas).");
            return r;
        }, ct);

    // ------------------------------------------------------------------------------------------------------------------
    [McpServerTool(Name = "conversacion_detalle", Title = "Mensajes de una conversación", ReadOnly = true, Idempotent = true)]
    [Description("Mensajes de UNA conversación (los últimos N, en orden cronológico), con quién los escribió, notas internas del equipo y tiempos de respuesta. " +
                 "Usarla para 'qué habló X con nosotros', 'resumime la conversación' o '¿por qué está esperando?'. IdConversacion sale de conversaciones_listado.")]
    public Task<ToolResponse> ConversacionDetalle(
        [Description("IdConversacion (de conversaciones_listado).")] long id_conversacion,
        [Description("Cuántos mensajes traer, los más recientes (por defecto 40, máximo 200).")] int? cantidad = null,
        [Description("Opcional: solo mensajes desde esta fecha AAAA-MM-DD.")] string? desde = null,
        CancellationToken ct = default)
        => runner.RunAsync("conversacion_detalle", new { id_conversacion, cantidad, desde }, async cfg =>
        {
            var n = Math.Clamp(cantidad ?? 40, 1, 200);
            var p = new Dictionary<string, object?> { ["Id"] = id_conversacion, ["N"] = n };
            var datos = (await sql.QueryAsync(cfg, """
                SELECT IdConversacion, CanalNombre AS Canal, Contacto, ClienteCodigo, ClienteNombre, Estado, TecnicoNombre,
                       FechaPrimerMensaje, FechaUltimoMensaje, EsperandoRespuesta, MensajesCliente, RespuestasPersona, RespuestasAutomaticas, NotasInternas
                FROM dir.vw_Conversaciones WHERE IdConversacion = @Id
                """, p, ct)).Filas.FirstOrDefault()
                ?? throw new ToolUserException($"No existe la conversación {id_conversacion}. Buscarla con conversaciones_listado.");
            var filtro = "IdConversacion = @Id";
            if (!string.IsNullOrWhiteSpace(desde)) { p["Desde"] = Parametros.Fecha(desde, "desde"); filtro += " AND FechaHora >= @Desde"; }
            var res = await sql.QueryAsync(cfg, $"""
                SELECT FechaHora, Direccion, Automatico, Autor, Tipo, Texto, MinutosHastaRespuesta
                FROM (SELECT TOP (@N) IdMensaje, FechaHora, Direccion, Automatico, Autor, Tipo, Texto, MinutosHastaRespuesta
                      FROM dir.vw_ConversacionesMensajes WHERE {filtro}
                      ORDER BY FechaHora DESC, IdMensaje DESC) x
                ORDER BY FechaHora, IdMensaje
                """, p, ct);
            var r = new ToolResponse
            {
                Criterio = "Direccion: ENTRANTE = cliente, SALIENTE = nosotros (Automatico = 1: bot/asistente), NOTA_INTERNA = nota del equipo que el cliente no ve. " +
                           "MinutosHastaRespuesta (solo al empezar una consulta) = minutos de reloj hasta la respuesta de una persona. Texto vacío = IA_MCP_SOPORTE_TEXTOS = NO.",
                Totales = datos,
                Filas = res.Filas
            };
            var total = Convert.ToInt64(datos["MensajesCliente"] ?? 0) + Convert.ToInt64(datos["RespuestasPersona"] ?? 0) + Convert.ToInt64(datos["RespuestasAutomaticas"] ?? 0);
            if (total > n && string.IsNullOrWhiteSpace(desde))
                r.Advertencias.Add($"La conversación tiene más de {n} mensajes: se muestran los últimos {n}. Pedir más con 'cantidad' o usar 'desde'.");
            return r;
        }, ct);

    // ------------------------------------------------------------------------------------------------------------------
    [McpServerTool(Name = "buscar_en_soporte", Title = "Buscar en mensajes y tickets", ReadOnly = true, Idempotent = true)]
    [Description("Busca palabras en los mensajes de las conversaciones y en los tickets (título y descripción). Usarla para '¿quién preguntó por X?', " +
                 "'¿cuántos reclamos hubo por Y?' o para encontrar una conversación o ticket por su contenido. Todas las palabras deben aparecer.")]
    public Task<ToolResponse> BuscarEnSoporte(
        [Description("Palabras a buscar, ej. 'factura electronica' o 'no anda impresora'.")] string texto,
        [Description(DescDesde + " Por defecto: 90 días atrás.")] string? desde = null,
        [Description(DescHasta + " Por defecto: hoy.")] string? hasta = null,
        [Description("Cuántos resultados devolver (por defecto 20).")] int? top = null,
        CancellationToken ct = default)
        => runner.RunAsync("buscar_en_soporte", new { texto, desde, hasta, top }, async cfg =>
        {
            var palabras = Parametros.Palabras(texto, "texto");
            var d = string.IsNullOrWhiteSpace(desde) ? DateTime.Today.AddDays(-90) : Parametros.Fecha(desde, "desde");
            var h = (string.IsNullOrWhiteSpace(hasta) ? DateTime.Today : Parametros.Fecha(hasta, "hasta")).AddDays(1);
            var r = new ToolResponse { Criterio = $"Coincidencias entre {d:yyyy-MM-dd} y {h.AddDays(-1):yyyy-MM-dd}, más recientes primero. Tipo = Mensaje (IdConversacion) o Ticket (Numero)." };
            var t = Parametros.Top(top ?? 20, cfg, r);
            var p = new Dictionary<string, object?> { ["Max"] = t + 1, ["D"] = d, ["H"] = h };
            var condMsg = new List<string>();
            var condTk = new List<string>();
            for (var i = 0; i < palabras.Length; i++)
            {
                p[$"P{i}"] = Parametros.Contiene(palabras[i]);
                condMsg.Add($"Texto LIKE @P{i}");
                condTk.Add($"(Titulo LIKE @P{i} OR Descripcion LIKE @P{i})");
            }
            var res = await sql.QueryAsync(cfg, $"""
                SELECT TOP (@Max) Tipo, Fecha, IdConversacion, Numero, ClienteCodigo, Contacto, Quien, Extracto
                FROM (
                    SELECT N'Mensaje' AS Tipo, FechaHora AS Fecha, IdConversacion, CAST(NULL AS int) AS Numero, ClienteCodigo, Contacto,
                           CASE WHEN Direccion = N'ENTRANTE' THEN N'Cliente' ELSE ISNULL(Autor, N'Equipo') END AS Quien, LEFT(Texto, 300) AS Extracto
                    FROM dir.vw_ConversacionesMensajes
                    WHERE FechaHora >= @D AND FechaHora < @H AND {string.Join(" AND ", condMsg)}
                    UNION ALL
                    SELECT N'Ticket', FechaAlta, IdConversacion, Numero, ClienteCodigo, ISNULL(ContactoNombre, ClienteNombre), TecnicoNombre,
                           LEFT(Titulo + N' - ' + ISNULL(Descripcion, N''), 300)
                    FROM dir.vw_Tickets
                    WHERE FechaAlta >= @D AND FechaAlta < @H AND {string.Join(" AND ", condTk)}
                ) x
                ORDER BY Fecha DESC
                """, p, ct, maxFilas: t);
            r.Filas = res.Filas;
            r.Truncado = res.Truncado;
            if (res.Truncado) r.Advertencias.Add($"Hay más de {t} coincidencias: acotar las fechas o agregar palabras.");
            if (res.Filas.Count == 0) r.Advertencias.Add("Sin coincidencias. Probar con menos palabras, otra forma de escribirlas o un rango de fechas más amplio (si la base no permite leer textos, IA_MCP_SOPORTE_TEXTOS = NO, nunca hay coincidencias en mensajes).");
            return r;
        }, ct);

    // ------------------------------------------------------------------------------------------------------------------
    [McpServerTool(Name = "encuestas_satisfaccion", Title = "Encuestas de satisfacción", ReadOnly = true, Idempotent = true)]
    [Description("Respuestas de las encuestas de satisfacción (Muy bien / Regular / Mal) de un período, con el comentario del cliente y quién lo atendió. " +
                 "Usarla para '¿cómo nos califican?', '¿quién se quejó?' (solo_malas = true).")]
    public Task<ToolResponse> EncuestasSatisfaccion(
        [Description(DescDesde)] string desde,
        [Description(DescHasta)] string hasta,
        [Description("true = solo calificaciones Regular y Mal.")] bool? solo_malas = null,
        CancellationToken ct = default)
        => runner.RunAsync("encuestas_satisfaccion", new { desde, hasta, solo_malas }, async cfg =>
        {
            var (d, h) = Parametros.Rango(desde, hasta);
            var p = new Dictionary<string, object?> { ["D"] = d, ["H"] = h };
            var where = "Calificacion IS NOT NULL AND FechaRespuesta >= @D AND FechaRespuesta < @H" + (solo_malas == true ? " AND Calificacion < 3" : "");
            var res = await sql.QueryAsync(cfg, $"""
                SELECT FechaRespuesta, Calificacion, CalificacionTexto, Comentario, TecnicoNombre, AtendidoPorAsistente,
                       ClienteCodigo, ClienteNombre, Contacto, Canal, IdConversacion
                FROM dir.vw_Encuestas WHERE {where}
                ORDER BY Calificacion, FechaRespuesta DESC
                """, p, ct);
            var r = new ToolResponse { Criterio = "Encuestas respondidas en el período (las peores primero). Calificación 3 = Muy bien, 2 = Regular, 1 = Mal.", Filas = res.Filas, Truncado = res.Truncado };
            r.Totales = (await sql.QueryAsync(cfg, """
                SELECT SUM(CASE WHEN FechaEnvio >= @D AND FechaEnvio < @H THEN 1 ELSE 0 END) AS Enviadas,
                       SUM(CASE WHEN Calificacion IS NOT NULL AND FechaRespuesta >= @D AND FechaRespuesta < @H THEN 1 ELSE 0 END) AS Respondidas,
                       SUM(CASE WHEN Calificacion = 3 AND FechaRespuesta >= @D AND FechaRespuesta < @H THEN 1 ELSE 0 END) AS MuyBien,
                       SUM(CASE WHEN Calificacion = 2 AND FechaRespuesta >= @D AND FechaRespuesta < @H THEN 1 ELSE 0 END) AS Regular,
                       SUM(CASE WHEN Calificacion = 1 AND FechaRespuesta >= @D AND FechaRespuesta < @H THEN 1 ELSE 0 END) AS Mal
                FROM dir.vw_Encuestas
                """, p, ct)).Filas.Single();
            return r;
        }, ct);

    // ------------------------------------------------------------------------------------------------------------------
    [McpServerTool(Name = "partes_horas_resumen", Title = "Horas de soporte trabajadas", ReadOnly = true, Idempotent = true)]
    [Description("Horas trabajadas según los partes de horas del equipo, agrupadas por cliente, técnico, tipo de trabajo (soporte, desarrollo, interno), mes, " +
                 "ticket o estado del parte; con horas facturables y excedentes. Usarla para '¿cuántas horas le dedicamos a X?' o 'horas facturables del mes'.")]
    public Task<ToolResponse> PartesHorasResumen(
        [Description(DescDesde)] string desde,
        [Description(DescHasta)] string hasta,
        [Description("Cómo agrupar: cliente, tecnico, tipo, mes, ticket o estado. Por defecto: cliente.")] string? agrupar_por = null,
        [Description(DescCliente)] string? cliente = null,
        CancellationToken ct = default)
        => runner.RunAsync("partes_horas_resumen", new { desde, hasta, agrupar_por, cliente }, async cfg =>
        {
            var (d, h) = Parametros.Rango(desde, hasta);
            var grupo = Parametros.Opcion(agrupar_por, "agrupar_por", AgruparHoras, "cliente");
            var expr = grupo switch
            {
                "tecnico" => "TecnicoNombre",
                "tipo" => "TipoTrabajo",
                "mes" => "AnioMes",
                "ticket" => "ISNULL(CAST(TicketNumero AS nvarchar(20)) + N' ', N'(sin ticket)')",
                "estado" => "Estado",
                _ => "ISNULL(ClienteCodigo + N' - ' + ISNULL(ClienteNombre, N''), N'(sin cliente)')"
            };
            var p = new Dictionary<string, object?> { ["D"] = d, ["H"] = h };
            var where = "Fecha >= @D AND Fecha < @H";
            if (Parametros.CodigoOpcional(cliente, "cliente") is { } c) { p["Cliente"] = c; where += " AND ClienteCodigo = @Cliente"; }
            const string importes = """
                CAST(SUM(Horas) AS decimal(10,2)) AS Horas,
                CAST(SUM(CASE WHEN Facturable = 1 THEN Horas ELSE 0 END) AS decimal(10,2)) AS HorasFacturables,
                CAST(SUM(CASE WHEN Excedente = 1 THEN Horas ELSE 0 END) AS decimal(10,2)) AS HorasExcedentes,
                COUNT(*) AS Partes
                """;
            var res = await sql.QueryAsync(cfg, $"""
                SELECT {expr} AS Grupo, {importes}
                FROM dir.vw_PartesHoras WHERE {where}
                GROUP BY {expr}
                ORDER BY {(grupo == "mes" ? "Grupo" : "SUM(Horas) DESC")}
                """, p, ct);
            var r = new ToolResponse
            {
                Criterio = "Partes de horas no dados de baja, por fecha del parte. Incluye todos los estados (borrador, presentado, aprobado): agrupar por estado para separarlos.",
                Filas = res.Filas,
                Truncado = res.Truncado
            };
            r.Totales = (await sql.QueryAsync(cfg, $"SELECT {importes} FROM dir.vw_PartesHoras WHERE {where}", p, ct)).Filas.Single();
            return r;
        }, ct);

    // ---- helpers --------------------------------------------------------------------------------------------------------

    /// <summary>Filtro de fechas opcional (cualquiera de las dos puede faltar). Hasta es inclusive.</summary>
    private static void AgregarRango(string? desde, string? hasta, string campo, Dictionary<string, object?> p, List<string> cond)
    {
        if (!string.IsNullOrWhiteSpace(desde)) { p["Desde"] = Parametros.Fecha(desde, "desde"); cond.Add($"{campo} >= @Desde"); }
        if (!string.IsNullOrWhiteSpace(hasta)) { p["Hasta"] = Parametros.Fecha(hasta, "hasta").AddDays(1); cond.Add($"{campo} < @Hasta"); }
        if (p.TryGetValue("Desde", out var dd) && p.TryGetValue("Hasta", out var hh) && (DateTime)hh! <= (DateTime)dd!)
            throw new ToolUserException("'hasta' es anterior a 'desde'.");
    }

    /// <summary>Cada palabra debe aparecer en alguno de los campos (lista cerrada, definida en el codigo).</summary>
    private static void AgregarPalabras(string? texto, Dictionary<string, object?> p, List<string> cond, params string[] campos)
    {
        if (string.IsNullOrWhiteSpace(texto)) return;
        var palabras = Parametros.Palabras(texto, "texto");
        for (var i = 0; i < palabras.Length; i++)
        {
            p[$"T{i}"] = Parametros.Contiene(palabras[i]);
            cond.Add("(" + string.Join(" OR ", campos.Select(c => $"{c} LIKE @T{i}")) + ")");
        }
    }
}
