# Asistente IA (antes Consultas con IA)

El 09-12-2026 el módulo pasó a llamarse **Asistente IA** en todo lo que ve el usuario (menú, títulos, mensajes, manual). Las claves internas no cambiaron: ruta `/consultas-ia`, módulo `CONSULTAS_IA`, menú `D-WEB-CONSULTAS-IA`, tablas `CONSULTAS_IA_*` y la función `CONSULTAS_DATOS` de `IA_USO`. El asistente de WhatsApp de Conversaciones pasó a llamarse **Bot de Conversaciones** (solo textos; `CONV_ASISTENTE` y las rutas siguen iguales).

Pantallas `/consultas-ia` y `/consultas-ia/configuracion`. El usuario pregunta en lenguaje común y un modelo de OpenAI responde llamando a las mismas herramientas de negocio que el conector MCP. Manual de usuario: `src/AlfaCore/Docs/manual_consultas_ia.md`.

## Piezas

| Pieza | Dónde | Qué hace |
|---|---|---|
| Herramientas | `src/AlfaCore.Dir` (Tools, Infra, Security) | Biblioteca compartida por `AlfaCore.Mcp` y `AlfaCore`. Se movió desde `AlfaCore.Mcp` sin cambiar el comportamiento del MCP. |
| Catálogo | `AlfaCore.Dir/Tools/CatalogoHerramientas.cs` | Lee los métodos `[McpServerTool]` por reflexión, arma el JSON schema de cada uno y los invoca con argumentos JSON. `TiposNegocio` = `NegocioTools`, `FichaTools`, `ComprasTools`, `ChequesTools`, `StockTools`. |
| Conexión | `Services/ConsultasIa/ConsultasIaConexion.cs` | `ConsultasIaConexionResolver` (`IConexionResolver`). Toma la base de la sesión, lee `ALFA_CENTRAL.MCP_BASE` y arma la conexión con el login `mcp_ro_<idbase>`. Nunca usa la conexión SQL de la sesión. Corta con un mensaje si no hay base en la sesión, si la base no está habilitada, si el usuario no es `mcp_ro_<idbase>` o si la clave no se puede descifrar (DPAPI de otra máquina). Guarda el resultado 30 segundos. |
| Servicio | `Services/ConsultasIa/ConsultasIaService.cs` | Ciclo de OpenAI `chat/completions` con herramientas: hasta 6 rondas, y en la última `tool_choice=none`. Antes de cada pregunta controla los topes. Cada llamada se registra en `IA_USO` con la función `CONSULTAS_DATOS`. También guarda el historial. |
| Herramientas para la IA | `Services/ConsultasIa/ConsultasIaHerramientas.cs` | Filtra lo que se ofrece al modelo. Saca costos cuando el usuario no tiene permiso. Recorta lo que se le manda al modelo (40.000 caracteres). Maneja las fechas relativas de las frecuentes. |
| Configuración | `Services/ConsultasIa/ConsultasIaConfigService.cs` | Permisos por usuario, el modelo y el estado de los créditos. |

En `Program.cs`, `ToolRunner` se registra con `ToolRunnerOptions { ExigirMcpHabilitado = false }`. En AlfaCore la habilitación la dan dos cosas: la fila en `MCP_BASE` y el permiso del usuario. No se mira el interruptor `IA_MCP_HABILITADO` del conector. La auditoría sigue yendo a `IA_LOG_CONSULTAS` con el usuario `web:<usuario>`.

## Qué herramientas ve la IA

Solo las de negocio: ventas, compras, fichas, rankings, deuda y stock. Nunca se ofrecen las de soporte (tickets, conversaciones, encuestas, partes), ni `consultar_sql`, ni `describir_esquema`. `ConsultasIaTests.ElCatalogoSoloOfreceHerramientasDeNegocio` lo verifica.

Sin el permiso **Ve costos y márgenes**:

- `QuitarCostos` elimina las columnas, totales, advertencias y oraciones del criterio que mencionan costo, margen, ganancia, rentabilidad o utilidad. Eso pasa antes de mandar el resultado al modelo y antes de guardarlo.
- `ranking_articulos` se fuerza a `criterio=facturacion`.
- El prompt de sistema le prohíbe al modelo calcular o estimar esos valores.

## Créditos y modelo

