# Auditoría integral — Proyecto La Nueva

Fecha de auditoría: 28/11/2026  
Última actualización de implementación: 28/11/2026 — Bloque 1, cierre comercial.
Documento funcional auditado: `La_Nueva_Alfa_Gestion_Integral_Pedidos.pdf`, versión 1.0, 13/11/2026, 5 páginas.

## 1. Resumen ejecutivo

El proyecto no está listo para homologación ni entrega. Existe una base real para la etapa A: el POS trabaja sobre la NP comercial de Alfa Gestión, permite alta y consulta, conserva datos de contacto/entrega y tiene un circuito implementado para anticipos `CBCT`, relación `PRVENTA`, compatibilidad con `Cob.NP`, aplicaciones y facturación desde la NP. También existe edición gráfica de la NP y un monitor `MOSTRADOR_PRODUCCION` de consulta.

El límite decisivo es que el monitor de producción de AlfaCore es solo lectura. La revisión adicional del código fuente real de Alfa Gestión confirma que existen rutinas legacy reutilizables para F9, estados generales, reparto, impresión, anticipos y actualización de cantidades preparadas, pero no se identificó en el proyecto auditado una rutina VB6 que implemente el circuito requerido de preparación por sector con inicio, finalización, cantidades, paquetes y ubicaciones. Por lo tanto las etapas C y D no pueden considerarse implementadas aunque existan campos legacy y botones de consulta/impresión.

La edición actual conserva la identidad de la NP, registra una acción de modificación y ahora crea un historial propio con detalle de diferencias y leyenda `MODIFICACIÓN N.º N`. La combinación edición + nuevo anticipo queda protegida porque los procedimientos legacy de CBCT confirman su propia transacción; debe registrarse el anticipo en una operación separada hasta contar con un procedimiento atómico compatible. La homologación financiera y la captura de cambios hechos desde VB6 siguen pendientes.

Se auditó además el proyecto VB6 real `C:\NETSISTEMAS\SISTEMAS\NwSistemas\NMC_CONT_DEV\V_MV_ventaspdvg.vbp` y los `.frm`, `.bas` y `.cls` referenciados en ese directorio. La fuente VB6 aporta lógica reutilizable, pero también confirma que preparación, paquetes y entrega de La Nueva no deben inferirse únicamente por la existencia de campos legacy. No se ejecutaron operaciones financieras ni escrituras en base.

## 2. Alcance, método y estado del repositorio

Se revisaron:

- las cinco páginas completas del PDF;
- `AGENTS.md`, `docs/CODEX_RULES.md`, `docs/DATABASE_OBJETOS_SQL_PRIORITARIOS.md`, `docs/CONFIGURACION_GLOBAL.md`, `docs/ui/alfadesign-module-guide.md` y documentación La Nueva existente;
- AlfaCore: páginas Razor, modelos, servicios, SQL de actualización, dumps/referencias y pruebas;
- Git: rama `main`, últimos commits y cambios locales;
- proyecto VB6 real y archivos referenciados fuera de `C:\dev`, en especial `V_mv_vtaPDVG.frm`, `V_mv_vta.frm`, `VtaTotPDV.frm`, `FrmMonitorPedidos.frm`, `ModStatusPedidos.bas`, `cnStuffContable.bas`, `ModImprimeEnComandera.bas` y `em_V_mv_vta_npfp.frm`.

Estado Git observado:

- rama: `main`;
- último commit: `3e22e38e` — `Mejorar consulta y edición de notas de pedido`;
- cambios locales pendientes en `VentasPuntoVenta.razor`, `PuntoVentaAnticiposModels.cs`, `ComprobanteAcciones.cs`, `IPuntoVentaAnticiposService.cs`, `PuntoVentaAnticiposService.cs` y `PuntoVentaService.cs`;
- esos cambios fueron auditados como estado actual y no fueron modificados.

Verificaciones realizadas:

- `python tools/catalogo/check_catalogo.py`: OK, 145 rutinas relevadas, 0 advertencias, 0 errores;
- `git diff --check`: sin errores de whitespace;
- no se accedió a una base productiva ni se ejecutaron scripts de modificación;
- las pruebas de producción son condicionales a `ALFACORE_TEST_PROD_SQL` y no se consideraron evidencia de ejecución real en este entorno.

## 3. Criterio de clasificación

`COMPLETO` exige evidencia de código y prueba funcional/SQL suficiente. `IMPLEMENTADO SIN VALIDAR` exige implementación real pero sin homologación funcional. `PARCIAL` indica cobertura incompleta. `CON ERRORES` indica una desviación o riesgo concreto. `PENDIENTE` indica ausencia de desarrollo. `BLOQUEADO` requiere una decisión o insumo no disponible. `EVOLUCIÓN POSTERIOR` pertenece a la etapa E.

## 4. Evidencia principal

