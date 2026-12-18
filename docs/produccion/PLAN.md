# Producción: pedidos, planificación y órdenes de producción

Estado: **análisis y diseño, sin programar** (11/12/2026). Pedido del cliente de confitería (La Nueva): un informe de consumo del día contra el stock mínimo, órdenes de producción y que los pedidos entren en el cálculo.

Pantallas de referencia: artefacto "Producción: pedidos, planificación y órdenes de producción (diseño)".

## 1. Qué hay hoy (verificado)

**Legacy (FrmOProduccion.frm, ClsCmnCptes.ActualizaStock):**
- Existe el comprobante `OP` (Orden de producción, ES = E, sistema Producción) y `OT`. La pantalla tiene dos modos: *carga* y *confirmación*.
- Al **confirmar** una OP se graba stock en dos pasadas: entra el producto terminado (+) y salen los insumos de la fórmula (−). Después se marca `FINALIZADA = 1` y `FECHAFINALIZACION`. Hay una opción "Invierte OP" (revierte los signos) y otra para generar OP de subproductos.
- Una OP no confirmada es una **OP pendiente**: el legacy la cuenta como producción en camino.
- **Cantidad sugerida** del legacy (por artículo): `stock − comprometido + OP pendientes`; si hay stock mínimo (`PuntoPedido`) sugiere llegar a ese mínimo. **Comprometido** = saldo de los pedidos sin entregar (`VT_V_MV_INSUMOS_SALDOSRM`).
- Claves: `MODULOORDENDEPRODUCCION`, `TITORDENDEPRODUCCION` (menú D4020), `CARGAINSUMOSPRODUCCION`, `DESCARGAINSUMOSPRODUCCION`.

**LANUEVA_PRUEBAS (base de pruebas del cliente):**
- Ninguna OP cargada; `MODULOORDENDEPRODUCCION = NO`.
- **Ningún artículo tiene stock mínimo** (`PuntoPedido` = 0 en los 2.819 activos). Nadie usa esa función hoy.
- 103 artículos con fórmula; solo 1 con la marca de producción.
- **El stock de los artículos producidos es muy negativo** (ej. artículo 224: −600.375; 225: −453.568) porque nunca se les dio ingreso. Un planificador que compara stock contra mínimo va a pedir fabricar todo hasta que se ordene el stock. La OP confirmada es justamente lo que lo corrige.
- Pedidos (`NP`): 54 pendientes, 18 con fecha de entrega. Estados reales hoy: pendiente, finalizada (`FINALIZADA = 1`), anulada. Existen columnas sin uso: `FechaPreparacion` y, por línea, `CANTIDADPREPARADA`.
- Mayor demanda en pedidos pendientes: Triples Jamón y Queso (71 u), Triples Surtidos (31), Triples Crudo y Queso (21), Pan Francés (15,6 kg), Promo Café + 2 Medialunas (13).

## Avance

- **Fase 1 hecha (11/12/2026):** solapa **Consumo vs mínimo** en `/stock/reportes`: consumo del día y promedio diario del período (por defecto 4 semanas), stock, mínimo y máximo editables (`PUNTOPEDIDO`/`PUNTOMAXIMO`, guarda con el permiso de Artículos), cobertura en días, falta para el mínimo, mínimo sugerido y estado. Excel incluido. Probada contra LANUEVA_PRUEBAS en solo lectura; el guardado, con rollback. Falta probarla en el navegador.
- **Fase 2 hecha (11/12/2026), sin probar contra la base ni en el navegador:** tablero **Ventas > Pedidos** (`/ventas/pedidos`, menú `D60-PEDIDOS`). Columnas Atrasado / Nuevo / Planificado / En producción / Listo; con "Ver entregados y anulados" se suman esos estados. Cada tarjeta muestra cliente, entrega, primeras líneas, total y seña/saldo (`NotaPedidoAnticipo`). El panel lateral permite fijar el estado a mano con nota, y muestra el historial. Estado guardado en `PROD_PEDIDO_ESTADO` (update `2026-12-11-004`); el comprobante NP no se modifica. Entregado = `FINALIZADA`, Anulado = `ANULADA`, Atrasado se calcula (entrega pasada y no Listo). Código: `PedidosTableroService`, `PedidosTableroCalculo`, `VentasPedidos.razor`.
  - **Tablero rehecho (12/12/2026) según el diseño:** columnas Nuevo / Planificado / En producción / Listo / Entregado hoy (**Atrasado pasó a ser una marca roja**, no una columna), indicadores arriba, vista Hoy / Mañana / Esta semana, arrastrar para cambiar de estado y selección múltiple. Las señas se leen en una sola consulta (`NotaPedidoAnticipo.TotalesAsync`) y cambiar un estado ya no recarga el tablero. Falta del diseño: número de OP y avance en la tarjeta (requiere vincular OP con pedidos) y "Avisado HH:mm".
