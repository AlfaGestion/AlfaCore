# Movimientos de stock

Pantalla **Stock → Movimientos de stock** (`/stock/movimientos`). Reemplaza en la web a la carga de comprobantes de stock de Alfa Gestión (V_MV_STOCK) y graba exactamente igual, así que lo que se carga acá se ve en Alfa Gestión y al revés.

## Tablero de stock

En **Stock** (inicio del módulo) se ve el **Stock valorizado** y los **Artículos críticos** (por debajo del mínimo o sin stock). **Buscar artículo** filtra la lista. Los movimientos y reportes están en las pestañas del módulo.

## Tipos de movimiento

Los tipos salen de la tabla de comprobantes, los que tienen sistema **Stock**. Si un tipo no aparece, revisá que exista para tu unidad de negocio.

- **IR · Informe de recepción (ingreso):** suma la cantidad al depósito.
- **VS · Vale de salida:** resta la cantidad del depósito.
- **TR · Transferencia entre depósitos:** en un solo comprobante resta del depósito de origen y suma al de destino.
- **AJP · Ajuste de stock:** cargás lo que contaste y el sistema graba la diferencia, para que el saldo del depósito a la fecha del ajuste quede igual a lo contado.
- **SI · Saldo inicial:** funciona igual que el ajuste.

La pantalla abre en la **lista de comprobantes de stock** del mes. Arriba, en la barra de búsqueda, escribís el número, un código de artículo o parte de las observaciones; con el embudo elegís el período, el tipo, el depósito y si se ven los anulados. El paginador también está arriba. Tocá un comprobante para verlo.

Para entrar directo a cargar un tipo podés usar `?tipo=TR` (o IR, VS, AJP, SI) en la dirección.

## Cargar un movimiento

1. Tocá [[bi:plus-circle]] **Nuevo movimiento** (arriba). Elegí el tipo, la unidad de negocio, la fecha y el depósito (en una transferencia, también el depósito de destino). El motivo de stock viene completado con el que está configurado por defecto.
2. Escribí el código o el código de barras del artículo y apretá Enter. Con `3*código` se agrega directo con cantidad 3.
3. Escribí la cantidad y apretá Enter: la línea se agrega y el cursor vuelve al código.
4. Si el artículo se maneja por bultos, cargá los **Bultos** en la línea y el sistema calcula las unidades con la equivalencia del artículo.
5. Tocá **Grabar** (arriba a la izquierda). El sistema vuelve a calcular todo, muestra un resumen y graba cuando confirmás; después vuelve a la lista. [[bi:x-circle]] **Cancelar** descarta la carga (pide confirmación si cargaste artículos).

Si cargás el mismo artículo dos veces, se suman las cantidades. En un conteo eso sirve para lo que contaste en dos lugares.

La carga se guarda en el navegador mientras trabajás: si se corta la conexión o recargás la página, la recuperás.

## Buscar artículos (F5)

Con **F5** (o la lupa de la línea nueva) se abre la búsqueda por código, descripción o código de barras, con el stock del depósito elegido. Te movés con las flechas, elegís con Enter y cerrás con Esc.

Algunos artículos todavía no se pueden mover desde esta pantalla: los que usan lotes, series o talle y color, los que piden equivalencia o medidas al cargar y, en IR, VS y TR, los que tienen insumos. Aparecen marcados en la búsqueda; esos se siguen moviendo desde Alfa Gestión.

## Ajustes y saldo inicial

En AJP y SI la columna **Contado** es lo que hay físicamente. Mientras cargás, la grilla muestra:

- **Saldo al dd/mm:** el stock del depósito con todos los movimientos hasta ese día inclusive.
- **Diferencia:** lo que se va a grabar (en verde si suma, en rojo si resta).

Se graba un solo comprobante AJP o SI: las diferencias positivas suman y las negativas restan. Si lo contado coincide con el saldo, la línea se graba con diferencia cero.

Si el ajuste tiene una fecha pasada y después hay otros movimientos, el saldo de hoy va a ser lo contado más esos movimientos. La pantalla te avisa cuando pasa.