| Ref. | Evidencia comprobada |
|---|---|
| E1 | `src/AlfaCore/Components/Pages/VentasPuntoVenta.razor:11423-12005`: consulta de NP, monitor, edición desde listado, facturación, impresión comercial y ticket de producción. El texto del monitor dice explícitamente “Solo lectura”. |
| E2 | `src/AlfaCore/Services/PuntoVentaService.cs:831-945`: edición de NP dentro de transacción, conserva ID/número, actualiza cabecera, borra/recrea renglones y registra `ComprobanteAcciones.Modificacion`. Rechaza NP anulada/finalizada/bloqueada, preparada o ya aplicada. |
| E3 | `src/AlfaCore/Services/PuntoVentaService.cs:2543-2647`: creación de anticipo `CBCT`, `PRVENTA`, resumen `SEÑA/SALDO`, normalización y acción en `V_MV_CPTEACCIONES`. |
| E4 | `src/AlfaCore/Services/PuntoVentaAnticiposService.cs:1-605` y `PuntoVentaAnticiposModels.cs:6-247`: búsqueda, cobros relacionados por `PRVENTA`/`Cob.NP`, `MV_APLICACION`, disponibles, conflictos y estados de verificación. |
| E5 | `src/AlfaCore/Services/PuntoVentaService.cs:1999-2038`: la facturación actualiza `CANTIDADPREPARADA` y registra aplicación; no es un flujo de preparación por sector. |
| E6 | `docs/gestion/mostrador-produccion-decision-tecnica.md:5-55`: decisión explícita de lectura solamente; no se escribe `MV_PREPARACION`, `MV_PREPARACION_DETALLES`, `V_MV_CpteInsumos` ni `EntregadoMostrador` desde el monitor. |
| E7 | `api/python/stores/db_create.sql:5202-5256`, `10554-10590`, `10757-10777`, `10854-10910`: existen estructuras legacy para preparación, cabecera NP, acciones y renglones, pero no hay sector, paquete, ubicación ni versión de pedido. |
| E8 | `tests/AlfaCore.Tests/PuntoVentaAnticiposTests.cs`: pruebas unitarias de cálculo/clasificación de anticipos; `ProduccionSoloLecturaTests.cs` solo ejecuta contra una base si se configura explícitamente; no hay pruebas del recorrido completo La Nueva. |
| E9 | `src/AlfaCore/Services/PuntoVentaConfigService.cs:182-307`, `PuntoVentaModels.cs:153`: configuración `RelacionaCBaNP` y `GOUR_TOPVTAS`; `VentasPuntoVenta.razor` conserva modos, rubros, teclado, pagos e impresión del POS. |
| E10 | `V_MV_ventaspdvg.vbp`, `V_mv_vtaPDVG.frm:3797-3834, 6976-7344`: F9 reutiliza el handler de carga de comprobantes y aplica la regla legacy de facturar NP preparadas cuando `FacturaNPPreparadas` está activa. |
| E11 | `V_mv_vtaPDVG.frm:13478-13545`: la modificación conserva el número original, bloquea NP ya preparada o aplicada y no crea snapshots/versiones; `V_MV_CpteAcciones` no reemplaza ese historial. |
| E12 | `V_mv_vtaPDVG.frm:11882-11888`, `VtaTotPDV.frm:3235-3249`: el legacy relaciona el cobro `CBCT` con la NP mediante `PRVENTA` y recupera los anticipos para la facturación; `em_V_mv_vta_npfp.frm:8886-8922` y `cnStuffContable.bas:703` contienen el camino de impresión del comprobante y del recibo. |
| E13 | `V_mv_vta.frm:12527-12575`, `V_mv_vtaPDVG.frm:10206-10225`: `CANTIDADPREPARADA`, `CANTIDADPREPARADAUD` y `EntregadoMostrador` se actualizan en la aplicación/facturación y reversión; no se encontró allí una rutina completa de preparación por empleado/sector. |
| E14 | `ModStatusPedidos.bas:5-47`, `FrmMonitorPedidos.frm:912-1019, 1370-1409, 1546-1822`: hay historial genérico de estados, entrega take-away y rutas de reparto (`V_MV_RutaDelivery`, `V_MV_RutaDeliveryDet`), reutilizables como referencia, no como modelo completo de paquetes y consolidación. |
| E15 | `V_mv_vtaPDVG.frm:3427-3489` y `PuntoVentaConfigService.cs:79-94, 182-307`: rubros, familias y `GOUR_TOPVTAS` son reutilizables para el catálogo; no equivalen a sectores productivos por renglón. |

## 5. Matriz completa de requerimientos