- **Maestro de sectores y «Es combo» (17/12/2026, update `2026-12-17-105`), sin probar en navegador:** tabla `PROD_SECTOR` (Codigo varchar(4) con `CodigoPk`, Descripcion, Orden, Activo) y pantalla Stock › Sectores de producción (`/stock/sectores-produccion`, menú `D80-PRODSECTOR`): alta, cambio (si cambia la descripción se cambia en artículos, rubros, órdenes, comandas y pedidos internos, que guardan el sector por su descripción), desactivar y eliminar (solo si nadie lo usa). Se cargó con los sectores que ya existían. El maestro reemplaza la lista de `PROD_SECTORES`. En el maestro de artículos, Datos generales: «Familia» y «Sector de producción» (18/12: sin sector propio vale el que se llama como la familia o una familia superior, y si no el del rubro). En la solapa Fórmula, la casilla **«Es combo»** (`PROD_ARTICULO.EsCombo`), excluyente con «Artículo de producción»; un combo exige una fórmula con al menos un componente. El plan, el vínculo órdenes-pedidos y los sectores de un pedido abren como pack solo lo marcado «Es combo»; la marca no se carga sola (tener fórmula no alcanza para ser combo): se tilda a mano. El stock y la estadística de combos siguen con `COMBOS-RUBROS`. Código: `ProduccionSectorService`, `ProduccionSectorCalculo`, `StockSectoresProduccion`.
- **Sectores (12/12/2026), sin probar contra la base:** lista en `PROD_SECTORES`, sector por rubro en `PROD_RUBRO_SECTOR` (update `2026-12-12-001`) y excepción por artículo en `PROD_ARTICULO.Sector`. Se configura en Stock > Plan de producción > «Sectores de producción»; la excepción también se elige en la solapa Fórmula. El plan, el tablero de pedidos y el obrador (`?sector=`) filtran por sector. Los combos toman el sector de sus componentes. Código: `ProduccionSectorService`, `ProduccionSectorCalculo`.
- **Nombre (12/12/2026):** el tablero se llama **Preparación de pedidos** (pestaña «Preparación», update `2026-12-12-002`), porque «Pedidos» se confundía con la nota de pedido y se quiere usar en otros rubros. La columna «En producción» pasó a «En preparación» y «Planificar producción» solo se ofrece a quien tiene `D80-PRODPLAN`.
- **Órdenes vinculadas con pedidos (12/12/2026), sin probar contra la base:** tabla `PROD_OP_PEDIDO` (update `2026-12-12-003`). Al generar desde el plan se reparte el stock libre y la orden entre los pedidos por fecha de entrega; el estado avanza solo (Planificado al cubrirse, En preparación al empezar, Listo al confirmar) y no pisa cambios a mano salvo al anular. Si se produce menos, pierden los pedidos de entrega más lejana. La tarjeta muestra la orden y el avance; la orden muestra «Para qué se produce». Los pedidos cargados después de generar entran con «Actualizar pedidos» del plan (o al generar otra vez). Código: `ProduccionVinculos`, `ProduccionVinculoCalculo`.
- **Fórmulas de varios niveles (13/12/2026), sin probar contra la base:** las materias primas del plan abren las fórmulas de todos los niveles. Un insumo con fórmula figura como «se elabora», se abre solo por lo que su stock no cubre (convirtiendo con `S_TA_EQUIV`) y no entra en la lista para Compras. Las fórmulas «por porcentaje» no se abren. La orden de producción sigue mostrando y descontando solo los insumos directos (`ProduccionPlanCalculo.AbrirFormulas`).
- **Comandas y cierre por sector (17/12/2026), sin probar en navegador:** pantalla Ventas > Comandas (`/ventas/pedidos/sectores`, menú `D60-PEDSECTOR`). Comanda de 80 mm por pedido y sector con QR; cierre de cada sector con operario, bultos y ubicación (`PROD_PEDIDO_SECTOR`, update `2026-12-17-100`); reunión de bultos (F9) con hoja impresa. Al cerrar el primer sector el pedido pasa a En preparación y al cerrar todos a Listo (con el aviso por WhatsApp si está activo). Turno mañana/tarde por hora de entrega (`PROD_HORA_CORTE_TURNO`, 13). Código: `PedidoSectorService`, `PedidoSectorCalculo`, `PedidoComandaHtml`. **Pedidos internos entre sectores (17/12/2026, update `2026-12-17-101`, `PROD_PEDIDO_INTERNO`):** pestaña «Pedidos internos» con las rutas del día (qué sector le prepara qué a otro según las fórmulas), «Enviado» por quien lo prepara y «Recibido» por quien lo necesita, hoja impresa por ruta, y un sector no cierra su parte hasta recibir lo suyo (`PROD_INTERNOS_BLOQUEAN_CIERRE`). Código: `PedidoInternoCalculo`. **Turno en el plan y las órdenes (17/12/2026, update `2026-12-17-102`, `PROD_OP.Turno`):** el Plan de producción tiene selector Todo el día / Mañana / Tarde. Mañana = pedidos atrasados y de la fecha con entrega antes de la hora de corte, más mínimo y venta esperada de la mañana (esta se parte por la hora de grabación de las ventas de las mismas semanas); Tarde = el resto y los días siguientes, partiendo de lo que sobra de la mañana (stock + lo que produce la mañana − lo que consume), sin duplicar si esa OP ya se generó, y sin mínimo. Las OP se generan con el turno del plan; la OP sin turno cuenta como de la mañana. Se ve y se filtra en Órdenes y se muestra en el Obrador. Código: `ProduccionPlanCalculo.ExplotarTurno`. **Previsión por evento (17/12/2026, update `2026-12-17-103`, `PROD_EVENTO`):** en el Plan, panel «Eventos»: nombre, fechas, primer día del mismo evento el año anterior y un % (+/-). Si la fecha del plan cae en un evento activo, la venta del año anterior más el % es el **objetivo del día** (incluye encargos): la previsión de mostrador es el objetivo menos los encargos de ese artículo (nunca negativa), así los encargos no se cuentan dos veces, en lugar del promedio de semanas (se parte igual en mañana/tarde por hora de venta) y el plan avisa qué evento usó. Código: `ProduccionEventoCalculo`, `ProduccionPlanService`. **Promedio de mostrador sin encargos (17/12/2026, update `2026-12-17-104`, `PROD_MOSTRADOR_SIN_ENCARGOS`=SI):** fuera de un evento, el promedio de semanas deja afuera las ventas que salieron de un pedido (comprobante con origen NP, o su movimiento de insumos), porque esos pedidos ya suman en el plan. Casilla «Mostrador sin encargos» en el plan; con `NO` vuelve al promedio total. **Planificar mostrador (17/12/2026):** panel en el Plan, como en la simulación. Tres referencias: mismo evento del año anterior (mostrador, sin encargos), promedio de los últimos días equivalentes (sin encargos) y objetivo total del mismo evento (menos encargos); nivel de venta en % (arranca en 100 + el % del evento). Columnas: encargos a cubrir, referencia, mostrador previsto, stock aplicable, tanda y fabricar; todo editable. Fabricar = encargos + mostrador previsto − stock aplicable (mínimo 0), redondeado a la tanda. Imprime y genera las órdenes. Código: `ProduccionMostradorCalculo`, `ProduccionPlanService.GetMostradorAsync`, `ProduccionMostradorPanel`. **Lectura de QR con cámara (17/12/2026, sin probar en navegador ni en celular):** en «Cierre por sector», botón «Leer QR con cámara» (abre el pedido y el sector solo) y «Leer QR de una foto». Usa `BarcodeDetector` si el navegador lo trae y, si no, jsQR (`wwwroot/js/vendor/jsQR.js`, Apache 2.0, se carga recién al usarlo). La cámara exige https o localhost. Código: `wwwroot/js/qr-camara.js`. **Falta:** probar en los celulares del cliente. El panel de materias primas del plan ahora pasa el stock a la unidad de la fórmula (fetas contra bloques).
- **Fase 3 hecha (11/12/2026), sin probar contra la base ni en el navegador:** **Stock > Plan de producción** (`/stock/plan-produccion`, menú `D80-PRODPLAN`). Por cada artículo con marca PRODUCCION: pedidos (NP pendientes con entrega hasta la fecha + anticipo, más atrasados de los últimos `PROD_DIAS_ATRASADOS_PLAN` días; pedidos "Listo" no cuentan; un combo se abre en sus componentes), venta esperada (mismo día de la semana, últimas `PROD_SEMANAS_VENTA_ESPERADA`), mínimo, stock (negativo = 0), OP pendientes, necesidad y "a producir" redondeado a la tanda (editable). Panel de materias primas contra stock. Tanda y sector se guardan en `PROD_ARTICULO` (update `2026-12-11-005`). **No genera OP todavía** (fase 4). Supuesto sin verificar: en una OP del legacy el renglón de `V_MV_CPTEINSUMOS` es el producto a fabricar (la base de pruebas no tiene OP).
- **Fase 4 hecha (11/12/2026), sin probar contra la base ni en el navegador:** **Stock > Órdenes de producción** (`/stock/ordenes-produccion`, menú `D80-PRODOP`) y botón **Generar órdenes** en el plan (una OP por sector). Estados Planificada → En producción → Confirmada / Anulada. Al confirmar se informa la cantidad real por artículo: el producto ingresa al stock con el motor de Movimientos de stock (`IR`) y, solo si `PROD_DESCUENTA_INSUMOS = SI`, salen las materias primas (`VS`); se bloquea si la unidad de la fórmula difiere de la del artículo. Cada movimiento usa una operación fija por orden (un reintento no duplica) y la OP guarda los comprobantes generados. Tablas `PROD_OP` / `PROD_OP_LINEA` (update `2026-12-11-006`).
  - **Decisión que cambia lo previsto:** la OP **no** es el comprobante `OP` del legacy. El código legacy (`ClsCmnCptes.cls`) tiene reglas cruzadas para `OP` (`DescargaInsumosProduccion`, `ConSPNL`) y la base de pruebas no tiene ninguna OP para contrastar; usar el motor de Movimientos de stock (ya probado) es más seguro. Consecuencia: Alfa Gestión (VB6) no ve estas órdenes; sí ve sus movimientos de stock `IR`/`VS`. Las OP pendientes del plan salen de `PROD_OP`.
  - **Pendiente:** vincular la OP con pedidos concretos (`PROD_OP_PEDIDO`) y pasar los pedidos a Planificado/En producción/Listo automáticamente; hoy se cambian a mano en el tablero. Hoja impresa y tablet del obrador (fase 5).