- Antes de cada pregunta se controlan dos topes. Primero el del cliente, con `IIaConsumoService.GetTopeEstadoBaseActivaAsync`. Después el tope propio del usuario, si tiene uno: es la suma de `CONSULTAS_IA_MENSAJE.Creditos` del mes.
- Los créditos de cada respuesta salen de `IA_PRECIO_MODELO` (la coincidencia de prefijo más larga) dividido `IA_CONFIG.USD_POR_CREDITO`.
- El modelo sale de la tabla central `ALFA_CENTRAL.dbo.CONSULTAS_IA_MODELO`, con columnas `IdCliente`, `IdBase` (0 = todo el cliente) y `Modelo`. El servicio la crea la primera vez que la necesita. El orden de prioridad es: el modelo de la base, después el del cliente, después `AsistenteModeloPorDefecto`.
- Solo el SuperAdmin puede cambiar el modelo. Las opciones son las de `AsistenteModelosDisponibles`.

## Historial (base del cliente)

Update `2026-12-03-071__consultas_ia_historial_menu_web.sql`:

- `CONSULTAS_IA_USUARIO`: los permisos de cada usuario y su tope propio.
- `CONSULTAS_IA_PROYECTO`, `CONSULTAS_IA_CONVERSACION` (con las marcas `Fijada` y `Baja`) y `CONSULTAS_IA_MENSAJE`. Cada mensaje guarda las herramientas en `HerramientasJson`, los tokens y los créditos.
- `CONSULTAS_IA_FRECUENTE`: las llamadas guardadas, con las fechas como marcas `{inicio_mes}`, `{hoy}`, `{fin_mes_anterior}`, etc., y el último resultado. Al actualizar una frecuente se ejecutan las herramientas directamente, sin pasar por la IA.
- Menú web: el módulo `D-WEB-CONSULTAS-IA`, con `PadreClave='D'` y `OrdenWeb` 97, y el permiso de acción `D-WEB-CONSULTAS-IA-CONFIG`. No se usó `D97` porque ya existe en el `TA_MENU` legacy.

El historial se lee y se graba con la conexión de la sesión. El login `mcp_ro` solo puede leer el esquema `dir`.

## Permisos

- Si el usuario no tiene fila en `CONSULTAS_IA_USUARIO`: el Administrador del sistema tiene todos los permisos y el resto no puede usarlo. El SuperAdmin siempre tiene todos.
- La pantalla de configuración la ven el SuperAdmin, el `TA_USUARIOS.Administrador` y quien tenga el permiso explícito `D-WEB-CONSULTAS-IA-CONFIG`.

## Rubro del negocio

Las preguntas sugeridas y un párrafo de contexto para la IA salen del rubro de la base (Administrar → Rubros, ver `docs/modulos/rubros.md`). Sin rubro, o si la central no responde, se muestran las sugerencias fijas.

## Emails

- Modo por base en `TA_CONFIGURACION.CONSULTAS_IA_EMAIL`: `NO`, `BOTON` (valor sin configurar) o `IA`. Lo graba la pantalla de configuración. Permiso por usuario en `CONSULTAS_IA_USUARIO.EnviaEmails`; sin fila, lo tiene el administrador del sistema. Actualización `2026-12-04-071__consultas_ia_email.sql`.
- **Botón:** `EnviarEmailAsync` manda las tablas en Excel (`ExportarExcel`) con `CorreoSalienteService`, es decir la cuenta del usuario, la de la base o la de respaldo de Alfa con su tope mensual. En una base demo no se manda nada.
- **IA:** con el modo `IA` y el permiso, se le ofrece al modelo la herramienta propia `preparar_email`. No es del MCP y no queda en las frecuentes. **No envía:** guarda el email en `CONSULTAS_IA_MENSAJE.EmailJson` con estado `PENDIENTE`. El usuario lo ve debajo de la respuesta, lo puede corregir y lo manda con `ConfirmarEmailAsync`, o lo descarta. Los adjuntos son las tablas de esa respuesta o, si no consultó datos, las de la última respuesta anterior con tablas (`AdjuntoDeMensaje`).
- Cada envío, OK o con error, queda en `V_MA_EMAILMOV` (el mismo historial de mails del VB6) y en la auditoría (`ConsultasIA / EnviarEmail`).

## Pregunta con audio (05-12-2026)