| ID | Página PDF | Requerimiento | Etapa | Estado | Evidencia | Qué falta | Prioridad | Esfuerzo |
|---|---:|---|---|---|---|---|---|---|
| A-01 | 1 §1 | Fuente común de pedidos, cobros, estados y entregas | A-D | PARCIAL | E1, E3, E4; NP comercial compartida | Modelo operativo único para preparación, paquetes, consolidación y entrega | Crítica | L |
| A-02 | 1 §1 | NP desde Alfa comercial y posteriormente Alfa Web | A-B | PARCIAL | E1, E2; existen portal/catálogo, pero no alta web La Nueva | Alta web con mismos campos y numeración comercial | Alta | L |
| A-03 | 1 §1 | Uso táctil y móvil sin depender del papel | A-C | IMPLEMENTADO SIN VALIDAR | POS responsive y monitor consultivo | Prueba real en tablet/celular y operaciones móviles de producción | Alta | M |
| A-04 | 1 §2 | Recorrido completo alta → anticipo → impresión → producción → embalaje → F9 → entrega | A-D | PARCIAL | Alta/consulta/facturación existentes; faltan C-D | Implementar estados y operaciones faltantes | Crítica | XL |
| A-05 | 1 §3 | Nombre y apellido | A | IMPLEMENTADO SIN VALIDAR | E2, `PuntoVentaService.cs:892-911` | Homologación con casos reales | Media | S |
| A-06 | 1 §3 | Teléfono | A | IMPLEMENTADO SIN VALIDAR | E2, E4 | Validar impresión y búsqueda | Media | S |
| A-07 | 1 §3 | Fecha de creación | A | IMPLEMENTADO SIN VALIDAR | `V_MV_CPTE.FECHA`, E4 | Prueba con VB6 | Media | S |
| A-08 | 1 §3 | Fecha y hora de entrega | A | PARCIAL | E2 guarda `FECHAENTREGA`; UI combina fecha/hora | Confirmar persistencia y formato en todos los reportes | Alta | S |
| A-09 | 1 §3 | Retiro o envío y dirección | A | PARCIAL | E2 conserva domicilio/localidad condicionales | Campo/modalidad explícita y reglas de entrega | Alta | M |
| A-10 | 1 §3 | Observación general | A | IMPLEMENTADO SIN VALIDAR | E2 `OBSERVACIONES` | Homologar límite y preservación | Media | S |
| A-11 | 1 §3 | Cliente habitual o eventual | A | PARCIAL | POS soporta cuenta/consumidor final | Validar datos eventuales específicos del encargo | Media | M |
| A-12 | 1 §3 | Búsqueda por teléfono, apellido o número | A | IMPLEMENTADO SIN VALIDAR | E4 consulta `IDCOMPROBANTE`, `NOMBRE`, `TELEFONO` | Prueba funcional | Alta | S |
| A-13 | 1 §3 | Artículo, cantidad y precio final por renglón | A | IMPLEMENTADO SIN VALIDAR | E1/E2, `V_MV_CPTEINSUMOS` | Homologar IVA incluido en ticket | Alta | S |
| A-14 | 1 §3 | Sector asignado por renglón | C | PENDIENTE | No hay campo sector en estructuras ni servicio La Nueva | Definir catálogo y relación línea-sector | Crítica | L |
| A-15 | 1 §3 | Observación particular por artículo | A | IMPLEMENTADO SIN VALIDAR | `PuntoVentaService.cs:2445`, `V_MV_CPTEINSUMOS.OBSERVACIONES` | Prueba de edición/impresión | Alta | S |
| A-16 | 1 §3 | Artículo de producción distinto del comercial | C | PENDIENTE | No hay modelo de sustitución/transformación para NP | Diseñar relación comercial-producción compatible | Crítica | XL |
| A-17 | 2 §4 | Vincular anticipo desde cobro y reconocerlo al facturar | A | PARCIAL / CON ERRORES | E3/E4; F9 ahora recupera cobranzas disponibles y la aplicación valida saldo e idempotencia | Homologar caso $36.000/$1.000 → $108.000/$107.000 y corregir fallos remanentes | Crítica | L |
| A-18 | 2 §4 | Conservar cobranza al modificar mercadería/total | A | IMPLEMENTADO SIN VALIDAR | La edición conserva las cobranzas existentes y actualiza resumen; se bloquea agregar anticipo en la misma operación por límite transaccional del SP legacy | Ejecutar prueba financiera y habilitar combinación solo con procedimiento atómico compatible | Crítica | M |
| A-19 | 2 §4 | Modificación gráfica sin perder fecha/hora | A | IMPLEMENTADO SIN VALIDAR | E1/E2 | Validación visual y legacy | Alta | M |
| A-20 | 2 §4 | Ticket con emisión, entrega, teléfono, cantidades, IVA incluido, total, señas y saldo | A | PARCIAL | E1; render actual y ticket de producción | Reporte comercial específico y prueba térmica | Crítica | L |
| A-21 | 2 §4 | Impresión desde Logística y menú gráfico | A | PARCIAL | VB6 tiene `ImprimirComprobante`/comandera y AlfaCore imprime desde el menú gráfico; no está integrada la NP de La Nueva desde Logística | Integrar acción/reimpresión en ambos accesos y homologar impresora | Alta | M |
| A-22 | 2 §5 | Número correlativo, único, inalterable y no reutilizable | A | IMPLEMENTADO SIN VALIDAR | Numeración legacy de `V_MV_CPTE`; E2 conserva ID | Verificar concurrencia, anulaciones y correlativo real | Crítica | M |
| A-23 | 2 §5 | Historial de versiones con usuario, fecha y detalle | A | IMPLEMENTADO SIN VALIDAR | `ALFACORE_NP_VERSIONES`/`_DETALLE` y lectura en consulta; `V_MV_CpteAcciones` queda como auditoría complementaria | Aplicar script en homologación, probar concurrencia y aclarar que cambios VB6 no quedan capturados por AlfaCore | Crítica | XL |
| A-24 | 2 §5 | Leyenda `MODIFICACIÓN N.º N` sin cambiar número | A | IMPLEMENTADO SIN VALIDAR | El ticket comercial consulta el máximo de versión y la edición conserva `IDCOMPROBANTE` | Prueba de impresión/reimpresión y versión desde VB6 | Crítica | L |
| A-25 | 2 §5 | No versionar consulta/reimpresión | A | IMPLEMENTADO SIN VALIDAR | No se observa escritura al consultar; reimpresión separada | Test de no mutación | Alta | S |
| A-26 | 2 §5 | Avisar sector y confirmar cambios después de comanda | C | PENDIENTE | No hay sectores/notificaciones de producción | Estado por sector y confirmación | Crítica | XL |
| A-27 | 2 §5 | Cancelaciones/devoluciones autorizadas | A-D | PARCIAL | Anulación legacy y permisos generales; no flujo específico de anticipo/entrega | Permisos, devolución y auditoría específica | Crítica | L |
| A-28 | 2 §6 | Dos copias térmicas cliente/archivo | A | PARCIAL | El ticket comercial nuevo usa formato térmico y el mecanismo de impresión existente; aún no hay selector persistido de dos copias | Agregar configuración de copias y prueba física | Alta | M |
| A-29 | 2 §6 | Ticket agrupado familia/rubro/artículo sin IVA discriminado | A | IMPLEMENTADO SIN VALIDAR | `RenderNotaPedidoComercialAsync` imprime cantidades, precios finales, observaciones, total, anticipos y saldo sin IVA discriminado; la agrupación por familia/rubro queda pendiente de homologar contra el catálogo real | Validar agrupamiento y formato con cliente | Alta | M |
| A-30 | 2 §6 | Comanda por sector sin datos fiscales, observaciones destacadas | C | PENDIENTE | `ConstruirTicketProduccion` no tiene sector | Comanda sectorial | Crítica | L |
| A-31 | 2 §6 | Comanda inmediata/diferida y filtros | C | PENDIENTE | Solo lista/impresión consultiva | Agenda y cola por fecha/sector/horarios/pedido | Alta | L |
| A-32 | 2 §6 | Reimpresión por sector/pedido y versión vigente | C | PENDIENTE | Solo impresión de ticket general | Reimpresión controlada y versión | Alta | M |
| B-01 | 3 §7 | Agenda por sector: Panadería, Sandwichería, Pastelería, Mostrador | C | PENDIENTE | No existe agenda La Nueva | Alta | XL |
| B-02 | 3 §7 | Filtros por producción, estado, entrega y pedido | C | PENDIENTE | E4 filtra NP, no producción por sector | Alta | L |
| B-03 | 3 §7 | Fecha de producción independiente de entrega | C | PENDIENTE | Solo `FechaPreparacion` legacy de cabecera | Modelo/operación por sector | Crítica | L |
| B-04 | 3 §7 | Resumen por artículo y detalle individual | C | PENDIENTE | E1 muestra detalle comercial, no resumen sectorial | Consultas y UI de producción | Alta | L |
| B-05 | 3 §7 | Observaciones especiales destacadas | C | PENDIENTE | Observaciones se leen, no se destacan por sector | UI y pruebas | Alta | M |
| B-06 | 3 §7 | Diferenciar producción especial y reserva habitual | C | PENDIENTE | No hay clasificación en AlfaCore ni en las estructuras VB6 auditadas; `V_MV_RESERVAS` cubre reservas de stock, pero no distingue el proceso productivo solicitado | Definir indicador y persistencia por línea/sector, visible para producción y consolidación | Crítica | L |
| B-07 | 3 §7 | Alertas de vencimiento/atraso/cambio | C | PENDIENTE | No existe motor de alertas operativas La Nueva; la fuente VB6 revisada no aporta este circuito | Alertas por proximidad de entrega, atraso sectorial y cambio posterior; notificación y permisos | Alta | L |
| B-08 | 3 §7 | Lista digital y QR de acceso | C | PENDIENTE | No hay QR de tarea de pedido | Token seguro, ruta móvil y permisos | Alta | L |
| B-09 | 3 §8 | QR identifica pedido/sector sin datos personales | C | PENDIENTE | QR existente es fiscal, mesa o WhatsApp, no producción | QR opaco y autenticado | Crítica | M |
| B-10 | 3 §8 | Comenzar preparación con usuario y hora | C | PENDIENTE | Monitor es solo lectura; E6 | Alta | M |
| B-11 | 3 §8 | Consultar cantidades, variedades e instrucciones | C | PARCIAL | E1 muestra líneas e instrucciones comerciales | Sectorización y artículo de producción | Alta | M |
| B-12 | 3 §8 | Finalizar, paquetes y ubicación | C | PENDIENTE | No hay tablas/servicios de paquetes/ubicación | Alta | XL |
| B-13 | 3 §8 | Estado independiente de entrega | C-D | PENDIENTE | Estado derivado de líneas no es estado de preparación/entrega completo | Máquina de estados | Crítica | L |
| B-14 | 3 §8 | Cambio posterior a preparación y confirmación | C | PENDIENTE | E2 bloquea edición si hay detalle en preparación; no gestiona cambio | Permitir flujo versionado y confirmación | Crítica | XL |
| C-01 | 3 §9 | Modalidad simple: paquetes por sector y ubicación | C-D | PENDIENTE | Sin estructura operativa | Alta | L |
| C-02 | 3 §9 | Modalidad detallada: paquete, QR y `1 de N` | C-D | PENDIENTE | Sin estructura operativa | Alta | XL |
| C-03 | 3 §9 | Modalidad predeterminada por día/sector y cambio por pedido | C-D | PENDIENTE | No hay configuración | Alta | L |
| C-04 | 3 §9 | Múltiples ubicaciones y catálogo | C-D | PENDIENTE | No hay catálogo La Nueva | Alta | L |
| C-05 | 3 §9 | QR fijo por ubicación e historial de paquete | E | EVOLUCIÓN POSTERIOR | No existe | Confirmar si se incorpora al cierre | Media | M |
| D-01 | 3-4 §10 | F9 busca por cliente/teléfono/número y reutiliza selección | D | PARCIAL | E4 consulta NP; facturación abre carga con pedido, pero consolidación no existe | DTO/estado compartido para ambos usos | Crítica | L |
| D-02 | 3 §10 | Exactamente dos accesos: mostrar QR e imprimir ticket | D | PENDIENTE | E1 solo imprime NP/ticket producción; no accesos de consolidación | Implementar dos acciones y no duplicar menú | Crítica | M |
| D-03 | 4 §10 | QR móvil para reunir paquetes | D | PENDIENTE | No hay ruta ni API | Alta | L |
| D-04 | 4 §10 | Detalle por sector, paquetes previstos/disponibles, ubicación y preparación | D | PENDIENTE | Sin modelo | Crítica | L |
| D-05 | 4 §10 | Ticket ordenable por ubicación | D | PENDIENTE | Sin ticket consolidación | Alta | M |
| D-06 | 4 §10 | Estado Pedido consolidado y ubicación temporal | D | PENDIENTE | No existe estado/registro | Crítica | M |
| D-07 | 4 §11 | Facturar antes/después de consolidar, mostrar total/anticipo/saldo | D | PARCIAL | E3/E4 y facturación NP existen; consolidación no | Integrar estados y bloqueo | Crítica | L |
| D-08 | 4 §11 | Impedir entrega completa sin paquetes o saldo salvo autorización | D | PENDIENTE | No existe entrega | Crítica | L |
| D-09 | 4 §11 | Entrega parcial con faltantes | D | PARCIAL | `FrmMonitorPedidos.frm` permite acciones de entrega/ruta y `V_MV_RutaDeliveryDet` registra órdenes, pero no existe entrega parcial por paquete en AlfaCore | Persistir faltantes y entrega parcial por paquete/sector | Crítica | L |
| D-10 | 4 §11 | Entrega completa, retiro, empleado, fecha/hora | D | PARCIAL | Legacy registra entrega take-away, usuario/estado y rutas; falta el evento completo La Nueva con receptor y paquetes | Implementar operación transaccional, receptor, usuario, fecha/hora y guardas | Crítica | L |
| D-11 | 4 §11 | En camino, repartidor y confirmación a domicilio | D | PARCIAL | `V_MV_RutaDelivery`, `V_MV_RutaDeliveryDet`, `CHOFER` y `ENTREGADO` son reutilizables como integración de reparto | Completar estados, confirmación a domicilio y trazabilidad por encargo | Media | L |
| D-12 | 4 §11 | No duplicar entregas; compatibilidad stock/remitos/facturación | D | PARCIAL | Legacy tiene estados/rutas y `ENTREGADO`, pero no guardas por paquete ni idempotencia La Nueva | Guardas transaccionales e integración con stock/remitos/facturación | Crítica | L |
| S-01 | 4 §12 | Estados independientes de pedido, sector, paquetes, entrega y financiero | C-D | PENDIENTE | Solo estados comerciales/derivados; E6 | Crítica | XL |
| S-02 | 4 §12 | Permisos caja/atención, sector, encargado y administrador | C-D | PARCIAL | Hay permisos generales POS, no por sector/operación | Crítica | L |
| S-03 | 4 §12 | Autorización de devoluciones y excepciones | D | PENDIENTE | No hay flujo La Nueva | Alta | M |
| S-04 | 4 §13 | Concurrencia, idempotencia, rollback y no duplicación | A-D | PARCIAL | Hay transacciones/guards en partes del POS; edición y anticipos fuera de una única transacción end-to-end | Pruebas concurrentes y rediseño transaccional | Crítica | XL |
| S-05 | 4 §13 | HTTPS, autenticación, datos personales, QR opaco, cortes y backup | B-D | BLOQUEADO | Requiere ambiente, política y definición operativa; no evidencia de homologación La Nueva | Decisiones de despliegue y continuidad | Crítica | M |
| T-01 | 4-5 §14 | Caso $36.000 + anticipo $1.000 | A | IMPLEMENTADO SIN VALIDAR | Unit tests de cálculo, E8; no prueba integrada real | Homologación SQL/UI | Crítica | M |
| T-02 | 4-5 §14 | Modificar a $108.000, mismo número, anticipo y saldo $107.000 | A | CON ERRORES / SIN VALIDAR | E2 conserva ID, E3/E4 calculan; no hay prueba end-to-end | Ejecutar caso aislado en homologación y corregir diferencias | Crítica | L |
| T-03 | 5 §14 | Nueva versión y no doble cobro desde F9 | A-D | IMPLEMENTADO SIN VALIDAR | Versionado AlfaCore, F9 con anticipos disponibles e idempotencia de `MV_APLICACION` | Ejecutar aceptación financiera y homologar caso VB6 | Crítica | L |
| T-04 | 5 §14 | Varios sectores, visibilidad por sector y observaciones | C | PENDIENTE | Sin sectorización | Crítica | L |
| T-05 | 5 §14 | Modificar tras comanda y avisar sector | C | PENDIENTE | Sin comanda sectorial/notificación | Crítica | L |
| T-06 | 5 §14 | Tres paquetes con empleado, hora y ubicación | C-D | PENDIENTE | Sin paquete/ubicación | Crítica | L |
| T-07 | 5 §14 | Consolidar por QR o papel | D | PENDIENTE | Sin consolidación | Crítica | L |
| T-08 | 5 §14 | Bloquear entrega por faltante o saldo, salvo autorización | D | PENDIENTE | Sin entrega | Crítica | L |
| T-09 | 5 §14 | Bloquear segunda entrega | D | PENDIENTE | Sin estado/guard de entrega | Crítica | M |
| E-01 | 5 §15 | Capacidad productiva | E | EVOLUCIÓN POSTERIOR | No implementado | No mezclar con A-D | Baja | XL |
| E-02 | 5 §15 | Alertas futuras, estadísticas, WhatsApp, recetas e insumos | E | EVOLUCIÓN POSTERIOR | No implementado en este alcance | Plan posterior | Baja | XL |