- **Fase 5 hecha (11/12/2026), sin probar contra la base ni en el navegador:** (1) **Obrador** (`/stock/obrador`, pestaña Stock): tarjetas grandes por orden abierta con − / + por artículo, **Empezar** y **Terminé** (confirma con la cantidad ajustada); usa el permiso `D80-PRODOP`. (2) **Hoja impresa:** botón "Imprimir hoja" en Órdenes de producción (imprime solo el detalle de la orden elegida). (3) **Aviso "pedido listo" por WhatsApp** al pasar un pedido a Listo, con plantilla aprobada de Meta (solo cuerpo; {{1}} cliente, {{2}} pedido, {{3}} entrega); apagado por defecto (`PROD_AVISO_LISTO_WHATSAPP = NO`, update `2026-12-11-007`) y con celular de prueba `PROD_WA_LISTO_PRUEBA`. Un fallo del envío no impide el cambio de estado: se muestra el motivo.
- **Fase 6 parcial (12/12/2026), sin probar contra la base:** (1) **Rendimiento y merma:** en Órdenes de producción, "Ver rendimiento y merma" compara planificado contra real por artículo en las órdenes confirmadas del período (Desde/Hasta), ordenado por mayor diferencia. (2) **Insumos a Compras:** en el Plan, "Copiar faltantes para Compras" copia código, descripción, cantidad y unidad de lo que falta. **No se hizo** la OP de subproductos: queda a definir con el cliente cuando use fórmulas con subproducto (el plan sigue limitado a un nivel de fórmula).
- **Obrador (12/12/2026):** muestra las órdenes abiertas hasta mañana, separadas en "Para hoy y atrasadas" y "Para mañana", porque se produce la noche anterior y el plan propone el día siguiente. Guía de prueba del circuito: `docs/produccion/GUIA_DE_PRUEBAS.md`.
  - Falta: crear y aprobar la plantilla en Meta, y probar el envío real (como en [compartir comprobante]: sin plantilla aprobada no sale nada).