Si alguien mueve stock de esos artículos entre que calculaste y grabaste, el sistema no graba y te pide volver a calcular. Así la diferencia nunca queda mal.

## Transferencias

El depósito de destino tiene que ser distinto del de origen. La columna **Stock origen** muestra lo que hay en el depósito de origen y **Queda**, cómo queda después de la salida.

Los depósitos de otra empresa (otra base) no aparecen: esas transferencias se siguen haciendo desde Alfa Gestión.

## Modificar o anular

Buscalo en la lista y tocalo: se abre en modo consulta. Tocá [[bi:pencil]] **Modificar**, cambiá lo que haga falta y tocá **Grabar cambios** (o [[bi:x-circle]] **Cancelar** para volver sin cambios). [[bi:x-circle]] **Anular** está en el menú … de la barra de arriba. Anular no borra el comprobante: lo marca como anulado y deja de contar en el stock, igual que en Alfa Gestión.

No se pueden modificar ni anular desde acá los comprobantes que:

- tienen lotes o series, o artículos en distintos depósitos;
- se generaron desde otro comprobante (por ejemplo, la recepción de una orden de compra);
- generaron un parte de consumo de insumos o un asiento contable;
- son transferencias con viajes asociados;
- son ajustes que salieron de una toma de inventario.

## Controles

- La fecha tiene que estar dentro de la fecha operativa y ser posterior al cierre de stock (Contabilidad → Fechas de cierre).
- El depósito tiene que ser de la unidad de negocio o estar marcado como compartido.
- Si la base tiene activo **NoFacturaSinStock**, no se graban salidas que dejen el depósito en negativo.
- Si la base genera asientos de stock (**AsientosXStock**) y el motivo elegido tiene cuenta contable, el movimiento todavía se carga desde Alfa Gestión.

## Productos perecederos

Se activa en **Configuración general → Artículos → Trabajar con productos perecederos** (clave `UsaPerecederos`). Si está apagada, no se ve nada de esto.

- En el maestro de artículos, solapa Datos generales, se marca **Producto perecedero** y se cargan los **días de vencimiento**. Es el mismo dato que usa Alfa Gestión (campo Largo), así que se ve igual en los dos sistemas.
- Un artículo que pide medidas al cargar no puede ser perecedero, porque las medidas usan ese mismo dato. Si el artículo usaba lotes, al marcarlo perecedero deja de usarlos, igual que en Alfa Gestión.
- En **Movimientos de stock**, los ingresos de un perecedero (IR, SI y AJP cuando la diferencia suma) muestran la columna **Vence**. Propone la fecha del movimiento más los días del artículo y se puede cambiar. Se graba como en Alfa Gestión, en el número de lote con formato año-mes-día.
- Las salidas (VS) y las transferencias (TR) no registran vencimiento: el reporte supone que sale primero lo más viejo.

## Reportes de stock

Pantalla **Stock → Reportes de stock** (`/stock/reportes`). Reemplaza en la web a la Consulta de Stock de Alfa Gestión (ficha de stock). Cada solapa se genera sola al entrar. Los filtros están en la barra de búsqueda de arriba (texto del artículo y, con el embudo, fecha o período, depósito, rubro, familia y opciones) y el paginador también está arriba. Con [[bi:file-earmark-excel]] **Excel** bajás la solapa completa.

- **Saldos:** saldo de cada artículo por depósito a la fecha elegida (**Saldo al**), con los movimientos hasta ese día inclusive. Si la base tiene configurada la unidad de bultos, muestra también los **Bultos**, calculados con la equivalencia del artículo. Con **Depósitos en columnas** sale un renglón por artículo y una columna por depósito.
- **Movimientos del período:** saldo inicial, entradas, salidas y saldo final de cada artículo entre dos fechas.
- **Ficha de stock:** todos los movimientos de un artículo en el período, con el saldo inicial y el saldo acumulado renglón por renglón. Abajo muestra el saldo por depósito a la fecha final. Escribí el código en la barra de búsqueda y Enter, o buscalo por descripción con **F5**. Desde cualquier otra solapa, el doble clic en un renglón abre su ficha.
- **Perecederos:** el stock de los productos perecederos repartido por fecha de vencimiento, con su estado: **vencido**, **por vencer** (dentro de los días que elijas) o **vigente**. Si un ingreso no tiene el vencimiento registrado, se estima con la fecha de ingreso más los días del artículo y se marca como estimado.

