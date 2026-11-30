-- Consultas con IA (MCP): soporte y atencion al cliente en el esquema dir (solo lectura).
--
-- Vistas: dir.vw_Tickets, dir.vw_TicketsHistorial, dir.vw_Conversaciones, dir.vw_ConversacionesMensajes,
--         dir.vw_Encuestas, dir.vw_PartesHoras. Las usan las herramientas soporte_* del MCP.
-- Privacidad: sin telefonos, tokens, adjuntos, payloads ni costo por hora; el chat INTERNO del equipo no se expone.
-- Los textos (mensajes, descripciones, comentarios) se muestran solo si IA_MCP_SOPORTE_TEXTOS <> 'NO' (por defecto SI):
-- con NO la IA ve cantidades, fechas, estados y tiempos, pero no el contenido.
-- Cada vista va en su propio TRY + transaccion: si una no compila en esta base queda la anterior (o ninguna) y el error
-- se agrega a IA_MCP_ESQUEMA_ERRORES. Idempotente.

IF NOT EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION WHERE CLAVE = N'IA_MCP_SOPORTE_TEXTOS')
    INSERT INTO dbo.TA_CONFIGURACION (GRUPO, CLAVE, VALOR, DESCRIPCION, FechaHora_Grabacion)
    VALUES (N'IA_MCP', N'IA_MCP_SOPORTE_TEXTOS', N'SI',
            N'Consultas con IA: SI = la IA puede leer el texto de mensajes, tickets, encuestas y partes de horas; NO = solo cantidades, fechas, estados y tiempos.', GETDATE());
GO

IF OBJECT_ID('tempdb..#mcp_soporte_err') IS NOT NULL DROP TABLE #mcp_soporte_err;
CREATE TABLE #mcp_soporte_err (Error nvarchar(max));
GO