- Botón de micrófono al lado de **Enviar**. Graba en el navegador con `conversacionesAudio` (`wwwroot/js/conversaciones.js`, el mismo de Conversaciones), hasta 2 minutos; tocando **Detener** (o al llegar a los 2 minutos) se pasa a texto.
- `TranscribirPreguntaAsync` hace los mismos controles que una pregunta (módulo, permiso del usuario, topes de créditos) y transcribe con `ConversacionAsistenteService.TranscribirAudioAsync` (`OPENAI_TRANSCRIBE_MODEL`, por defecto `gpt-4o-mini-transcribe`, en castellano). El consumo queda en IA_USO como transcripción. Audio de 1 KB a 8 MB.
- El texto queda en la caja para revisarlo y se manda con **Enviar**: una palabra mal entendida no gasta una consulta. El audio no se guarda.
- Al salir de la pantalla mientras graba se llama a `conversacionesAudio.cancelRecording` para apagar el micrófono. Si el navegador no tiene permiso de micrófono, se avisa cómo darlo.

## Preguntas de uso del sistema ("¿cómo cargo un cheque?")

Herramienta `buscar_ayuda_sistema` (`AyudaSistemaService`), siempre disponible. No lee datos ni se muestra como tabla.

- **AlfaCore**: manuales de `src/AlfaCore/Docs` (`AyudaIaService.Recuperar`, con el camino de menú de cada pantalla) y las opciones web del menú del usuario.
- **Alfa Gestión**: solo si el cliente es legacy (`Clientes.EsClienteLegacy` en ALFA_CENTRAL). Opciones habilitadas de `TA_MENU` con `Proceso` `Shell:...` (se guardan 10 min por base; no se filtran por permisos del usuario en el VB6) y la base de conocimientos de ALFA NET (AlfaKnowledge).
- La conexión a AlfaKnowledge es **una sola, la de ALFA NET**: `CONV_ALFAKNOWLEDGE_*` de `TA_CONFIGURACION` en ALFANET2007 (conexión `AlfaGestion`). No se usa la configuración de Conversaciones de cada base.
- Llama a `POST /api/external/search` de AlfaKnowledge (sin IA, excluye "uso interno únicamente"). Si el AlfaKnowledge publicado todavía no lo tiene (404), usa las citas de `suggest-reply`, que es más lento.
- Se decide por tema, no por cliente: la IA recibe todo con el sistema de cada opción y documento, responde primero con AlfaCore y agrega una nota de Alfa Gestión. Un cliente SaaS nunca ve Alfa Gestión.

## Módulo contratable y prueba sin cargo

Consultas con IA se vende aparte, como módulo de ALFA_CENTRAL con código `CONSULTAS_IA`.

- Activación explícita: está en `CompraIaHabilitacion.CodigosConActivacionExplicita`, así que también los clientes legacy necesitan tenerlo en `ClienteModulos` (no alcanza con el menú `D`).
- Si el módulo `CONSULTAS_IA` no está cargado en `Modulos`, o la central no responde, **no se bloquea** (se deja usar como hasta ahora).
- Contratado o en prueba vigente: se usa. En prueba, la pantalla muestra "Demo sin cargo · Te quedan N días (hasta el dd/MM/aaaa)".
- Sin contrato, solicitado, suspendido o con la prueba vencida: la pantalla explica el motivo y quien administra la base ve "Pedir una prueba sin cargo". El pedido entra en `Administrar → Solicitudes` (estado `Solicitado`).
- Invitación a probarlo (en lugar del error): si el módulo no está contratado (o la prueba venció) **o la base no está habilitada en `MCP_BASE`**, la pantalla muestra beneficios, preguntas de ejemplo del rubro y el botón "Quiero probarlo sin cargo" ("Quiero contratarlo" si ya usó la prueba). Lo puede tocar cualquier usuario. El pedido:
  - manda un mail a `administracion@alfagestion.com.ar` (o a `ConsultasIa:EmailPedidos` del appsettings) con la cuenta de ALFA NET (`RegistroPublico:Email*`): empresa, cliente, base, usuario, rubro y los pasos para activarlo;
  - si el módulo `CONSULTAS_IA` está cargado, además deja la solicitud en Administrar → Solicitudes;
  - queda en `TA_CONFIGURACION` `CONSULTAS_IA_PEDIDO_PRUEBA` ("aaaa-MM-dd HH:mm|usuario") y no se repite por 7 días.