El reporte no cuenta los comprobantes anulados ni los artículos suspendidos o que no controlan stock.

### Consumo vs mínimo

En **Stock → Reportes**, la solapa **Consumo vs mínimo** compara lo que se consume con el stock mínimo de cada artículo. Muestra el consumo del último día del período, el promedio diario (por defecto, de las últimas 4 semanas), el stock, para cuántos días alcanza, lo que falta para llegar al mínimo y un mínimo sugerido.

- El **Mínimo** y el **Máximo** se cambian en la misma tabla. Tocar el número sugerido lo usa como mínimo. Al terminar, tocá **Guardar cambios** (necesitás permiso de Artículos).
- Con doble clic en un renglón se abre la ficha de stock del artículo.

## Producción

Para comercios que elaboran lo que venden (panadería, confitería, rotisería, sandwichería). El recorrido es: **pedido → plan → orden → obrador → stock**, y con la confirmación de la orden entra el stock del producto. Cada orden es propia de AlfaCore: no usa la orden de producción de Alfa Gestión.

Qué pantalla usar para cada paso:

| Paso | Pantalla |
|---|---|
| Dar de alta los sectores | **Archivos › Tablas › Sectores de producción** |
| Definir qué se fabrica y con qué | Ficha del artículo, solapa **Fórmula** |
| Cargar y seguir los pedidos | **Producción → Preparación de pedidos** y **Producción → Pedidos y producción** |
| Decidir cuánto fabricar | **Producción → Plan de producción** |
| Fabricar y confirmar | **Producción → Órdenes de producción** y **Producción → Obrador** |
| Preparar, reunir y entregar | **Producción → Comandas por sector** |

### Antes de empezar: artículos, fórmulas y sectores

1. **Sectores.** Se dan de alta en **Archivos › Tablas › Sectores de producción** (código, descripción, orden y si está activo). Si cambiás la descripción de un sector, se cambia sola en los artículos, el plan, las órdenes y las comandas. Un sector en uso no se puede borrar: se desactiva y deja de ofrecerse, pero lo que ya lo tenía sigue funcionando.
2. **Fórmula del artículo.** En la ficha del artículo, solapa **Fórmula**, se cargan los insumos que lleva (es la misma fórmula que la solapa Insumos de Alfa Gestión). Hay tres casos y no se mezclan:
   - **Artículo de producción** (por ejemplo una medialuna): se fabrica antes de venderlo, tiene stock propio y entra al plan. Al venderlo baja solo su stock; los insumos se descuentan al producir, no al vender.
   - **Es combo** (por ejemplo «café con leche + 2 medialunas»): se arma al vender. No tiene stock propio y el plan lo abre en sus componentes. Exige tener fórmula. **Es combo** y **Artículo de producción** son excluyentes: al tildar una se destilda la otra. La marca **no se carga sola**: hay que tildarla artículo por artículo.
   - **Ninguno de los dos:** se arma al vender y descuenta insumos en cada venta, pero el plan no lo desglosa.
3. **Sector del artículo.** En la misma solapa se elige el **Sector de producción**. Si no se elige, toma el sector del rubro del artículo.
4. **Fórmulas de varios niveles.** Un insumo puede tener su propia fórmula (la masa de Viena lleva harina, sal y levadura). En el plan figura como **se elabora** y se suman sus ingredientes a las materias primas.

### Plan de producción

En **Producción → Plan de producción** ves cuánto conviene fabricar.