-- Un ticket por fila (sin los dados de baja). HorasCorridas = desde el alta hasta el cierre (o hasta ahora si sigue abierto),
-- en horas de reloj; los plazos de TICK_PLAZOS son en horas HABILES (AlfaCore descuenta noches, feriados y esperas del cliente).
IF SCHEMA_ID(N'dir') IS NOT NULL
BEGIN TRY
    BEGIN TRANSACTION;
    IF OBJECT_ID(N'dir.vw_Tickets', N'V') IS NOT NULL DROP VIEW dir.vw_Tickets;
    EXEC(N'CREATE VIEW dir.vw_Tickets
AS
SELECT
    t.IdTicket, t.Numero, LTRIM(RTRIM(ISNULL(t.Titulo, N''''))) AS Titulo,
    CASE WHEN cfg.VerTextos = 1 THEN LEFT(CAST(t.Descripcion AS nvarchar(max)), 2000) END AS Descripcion,
    LTRIM(RTRIM(t.CodigoEstado)) AS EstadoCodigo, ISNULL(e.Nombre, LTRIM(RTRIM(t.CodigoEstado))) AS Estado,
    CAST(ISNULL(e.EsCerrado, 0) AS int) AS Cerrado,
    t.Prioridad, pl.HorasRespuesta AS PlazoRespuestaHorasHabiles, pl.HorasResolucion AS PlazoResolucionHorasHabiles,
    LTRIM(RTRIM(ISNULL(t.IdTecnico, N''''))) AS TecnicoCodigo, ISNULL(tec.Nombre, N''Sin asignar'') AS TecnicoNombre,
    k.ClienteCodigo, cn.Nombre AS ClienteNombre,
    LTRIM(RTRIM(mc.Nombre_y_Apellido)) AS ContactoNombre,
    t.IdConversacion,
    t.FechaHoraAlta AS FechaAlta, t.FechaHoraCierre AS FechaCierre, t.FechaHoraModificacion AS FechaUltimaModificacion,
    t.FechaSeguimiento,
    CAST(DATEDIFF(minute, t.FechaHoraAlta, ISNULL(t.FechaHoraCierre, GETDATE())) / 60.0 AS decimal(10,1)) AS HorasCorridas,
    ISNULL(msg.Cant, 0) AS MensajesVinculados,
    ISNULL(ph.Minutos, 0) AS MinutosTrabajados,
    STUFF((SELECT N'', '' + LTRIM(RTRIM(te.Nombre))
           FROM dbo.TICK_TICKET_ETIQUETAS x INNER JOIN dbo.TICK_ETIQUETAS te ON te.IdEtiqueta = x.IdEtiqueta
           WHERE x.IdTicket = t.IdTicket ORDER BY te.Nombre
           FOR XML PATH('''')), 1, 2, N'''') AS Etiquetas
FROM dbo.TICK_TICKETS t
LEFT JOIN dbo.TICK_ESTADOS e ON e.CodigoEstado = t.CodigoEstado
LEFT JOIN dbo.TICK_PLAZOS pl ON pl.Prioridad = t.Prioridad AND ISNULL(pl.Activo, 1) = 1
LEFT JOIN dbo.MA_CONTACTOS mc ON mc.id = t.IdContacto
CROSS APPLY (SELECT COALESCE(NULLIF(LTRIM(RTRIM(t.ClienteCodigo)), N''''), NULLIF(LTRIM(RTRIM(mc.CuentaRel)), N'''')) AS ClienteCodigo) k
OUTER APPLY (SELECT TOP 1 LTRIM(RTRIM(cc.RAZON_SOCIAL)) AS Nombre FROM dbo.VT_CLIENTES cc
             WHERE cc.CODIGO = k.ClienteCodigo) cn
OUTER APPLY (SELECT TOP 1 LTRIM(RTRIM(tt.Nombre)) AS Nombre FROM dbo.V_TA_Tecnicos tt
             WHERE LTRIM(RTRIM(tt.IdTecnico)) = LTRIM(RTRIM(t.IdTecnico))) tec
OUTER APPLY (SELECT COUNT(*) AS Cant FROM dbo.TICK_TICKET_MENSAJES tm WHERE tm.IdTicket = t.IdTicket) msg
OUTER APPLY (SELECT SUM(p.Minutos) AS Minutos FROM dbo.ALFACORE_PARTES_HORAS p WHERE p.IdTicket = t.IdTicket AND ISNULL(p.Baja, 0) = 0) ph
CROSS JOIN (SELECT CASE WHEN UPPER(LTRIM(RTRIM(ISNULL(MAX(VALOR), N''SI'')))) IN (N''NO'', N''N'', N''0'', N''FALSE'') THEN 0 ELSE 1 END AS VerTextos
            FROM dbo.TA_CONFIGURACION WHERE CLAVE = N''IA_MCP_SOPORTE_TEXTOS'') cfg
WHERE ISNULL(t.Baja, 0) = 0');
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    INSERT INTO #mcp_soporte_err (Error) VALUES (N'dir.vw_Tickets (2026-11-30-041): ' + ERROR_MESSAGE());
END CATCH
GO

-- Linea de tiempo de cada ticket: actividad (creacion, notas, cambios, horas, informes), cambios de estado y
-- mensajes de la conversacion vinculados al ticket.
IF SCHEMA_ID(N'dir') IS NOT NULL
BEGIN TRY
    BEGIN TRANSACTION;
    IF OBJECT_ID(N'dir.vw_TicketsHistorial', N'V') IS NOT NULL DROP VIEW dir.vw_TicketsHistorial;
    EXEC(N'CREATE VIEW dir.vw_TicketsHistorial
AS
SELECT a.IdTicket, t.Numero, a.FechaHora, LTRIM(RTRIM(a.TipoActividad)) AS Tipo,
       CASE WHEN cfg.VerTextos = 1 THEN LEFT(CAST(a.Descripcion AS nvarchar(max)), 1000) END AS Detalle,
       LTRIM(RTRIM(ISNULL(a.Usuario, N''''))) AS Usuario
FROM dbo.TICK_ACTIVIDAD a
INNER JOIN dbo.TICK_TICKETS t ON t.IdTicket = a.IdTicket AND ISNULL(t.Baja, 0) = 0
CROSS JOIN (SELECT CASE WHEN UPPER(LTRIM(RTRIM(ISNULL(MAX(VALOR), N''SI'')))) IN (N''NO'', N''N'', N''0'', N''FALSE'') THEN 0 ELSE 1 END AS VerTextos
            FROM dbo.TA_CONFIGURACION WHERE CLAVE = N''IA_MCP_SOPORTE_TEXTOS'') cfg
UNION ALL
SELECT h.IdTicket, t.Numero, h.FechaHora, N''ESTADO'',
       ISNULL(ea.Nombre, ISNULL(h.EstadoAnterior, N'''')) + N'' -> '' + ISNULL(en.Nombre, ISNULL(h.EstadoNuevo, N'''')),
       LTRIM(RTRIM(ISNULL(h.Usuario, N'''')))
FROM dbo.TICK_ESTADOS_HIST h
INNER JOIN dbo.TICK_TICKETS t ON t.IdTicket = h.IdTicket AND ISNULL(t.Baja, 0) = 0
LEFT JOIN dbo.TICK_ESTADOS ea ON ea.CodigoEstado = h.EstadoAnterior
LEFT JOIN dbo.TICK_ESTADOS en ON en.CodigoEstado = h.EstadoNuevo
UNION ALL
SELECT tm.IdTicket, t.Numero, m.FechaHora, N''MENSAJE '' + LTRIM(RTRIM(ISNULL(m.Direction, N''''))),
       CASE WHEN cfg.VerTextos = 1 THEN LEFT(m.Texto, 1000) END,
       COALESCE(tec.Nombre, NULLIF(LTRIM(RTRIM(m.AutorAutomatico)), N''''), LTRIM(RTRIM(ISNULL(m.UsuarioAutor, N''''))))
FROM dbo.TICK_TICKET_MENSAJES tm
INNER JOIN dbo.TICK_TICKETS t ON t.IdTicket = tm.IdTicket AND ISNULL(t.Baja, 0) = 0
INNER JOIN dbo.CONV_MENSAJES m ON m.IdMensaje = tm.IdMensaje
OUTER APPLY (SELECT TOP 1 LTRIM(RTRIM(tt.Nombre)) AS Nombre FROM dbo.V_TA_Tecnicos tt
             WHERE LTRIM(RTRIM(tt.IdTecnico)) = LTRIM(RTRIM(m.IdTecnicoAutor))) tec
CROSS JOIN (SELECT CASE WHEN UPPER(LTRIM(RTRIM(ISNULL(MAX(VALOR), N''SI'')))) IN (N''NO'', N''N'', N''0'', N''FALSE'') THEN 0 ELSE 1 END AS VerTextos
            FROM dbo.TA_CONFIGURACION WHERE CLAVE = N''IA_MCP_SOPORTE_TEXTOS'') cfg');
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    INSERT INTO #mcp_soporte_err (Error) VALUES (N'dir.vw_TicketsHistorial (2026-11-30-041): ' + ERROR_MESSAGE());
END CATCH
GO

-- Una conversacion por fila (sin el chat interno del equipo). EsperandoRespuesta = el ultimo mensaje del cliente
-- no tiene respuesta posterior (de una persona o automatica). Sin telefonos ni datos del perfil externo.
IF SCHEMA_ID(N'dir') IS NOT NULL
BEGIN TRY
    BEGIN TRANSACTION;
    IF OBJECT_ID(N'dir.vw_Conversaciones', N'V') IS NOT NULL DROP VIEW dir.vw_Conversaciones;
    EXEC(N'CREATE VIEW dir.vw_Conversaciones
AS
SELECT
    c.IdConversacion, LTRIM(RTRIM(c.Canal)) AS Canal, ISNULL(ca.Nombre, LTRIM(RTRIM(c.Canal))) AS CanalNombre,
    LTRIM(RTRIM(ISNULL(c.NombreVisible, N''''))) AS Contacto,
    NULLIF(LTRIM(RTRIM(c.ClienteCodigo)), N'''') AS ClienteCodigo, cn.Nombre AS ClienteNombre,
    LTRIM(RTRIM(c.CodigoEstado)) AS EstadoCodigo, ISNULL(es.Descripcion, LTRIM(RTRIM(c.CodigoEstado))) AS Estado,
    CAST(ISNULL(es.EsCerrado, 0) AS int) AS Cerrada, CAST(ISNULL(c.Archivada, 0) AS int) AS Archivada,
    LTRIM(RTRIM(ISNULL(c.Prioridad, N''''))) AS Prioridad,
    LTRIM(RTRIM(ISNULL(c.IdTecnico, N''''))) AS TecnicoCodigo, ISNULL(tec.Nombre, N''Sin asignar'') AS TecnicoNombre,
    c.FechaHoraPrimerMensaje AS FechaPrimerMensaje, c.FechaHoraUltimoMensaje AS FechaUltimoMensaje, c.FechaHoraCierre AS FechaCierre,
    ISNULL(m.Entrantes, 0) AS MensajesCliente, ISNULL(m.SalientesPersona, 0) AS RespuestasPersona,
    ISNULL(m.SalientesAutomaticos, 0) AS RespuestasAutomaticas, ISNULL(m.Notas, 0) AS NotasInternas,
    m.UltimoEntrante AS UltimoMensajeCliente, m.UltimoSaliente AS UltimaRespuesta,
    CAST(CASE WHEN m.UltimoEntrante IS NOT NULL AND (m.UltimoSaliente IS NULL OR m.UltimoSaliente < m.UltimoEntrante) THEN 1 ELSE 0 END AS int) AS EsperandoRespuesta,
    CASE WHEN cfg.VerTextos = 1 THEN LEFT(c.ResumenUltimoMensaje, 300) END AS UltimoMensaje
FROM dbo.CONV_CONVERSACIONES c
LEFT JOIN dbo.CONV_CANALES ca ON ca.Canal = c.Canal
LEFT JOIN dbo.CONV_ESTADOS es ON es.CodigoEstado = c.CodigoEstado
OUTER APPLY (SELECT TOP 1 LTRIM(RTRIM(cc.RAZON_SOCIAL)) AS Nombre FROM dbo.VT_CLIENTES cc
             WHERE cc.CODIGO = c.ClienteCodigo) cn
OUTER APPLY (SELECT TOP 1 LTRIM(RTRIM(tt.Nombre)) AS Nombre FROM dbo.V_TA_Tecnicos tt
             WHERE LTRIM(RTRIM(tt.IdTecnico)) = LTRIM(RTRIM(c.IdTecnico))) tec
OUTER APPLY (
    SELECT SUM(CASE WHEN x.Direction = N''ENTRANTE'' AND ISNULL(x.Origen, N'''') <> N''ENCUESTA'' THEN 1 ELSE 0 END) AS Entrantes,
           SUM(CASE WHEN x.Direction = N''SALIENTE'' AND x.AutorAutomatico IS NULL THEN 1 ELSE 0 END) AS SalientesPersona,
           SUM(CASE WHEN x.Direction = N''SALIENTE'' AND x.AutorAutomatico IS NOT NULL THEN 1 ELSE 0 END) AS SalientesAutomaticos,
           SUM(CASE WHEN x.Direction = N''NOTA_INTERNA'' THEN 1 ELSE 0 END) AS Notas,
           MAX(CASE WHEN x.Direction = N''ENTRANTE'' AND ISNULL(x.Origen, N'''') <> N''ENCUESTA'' THEN x.FechaHora END) AS UltimoEntrante,
           MAX(CASE WHEN x.Direction = N''SALIENTE'' THEN x.FechaHora END) AS UltimoSaliente
    FROM dbo.CONV_MENSAJES x WHERE x.IdConversacion = c.IdConversacion) m
CROSS JOIN (SELECT CASE WHEN UPPER(LTRIM(RTRIM(ISNULL(MAX(VALOR), N''SI'')))) IN (N''NO'', N''N'', N''0'', N''FALSE'') THEN 0 ELSE 1 END AS VerTextos
            FROM dbo.TA_CONFIGURACION WHERE CLAVE = N''IA_MCP_SOPORTE_TEXTOS'') cfg
WHERE LTRIM(RTRIM(c.Canal)) <> N''INTERNO''');
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    INSERT INTO #mcp_soporte_err (Error) VALUES (N'dir.vw_Conversaciones (2026-11-30-041): ' + ERROR_MESSAGE());
END CATCH
GO

-- Un mensaje por fila (sin el chat interno). Direccion: ENTRANTE (cliente), SALIENTE (nosotros), NOTA_INTERNA.
-- InicioConsulta = 1 en el primer mensaje del cliente despues de una respuesta nuestra (arranca una consulta nueva);
-- en esas filas MinutosHastaRespuesta = minutos de reloj hasta la primera respuesta de una PERSONA (NULL = sin responder)
-- y MinutosHastaRespuestaCualquiera = idem contando respuestas automaticas (bot / asistente).
IF SCHEMA_ID(N'dir') IS NOT NULL
BEGIN TRY
    BEGIN TRANSACTION;
    IF OBJECT_ID(N'dir.vw_ConversacionesMensajes', N'V') IS NOT NULL DROP VIEW dir.vw_ConversacionesMensajes;
    EXEC(N'CREATE VIEW dir.vw_ConversacionesMensajes
AS
SELECT
    m.IdMensaje, m.IdConversacion, LTRIM(RTRIM(c.Canal)) AS Canal,
    NULLIF(LTRIM(RTRIM(c.ClienteCodigo)), N'''') AS ClienteCodigo, LTRIM(RTRIM(ISNULL(c.NombreVisible, N''''))) AS Contacto,
    m.FechaHora, LTRIM(RTRIM(m.Direction)) AS Direccion,
    CAST(CASE WHEN m.AutorAutomatico IS NULL THEN 0 ELSE 1 END AS int) AS Automatico,
    COALESCE(tec.Nombre, NULLIF(LTRIM(RTRIM(m.AutorAutomatico)), N''''), NULLIF(LTRIM(RTRIM(m.UsuarioAutor)), N'''')) AS Autor,
    LTRIM(RTRIM(ISNULL(m.MessageType, N''''))) AS Tipo, LTRIM(RTRIM(ISNULL(m.Origen, N''''))) AS Origen,
    CASE WHEN cfg.VerTextos = 1 THEN LEFT(m.Texto, 2000) END AS Texto,
    CAST(CASE WHEN ini.EsInicio = 1 THEN 1 ELSE 0 END AS int) AS InicioConsulta,
    CASE WHEN ini.EsInicio = 1 THEN DATEDIFF(minute, m.FechaHora, rp.Fecha) END AS MinutosHastaRespuesta,
    CASE WHEN ini.EsInicio = 1 THEN DATEDIFF(minute, m.FechaHora, ra.Fecha) END AS MinutosHastaRespuestaCualquiera
FROM dbo.CONV_MENSAJES m
INNER JOIN dbo.CONV_CONVERSACIONES c ON c.IdConversacion = m.IdConversacion
OUTER APPLY (SELECT TOP 1 LTRIM(RTRIM(tt.Nombre)) AS Nombre FROM dbo.V_TA_Tecnicos tt
             WHERE LTRIM(RTRIM(tt.IdTecnico)) = LTRIM(RTRIM(m.IdTecnicoAutor))) tec
OUTER APPLY (
    SELECT CASE WHEN ISNULL((SELECT TOP 1 p.Direction FROM dbo.CONV_MENSAJES p
                             WHERE p.IdConversacion = m.IdConversacion AND p.Direction IN (N''ENTRANTE'', N''SALIENTE'')
                               AND ISNULL(p.Origen, N'''') <> N''ENCUESTA''
                               AND (p.FechaHora < m.FechaHora OR (p.FechaHora = m.FechaHora AND p.IdMensaje < m.IdMensaje))
                             ORDER BY p.FechaHora DESC, p.IdMensaje DESC), N'''') <> N''ENTRANTE'' THEN 1 ELSE 0 END AS EsInicio
    WHERE m.Direction = N''ENTRANTE'' AND ISNULL(m.Origen, N'''') <> N''ENCUESTA'') ini
OUTER APPLY (SELECT MIN(r.FechaHora) AS Fecha FROM dbo.CONV_MENSAJES r
             WHERE ini.EsInicio = 1 AND r.IdConversacion = m.IdConversacion AND r.Direction = N''SALIENTE''
               AND r.AutorAutomatico IS NULL AND r.FechaHora >= m.FechaHora) rp
OUTER APPLY (SELECT MIN(r.FechaHora) AS Fecha FROM dbo.CONV_MENSAJES r
             WHERE ini.EsInicio = 1 AND r.IdConversacion = m.IdConversacion AND r.Direction = N''SALIENTE''
               AND r.FechaHora >= m.FechaHora) ra
CROSS JOIN (SELECT CASE WHEN UPPER(LTRIM(RTRIM(ISNULL(MAX(VALOR), N''SI'')))) IN (N''NO'', N''N'', N''0'', N''FALSE'') THEN 0 ELSE 1 END AS VerTextos
            FROM dbo.TA_CONFIGURACION WHERE CLAVE = N''IA_MCP_SOPORTE_TEXTOS'') cfg
WHERE LTRIM(RTRIM(c.Canal)) <> N''INTERNO''');
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    INSERT INTO #mcp_soporte_err (Error) VALUES (N'dir.vw_ConversacionesMensajes (2026-11-30-041): ' + ERROR_MESSAGE());
END CATCH
GO

-- Encuestas de satisfaccion enviadas al cerrar conversaciones. Calificacion: 3 = Muy bien, 2 = Regular, 1 = Mal (NULL = sin responder).
IF SCHEMA_ID(N'dir') IS NOT NULL
BEGIN TRY
    BEGIN TRANSACTION;
    IF OBJECT_ID(N'dir.vw_Encuestas', N'V') IS NOT NULL DROP VIEW dir.vw_Encuestas;
    EXEC(N'CREATE VIEW dir.vw_Encuestas
AS
SELECT
    e.IdEncuesta, e.IdConversacion, LTRIM(RTRIM(ISNULL(e.Canal, c.Canal))) AS Canal,
    NULLIF(LTRIM(RTRIM(c.ClienteCodigo)), N'''') AS ClienteCodigo, cn.Nombre AS ClienteNombre,
    LTRIM(RTRIM(ISNULL(c.NombreVisible, N''''))) AS Contacto,
    LTRIM(RTRIM(e.Estado)) AS Estado, e.FechaEnvio, e.FechaRespuesta, e.Calificacion,
    CASE e.Calificacion WHEN 3 THEN N''Muy bien'' WHEN 2 THEN N''Regular'' WHEN 1 THEN N''Mal'' END AS CalificacionTexto,
    CASE WHEN cfg.VerTextos = 1 THEN LEFT(e.Comentario, 1000) END AS Comentario,
    LTRIM(RTRIM(ISNULL(e.IdTecnicoAtendio, N''''))) AS TecnicoCodigo, ISNULL(tec.Nombre, N''Sin asignar'') AS TecnicoNombre,
    CAST(ISNULL(e.AtendidoPorAsistente, 0) AS int) AS AtendidoPorAsistente
FROM dbo.CONV_ENCUESTAS e
LEFT JOIN dbo.CONV_CONVERSACIONES c ON c.IdConversacion = e.IdConversacion
OUTER APPLY (SELECT TOP 1 LTRIM(RTRIM(cc.RAZON_SOCIAL)) AS Nombre FROM dbo.VT_CLIENTES cc
             WHERE cc.CODIGO = c.ClienteCodigo) cn
OUTER APPLY (SELECT TOP 1 LTRIM(RTRIM(tt.Nombre)) AS Nombre FROM dbo.V_TA_Tecnicos tt
             WHERE LTRIM(RTRIM(tt.IdTecnico)) = LTRIM(RTRIM(e.IdTecnicoAtendio))) tec
CROSS JOIN (SELECT CASE WHEN UPPER(LTRIM(RTRIM(ISNULL(MAX(VALOR), N''SI'')))) IN (N''NO'', N''N'', N''0'', N''FALSE'') THEN 0 ELSE 1 END AS VerTextos
            FROM dbo.TA_CONFIGURACION WHERE CLAVE = N''IA_MCP_SOPORTE_TEXTOS'') cfg');
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    INSERT INTO #mcp_soporte_err (Error) VALUES (N'dir.vw_Encuestas (2026-11-30-041): ' + ERROR_MESSAGE());
END CATCH
GO

-- Partes de horas del equipo (sin los dados de baja). Sin costo por hora.
IF SCHEMA_ID(N'dir') IS NOT NULL
BEGIN TRY
    BEGIN TRANSACTION;
    IF OBJECT_ID(N'dir.vw_PartesHoras', N'V') IS NOT NULL DROP VIEW dir.vw_PartesHoras;
    EXEC(N'CREATE VIEW dir.vw_PartesHoras
AS
SELECT
    p.IdParteHora, p.Fecha, CONVERT(char(7), p.Fecha, 120) AS AnioMes,
    NULLIF(LTRIM(RTRIM(p.ClienteCodigo)), N'''') AS ClienteCodigo, cn.Nombre AS ClienteNombre,
    p.IdTicket, t.Numero AS TicketNumero,
    LTRIM(RTRIM(ISNULL(p.IdTecnico, N''''))) AS TecnicoCodigo, ISNULL(tec.Nombre, LTRIM(RTRIM(ISNULL(p.Usuario, N'''')))) AS TecnicoNombre,
    LTRIM(RTRIM(ISNULL(p.TipoTrabajo, N''''))) AS TipoTrabajo,
    ISNULL(p.Minutos, 0) AS Minutos, CAST(ISNULL(p.Minutos, 0) / 60.0 AS decimal(10,2)) AS Horas,
    CAST(ISNULL(p.Facturable, 0) AS int) AS Facturable, CAST(ISNULL(p.Excedente, 0) AS int) AS Excedente,
    LTRIM(RTRIM(ISNULL(p.Estado, N''''))) AS Estado,
    CASE WHEN cfg.VerTextos = 1 THEN LEFT(p.Descripcion, 1000) END AS Descripcion
FROM dbo.ALFACORE_PARTES_HORAS p
LEFT JOIN dbo.TICK_TICKETS t ON t.IdTicket = p.IdTicket
OUTER APPLY (SELECT TOP 1 LTRIM(RTRIM(cc.RAZON_SOCIAL)) AS Nombre FROM dbo.VT_CLIENTES cc
             WHERE cc.CODIGO = p.ClienteCodigo) cn
OUTER APPLY (SELECT TOP 1 LTRIM(RTRIM(tt.Nombre)) AS Nombre FROM dbo.V_TA_Tecnicos tt
             WHERE LTRIM(RTRIM(tt.IdTecnico)) = LTRIM(RTRIM(p.IdTecnico))) tec
CROSS JOIN (SELECT CASE WHEN UPPER(LTRIM(RTRIM(ISNULL(MAX(VALOR), N''SI'')))) IN (N''NO'', N''N'', N''0'', N''FALSE'') THEN 0 ELSE 1 END AS VerTextos
            FROM dbo.TA_CONFIGURACION WHERE CLAVE = N''IA_MCP_SOPORTE_TEXTOS'') cfg
WHERE ISNULL(p.Baja, 0) = 0');
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    INSERT INTO #mcp_soporte_err (Error) VALUES (N'dir.vw_PartesHoras (2026-11-30-041): ' + ERROR_MESSAGE());
END CATCH
GO

DECLARE @error nvarchar(max);
SELECT @error = ISNULL(@error + NCHAR(10), N'') + Error FROM #mcp_soporte_err;
IF @error IS NOT NULL
BEGIN
    IF EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION WHERE CLAVE = N'IA_MCP_ESQUEMA_ERRORES')
        UPDATE dbo.TA_CONFIGURACION
           SET ValorAux = CASE WHEN ISNULL(CAST(ValorAux AS nvarchar(max)), N'') = N'' THEN @error
                               ELSE CAST(ValorAux AS nvarchar(max)) + NCHAR(10) + @error END
         WHERE CLAVE = N'IA_MCP_ESQUEMA_ERRORES';
    ELSE
        INSERT INTO dbo.TA_CONFIGURACION (GRUPO, CLAVE, VALOR, DESCRIPCION, ValorAux, FechaHora_Grabacion)
        VALUES (N'IA_MCP', N'IA_MCP_ESQUEMA_ERRORES', N'', N'Vistas del esquema dir que no se pudieron crear en esta base (vacio = todo bien). Lo escribe la actualizacion del MCP.', @error, GETDATE());
END
DROP TABLE #mcp_soporte_err;
GO