- Prueba automática (decisión 04-12-2026): un **administrador** de la base (`TA_USUARIOS.Administrador`) ve "Activar la prueba sin cargo (N días)" en lugar del pedido, si el módulo está cargado, no usó la prueba, no está suspendido y el plan tiene `DiasPrueba` (el mayor de los planes activos). Al tocarlo, sin intervención de ALFA NET:
  - habilita la base como el Habilitar de /admin (`CentralMcpService.HabilitarBaseAutoservicioAsync`: aplica actualizaciones si falta el esquema, crea `mcp_ro_<id>`, audita `McpHabilitarBaseAutoservicio`);
  - deja `CONSULTAS_IA` en `Prueba` por esos días (`CentralAdminService.IniciarPruebaModuloAsync`, `ActivadoPor = prueba-auto:<usuario>`);
  - los administradores ya consultan (sin fila en `CONSULTAS_IA_USUARIO` tienen todo); al resto lo habilitan en Configuración;
  - manda a administración un mail informativo ("Activó la prueba sin cargo"). Si algo falla, queda el pedido de siempre con el motivo en el mail.
  - Los demás usuarios siguen viendo "Quiero probarlo sin cargo" (pedido). Con la prueba ya usada, siempre es pedido ("Quiero contratarlo").
- ALFA NET (SuperAdmin) entra igual, con un aviso "Acceso ALFA NET". Si la base no está habilitada, ve el error con el camino para habilitarla.
- El control está en el servicio (`ControlarModuloAsync`): preguntar, ejecutar frecuentes y mandar emails.
- Días de prueba y aviso antes de vencer: se toman del plan (`Planes.DiasPrueba`) y de `ModuloPruebaRecordatorioHostedService`. El recordatorio dice el precio del plan (moneda y si es por mes o por año). Al vencer pasa a `Suspendido`.

Para ofrecerlo: en `Administrar → Módulos` crear el módulo `CONSULTAS_IA` (raíz de menú `D-WEB-CONSULTAS-IA`), cargarle un plan con días de prueba y asignarlo al cliente (arranca en `Prueba`).

## Habilitar una base

La base tiene que tener fila en `MCP_BASE`, con `Habilitada=1`, el login `mcp_ro_<idbase>` y la clave cifrada con DPAPI. Se habilita desde `/admin` (`CentralMcpService.HabilitarBaseAsync`) **en el servidor donde corre AlfaCore**. Una clave cifrada en otra máquina no se puede descifrar, y la pantalla muestra un aviso para volver a habilitarla.

## Tareas: la IA prepara, el usuario confirma (09-12-2026)

Primera fase de tareas, sobre artículos. Script `2026-12-09-001__asistente_ia_tareas.sql` (columna `CONSULTAS_IA_USUARIO.HaceTareas` y nombres del menú web).

| Pieza | Dónde | Qué hace |
|---|---|---|
| Herramientas propias | `Services/ConsultasIa/ConsultasIaTareasService.cs` | `resumen_articulos` (lectura: cantidad por rubro, sin precio, sin costo), `preparar_cambio_precios`, `preparar_alta_articulos`. Se ofrecen solo si el usuario tiene acceso a `/articulos` (`IMenuService.GetNodeByRouteAsync`); las dos de tareas, además, solo con el permiso `HaceTareas`. |
| Confirmar / descartar | `Services/ConsultasIa/ConsultasIaService.Tareas.cs` | La tarea vive en `CONSULTAS_IA_MENSAJE.HerramientasJson` (`ConsultasIaLlamadaDto.Tarea`). `ConfirmarTareaAsync` vuelve a controlar módulo y permisos, toma el mensaje con `UPDLOCK`, exige estado `PENDIENTE` y menos de 24 h, lo pasa a `EN_CURSO` y recién ahí ejecuta. Si el error es para el usuario vuelve a `PENDIENTE` con el mensaje (se puede reintentar); si es inesperado queda `FALLIDA` con código de incidente. Audita `ConfirmarTarea`. |
| Pantalla | `Components/Pages/ConsultasIa.razor` (`TareaPreparada`) | Tarjeta bajo la vista previa con **Confirmar** / **Descartar**; cerrada muestra el resultado y un acceso al borrador de precios o a Artículos. |