- Hallazgo al probar: los insumos tienen stocks de millones negativos y mezclan gramos con kilos. Hay que filtrar por rubro de productos terminados y ordenar el stock antes de confiar en el estado.

## 2. Decisión de fondo: usar el comprobante OP del legacy

**Recomendación:** la orden de producción de AlfaCore es el comprobante `OP` de siempre (`V_MV_CPTE` + `V_MV_CPTEINSUMOS` + `V_MV_STOCK`), con la misma numeración y la misma lógica de stock.
- Alfa Gestión (VB6) las ve, las lista y las puede confirmar.
- Los stocks y los informes existentes siguen siendo correctos.
- Lo que el legacy no tiene (estados finos, vínculo con pedidos, sector, hora) va en tablas propias `PROD_*`, sin tocar columnas del legacy y sin FKs (criterio ya usado en `POS_*`).

## 3. Cómo se calcula qué producir

Por artículo y fecha de producción D (solo artículos con la marca de producción; los packs no se producen, se arman al vender):

```
Necesidad = pedidos que entregan en D (y días siguientes elegidos)
          + lo que piden otras recetas que se van a producir (la prepizza de la pizza)
          + venta esperada del mostrador
          + reposición hasta el stock mínimo
          − stock actual
          − OP pendientes (ya planificadas)
A producir = max(0, Necesidad), redondeado hacia arriba a la tanda del artículo
```