## 6. Qué está terminado o cerca de terminar

### Implementado sin validar funcionalmente

- Alta de NP comercial desde el POS existente, con número generado por Alfa y datos de cliente/entrega.
- Consulta paginada de NP por comprobante, cliente, teléfono y cuenta.
- Observación general y observación individual en `V_MV_CPTEINSUMOS.OBSERVACIONES`.
- Consulta de cobranzas relacionadas por `PRVENTA` y por `Cob.NP`, con detección de conflictos.
- Lectura de aplicaciones `MV_APLICACION`, importe aplicado y disponible.
- Configuración `RelacionaCBaNP`.
- Creación real de `CBCT`, asignación de `PRVENTA`, resumen compatible `SEÑA/SALDO` y acción en `V_MV_CpteAcciones`.
- Edición gráfica de la NP conservando identidad y registrando acción de modificación.
- Facturación de líneas de NP y aplicación idempotente básica en `MV_APLICACION`.
- Configuración POS: rubros, `GOUR_TOPVTAS`, importes/cantidades, modos, teclado, medios de pago y reimpresión general.

### Parcial o con riesgo

- El anticipo se crea con objetos reales, pero no existe evidencia de homologación integrada del caso solicitado ni de rollback conjunto ante fallo después de modificar la NP.
- La edición conserva el número, pero borra y recrea los renglones; no conserva versiones anteriores ni detalle de diferencias.
- El “monitor de producción” muestra avance derivado de `CANTIDADPREPARADA`, `FechaPreparacion` y `EntregadoMostrador`, pero no registra preparación.
- La impresión actual es HTML/POS y ticket de producción general; no cumple todavía el ticket comercial térmico doble ni la comanda sectorial.