1. Elegí la **Fecha de producción** (viene mañana) y en **Pedidos de los próximos … días** cuántos días de pedidos sumar por adelantado.
2. Elegí el **Turno** (**Todo el día**, **Turno mañana** o **Turno tarde**) y, si hace falta, un sector.
3. Tocá **Calcular**. Por artículo se ven los **Pedidos**, la **Venta esperada**, el **Mínimo**, el **Stock** (si es negativo cuenta como 0), las **OP pendientes**, lo que **Falta** y **A producir**.
4. Corregí **A producir** si hace falta. Si producís por tandas, cargá la **Tanda** de cada artículo, tocá **Guardar tandas y sectores** y después **Recalcular propuesta con las tandas**: la cantidad se redondea hacia arriba a la tanda.
5. Revisá **Materias primas necesarias**. **Copiar faltantes para Compras** deja la lista (código, descripción, cantidad y unidad) lista para pegar en una planilla. Ojo con las unidades (kilos y gramos).
6. Tocá **Generar órdenes**: se crea una orden por sector (y por turno, si elegiste uno).

La cuenta de cada renglón es: **Pedidos + Mínimo + Venta esperada − Stock − OP pendientes**, redondeada a la tanda. Los pedidos que ya están **Listos** no se vuelven a producir.

**Combos y packs.** Los pedidos de un combo no tienen línea propia: se suman a sus componentes. Si 10 promos llevan 2 medialunas, la medialuna muestra 20. Si un componente lleva otra receta (la pizza del pack lleva prepizza), la receta de adentro muestra **+ N para otras recetas** y el stock y las órdenes se descuentan en cada nivel.

**Turnos.** El turno **mañana** toma los pedidos que se entregan antes de la hora de corte; el turno **tarde**, el resto, y parte de lo que sobra de la mañana. La hora de corte se configura (ver más abajo). Una orden sin turno cuenta como de la mañana.

**Venta esperada.** Con **Sumar venta esperada** se agrega lo que se suele vender ese día de la semana en el mostrador (promedio de las últimas semanas). Con **Mostrador sin encargos** el promedio no cuenta las ventas que salieron de un pedido, porque esas ya están en los pedidos del plan.

**Si cargan pedidos después de generar las órdenes**, tocá **Calcular** y **Actualizar pedidos**: reparte el stock y las órdenes abiertas entre los pedidos y vincula los nuevos con la orden que ya existe, sin generar otra.

### Eventos y planificar mostrador

Para fechas especiales (Nochebuena, Día de la Madre) donde el promedio de semanas no sirve.

- **Eventos.** En el panel **Eventos** del plan tocá **Agregar evento** y completá el nombre, las fechas del evento, desde qué fecha del año anterior se compara y el porcentaje de aumento o baja. Al calcular el plan de esas fechas con **Sumar venta esperada**, la venta esperada es la del mismo día del año anterior más el porcentaje, menos los encargos que ya están cargados, y aparece el aviso con el nombre del evento. **Quitar** borra el evento; desmarcar **Activo** lo deja guardado pero sin usar. No se guarda un evento sin nombre ni con fecha de comparación igual o posterior a la del evento.
- **Planificar mostrador (evento, promedio y encargos).** Es un panel que arma el cálculo en tres columnas editables: encargos, mostrador previsto y stock aplicable. Elegí el criterio: **Mismo evento del año anterior**, **Objetivo total del mismo evento** (el mostrador previsto es el total menos los encargos, nunca negativo) o **Promedio de los últimos días equivalentes** (no necesita evento). Podés corregir a mano encargos, referencia, stock o tanda: **Fabricar** y el total se recalculan en el momento. **Generar órdenes** crea las órdenes con lo que figura en **Fabricar** e **Imprimir** saca la hoja.

### Órdenes de producción

En **Producción → Órdenes de producción** está cada orden con su turno, sus artículos, sus materias primas y **Para qué se produce** (qué pedidos cubre y cuánto queda para mostrador y reposición). El filtro **Solo abiertas** esconde las ya confirmadas o anuladas.