- **Pedidos:** líneas de NP no finalizadas ni anuladas con fecha de entrega. Un pack (artículo marcado «Es combo» en el maestro de artículos, con fórmula; ya no depende del rubro ni de `COMBOS-RUBROS`) se abre en sus componentes y la demanda baja de arriba hacia abajo: pack → pizza → prepizza. En cada nivel se descuentan stock y OP, así que lo que baja al nivel siguiente es lo que realmente se va a fabricar (con su tanda). La nota de pedido del cliente no se toca. La línea de cada artículo, en su sector, trae todo lo que se necesita de él: pedidos directos, packs y otras recetas (columna Pedidos, con «+ N para otras recetas»). El filtro por sector se aplica al final.
- **Venta esperada:** promedio del mismo día de la semana en las últimas N semanas (ventas directas + unidades dentro de combos, que ya calcula el informe de estadística). Configurable y desactivable.
- **Reposición:** stock mínimo (`PuntoPedido`, el mismo campo que ya usa el legacy) y máximo (`PuntoMaximo`).
- **Insumos:** cada OP abre la fórmula y calcula las materias primas. El plan suma todas las OP del día y las compara con el stock de materias primas para avisar qué falta comprar.

## 4. Estados

**Pedido (NP)** — estado visible, guardado en `PROD_PEDIDO_ESTADO` (historial con usuario y hora). El legacy sigue con `FINALIZADA`/`ANULADA`:

| Estado | Cuándo | Legacy |
|---|---|---|
| Nuevo | Recién cargado | pendiente |
| Planificado | Todas sus líneas están cubiertas por stock o por una OP | pendiente |
| En producción | Alguna OP que lo cubre está en curso | pendiente |
| Listo | Producido y apartado para entregar | pendiente |
| Entregado | Se facturó o retiró | `FINALIZADA = 1` |
| Atrasado | La fecha/hora de entrega pasó y no está listo | (calculado) |
| Anulado | | `ANULADA = 1` |

**Orden de producción (OP):** Borrador (propuesta del planificador) → Planificada (OP pendiente) → En producción → Confirmada (graba stock, `FINALIZADA = 1`) → Anulada. Una OP confirmada con diferencias guarda cantidad pedida y cantidad real (merma).

