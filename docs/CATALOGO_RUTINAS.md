# Catálogo de rutinas - Alfa Gestión

Catálogo inicial generado sobre el código actual del repositorio `AlfaCore`.

Criterio aplicado:

- Se documentaron rutinas con impacto funcional, de negocio, operación o acceso a datos.
- Se omitieron archivos demo o triviales sin valor funcional para producción.
- Solo se incluyó comportamiento verificable en código.
- Cuando un objeto SQL tiene prefijo ambiguo (`V_`, `MV_`, `TA_`), no se asumió su tipo técnico real sin validar en SQL Server.

## Navegación y base operativa

### CobranzasService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/CobranzasService.cs`
- Propósito: prepara y registra cobranzas rápidas CB desde Conciliación, con banco, retenciones y aplicación parcial a un comprobante; base compartida para el futuro módulo Cobranzas.
- Datos que usa: `V_MV_CPTE`, `MV_ASIENTOS`, `MV_APLICACION`, `VE_CPTES_SALDOS_VENTAS`, `MA_CUENTAS`, `V_TA_CPTE`, `MA_SUBDIARIOS`, `MA_SUBDIARIOSCOMPROBANTES`, `MV_EJERCICIOS`, `TA_USUARIOS`, `TA_CONFIGURACION`, `ALFACORE_COBRANZA_OPERACION` y tablas `BK_` de conciliación.
- Observaciones: sesión y permisos por unidad, transacción Serializable, numeración bloqueada, hash/idempotencia y control único por movimiento. Medios en pesos DB/RI/RB/RG/RO, certificado en TJ_AUTORIZO. Sugiere la última retención confirmada del cliente/unidad desde MV_ASIENTOS, con diferencia editable y memoria en el propio recibo. Ver `docs/modulos/cobranzas.md`.

### MedioPagoBuscador

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/MedioPagoBuscador.cs`
- Propósito: carga de medios de pago tipeando el código, como en el POS: filtra por código opcional, cuenta o descripción, resuelve el medio con Enter o al salir del campo (Tab) y lee importes en formato argentino (`1.248,50`) o con punto.
- Datos que usa: ninguno (trabaja sobre la lista de medios que recibe; el código opcional sale de `MA_CUENTAS.CodigoOpcional`).
- Observaciones: la usan la ventana de cobro directa (`CobranzaRapidaDialog`, módulo Cobranzas) y la Orden de Pago. Tests en `OrdenPagoListadoTests` y `CobranzaDirectaTests`.

### NumeroLeido

- Tipo: Service
- Ubicación: `src/AlfaCore/Common/NumeroLeido.cs`
- Propósito: interpreta importes y cantidades leídos de documentos (IA, OCR, planillas) en formato argentino (`25.490,00`) o anglosajón (`25,490.00`): con ambos separadores el último es el decimal; uno solo repetido es de miles; uno solo una vez es el decimal. Admite `$`, `%`, espacios y negativos con `-` o paréntesis.
- Datos que usa: ninguno.
- Observaciones: lo usan la lectura de compras con IA (`InterfacesService.ParseFlexibleDecimal`) y el matching de renglones (`CompraCargaService.Matching`). Tests en `CompraLecturaImportesTests`.

### SqlInterbloqueo

- Tipo: Service
- Ubicación: `src/AlfaCore/Common/SqlInterbloqueo.cs`
- Propósito: reintenta una operación cuando SQL Server la cancela por interbloqueo (error 1205), con espera creciente (3 intentos por defecto).
- Datos que usa: ninguno (envuelve el delegado que recibe).
- Observaciones: solo para lecturas u operaciones repetibles sin efectos duplicados. La usan la bandeja de Conversaciones (`ConversacionesService.GetInboxPagedAsync`), que fallaba unas 60-70 veces por día en producción, y la lectura de la charla abierta (`GetMessagesPageAsync`, `GetMessagesAsync` y adjuntos), que se refresca cada 3 s y chocaba con los webhooks en charlas muy activas (AUX_ERR 33711, 18/12/2026).

### ConciliacionBancariaService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ConciliacionBancariaService.cs`
- Propósito: importa extractos de Provincia, Santander y Mercado Pago, evita duplicados y prepara clasificación y propuestas para revisión en Caja y Bancos.
- Datos que usa: `BK_ImportacionExtracto`, `BK_ExtractoMovimiento`, `BK_MovimientoClasificado`, `BK_MovimientoMatch`, `BK_MovimientoAplicacion`, `BK_ReglaInterpretacion`, `BK_AliasClienteBanco`, `BK_GeneracionAlfaLog`, `MA_CUENTAS`, `VT_CLIENTES`, `VE_CPTES_SALDOS_VENTAS`, `VE_COBRANZAS_REALIZADAS`, `TA_CONFIGURACION`.
- Observaciones: usa sesión activa, permisos, Dapper y transacción; permite corrección manual versionada de clasificación y consulta contextual de facturas/orígenes en `ConciliacionBancariaService.Revision.cs` y cuenta corriente con recibos legacy, contrapartidas y aplicaciones en `ConciliacionBancariaService.CuentaCorriente.cs` (MV_ASIENTOS, MV_APLICACION, V_MV_CPTE, TA_MONEDAS y TA_USUARIOS). El parcial `ConciliacionBancariaService.Vinculos.cs` compara banco/contabilidad, confirma y deshace vínculos auditados en BK_Conciliacion/Banco/Alfa, respetando MV_CONCILIACION legacy y MV_ASIENTOS.Conciliado. El parcial `ConciliacionBancariaService.CobroExistente.cs` reconoce recibos legacy en BK_CobroExistente, con confirmación e idempotencia, sin generar nuevas registraciones ni conciliar. ConciliacionExtractoLector admite XLSX, XLS, CSV y PDF de texto Nación/Hipotecario (pypdf local, saldos verificados, mismo Python de Recepción documental y transporte PdfPythonProceso compartido con tarjetas), con normalización mediante ConciliacionArchivoTabular/ExcelDataReader y detección de la variante Provincia con cabecera en fila 6. Mercado Pago admite archivos renombrados con fecha de referencia explícita, sugerida desde creación del XLSX cuando existe y revalidada al importar; las conversiones no inventan fechas de descarga. El parcial ConciliacionBancariaService.Clientes.cs permite asignar cliente con prioridad manual, regenerar la propuesta y recordar un alias bancario en BK_AliasClienteBanco para próximas importaciones, con auditoría, reevaluación individual y controles de conflicto. Normaliza CUIT y distingue cuentas del mismo titular por coincidencia única de saldo/importe, incluso con alias recordado. No genera cobranzas ni asientos. El parcial `ConciliacionBancariaService.Gastos.cs` genera el asiento CC mensual de gastos e impuestos bancarios con Libro de IVA Compras y concilia todos sus movimientos contra el renglón del banco; el cálculo y la clasificación por concepto están en `ConciliacionGastosBancarios.cs` y la reserva de numeración CC (`ReservarNumeracionCcAsync`) se comparte con el asiento individual. Ver `docs/modulos/conciliacion-bancaria.md`.

### PermissionService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/PermissionService.cs`
- Propósito: regla única de permisos web para el menú y las pantallas: sin permisos cargados ve todo, con permisos ve solo lo tildado; los permisos explícitos se dan solo si están tildados.
- Datos que usa: `ALFACORE_TAREAS_WEB`, `ALFACORE_PERMISOS_WEB_EXPLICITOS`, `CONV_ADMINISTRADORES`.
- Observaciones: ante un error de lectura niega el acceso. Usar `HasAccessAsync(clave)` en vez de consultar las tablas de permisos a mano.

### PermisosWebCatalogo

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/PermisosWebCatalogo.cs`
- Propósito: catálogo único de permisos de acción (partes de un módulo sin pantalla propia), dónde se guarda cada uno y cuáles son explícitos.
- Datos que usa: no usa SQL; las filas en `ALFACORE_MENU_WEB` las crea el script 2026-11-18-001.
- Observaciones: primeros permisos: Plantillas de WhatsApp, Configurar Conversaciones y Ver todos los números.

### AutorizacionTareasService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/AutorizacionTareasService.cs`
- Propósito: Seguridad > Autorización de tareas y Seguridad > Perfiles: árbol de permisos por usuario, asignaciones (unidad, caja, depósito), perfiles y su aplicación a los usuarios.
- Datos que usa: `ALFACORE_MENU_WEB`, `ALFACORE_TAREAS_WEB`, `ALFACORE_PERMISOS_WEB_EXPLICITOS`, `ALFACORE_PERFILES_WEB`, `ALFACORE_PERFILES_WEB_CLAVES`, `ALFACORE_PERFILES_WEB_USUARIOS`, `CONV_ADMINISTRADORES`, `TA_USUARIOS`, `V_TA_UnidadNegocio`, `V_TA_CAJAS`, `V_TA_DEPOSITO`.
- Observaciones: los permisos del perfil se copian marcados con `IdPerfil` (NULL = propio) y se resincronizan al cambiar el perfil; filtra por módulos contratados. Árbol compartido de las pantallas en `Models/MenuAutorizacionArbol.cs`; aviso de pantalla sin permiso en `Components/Shared/SinPermisoAviso.razor`.

### AccesosConversaciones

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/AccesosConversaciones.razor`
- Propósito: Seguridad > Accesos a Conversaciones: quién ve todos los números de WhatsApp y qué usuarios atienden cada número (antes en Conversaciones > Configuración > Operación y accesos).
- Datos que usa: `CONV_ADMINISTRADORES`, `CONV_WHATSAPP_NUMERO_USUARIOS`, `CONV_WHATSAPP_NUMEROS`, `TA_USUARIOS` (vía `IConversacionesConfigService`).
- Observaciones: requiere "Configurar Conversaciones" o administrador del sistema; lee con la base de la ruta y guarda solo los usuarios de cada número (`SaveWhatsAppNumeroUsuariosAsync`). Un número sin usuarios lo ven todos.

### Launcher

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/Launcher.razor`
- Propósito: pantalla inicial que centraliza el acceso a los módulos principales del sistema web.
- Datos que usa: no usa objetos SQL; navega a Compras, Ventas, Stock, Caja y Bancos, Contabilidad, Consultas, Costos y Auditoría.
- Observaciones: funciona como portal de entrada general de Alfa Gestión Web.

### Ayuda

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/Ayuda.razor`
- Propósito: centro de ayuda navegable y buscable para uso funcional de la aplicación.
- Datos que usa: contenido Markdown embebido/documental del proyecto.
- Observaciones: no resuelve lógica de negocio, pero sí es parte funcional del producto para soporte y adopción.

### AyudaManuales

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/AyudaManuales.cs`
- Propósito: catálogo cerrado de manuales embebidos (`src/AlfaCore/Docs/manual_*.md`) y mapa pantalla → manual y artículo que abre el ícono de ayuda (`Pantallas`, `TemaParaRuta`, `SeccionParaRuta`).
- Datos que usa: recursos Markdown embebidos; no lee base de datos ni rutas aportadas por el usuario.
- Observaciones: un manual por módulo (`AyudaTema.Grupo` = módulo del menú; la ventana de ayuda los muestra en un selector agrupado). Cada `##`/`###` con texto propio es un artículo (los títulos que solo agrupan y el «Índice» no). `BuscarEnTodo` busca en todos los manuales ordenado por coincidencias, con ventaja para el manual actual; `TerminosBusqueda` (sin acentos, sin palabras vacías ni plural) y `Puntaje` (3 por palabra en el título, 1 en el texto) son compartidos con `AyudaIaService.Recuperar`. Al crear una pantalla, documentarla en el manual de su módulo y agregar su ruta a `Pantallas` (lo específico antes que lo general; `$` al final = la ruta termina ahí). `AyudaContextualTests` falla si el artículo no existe o si una pestaña de módulo o una entrada del engranaje no tiene ayuda. El chat con IA (`AyudaIaService`) usa los mismos manuales. **Íconos:** en los manuales, `[[bi:nombre]]` delante del nombre de un botón (`[[bi:life-preserver]] **Crear ticket desde mensajes**`) se dibuja como el ícono real (`Html`, clase `ayuda-icono`); `AyudaIaTests` falla si un ícono no lo usa ninguna pantalla, y `AyudaIaService.ValidarRespuesta` saca los que la IA inventa. Al documentar una pantalla, decir dónde está cada botón (barra de arriba, a la derecha de la caja…), su ícono y el texto que aparece al pasar el mouse. `PantallaPrincipal` da el camino del menú para los artículos sin pantalla propia en manuales de varias pantallas.

### AyudaHistorialService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/AyudaHistorialService.cs`
- Propósito: historial de la ayuda con IA por usuario y conversación (guardar, listar, abrir y borrar).
- Datos que usa: `dbo.AYUDA_IA_MENSAJES` (script `2026-11-26-010__ayuda_ia_historial.sql`) y `TA_CONFIGURACION.AYUDA_IA_HISTORIAL_DIAS` (60 por defecto): al guardar borra lo más viejo.
- Observaciones: sin la tabla (base sin actualizar) la ayuda funciona igual, sin historial. Las fuentes guardadas se vuelven a leer de los manuales y se descartan las que ya no existen.

### AyudaGuias

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/AyudaGuias.cs`
- Propósito: guías paso a paso del Asistente Alfa ("Guiame"): llevar a la pantalla e iluminar el botón a tocar.
- Datos que usa: catálogo estático; cada guía cita un artículo de `AyudaManuales` y usa el menú del usuario (`AyudaIaService.CaminoMenu`) para ofrecerse sólo si tiene la pantalla.
- Observaciones: la IA no elige la guía; `ParaRespuesta` recorre los artículos citados y usa la guía escrita a mano o, si no hay, `Automatica`: la pantalla del artículo (`AyudaIaService.Pantalla`) y los botones que nombra el manual (`[[bi:icono]] **Etiqueta**`, de los pasos numerados si los hay), que el navegador busca por texto e ícono; cada cosa en negrita de la primera oración de un paso numerado (casilla, solapa, sección) es un paso propio; lo que sigue es aclaración. Los artículos del mostrador entran por la tarjeta del selector de punto de venta. Nunca lleva a pantallas sin burbuja (`AYUDA_BURBUJA_RUTAS_OCULTAS`). Las guías que salen de AlfaCore (conectar Instagram o Facebook con Meta) se retoman al volver (`PasoAlVolver`). `AyudaIaService.DondeEsta` dice la pantalla y la sección donde está el usuario: usarla para cualquier pregunta a la IA desde la burbuja. Los botones de la barra de arriba (`MainPageHeader`, `ModuleListToolbar`) llevan `data-ayuda` con su `PageHeaderAction.Key`, así un paso los ilumina con `[data-ayuda='key']` sin tocar cada pantalla. `AsistenteBurbujaTests` falla si el artículo o el botón no existen.

### AyudaRecorridos

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/AyudaRecorridos.cs`
- Propósito: bienvenida del Asistente Alfa por rubro: para cada familia de la página de venta (comercio, gastronomía, distribuidora, servicios) hasta 5 tareas cortas en orden, cada una con su guía (escrita a mano en `AyudaGuias` o armada con un artículo del manual).
- Datos que usa: catálogo estático; el rubro lo resuelve `AsistenteAyudaService.RecorridoAsync` sin preguntarle al cliente lo que ya se sabe: primero la demo de la página de venta (`IVentaDemoService.GetDemoPorLoginAsync`), después el rubro asignado por ALFA NET (`IRubrosService.GetFamiliaDeBaseAsync`) y, si no hay, la actividad del CUIT en ARCA (`IRubrosService.ProponerFamiliaAsync`, solo lectura, con la caché y el límite del padrón central), que se confirma con un toque. Lo elegido y lo hecho se guardan en el navegador del usuario (no en la base).
- Observaciones: las tareas sin pantalla en el menú del usuario no se muestran; las que ya están hechas según los datos (artículos y clientes propios, sin contar el artículo "*" ni el consumidor final que trae una base nueva; facturas; punto de venta de mostrador o de salón) tampoco. Una tarea con `Requiere` (abrir la caja, vender, las mesas) no se puede empezar hasta hacer la previa (armar el punto de venta o el salón). En las guías, después de «Guardar» la burbuja mira si quedó una casilla en rojo o salió un aviso de error: si es así no sigue y lo dice. Al terminar una guía del recorrido la burbuja festeja y ofrece la siguiente. `AsistenteBurbujaTests` falla si una familia no tiene recorrido, si una tarea apunta a una guía o artículo que no existe o si una guía escrita a mano tiene más de 6 pasos.

### ConsultasIaPlanilla

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ConsultasIa/ConsultasIaPlanilla.cs`
- Propósito: planilla (xlsx, xls o csv) adjunta al Asistente IA o a la burbuja para que haga una tarea con todas sus filas ("dame de alta estos artículos").
- Datos que usa: el archivo, solo en memoria durante la pregunta (no se guarda). Busca la fila de títulos (la primera con dos celdas completas), descarta columnas vacías y toma hasta 5.000 filas. `DesdeTextoPegado` arma lo mismo con filas copiadas de Excel y pegadas en el chat.
- Observaciones: a la IA le llegan solo los títulos y 8 filas de muestra (`ParaLaIa`); ella dice qué columna es cada dato (`preparar_alta_articulos_planilla`) y `ConsultasIaTareasService.PrepararAltaDesdePlanillaAsync` arma la tarea con todas las filas, leyendo los artículos de la base una sola vez: los que ya existen (mismo código, código de barras o descripción) no se tocan y se listan aparte. Se graba recién con «Confirmar», con las mismas rutinas que la pantalla de Artículos y el permiso del usuario. `Numero` entiende "1.234,50", "1,234.50" y "1.500" (mil quinientos); las celdas numéricas con tres decimales justos llegan con un cero de más para no confundirse. Con el módulo, la burbuja del Asistente Alfa usa este mismo chat (`IConsultasIaService`), y la respuesta sacada del manual deja una marca `[[fuente:id]]` (`ConsultasIaFuenteAyuda`) que la pantalla oculta y con la que la burbuja ofrece «Guiame». Pruebas: `AsistenteIaPlanillaTests`, y `AsistenteIaPlanillaIntegracionTests` contra una base de pruebas (opt-in).

### ConsultasIaClientesTareas

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ConsultasIa/ConsultasIaClientesTareas.cs`
- Propósito: alta de clientes y de proveedores desde una planilla adjunta al Asistente IA o a la burbuja (`preparar_alta_clientes_planilla`, `preparar_alta_proveedores_planilla`) o dictados por chat, de a pocos (`preparar_alta_cuentas`, hasta 20): vista previa y grabado recién con «Confirmar».
- Datos que usa: la planilla (`ConsultasIaPlanilla`), los clientes o proveedores de la base (`VT_CLIENTES` / `VT_PROVEEDORES`, leídos una vez), los combos de la ficha (`ICuentasComercialesService.GetLookupDataAsync`) y, para completar direcciones, el padrón de ARCA (`IArcaPadronService`, hasta 50 consultas por planilla; si falla no insiste).
- Observaciones: se ofrece con el permiso "Hace tareas" y acceso a la pantalla de Clientes o de Proveedores, cada una por separado (`PermitidosAsync`; lo vuelve a controlar al preparar y al grabar). No inventa datos obligatorios: sin CUIT/DNI, con CUIT inválido o sin calle/localidad (y sin ARCA que la complete) el cliente queda afuera con su motivo. Los que ya existen (mismo documento o razón social, sin tildes ni mayúsculas) no se tocan. Un DNI sin condición de IVA queda como consumidor final; entiende RI, MT, CF y EX; los tipos de documento se reconocen sin puntos ("C.U.I.T."). Graba con `SaveAsync` de Clientes (código siguiente, mismas validaciones). Pruebas: `AsistenteIaClientesPlanillaTests`, `AsistenteIaPreciosYCuentasTests` y `AsistenteIaPlanillaIntegracionTests` (opt-in, base de pruebas).

### ConsultasIaAccesos

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ConsultasIa/ConsultasIaAccesos.cs`
- Propósito: qué puede consultar y hacer Alfi para el usuario que pregunta (decisión del 17/12/2026: "Alfi ve y hace todo; lo que cambia es lo que puede el usuario").
- Datos que usa: las rutas del menú web visibles del usuario (`IMenuService.GetSearchItemsAsync`, mismos permisos de `ALFACORE_TAREAS_WEB`).
- Observaciones: cada consulta de datos (`AreasPorHerramienta`) y cada vista `dir.` de la consulta libre (`AreasPorVista`) tiene un área; un área se habilita si el usuario ve alguna pantalla suya. Cada ruta cuenta para su prefijo más largo (ver solo `/ventas/cobranzas` no habilita Ventas). `PuedeRuta` es el permiso de las acciones. Una consulta nueva de `AlfaCore.Dir` sin área no se ofrece: `ConsultasIaTests` lo exige. Superadministrador: `Todas`.

### AlfiAvisos

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ConsultasIa/AlfiAvisos.cs`
- Propósito: que una pantalla le pida a Alfi avisar que falta un dato y, si se puede, cargarlo por chat. La burbuja muestra el aviso; al confirmar la tarea dispara `TareaHecha` y la pantalla vuelve a leer sus datos.
- Datos que usa: ninguno propio; es estado de la sesión (scoped). El dato lo graba la acción de Alfi que corresponda (ej. `CobranzaAccionesAlfi`), sin pasar por la IA: anda también sin el Asistente IA.
- Observaciones: lo usan el envío y la programación de plantillas en Conversaciones y la pantalla Plantillas (`ParaPlantilla`). Lo descartado con «Ahora no» no se repite en la sesión. Llamar a `Quitar()` al cerrar la pantalla. También lleva a la burbuja la guía y la charla del módulo completo (`PedirGuia`, `PedirManual`). Pruebas: `AlfiAvisosTests`.

### AlfiCapacidades

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ConsultasIa/AlfiCapacidades.cs`
- Propósito: lista única de las tareas que Alfi ofrece con un toque en la bienvenida del Asistente IA y en la burbuja (recordatorio, ticket, artículos, precios, cliente, presupuesto, oportunidad, plantilla).
- Datos que usa: catálogo estático, el permiso "Hace tareas" y el menú del usuario.
- Observaciones: el texto queda escrito en la caja para completar, no se envía solo. Sumar acá cada tarea nueva de Alfi. Pruebas: `AsistenteTipsTests`.

### ArticulosService.Deshacer

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ArticulosService.Deshacer.cs`
- Propósito: partial de `ArticulosService`. `EliminarSinUsoAsync` saca artículos recién dados de alta que no figuran en ninguna otra tabla (y los rubros que creó esa carga); `GetPreciosFotoAsync` guarda los precios antes de un cambio para poder restaurarlos.
- Datos que usa: `V_MA_ARTICULOS`, `S_TA_EQUIV`, `V_MA_PRECIOS`, `V_MA_PRECIOS_BORRADOR`, `V_TA_RUBROS`; revisa todas las tablas con `IdArticulo`.
- Observaciones: es solo para deshacer una tarea de Alfi, no una baja general. Ante la duda no borra y devuelve el código en `EnUso`. Pruebas: `AsistenteIaCargaMasivaTests` (opt-in, base de pruebas).