- **Imprimir hoja** imprime la orden elegida.
- **Iniciar producción** la pasa a **En producción**; sus pedidos pasan a **En preparación**.
- **Confirmar producción**: cargá la cantidad que salió de verdad. El producto ingresa al stock con un comprobante **IR** y, si tu empresa lo tiene configurado, salen las materias primas con un comprobante **VS**. Necesitás el permiso de **Movimientos de stock**. Un pedido pasa a **Listo** cuando lo producido alcanza para completarlo; si salió menos, queda con su porcentaje de avance.
- **Anular** sirve mientras la orden no esté confirmada: sus pedidos vuelven a **Nuevo** y deja de contar como orden pendiente.
- **Ver rendimiento y merma** compara lo planificado contra lo producido entre **Desde** y **Hasta** (las órdenes anuladas no cuentan).

### Obrador

**Producción → Obrador** es la pantalla para tablet, con botones grandes: las órdenes abiertas **para hoy y atrasadas** y las de mañana, con botones por sector y el turno de cada una. Tocá **Empezar**, ajustá la cantidad real con **−** y **+** y tocá **Terminé** para confirmarla.

### Pedidos, comandas y entrega

Los pedidos se siguen en **Ventas**, no en Stock:

- **Preparación de pedidos** muestra cada nota de pedido en su columna (Nuevo, Planificado, En preparación, Listo, Entregado) con la marca roja **Atrasado**.
- **Pedidos y producción** reúne el día completo: mandar a producción, preparar, reunir y entregar.
- **Comandas por sector** tiene cuatro solapas: **Comandas** (un ticket por pedido y sector, con QR), **Cierre por sector** (se escribe o se lee con la cámara el QR, se cargan operario, bultos y ubicación y se toca **Marcar terminado**), **Pedidos internos** (lo que un sector le pasa a otro, con **Enviado** y **Recibido**) y **Reunión de bultos (F9)** (se reúnen los bultos de cada sector y se avisa que el pedido puede pasar por Caja).

Un pedido interno pendiente puede bloquear el cierre del sector que lo espera. Es configurable (ver más abajo).

### Configuración

Las opciones del módulo están en la configuración de la empresa; las claves se buscan por su nombre.

| Clave | Para qué sirve |
|---|---|
| `PROD_DESCUENTA_INSUMOS` | Con `SI`, al confirmar una orden salen las materias primas (VS). Si la unidad de la fórmula no coincide con la del artículo, no confirma y avisa. |
| `PROD_HORA_CORTE_TURNO` | Hora que separa el turno mañana del turno tarde. |
| `PROD_USA_VENTA_ESPERADA` y `PROD_SEMANAS_VENTA_ESPERADA` | Si el plan abre sumando la venta esperada y cuántas semanas promedia. |
| `PROD_MOSTRADOR_SIN_ENCARGOS` | Con `NO`, el plan abre con **Mostrador sin encargos** desmarcado. |
| `PROD_DIAS_ANTICIPO_PLAN` y `PROD_DIAS_ATRASADOS_PLAN` | Cuántos días de pedidos por adelantado y de atrasados entran al plan. |
| `PROD_INTERNOS_BLOQUEAN_CIERRE` | Con `NO`, un sector puede cerrar un pedido aunque le falte recibir un pedido interno. |
| `PROD_AVISO_LISTO_WHATSAPP` y `PROD_WA_LISTO_PLANTILLA` | Avisar por WhatsApp al cliente cuando el pedido está listo. Requiere una plantilla de solo texto aprobada por Meta con tres datos: cliente, pedido y entrega. Con `PROD_WA_LISTO_PRUEBA` se manda solo a un celular de prueba. |

### Si algo no sale

- **El artículo no aparece en el plan:** abrí su ficha y revisá que tenga la fórmula y esté tildado **Artículo de producción**.
- **Un combo no suma a sus componentes:** falta tildar **Es combo** en el combo, o el componente no está marcado como artículo de producción.
- **No deja confirmar la producción:** falta el permiso de **Movimientos de stock**, o con el descuento de insumos activado hay una unidad de la fórmula sin equivalencia.
- **Pedidos que no figuran en la orden:** tocá **Actualizar pedidos** en el plan.
- **Una cantidad de materias primas parece mal:** revisá las unidades de la fórmula (kilos contra gramos).
