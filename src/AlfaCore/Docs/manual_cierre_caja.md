# Caja y Bancos

El módulo Caja y Bancos tiene el tablero, los movimientos de caja y bancos, el cierre de caja y las conciliaciones (bancaria y de tarjetas), que tienen su propio manual.

## Tablero de Caja y Bancos

Resumen del período elegido en el buscador de la barra superior: el **Flujo diario de caja** (ingresos y egresos por día) y los **Movimientos recientes**. El campo **Buscar en el detalle** filtra los movimientos por texto.

## Movimientos de caja y bancos

En **Caja y Bancos > Movimientos** se cargan los movimientos que no salen de una factura, cobranza u orden de pago: es la misma opción que **Movimientos de Caja y Banco** del Alfa Gestión y graba igual, así que lo cargado acá se ve en los informes y consultas de siempre. La lista muestra todos los comprobantes del período que movieron medios de pago (cobranzas, pagos, ventas de contado y los cargados acá), con los medios que usó cada uno y lo que entró y salió. Arriba hay una tarjeta por medio de pago (efectivo, bancos, cheques de terceros, tarjetas y, si hubo, documentos, retenciones y otros) con lo que entró, lo que salió y el neto del período: tocalas para sumar o sacar medios del filtro (sin ninguna elegida se ven todos). Las retenciones no cuentan como medio de pago salvo que lo pidas en los filtros. En el buscador de la barra superior se filtra por período, uno o varios medios de pago, una o varias cuentas de medios (una caja, un banco), caja, unidad de negocio, número, concepto, cheque o importe; en **Comprobantes** se elige ver solo los cargados en Caja y Bancos. En **Imputación** se eligen cuentas de contrapartida (una cuenta título incluye a todas sus cuentas): así, eligiendo el título de gastos, se ve qué gastos se pagaron en el período y con qué medio, con el total imputado al pie. **Mostrar imputación** agrega debajo de cada comprobante sus cuentas de imputación (el debe bajo Egresos, el haber bajo Ingresos). Al pie de la lista están los totales de todo lo filtrado, y **Excel** y **PDF** exportan todo lo filtrado (todas las páginas). Ojo: un pago a proveedor se imputa a la cuenta del proveedor; el gasto está en la factura de compra. Tocá un movimiento para verlo con su asiento; solo los cargados acá se pueden anular.

### Cargar un movimiento

1. Tocá **Nuevo movimiento** y elegí la operación: **Ingreso de caja**, **Egreso de caja**, **Depósito de cheques**, **Ingreso de banco**, **Egreso de banco** o **Emisión de cheques**. Si una aparece como *No disponible*, falta configurar su comprobante (EQU_CYB_…) o su talonario contable.
2. Revisá la fecha y el concepto. Un administrador puede elegir otra unidad de negocio y caja; el resto graba en las suyas.
3. Cargá los renglones: el medio (o la cuenta bancaria), la imputación, el importe y, si querés, un concepto propio del renglón y los centros de costo de la imputación. Si la cuenta es en moneda extranjera se carga la cantidad y la cotización del día. **Enter** agrega el renglón.
4. Abajo se ve el asiento que se va a grabar, con los avisos. Tocá **Grabar** y confirmá: el número de comprobante se asigna al grabar.

No se graba si la fecha está fuera del ejercicio abierto o de las fechas habilitadas, si la caja ya está cerrada en esa fecha o si la cuenta tiene una conciliación bancaria que cubre la fecha.

### Cheques de la cartera

En un **Egreso de caja** con la cuenta de cheques de terceros y en el **Depósito de cheques**, los cheques no se tipean: elegí la imputación (en el depósito, la cuenta bancaria), tocá **Elegir cheques de la cartera**, tildalos y tocá **Agregar**. Cada cheque es un renglón. En un **Ingreso de caja** con la cuenta de cheques se cargan banco, serie, número, fecha de pago, clearing y, si se tiene, el CUIT del librador; el cheque queda en la cartera.

### Emitir cheques

En **Emisión de cheques** se elige la cuenta bancaria (solo aparecen las que tienen chequera) y se propone el próximo número libre de la serie. El número tiene que estar dentro de una chequera de esa cuenta y no puede estar ya emitido; al agregar un renglón se propone el siguiente.

### Anular un movimiento

Abrí el movimiento y tocá **Anular** (en el menú de más acciones). Se borra el asiento y los cheques de terceros que habían salido vuelven a la cartera. No se puede anular si alguno de sus cheques ya salió de la cartera, si está conciliado, si la caja ya se cerró en esa fecha o si la fecha está fuera de las habilitadas; tampoco los movimientos que generaron otros procesos (se anulan desde ahí). Para corregir un movimiento, anulalo y cargalo de nuevo.

## Cierre de caja

Entrá a **Caja y Bancos → Cierre de caja**.

1. Seleccioná la fecha operativa. La lista de cajas muestra las que tienen movimientos ese día.
2. Elegí una **Unidad de negocio** para consultar un local, o **Todas las unidades**. La lista de cajas se ajusta a esa selección.
3. Elegí una caja o **Todas las cajas**.
4. Marcá las secciones que necesitás y tocá [[bi:arrow-clockwise]] **Cargar** (el botón azul de arriba a la izquierda).

El informe muestra saldos consolidados, tarjetas, cobranzas y ventas en cuenta corriente,
efectivo, acumulados de ventas, transferencias, ingresos y egresos. Las casillas agregan
comprobantes cancelados, ventas por producto o rubro, detalle de ventas/cobranzas y
detalle diario o mensual. Mensual toma el mes de la fecha seleccionada.

Las ventas por rubro y por producto corresponden a todas las cajas de la unidad seleccionada y de la fecha.
Cada sección tiene sus propias flechas [[bi:chevron-left]] **Página anterior** y [[bi:chevron-right]] **Página siguiente**. **Total general**
incluye todos los registros de esa sección, aunque se muestre una sola página.

Cambiar filtros no altera el resultado ya cargado hasta presionar **Cargar**.
Si falla una sección, tocá **Reintentar** en esa sección. Este informe consulta movimientos existentes;
no graba ni confirma un cierre.

Mientras se consulta una sección aparece una franja amarilla con **Leyendo…** y un indicador
animado. Esperá a que desaparezca: una consulta en curso todavía no es un resultado vacío.

## Filtros, Excel y envíos

Tocá el embudo [[bi:funnel-fill]] (**Filtros del cierre**) en la barra de arriba para elegir fecha, unidad de negocio, caja y secciones, y tocá [[bi:arrow-clockwise]] **Cargar**.

Los botones de la barra de arriba:

- [[bi:file-earmark-excel]] **Excel** descarga todas las filas de las secciones seleccionadas, con una hoja por sección y otra con los filtros. Se usan los filtros del último informe cargado. 
- [[bi:envelope]] **Email** permite indicar un destinatario y enviar el Excel adjunto, usando el correo configurado en Configuración general. 
- [[bi:whatsapp]] **WhatsApp**: buscá la conversación por nombre o teléfono con [[bi:search]] **Buscar**, elegila y tocá [[bi:send]] **Enviar Excel**. Si hace falta una plantilla aprobada y no hay, [[bi:plus-circle]] **Crear plantilla** te lleva a crearla. Después revisá el estado del envío en Conversaciones.

 Estos envíos requieren la configuración y los permisos correspondientes.