### Implementación incorporada el 28/11/2026 — Bloque 1

- `PuntoVentaService.ActualizarNotaPedidoAsync` ahora exige el script de versionado, captura cabecera y renglones anteriores dentro de la misma transacción, registra diferencias y conserva el número comercial de la NP.
- Se protegió la combinación edición + nuevo anticipo: como `sp_web_Alta_Comprobante` confirma su propia transacción, AlfaCore rechaza esa combinación en vez de dejar una NP modificada con un CBCT incompleto. Los anticipos existentes no se alteran y el alta separada continúa usando `PRVENTA`/`Cob.NP`.
- F9 usa el detalle completo de la NP y recupera todos los anticipos relacionados que tengan saldo disponible. La aplicación valida saldo, comprobante no anulado y repetición idempotente antes de insertar `MV_APLICACION`.
- `CotizacionDocumentService.RenderNotaPedidoComercialAsync` genera un ticket comercial térmico con emisión, entrega, contacto, modalidad, dirección, artículos, observaciones, total, anticipos, saldo y leyenda de modificación. No discrimina IVA.
- La consulta gráfica muestra las versiones persistidas, usuario, fecha, total anterior/nuevo y cantidad de cambios. Consultar o reimprimir no escribe versiones.
- El recibo de anticipo continúa utilizando la configuración existente de `POS_PUNTOVENTA` y se corrigió la lectura de medios de pago para poder recuperar asientos del CBCT real sin crear otra cobranza.

El versionado implementado por AlfaCore no puede capturar modificaciones hechas directamente desde VB6, porque el legacy no escribe estas tablas nuevas. `V_MV_CpteAcciones` continúa siendo la única evidencia común de acciones legacy; la homologación debe dejar explícita esa diferencia.

## 7. Diferencias AlfaCore / Alfa Gestión VB6

| Tema | AlfaCore actual | Legacy disponible | Dictamen |
|---|---|---|---|
| Fuente del pedido | `V_MV_CPTE`/`V_MV_CPTEINSUMOS`, TC `NP` | Misma estructura en dump y rutinas `SP_CreaCpte_DesdeOtro`/`wsSysMobileSPPedidosV_MV_CPTE` | Compatible para identidad comercial |
| Anticipo | Crea `CBCT`, `PRVENTA`, `Cob.NP`, acción y aplicaciones según circuito actual | Dump muestra campos `PRVENTA`, `CBCT`, `MV_APLICACION` y observaciones legacy | Compatible en datos, no homologado end-to-end |
| Edición | UPDATE de cabecera + DELETE/INSERT de líneas + acción + historial AlfaCore | `ModificacionPedidos` conserva número, pero no crea snapshots | AlfaCore conserva versiones web; VB6 queda solo en acciones legacy |
| Preparación | Solo lectura y avance derivado | `MV_PREPARACION`/`MV_PREPARACION_DETALLES` y campos de cantidades; VB6 actualiza cantidades al aplicar/facturar y consulta preparación finalizada | Reutilizar campos como compatibilidad, pero crear operación de preparación sectorial; no se encontró una escritura VB6 completa que pueda copiarse directamente |
| Sectores | No hay campo/servicio La Nueva por renglón | VB6 usa familias/rubros y validaciones, no una relación sector productivo por línea | Requiere ampliación compatible o definición nueva |
| Paquetes/ubicaciones | No implementado | No hay modelo suficiente; rutas de delivery no son paquetes de consolidación | Desarrollo nuevo |
| Consolidación/entrega | No implementado | `FrmMonitorPedidos` y `V_MV_RutaDelivery*` cubren estados/rutas generales | Reutilizar ruta/estado como integración, crear consolidación por paquete y guardas de entrega |
| Impresión | Ticket web actual y ticket de producción general | `ImprimirComprobante`, comandera, impresión/reimpresión de NP y recibo CBCT | Reutilizar infraestructura de impresión, homologar contenido, copias, sectores y versión |
| Rubros/familias | POS ya carga rubros y `GOUR_TOPVTAS` | `V_TA_FAMILIAS`, rubros y artículos se usan en VB6 | Reutilización directa para catálogo; no tratar rubro/familia como sector |

### 7.1 Hallazgos específicos de la fuente VB6