### AlfiAcciones

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ConsultasIa/AlfiAcciones.cs`
- Propósito: mecanismo único para que Alfi HAGA cosas (etapa 2). Una acción es un método marcado con `[AccionAlfi(nombre, título, ruta)]` en una clase de acciones del módulo, con parámetros simples y `[Description]`; devuelve `AccionPreparada` (resumen, datos de la vista previa y `Hacer`).
- Datos que usa: nada propio; cada acción llama a la rutina de la pantalla (ej. `TicketsAccionesAlfi` → `ITicketsService`).
- Observaciones: se ofrece con el permiso "Hace tareas" y si el usuario ve la pantalla de la acción. Preparar NO graba: queda una tarea `ACCION` pendiente con su vista previa; al «Confirmar» (`ConsultasIaService.ConfirmarTareaAsync`) se vuelve a controlar la pantalla con los permisos de ese momento, se rearma con los datos de ahora (si ya no corresponde, falla con el motivo) y recién ahí se ejecuta. Para sumar un módulo: clase con métodos `[AccionAlfi]`, agregarla a `AlfiAcciones.Modulos`. `SinConfirmar = true` hace la acción en el momento (solo personales y sin riesgo, como crear un recordatorio); queda igual en la charla como tarea hecha. Primer módulo: Tickets (estado/cerrar, asignar, prioridad, nota, recordar, crear). También recordatorios personales (`RecordatoriosAccionesAlfi`, ruta vacía: los puede usar cualquiera con "Hace tareas"). Pruebas: `AlfiAccionesTests`.

### PlantillasInicialesService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/PlantillasInicialesService.cs` (textos: `src/AlfaCore/Models/PlantillasInicialesCatalogo.cs`; con Alfi: `ConsultasIa/PlantillasAccionesAlfi.cs`)
- Propósito: juego básico de plantillas de WhatsApp (contacto, retomar, saldo, factura, pedido listo, novedades): crea las que faltan y las manda a aprobar a Meta. `GuardarYEnviarAsync` hace lo mismo con una sola.
- Datos que usa: `CONV_PLANTILLAS` y Meta, siempre por `IConversacionesService`; clave `CONV_PLANTILLAS_INICIALES_AUTO` (grupo CONVERSACIONES, script `2026-12-29-002`).
- Observaciones: se puede repetir (no duplica; reintenta los borradores sin enviar). Lo usan el botón «Crear plantillas básicas», Alfi (`crear_plantilla_whatsapp`, `crear_plantillas_basicas_whatsapp`, con confirmación; `ver_plantillas_whatsapp` solo lee) y el alta de un número por Embedded Signup (`PlantillasInicialesDisparador`, en segundo plano, solo si la cuenta no tiene plantillas propias y no es una reconexión). Los textos usan variables por nombre (`{{contact.name}}`, `{{libre:ejemplo}}`, `{empresa}`) y `PlantillasInicialesCatalogo.Compilar` las pasa al formato de Meta y valida. El nombre de la persona sale siempre de `PlantillaNombre.Valor` (`Models/PlantillaNombre.cs`): nunca el teléfono ni "Consumidor Final"; sin nombre, "qué tal" si es un saludo o vacío para pedirlo. Avisa si falta la forma de pago (`FaltaFormaPagoAsync`), que Alfi carga con `cargar_forma_de_pago` (`CobranzaAccionesAlfi` → `ReclamoSaldosService.GuardarFormaPagoAsync`). Pruebas: `PlantillasInicialesTests`.

### WhatsAppPerfilService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/WhatsAppPerfilService.cs` (reglas: `src/AlfaCore/Models/WhatsAppPerfilReglas.cs`; pantalla: `ConversacionesConfigPerfilWhatsApp.razor`)
- Propósito: lee y cambia en Meta el perfil de empresa de un número de WhatsApp (foto, categoría, frase corta, descripción, dirección, correo y links).
- Datos que usa: solo Meta (`/{phone}/whatsapp_business_profile`), con la credencial de `IWhatsAppRuntimeCredentialResolver`. No guarda copia en la base.
- Observaciones: manda solo los campos que cambiaron y después relee. Los números con coexistence (`is_on_biz_app`) quedan de solo lectura porque Meta no admite cambiarlos por la API. Pruebas: `WhatsAppPerfilTests`.

### MetaSubidaArchivos

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/MetaSubidaArchivos.cs`
- Propósito: única rutina para subir un archivo a Meta por la Resumable Upload API; devuelve el identificador (handle). La usan el encabezado de las plantillas y la foto del perfil.
- Datos que usa: Meta (`/app`, `/{app-id}/uploads`, `/upload:...`).
- Observaciones: el id de la app sale de la propia credencial; no hace falta configurarlo.

### WhatsAppNumeroParaChat

- Tipo: DTO
- Ubicación: `src/AlfaCore/Models/WhatsAppNumeroParaChat.cs` y `ConversacionWhatsAppNumeroDto` (`OfrecePlantillas`, `PuedeEnviar`)
- Propósito: `DadoDeBajaSql(alias)` es la condición SQL de "chat de un WhatsApp dado de baja" (historial); `Elegir` decide desde qué WhatsApp se abre un chat cuando nadie lo eligió.
- Datos que usa: `CONV_WHATSAPP_NUMEROS` (`Activo`, `PhoneNumberId`, `WebInstanceName`) y `CONV_CONVERSACIONES.IdNumeroWhatsApp`
- Observaciones: para listar números usar `OfrecePlantillas` (plantillas) o `PuedeEnviar` (escribir), nunca `Activo` más `PhoneNumberId` a mano: las conexiones viejas por QR guardan `WEBPENDING-...`. Pruebas: `WhatsAppNumeroDadoDeBajaTests`.

### RecordatoriosService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/RecordatoriosService.cs` (job: `RecordatoriosHostedService.cs`; con Alfi: `ConsultasIa/RecordatoriosAccionesAlfi.cs`)
- Propósito: recordatorios personales con día y hora ("recordame mañana a las 9 mandarle un mensaje a Carlos"). Crear, listar los pendientes, los que ya sonaron, Listo, posponer y cancelar, siempre solo los del usuario actual.
- Datos que usa: `ALFACORE_RECORDATORIOS` (script `2026-12-17-090__alfi_recordatorios.sql`); claves `ALFI_RECORDATORIOS_SONIDO` y `ALFI_RECORDATORIOS_REVISAR_SEG` (grupo AYUDA).
- Observaciones: el job revisa cada minuto (todas las bases habilitadas en SaaS), marca AVISADO y manda notificación al celular o la PC con `INotificacionesPushService` si el usuario las activó. Aunque no las tenga, la burbuja de Alfi revisa cada `REVISAR_SEG`, se sacude, suena y muestra el aviso con Listo / En 10 min / En 1 hora; queda a la vista hasta que toque Listo. Alfi los crea en el momento (sin confirmar), los cancela con confirmación y los lee con `ver_mis_recordatorios` (solo lectura). Si se pidieron en una charla de Alfi (`IdConversacionIa`, script `2026-12-17-091`), el aviso ("Te recuerdo: ...", una vez por cada vez que suena, `AvisoEnCharla`) y lo que marca el usuario (Listo, posponer) quedan como mensajes de esa charla. Recuerda: nunca le escribe a nadie.

### ConsultasIaService (respuesta en vivo y tiempos)

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ConsultasIa/ConsultasIaService.EnVivo.cs` y `ConsultasIaEtapas.cs`
- Propósito: `PreguntarAsync(..., alEscribir)` pide la respuesta en vivo (stream) y pasa el texto a medida que llega, para que la burbuja y la pantalla completa lo muestren escribiéndose; `ArmarDesdeFlujoAsync` junta los pedazos con la misma forma que la respuesta normal (texto, herramientas, consumo). `ConsultasIaEtapas` mide cada paso de una respuesta: va al log y, si tarda más de 15 s, a AUX_ERR como aviso (acción `RespuestaLenta`) con el detalle.
- Datos que usa: la API de OpenAI (chat completions con `stream`); nada propio en la base.
- Observaciones: el texto se muestra solo si la IA no pide herramientas en esa vuelta. Pruebas: `AlfiAccionesTests.LaRespuestaEnVivoSeArmaIgualQueLaNormal`.

### ConsultasIaCrmTareas

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ConsultasIa/ConsultasIaCrmTareas.cs`
- Propósito: cargar oportunidades del CRM desde el Asistente IA o la burbuja: escritas en el chat o leídas de un PDF, una foto o un texto adjunto (`preparar_alta_oportunidades`, hasta 50) o desde una planilla (`preparar_alta_oportunidades_planilla`, todas las filas). Vista previa y grabado recién con «Confirmar».
- Datos que usa: `ICrmService` (etapas con `GetLookupsAsync`, grabado con `SaveOpportunityAsync`, el mismo de la pantalla del CRM), los clientes de la base (`VT_CLIENTES`) y los nombres de las oportunidades ya cargadas (`CRM_OPORTUNIDADES`, sin las dadas de baja).
- Observaciones: se ofrece con el permiso "Hace tareas" y acceso a la pantalla del CRM (lo vuelve a controlar al preparar y al grabar). Solo el nombre es obligatorio (si falta, usa el cliente). Si el cliente ya está cargado (mismo nombre, sin tildes ni mayúsculas) queda asociado; si no, su nombre, el contacto, el email y el teléfono van a la descripción. Sin etapa o con una que no existe queda en la primera etapa abierta; nunca en una "perdida". Las que tienen el mismo nombre que una existente o repetidas no se cargan. Los PDF y las fotos los lee la IA (`ConsultasIaPlanilla` con `Archivo`, `ConsultasIaService.ContenidoUsuario`). Pruebas: `AsistenteIaCrmTests`.

### ConsultasIaTareasService (precios puntuales)

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ConsultasIa/ConsultasIaTareasService.Valores.cs`
- Propósito: cambiar el precio de venta y/o el costo de artículos que ya existen con el valor nuevo de cada uno, por chat (`preparar_precios_articulos`, hasta 100) o con una lista de precios adjunta (`preparar_precios_planilla`). Vista previa con lo que cambia y grabado con «Confirmar».
- Datos que usa: `V_MA_ARTICULOS` (código, código de barras, descripción, costo y el precio de la clase de venta, leídos una vez) y la búsqueda de Artículos para lo dicho con palabras. Graba con la acción por lote `ArticuloLoteAcciones.Valores` de `ArticulosService.AplicarLoteAsync` (borrador de precios, política de precios, cascada de fórmulas y auditoría como el resto del lote).
- Observaciones: busca cada artículo por código, código de barras o descripción exacta; si la descripción la comparten varios no elige. Lo que no encuentra, lo repetido y lo que ya tiene ese valor se lista aparte. Avisa precios que se duplican o caen a la mitad (posible columna equivocada), bajas y precio menor que el costo. Sin permiso de costos solo cambia precios; en modo Retail solo el costo. Lógica sin base en `ArmarValores` (testeable).

### AyudaEntrevistas

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/AyudaEntrevistas.cs`
- Propósito: preguntas que hace el Asistente Alfa antes de una guía, para llevar a cada uno por su camino (por ejemplo, conectar WhatsApp: si ya usa WhatsApp Business, si el chip está activo, si tiene el celular a mano y una cuenta de Facebook).
- Datos que usa: catálogo estático escrito a mano; los artículos que ofrece abrir son de `AyudaManuales`.
- Observaciones: se abre con «Guiame» cuando la guía (`AyudaGuia.Entrevista`) la tiene; la IA no decide el camino. `AsistenteBurbujaTests` falla si una respuesta lleva a una pregunta que no existe, si queda una pregunta inalcanzable o si no hay forma de llegar a la guía.

### AsistenteAyudaService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/AsistenteAyudaService.cs`
- Propósito: configuración de la burbuja del Asistente Alfa, "Primeros pasos" de la empresa (hay artículos, hay comprobantes de venta, hay logo) y lo que la burbuja recuerda de cada usuario (`UsuarioAsync` / `GuardarUsuarioAsync`: bienvenida vista, burbuja escondida, rubro, tareas hechas, "¿Sabías que…?" vistos y días de uso). Si es la primera vez de la persona en AlfaCore no se deduce: la burbuja se lo pregunta una vez y lo guarda ("experiencia"). `UsuarioAsync` también dice si entró por una demo.
- Datos que usa: `TA_CONFIGURACION` grupo AYUDA (`AYUDA_BURBUJA_HABILITADA`, `AYUDA_BURBUJA_RUTAS_OCULTAS`, `AYUDA_SOPORTE_WHATSAPP`; script `2026-12-16-090__ayuda_asistente_burbuja_config.sql`; `AYUDA_TIPS_HABILITADOS`, `AYUDA_TIPS_CADA_DIAS`; script `2026-12-16-091__ayuda_asistente_usuario.sql`), `V_MA_ARTICULOS`, `V_MV_CPTE`, el logo vía `IConfiguracionGeneralService.GetLogoInfoAsync` y la tabla `ALFACORE_AYUDA_USUARIO` (una fila por usuario y dato; la única que escribe).
- Observaciones: si algo falla registra en `AUX_ERR` y la burbuja sigue con los valores por defecto. Lo que la versión anterior guardaba en el navegador se sube a la base la primera vez.

### AyudaTips

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/AyudaTips.cs`
- Propósito: los "¿Sabías que…?" de la burbuja por pantalla (texto corto, explicación y guía opcional), cuáles le sirven al usuario (con o sin Asistente IA / tareas) y cuál mostrar ahora (`Elegir`: uno no visto, respetando los días de espera; si ya los vio todos, repite el más viejo a los 7 días).
- Datos que usa: ninguno propio; las guías de `AyudaGuias` y el menú del usuario (para ofrecer «Empezar»).
- Observaciones: sólo cosas que el sistema hace hoy y figuran en los manuales; si cambia una pantalla, revisar el texto. `AsistenteTipsTests` verifica que cada ruta y cada guía existan.

### AsistenteBurbuja

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Shared/AsistenteBurbuja.razor` (+ `wwwroot/js/asistente-burbuja.js`, `wwwroot/css/asistente-burbuja.css`)
- Propósito: burbuja de ayuda flotante en todas las pantallas (montada en `MainLayout`): primeros pasos, respuesta corta con `IAyudaIaService.PreguntarBreveAsync`, "Guiame", "Ver los pasos" (texto del artículo citado), "Ver en el manual" (abre `AyudaContextualDialog` en ese artículo) y "Hablar con soporte" (WhatsApp con un resumen). En la burbuja (`breve`) la IA primero elige artículos en un índice de todos los manuales (busca por sentido, no por palabras iguales) y los suma antes que los de `Recuperar`; si el mensaje no pide ayuda (saludo, gracias) contesta una charla corta sin fuentes, que no cuenta como "no encontré".
- Datos que usa: los servicios de arriba e `IAyudaHistorialService` (las preguntas quedan en el historial de la ayuda).
- Observaciones: la posición, si está escondida, si ya vio el saludo y los pasos hechos se guardan en el navegador (localStorage, por base y usuario).

### AlfaTeclas (F2 graba, Enter = Tab y F4 consulta en todo el sistema)

- Tipo: Page
- Ubicación: `src/AlfaCore/wwwroot/js/alfa-teclas.js` (cargado en `src/AlfaCore/Components/App.razor`; marca de botones en `src/AlfaCore/Components/Shared/AlfaDesign/AlfaConfirmDialog.razor`)
- Propósito: teclas comunes de todo AlfaCore, como en Alfa Gestión. F2 acciona el botón de grabar de la ventana abierta de más arriba o, si no hay ventana, el de la pantalla. Elige el botón marcado con `data-f2`; si no hay, el único que dice Guardar…/Grabar…/Aceptar/Confirmar, el de la sección donde está el cursor o el principal. Antes de accionar confirma lo recién tipeado en el campo activo. Enter avanza al campo siguiente como Tab (misma ventana o misma zona de la pantalla, sin paneles laterales), salvo en textos de varias líneas, buscadores, campos con lista abierta y campos donde la pantalla ya maneja teclas (detecta `@onkeydown`/`@onkeyup`/`@onkeypress` de Blazor en el campo o sus contenedores); en un `<form>`, el último campo envía como siempre. Atributos: `data-enter="propio"` (apaga), `"tab"` (fuerza), `"saltar"` (Enter pasa de largo el campo).
- Datos que usa: ninguno; solo la página.
- Observaciones: con una ventana abierta sin botón de grabar, no hace nada (nunca graba la pantalla de atrás). `data-f2="false"` deja un botón afuera: `AlfaConfirmDialog` lo pone en las confirmaciones de tono peligro (borrar, anular), así F2 nunca borra. No actúa si la pantalla ya cortó F2 (`carga-directa.js`, `carga-compras.js`, punto de venta). Regla en AGENTS.md, "Teclas comunes de todo AlfaCore". `window.alfaTeclas.botonDeGrabar()` devuelve el botón que accionaría (sirve para probar).

### ConsultaRapidaService (F4 en todo el sistema)

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ConsultaRapidaService.cs`, `src/AlfaCore/Components/Shared/ConsultaRapidaHost.razor` (en el layout), `src/AlfaCore/wwwroot/js/alfa-teclas.js` (tecla F4)
- Propósito: una única ventana de consulta configurable (`VentanaConsulta`) por sesión para F4. `ElegirAsync(tipo, texto)` la abre y devuelve la fila elegida (o null). La usan `AlfaLookup` y `LookupAutocomplete` con `ConsultaF4` (eligen el resultado con ese código), los campos simples con `data-f4` (se escribe el código) y las pantallas de Clientes, Proveedores y Artículos (`RegistrarPantalla`: F4 en el listado abre lo elegido; dentro de un formulario en edición no, para no perder lo cargado).
- Datos que usa: `IVentanaConsultaService` (a través de `VentanaConsulta`).
- Observaciones: scoped (una por circuito). Si no hay ventana montada o el servicio no está registrado (pruebas), F4 no hace nada. Tests en `ConsultaRapidaServiceTests`.

### FiltroPeriodo

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Shared/FiltroPeriodo.razor`
- Propósito: columna "Período" estándar del Smart Search (Figma → Filter Popover): rangos rápidos verticales con el activo marcado, Desde/Hasta y contenido adicional opcional.
- Datos que usa: `GestionRangosFecha` (rangos y detección del rango activo); no consulta datos.
- Observaciones: única implementación para reportes contables, Asientos, Ver comprobantes, Carga de comprobantes y reportes comerciales. `RangoElegido` aplica al tocar un rango (listados livianos); sin él, la pantalla espera Generar/Aplicar.

### BusquedaDiferida

- Tipo: Service
- Ubicación: `src/AlfaCore/Components/Shared/BusquedaDiferida.cs`
- Propósito: buscar mientras se escribe; ejecuta la búsqueda cuando el usuario deja de tipear (350 ms) y, si hay una consulta en curso, espera a que termine.
- Datos que usa: ninguno; recibe la acción de búsqueda y la condición de ocupado.
- Observaciones: la usan `FiltrosSmartSearch` (`BuscarAlEscribir`, en Plan de cuentas y Asientos) y Ver comprobantes.

### ComprobanteVerService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ComprobanteVerService.cs`
- Propósito: abrir el detalle de un comprobante en un único diálogo por sesión (`ComprobanteVerHost` en `MainLayout`) en lugar de un diálogo por fila.
- Datos que usa: solo el pedido en memoria (TC, número, complemento); el detalle lo carga `ComprobanteViewer`.
- Observaciones: `ComprobanteVerAccion` es el botón "Ver" compacto de las tablas; si la pantalla no tiene host, abre un diálogo propio.

### SessionService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/SessionService.cs`
- Propósito: administra sesiones de conexión SQL activas y persiste la selección en `App_Data/sessions.json`.
- Datos que usa: `App_Data/sessions.json`
- Observaciones: define qué conexión usa cada servicio de datos; si no hay sesión persistida, inicializa desde `ConnectionStrings:AlfaGestion`.

## Compras

### ComprasDashboardService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ComprasDashboardService.cs` y parciales `ComprasDashboardService.*.cs`
- Propósito: concentra el dashboard de compras y las consultas de resumen, comprobantes, proveedores, rubros, familias, artículos y actividad.
- Datos que usa: `vw_compras_cabecera_dashboard`, `vw_compras_detalle_dashboard`, `vw_familias_jerarquia`
- Observaciones: aplica filtros globales por fecha, proveedor, artículo, rubro, familia, usuario, sucursal, depósito, estado y tipo de comprobante; resuelve KPIs y detalles directamente con SQL.

### DashboardModels

- Tipo: DTO
- Ubicación: `src/AlfaCore/Models/DashboardModels.cs`
- Propósito: define los DTO del módulo de compras para KPIs, filtros, comprobantes, proveedores, rubros, familias, artículos y actividad.
- Datos que usa: modela resultados de `vw_compras_cabecera_dashboard`, `vw_compras_detalle_dashboard`, `vw_familias_jerarquia`
- Observaciones: `DashboardFilters` es la base de filtros del módulo y también se reutiliza en Informes IA.

### FilterStateService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/FilterStateService.cs`
- Propósito: conserva durante la sesión web el último conjunto de filtros usado en el módulo compras.
- Datos que usa: DTO `DashboardFilters`
- Observaciones: inicializa por defecto con el mes actual para evitar cargas históricas completas.

### Home

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/Home.razor`
- Propósito: muestra el resumen ejecutivo de compras con KPIs, evolución y accesos directos.
- Datos que usa: `IComprasDashboardService`
- Observaciones: es la entrada principal del módulo `/compras`.

### Comprobantes

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/Comprobantes.razor`
- Propósito: presenta la grilla filtrable de comprobantes de compras y abre su detalle.
- Datos que usa: `IComprasDashboardService`
- Observaciones: depende de `FilterStateService` para persistir el estado de filtros.

### Proveedores

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/Proveedores.razor`
- Propósito: muestra ranking, concentración, variación y ficha resumida por proveedor.
- Datos que usa: `IComprasDashboardService`
- Observaciones: trabaja sobre métricas consolidadas del dashboard de compras.

### Rubros

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/Rubros.razor`
- Propósito: expone análisis de gasto por rubro, concentración y variaciones.
- Datos que usa: `IComprasDashboardService`
- Observaciones: usa DTO específicos del archivo `DashboardModels.cs`.

### Familias

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/Familias.razor`
- Propósito: muestra la estructura y el comportamiento de gasto por familias y subfamilias.
- Datos que usa: `IComprasDashboardService`
- Observaciones: depende de la jerarquía disponible en `vw_familias_jerarquia`.

### Articulos

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/Articulos.razor`
- Propósito: analiza artículos por impacto económico, variación de precio y últimas compras.
- Datos que usa: `IComprasDashboardService`
- Observaciones: permite bajar al detalle por artículo dentro del mismo módulo.