- **Cambio de precios:** arma un `ArticuloLoteRequest` con los códigos exactos de la vista previa y lo ejecuta con `ArticulosService.AplicarLoteAsync` (respeta borrador de precios, fórmulas, Retail, redondeo). La vista previa usa el mismo cálculo (`ArticuloLoteCalculo`). Sin "Ve costos" no se ofrece tocar el costo ni la utilidad.
- **Alta de artículos:** hasta 100 por tarea dictadas por chat; por planilla o lista pegada (`ConsultasIaPlanilla`), hasta 5.000. Saltea los que ya existen (código de barras o descripción exacta), resuelve rubro y unidad por código o descripción (si no existen, `SaveAsync` los crea y se avisa), numera siguiendo el prefijo del rubro y graba con `SaveAsync` en todas las listas.
- **Deshacer (30-12-2026):** `DeshacerTareaAsync`, hasta 24 h después de hecha (`ConsultasIaTareaDto.SePuedeDeshacer`), con los mismos controles que confirmar. Lo necesario para volver atrás se guarda en la tarea (`ConsultasIaDeshacerDto`). Artículos: `ArticulosService.EliminarSinUsoAsync`, que no borra un código que figure en otra tabla. Precios: acción por lote `Restaurar`, que saltea los que cambiaron después. Acciones de Alfi: cada una declara su `Reversa` en `AccionPreparada`; sin ella no aparece el botón.
- **Avance:** `ConfirmarTareaAsync` recibe `alAvanzar` (van, son). Medido contra la base de pruebas: 1.200 artículos en unos 75 segundos.
- **Archivo recordado:** la planilla adjunta sigue disponible para las preguntas siguientes de la misma charla (`AdjuntoDeLaCharla`), solo en memoria.
- **«Llevame a la pantalla» desde el módulo completo:** `AlfiAvisos.PedirGuia` le pasa a la burbuja la charla y la guía; la burbuja trae los mensajes con `GetMensajesAsync` y la sigue ahí. Si la burbuja está apagada, el botón solo navega.
- **Qué se ofrece:** `AlfiCapacidades`, una sola lista para la bienvenida y la burbuja, filtrada por permiso y menú.
- **No hace:** facturas, cobros, asientos ni bajas (salvo deshacer un alta propia sin uso).
- Pruebas: `AsistenteIaTareasTests`.
- Próximas fases: recetas/fórmulas, notas de pedido, avisos.

## Pendiente (fases siguientes)

- Gráficos en las respuestas.
- Compartir una consulta con otros usuarios.
- Programar las frecuentes por mail.

## Comprobantes adjuntos (05-12-2026)

Con el clip del cuadro de consulta el usuario adjunta un archivo y elige qué hacer con él. La IA **no graba nada**:
lee el archivo con el lector que ya usa la pantalla correspondiente, muestra un resumen en el chat y ofrece abrir esa
pantalla con el borrador completo para revisarlo y grabarlo con todas sus validaciones.

- Servicio: `Services/ConsultasIa/ConsultasIaDocumentosService.cs` (`IConsultasIaDocumentosService`).
- Cada acción se ofrece solo si el usuario ve la ruta en el menú (`IMenuService.GetNodeByRouteAsync`: permiso +
  módulo contratado) y tiene los permisos propios de la acción. Además exige Consultas IA habilitado
  (`IConsultasIaService.ControlarAccesoAsync`). No consume créditos de Consultas IA: la lectura es la misma de Carga de compras.
- **Etapa 1 – Comprobante de compra** (`COMPRA`): ruta `/compras/carga` + permiso `D016004` (Recepción documental).
  Usa `CompraCargaService.LeerArchivosAsync(..., unSoloComprobante: true)` (sube a Recepción documental y lee con IA;
  varios archivos = páginas del mismo comprobante) y `OrigenAsync` para el resumen (proveedor, comprobante, fecha,
  total, renglones reconocidos, aviso si ya está registrado). El botón abre `/compras/carga?documento={id}`.
- El resultado se muestra en el hilo pero no se guarda en el historial de la conversación (el documento queda en
  Recepción documental).