- **Modificación de NP:** `V_mv_vtaPDVG.frm:13478-13545` conserva el número en modo `ModificacionPedidos`, bloquea la modificación cuando hay preparación o aplicación y no crea versiones históricas. Es una referencia de compatibilidad, no satisface el versionado solicitado.
- **Anticipos:** `actualizaCBNP` relaciona `CBCT` con la NP mediante `PRVENTA`; `VtaTotPDV.frm` recupera los cobros relacionados al cargar la NP; el recibo se imprime mediante el circuito común `GeneraAuxiliarRecibo_PagoCobranza`/`ImprimirComprobante`. Esto permite homologar AlfaCore contra una implementación legacy real. No elimina los errores ocasionales reportados en AlfaCore.
- **F9:** en `V_mv_vtaPDVG.frm:3797-3834` F9 llama al mismo handler de carga de comprobantes. La configuración `FacturaNPPreparadas` puede impedir la facturación si no hay preparación finalizada; esta dependencia debe quedar explícita en el cierre comercial.
- **Preparación:** `MV_PREPARACION` tiene cabecera de inicio/finalización/técnico/usuario y `MV_PREPARACION_DETALLES` tiene cantidades y lotes. En las fuentes revisadas no se halló una rutina de empleado/sector que escriba el flujo solicitado; `CANTIDADPREPARADA` y `CANTIDADPREPARADAUD` se modifican principalmente al aplicar/facturar o revertir.
- **EntregadoMostrador:** `V_mv_vta.frm:12527-12540` lo graba como cantidad por renglón cuando la configuración está activa. No representa por sí solo un evento de entrega con paquetes, receptor, usuario y hora.
- **FechaPreparacion/FechaEntrega:** son datos legacy de cabecera/operación y no sustituyen estados independientes por sector. Deben conservarse al integrar, sin usarlos como único modelo de producción.
- **Entregas:** `FrmMonitorPedidos.frm` aporta `CambiarEstadoSeleccionado`, `EntregarPedidoTakeAway`, armado de rutas y reimpresión; `V_MV_RutaDelivery`/`V_MV_RutaDeliveryDet` y `ENTREGADO` son reutilizables como puente de reparto, no como consolidación detallada.
- **Rubros/familias:** `ValidaFamilia` y las pantallas gráficas confirman que el catálogo comercial puede reutilizarse. La asignación de sector debe ser una relación operativa adicional.

No debe copiarse directamente la rutina legacy de anulación completa: elimina aplicaciones, stock, comprobantes y asientos en determinados escenarios. La cancelación/devolución de La Nueva necesita permisos, auditoría, no reutilización del número e idempotencia propios.

## 8. Scripts SQL y dependencias

Ya existentes y relevantes:

- `src/AlfaCore/App_Data/updates/2026-07-23-006__ventas_pos_pedido_estructura.sql`: estructura POS/pedido web, no sustituye la NP comercial requerida.
- `src/AlfaCore/App_Data/updates/2026-11-27-002__ventas_puntos_venta_recibo_anticipo.sql`: cambios recientes de recibo de anticipo.
- `api/python/stores/db_create.sql`: referencia de `V_MV_CPTE`, `V_MV_CPTEINSUMOS`, `MV_PREPARACION`, `MV_PREPARACION_DETALLES`, `V_MV_CpteAcciones`.
- `docs/legacy/sql-dumps/COMPLETO_042026.sql`: referencia legacy de `EntregadoMostrador`, `PRVENTA`, preparación y procedimientos.

Pendientes de SQL para A-D:

1. aplicar en homologación `src/AlfaCore/App_Data/updates/2026-11-28-004__ventas_np_versiones_comerciales.sql` para crear el historial de versiones de NP;
2. catálogo y asignación de sectores por línea;
3. estados y confirmaciones por sector;
4. modelo simple/detallado de paquetes, ubicaciones e historial;
5. consolidación y ubicación temporal;
6. entrega parcial/completa, repartidor, retiro y guardas anti-duplicado;
7. índices y procedimientos idempotentes para búsquedas/concurrencia;
8. auditoría de acciones nuevas y permisos específicos.

No se recomienda crear esas tablas hasta confirmar si el cliente exige ampliación compartida en la base legacy y cómo se sincronizarán VB6 y AlfaCore.

El script de versiones es idempotente y no modifica `TA_MENU`, `TA_TAREAS`, la contabilidad ni las tablas comerciales legacy. No se ejecutó durante esta tarea.

## 9. Pruebas reportadas por el usuario y pruebas ejecutadas por Codex

### Evidencia reportada por el usuario

El usuario informó pruebas funcionales satisfactorias de:

- teclado por importe y por cantidad;
- creación de NP;
- facturación desde NP.

Estas pruebas se incorporan como evidencia reportada, pero no como pruebas ejecutadas directamente por Codex. También se informó que persisten errores ocasionales en anticipos y que EFC está pendiente. Por ese motivo no se clasifican esos circuitos como `COMPLETO`.

### Verificaciones ejecutadas por Codex

Codex realizó lectura estática del PDF, AlfaCore, el proyecto VB6 y sus fuentes referenciadas; revisión de Git; `python tools/catalogo/check_catalogo.py` (145 rutinas, 0 advertencias y 0 errores); y `git diff --check`. No se ejecutó la interfaz contra una base, no se hicieron pruebas reales de caja, anticipos, facturación, producción o entrega, y no se modificaron datos. La existencia de `PuntoVentaAnticiposTests.cs` y demás pruebas no equivale a una ejecución exitosa en esta auditoría.

## 10. Pruebas pendientes y aceptación

Actualmente existen pruebas unitarias de cálculo/clasificación de anticipos, documentos y validación de scripts. La compilación de AlfaCore terminó sin advertencias ni errores. La ejecución funcional contra SQL/WEB y la prueba integral La Nueva todavía requieren una base aislada autorizada; no se ejecutaron operaciones financieras reales.

Debe homologarse, en una base de prueba aislada y con rollback:

1. NP de $36.000, anticipo CBCT de $1.000, saldo $35.000 en POS, F9, recibo y selección de facturación; verificar también que F9 cargue todos los anticipos disponibles y no solo el primero.
2. Edición a $108.000 conservando número, anticipo, datos no cambiados, versión 1 y saldo $107.000. El alta de un anticipo nuevo durante la edición debe mostrar el bloqueo seguro y no modificar la NP.
3. Facturación desde F9 sin segundo cobro ni segunda aplicación.
4. Múltiples anticipos y medios combinados, anulaciones y devolución autorizada.
5. NP con artículos de cuatro sectores, observaciones y permisos cruzados.
6. Comanda antes y después de una modificación, versión, alerta y confirmación sectorial.
7. Inicio, preparación parcial y finalización con usuario/horarios/cantidades.
8. Tres paquetes simples y tres paquetes detallados `1 de 3`, con ubicaciones distintas.
9. Consolidación por papel y QR con el mismo contenido.
10. Bloqueo por paquete faltante, saldo pendiente y pedido ya entregado.
11. Dos dispositivos modificando/preparando el mismo pedido.
12. Corte de conexión, reintento idempotente y recuperación sin doble cobro.
13. Comparación de `DATALENGTH`, `PRVENTA`, `TC`, `CUENTA`, `MV_APLICACION`, `V_MV_CpteAcciones` y saldos con un caso legacy equivalente.

## 11. Entrega técnica del Bloque 1

### Archivos modificados

- `src/AlfaCore/Services/PuntoVentaService.cs`: protección de edición+anticipo, versionado transaccional, aplicación múltiple/idempotente de anticipos desde F9 y lectura real de medios del CBCT.
- `src/AlfaCore/Services/PuntoVentaAnticiposService.cs`: lectura del historial de versiones.
- `src/AlfaCore/Models/PuntoVentaAnticiposModels.cs`: DTOs de versiones y detalle de cambios.
- `src/AlfaCore/Services/ICotizacionDocumentService.cs` y `CotizacionDocumentService.cs`: ticket comercial de NP.
- `src/AlfaCore/Components/Pages/VentasPuntoVenta.razor`: impresión comercial nueva, recuperación de múltiples anticipos y visualización de versiones.