### Actividad

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/Actividad.razor`
- Propósito: muestra actividad operativa de carga por usuario y volumen de trabajo.
- Datos que usa: `IComprasDashboardService`
- Observaciones: usa los mismos filtros globales del dashboard de compras.

### vw_compras_cabecera_dashboard

- Tipo: View
- Ubicación: objeto SQL consumido desde `src/AlfaCore/Services/ComprasDashboardService.cs`, `ComprasDashboardService.Dashboard.cs`, `ComprasDashboardService.Comprobantes.cs`, `ComprasDashboardService.Entities.cs` e `InformesIaService.Queries.cs`
- Propósito: fuente principal de cabecera y totales de comprobantes de compras para dashboards, filtros e informes IA.
- Datos que usa: no verificable desde este repositorio
- Observaciones: es la vista más usada del módulo de compras; el código la trata como fuente autorizada de lectura.

### vw_compras_detalle_dashboard

- Tipo: View
- Ubicación: objeto SQL consumido desde `src/AlfaCore/Services/ComprasDashboardService.cs`, `ComprasDashboardService.Dashboard.cs`, `ComprasDashboardService.Comprobantes.cs`, `ComprasDashboardService.Entities.cs` e `InformesIaService.Queries.cs`
- Propósito: fuente principal del detalle por artículo, rubro, familia y renglón de comprobante para compras.
- Datos que usa: no verificable desde este repositorio
- Observaciones: se utiliza para filtros de artículo y para los análisis por rubro, familia, actividad e informes IA.

### vw_familias_jerarquia

- Tipo: View
- Ubicación: objeto SQL consumido desde `src/AlfaCore/Services/ComprasDashboardService.Entities.cs`, `GestionDashboardService.cs`, `InformesIaService.Queries.cs`
- Propósito: aporta la jerarquía de familias para consolidaciones y descripciones.
- Datos que usa: no verificable desde este repositorio
- Observaciones: su uso visible es de lectura y enriquecimiento jerárquico.

## Informes internos

### NovedadesService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/NovedadesService.cs`
- Propósito: administra novedades internas, boletines de patch, programación de anuncios, publicación, archivado y registro de lectura por usuario.
- Datos que usa: `ALFACORE_NOVEDADES`, `ALFACORE_NOVEDADES_LECTURAS`
- Observaciones: usa Dapper y registra errores técnicos mediante `IAppEventService`; los anuncios publicados se consultan por fecha de programación, vigencia y lectura pendiente.

### NovedadesModels

- Tipo: DTO
- Ubicación: `src/AlfaCore/Models/NovedadesModels.cs`
- Propósito: define los DTO de listado, detalle, métricas, filtros, estados, tipos, prioridades y solicitudes de guardado del módulo Novedades.
- Datos que usa: modela datos de `ALFACORE_NOVEDADES` y `ALFACORE_NOVEDADES_LECTURAS`.
- Observaciones: diferencia comunicados manuales de boletines de patch asistidos, con soporte para popup, lectura obligatoria y repetición hasta lectura.

### Novedades

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/Novedades.razor`
- Propósito: pantalla interna para crear, editar, previsualizar, programar, publicar, duplicar y archivar novedades y boletines de AlfaCore.
- Datos que usa: `INovedadesService`
- Observaciones: reutiliza el editor rico de bloques para contenido con llamados, listas, imágenes, portadas y estructura de boletín.

### NovedadesLectura

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/NovedadesLectura.razor`
- Propósito: página `/novedades` para todos los usuarios, con dos secciones: "Novedades de AlfaCore" (notas de versión) y "Comunicados" (los que publica la empresa). Cada una es una tarjeta que se abre y se cierra; abrirla la marca como leída.
- Datos que usa: `INovedadesSistemaService` (catálogo `NovedadesSistemaCatalogo` + `App_Data/novedades-sistema/*.html`, lectura en `ALFACORE_AVISOS_LEIDOS` con clave `sis:`), `INovedadesService.GetPublicadasAsync` / `MarkReadAsync` para los comunicados.
- Observaciones: reemplaza al popup global (2026-10-13). Lo sin leer llega a la campana (`CentroAvisosService`), que abre esta página en la novedad (`?sis=` o `?id=`). Estilos en `wwwroot/css/novedades-lectura.css`, incluidos los bloques "Antes / Después" y "Tarjetas con ícono" del editor de Comunicados (`Novedades.razor`).

## Informes IA de compras

### InformesIaService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/InformesIaService.cs`, `InformesIaService.Helpers.cs` y `InformesIaService.Queries.cs`
- Propósito: genera informes de compras a partir de consultas en lenguaje natural, resuelve intenciones, arma SQL seguro, ejecuta y guarda resultados.
- Datos que usa: `vw_compras_cabecera_dashboard`, `vw_compras_detalle_dashboard`, `vw_estadisticas_ingresos_diarias`, `vw_familias_jerarquia`
- Observaciones: trabaja en modo solo lectura; combina heurísticas propias con integración HTTP; persiste historial y resultados en `App_Data`.

### InformesIaModels

- Tipo: DTO
- Ubicación: `src/AlfaCore/Models/InformesIaModels.cs`
- Propósito: define solicitudes, preferencias, columnas, filas, gráficos, historial y resultados del módulo Informes IA.
- Datos que usa: modela resultados generados desde vistas autorizadas del dashboard de compras
- Observaciones: `InformeIaResultDto` conserva también el SQL generado y las fuentes autorizadas usadas.

### InformesIaSqlValidator

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/InformesIaSqlValidator.cs`
- Propósito: valida que el SQL generado por Informes IA sea solo de lectura y use exclusivamente vistas autorizadas.
- Datos que usa: `vw_compras_cabecera_dashboard`, `vw_compras_detalle_dashboard`, `vw_estadisticas_ingresos_diarias`, `vw_familias_jerarquia`
- Observaciones: rechaza `sp_`, `EXEC`, comentarios, múltiples sentencias y cualquier origen fuera de la lista blanca.

### InformesIaHistoryStore

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/InformesIaHistoryStore.cs`
- Propósito: guarda y recupera el historial de consultas IA por usuario.
- Datos que usa: `App_Data/informesia-history.json`
- Observaciones: mantiene hasta 20 elementos por usuario.

