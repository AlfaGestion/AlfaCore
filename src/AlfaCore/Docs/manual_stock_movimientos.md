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

Para comercios que elaboran lo que venden. El recorrido es: **pedido → plan → orden → confirmación**, y con la confirmación entra el stock. Entran al plan los artículos que tienen tildado **Artículo de producción** (ficha del artículo → **Fórmula**). Los pedidos se siguen en **Ventas → Preparación de pedidos**.

### Plan de producción

En **Stock → Plan de producción** ves cuánto conviene producir.

1. Elegí la **Fecha de producción** y cuántos días de pedidos sumar por adelantado. Con **Sumar venta esperada** se agrega lo que se suele vender ese día de la semana.
2. Tocá **Calcular**. Por artículo se ven los pedidos, la venta esperada, el mínimo, el stock (si es negativo cuenta como 0), las órdenes pendientes, la necesidad y **A producir**, que se puede corregir.
3. Si producís por tandas, cargá la **Tanda** de cada artículo, tocá **Guardar tandas y sectores** y **Recalcular propuesta con las tandas**.
4. Revisá **Materias primas necesarias**. **Copiar faltantes para Compras** deja la lista lista para pegar en una planilla. Ojo con las unidades (kilos y gramos).
5. Tocá **Generar órdenes**: se crea una orden por sector.

Si cargan pedidos después de generar las órdenes, tocá **Calcular** y **Actualizar pedidos** para vincularlos.

### Sectores de producción

Los sectores se dan de alta en **Archivos › Tablas › Sectores de producción**. Para elegir el sector de cada rubro, abrí **Sectores de producción** en la pantalla del plan, asignalos y tocá **Guardar sectores**. Si un artículo va a otro sector que el de su rubro, se cambia en la columna **Sector** del plan o en la solapa **Fórmula** del artículo.

### Órdenes de producción

En **Stock → Órdenes de producción** está cada orden con sus artículos, sus materias primas y **Para qué se produce** (qué pedidos cubre).

- **Imprimir hoja** imprime la orden elegida.
- **Iniciar producción** la pasa a En producción.
- **Confirmar producción**: cargá la cantidad que salió de verdad. El producto ingresa al stock y, si tu empresa lo tiene configurado, salen las materias primas. Necesitás permiso de **Movimientos de stock**.
- **Anular** sirve mientras no esté confirmada.
- **Ver rendimiento y merma** compara lo planificado contra lo producido entre **Desde** y **Hasta**.

### Obrador

**Stock → Obrador** es la pantalla para tablet: las órdenes abiertas para hoy, las atrasadas y las de mañana, con botones por sector. Tocá **Empezar**, ajustá la cantidad real con **−** y **+** y tocá **Terminé** para confirmarla.