### Script SQL pendiente de aplicar

`src/AlfaCore/App_Data/updates/2026-11-28-004__ventas_np_versiones_comerciales.sql` crea `ALFACORE_NP_VERSIONES` y `ALFACORE_NP_VERSIONES_DETALLE`. Debe ejecutarse únicamente en una base de homologación o mediante el mecanismo oficial de actualizaciones. No se ejecutó.

### Qué probar desde la web

1. Aplicar previamente el script en una base aislada.
2. Crear una NP de $36.000 con anticipo CBCT de $1.000 y confirmar saldo $35.000.
3. Abrir F9, seleccionar la NP y comprobar que se recupera el anticipo disponible; completar la factura por el saldo y verificar una sola fila de aplicación.
4. Editar la NP a $108.000, cambiar cantidad/precio/observación y comprobar mismo número, anticipo vigente, saldo $107.000, versión 1 y ticket actualizado.
5. Reimprimir la NP y confirmar que el número de versión no aumenta.
6. Intentar agregar un anticipo durante la edición y confirmar que la operación se rechaza sin cambiar la NP.
7. Repetir con dos anticipos y medios combinados; verificar que F9 los muestre por separado y que no se dupliquen al reintentar.
8. Verificar NP sin anticipo, observaciones individuales y conservación de fecha/hora de entrega.

### Bloqueos conocidos

- No se habilitó la creación de anticipos dentro de la misma edición porque el procedimiento legacy de alta confirma su propia transacción. La operación queda protegida, pero la combinación requiere un procedimiento legacy atómico o una decisión técnica compatible.
- El ticket todavía no configura dos copias cliente/archivo de forma persistida.
- El versionado nuevo captura modificaciones de AlfaCore; las modificaciones hechas desde VB6 solo quedan reflejadas en `V_MV_CpteAcciones` hasta acordar una extensión compartida.
- EFC permanece fuera de este bloque, según el alcance solicitado.

## 12. Porcentaje de cumplimiento

El porcentaje es una estimación de cobertura de requisitos, no un porcentaje de código. Se separan implementación y verificación real.

| Etapa | Implementación estimada | Verificación funcional real | Criterio |
|---|---:|---:|---|
| A. Correcciones | 65% | 20% | Se agregó versionado, ticket comercial, recuperación múltiple/idempotente de anticipos y protección transaccional; faltan homologación financiera, dos copias y captura de cambios VB6 |
| B. Alfa Web – Pedidos | 20% | 0% | Hay piezas POS/portal/consulta, pero no alta web La Nueva completa |
| C. Producción | 15% | 0% | Existen estructuras legacy y campos reutilizables, pero no hay escrituras operativas por sector |
| D. Consolidación y entrega | 10% | 0% | F9, estados y rutas legacy sirven como base, pero no hay consolidación ni entrega La Nueva |
| E. Evolución posterior | 0% | 0% | Se excluye del cierre A-D |
| **A-D global** | **27%** | **5%** | Promedio ponderado por alcance funcional; el incremento refleja implementación en AlfaCore, no pruebas reales en base ni capacidades todavía no desarrolladas de C-D |

Conclusión operativa: “implementado” no significa “listo”. Para A-D, el porcentaje realmente verificable es prácticamente nulo fuera de pruebas unitarias y estáticas.

## 13. Estimación de esfuerzo restante

Estimación orientativa para un equipo que conozca Alfa, sin contar esperas del cliente, recuperación de VB6, diseño gráfico final, instalación y homologación:

- A: 3–5 semanas: cerrar anticipos, edición/versiones, impresión y pruebas financieras.
- B: 2–4 semanas: alta/consulta/modificación web completa y permisos.
- C: 5–8 semanas: sectores, agenda, estados, preparación, QR, notificaciones y comandas.
- D: 5–8 semanas: paquetes, ubicaciones, F9, consolidación, facturación/entrega y guardas.
- Homologación y estabilización A-D: 2–3 semanas.

Total orientativo: 17–28 semanas-persona de trabajo secuencial; con dos perfiles en paralelo, aproximadamente 9–15 semanas calendario, condicionado por decisiones de modelo y disponibilidad de una base/cliente de homologación.

## 14. Bloqueos y decisiones necesarias

1. Confirmar con el responsable legacy qué rutinas VB6 adicionales, fuera del proyecto auditado, escriben `MV_PREPARACION` y `MV_PREPARACION_DETALLES`; en el proyecto auditado no se encontró una rutina completa de preparación sectorial.
2. Confirmar si sectores, paquetes, estados y versiones deben vivir en tablas legacy compartidas o en una ampliación compatible.
3. Definir si el artículo de producción distinto del comercial se modela por artículo, por línea o por receta; recetas pertenecen a E salvo que sean imprescindibles ahora.
4. Definir permisos concretos por sector y autorización de excepciones.
5. Definir política de entrega parcial, devolución de anticipo y reparto.
6. Confirmar modelo de comandera, dos copias, QR legible, reimpresión y leyenda de versión.
7. Confirmar HTTPS, acceso externo, backup y operación ante cortes.
8. Separar definitivamente `POS_PEDIDO`: no debe convertirse en fuente paralela del encargo comercial.

## 15. Plan técnico de implementación por bloques

El plan siguiente prioriza reutilizar la NP, servicios y objetos oficiales existentes. Los nombres de estructuras nuevas son conceptos de diseño y no deben convertirse en SQL hasta cerrar el contrato de datos, revisar los objetos prioritarios y decidir compatibilidad con VB6.

### Bloque 1 — Cierre del circuito comercial

**Reutilizar:** `VentasPuntoVenta.razor`; `PuntoVentaService`; `PuntoVentaAnticiposService`; `ComprobanteAcciones`; repositorios/servicios de carga y grabación de comprobantes; `V_MV_CPTE`, `V_MV_CPTEINSUMOS`, `MV_APLICACION`, `V_MV_CpteAcciones`; y la lógica VB6 de `V_mv_vtaPDVG.frm`, `VtaTotPDV.frm`, `cnStuffContable.bas` y `em_V_mv_vta_npfp.frm` para F9, `PRVENTA`, recibos e impresión.

**Estructuras nuevas o ampliaciones:** historial de versión de NP con cabecera, detalle de cambios y usuario/fecha; contador de modificación; estado de confirmación de cambio; claves de idempotencia para anticipo/aplicación; y, si el reporte lo requiere, configuración de copias y versión impresa. No crear una caja ni contabilidad paralela.

**Dependencias:** definición de la versión compatible con VB6; homologación de `TC`, `CUENTA`, `PRVENTA`, `OBSERVACIONES` y `DATALENGTH`; decisión sobre permitir edición luego de preparación; EFC; permisos de anulación/devolución.