## 5. Tablas nuevas (prefijo `PROD_`)

- `PROD_ARTICULO`: por artículo, unidades por tanda, sector, minutos de producción (opcional). El stock mínimo y máximo usan los campos del legacy.
- `PROD_PLAN` / `PROD_PLAN_LINEA`: cada corrida del planificador (fecha, parámetros, propuesta y lo que el usuario cambió).
- `PROD_OP`: una fila por OP del legacy con sector, estado fino, responsable, hora de inicio y fin, cantidad real.
- `PROD_OP_PEDIDO`: qué pedidos (NP) y qué cantidad cubre cada OP.
- `PROD_PEDIDO_ESTADO`: historial de estados del pedido.

Claves de configuración (`TA_CONFIGURACION`, sin valores fijos en código): `PROD_SEMANAS_VENTA_ESPERADA`, `PROD_USA_VENTA_ESPERADA`, `PROD_DIAS_ANTICIPO_PLAN`, `PROD_HORA_CIERRE_PLAN`, `PROD_AVISO_LISTO_WHATSAPP`.

## 6. Pantallas

1. **Tablero de pedidos:** tablero por estado, filtro por fecha de entrega, tarjeta con cliente, hora, ítems, anticipo/saldo y señal de faltante de producción.
2. **Plan de producción:** fecha, tabla por artículo (pedidos, venta esperada, mínimo, stock, OP en curso, a producir editable), panel de materias primas y botón "Generar órdenes". Incluye la pestaña **Consumo vs stock mínimo** (el informe pedido).
3. **Orden de producción:** cabecera, productos, insumos calculados, pedidos que cubre, acciones Iniciar y Confirmar producción con cantidad real.
4. **Obrador (tablet):** lista de OP del día con botones grandes: iniciar, terminar, cantidad real.

## 7. Fases sugeridas

| Fase | Entrega | Para qué |
|---|---|---|
| 0 | Reunión con el cliente (ver preguntas) y ordenar el stock | Sin stock confiable el plan no sirve |
| 1 | Configuración por artículo + **informe de consumo vs stock mínimo** (solo lectura) | Primera entrega, pedida por el cliente, sin riesgo |
| 2 | Tablero de pedidos con estados | Los pedidos pasan a ser visibles y gestionables |
| 3 | Plan de producción (cálculo y propuesta) | Responde "cuántas unidades fabricar" |
| 4 | OP: alta, confirmación y stock (mismo motor que el legacy) + vínculo con pedidos | Cierra el circuito y corrige el stock |
| 5 | Pantalla de obrador, hoja impresa y aviso "pedido listo" por WhatsApp | Uso diario en la cocina |
| 6 | Mejoras: merma, rendimiento, insumos a Compras, OP de subproductos | Según uso real |

## 8. Preguntas para el cliente

1. ¿La necesidad se calcula solo con pedidos y mínimo, o también con la venta esperada del mostrador?
2. ¿Cuántos sectores u obradores hay (panadería, confitería, sándwiches) y quién produce en cada uno?
3. ¿Tienen una tanda fija por producto (una bandeja de 24, un lote de 10 kg)?
4. ¿Al confirmar la OP se descuentan las materias primas, o solo entra el producto?
5. ¿Hasta qué hora se reciben pedidos para el día siguiente?
6. ¿Quién confirma lo producido y desde qué dispositivo (tablet en la cocina)?
7. ¿Qué hacemos con los artículos que hoy se fabrican al vender (pan francés descarga harina en la venta)? ¿Pasan a producción previa o quedan como están?
8. ¿Quieren avisar al cliente por WhatsApp cuando el pedido está listo?
9. ¿Hay un inventario inicial para dejar el stock en orden antes de arrancar?

## 9. Riesgos

- **Stock sucio:** sin inventario inicial el plan pide producir de más. Es el riesgo principal.
- **Unidades:** hay fórmulas en kg y gramos; la unidad de la OP y la de los insumos deben convertirse con las equivalencias existentes.
- **Un solo nivel de fórmula:** una OP que produce un artículo con subproducto necesita la OP de subproductos del legacy (fase 6).
- **Convivencia con el POS:** los artículos con la marca de producción solo bajan stock propio al venderse; si no entra producción, el stock vuelve a quedar negativo.