- **Etapa 2 – Extracto bancario** (`EXTRACTO`, ruta `/caja-bancos/conciliacion-bancaria`) y **liquidación de tarjeta**
  (`TARJETA`, ruta `/caja-bancos/conciliacion-tarjetas`): un archivo por vez, leído con el lector de su pantalla
  (`ConciliacionBancariaService.LeerAsync` / `ConciliacionTarjetasService.LeerAsync`) para el resumen (banco, movimientos,
  período, ingresos/egresos; tarjeta, cupones, bruto/neto, cuenta sugerida). El archivo pasa a la pantalla por
  `ConsultasIaTraspasos` (`?desdeIa=`, `Ver`: no se consume, por el prerender y las recargas; vence a los 30 minutos)
  y ahí el usuario confirma banco/cuenta/sucursal y procesa o importa como siempre.

- **Etapa 3 – Lista de costos del proveedor** (`COSTOS`, ruta `/costos/nueva` o `/costos`): un archivo `.xlsx`,
  `.csv` o `.txt` (hasta 25 MB). Se detectan las columnas con `ICostosService.DetectFileColumnsAsync` y se propone el
  perfil (proveedor) por el nombre del archivo (`PerfilPorNombreArchivo`: todas las palabras significativas del
  proveedor o su cuenta; si coincide más de uno, no se propone). Abre `/costos/nueva?desdeIa=&perfil=` con el archivo
  cargado; el usuario confirma perfil y columna de costo e importa, revisa el cruce en el lote y aplica. El borrador de
  precios es opcional, como siempre en Costos: con `PreciosArticulosPorBorrador=SI` los precios nuevos van al borrador,
  si no se graban al aplicar (con deshacer en el lote).

- **Etapa 4 – Alta de cliente o proveedor** (`CLIENTE` / `PROVEEDOR`, rutas `/clientes` y `/proveedores`): hasta 3
  archivos (PDF o fotos) de una constancia de CUIT, factura o tarjeta. Una llamada de visión (`OPENAI_MODEL`, por defecto
  gpt-4o-mini) lee CUIT/DNI, razón social, mail y teléfono (en una factura: el receptor si es cliente, el emisor si es
  proveedor). Se valida el dígito del CUIT, se busca si ya existe (con y sin guiones: en ese caso se ofrece abrir la
  ficha existente) y se consulta el padrón de ARCA para el resumen. Abre `{ruta}?altaIa=` → ficha nueva con lo leído y
  la consulta ARCA hecha; el usuario revisa y graba. La importación masiva de maestros no se hace (decisión 09-12-2026).

Próximas etapas: a definir. Ventas/presupuestos: la IA arma el borrador y se abre la pantalla de carga; nunca emite
comprobantes por su cuenta.

## Presupuestos desde el chat (05-12-2026)

"Hacele un presupuesto a Fernando López por un sistema de gestión a 100000": la IA llama a `preparar_presupuesto`
(`Services/ConsultasIa/ConsultasIaPresupuestoService.cs`). No graba nada: arma un presupuesto **PR de Carga directa**
y el usuario lo abre con **"Abrir en Carga directa"**, lo revisa y lo graba ahí.

- Se ofrece solo si el usuario ve Carga directa en su menú (`/ventas/carga-comprobantes/nuevo` o `/ventas/carga-comprobantes`)
  y la base tiene talonario PR para la carga directa.
- **Neto o final:** si el usuario dio precios y no dijo si son más IVA o finales, la IA tiene que preguntarlo. Lo exige el
  servidor: sin `precio_tipo` neto/final no se arma. Los finales se pasan a neto con la alícuota del artículo o la general.
- Cliente: búsqueda de Carga directa; si no aparece con el texto completo, por la palabra más larga exigiendo todas
  ("Fernando López" = "LOPEZ FERNANDO"). Varios candidatos: la IA muestra las opciones y pregunta.
- Renglones: código exacto o búsqueda de artículos de Carga directa. Sin artículo y con precio va como **concepto libre**;
  sin artículo ni precio, la IA pregunta. Un precio pedido en un artículo se aplica como precio editado del renglón
  (solo si el usuario tiene permiso de editar precios; si no, queda el de lista con aviso).
- Traspaso a la pantalla: `ConsultasIaTraspasos` (singleton) guarda el borrador con un código de un solo uso, 30 minutos,
  mismo usuario y base. Carga directa lo toma con `?desdeIa=` y no restaura el borrador del navegador (avisa si lo reemplazó).
- El resultado queda en el historial de la consulta (tabla de renglones + botón), dentro de `HerramientasJson`.
  No se puede guardar como consulta frecuente.