**Pruebas:** caso $36.000/$1.000/$35.000; modificación a $108.000/$107.000; múltiples anticipos y medios combinados; recuperación en F9; recibo/reimpresión; facturación parcial/total sin doble aplicación; edición sin perder anticipos; versión y leyenda; cancelación autorizada; comparación con un caso VB6.

### Bloque 2 — Producción por sectores

**Reutilizar:** `MV_PREPARACION`, `MV_PREPARACION_DETALLES`, `CANTIDADPREPARADA`, `CANTIDADPREPARADAUD`, `FechaPreparacion` y `FechaEntrega` como compatibilidad; `ModStatusPedidos.bas`/`V_MV_STATUS` como historial general; `V_TA_FAMILIAS`, rubros y artículos como catálogo; y las consultas actuales de `MOSTRADOR_PRODUCCION` como lectura inicial.

**Estructuras nuevas o ampliaciones:** catálogo de sectores; relación línea comercial–artículo de producción–sector; estado por sector; agenda/fecha de producción; inicio, finalización, cantidades, usuario, horarios; cambios posteriores y confirmación; indicador producción especial/reserva habitual; notificaciones y alertas. Las tablas exactas quedan pendientes de diseño y no deben suponerse existentes.

**Dependencias:** decisión de artículo comercial distinto del artículo de producción; permisos por sector; regla para `FacturaNPPreparadas`; rutina VB6 adicional que pudiera escribir preparación; QR autenticado; estados independientes del pedido.

**Pruebas:** pedido para cuatro sectores; visibilidad aislada; cantidades parciales; tres paquetes preparados desde un sector; modificación después de comanda; confirmación de cambio; alertas de atraso; dos usuarios concurrentes; móvil/tablet; conservación de campos legacy.

### Bloque 3 — Paquetes y ubicaciones

**Reutilizar:** detalle de preparación y cantidades ya existentes; `V_MV_RESERVAS` únicamente para el concepto de reserva de mercadería; catálogo de depósitos/ubicaciones oficial si cubre el caso; e impresión/QR comunes. `V_MV_RutaDelivery*` no debe usarse como sustituto de paquetes.

**Estructuras nuevas o ampliaciones:** configuración de modalidad simple/detallada por día/sector/pedido; paquete individual con número `1 de N`, estado, QR y auditoría; relación paquete–líneas; catálogo de ubicaciones; ubicación actual/historial; confirmación de reunido; ubicación temporal del pedido consolidado.

**Dependencias:** cierre de sectores y cantidades preparadas; definición de ubicación física; política de QR fijo/móvil; estados de paquete independientes; impresión de ticket de consolidación.

**Pruebas:** modalidad simple por sector; modalidad detallada de tres paquetes; ubicaciones múltiples; reubicación; paquete faltante; confirmación repetida idempotente; QR opaco sin datos personales; reimpresión y auditoría.

### Bloque 4 — Consolidación y entrega

**Reutilizar:** selección F9 y DTO/consulta de NP; facturación y anticipos actuales; `FrmMonitorPedidos.frm` para estados generales, take-away, rutas y reimpresión; `V_MV_RutaDelivery`, `V_MV_RutaDeliveryDet`, `CHOFER` y `ENTREGADO` como integración cuando aplique; servicios de impresión existentes.

**Estructuras nuevas o ampliaciones:** estado de consolidación; confirmación por paquete/sector; ubicación temporal; entrega parcial/completa; faltantes; receptor; usuario que entrega; fecha/hora efectiva; repartidor; estado `En camino`; autorización de excepción; clave idempotente y auditoría de entrega.

**Dependencias:** paquetes reunidos, saldo financiero, facturación/remitos/stock, permisos de excepción, integración móvil QR y decisión de facturar antes o después de consolidar.

**Pruebas:** dos accesos exactos desde F9 (QR e impresión); consolidación por papel y QR equivalente; bloqueo por paquete faltante; bloqueo por saldo salvo autorización; entrega parcial y completa; retiro y domicilio; segunda entrega bloqueada; corte/reintento; concurrencia; comparación de stock/remito/facturación con legacy.

## 16. Plan de trabajo prioritario

1. Congelar el contrato de datos y recuperar rutinas VB6 de alta, modificación, anticipo, preparación y entrega.
2. Reproducir el caso financiero del PDF en homologación con rollback y corregir cualquier diferencia antes de avanzar.
3. Diseñar historial/versiones de NP y reporte comercial térmico.
4. Diseñar sectores y estados independientes, con migración/compatibilidad legacy.
5. Implementar C: agenda, inicio/finalización, cantidades, observaciones, QR, permisos y comandas.
6. Implementar paquetes/ubicaciones y modalidad por sector/pedido.
7. Implementar D: dos accesos de consolidación desde F9, control de faltantes/saldo y entrega idempotente.
8. Ejecutar pruebas concurrentes, financieras, stock, VB6/AlfaCore y móviles.
9. Solo después de cerrar A-D planificar E.

## 17. Checklist de homologación y entrega

- [ ] Base de homologación aislada y backup verificable.
- [ ] Caso $36.000/$1.000/$35.000 reproducido.
- [ ] Edición $108.000/$107.000 con mismo número y versión visible.
- [ ] CBCT, PRVENTA, OBSERVACIONES, MV_APLICACION y acciones comparados con legacy.
- [ ] Sin doble cobranza, doble aplicación ni doble entrega.
- [ ] Ticket comercial doble, IVA no discriminado, anticipos, saldo y versión.
- [ ] Comandas por sector y reimpresión controlada.
- [ ] Sectores y permisos probados con usuarios reales.
- [ ] Preparación parcial/final con usuario, horarios y cantidades.
- [ ] Paquetes simples y detallados, ubicaciones y QR.
- [ ] Consolidación por QR y papel con contenido equivalente.
- [ ] Bloqueos por faltantes/saldo y excepciones autorizadas.
- [ ] Entrega parcial/completa, retiro/reparto y estado `En camino`.
- [ ] Concurrencia y reconexión probadas.
- [ ] HTTPS, protección de datos y QR sin datos personales en texto plano.
- [ ] Manuales de usuario y ayuda contextual actualizados para cada pantalla nueva.
- [ ] Scripts SQL idempotentes, revisados y ejecutados solo por el responsable de actualización.
- [ ] Prueba final desde PC, tablet y celular.

## Dictamen final

La base existente evita rehacer el circuito comercial: debe continuarse sobre la NP de Alfa Gestión y sus objetos oficiales. Sin embargo, no es correcto presentar el proyecto como “terminado” ni como una gestión integral de pedidos. Lo entregable hoy es un subconjunto de A y una consulta operativa de NP; el cierre real requiere completar la homologación financiera, versionado e impresión de A, y desarrollar C-D casi íntegramente. La etapa E debe permanecer fuera del alcance de finalización actual.