### InformesIaResultStore

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/InformesIaResultStore.cs`
- Propósito: persiste y recupera resultados ejecutados de Informes IA.
- Datos que usa: `App_Data/informesia-results/*.json`
- Observaciones: cada ejecución queda asociada a un `ExecutionId`.

### InformesIA

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/InformesIA.razor`
- Propósito: interfaz para pedir informes en lenguaje natural y comparar resultados.
- Datos que usa: `IInformesIaService`, `IComprasDashboardService`
- Observaciones: reutiliza los filtros del módulo compras mediante `FilterStateService`.

### InformesIAResultado

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/InformesIAResultado.razor`
- Propósito: muestra el resultado ejecutado de un informe IA, incluyendo tabla, resumen, gráfico y SQL generado.
- Datos que usa: `IInformesIaService`
- Observaciones: recibe el resultado por `ExecutionId`.

### vw_estadisticas_ingresos_diarias

- Tipo: View
- Ubicación: objeto SQL autorizado en `src/AlfaCore/Services/InformesIaSqlValidator.cs` y `InformesIaService.Helpers.cs`
- Propósito: fuente de series diarias para ciertos informes IA.
- Datos que usa: no verificable desde este repositorio
- Observaciones: no aparece consumida por el dashboard tradicional, pero sí está habilitada para Informes IA.

## Consultas guardadas

### ConsultasService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ConsultasService.cs`
- Propósito: lista, organiza, ejecuta, crea, actualiza y elimina consultas guardadas del sistema.
- Datos que usa: `V_TA_SCRIPT`, `V_TA_SCRIPT_CFG`, `INFORMATION_SCHEMA.TABLES`, `INFORMATION_SCHEMA.COLUMNS`
- Observaciones: valida que el SQL sea de solo lectura antes de ejecutarlo; permite exportación a Excel desde endpoint en `Program.cs`.

### ConsultasModels

- Tipo: DTO
- Ubicación: `src/AlfaCore/Models/ConsultasModels.cs`
- Propósito: define nodos del árbol, consultas guardadas, parámetros, columnas y resultados del módulo Consultas.
- Datos que usa: modela registros de `V_TA_SCRIPT` y `V_TA_SCRIPT_CFG`
- Observaciones: `NodoArbolDto` refleja la jerarquía armada por prefijos de `CLAVE`.

### ConsultasSqlValidator

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ConsultasSqlValidator.cs`
- Propósito: valida que las consultas guardadas ejecutables sean de solo lectura.
- Datos que usa: SQL libre definido en `V_TA_SCRIPT`
- Observaciones: permite `SELECT` y `WITH`; bloquea operaciones destructivas o administrativas.

### ConsultasExcelExporter

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ConsultasExcelExporter.cs`
- Propósito: exporta resultados de consultas a Excel, incluyendo variantes agrupadas.
- Datos que usa: `ConsultaGuardadaDto`, `ConsultaResultadoDto`
- Observaciones: se usa desde el endpoint `/consultas/{id}/descargar-excel`.

### Consultas

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/Consultas.razor`
- Propósito: lista y ejecuta consultas guardadas del sistema.
- Datos que usa: `IConsultasService`, `ISessionService`
- Observaciones: es la pantalla principal del módulo `/consultas`.

### ConsultaDetalle

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/ConsultaDetalle.razor`
- Propósito: ejecuta una consulta guardada, muestra el resultado y permite exportarlo.
- Datos que usa: `IConsultasService`
- Observaciones: usa JavaScript para descarga/exportación.

### ConsultaEditor

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/ConsultaEditor.razor`
- Propósito: alta y edición de consultas guardadas, incluyendo SQL, agrupaciones y parámetros.
- Datos que usa: `IConsultasService`
- Observaciones: expone utilidades para explorar tablas y columnas visibles vía `INFORMATION_SCHEMA`.

## Artículos: fórmula de producción y cascada de costos

### ArticulosService.Formula

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ArticulosService.Formula.cs`
- Propósito: partial de `ArticulosService`. Solapa "Fórmula" del editor de artículos (port de la solapa Insumos de `Ma_art.frm`): lee y graba insumos y tareas de producción. `ResolverInsumosAsync` es la **única** rutina de valuación de insumos (COSTO o PRECIOn según `ClasePr`, conversión de unidades por `S_TA_EQUIV`); la usan el editor y la cascada.
- Datos que usa: `V_MA_INSUMOS`, `V_MA_INSUMOSTAREAS`, `V_TA_TAREAS`, `S_TA_EQUIV`, `V_MA_ARTICULOS` (`ActualizaCosto`, `InsumosPorPorcentaje`, `CostoInsumos`, `Procedencia`), `v_ta_unidad`.
- Observaciones: graba dentro de la transacción del artículo; rechaza ciclos (`ArticuloFormulaCalculo.BuscarCiclo`). Insumos en otra moneda: avisa, no convierte.

### ArticulosService.Cascada

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ArticulosService.Cascada.cs`
- Propósito: partial de `ArticulosService`. `PropagarCostosAsync(cn, tx, origenes, usuario)` recalcula, en orden y una sola vez, los productos con "Calcular costo automáticamente" que usan como insumo a los artículos que cambiaron, hasta el final de la cadena; aplica margen del maestro y de cada lista. Con `PreciosArticulosPorBorrador=SI` graba el costo y manda los precios a `V_MA_PRECIOS_BORRADOR` (formato de Alfa Gestión).
- Datos que usa: `V_MA_INSUMOS`, `V_MA_ARTICULOS`, `V_MA_PRECIOS`, `V_MA_PRECIOS_BORRADOR`, `V_MA_PRECIOSCAB`, `TA_CONFIGURACION`.
- Observaciones: corre en la transacción del llamador (editor `GuardarConCascadaAsync`/`PrevisualizarCascadaAsync`, `AplicarLoteAsync`, `CostosService` aplicar/deshacer, `PoliticasPreciosService.AplicarAsync`, `PreciosBorradorService`). Todo nuevo cambio de costo debe llamarla en vez de recalcular por su cuenta. También tiene `RetenerPreciosArticulosAsync` / `RetenerPreciosListaAsync`: con `PreciosArticulosPorBorrador=SI` corren la operación en un savepoint, graban solo el costo y mandan los precios nuevos al borrador; **todo nuevo cambio de precio de venta debe pasar por ellas**.

### ArticuloFormulaCalculo

- Tipo: DTO
- Ubicación: `src/AlfaCore/Models/ArticulosFormulaModels.cs`
- Propósito: clase de cálculo puro (con los DTO de la fórmula). Cálculos testeables: valor por unidad, costo de tareas, total, validaciones, ciclos y orden de la cascada (`OrdenCascada`).
- Datos que usa: ninguno (sin base).
- Observaciones: tests en `tests/AlfaCore.Tests/ArticulosFormulaTests.cs`.

### ArticuloFormulaEditor

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Shared/ArticuloFormulaEditor.razor`
- Propósito: componente compartido (no es página con ruta). Grilla editable de insumos y tareas de la solapa Fórmula (buscador F5 compartido, "Copiar de…").
- Datos que usa: `IArticulosService`
- Observaciones: no graba sola; edita `ArticuloSaveRequest.Formula` y el artículo la graba al guardar.

### PreciosBorradorService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/PreciosBorradorService.cs`
- Propósito: borrador de precios (D010508 del legacy, FrmBorradorPrecios): lista, aplica y descarta filas de `V_MA_PRECIOS_BORRADOR` (B = maestro, V = lista, G = grupo de listas). Un precio en 0 o vacío en el borrador no se aplica (`PrecioBorradorCalculo.ValorAplicado`).
- Datos que usa: `V_MA_PRECIOS_BORRADOR`, `V_MA_ARTICULOS`, `V_MA_PRECIOS`, `V_MA_PRECIOSCAB`, `TA_CONFIGURACION`.
- Observaciones: tabla compartida con Alfa Gestión; al aplicar precios del maestro llama a la cascada de fórmulas. Permiso D010508 (script `2026-11-28-002__articulos_borrador_precios_menu_web.sql`).

### ArticulosBorradorPrecios

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/ArticulosBorradorPrecios.razor`
- Propósito: pantalla `/articulos/borrador-precios` para revisar (actual → nuevo, variación), aplicar y descartar cambios de precios pendientes.
- Datos que usa: `IPreciosBorradorService`
- Observaciones: shell AlfaDesign, módulo `articulos`.

## Costos

### CostosService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/CostosService.cs`
- Propósito: administra perfiles de importación, detecta columnas de archivos, importa listas de costos, matchea artículos, confirma decisiones, aplica costos y permite revertir la última aplicación.
- Datos que usa: `V_Ta_InterODBC`, `VT_PROVEEDORES`, `IA_Costos_Importacion_CAB`, `IA_Costos_Importacion_DET`, `IA_Costos_Actualizacion_Hist`, `V_MA_ARTICULOS`
- Observaciones: escribe auditoría funcional con `IAppEventService`; además guarda archivos fuente en `App_Data/CostosImports`. Al aplicar costos llama a `ArticulosService.PropagarCostosAsync` (cascada de fórmulas).

### CostosListaLegacy (ListaSentencia, ListaArchivo, CostoListaProveedor)

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/CostosListaLegacy.cs`
- Propósito: rutinas puras del importador de listas (port de Interface_Art): lee la sentencia `Select [F1] as ART_CODIGOPROV ... from [Hoja$]` que guarda `V_Ta_InterODBC`, lee el archivo (.xlsx/.xls/.csv/.txt) como matriz conservando las posiciones de columna, extrae filas (código, barra, descripción, precio con el descuento de la lista) y calcula el costo retail desde el precio de lista (CorrigeCosto: impuestos, descuentos 1-9, recargos, seguro).
- Datos que usa: ninguno (no toca la base).
- Observaciones: tests en `tests/AlfaCore.Tests/CostosListaLegacyTests.cs`. Equivalencias y decisiones: `docs/gestion/INTERFACE_ART_EQUIVALENCIAS.md`.

### CostosListaAplicador

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/CostosListaAplicador.cs`
- Propósito: aplica una lista al maestro como Interface_Art: precio del proveedor en COSTO o PRECIO1..8 (`ClasePrecioListaProv`), costo/seguro retail (`RETAIL`), margen de las listas de venta (`RespetarMKUP`, `ClasePrecioVenta`), factor de unidad de compra (`S_TA_EQUIV`, `UD_CPRA`), número de transmisión (`MV_Transmisiones`), foto previa (`V_MV_PreciosSnapshot`) y novedad (`V_MV_PreciosProvHis`); restaura desde la foto para anular exacto.
- Datos que usa: `V_MA_ARTICULOS`, `V_MA_PRECIOS`, `S_TA_EQUIV`, `MV_Transmisiones`, `V_MV_PreciosSnapshot`, `V_MV_PreciosProvHis`, `TA_CONFIGURACION`
- Observaciones: siempre dentro de la transacción del llamador; actualiza artículo por artículo (la base bloquea UPDATE masivos de precios). Solo se usa con perfiles que tienen sentencia. Sin altas ni listas de compra todavía.

### CostosModels

- Tipo: DTO
- Ubicación: `src/AlfaCore/Models/CostosModels.cs`
- Propósito: define perfiles, lotes, filas importadas, candidatos de match, historial y resultados de aplicación/reversión del módulo costos.
- Datos que usa: modela información de `V_Ta_InterODBC`, `IA_Costos_Importacion_CAB`, `IA_Costos_Importacion_DET`, `IA_Costos_Actualizacion_Hist`, `V_MA_ARTICULOS`
- Observaciones: concentra el contrato de datos de todo el flujo de importación.

### Costos

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/Costos.razor`
- Propósito: muestra el tablero principal de actualización de costos y el estado de las corridas recientes.
- Datos que usa: `ICostosService`
- Observaciones: se apoya en perfiles de `V_Ta_InterODBC`.

### CostosPerfiles

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/CostosPerfiles.razor`
- Propósito: administra perfiles que definen cómo interpretar listas de proveedores.
- Datos que usa: `ICostosService`
- Observaciones: opera sobre `V_Ta_InterODBC`.

### CostosNueva

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/CostosNueva.razor`
- Propósito: inicia una nueva importación de costos desde archivo estructurado.
- Datos que usa: `ICostosService`
- Observaciones: admite `.xlsx`, `.xls`, `.csv` y `.txt` según el texto visible en la UI.

### CostosLoteDetalle

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/CostosLoteDetalle.razor`
- Propósito: revisa un lote importado fila por fila, confirma o descarta matches y aplica actualizaciones.
- Datos que usa: `ICostosService`
- Observaciones: trabaja sobre el detalle persistido del lote.

### CostosHistorial

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/CostosHistorial.razor`
- Propósito: consulta el historial de actualizaciones ya aplicadas.
- Datos que usa: `ICostosService`
- Observaciones: la propia UI declara que los registros provienen de `IA_Costos_Actualizacion_Hist`.

## Gestión comercial

### GestionDashboardService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/GestionDashboardService.cs`
- Propósito: resuelve dashboards y listados de ventas, stock, caja y bancos, contabilidad, posición de IVA y balance de saldos.
- Datos que usa: `V_MV_Cpte`, `Libro_VentasConFP`, `V_MV_CpteInsumos`, `VT_DETALLEIVAPROFORMA`, `VT_DETALLEIVAPROFORMA_COMPLETO`, `V_MA_ARTICULOS`, `V_MV_STOCK`, `VT_CONSOLIDADO_CAJA`, `V_EstadoBancario`, `MV_ASIENTOS`, `VE_CPTES_IMPAGOS`, `CO_CPTES_IMPAGOS`, `LibroIvaVentas_Contadores`, `LibroIvaCompras_Contadores`, `TA_CONFIGURACION`, `vw_familias_jerarquia`
- Observaciones: centraliza varios submódulos de gestión; registra errores con `IAppEventService` y usa `TA_CONFIGURACION` para no hardcodear la estructura del plan de cuentas. El parcial `src/AlfaCore/Services/GestionDashboardService.AnalisisVentas.cs` agrega comparación por vendedor histórico/unidad de negocio, evolución y comprobantes paginados con Dapper sobre el libro oficial; ver `docs/modulos/dashboard-ventas-analisis.md`.

### GestionDashboardModels

- Tipo: DTO
- Ubicación: `src/AlfaCore/Models/GestionDashboardModels.cs`
- Propósito: define DTO para ventas, stock, caja y bancos, contabilidad, IVA y balance de saldos.
- Datos que usa: modela resultados provenientes de los objetos SQL de `GestionDashboardService`
- Observaciones: incluye DTO específicos para aperturas por cliente, rubro, familia, artículo, comprobante y alícuota.

### GestionFilterModels

- Tipo: DTO
- Ubicación: `src/AlfaCore/Models/GestionFilterModels.cs`
- Propósito: define filtros y opciones de filtros para ventas, stock, caja y bancos y contabilidad.
- Datos que usa: se llena desde `GestionDashboardService`
- Observaciones: separa explícitamente los filtros del módulo gestión de los filtros de compras.

### GestionFilterStateService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/GestionFilterStateService.cs`
- Propósito: conserva en memoria el último estado de filtros usado por ventas, stock, caja y bancos y contabilidad.
- Datos que usa: `VentasDashboardFilters`, `StockDashboardFilters`, `CajaBancosDashboardFilters`, `ContabilidadDashboardFilters`
- Observaciones: mantiene estados separados por submódulo.

### Ventas

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/Ventas.razor`
- Propósito: dashboard comercial de facturación, cartera pendiente y concentración.
- Datos que usa: `IGestionDashboardService`
- Observaciones: usa `GestionFilterStateService` para persistencia de filtros.

### VentasClientes

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/VentasClientes.razor`
- Propósito: ranking y detalle comercial por cliente.
- Datos que usa: `IGestionDashboardService`
- Observaciones: deriva del mismo conjunto de filtros del dashboard de ventas.

### VentasRubros

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/VentasRubros.razor`
- Propósito: análisis comercial por rubro.
- Datos que usa: `IGestionDashboardService`
- Observaciones: prioriza concentración y categorías líderes.

### VentasFamilias

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/VentasFamilias.razor`
- Propósito: análisis comercial por familia.
- Datos que usa: `IGestionDashboardService`
- Observaciones: cruza ventas con la jerarquía de familias.

### VentasArticulos

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/VentasArticulos.razor`
- Propósito: ranking de artículos más vendidos por importe y cantidad.
- Datos que usa: `IGestionDashboardService`
- Observaciones: expone lectura rápida de actividad reciente.

### VentasComprobantes

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/VentasComprobantes.razor`
- Propósito: resumen por tipo de comprobante y apertura de importes del período.
- Datos que usa: `IGestionDashboardService`
- Observaciones: puede abrir ítems de comprobante por `TC` e `IdComprobante`.

### PuntoVentaNpValidacion y PuntoVentaNpSql

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/PuntoVentaNpValidacion.cs` y `src/AlfaCore/Services/PuntoVentaNpSql.cs`
- Propósito: reglas puras de la nota de pedido compartidas por el servidor y el formulario del POS: contacto obligatorio (nombre y teléfono con dígitos mínimos), seña que no supera el total, reparto de señas contra el total a facturar sin aplicarlas dos veces, rechazo de negocio con mensaje al usuario (`AppValidationException`) y fragmento SQL del precio unitario de un renglón (`TOTAL / CANTIDAD`, nunca `COSTO`).
- Datos que usa: `TA_CONFIGURACION` (`NP_TELEFONO_MIN_DIGITOS`, por defecto 6), `V_MV_CPTEINSUMOS`.
- Observaciones: la usan `PuntoVentaService` (alta y edición de NP), `PuntoVentaAnticiposService`, `CotizacionDocumentService` y `VentasPuntoVenta.razor`. Tests en `PuntoVentaNpValidacionTests`.

### HoraEntregaFranjas y AlfaTimeSlotSelect

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/HoraEntregaFranjas.cs` y `src/AlfaCore/Components/Shared/AlfaDesign/AlfaTimeSlotSelect.razor`
- Propósito: franjas de hora seleccionables (rango del día en pasos de minutos) y el selector genérico que las muestra; reutilizable en Salón o reservas. En la nota de pedido limita la hora de entrega al horario del negocio.
- Datos que usa: `TA_CONFIGURACION` (`NP_HORA_ENTREGA_DESDE` 06:00, `NP_HORA_ENTREGA_HASTA` 20:00, `NP_HORA_ENTREGA_PASO_MIN` 30 por defecto).
- Observaciones: al editar una NP se respeta una hora ya guardada fuera del horario (se muestra marcada). El servidor valida el horario solo en NP nuevas. Tests en `HoraEntregaFranjasTests`.

### PuntoVentaAnticipoTicketHtml

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/PuntoVentaAnticipoTicketHtml.cs`
- Propósito: arma el HTML del recibo de anticipo de una NP (ticket de 80 mm o A4) con datos grabados (total y entrega de la NP, medios de pago del CBCT), igual al imprimir y al reimprimir.
- Datos que usa: ninguno directo; recibe los datos y la configuración del punto de venta (`POS_PUNTOVENTA.RECIBO_ANTICIPO_*`).
- Observaciones: la pantalla de Mostrador imprime este recibo a continuación del comprobante de la NP. Tests en `PuntoVentaAnticipoTicketHtmlTests`.

### NotaPedidoAnticipo

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/NotaPedidoAnticipo.cs`
- Propósito: lee los anticipos vigentes de una NP y arma el bloque que sale en el mismo pedido (total, cada anticipo con su medio de pago, saldo, retiro o datos de entrega). Lo usan la plantilla del diseñador, el ticket comercial y el portal.
- Datos que usa: `V_MV_CPTE` (NP y cobranzas CB/CBCT/CBFP), `MV_ASIENTOS` (líneas al debe) y `MA_CUENTAS`.
- Observaciones: sin anticipos no agrega nada. Tests en `NotaPedidoAnticipoTests`.

### ComprobanteWhatsAppDialog

- Tipo: Service
- Ubicación: `src/AlfaCore/Components/Shared/ComprobanteWhatsAppDialog.razor` (servicio: `src/AlfaCore/Services/CargaComprobantesService.WhatsApp.cs`)
- Propósito: diálogo genérico para enviar un comprobante en PDF por WhatsApp con una plantilla aprobada (usa `CargaComprobantesService.PrepararWhatsAppComprobanteAsync` / `EnviarWhatsAppComprobanteAsync`). Lo usa el recibo de la NP en Mostrador.
- Datos que usa: `V_MV_CPTE` (teléfono de la NP, preferido al del cliente), claves `VENTAS-WA-COMPROBANTE-*` de `TA_CONFIGURACION`, plantillas de Conversaciones.
- Observaciones: requiere una plantilla aprobada por Meta con PDF en el encabezado. El recibo de anticipo (CBCT) todavía no tiene PDF propio y no se envía.

### PuntoVentaTopCatalogo y PosCatalogoSelector

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/PuntoVentaTopCatalogo.cs`, `src/AlfaCore/Services/PuntoVentaConfigService.cs` y `src/AlfaCore/Components/Shared/PosCatalogoSelector.razor`
- Propósito: elegir los artículos destacados del catálogo del POS. Muestra todos los artículos vendibles agrupados Familia → Rubro (o Rubro → Familia), cada grupo ordenado por más vendidos; el clic los suma al final de la lista Top y el orden se acomoda arrastrando o con flechas. «Detectar Top N» usa los últimos 12 meses con el criterio `PV_TOP_CRITERIO` (FRECUENCIA por defecto: en cuántos comprobantes se vendió; también CANTIDAD o IMPORTE; las notas de crédito no suman a la frecuencia y restan en cantidad e importe).
- Datos que usa: `V_MA_ARTICULOS`, `V_TA_FAMILIAS`, `V_TA_Rubros`, `VT_DETALLEIVAPROFORMA` (o `V_MV_CPTEINSUMOS`/`V_MV_CPTE` si la vista no existe), `TA_CONFIGURACION` (`GOUR_TOPVTAS`, `PV_TOP_CRITERIO`).
- Observaciones: la lista sigue guardándose en `GOUR_TOPVTAS` (global, la usa también Alfa Gestión). El reordenamiento por arrastre usa `AlfaSortable` (`wwwroot/js/alfa-sortable.js`), sin viajes al servidor mientras se arrastra. Tests en `PuntoVentaTopCatalogoTests`.

### PosBotonera y PosBotoneraService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/PosBotonera.cs` (reglas puras), `src/AlfaCore/Services/PosBotoneraService.cs`, `src/AlfaCore/Components/Pages/VentasPuntoVenta.Botonera.cs`, `src/AlfaCore/Components/Shared/PosBotonOpcionesDialog.razor`, `src/AlfaCore/Components/Shared/PosBotoneraCopiarDialog.razor`, `src/AlfaCore/wwwroot/js/pos-botonera.js`, `src/AlfaCore/Services/PosVista.cs` (`PosVistaConfig`, `PosColores`), `src/AlfaCore/Components/Shared/PosVistaDialog.razor`, `src/AlfaCore/Services/PosGrupos.cs`, `src/AlfaCore/Components/Pages/VentasPuntoVenta.Grupos.cs`, `src/AlfaCore/Components/Shared/PosGruposDialog.razor`
- Propósito: distribución gráfica de los botones de rubros y artículos (incluido el Top) por punto de venta, editada sobre la misma pantalla de venta: mover o intercambiar, cambiar, quitar, deshacer, guardar o cancelar, y copiar entre puntos de venta. Además, opciones de vista por puesto (presentación por color completo o franja, fotos, buscar en todo, Top propio con capacidad y sugerencia por frecuencia, pantalla inicial, columnas fijas) y colores propios de rubro o artículo. Lo que sigue en un grupo conserva su lugar; lo nuevo ocupa los lugares liberados o va al final.
- Datos que usa: `POS_PUNTOVENTA_BOTON` (script `2026-12-04-094`), `POS_PUNTOVENTA_VISTA` y `POS_PUNTOVENTA_COLOR` (script `2026-12-04-095`), `POS_PUNTOVENTA_GRUPO` y `_GRUPO_RUBRO` (script `2026-12-04-097`), permiso explícito `D6054-WEB-BOTONERA`. No modifica artículos, rubros, `POS_PUNTOVENTA_RUBRO` ni `GOUR_TOPVTAS`.
- Observaciones: la posición es el número de lugar en la grilla; las columnas dependen del ancho de pantalla y del tamaño de botón de cada PC. La edición es solo de escritorio/táctil ancho; en la vista móvil se respeta el orden sin huecos. Grupos de más de 500 artículos y la vista «Todos» no se distribuyen. El color se resuelve con `PosColores.DeArticulo` (excepción del artículo, del rubro, maestro). Sin filas de vista el POS se ve como siempre. La navegación por grupos y rubros (`PosGrupos`) es opcional por puesto: grupos propios (se pueden armar desde familias, cada rubro a la de más artículos), «Otros» para los sueltos y «Todos» ordenado por rubro y artículo. Tests en `PosBotoneraTests`.

### PuntoVentaPedidoAgrupado y PosPedidoExistente

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/PuntoVentaPedidoAgrupado.cs` y `src/AlfaCore/Components/Shared/PosPedidoExistente.razor`
- Propósito: al agregar artículos a una mesa abierta del Salón, el Mostrador muestra lo ya pedido en gris y solo lectura («Ya en la mesa») y el carrito conserva únicamente lo nuevo, que es lo único que genera comanda a cocina/barra. `AgruparRondas` une las rondas repetidas (mismo artículo, precio e IVA) y también lo usa el cobro de la mesa.
- Datos que usa: `POS_PEDIDO_DET` (a través de `PuntoVentaPedidoDto.Items`).
- Observaciones: el componente es genérico y sirve también para Delivery. `PuntoVentaSalonService.AgregarItemsAsync` solo recibe el carrito. Tests en `PuntoVentaPedidoAgrupadoTests`.

### NotaPedidoCierreService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/NotaPedidoCierreService.cs`
- Propósito: cierra las notas de pedido pendientes que superaron los días configurados (`NP_DIAS_CIERRE`, 45 por defecto, 0 = desactivado), contados desde la fecha de entrega (o de emisión si no tiene). Marca `FINALIZADA = 1`, igual que la facturación. Las NP con seña cobrada no se cierran solas. Se usa desde el botón «Cerrar vencidas» de la consulta de pedidos del Mostrador, con vista previa y confirmación.
- Datos que usa: `V_MV_CPTE`, `TA_CONFIGURACION` (`NP_DIAS_CIERRE`), auditoría (`IAppEventService`).
- Observaciones: no anula ni borra nada y no toca los renglones. Tests en `NotaPedidoCierreServiceTests`.

### StockComprobanteService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/StockComprobanteService.cs` (reglas puras en `StockComprobanteReglas.cs`, numeración en `StockNumeracion.cs`)
- Propósito: registra el stock de un comprobante de ventas ya grabado, como `ClsCmnCptes.ActualizaStock` del legacy: una fila en `V_MV_STOCK` por línea de `V_MV_CPTEINSUMOS` con el signo de `V_TA_CPTE.ES` (E = +1, S = -1; los remitos solo con `DESCARGASTOCKREMITOS` = SI), y un único PE con los insumos de las fórmulas (`V_MA_INSUMOS`, un solo nivel) enlazado a la venta por `TC_Origen`/`IdComprobante_Origen`. No descarga insumos si el artículo tiene `PROCEDENCIA` = PRODUCCION ni si `DESCARGAINSUMOSPRODUCCION` = SI, y omite artículos con `NO_CONTROLA_STOCK`. Es idempotente.
- Datos que usa: `V_MV_CPTE`, `V_MV_CPTEINSUMOS`, `V_MA_ARTICULOS`, `V_MA_INSUMOS`, `V_MV_STOCK`, `V_TA_CPTE`, `V_MV_CTROL_CPTE`, `TA_CONFIGURACION` (`POS_MUEVE_STOCK` SI por defecto, `DEPOSITODEFAULT`, `MOTIVOSTOCKDEFAULT`, `DESCARGASTOCKREMITOS`, `DESCARGAINSUMOSPRODUCCION`).
- Observaciones: el POS lo llama desde `PuntoVentaService.RegistrarStockVentaAsync` después de cobrar; si falla no frena la venta y queda en AUX_ERR. `StockNumeracion` es la numeración compartida con Movimientos de stock. La Carga de ventas y la de compras llaman a `RegistrarInsumosCargaAsync`, que genera el PE de insumos a partir de las filas de stock ya grabadas (mismo signo que cada fila) solo si `STOCK_INSUMOS_CARGA_VENTAS` / `STOCK_INSUMOS_CARGA_COMPRAS` están en SI (nacen en NO, script `2026-12-02-093`); la Carga de compras además graba el motivo por defecto (`MOTIVOSTOCKDEFAULT`). Pendiente: anulación de la venta que revierta el stock, insumos por porcentaje y conversión de unidades del insumo. Tests en `StockComprobanteReglasTests` y `StockComprobanteServiceSqlTests` (esta última corre solo con `ALFACORE_TEST_SQL` y siempre revierte).

### PuntoVentaNotaCredito

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/PuntoVentaNotaCredito.cs`, `src/AlfaCore/Services/PuntoVentaService.NotaCredito.cs` y el modal «Comprobante origen» de `src/AlfaCore/Components/Pages/VentasPuntoVenta.razor`
- Propósito: reglas de las notas de crédito del POS (NC y NCFP). No se emiten sin el comprobante origen (FC, ND, TK, TKFC o RM para la NC; FP o RM para la NCFP): se valida en pantalla y otra vez en `CreateSaleAsync` (debe existir y no estar anulado), se graba en `V_MV_CPTE.TCORIGEN`/`COMPROBANTEORIGEN` y se pasa como `TC_Origen`/`IdComprobante_Origen` a las filas de stock. `BuscarComprobantesOrigenAsync` lista los más recientes del cliente. Se piden desde el menú del POS (no hay botón rápido), con permisos `D6054-COMPROBANTE-NC` y `-NCFP` que no se otorgan solos.
- Datos que usa: `V_MV_CPTE`, `MA_CUENTAS`, `ALFACORE_MENU_WEB`/`ALFACORE_TAREAS_WEB` (script `2026-12-02-092`).
- Observaciones: pendiente la aplicación contable de la NC contra el comprobante origen (`MV_APLICACION`). Tests en `PuntoVentaNotaCreditoTests`.

### PuntoVentaAutorizacion

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/PuntoVentaAutorizacion.cs`
- Propósito: claves de autorización del POS separadas por motivo: `TPV_ClaveCancelar` (cancelar, vaciar el carrito, cerrar la facturación o quitar un pago), `TPV_ClaveCantidadNegativa` y `TPV_ClaveNotaCredito`. Vacía = no pide. Se cargan en Configuración general de ventas.
- Datos que usa: `TA_CONFIGURACION` (script `2026-12-02-091`: la clave de cantidad negativa nace con el valor de `TPV_ClaveCancelar` para no cambiar lo que ya pedía).
- Observaciones: la comparación distingue mayúsculas, como el legacy. Tests en `PuntoVentaAutorizacionTests`.

### PuntoVentaSalonService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/PuntoVentaSalonService.cs` (página `Components/Pages/VentasSalon.razor`, ruta `/ventas/punto-venta/salon`)
- Propósito: modo Salón del POS. Plano de mesas por sector, abrir mesa (mozo, cubiertos), cargar ítems por rondas, enviar a cocina o barra, precuenta, reabrir, cambiar, unir y liberar mesas, y guardar posiciones del plano.
- Datos que usa: `POS_PUNTOVENTA`, `POS_SECTOR`, `POS_MESA`, `POS_PEDIDO` (MODALIDAD `SALON`, `IDMESA`, `MOZO`, `CUBIERTOS`, `PIN`), `POS_PEDIDO_DET` (`ESTADO`, `DESTINO`, `ORIGEN`), `V_TA_VENDEDORES`, `V_MA_ARTICULOS.TalleDefault`, `TA_CONFIGURACION` (`GOUR_ArtCubiertos`, `GOUR_RequiereMozo`).
- Observaciones: el cobro no está acá; se hace en Mostrador (`?idPedido=X&accionPedido=cerrar`) con `PuntoVentaService.CreateSaleAsync`, igual que Delivery, y `accionPedido=agregar` suma una ronda con `AgregarItemsAsync`. El destino de cocina sale de `TalleDefault` como en el salón VB6 (C = cocina, B = barra, R = barra 2). No usa `V_MV_COMANDA` ni el comprobante PE del legacy: una base trabaja el salón con VB6 o con AlfaCore. Los tickets (precuenta y comanda) los arma `PuntoVentaSalonTickets`. También muestra los llamados de la carta QR (`POS_MESA_LLAMADO`) y los atiende (`AtenderLlamadoAsync`). Guía del módulo: `docs/modulos/pos-salon.md`.

### PuntoVentaCocinaService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/PuntoVentaCocinaService.cs` (página `Components/Pages/VentasCocina.razor`, ruta `/ventas/punto-venta/cocina`)
- Propósito: pantalla de cocina y barra (KDS). Comandas pendientes por destino, avance de cada plato (nuevo → en marcha → listo → entregado), platos agotados y cola de impresión para comanderas.
- Datos que usa: `POS_COMANDA`, `POS_PEDIDO_DET` (`IDCOMANDA`, `ESTADO`), `POS_PEDIDO`, `POS_MESA`, `POS_SECTOR`, `POS_ARTICULO_AGOTADO`, `V_TA_VENDEDORES`, `V_MA_ARTICULOS`.
- Observaciones: cada envío a preparar crea una `POS_COMANDA` por destino (`PuntoVentaSalonService.EnviarPendientesCoreAsync`). La comandera es la misma página con "Comandera" tildado en la PC de la cocina: `ReclamarParaImprimirAsync` reserva con `UPDLOCK, READPAST` las comandas sin imprimir de la última hora, así dos estaciones no imprimen la misma. Imprime en la impresora predeterminada; sin diálogo con Chrome `--kiosk-printing`. Las preferencias del dispositivo (pantalla, comandera, destino) quedan en el navegador.

### PuntoVentaCartaService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/PuntoVentaCartaService.cs` (página pública `Components/Pages/CartaMesa.razor`, ruta `/{idweb}/mesa/{token}`; hoja de QR `Components/Pages/VentasSalonQr.razor`, ruta `/ventas/punto-venta/salon/qr`)
- Propósito: carta QR por mesa. El comensal ve la carta, abre la mesa o se suma con el código (PIN), pide, llama al mozo y pide la cuenta, sin login ni descarga.
- Datos que usa: `POS_PUNTOVENTA` (`QR_MODO`, `QR_AUTOACEPTA`, `QR_MENSAJE`), `POS_CARTA_FAMILIA`, `POS_ARTICULO_AGOTADO`, `POS_MESA_LLAMADO`, `POS_PEDIDO`, `V_MA_ARTICULOS`, `V_TA_FAMILIAS`; `ALFA_CENTRAL.ALFA_PUBLIC_LINK` tipo `MESA` (vía `ICentralPublicLinkService`).
- Observaciones: el token del QR es la única credencial (resuelve base y mesa en ALFA_CENTRAL); para escribir hace falta además el PIN de la mesa abierta. Todo se revalida en el servidor: mesa abierta, artículo en la carta, no agotado, precio del POS (`GetArticuloPorCodigoAsync`, nunca el del navegador), máximo 60 líneas por minuto y 8 intentos de PIN cada 5 minutos. La carta toma las familias configuradas por prefijo (incluye subfamilias) y se cachea 60 s; los agotados se aplican siempre en el momento. Si la central tiene el CHECK viejo de `ALFA_PUBLIC_LINK.Tipo`, `CentralPublicLinkService` lo amplía una vez (`PublicLinkTipos.CheckConstraintScript`).

### ConversacionAsistenteService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ConversacionAsistenteService.cs`
- Propósito: llamadas a OpenAI del asistente de Conversaciones: respuesta del bot con tool-calling (`ResponderAsync`), resumen en texto plano (`ResumirAsync`) y transcripción de audios a texto en español (`TranscribirAudioAsync`).
- Datos que usa: variables de entorno `OPENAI_API_KEY`, `OPENAI_MODEL` y `OPENAI_TRANSCRIBE_MODEL` (por defecto `gpt-4o-mini-transcribe`); consumo vía `IIaUsoRecorder` (funciones `BOT`, `RESUMEN`, `TRANSCRIPCION`).
- Observaciones: reutilizar para cualquier transcripción o resumen con IA en vez de llamar a OpenAI directo. `ResponderAsync` acepta imágenes (data URI) cuando `CONV_ASISTENTE_LEE_IMAGENES` = 1; lo que ve vuelve en `ImagenDescripcion`. El bot transcribe notas de voz solo si `CONV_ASISTENTE_TRANSCRIBE_AUDIOS` = 1 (Configuración → Asistente IA → Herramientas → Escuchar audios); la transcripción queda como nota interna.

### MetaCanalesSocialesService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/MetaCanalesSocialesService.cs` (con `MetaCanalesSocialesClient`, `MetaCanalesSocialesStore`, `MetaCanalesSocialesWebhook` y `MetaCanalesSocialesHostedService`)
- Propósito: conexión guiada de Instagram y de Facebook Messenger, cada uno por separado, con la app central de ALFA NET: el cliente toca "Conectar", entra con su cuenta en Meta y confirma. Reparte los avisos del webhook central a la base dueña de cada cuenta y renueva el acceso de Instagram antes de que venza (60 días).
- Datos que usa: `ALFA_CENTRAL.dbo.CONV_CANALES_SOCIALES` (qué cuenta es de qué base; la crea `CentralCanalesSocialesSchema`), `TA_CONFIGURACION` de la base (`CONV_INSTAGRAM_ACCESS_TOKEN`, `CONV_INSTAGRAM_ACCOUNT_ID`, `CONV_FACEBOOK_ACCESS_TOKEN`, `CONV_FACEBOOK_PAGE_ID`, `CONV_FACEBOOK_PAGE_USERNAME`), sección `MetaCanalesSociales` del appsettings del servidor.
- Observaciones: el envío y la recepción siguen en `ConversacionesService` con las mismas claves; solo cambia cómo se cargan. Una cuenta solo puede estar activa en una base. Los tokens nunca van al navegador (la conexión en curso vive en memoria 20 minutos). Ver `docs/modulos/conversaciones_instagram_meta.md`.

### MercadoLibreConexionService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/MercadoLibreConexionService.cs` (con `MercadoLibreCentralClient`, `MercadoLibreCentralWebhook` + `MercadoLibreCentralHostedService` y `ConversacionesService.MercadoLibreMensajes.cs`)
- Propósito: conexión guiada de Mercado Libre con la app central de ALFA NET (cada cliente autoriza su cuenta vendedora), reparto de avisos a la base dueña, renovación del acceso (6 horas) y mensajes de postventa.
- Datos que usa: `ALFA_CENTRAL.dbo.CONV_CANALES_SOCIALES` (canal `MERCADOLIBRE`), `TA_CONFIGURACION` (`CONV_MELI_*`; el Client Secret central no se graba), sección `MercadoLibreCentral` del appsettings del servidor, `CONV_CONVERSACIONES`/`CONV_MENSAJES`.
- Observaciones: reutiliza el flujo, la tabla central y la tarjeta de conexión de `MetaCanalesSocialesService`. `SendMercadoLibreApiAsync` renueva y reintenta ante 401: usarlo para toda llamada nueva a la API de Mercado Libre. Ver `docs/modulos/conversaciones_mercadolibre.md`.

### ConversacionBotPedidosService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ConversacionBotPedidosService.cs`
- Propósito: pedidos desde el chat del asistente: arma un borrador con artículos del catálogo web (`PrepararAsync`, tool `preparar_pedido`) y lo graba como Nota de Pedido solo cuando el cliente confirma (`ConfirmarAsync`) o lo descarta (`CancelarAsync`).
- Datos que usa: `CONV_BOT_PEDIDOS` (script `2026-10-27-005__conversaciones_bot_pedidos.sql`), `ICarritoComprasService.GetPublicCartAsync(0, …)` (carrito general del cliente, el mismo del Portal Cliente, con sus precios) y `ConfirmarPedidoPublicoAsync` (mismas validaciones que el carrito). Desde 2026-12-02 no depende de un catálogo web publicado; los artículos con precio 0 no se ofrecen.
- Observaciones: solo Cliente identificado y no ambiguo; la IA nunca confirma: `ConversacionesService` confirma/cancela con la respuesta literal del cliente (`EsConfirmacion`/`EsCancelacion`) contra el borrador vigente (12 h). Se activa con `CONV_ASISTENTE_HERRAMIENTA_TOMAR_PEDIDOS`. Desde 2026-11-17 guarda la dirección de entrega (`CONV_BOT_PEDIDOS.DireccionEntrega`: la que pidió en el chat o la de su cuenta), la muestra en el resumen y la copia a las observaciones de la Nota de Pedido.

### ConversacionBotClientesService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ConversacionBotClientesService.cs`
- Propósito: alta de clientes desde el chat del asistente (tool `registrar_cliente`) y reconocimiento por teléfono. `PrepararAsync` busca si ya es cliente (mismo DNI, mismo teléfono, o mismo nombre y misma calle y altura); si es uno solo vincula la conversación, si hay dudas no crea nada y deja una nota, y si no existe guarda un borrador para que confirme. `ConfirmarAsync` lo da de alta con `ICuentasComercialesService.SaveAsync`. `BuscarPorTelefonoAsync` devuelve el único cliente con el teléfono del chat.
- Datos que usa: `CONV_BOT_CLIENTES` (script `2026-11-17-053__conversaciones_bot_alta_clientes.sql`), `VT_CLIENTES` (teléfonos `TELEFONO`, `FAX` y `TELEFONO_FIS`; entiende el 15 y los separadores), `CONV_CONVERSACIONES.ClienteCodigo`, `TA_CONDIVA`/`TA_TIPODOCUMENTO`, `TA_CONFIGURACION` (`CONV_ASISTENTE_HERRAMIENTA_ALTA_CLIENTES`, `CONV_ASISTENTE_IDENTIFICA_POR_TELEFONO`, `CONV_ASISTENTE_ALTA_CLIENTE_MODELO`).
- Observaciones: la IA nunca da de alta sola: el "sí" literal contra el borrador vigente (12 h) lo decide `ConversacionesService`. Los valores comerciales del alta (IVA, provincia, país, lista, condición, vendedor, clase) salen del cliente modelo de `CONV_ASISTENTE_ALTA_CLIENTE_MODELO` o, sin él, de los más usados por los clientes activos; el IVA por defecto es Consumidor Final y sin DNI el documento queda en 0. Las coincidencias puras están en métodos `internal static` (`Evaluar`, `TelefonoCoincide`, `NombreCoincide`, `DireccionCoincide`) con tests en `ConversacionBotClientesTests`.

### ConversacionBotComprobantesService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ConversacionBotComprobantesService.cs`
- Propósito: herramienta `enviar_comprobante` del asistente. Elige un comprobante de la cuenta del cliente identificado (el último a su cargo, o el que pidió por número) y genera su PDF; `ConversacionesService` lo manda por el chat como adjunto del bot.
- Datos que usa: `IPortalClienteService.GetEstadoCuentaAsync` (estado de cuenta del Portal Cliente) e `IFacturaDocumentService.GeneratePdfParaClienteAsync` (valida que el comprobante sea del cliente).
- Observaciones: se ofrece con `CONV_ASISTENTE_HERRAMIENTA_SALDO_CLIENTE` y pide confirmar identidad como los demás datos de cuenta. La elección (`Elegir`) es `internal static` con tests en `ConversacionBotComprobantesTests`. Por el chat web no se mandan PDF (sólo imágenes y audios): la IA ofrece el enlace a la cuenta corriente.

### PortalClienteEnlaceTexto

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/PortalClienteEnlaceService.cs`
- Propósito: `OcultarClaves` tapa la clave (`token=`) de los enlaces personales al Portal Cliente para mostrarlos en Conversaciones (mensajes y resumen de la bandeja) sin que quien atiende pueda entrar a la cuenta del cliente.
- Datos que usa: ninguno (texto).
- Observaciones: el mensaje guardado no cambia; el enlace es de un solo uso y vence a los 60 minutos.

### ConversacionesAdjuntosAlmacen

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ConversacionesAdjuntosAlmacen.cs`
- Propósito: graba los archivos de Conversaciones por contenido (SHA-256) en `App_Data/uploads/conversaciones/<base>/_contenido/ab/<hash>.<ext>`: el mismo archivo enviado o recibido N veces ocupa disco una sola vez.
- Datos que usa: solo disco; cada adjunto sigue con su fila en `CONV_ADJUNTOS` (`RutaLocal` apunta al archivo compartido).
- Observaciones: usarlo para todo archivo nuevo de Conversaciones (entrantes, recuperados, envío manual, encabezado de plantilla). Como varias filas pueden apuntar al mismo archivo, ningún flujo de un mensaje debe borrarlo. Escribe en temporal y renombra, así que dos envíos en paralelo del mismo archivo no se pisan. En SQL, el contenido también queda una vez por hash (`SQL_COMPARTIDO`): leerlo siempre con `AttachmentContentSqlAsync` de `ConversacionesService`, nunca `a.ArchivoContenido` directo.

### ConversacionesAdjuntosCompactacionHostedService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ConversacionesAdjuntosCompactacionHostedService.cs` (lógica en `ConversacionesService.AdjuntosCompactacion.cs`, `CompactarAdjuntosAsync`)
- Propósito: compacta los adjuntos grabados antes del almacén por contenido: hash faltante, una sola copia de `ArchivoContenido` por hash, archivos de disco movidos a `_contenido` y revisión de huérfanos.
- Datos que usa: `CONV_ADJUNTOS`, `CONV_MENSAJES`, `TA_CONFIGURACION` (`CONVERSACIONES-ADJUNTOS-*`), disco de `App_Data/uploads/conversaciones/<base>`.
- Observaciones: un lote por base por pasada (cada minuto mientras haya trabajo, cada hora después). Nunca borra un archivo sin haber actualizado antes la fila; los huérfanos se borran solo con `CONVERSACIONES-ADJUNTOS-BORRAR-HUERFANOS = SI`.

### ConversacionLlamadas

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ConversacionLlamadas.cs` (lectura/grabación del interruptor en `ConversacionesConfigService.GetLlamarActivoAsync` / `SaveLlamarActivoAsync`)
- Propósito: botón **Llamar** de Conversaciones: arma el enlace `wa.me` del cliente y el texto de la nota interna que registra la llamada (hecha o recibida, resultado, minutos, nota).
- Datos que usa: `TA_CONFIGURACION` (`CONV_WHATSAPP_LLAMAR_ACTIVO`, grupo `CONVERSACIONES`; vacío = prendido, `0` = apagado), `CONV_MENSAJES` (vía `AddInternalNoteAsync`).
- Observaciones: con coexistence Meta no deja llamar por la API, así que la llamada se hace en la app WhatsApp Business y AlfaCore solo la anota. El enlace tiene que ser un `<a target="_blank">` (abrirlo desde el servidor lo bloquea el navegador). Ver `Docs/manual_conversaciones.md`, sección Llamadas.

## Gestión operativa y financiera

### TicketsAtencionCalculo

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/TicketsAtencionCalculo.cs`
- Propósito: orden «Atender primero» de Tickets: a quién le toca (nosotros, cliente o seguimiento), tipo de cliente (niveles por clasificación de `TA_CLASIFICACIONES` y abono activo, `TipoCliente`), prioridad efectiva, plazo en horas hábiles (frenado mientras se espera al cliente), puntaje, motivos visibles y bandejas.
- Datos que usa: `TicketAtencionDatos` (lo arma `TicketsService.Atencion.cs` con `TICK_TICKETS`, `TICK_ESTADOS_HIST`, `TICK_PLAZOS`, `CONV_MENSAJES`, `TICK_INFORMES`), `TicketsAtencionConfigDto` (`TA_CONFIGURACION` grupo `TICKETS`).
- Observaciones: funciones puras con pruebas en `TicketsAtencionCalculoTests`; la configuración se edita en `/tickets/configuracion`.

### HorarioLaboral

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/HorarioLaboral.cs`
- Propósito: única implementación de «¿es horario laboral?» y de horas hábiles entre fechas / vencimiento a N horas hábiles.
- Datos que usa: horario de Conversaciones → Automatizaciones (`ConversacionAutomatizacionesConfigDto`: días y franja).
- Observaciones: lo usan el bot de Conversaciones (fuera de horario) y los plazos de Tickets; soporta franja nocturna.

### ClienteAtencionSql

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ClienteAtencionSql.cs`
- Propósito: fragmento SQL compartido del estado del abono al mantenimiento (Abonado / Suspendido / sin abono).
- Datos que usa: `MA_CUENTAS_AUTOCPTES`.
- Observaciones: lo usan Conversaciones, el informe mensual de Conversaciones y Tickets; no duplicar la regla en otras consultas.

### TicketsAvisosCalculo

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/TicketsAvisosCalculo.cs` (envío en `TicketsService.Avisos.cs`, proceso automático `TicketsAvisosHostedService`)
- Propósito: decide los avisos de Tickets: plazo por vencer o vencido, seguimiento vencido, cliente prioritario esperando y resumen diario por técnico. Cada aviso tiene una clave para mandarse una sola vez.
- Datos que usa: tickets abiertos ya calculados por `TicketsAtencionCalculo`, `TicketsAvisosConfigDto` (`TA_CONFIGURACION` grupo `TICKETS`, `TICKETS-AVISO*`, `TICKETS-RESUMEN-DIARIO-HORA`), `TICK_AVISOS` (registro de lo enviado).
- Observaciones: funciones puras con pruebas en `TicketsAvisosCalculoTests`. El envío reutiliza `IAvisosPushNotifier` (técnico) y `INotificacionesPushService` (usuarios que coordinan). El proceso automático solo manda en horario hábil; el botón «Revisar avisos ahora» de `/tickets/configuracion` corre siempre.

### TicketsIaPrioridad

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/TicketsIaPrioridad.cs` (llamada en `TicketsService.SugerirPrioridadAsync` y para los tickets del bot en `ProcesarAvisosAsync`)
- Propósito: prioridad y resumen sugeridos por IA para un ticket: instrucciones, contexto (título, descripción en texto, cliente, últimos 20 mensajes) y lectura de la respuesta.
- Datos que usa: `TICK_TICKETS`, `CONV_MENSAJES`; IA vía `IConversacionAnalisisService.GenerarTextoAsync` (consumo `TICKET_PRIORIDAD` con `IIaUsoRecorder`, respeta el tope de créditos).
- Observaciones: la IA decide con el contexto, sin palabras clave. A un ticket del bot la prioridad se le aplica solo si ninguna persona lo trabajó todavía; si no, queda anotada en la actividad.

### WebChatContextoSoporte

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/WebChatContextoSoporte.cs`
- Propósito: lee los campos (`CLI:`, `USR:`, `BASE:`) del contexto que manda Alfa Gestión al abrir el chat de soporte.
- Datos que usa: `CONV_CONVERSACIONES.OrigenContexto`.
- Observaciones: viene de la URL; sirve para completar el cliente/contacto de un ticket, nunca para identificar al visitante ante el asistente.

### Stock

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/Stock.razor`
- Propósito: seguimiento de valorización, movimiento y artículos críticos para reposición.
- Datos que usa: `IGestionDashboardService`
- Observaciones: usa `V_MV_STOCK` como fuente principal de movimientos, coherente con la regla documental del proyecto.

### LogisticaGuiasCarga

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/LogisticaGuiasCarga.razor`
- Propósito: guía de carga (port de V_MV_Reparto, legacy D8519): lista de guías, alta con los comprobantes pendientes de reparto, consulta, agregar/mover/quitar comprobantes, zona, impresión, finalizar y anular.
- Datos que usa: `IGuiaCargaService`, `ComprobanteVerAccion`, `FiltroPeriodo`.
- Observaciones: menú web `D010180-GUIAS`. Lista → Ver → Nueva con Smart Search en el header; desde Ver, «Elegir pendientes» suma varios con la misma grilla que Nueva. Manual: sección «Guía de carga» de `src/AlfaCore/Docs/manual_logistica.md`; técnico: `docs/modulos/logistica-guia-carga.md`.

### LogisticaRecorrido

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/LogisticaRecorrido.razor`
- Propósito: recorrido de una guía de carga: punto y hora de salida, orden de las paradas (manual o con «Armar recorrido»), horarios de recepción, ubicación en el mapa, enlace para el chofer y seguimiento de las entregas.
- Datos que usa: `IGuiaRecorridoService`, `IGuiaSeguimientoService`, `GuiaRecorridoOptimizador`, `AlfaSortable`, `wwwroot/js/logistica-mapa.js`.
- Observaciones: se abre desde la guía, con su mismo permiso. Sin clave de Google Maps funciona todo menos el mapa.

### LogisticaChoferes / LogisticaVehiculos

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/LogisticaChoferes.razor`, `src/AlfaCore/Components/Pages/LogisticaVehiculos.razor`
- Propósito: maestros de choferes (MA_CHOF) y vehículos (MA_VEHIC) que usa la guía de carga.
- Datos que usa: `ILogisticaMaestrosService`.
- Observaciones: menú web `D010180-CHOFERES` y `D010180-VEHICULOS`. No son los choferes de Carga de viajes (`TA_CHOFERES`).

### GuiaCargaService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/GuiaCargaService.cs`
- Propósito: numera, graba, lista, modifica, finaliza, anula e imprime guías de carga en las tablas del legacy, cada operación en una transacción.
- Datos que usa: `MV_VIAJES`, `MV_APLICACION`, `V_MV_CPTE`, `V_MV_CPTEINSUMOS`, `V_MV_STOCK`, `V_MV_RESERVAS`, `VE_CPTES_SALDOS_TODOS`, `V_TA_CPTE`, `V_MV_CTROL_CPTE`, `MA_CHOFERES`, `MA_VEHICULOS`, `TA_CONFIGURACION`, `ALFACORE_LOGISTICA_OPERACION`.
- Observaciones: descarga el stock con `StockComprobanteService.RegistrarAsync(fechaReparto)`. Reglas puras en `GuiaCargaCalculo`; PDF y Excel en `GuiaCargaExportador`.

### GuiaRecorridoService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/GuiaRecorridoService.cs`
- Propósito: lee y graba el recorrido de una guía, las ubicaciones, horarios e indicaciones de los domicilios de entrega y la salida habitual; ordena los comprobantes de la guía y sus reportes.
- Datos que usa: `ALFACORE_LOGISTICA_RECORRIDO`, `ALFACORE_LOGISTICA_RECORRIDO_PARADA`, `ALFACORE_LOGISTICA_UBICACION`, `ALFACORE_LOGISTICA_SALIDA`, `ALFACORE_LOGISTICA_ENTREGA`, `ALFACORE_LOGISTICA_ENTREGA_HORARIO`, `MA_CUENTASADIC` (`X`, `Y`), `TA_CONFIGURACION` (`LOGISTICA_GOOGLE_MAPS_KEY`, `LOGISTICA_RECORRIDO_MINUTOS`, `LOGISTICA_RECORRIDO_KMH`).
- Observaciones: reglas puras en `GuiaRecorridoCalculo` (claves de domicilio, distancias, enlaces).

### GuiaRecorridoOptimizador

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/GuiaRecorridoOptimizador.cs`
- Propósito: propone el orden de las paradas de un recorrido y calcula la hora de llegada a cada una según distancias, horarios de recepción y minutos de descarga.
- Datos que usa: `GuiaRecorrido` en memoria; no consulta la base ni servicios externos.
- Observaciones: estático y puro. Prioriza menos entregas fuera de horario, después terminar antes y menos kilómetros; tope de 3 segundos.

### GuiaSeguimientoService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/GuiaSeguimientoService.cs`
- Propósito: crea o renueva el enlace del chofer de una guía y relee cómo va el reparto.
- Datos que usa: `ALFACORE_LOGISTICA_SEGUIMIENTO`, `ALFACORE_LOGISTICA_SEGUIMIENTO_ENTREGA`, `ICentralPublicLinkService` (tipo `REPARTO`).
- Observaciones: reglas puras en `GuiaSeguimientoCalculo` (atraso, distancia, teléfonos, datos que ve el chofer).

### RepartoChoferService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/RepartoChoferService.cs`
- Propósito: lado público del seguimiento: muestra el reparto de un enlace y graba las entregas y la posición que manda el teléfono.
- Datos que usa: `ICentralPublicLinkService`, `ICentralBasesService`, tablas de seguimiento, `MV_VIAJES`.
- Observaciones: sin usuario; autoriza la clave del enlace. Rutas en `RepartoChoferEndpoints`, página en `wwwroot/reparto`.

### DireccionesUbicador / NominatimUbicador

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/NominatimUbicador.cs`
- Propósito: coordenadas aproximadas de una dirección argentina: primero Georef y, si no la encuentra o no responde, Nominatim (OpenStreetMap).
- Datos que usa: `GeorefUbicador`, nominatim.openstreetmap.org.
- Observaciones: es la implementación de `IUbicadorDirecciones`. Respeta una consulta por segundo a Nominatim y descarta calles homónimas de otra localidad.

### GeorefUbicador

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/UbicadorDirecciones.cs`
- Propósito: coordenadas aproximadas de una dirección argentina con Georef (servicio público, sin clave).
- Datos que usa: ninguno propio.
- Observaciones: sin altura o sin localidad no busca. Si hay varias direcciones iguales devuelve la más cercana al punto dado.

### LogisticaMaestrosService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/LogisticaMaestrosService.cs`
- Propósito: alta, modificación y baja de `MA_CHOFERES` y `MA_VEHICULOS`, con el centro de costo de cada vehículo.
- Datos que usa: `MA_CHOFERES`, `MA_VEHICULOS`, `TA_TIPOVEHICULO`, `TA_MARCAVEHICULO`, `TA_TIPODOCUMENTO`, `VT_PROVEEDORES`, `TA_CCOSTO`, `MA_CUENTASCCOSTO`, `MV_ASIENTOSCCOSTO`, `TA_CONFIGURACION`.
- Observaciones: comparte con la guía la base `LogisticaEjecutor` (sesión, permiso, conexión, errores a AUX_ERR y mensajes de los triggers).

### CajaMovimientos

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/CajaMovimientos.razor`
- Propósito: movimientos de caja y bancos (port de CyB.exe, legacy D7501): ingreso/egreso de caja, depósito de cheques, ingreso/egreso de banco y emisión de cheques, con vista previa del asiento.
- Datos que usa: `ICajaMovimientosService`, `AsientoCuentaLookup`, `FiltroPeriodo`.
- Observaciones: menú web `D75-MOVCAJA`, pestaña «Movimientos» de Caja y Bancos. Esquema AlfaDesign Lista → Ver → Edición (Smart Search y paginador en el header, Grabar/Cancelar fijos). La lista trae todos los comprobantes con medios de pago (o solo los EQU_CYB_*), con tarjetas por grupo de medio (`CajaMovimientosCalculo.GruposMedio`) que filtran al tocarlas (varios a la vez); filtros por cuentas de medio y por imputación (prefijo: títulos), retenciones opcionales, imputación por comprobante y exportación Excel/PDF (`CajaMovimientosExportador`). Cheques de la cartera por diálogo de selección; sin modificar (anular y volver a cargar). Manual: sección «Movimientos de caja y bancos» de `src/AlfaCore/Docs/manual_cierre_caja.md`.

### CajaMovimientosService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/CajaMovimientosService.cs`
- Propósito: valida, calcula, graba, lista y anula los asientos de caja y bancos en `MV_ASIENTOS` como el legacy (dos renglones por renglón cargado, sin cabecera), con TC de `EQU_CYB_*`, numeración de `V_TA_CPTE` + `V_MV_CTROL_CPTE` y número de asiento por subdiario.
- Datos que usa: `MV_ASIENTOS`, `MV_ASIENTOSCCOSTO`, `V_TA_CPTE`, `V_MV_CTROL_CPTE`, `V_MV_CPTEACCIONES`, `MA_CUENTAS`, `MA_CUENTAS_USUARIOS`, `V_ChequesEnCartera`, `V_ChequesFirmados`, `V_TA_CTRL_CHEQUERAS`, `V_Ta_Cajas`, `V_MV_CierreCaja`, `VT_CUENTAS_CONC`, `TA_CONFIGURACION`, `ALFACORE_CAJA_MOV_OPERACION`.
- Observaciones: reutiliza los controles de fecha, talonarios, centros y cheques de `AsientosService`; además rechaza caja cerrada y período conciliado. Grabar y anular son idempotentes por `Operacion`. ChPropio solo en la emisión. Anular borra el asiento (bloqueado si un cheque ya salió de la cartera, está conciliado o lo generó otro proceso).

### CajaMovimientosCalculo

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/CajaMovimientosCalculo.cs`
- Propósito: reglas puras de cada operación: medios válidos, uso de cartera, renglones D/H con datos de cheque y banco, pesos de moneda extranjera y próximo cheque de la chequera.
- Datos que usa: ninguno (sin acceso a datos).
- Observaciones: probado en `tests/AlfaCore.Tests/CajaMovimientosTests.cs` contra el formato real de CyB.exe.

### StockMovimientos

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/StockMovimientos.razor`
- Propósito: carga, modificación y anulación de movimientos de stock IR, VS, TR, AJP y SI (port de V_MV_STOCK.exe) con grilla código → cantidad/bultos, F5 y borrador local.
- Datos que usa: `IStockMovimientosService`, `ArticuloStockBuscadorDialog`, `wwwroot/js/carga-directa.js` (F5 y foco).
- Observaciones: menú web `D80-MOVSTOCK`. Esquema AlfaDesign Lista → Ver → Edición: la lista (`ListarComprobantesAsync`) tiene filtros en el Smart Search del header y paginador en el Context Toolbar; la ficha (`VerComprobanteAsync`) muestra también anulados y no modificables; Grabar/Cancelar fijos en el header. `?tipo=TR` abre directo una carga nueva de ese tipo. En AJP/SI muestra saldo a la fecha y diferencia mientras se carga. Manual: `src/AlfaCore/Docs/manual_stock_movimientos.md`.

### StockMovimientosService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/StockMovimientosService.cs`
- Propósito: valida, calcula y graba movimientos de stock en `V_MV_STOCK` como el legacy (sin cabecera), numera con `V_TA_CPTE` (SISTEMA='Stock') y deja `V_MV_CPTEACCIONES`/`V_MV_CTROL_CPTE`. El talonario se elige con `StockMovimientosCalculo.TipoPara` (el de la unidad o el general, sin unidad) y, si `IR` o `VS` no existen en `V_TA_CPTE`, se dan de alta al leer el contexto.
- Datos que usa: `V_MV_STOCK`, `V_TA_CPTE`, `V_TA_DEPOSITO`, `V_TA_MotivoStock`, `V_MA_ARTICULOS`, `V_MA_INSUMOS`, `S_TA_EQUIV` (vía `CargaComprobantesUnidades`), `TA_CONFIGURACION`, `ALFACORE_STOCK_MOV_OPERACION`.
- Observaciones: AJP/SI graban la diferencia contra el saldo a la fecha (hasta ese día inclusive, sin el propio comprobante) y rechazan si el saldo cambió desde el cálculo; TR graba salida y entrada en el mismo comprobante; anular marca `Anulado=1`. Rechaza lotes/series/talle, insumos en IR/VS/TR, asientos de stock y depósitos de otra empresa (quedan en Alfa Gestión).

### StockMovimientosCalculo

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/StockMovimientosCalculo.cs`
- Propósito: reglas puras de signo, diferencia de ajuste, validación de cantidades, letra/número de comprobante y armado de filas (TR en dos pasadas).
- Datos que usa: ninguno (sin acceso a datos).
- Observaciones: probado en `tests/AlfaCore.Tests/StockMovimientosTests.cs`. Perecederos: vencimiento propuesto = fecha + días (`Largo`, 2 si no tiene), grabado en `NroLote` como yyyymmdd solo en ingresos.

### StockReportes

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/StockReportes.razor`
- Propósito: reportes de stock (port de V_Cons_Ficha_Stock): saldos a una fecha en unidades y bultos (o con depósitos en columnas), movimientos del período, ficha con saldo inicial y acumulado, perecederos por vencimiento, y **Consumo vs mínimo** (consumo del período contra el stock mínimo, con mínimo y máximo editables).
- Datos que usa: `IStockReportesService`, `ArticuloStockBuscadorDialog` (F5 en la ficha). Filtros en el Smart Search del header y paginador en el Context Toolbar.
- Observaciones: menú web `D80-RPTSTOCK`; `?tipo=`, `?articulo=` y `?deposito=` abren directo; doble clic en un renglón abre la ficha. Excel por solapa completa.

### StockReportesService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/StockReportesService.cs`
- Propósito: consultas de saldos, período, ficha, perecederos y consumo vs mínimo, exportación a Excel (ClosedXML) y `GuardarMinimosAsync` (único que escribe: `PUNTOPEDIDO`/`PUNTOMAXIMO`, con permiso D010115).
- Datos que usa: `V_MV_STOCK` (no anulado, `SUM(CantidadUD)`), `V_MA_ARTICULOS`, `V_TA_RUBROS`, `V_TA_FAMILIAS`, `V_TA_DEPOSITO`, `V_TA_MotivoStock`, `V_MV_CPTE`, `MA_CUENTAS`, `S_TA_EQUIV`, `TA_CONFIGURACION` (`UNIDADDEMEDIDA_BL`, `UsaPerecederos`, `STOCK_DIAS_COBERTURA_MINIMO`), `V_TA_CPTE`.
- Observaciones: Consumo vs mínimo = salidas de comprobantes del sistema Ventas más partes de consumo `PE`, netas de devoluciones; mínimo sugerido = promedio diario por los días de cobertura (script `2026-12-11-003`); `PUNTOPEDIDO` es entero. Saldo a fecha = movimientos hasta ese día inclusive; bultos por equivalencia del artículo y, sin equivalencia, suma de `CANT_BL`. Perecederos: vencimiento del `NroLote` yyyymmdd o fecha de ingreso + `Largo` (estimado).

### StockReportesCalculo

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/StockReportesCalculo.cs`
- Propósito: reparto del stock de un perecedero entre sus ingresos más nuevos, estado del vencimiento y saldo acumulado de la ficha.
- Datos que usa: ninguno (sin acceso a datos).
- Observaciones: probado en `tests/AlfaCore.Tests/StockReportesTests.cs`.

### VentasPedidos

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/VentasPedidos.razor`
- Propósito: tablero de notas de pedido por estado de producción (Atrasado, Nuevo, Planificado, En producción, Listo), con panel de detalle, cambio de estado e historial.
- Datos que usa: `IPedidosTableroService`.
- Observaciones: menú web `D60-PEDIDOS` (`/ventas/pedidos`); fase 2 de `docs/produccion/PLAN.md`.

### PedidosTableroService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/PedidosTableroService.cs`
- Propósito: lista las NP con sus líneas, seña y estado, y guarda el estado de producción (`CambiarEstadoAsync`, único que escribe).
- Datos que usa: `V_MV_CPTE` (TC `NP`), `V_MV_CPTEINSUMOS`, `V_MA_ARTICULOS`, `NotaPedidoAnticipo`, `PROD_PEDIDO_ESTADO` (script `2026-12-11-004`).
- Observaciones: no modifica el comprobante; Entregado = `FINALIZADA`, Anulado = `ANULADA`; tope de 300 pedidos por consulta.

### PedidosTableroCalculo

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/PedidosTableroCalculo.cs`
- Propósito: estado visible del pedido (incluye Atrasado), estados que se pueden fijar a mano y orden de columnas.
- Datos que usa: ninguno (sin acceso a datos).
- Observaciones: probado en `tests/AlfaCore.Tests/PedidosTableroCalculoTests.cs`.

### StockPlanProduccion

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/StockPlanProduccion.razor`
- Propósito: plan de producción por fecha: pedidos, venta esperada, mínimo, stock y OP pendientes por artículo de producción, cantidad a producir editable y materias primas necesarias.
- Datos que usa: `IProduccionPlanService`.
- Observaciones: menú web `D80-PRODPLAN`; fase 3 de `docs/produccion/PLAN.md`; todavía no genera OP.

### ProduccionPlanService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ProduccionPlanService.cs`
- Propósito: calcula el plan y las materias primas; `GuardarArticulosAsync` (único que escribe) graba tanda y sector.
- Datos que usa: `V_MA_ARTICULOS` (`PROCEDENCIA`, `PUNTOPEDIDO`), `V_MV_CPTE`/`V_MV_CPTEINSUMOS` (NP y OP), `V_MV_STOCK`, `V_MA_INSUMOS`, `V_TA_CPTE`, `PROD_ARTICULO`, `PROD_PEDIDO_ESTADO`, `TA_CONFIGURACION` (`PROD_*`).
- Observaciones: update `2026-12-11-005`; un pack (artículo con fórmula y sin marca de producción) se reconoce por su fórmula, no por el rubro.

### ProduccionMostradorCalculo

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ProduccionMostradorCalculo.cs`
- Propósito: reglas de «Planificar mostrador»: referencia según el método (evento, promedio u objetivo total), mostrador previsto por el nivel de venta y cantidad a fabricar redondeada a la tanda.
- Datos que usa: ninguno (sin acceso a datos; los datos los trae `ProduccionPlanService.GetMostradorAsync`).
- Observaciones: probado en `tests/AlfaCore.Tests/ProduccionMostradorCalculoTests.cs`; la pantalla es el panel `ProduccionMostradorPanel` del Plan de producción.

### ProduccionEventoCalculo

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ProduccionEventoCalculo.cs`
- Propósito: previsión por evento: elige el evento activo de una fecha y su día de referencia del año anterior, aplica el % y valida el evento.
- Datos que usa: ninguno (sin acceso a datos; los eventos están en `PROD_EVENTO`, update `2026-12-17-103`).
- Observaciones: probado en `tests/AlfaCore.Tests/ProduccionEventoCalculoTests.cs`; lo usa `ProduccionPlanService`.

### ProduccionPlanCalculo

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ProduccionPlanCalculo.cs`
- Propósito: necesidad, redondeo a tanda, venta esperada, conversión de unidades (`Convertir`) y materias primas abriendo fórmulas de varios niveles (`AbrirFormulas`). `ExplotarDemanda` baja la demanda de pack a receta y de receta a receta (pack → pizza → prepizza) descontando stock y OP en cada nivel.
- Datos que usa: ninguno (sin acceso a datos).
- Observaciones: probado en `tests/AlfaCore.Tests/ProduccionPlanCalculoTests.cs` y `ProduccionPackRecetasTests.cs`. `ExplotarTurno` calcula Mañana/Tarde (la tarde parte de lo que sobra de la mañana); tests en `ProduccionPlanTurnoTests.cs`.

### StockOrdenesProduccion

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/StockOrdenesProduccion.razor`
- Propósito: lista y detalle de órdenes de producción; iniciar, confirmar con la cantidad real y anular.
- Datos que usa: `IProduccionOpService`.
- Observaciones: menú web `D80-PRODOP`; las órdenes se generan desde el Plan de producción (fase 4 de `docs/produccion/PLAN.md`).

### ProduccionOpService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ProduccionOpService.cs`
- Fase 6: `RendimientoAsync` (planificado vs real por artículo, órdenes confirmadas); `ProduccionOpCalculo.PorcentajeDiferencia` y `TextoFaltantes`.
- Propósito: crea órdenes desde el plan y las gestiona; al confirmar graba ingreso (`IR`) y, opcional, salida de insumos (`VS`) con `IStockMovimientosService`.
- Datos que usa: `PROD_OP`, `PROD_OP_LINEA`, `V_MA_INSUMOS`, `V_MA_ARTICULOS`, `V_MV_STOCK`, `TA_CONFIGURACION` (`PROD_DESCUENTA_INSUMOS`).
- Observaciones: update `2026-12-11-006`; operación de stock fija por orden (reintento sin duplicar); no usa el comprobante `OP` del legacy.

### ProduccionOpCalculo

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ProduccionOpCalculo.cs`
- Propósito: transiciones de estado, cantidad a confirmar y operación determinística del motor de stock.
- Datos que usa: ninguno (sin acceso a datos).
- Observaciones: probado en `tests/AlfaCore.Tests/ProduccionOpCalculoTests.cs`.

### StockObrador

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/StockObrador.razor`
- Propósito: vista para tablet de la cocina: órdenes de producción abiertas con botones grandes (empezar, ajustar cantidad, terminar).
- Datos que usa: `IProduccionOpService`.
- Observaciones: `/stock/obrador`; permiso `D80-PRODOP`; fase 5 de `docs/produccion/PLAN.md`.

### PedidosPanelCalculo

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/PedidosPanelCalculo.cs`
- Propósito: estado, próximo paso, resumen y consolidado por sector del tablero «Pedidos y producción» (`/produccion/pedidos`).
- Datos que usa: ninguno; recibe los pedidos de `PedidosTableroService` y las partes de `PedidoSectorService`.
- Observaciones: menú `D60-PEDPANEL`, update `2026-12-20-002`.

### ProduccionRutas

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ProduccionRutas.cs`
- Propósito: a qué dirección del módulo Producción (`/produccion/...`) se mudó cada pantalla que antes estaba en Ventas o Stock; la usa `ProduccionRutasAnteriores.razor` para redirigir favoritos y links viejos.
- Datos que usa: ninguno.
- Observaciones: menú raíz `DPRODUCCION`, update `2026-12-28-001`; la raíz se licencia por `Modulos.MenuKeyRaiz` en ALFA_CENTRAL.

### ProduccionSectorService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ProduccionSectorService.cs`
- Propósito: sectores de producción (maestro `PROD_SECTOR` con alta, cambio y baja; sector por rubro y excepción por artículo) y la marca «Es combo» del artículo, para el plan, el tablero de pedidos y la fórmula.
- Datos que usa: `PROD_SECTOR`, `PROD_RUBRO_SECTOR`, `PROD_ARTICULO` (`Sector`, `EsCombo`), `PROD_OP`, `PROD_PEDIDO_SECTOR`, `PROD_PEDIDO_INTERNO`, `TA_CONFIGURACION` (`PROD_SECTORES`, solo como respaldo si falta el maestro), `V_MA_ARTICULOS`, `v_ta_rubros`.
- Observaciones: updates `2026-12-12-001` y `2026-12-17-105`; el sector del artículo manda sobre el del rubro; permiso `D80-PRODSECTOR` o `D80-PRODPLAN`.

### ProduccionSectorCalculo

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ProduccionSectorCalculo.cs`
- Propósito: lee la lista de sectores, resuelve el sector que vale para un artículo y valida el alta del maestro (descripción, código de hasta 4, siguiente código numérico).
- Datos que usa: ninguno (sin acceso a datos).
- Observaciones: probado en `tests/AlfaCore.Tests/ProduccionSectorCalculoTests.cs`.

### ProduccionSectoresPanel

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Shared/ProduccionSectoresPanel.razor`
- Propósito: elegir el sector por defecto de cada rubro desde el Plan de producción (los sectores se dan de alta en `/archivos/sectores-produccion`).
- Datos que usa: `IProduccionSectorService`.
- Observaciones: guardar requiere el permiso `D80-PRODPLAN`.

### StockSectoresProduccion

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/StockSectoresProduccion.razor`
- Propósito: maestro de sectores de producción (código, descripción, orden, activo) de Archivos › Tablas › Sectores de producción.
- Datos que usa: `IProduccionSectorService`.
- Observaciones: `/archivos/sectores-produccion`; menú `D80-PRODSECTOR`; updates `2026-12-17-105` y `2026-12-18-002`.

### ProduccionVinculoCalculo

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ProduccionVinculoCalculo.cs`
- Propósito: reparte stock y órdenes entre pedidos, y calcula el estado y el avance de cada pedido.
- Datos que usa: ninguno (sin acceso a datos).
- Observaciones: probado en `tests/AlfaCore.Tests/ProduccionVinculoCalculoTests.cs`.

### ProduccionVinculos

- Tipo: Repository
- Ubicación: `src/AlfaCore/Services/ProduccionVinculos.cs`
- Propósito: lee y graba el vínculo órdenes ↔ pedidos y actualiza el estado de los pedidos.
- Datos que usa: `PROD_OP_PEDIDO`, `PROD_OP`, `PROD_OP_LINEA`, `PROD_PEDIDO_ESTADO`, `V_MV_CPTE`, `V_MV_CPTEINSUMOS`, `V_MV_STOCK`, `V_MA_ARTICULOS`, `V_MA_INSUMOS`.
- Observaciones: update `2026-12-12-003`; lo usan `ProduccionOpService` y `PedidosTableroService`.

### PedidoListoAvisoService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/PedidoListoAvisoService.cs`
- Propósito: avisa por WhatsApp (plantilla aprobada) que el pedido está listo; nunca lanza, devuelve el texto del resultado.
- Datos que usa: `IConversacionesService`, `IConversacionesConfigService`, `TA_CONFIGURACION` (`PROD_AVISO_LISTO_WHATSAPP`, `PROD_WA_LISTO_*`).
- Observaciones: apagado por defecto; update `2026-12-11-007`; lo llama `PedidosTableroService` al pasar a Listo.

### ArticuloStockBuscadorDialog

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Shared/ArticuloStockBuscadorDialog.razor`
- Propósito: búsqueda F5 de artículos sin precios, con stock del depósito y marca de los que no se pueden mover.
- Datos que usa: función de búsqueda del llamador (`SearchFunc`), `StockMovimientoArticulo`.
- Observaciones: reutilizable en compras/producción; la de ventas sigue embebida en `VentasCargaDirecta.razor` porque muestra precios.

### CajaBancos

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/CajaBancos.razor`
- Propósito: vista financiera corta de caja, bancos y pendientes de cobro/pago.
- Datos que usa: `IGestionDashboardService`
- Observaciones: combina saldos y pendientes en una sola pantalla.

### Contabilidad

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/Contabilidad.razor`
- Propósito: presenta el balance general de saldos agrupado por niveles del plan de cuentas.
- Datos que usa: `IGestionDashboardService`
- Observaciones: la agrupación depende de configuración real en `TA_CONFIGURACION`.

### PlanCuentasAbmService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/PlanCuentasAbmService.cs`
- Propósito: alta, baja y modificación del plan de cuentas como «Actualización Plan General de Cuentas» del legacy (D9510, MA_CUENTAS.vbp / Cn020.frm), usado desde la consulta del plan de cuentas.
- Datos que usa: `MA_CUENTAS`, `MA_CUENTASADIC`, `MA_CUENTASCCOSTO`, `MA_CUENTAS_USUARIOS`, `MA_CASH-DETALLE`, `MV_ASIENTOS`, `TA_CCOSTO`, `TA_MONEDAS`, `TA_RANGOS_DATOS_ADIC`, `TA_VISTAS`, `P_MA_Legajos`, `VT_CLIENTES`, `VT_PROVEEDORES`, `TA_USUARIOS`, `V_TA_CPTE`, `V_MV_CPTEACCIONES`, `TA_CONFIGURACION`.
- Observaciones: mismas validaciones del legacy (formato y niveles, imputable/título contra el nivel superior, nivel inferior, movimientos, cuenta relacionada, código opcional único, legajos), tipo de vista por rangos de datos adicionales o títulos configurados, medios SUSS y solicitud de crédito en TA_CONFIGURACION, centros de costo y grupos de usuarios. Una cuenta con movimientos no se borra: se marca dada de baja si no tiene movimientos en el ejercicio activo y su apertura es cero. Transacción Serializable, registro en V_MV_CPTEACCIONES y auditoría. No replica a puntos de venta ni a empresas del grupo.

### PlanCuentasReglas

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/PlanCuentasReglas.cs`
- Propósito: reglas puras del plan de cuentas (estructura de niveles, formato del código, imputable/título, dígito verificador, próximo código libre, medios de pago) sin acceso a datos.
- Datos que usa: no usa objetos SQL; recibe la configuración ya leída.
- Observaciones: copia de CuentaValida, ValidaImputable, ValidaTitulo, CalculoDV e IdentificaCuenta del legacy; cubierta por `tests/AlfaCore.Tests/PlanCuentasAbmTests.cs`.

### PlanCuentasAbmDialog

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Shared/PlanCuentasAbmDialog.razor`
- Propósito: diálogo de alta, modificación y baja de una cuenta, embebido en la consulta del plan de cuentas (`ContabilidadReportePanel`, tipo plan).
- Datos que usa: `IPlanCuentasAbmService`
- Observaciones: el alta propone el próximo código libre de la cuenta madre; si el código existe lo abre para modificar y si está dado de baja ofrece reutilizarlo. Solo se muestra con el permiso D9510.

### ConfiguracionContableService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ConfiguracionContableService.cs`
- Propósito: lee y graba la solapa Configuración → Gestión contable con las mismas claves que la solapa «Gestión Contable» de Config.frm del legacy.
- Datos que usa: `TA_CONFIGURACION`, `TA_USUARIOS`, `MA_CUENTAS`.
- Observaciones: lista blanca de claves con tipo (SI_NO, DIGITOS, TEXTO, FECHA, LECTURA), versión por clave, transacción Serializable, administrador central y auditoría por clave. No deja cambiar los dígitos del plan si alguna cuenta cargada queda fuera de los niveles.

### ConfiguracionGeneralContable

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/ConfiguracionGeneralContable.razor`
- Propósito: pantalla `/contabilidad/configuracion` (pestaña Configuración de Gestión contable; la ruta vieja `/configuracion-general/contable` redirige): plan general de cuentas, índices de ajuste, datos generales, centros de costo y fechas del ejercicio.
- Datos que usa: `ConfiguracionContableService`
- Observaciones: el ejercicio vigente se muestra solo como referencia; queda afuera el «Utilitario CD-W» del legacy.

### ConfiguracionSql

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ConfiguracionSql.cs`
- Propósito: lectura por clave y grabación clave por clave de TA_CONFIGURACION (actualiza conservando el GRUPO o inserta con el grupo indicado).
- Datos que usa: `TA_CONFIGURACION`.
- Observaciones: la usan PlanCuentasAbmService, ConfiguracionContableService y VentanaConsultaService; nunca hace cambios masivos. `LeerLargoAsync`/`GrabarLargoAsync` (2026-12-18) manejan valores de más de 150 caracteres en la columna auxiliar (ValorAux o Valor_Aux según la base) con VALOR en blanco.

### VentanaConsultaService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/VentanaConsultaService.cs`, `src/AlfaCore/Services/VentanaConsultaSql.cs`, `src/AlfaCore/Components/Shared/VentanaConsulta.razor`
- Propósito: ventana de consulta configurable de artículos, clientes y proveedores, como Lib_FrmCons3 de Alfa Gestión: columnas por base, filtros que se suman, contiene/empieza con, tope, colores por stock, clientes del vendedor y bloqueados (se ven pero no se eligen). Se abre con F4 (F2 es Grabar, como en Alfa); también da el stock por depósito (`GetStockAsync`). La usan Ventas y Compras → Carga de comprobantes.
- Datos que usa: `V_MA_ARTICULOS`, `VT_CLIENTES`, `VT_PROVEEDORES`, `TA_USUARIOS` (IdVendedor, AdminCentral), `TA_CONFIGURACION` (`CONSULTA-<TIPO>-COLUMNAS`, `TopConsArt`, `UsaConsultaLIKE`).
- Observaciones: el armado del SQL (`VentanaConsultaSql`) es sin base de datos y usa lista blanca de columnas; probado en `VentanaConsultaSqlTests`. `VendedorDelUsuarioAsync` también lo usa la búsqueda rápida de clientes de la carga de comprobantes. No es el Diseñador de Consultas (`ConsultasService`). Ver `docs/modulos/ventana-consulta.md`.

### ErrorTriggerLegacy

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ErrorTriggerLegacy.cs`
- Propósito: sacar de una `SqlException` el mensaje de un trigger del Alfa Gestión (RAISERROR 50000: cierre de compras/ventas/caja, rango operativo, ejercicio cerrado, BLOQUEA_ELIMINACION) sin el error 3609 que agrega SQL Server cuando el trigger hace ROLLBACK.
- Datos que usa: ninguno.
- Observaciones: lo usan `VentasAnulacionService` y `ComprasAnulacionService`. Los triggers son `FMT_NODEL` y `MV_Asientos_ValidaFechas` de `MV_ASIENTOS`.

### ComprasAnulacionService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ComprasAnulacionService.cs`, `src/AlfaCore/Models/ComprasAnulacionReglas.cs`, `src/AlfaCore/Components/Pages/ComprasAnulacion.razor`
- Propósito: Compras → Anulación de comprobantes (FCC, NCC, NDC, RMC, RC, PG), port de la rama de Compras de FrmAnulCpteVta.frm (V_MV_ANULACIONES) del Alfa Gestión: revisión previa con las validaciones del legacy y anulación en una sola transacción. Borra el comprobante como el legacy (los pagos quedan marcados como anulados) y antes guarda una copia en JSON de lo que borra.
- Datos que usa: `C_MV_CPTE`, `C_MV_CPTEINSUMOS`, `C_MV_CPTETAREAS`, `C_MV_CPTE_OBSERV`, `C_MV_CPTE_PERCEPCIONES`, `V_MV_CPTE` (pagos), `MV_ASIENTOS`, `MV_APLICACION`, `TC_PRINT`, `V_MV_STOCK`, `VT_CUENTAS_CONC`, `VT_PROVEEDORES`, `V_MV_CpteAcciones`, `ALFACORE_COMPRA_ANULACION_COPIA` y, si existe, `MV_VIAJES`.
- Observaciones: permisos `D50-ANULACION` (pantalla) y `D50-ANULACION-<TC>` por tipo (update `2026-12-22-003`). Reglas y textos probados en `ComprasAnulacionReglasTests`. Ver `docs/modulos/compras-anulacion.md`.

### VentasAnulacionService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/VentasAnulacionService.cs`, `src/AlfaCore/Models/VentasAnulacionReglas.cs`, `src/AlfaCore/Components/Pages/VentasAnulacion.razor`
- Propósito: Ventas → Anulación de comprobantes (FC no electrónicas, NC, ND, RM, CB, CBCT), port de FrmAnulCpteVta.frm (V_MV_ANULACIONES) del Alfa Gestión: revisión previa con las validaciones del legacy y anulación en una sola transacción (asiento en cero o contraasiento con `ComprobanteCNAnulaciones`, aplicaciones, stock, origen, anticipos y tablas auxiliares).
- Datos que usa: `V_MV_CPTE`, `V_MV_CPTEINSUMOS`, `MV_ASIENTOS`, `MV_APLICACION`, `V_MV_STOCK`, `V_MV_CPTE_ELECTRONICOS`, `V_ChequesEnCartera`, `VT_CUENTAS_CONC`, `V_MV_CpteAcciones`, `ALFACORE_VENTA_ANULACION` y, si existen, bonos, mutuales, reservas, comandas, tareas y tropas.
- Observaciones: permisos `D60-ANULACION` (pantalla) y `D60-ANULACION-<TC>` por tipo (update `2026-12-22-002`). Numera el contraasiento con `NumeracionAsiento`. Reglas y textos probados en `VentasAnulacionReglasTests`. Ver `docs/modulos/ventas-anulacion.md`.

### ContabilidadIvaPosicion

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/ContabilidadIvaPosicion.razor`
- Propósito: compara débito fiscal de ventas contra crédito fiscal de compras.
- Datos que usa: `IGestionDashboardService`
- Observaciones: resume saldo a pagar o a favor según período.

## Auditoría, errores y trazabilidad

### AuditoriaService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/AuditoriaService.cs`
- Propósito: consulta `AUX_ERR` para resumen, búsqueda avanzada, filtros y detalle de incidentes.
- Datos que usa: `AUX_ERR`, `V_MV_CpteAcciones`, `CONTROL_ACCESO`, `V_MV_Cpte`, `MV_APLICACION`, `C_MV_Cpte`, `MV_ASIENTOS`, `TA_CONFIGURACION`
- Observaciones: si la tabla no existe, devuelve un error explícito; registra incidentes del propio módulo mediante `IAppEventService`. En auditoría de usuarios incorpora el control `CPRA_DUPLICADO` para detectar posibles comprobantes de compras duplicados agrupando por proveedor, TC exacto, número normalizado e importe; `MV_ASIENTOS` se consulta solo para informar impacto contable y no para bloquear el hallazgo.

### AuditoriaModels

- Tipo: DTO
- Ubicación: `src/AlfaCore/Models/AuditoriaModels.cs`
- Propósito: define filas, filtros, series y rankings del módulo de auditoría.
- Datos que usa: modela datos de `AUX_ERR` y de las búsquedas del módulo Auditoría
- Observaciones: `AuditoriaErrorFilterDto` concentra todos los filtros visibles en pantalla. `AuditoriaUsuarioRowDto` ahora incluye campos opcionales para grupos sospechosos de compras duplicadas, impacto contable y detalle expandido de los comprobantes involucrados.

### AppEventService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/AppEventService.cs`
- Propósito: servicio centralizado de logging para errores y auditoría funcional.
- Datos que usa: `AUX_ERR`, `SYS_EventosAplicacion`, `SYS_EventosAplicacionCambios`, `App_Data/diagnostics/app-events-YYYYMM.jsonl`
- Observaciones: mantiene el diagnóstico técnico centralizado y ofrece escritura, disponibilidad y lectura paginada de auditoría funcional persistente. La lectura genérica no se expone como endpoint: cada módulo debe autorizar primero el acceso a su entidad.

### AppAuditRepository

- Tipo: Repository
- Ubicación: `src/AlfaCore/Repositories/AppAuditRepository.cs`
- Propósito: persiste eventos funcionales y cambios por campo, y recupera actividad paginada sin consultas N+1.
- Datos que usa: `SYS_EventosAplicacion`, `SYS_EventosAplicacionCambios`
- Observaciones: pagina primero las cabeceras por entidad y recupera en una sola consulta adicional los cambios de todos los eventos de la página. Incluye un control explícito de disponibilidad del esquema.

### AppExceptionLoggingMiddleware

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/AppExceptionLoggingMiddleware.cs`
- Propósito: captura excepciones HTTP no controladas y las deriva al servicio centralizado de eventos.
- Datos que usa: `IAppEventService`
- Observaciones: protege el pipeline web completo antes de que el error llegue al usuario.

### AuxErrRepository

- Tipo: Repository
- Ubicación: `src/AlfaCore/Repositories/AuxErrRepository.cs`
- Propósito: inserta registros técnicos en `AUX_ERR`.
- Datos que usa: `AUX_ERR`
- Observaciones: trunca campos para adaptarlos al esquema visible en código y devuelve el `ID` insertado.

### AuxErrModels

- Tipo: DTO
- Ubicación: `src/AlfaCore/Models/AuxErrModels.cs`
- Propósito: define la estructura mínima usada para registrar errores en `AUX_ERR`.
- Datos que usa: modela la escritura hacia `AUX_ERR`
- Observaciones: es el contrato entre `AppEventService` y `AuxErrRepository`.

### Auditoria

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/Auditoria.razor`
- Propósito: tablero general de auditoría de errores.
- Datos que usa: `IAuditoriaService`
- Observaciones: resume incidentes y accesos al detalle.

### AuditoriaErrores

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/AuditoriaErrores.razor`
- Propósito: búsqueda filtrada de errores técnicos.
- Datos que usa: `IAuditoriaService`
- Observaciones: filtra por fecha, usuario, proceso, equipo, código y texto técnico.

### AuditoriaErrorDetalle

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/AuditoriaErrorDetalle.razor`
- Propósito: muestra el detalle completo de un error específico.
- Datos que usa: `IAuditoriaService`
- Observaciones: expone el campo `Sql` de `AUX_ERR` para inspección/copiado.

## Diseñador de comprobantes

### DocumentTemplateService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/DocumentTemplateService.cs`
- Propósito: administra plantillas JSON de documentos, su resolución por unidad de negocio y el snapshot de versiones previo a una edición.
- Datos que usa: `CORE_DocumentTemplate`, `CORE_DocumentTemplateVersion`, `V_TA_UnidadNegocio`
- Observaciones: valida el esquema v1 y mantiene separada la plantilla global de las específicas por `UNegocio`.

### CotizacionDocumentService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/CotizacionDocumentService.cs`
- Propósito: adapta una versión de Cotización al contrato de impresión y coordina su render HTML o PDF beta.
- Datos que usa: `COT_COTIZACION`, `COT_VERSION`, `COT_DET`, `TA_CONFIGURACION`, `TA_LOGOS`, `CORE_DocumentTemplate`
- Observaciones: consume `ICotizacionesService`; no expone tablas legacy directamente al renderer y no reemplaza QuestPDF.

### DocumentRenderer

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/DocumentRenderer.cs`
- Propósito: genera HTML autocontenido desde la definición JSON v1 y `CotizacionDocumentData`.
- Datos que usa: DTOs de documentos y definición serializada de `CORE_DocumentTemplate`
- Observaciones: renderiza únicamente bloques y columnas permitidos; no ejecuta JavaScript de plantilla.

### DocumentPdfService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/DocumentPdfService.cs`
- Propósito: convierte HTML ya validado a PDF mediante Chromium headless de Microsoft Playwright.
- Datos que usa: HTML en memoria y `IAppEventService`
- Observaciones: informa errores en `AUX_ERR`; Chromium requiere instalación por ambiente.

### DiseñadorComprobantes

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/DisenadorComprobantes.razor`
- Propósito: permite elegir unidad, duplicar/editar plantilla, configurar papel, logo y columnas, y usar una Cotización real para preview/PDF beta.
- Datos que usa: `IDocumentTemplateService`, `ICotizacionesService`, `ICotizacionDocumentService`
- Observaciones: se publica bajo Utilidades y mantiene la edición de plantillas del sistema bloqueada hasta que se duplican.

### DocumentosModels

- Tipo: DTO
- Ubicación: `src/AlfaCore/Models/DocumentosModels.cs`
- Propósito: define el contrato JSON v1, bloques permitidos, datos de impresión y solicitudes de guardado del motor de documentos.
- Datos que usa: modela `TemplateJson` y datos adaptados de Cotización.
- Observaciones: es independiente de Dapper, UI y Playwright.

## Ventas — Carga de Comprobantes

### CargaComprobantesVencidos

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/CargaComprobantesVencidos.cs`
- Propósito: control de deuda vencida de la carga de ventas con `NoFacturaVencidos = SI`, igual que `FiltroCptesVencidos` de `V_mv_vta.frm`: llama al procedimiento `NW_ComprobantesVencidos` (FC/FP, condición no contado, impagos con más de 7 días de vencidos, sin autorización `MA_CLAVEPIN` motivo 10), ignora saldos de hasta $1 y arma el mensaje con los primeros 20 comprobantes.
- Datos que usa: `NW_ComprobantesVencidos`, `VE_CPTES_IMPAGOS`, `V_TA_Cpra_Vta`, `MA_CLAVEPIN`.
- Observaciones: la usa `CargaComprobantesPlanificador` al validar y al grabar. La condición de venta se pasa con `CodigoPk.Format(…, 4)` (sin relleno el procedimiento no la encuentra y no bloquea). Tests en `CargaComprobantesVencidosTests`.

### CargaComprobantesDescuentoFinal

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/CargaComprobantesDescuentoFinal.cs`
- Propósito: descuento final de la carga de ventas (porcentaje o importe sobre el total con IVA) para bonificar o redondear. Como `FrmMvVTotales` del legacy (PorcentDescuento / ImpDescuento, permiso `V_Descuentos`), pero repartido en los renglones (el legacy también lo hace para el comprobante electrónico), así IVA por alícuota, libro, asiento y CAE cierran sin cuenta de descuentos. Con importe, corrige el porcentaje hasta que el total quede exacto.
- Datos que usa: `TA_USUARIOS.V_Descuentos` (vía el contexto de la carga).
- Observaciones: la llama `CargaComprobantesDirectaPreparador` al armar los renglones. Tests en `CargaComprobantesDescuentoFinalTests`. Desvío conocido: no guarda el descuento en cabecera (`mDescuento`/`mImporteDescuento` del legacy), queda en el descuento de cada renglón.

### CargaComprobantesCobroDialog

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Shared/CargaComprobantesCobroDialog.razor`
- Propósito: diálogo de cobro de una venta de contado al grabar (como el POS y Alfa Gestión): total a cobrar, medios de pago con importe, lo que falta; los medios deben sumar exacto el total. F2 cobra y graba.
- Datos que usa: ninguno (recibe los medios y el total por parámetros).
- Observaciones: la usa `VentasCargaDirecta.razor`; al confirmar la pantalla valida de nuevo porque la huella del plan incluye la cobranza.

### CargaComprobantesCodigoParser

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/CargaComprobantesCodigoParser.cs`
- Propósito: interpreta lo tipeado en el campo Código de la carga de ventas como Alfa Gestión (`ModGlobal.bas` `ExisteArticulo`): `cantidad*código`, código de barras y código de balanza según la plantilla `TIPOEAN` y `DECIMALESEAN` (unas 20 plantillas, signo "-" = cantidad negativa). Devuelve candidatos en orden (tal cual, después decodificado) para que el llamador los pruebe contra la base.
- Datos que usa: ninguno (no toca la base).
- Observaciones: la usa `VentasCargaDirecta.razor`. Tests en `CargaComprobantesCodigoParserTests`. Hay copias parciales de `SepararCantidad` en `ComprasCarga` y `StockMovimientos` que podrían migrar a esta rutina. Desvío conocido: en la plantilla `CCCCCCQQQQQ` el legacy multiplica el código por el signo; acá el signo va a la cantidad.

### CargaComprobantesPantallaConfig

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/CargaComprobantesPantallaConfig.cs` (modelo `CargaComprobantesPantalla`, expuesto en `CargaComprobantesContexto.Pantalla`)
- Propósito: lee de `TA_CONFIGURACION` las opciones que gobiernan la pantalla de carga directa: columna % Dto (`V_DescuentoPorArticulos`), edición de precio/descuento (`VentasModificaPrecio`, `VentasModificaDescuento`), selector de lista (`UsaListasDePrecios`), pasar por el precio (`ConfirmaPrecio`, `CodPidePrecio`), balanza (`TIPOEAN`, `DECIMALESEAN`), imagen del artículo (`VentasMuestraImagenArticulo`) y orden de ingreso de la cabecera (`Sec_Cpte`, `Sec_CUENTA`, `Sec_Fecha`, `Sec_IDLISTA`, `Sec_CLASEPR`, `Sec_IDDEPOSITO`, `Sec_IdVendedor`).
- Datos que usa: `TA_CONFIGURACION`.
- Observaciones: se editan desde Ventas > Configuración (`ConfiguracionCargaComprobantesService.Definiciones`). `Parsear` es puro y está probado. Solo un NO explícito bloquea editar precio/descuento. Sin implementar todavía: lista y depósito por renglón, `Sec_Articulos`/`Sec_Otros`.

### CargaComprobantesService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/CargaComprobantesService.cs`
- Propósito: consulta, simula, valida, graba y recupera facturas de homologación desde pedidos/remitos, controlando sesión, permiso y talonario.
- Datos que usa: `ICargaComprobantesService`, `CargaComprobantesRepository`, sesión y permisos del usuario.
- Observaciones: limita la emisión comercial al circuito simple de homologación; recupera operaciones y genera PDF con marca de prueba. Errores técnicos mediante `IAppEventService` hacia `AUX_ERR`.

### CargaComprobantesRepository

- Tipo: Repository
- Ubicación: `src/AlfaCore/Services/CargaComprobantesRepository.cs`
- Propósito: obtiene contexto, documentos paginados con saldo positivo y filtros de fechas/vendedor/zona/unidad/depósito, y renglones pendientes mediante Dapper.
- Datos que usa: tablas confirmadas `V_MV_CPTE`, `V_MV_CPTEINSUMOS`, `MV_APLICACION`, `V_MV_STOCK`, `V_MV_RESERVAS`, `TA_USUARIOS`, `TA_CONFIGURACION`, `V_TA_CPTE`; vista confirmada `VT_V_MV_INSUMOS_SALDOSRM`.
- Observaciones: lectura únicamente; tipos verificados en DISTRIWALTERP, sin asumirlos por prefijo; cantidades repetidas requieren distribución posterior.

### CargaComprobantesSimulador

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/CargaComprobantesSimulador.cs`
- Propósito: valida selección y proyecta importes históricos proporcionales a la cantidad a facturar.
- Datos que usa: DTOs `CargaComprobantesOrigen`, `CargaComprobantesContexto`, `CargaComprobantesCantidad`.
- Observaciones: no es una liquidación fiscal ni sustituye el totalizador VB6 completo.

### VentasCargaComprobantes

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/VentasCargaComprobantes.razor`
- Propósito: prepara, simula, valida y confirma facturas de prueba desde pedidos/remitos individuales; incluye historial, recuperación y PDF.
- Datos que usa: `ICargaComprobantesService`, `IPageHeaderService`, `IAppUiOperationService` y componentes AlfaDesign.
- Observaciones: ruta `/ventas/carga-comprobantes`, clave D60CCW; conserva la carga ante errores y limpia contexto al cambiar base/usuario.

### CargaComprobantesModels

- Tipo: DTO
- Ubicación: `src/AlfaCore/Models/CargaComprobantesModels.cs`
- Propósito: transporta contexto, filtros, talonarios, documentos, renglones y resultados de simulación.
- Datos que usa: datos adaptados por el repositorio; no accede a SQL ni depende de UI.
- Observaciones: diferencia el precio histórico del importe de referencia y conserva ID/secuencia del origen.

### CargaComprobantesCalculador

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/CargaComprobantesCalculador.cs`
- Propósito: liquida artículos con precios finales históricos, Currency de cuatro decimales y ajuste lineal de neto/IVA por renglón.
- Datos que usa: origen, cantidades y configuración de precios/precisión/alícuota general; FP consulta habilitación y `RobaIvaProforma`.
- Observaciones: conserva la conversión Currency del IVA después de multiplicar cantidad (el retorno unitario de `clsTotales.ImporteIVA` es Double); informa capacidades pendientes y no certifica ni habilita emisión fiscal.

### CargaComprobantesEdicionPrecios

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/CargaComprobantesEdicionPrecios.cs`
- Propósito: autoriza la edición manual de precio neto/descuento en FC directa y FP, y controla el porcentaje de línea y la rebaja efectiva combinada.
- Datos que usa: `TA_USUARIOS`, `VT_CLIENTES`, `V_TA_Cpra_Vta`, `V_TA_VENDEDORES`, claves `MaxDto`/`MaxDtoProforma` de `TA_CONFIGURACION` y referencia de lista resuelta en servidor.
- Observaciones: relee permisos y límites en preparación/grabación, sin excepción para administrador, sin modificar maestros ni admitir autorización por PIN. Se invoca desde el preparador y reutiliza validación/cálculo transaccional; errores técnicos se registran por la capa de aplicación central.

### CargaComprobantesActualizadorOrigen

- Tipo: Repository
- Ubicación: `src/AlfaCore/Services/CargaComprobantesActualizadorOrigen.cs`
- Propósito: actualiza los contadores del detalle de NP/RM con las reglas legacy dentro de la transacción provista por el llamador.
- Datos que usa: `V_MV_Cpte`, `V_MV_CpteInsumos`, `VT_V_MV_INSUMOS_SALDOSRM`, snapshot de origen y cantidades.
- Observaciones: no genera factura ni aplicación; requiere transacción y rollback ante cualquier fallo, sin conexión independiente.

### CargaComprobantesElectronicaVerificador

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/CargaComprobantesElectronicaVerificador.cs`
- Propósito: valida ambiente/punto de homologación, autentica WSAA y consulta los últimos números A/B/C sin solicitar CAE.
- Datos que usa: `IArcaConfigService`, `IWsaaClient`, `IWsfev1Client`, conexión autorizada del llamador.
- Observaciones: rechaza producción, endpoints ajenos a homologación y emisores de unidad con otro punto de venta.

### CargaComprobantesElectronicaEmisor

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/CargaComprobantesElectronicaEmisor.cs`
- Propósito: solicita y registra una autorización de prueba en homologación a partir de un origen validado, con identidad estable de operación.
- Datos que usa: calculador, cliente fiscal oficial, WSAA/WSFE y `ALFACORE_VENTAS_HOMO_PRUEBA`.
- Observaciones: no consume el origen ni genera el comprobante comercial por sí solo. Emite FC/NC/ND en homologación con el plan del coordinador; valida la factura asociada en ARCA. Concilia respuestas inciertas mediante FECompConsultar y comparación de solicitud completa, incluidos comprobantes asociados; nunca reenvía automáticamente.

### CargaComprobantesPlanificador

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/CargaComprobantesPlanificador.cs`
- Propósito: prepara el plan comercial y su snapshot para un NP/RM o carga directa FC/NC/ND/FP, con cuentas, vencimiento, período, talonario y efectos de stock.
- Datos que usa: repositorio, configuración central, cliente oficial, `V_TA_INPUT_VENTAS`, `MA_CUENTAS`, subdiarios y `MV_EJERCICIOS`.
- Observaciones: relee contexto dentro de la transacción final; rechaza capacidades no incorporadas y compara huellas antes de grabar.

### CargaComprobantesDirectaPreparador

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/CargaComprobantesDirectaPreparador.cs`
- Propósito: resuelve cliente, lista/clase y artículos de un borrador sin insertar pedidos/remitos auxiliares.
- Datos que usa: cliente oficial, configuración y resolutor de precios compartido, artículos y precios consultados en lote, unidades y depósitos.
- Observaciones: valida alcance y cantidades; rechaza circuitos especiales pendientes de portar. No permite sobreescribir precios del servidor.

### CargaComprobantesAsociadoPreparador

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/CargaComprobantesAsociadoPreparador.cs`
- Propósito: valida la factura asociada a NC/ND y prepara la referencia fiscal y el snapshot de sus datos/aplicaciones.
- Datos que usa: factura, artículos originales, aplicaciones previas y journals comerciales/fiscales de homologación.
- Observaciones: NC conserva precios, costo y equivalencias originales, controla cantidades acreditadas y rechaza renglones ambiguos; bloquea otras notas pendientes sobre la factura.

### CargaComprobantesDirectaModels

- Tipo: DTO
- Ubicación: `src/AlfaCore/Models/CargaComprobantesDirectaModels.cs`
- Propósito: transporta el borrador estable de FC/NC/ND/FP y sus artículos/cantidades.
- Datos que usa: GUID de borrador, tipo, factura asociada opcional, cliente, unidad, depósito y observaciones.
- Observaciones: los precios y cuentas se resuelven en el servidor; el GUID no representa un pedido/remito y evita duplicar el borrador.

### CargaComprobantesGrabador

- Tipo: Repository
- Ubicación: `src/AlfaCore/Services/CargaComprobantesGrabador.cs`
- Propósito: registra cabecera, artículos, stock, asiento con IVA, aplicación y autorización fiscal dentro de una única transacción del llamador.
- Datos que usa: plan, `V_MV_CPTE`, `V_MV_CPTEINSUMOS`, `V_MV_STOCK`, `MV_ASIENTOS`, `MV_APLICACION`, `V_MV_CPTE_ELECTRONICOS`, `V_TA_CPTE`.
- Observaciones: no llama a ARCA ni hace commit; numera asiento con bloqueo y exige balance cero; actualiza el siguiente número legacy. NC invierte el asiento/libro IVA; FP siempre genera asiento, omite el libro IVA y la fila electrónica.

### CargaComprobantesEmisionService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/CargaComprobantesEmisionService.cs`
- Propósito: coordina ensayo con rollback, confirmación del snapshot, solicitud de CAE y grabación comercial recuperable.
- Datos que usa: planificador, grabador, emisor electrónico, `ALFACORE_VENTAS_CARGA_OPERACION` y `ALFACORE_VENTAS_HOMO_PRUEBA`.
- Observaciones: solo homologación; no mantiene transacción SQL durante HTTP; conserva operación aprobada pendiente de grabación ante fallo local o cambio de sesión. FP asigna numeración local y confirma movimientos/journal en una sola transacción sin WSAA/CAE. Identifica cargas directas por borrador y serializa notas por factura asociada.

### CargaComprobantesGrabacionModels

- Tipo: DTO
- Ubicación: `src/AlfaCore/Models/CargaComprobantesGrabacionModels.cs`
- Propósito: transporta el plan comercial inmutable por operación y el resultado de grabación o recuperación.
- Datos que usa: origen, liquidación, cantidades, cuentas, huellas y datos de autorización.
- Observaciones: no contiene certificados, claves privadas ni tickets; el journal es operativo, no configuración paralela.

### ConfiguracionCargaComprobantesService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ConfiguracionCargaComprobantesService.cs`
- Propósito: consulta y edición acotada de parámetros compartidos de ventas en la base activa, con referencia al inventario VB6.
- Datos que usa: `TA_CONFIGURACION` (TABLE), `TA_USUARIOS` (TABLE), `IAppEventService`, sesión y usuario autorizados; CSV técnico embebido.
- Observaciones: solo administrador central puede guardar; claves permitidas, validación, control de versión, transacción y auditoría; inventario legacy sin valores sensibles. `USAPROFORMA` y `UsaFacturaProforma` se conservan como claves diferentes.

## Reportes comerciales

### ReporteComercialService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ReporteComercialService.cs`
- Propósito: resumen, detalle y cuenta corriente de compras/ventas con filtros y paginación.
- Datos que usa: `Libro_ComprasConFP` (VIEW), `Libro_VentasConFP` (VIEW), `MV_ASIENTOS` (TABLE), `VT_CLIENTES` (VIEW), `VT_PROVEEDORES` (VIEW), `TA_TAREAS` (TABLE), `ALFACORE_TAREAS_WEB` (TABLE), sesión, permisos e `IAppEventService`.
- Observaciones: Dapper; sin conexión de respaldo; verifica tenant antes/después de leer y registra errores en AUX_ERR. Usa campos fiscales signados existentes; no vuelve a invertir NC. Cuenta corriente limitada a cuentas comerciales y movimiento neto del período.

### ReporteComprasService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ReporteComprasService.cs`
- Propósito: conservar el contrato de compras delegando en el servicio compartido.
- Datos que usa: `ReporteComercialService`, DTO existentes de reportes.
- Observaciones: elimina las consultas a columnas inexistentes y el acceso sin sesión mediante conexión global.

### ReporteComercialPanel

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Shared/ReporteComercialPanel.razor`
- Propósito: interfaz compartida de ambos reportes, Smart Search, pestañas, indicadores, tablas, paginación, Excel y PDF.
- Datos que usa: `ReporteComercialService`, `ReporteComprasExcelExporter`, PageHeader y contexto de ruta/sesión.
- Observaciones: encabezado AlfaDesign y filtros aplicados independientes del borrador; descarta lecturas/descargas al cambiar base y conserva rutas SaaS en el visor.

### ReporteVentas

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/ReporteVentas.razor`
- Propósito: acceso a Reporte de Ventas dentro del módulo Ventas.
- Datos que usa: `ReporteComercialPanel` en modo ventas.
- Observaciones: ruta `/ventas/reportes`, prefijo SaaS y clave nueva `D60RPTWEB`; menú instalado mediante actualización idempotente.

### ReporteComprasExcelExporter

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ReporteComprasExcelExporter.cs`
- Propósito: exportación de las tres vistas de compras/ventas con títulos y columnas según el área.
- Datos que usa: DTO de reportes comerciales, ClosedXML.
- Observaciones: nombre histórico preservado por compatibilidad; el panel exporta todos los registros filtrados desde el circuito autorizado, sin navegar a una descarga fuera del contexto activo.

### CentralMcpService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/CentralMcpService.cs` (+ `src/AlfaCore.Mcp/Auth/ClaveBaseMcp.cs`, compartido con el MCP)
- Propósito: desde `/admin` (Clientes), habilitar una base para las consultas con IA (servidor MCP) y decidir qué usuarios consultan qué bases.
- Datos que usa: `ALFA_CENTRAL.MCP_BASE`, `MCP_ACCESO`, `MCP_REFRESH_TOKEN`, `bases`, `users` (script `2026-11-27-042__alfa_central_mcp_multibase.sql`); en la base del cliente, el esquema `dir` (`2026-11-27-040`).
- Observaciones: habilitar crea con el usuario SQL registrado para la base un login propio `mcp_ro_<idbase>` (clave aleatoria, permisos del script `005`: solo `SELECT` sobre `dir` e `INSERT` en `IA_LOG_CONSULTAS`), verifica que no lea tablas y guarda la clave cifrada (`ClaveBaseMcp`): con la **llave común** `ALFACORE_LLAVE_COMUN` si el servidor la tiene (AES-256-GCM, "aes:", la leen todos los servidores con la misma llave) y si no con DPAPI de la máquina ("dpapi:", solo la lee el servidor donde se habilitó). Las "dpapi:" existentes se siguen leyendo; `PasarALlaveComunAsync` (botón "Pasar a la llave común" en Administrar; también lo corre solo `McpLlaveComunHostedService` al arrancar un servidor con la llave) las vuelve a cifrar con la llave sin tocar logins ni tokens. Ver `docs/CONFIGURACION_GLOBAL.md` → Llave común de los servidores. La invitación usa `RegistroPublico:Email*` y la URL `Mcp:UrlPublica`.

## Venta online

### SolicitudBajaService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/SolicitudBajaService.cs` (+ `CentralSolicitudesBajaSchema.cs`, página `Components/Pages/BotonBaja.razor`)
- Propósito: botón de baja y botón de arrepentimiento de la web pública (`/baja`, `/arrepentimiento`): registra el pedido con un código de trámite, se lo manda al cliente por email y avisa a ALFA NET.
- Datos que usa: `ALFA_CENTRAL.dbo.SOLICITUD_BAJA_WEB` (la crea sola la primera vez; script `2026-11-30-001__alfa_central_solicitudes_baja.sql`), `VentaOnline:EmailAvisosBaja`, cuenta `RegistroPublico:Email*`.
- Observaciones: no da de baja nada automáticamente; el pedido se procesa a mano y se marca `Estado`. Máximo 5 pedidos por IP por hora y campo trampa contra robots. Ver `docs/modulos/venta-online.md`.

### VentaDemoAdminService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/VentaDemoAdminService.cs` (+ `CentralVentaDemosSchema.cs`, `VentaDemoResetHostedService.cs`, página `Components/Pages/AdminDemos.razor`)
- Propósito: crear y mantener las bases de demostración de la página de venta (Administrar → Demos): alta central, base desde la plantilla, módulos, permisos limitados, backup dorado y vuelta a cero nocturna.
- Datos que usa: `ALFA_CENTRAL.VentaDemos`, `Clientes`, `users`, `bases`, `ClienteModulos`; en la base demo `ALFACORE_TAREAS_WEB`, `ALFACORE_MENU_WEB`, `TA_CONFIGURACION` (`VENTA_DEMO`, `EMAIL_*`, `TPV_COMPROBANTE_DEFAULT`, `USAPROFORMA`, `USAFACTURAPROFORMA`, `NOFACTURAVENCIDOS`); `IIaConsumoService.SaveTopeAsync` (tope de IA del cliente demo); `IActualizacionesService` (pendientes y salteadas después de crear o restaurar); corre fechas de tickets y partes de horas al día después de restaurar (`CorrerFechasAsync`, `VentaDemo:CorrerFechasTablas`); configuración `RegistroPublico:BackupTemplatePath`, `VentaDemo:*`.
- Observaciones: reusa `ICentralProvisioningService` (mismo aprovisionamiento que el registro público) sin alta oficial en ALFANET2007. El reset nocturno reserva cada demo con un UPDATE atómico para que dos servidores no restauren a la vez.

### CorreoSalienteService.EsBaseDemoAsync

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/CorreoSalienteService.cs`
- Propósito: saber si la base activa es una demo de venta (`TA_CONFIGURACION.VENTA_DEMO = SI`) para no mandar emails reales desde ahí.
- Datos que usa: `TA_CONFIGURACION` de la base.
- Observaciones: lo usan `ResolverAsync` y el envío de comprobantes del punto de venta; el mensaje para el usuario es `MensajeDemo`.

### CorreoSalienteService.CuentaAlfaNet

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/CorreoSalienteService.cs`
- Propósito: cuenta de envío propia de ALFA NET para mails que no salen de la base de un cliente (web pública); se usa con `EnviarAsync`.
- Datos que usa: appsettings `RegistroPublico:EmailServer/EmailPort/EmailAccount/EmailPassword/EmailSsl`.
- Observaciones: devuelve null si el servidor no la tiene configurada. No suma al tope mensual de respaldo, que es por base.

## Actualizaciones de base de datos

### ActualizacionesService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ActualizacionesService.cs`
- Propósito: descubrir scripts, validar versiones y coordinar panel, historial y ejecución de actualizaciones de la base activa.
- Datos que usa: `TA_CONFIGURACION` (TABLE), `AUX_ACTUALIZACION_HIST` (TABLE creada/verificada por el servicio), archivos SQL, `IAppEventService`, motor SQL y estado de ejecución.
- Observaciones: rechaza versiones duplicadas y las registra en AUX_ERR; solo ignora alias antiguos explícitos si existe la nueva copia con idéntico SQL. Incidencia y límites en `docs/gestion/actualizaciones-colision-versiones-2026-10-15.md`. Corre cada script bajo `LegacyTablesUpdateGuard` (sobre copias de `TA_MENU` / `TA_TAREAS`).

### LegacyTablesUpdateGuard

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/LegacyTablesUpdateGuard.cs`
- Propósito: mientras corren los scripts de `App_Data/updates`, aísla `TA_MENU` y `TA_TAREAS` (menú y permisos del legacy VB6): las copia a `ALFACORE_SANDBOX_TA_MENU` / `ALFACORE_SANDBOX_TA_TAREAS` y `Rewrite` cambia en cada lote las referencias a esas tablas por las copias. Las reales solo se leen (para copiar y comparar), nunca se escriben. Los permisos que un script quiera dar en `TA_TAREAS` los pasa a `ALFACORE_TAREAS_WEB`, solo a usuarios con permisos web explícitos.
- Datos que usa: `TA_MENU`, `TA_TAREAS` (solo lectura), `ALFACORE_SANDBOX_TA_MENU`, `ALFACORE_SANDBOX_TA_TAREAS` (se crean y borran en cada tanda), `ALFACORE_TAREAS_WEB`; una tabla temporal de la sesión.
- Observaciones: helper interno que usan `ActualizacionesService` y `CentralProvisioningService`. Al terminar la tanda pasa los permisos a `ALFACORE_TAREAS_WEB` y borra las copias; el resumen queda en la auditoría (`Actualizaciones` / `ProtegerLegacy`). Regla en AGENTS.md ("Menú y permisos web independientes del legacy").

## Stored Procedures usados

### ConciliacionExtractoImportacion

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ConciliacionExtractoImportacion.cs`
- Propósito: guarda un extracto ya leído, omite duplicados, clasifica y propone coincidencias, sin depender de la sesión web.
- Datos que usa: `MA_CUENTAS`, `TA_CONFIGURACION` y tablas `BK_` de conciliación.
- Observaciones: la usan `ConciliacionBancariaService.ImportarAsync` y `src/AlfaCore.ImportadorExtractos`. No confirma la transacción ni genera cobranzas o asientos.

### CobranzasPagosTools

- Tipo: Service
- Ubicación: `src/AlfaCore.Dir/Tools/CobranzasPagosTools.cs`
- Propósito: herramientas `cobranzas` y `pagos` de las consultas con IA (MCP y AlfaCore), por período, medio y contraparte.
- Datos que usa: `dir.vw_CobranzasPagos` (update 2026-12-16-040) y `dir.vw_ExtractoBancario`.
- Observaciones: solo lectura. Los movimientos del banco sin registrar se informan aparte y no se suman.

### ConciliacionTarjetasService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ConciliacionTarjetasService.cs`
- Propósito: importar liquidaciones con documento original y conciliar tarjetas presentadas con auditoría y reversión.
- Datos que usa: `MV_ASIENTOS` (TABLE oficial), `MA_CUENTAS`, `TA_USUARIOS`, `TA_CONFIGURACION`, auxiliares nuevos `TJ_Importacion`, `TJ_Detalle`, `TJ_Vinculo`, `TJ_VinculoDetalle`, `TJ_VinculoAlfa`.
- Observaciones: permiso D75-TARJETAS-IA, validación por unidad/base, originales SHA-256 y transacciones sin registrar LT ni modificar contabilidad. `ConciliacionTarjetasService.Cuenta.cs` corrige cuentas solo sin historial, verifica duplicados, recalcula huellas y conserva original/auditoría; `ConciliacionTarjetasService.Ia.cs` agrega propuestas asistidas usando el transporte IA existente y `TarjetasIaPropuestas`, con revisión individual y revalidación al confirmar; contrato en `docs/modulos/conciliacion-tarjetas.md`.

### TarjetasPdfLector

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/TarjetasPdfLector.cs`
- Propósito: leer resúmenes mensuales Nación, Patagonia e Hipotecario conservando importes, anulaciones y precisión cupón/lote.
- Datos que usa: PDF original en memoria, Python/pypdf y lector local distribuido.
- Observaciones: stdin/stdout sin archivos temporales ni llamadas a IA, firma/tamaño/páginas/tiempo controlados; diferencias de detalle bloquean confirmar.

### ConciliacionTarjetas

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/ConciliacionTarjetas.razor`
- Propósito: importar documentos testigo y revisar tarjetas presentadas contra liquidaciones.
- Datos que usa: `ConciliacionTarjetasService`, filtros de sucursal/fechas/estado, selección N:M y `TarjetasPropuestas`.
- Observaciones: shell AlfaDesign, ayuda contextual, encabezados fijos y 50 filas por lista; confirmación explícita y diálogos sin cierre por backdrop.

No se identificaron stored procedures invocados directamente desde el código actual de `src/AlfaCore`. La búsqueda realizada sobre `.cs` y `.razor` no mostró usos de `EXEC`, `EXECUTE` ni llamadas concretas a objetos `sp_`.

### MenuService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/MenuService.cs`
- Propósito: construye el árbol dinámico de navegación web desde `ALFACORE_MENU_WEB` (padre, nombre, ruta, orden) y los permisos de `ALFACORE_TAREAS_WEB`; no lee `TA_MENU`.
- Datos que usa: `ALFACORE_MENU_WEB`, `IActualizacionesService`, `IPermissionService` (`ALFACORE_TAREAS_WEB`)
- Observaciones: intenta auto-reparar el shell web ejecutando actualizaciones pendientes si faltan tablas o mapeos; centraliza módulos, secciones, nodos y búsqueda del menú.

### CierreCajaService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/CierreCajaService.cs`
- Propósito: consulta propia del cierre de caja por fecha, caja y opciones, con paginación SQL y totales generales por sección.
- Datos que usa: `MV_ASIENTOS`, `V_Ta_Cajas`, `V_MV_CierreCaja`, `MV_APLICACION`, vistas de consolidado, transferencias, cobranzas y ventas.
- Observaciones: no llama a AlfaWeb/wsAlfa ni modifica estadísticas; documentado en `docs/modulos/CIERRE_CAJA.md`.

### CierreCajaExportService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/CierreCajaExportService.cs`
- Propósito: genera el cierre de caja completo en Excel y lo adjunta a envíos de email.
- Datos que usa: `ICierreCajaService`, `IConfiguracionGeneralService`, `IAppEventService`, ClosedXML.
- Observaciones: conserva filtros y totales sin paginación; WhatsApp reutiliza `IConversacionesService.UploadAttachmentAsync` desde la pantalla.

### CompraVisorExportador

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/CompraVisorExportador.cs`
- Propósito: columnas de «Ver comprobantes» de compras (tabla, orden en SQL, Excel y HTML para PDF) definidas en un solo lugar.
- Datos que usa: `CompraConsultaFila`, ClosedXML.
- Observaciones: el `ORDER BY` sale solo de la lista de columnas; la consulta es `CompraCargaService.ConsultarComprasAsync(CompraConsultaFiltro)`.

### ControlArcaPercepciones

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/ControlArcaPercepciones.cs`
- Propósito: lee los archivos de Mis Retenciones (IVA) y percepciones de ARBA (IIBB) y reparte los Otros tributos de cada comprobante de Mis Comprobantes.
- Datos que usa: los archivos subidos, guardados por CUIT y mes en la carpeta ARCA de la base; no consulta ni graba la base.
- Observaciones: `Cruzar` completa solo cuando lo informado cierra con el total; cada agente rellena distinto punto de venta y número, se reconocen con cualquier relleno de ceros.

### PedidoSectorService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/PedidoSectorService.cs`
- Propósito: comandas por sector y cierre de cada sector de una nota de pedido con bultos y ubicación; reunión de bultos (F9). Cuando todos los sectores terminan, el pedido pasa a Listo.
- Datos que usa: `IPedidosTableroService` (pedidos, líneas, sectores y estado), `PROD_PEDIDO_SECTOR`, `TA_CONFIGURACION` (`PROD_HORA_CORTE_TURNO`).
- Observaciones: update `2026-12-17-100`; menú web `D60-PEDSECTOR`; la regla de acceso se comparte con el tablero (`PedidosTableroService.TieneAccesoMenuAsync`).

### PedidoSectorCalculo

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/PedidoSectorCalculo.cs`
- Propósito: reglas puras de comandas y cierre: texto del QR y su lectura, turno por hora de entrega, validación del cierre y agrupación de líneas por sector.
- Datos que usa: ninguno (sin acceso a datos).
- Observaciones: probado en `tests/AlfaCore.Tests/PedidoSectorCalculoTests.cs`.

### PedidoComandaHtml

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/PedidoComandaHtml.cs`
- Propósito: tickets de 80 mm de la comanda por sector (con QR) y de la hoja de reunión de bultos (F9); se imprimen con `alfaPosSalon.printHtml`.
- Datos que usa: ninguno (recibe los datos ya cargados).
- Observaciones: el QR trae `ALFACORE|NP|<pedido>|<sector>` (ver `PedidoSectorCalculo.TextoQr`).

### VentasPedidosSectores

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Pages/VentasPedidosSectores.razor`
- Propósito: pestañas Comandas, Cierre por sector y Reunión de bultos (F9), con filtros de fecha, turno y sector.
- Datos que usa: `IPedidoSectorService`.
- Observaciones: ruta `/ventas/pedidos/sectores`; el QR se lee con lector tipo teclado, con la cámara (`wwwroot/js/qr-camara.js`, BarcodeDetector o jsQR) o desde una foto; también se puede tipear el número. La cámara exige https.

### PedidoInternoCalculo

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/PedidoInternoCalculo.cs`
- Propósito: calcula los pedidos internos entre sectores de una nota de pedido (qué sector le prepara qué a otro según las fórmulas, con packs y unidades), agrupa por ruta y arma el motivo por el que un sector no puede cerrar.
- Datos que usa: ninguno (sin acceso a datos).
- Observaciones: el estado (enviado/recibido) se guarda desde `PedidoSectorService` en `PROD_PEDIDO_INTERNO` (update `2026-12-17-101`); probado en `tests/AlfaCore.Tests/PedidoInternoCalculoTests.cs`.

### AsistenciaRemotaService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/AsistenciaRemotaService.cs`
- Propósito: Tickets > Asistencia remota: equipos de cada cliente (IDs de AnyDesk/TeamViewer/RustDesk, Escritorio remoto, notas, servidor principal), historial de OT por equipo, claves cifradas, credenciales adicionales y registro de quién se conectó o vio una clave.
- Datos que usa: `TA_CONFIGURACION` (`CONN_`, `CONNTEXT_`, `CONNTEXTRTF_`, `<cuenta>_NOMBRESERVER`, `RUTA_DOCUMENTOS_`, compartidos con la Mesa de Ayuda VB6), `VT_CLIENTES`, `V_MV_CPTE`/`V_MV_CPTETAREAS`/`V_MV_STATUS` (OT con MATRICULA = equipo), `ASIS_CREDENCIALES`, `ASIS_CONEXIONES_LOG` (update `2026-12-30-001`).
- Observaciones: graba con UPDLOCK sobre las filas del cliente. `ASISREM_CLAVES_SOLO_CIFRADAS = 1` deja de escribir las claves en texto plano en `CONN_` (activar cuando el VB6 las lea desde AlfaCore). Permisos `D010185-WEB-ASISREM-CLAVES` y `D010185-WEB-ASISREM-ADMIN`.

### AsistenciaRemotaFormatoLegacy

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/AsistenciaRemotaFormatoLegacy.cs`
- Propósito: lee y escribe el formato de conexiones de la Mesa de Ayuda VB6 (`nombre¦team;clave¦any;clave¦rust;clave¦ip;`, notas separadas por Chr(254)) y pasa texto plano a RTF legible por el RichTextBox del VB6.
- Datos que usa: ninguno (sin acceso a datos).
- Observaciones: probado en `tests/AlfaCore.Tests/AsistenciaRemotaFormatoLegacyTests.cs`.

### AsistenciaRemotaCifrado

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/AsistenciaRemotaCifrado.cs`
- Propósito: cifra y descifra claves con el key ring persistente de AlfaCore (Data Protection, propósito `AlfaCore.AsistenciaRemota.Credenciales.v1`); `DataProtectionEstado.LlavesPersistentes` bloquea el cifrado si las llaves quedaron en memoria.
- Datos que usa: ninguno.
- Observaciones: las llaves están en `App_Data/DataProtectionKeys` protegidas con DPAPI de la máquina: si se muda AlfaCore de servidor, las claves cifradas no se pueden leer (se vuelven a cifrar desde el formato VB6 mientras exista).

### AsistenciaRemotaConector

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/AsistenciaRemotaConector.cs`
- Propósito: conectarse a un equipo desde cualquier pantalla: pide la clave (registrada), la copia al portapapeles y abre AnyDesk/RustDesk/TeamViewer por su link; arma el .rdp y la ruta `/tickets/asistencia-remota?cliente=&equipo=&ticket=`.
- Datos que usa: `IAsistenciaRemotaService`.
- Observaciones: lo usan `TicketsAsistenciaRemota` y `AsistenciaRemotaEquiposPanel`. La clave nunca va dentro del link.

### AsistenciaRemotaEquiposPanel

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Shared/AsistenciaRemotaEquiposPanel.razor`
- Propósito: tarjeta «Equipos» del cliente con botones para conectarse y notas, y formulario para guardar un ID de AnyDesk recibido por chat en un equipo existente o nuevo.
- Datos que usa: `IAsistenciaRemotaService`, `AsistenciaRemotaConector`, `IPermissionService`.
- Observaciones: en el panel derecho de Conversaciones; no se muestra sin la opción `D010185-WEB-TICKETS-ASISREM` ni si el cliente no tiene equipos.

### AsistenciaRemotaBasesService

- Tipo: Service
- Ubicación: `src/AlfaCore/Services/AsistenciaRemotaBasesService.cs`
- Propósito: bases SQL del cliente para conectarse (servidor, base, usuario; la clave aparte, con permiso y registrada), base principal y estado del túnel WireGuard.
- Datos que usa: `ALFA_CENTRAL.dbo.bases`, `ALFA_CENTRAL.dbo.WG_CLIENTES_ESTADO`, `ASIS_BASE_PRINCIPAL`, `ASIS_CONEXIONES_LOG`.
- Observaciones: solo desde la base de ALFA NET (`EsBaseAlfaNet`); los estáticos `LeerBasesAsync`/`LeerClaveAsync` los usa `POST /api/soporte/conexion` (tickets.py conexion / sqlcmd). Reglas puras en `AsistenciaRemotaBasesReglas` (IP, WireGuard, principal).

### AsistenciaRemotaBasesCard

- Tipo: Page
- Ubicación: `src/AlfaCore/Components/Shared/AsistenciaRemotaBasesCard.razor`
- Propósito: tarjeta «Bases del cliente» con copiar servidor/base/usuario, ver/copiar clave, túnel y Marcar principal; versión compacta para Conversaciones.
- Datos que usa: `IAsistenciaRemotaBasesService`, `AsistenciaRemotaConector`, `IPermissionService`.
- Observaciones: no se muestra fuera de la base de ALFA NET, sin la opción `D010185-WEB-TICKETS-ASISREM` ni si el cliente no tiene bases.
