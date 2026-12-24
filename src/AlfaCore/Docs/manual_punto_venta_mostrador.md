# Punto de Venta: Mostrador, delivery y take away

El **Mostrador** es la pantalla de venta rápida del Punto de Venta: cargás los artículos, elegís el cliente, cobrás con uno o varios medios de pago y sale el comprobante (factura electrónica con CAE de ARCA, proforma, remito o nota de pedido). Desde el mismo lugar se manejan la caja (apertura, corte X y cierre) y los pedidos de **delivery** y **take away**.

El modo **Salón** (mesas, cocina y carta QR) tiene su propio manual: **Punto de Venta: Salón y carta QR**. Cuando cobrás una mesa, el cobro se hace en esta misma pantalla.

## Antes de empezar

Lo prepara una sola vez el administrador, en **Ventas → Punto de Venta → Agregar o editar puntos**:

1. Tocá **+ Nuevo** y completá **Código** (hasta 4 caracteres, por ejemplo 001) y **Nombre**.
2. Elegí el **Modo**: *Mostrador* para la venta en caja, *Delivery* o *Take Away* para pedidos, *Salón* para mesas.
3. En **Comprobante habitual** elegí con qué comprobante arranca la pantalla (normalmente factura electrónica).
4. En **Sucursal** elegí el punto de venta fiscal dado de alta en ARCA. No puede repetirse entre dos puntos de venta. Si lo dejás en *Usar configuración general*, se usa la sucursal configurada para el POS.
5. En **Lista de precios** elegí la lista con la que vende ese punto de venta. Sin lista, usa los precios del maestro de artículos. Un cliente que tiene lista propia sigue usando la suya.
6. En **Clase de precio** elegí qué precio (1 a 8) usa. Si lo dejás en *Usar configuración general*, toma la clase de la configuración.
7. En **Rubros que vende** marcá los rubros de ese punto de venta (por ejemplo, la librería solo *Librería*). El catálogo y los rubros del Mostrador, y la carta QR del salón, muestran solo esos artículos. Sin marcar ninguno (*Todos*) se ven todos.

Para ordenar la pantalla con familias, rubros y artículos, editá el punto de venta, abrí la solapa **Catálogo** y elegí **Editar familias, rubros y artículos**. Esa opción abre el POS en modo edición de la botonera; allí podés ordenar, reemplazar y guardar los botones sin vender artículos.
8. Dejá marcado **Activo** y tocá **Guardar**.

Además conviene revisar:

- **Caja del usuario:** el turno de caja del mostrador usa la caja asignada a cada usuario (en la ficha del usuario). Si no tiene ninguna, usa la caja 1.
- **Medios de pago:** son las cuentas contables marcadas como medio de pago. Si se configuran los *medios más utilizados*, la cobranza muestra solo esos, en ese orden.
- **Consumidor final:** tiene que estar configurada la cuenta de consumidor final; es el cliente con el que arranca cada venta.
- **Correo saliente:** para mandar comprobantes por email tienen que estar cargados los datos del servidor de correo en la configuración.
- **Mercado Pago Point:** si cobrás con lector Point, configurá los lectores de cada punto de venta.

## Elegir el punto de venta

En **Ventas → Punto de Venta** aparecen como tarjetas los puntos de venta activos, con su modo. Tocá el tuyo:

- **Mostrador** abre la pantalla de venta.
- **Salón** abre el plano de mesas.
- **Delivery / Take Away** abre el tablero de pedidos.

El sistema recuerda el último punto de venta que usaste en ese equipo.

Arriba, en la pantalla de venta, ves el punto de venta, la sucursal, tu usuario, el comprobante elegido y los datos del cliente (documento, condición de IVA, lista de precios y clase).

## Abrir la caja

Para cobrar tiene que haber un **turno de caja abierto** para tu caja en ese punto de venta. Si no lo hay, arriba aparece el aviso *No hay un turno abierto…* y el botón **Cobrar** queda deshabilitado.

1. Tocá **Abrir caja** (en el aviso o en el menú ☰).
2. Cargá el **Saldo inicial**: el efectivo con el que arranca la caja. Si preferís, completá el **conteo de billetes y monedas** y el total contado pasa solo al saldo.
3. Si querés, agregá una observación y tocá **Abrir caja**.

Solo puede haber un turno abierto por caja. El saldo inicial no puede ser negativo.

## Buscar y cargar artículos

- **Buscar:** escribí en *Buscar artículos…* y tocá **Buscar** (o Enter). Podés escribir varias palabras: aparecen los artículos que tienen todas, en el código, la descripción o los códigos de barras. Los artículos suspendidos no aparecen.
- **Rubros:** con *Todos los rubros* filtrás el catálogo por rubro.
- **Agregar:** tocá la tarjeta del artículo. Cada toque suma una unidad.
- Al bajar se van cargando más artículos.

Cada tarjeta muestra el precio según la lista y la clase de precio del cliente. Si el artículo está en oferta vigente, se ve el precio anterior tachado y el de oferta. Las etiquetas *Pesable* y *Sin stock* avisan esas situaciones (se puede vender igual).

## Lector de códigos y cantidades

El campo **Código o código de barras** (junto al carrito) es para el lector o para tipear el código y apretar Enter. El cursor vuelve solo a ese campo después de cada acción, así que podés escanear un producto tras otro.

- Busca por código exacto del artículo o por cualquiera de sus códigos de barras.
- Para cargar varias unidades de una vez escribí **cantidad*código**, por ejemplo `3*7791728001723`.
- Para cargar una cantidad negativa (por ejemplo en una nota de crédito) escribí `-3*código`. Si hay clave de cancelación configurada, te la pide.

## Artículos sin precio o manuales

- Si un artículo tiene precio 0, al agregarlo se abre **Ingresar precio** para que cargues el precio de esa venta.
- Los códigos especiales `*`, `***` y `****` abren **Cargar artículo manual**: escribís la descripción y el precio unitario. Sirve para vender algo que no está en el maestro.

## Modificar el carrito

- Con **−** y **+** de cada línea cambiás la cantidad; si llega a cero, la línea se quita. El ícono de papelera la elimina.
- Tocando la línea se abre el detalle: ahí podés escribir la cantidad exacta (admite decimales, por ejemplo para pesables) o eliminarla.
- **Vaciar carrito** (menú ☰ o Ctrl+B) borra todos los artículos y los pagos cargados, previa confirmación.

Si se cierra el navegador o se corta la conexión en medio de una venta, al volver a entrar el sistema pregunta si querés **recuperar el comprobante pendiente** con sus artículos. Los pagos no se recuperan: hay que cargarlos de nuevo.

En el celular la pantalla cambia: primero ves los artículos con − / + en cada tarjeta y abajo [[bi:arrow-right]] **Ver carrito**; desde el carrito tocás **Cobrar**.

## Elegir el cliente

Cada venta arranca con **Consumidor final**. Para cambiarlo tocá el botón del cliente, debajo del carrito:

- En [[bi:search]] **Buscar cliente** escribí código, CUIT, nombre o teléfono. Con las flechas ↑ ↓ te movés y con Enter lo elegís.
- La **x** del botón vuelve a consumidor final.

Al cambiar de cliente se recalculan los precios del carrito con su lista y clase de precio. La letra de la factura (A o B) la decide el sistema según la condición de IVA del cliente; no se elige a mano. Al terminar la venta el cliente vuelve solo a consumidor final.

## Cargar un cliente nuevo

En la pestaña [[bi:person-plus]] **Nuevo cliente** (o con **Ctrl+F**, que abre directo con el cursor en el CUIT):

- **Habitual:** se da de alta como cliente. Obligatorios: CUIT/DNI, nombre o razón social, domicilio, provincia, país y localidad.
- **Eventual:** no se crea un cliente; la venta va a la cuenta de consumidor final, pero los datos que cargues (nombre, documento, etc.) salen impresos en el comprobante y se informan a ARCA.

Con el CUIT de 11 dígitos tocá **Consultar ARCA** (o Enter en el campo): completa razón social, domicilio, provincia, condición de IVA y tipo de documento.

Si el CUIT ya existe, te avisa y podés **Usar este cliente** o **Ignorar y crear nuevo**.

## Tipo de comprobante

En **Comprobante:**, arriba, elegís qué vas a emitir. Arranca con el comprobante habitual del punto de venta:

- **EFC · Factura electrónica** y **NC · Nota de crédito:** se autorizan en ARCA y llevan CAE.
- **FP · Factura proforma** y **NCFP · Nota de crédito proforma:** solo aparecen si la empresa usa proforma y tu usuario tiene permiso.
- **RM · Remito interno** y **NP · Nota de pedido:** el botón pasa a decir **Generar**. Quedan pendientes de facturar: no piden medio de pago ni generan cobranza ni asiento.

Una nota de crédito siempre corrige una venta anterior: al elegirla, el sistema te pide cuál (ver *Anular una venta o hacer una devolución*).

## Gestionar encargos y notas de pedido

En el modo **Mostrador / Producción**, abrí **☰ → Nuevo encargo** para seleccionar la **NP** y cargar el pedido con el mismo carrito comercial del mostrador. Abrí **☰ → Gestionar encargos** para consultar las notas de pedido comerciales pendientes. La pantalla carga primero el listado; las cobranzas y el detalle de artículos se consultan recién al abrir una nota, para que la consulta sea más rápida. La opción **☰ → Producción** abre el mismo circuito filtrado a NP comerciales pendientes y sirve como monitor operativo de solo lectura.

Al generar una NP se solicita **nombre y apellido** y **teléfono**. El **DNI/documento** es opcional y también se puede usar para buscar encargos. Se puede registrar fecha y hora previstas. La casilla **Enviar a domicilio** distingue el envío del retiro en el local; al activarla son obligatorios domicilio y localidad. Si se configura **Máximo de entrega (km)** en la configuración del POS, el sistema compara la localidad con `TA_DistLocalidades` y rechaza la NP cuando supera el límite o no existe una distancia configurada.

La opción **Relaciona Cobranzas con Notas de Pedidos** (`RelacionaCBaNP`) se administra en **Ventas → Carga de comprobantes**. Solo con valor `SI` se considera permitido relacionar una cobranza/anticipo con una NP; con `NO`, el servidor rechaza cualquier intento de cargarlo. El alta financiera de anticipos continúa protegida hasta homologar el circuito contable `CBCT` legacy.

- Buscá por número de nota, cuenta, nombre o teléfono del cliente.
- Cada nota muestra cliente, fecha, importe y fecha de entrega cuando fue informada.
- Al abrirla podés revisar artículos, cantidades preparadas, teléfono, observaciones, cobranzas relacionadas y el historial de acciones.
- Desde el detalle podés imprimir la **nota de pedido** o un **ticket general de producción**. El ticket de producción muestra únicamente cliente, entrega, observaciones y cantidades pendientes; no incluye precios ni cobranzas.
- El avance se calcula desde las cantidades preparadas de las líneas: **Pendiente**, **En preparación** o **Listo**. Es un estado operativo separado del estado contable de la NP.
- Desde el detalle podés abrir **Abrir facturación de esta NP**. La pantalla de Carga de Comprobantes queda filtrada por esa nota; allí se revisan cantidades, pendientes, simulación, permisos y confirmación antes de grabar.
- Cuando se facturan todos los renglones, la consulta muestra la marca **FACTURADA ✓**. En ese estado no se permite volver a facturar, pero sí corregir los datos del pedido; también aparece **Marcar entregado y finalizar**. Al confirmarlo, el pedido queda **FINALIZADO** y deja de estar pendiente.
- Al generar una **NP**, podés informar fecha y hora de entrega y observaciones. La nota queda pendiente de facturar y no genera cobranza ni asiento.
- Si la factura se hizo fuera de este punto de venta, tildá **Ya facturada** antes de generar la NP. Después, en la consulta, la nota mostrará **FACTURADA ✓** y solo permitirá **Marcar entregado y finalizar**.

Los anticipos se muestran como **verificados** únicamente cuando la relación con la nota y el importe disponible fueron confirmados. Si aparece **No verificado**, no uses ese importe como seña hasta validarlo en el circuito contable.

## Cobrar

Tocá **Cobrar** (o **F2**). Se abre la **Cobranza** con el total arriba y, a medida que cargás pagos, el **vuelto** o lo que **falta**.

1. Elegí el medio de pago: tocá uno de los botones o escribí su código o descripción y apretá Enter.
2. El **Importe** ya viene con lo que falta; cambialo si te pagan una parte con otro medio. Enter o **Agregar** lo suma a *Pagos aplicados*.
3. Repetí si paga con varios medios (por ejemplo una parte en efectivo y otra con tarjeta).
4. Tocá **ACEPTAR E IMPRIMIR** o **ACEPTAR** (F2).

Reglas de la cobranza:

- Lo cobrado tiene que cubrir el total.
- Solo el **efectivo** puede superar el total y dar vuelto. Con otros medios no podés pasarte de lo pendiente.
- Si no agregaste ningún pago, **ACEPTAR** usa el medio y el importe que están en pantalla.
- Las proformas pueden estar limitadas a cobrarse solo en efectivo, según la configuración.
- Para quitar un pago tocá la **×** de la línea. Si hay clave de cancelación configurada, te la pide (también para cancelar la cobranza o salir del punto de venta).

Mientras graba, el botón dice *Grabando…*: no lo vuelvas a tocar.

## Mercado Pago Point

Si la caja está configurada para informar el medio al Point, elegí la cuenta de QR o la de tarjeta según cómo quiera pagar el cliente. El lector recibe el importe y el medio seleccionado. Para otros medios habilitados en Point, el cliente elige en el lector.

1. Si el punto de venta tiene más de un lector, elegí cuál usar.
2. Aparece *Cobrando con Mercado Pago*: el cliente paga en el lector.
3. Cuando el pago cubre el total, la venta se graba sola.

Si el cliente pagó en cuotas con recargo, la diferencia aparece como **Recargo Point** y se agrega a la factura. Si el pago se cancela o falla, podés **Reintentar** o **Cancelar**. El importe mínimo es de $15.

Si el pago quedó aprobado en Mercado Pago pero la venta no se pudo grabar, la cobranza no se puede cerrar: tocá **Aceptar** para reintentar solo la grabación (no se vuelve a cobrar).

## Factura electrónica (ARCA)

Al aceptar una factura o nota de crédito electrónica aparece el panel de **ARCA** con los pasos: numeración, grabación, envío a ARCA para obtener el CAE, asiento y cobranza. Indica si se está trabajando en **producción** o en **prueba / homologación**.

**No cierres la ventana ni vuelvas a tocar Aceptar** mientras dure.

Si ARCA no autoriza el comprobante, según la configuración de la empresa:

- La venta no se completa y te muestra el motivo; el comprobante queda grabado sin cobranza para reintentar.
- O la venta se completa con el **CAE pendiente** y se reintenta después (ver **Después de la venta**).

## Después de la venta

Arriba aparece un aviso verde con el comprobante y el total, y se abre el **Recibo**:

- [[bi:printer]] **Imprimir recibo:** imprime el comprobante con el diseño de la empresa. Con **ACEPTAR E IMPRIMIR** se imprime directo.
- [[bi:envelope]] **Enviar por email:** viene con el email del cliente; podés cambiarlo y tocar **Enviar**.
- **QR:** el cliente lo escanea con el celular y ve su factura.
- **CAE:** muestra el número y su vencimiento. Si dice *CAE pendiente* o *sin autorización*, **no entregues el comprobante como factura** hasta regularizarlo: tocá **Reintentar CAE**.
- [[bi:arrow-right-circle]] **Nuevo comprobante** deja todo listo para la venta siguiente.

Si el navegador muestra el cuadro de impresión cada vez, se puede configurar el equipo para que imprima directo (Chrome en modo *kiosk printing*); consultá con soporte.

## Anular una venta o hacer una devolución

Una venta con factura electrónica no se borra: ARCA no lo permite. Se deja sin efecto con una **nota de crédito**, por el total o solo por lo que se devuelve.

1. Abrí el menú ☰, arriba a la derecha, y tocá **Nota de crédito (NC)** (o **Ctrl+N**). Si la venta era una proforma, elegí **Nota de crédito proforma (NCFP)**. Si la empresa configuró una clave para notas de crédito, te la pide.
2. Se abre **Comprobante origen** con las últimas ventas del cliente elegido. Buscá la venta por número o tildá **Buscar en todos los clientes**, y tocá **Elegir**. Arriba queda a la vista: *NC · origen: …*.
3. Cargá los artículos que se devuelven, con su cantidad. Si se anula toda la venta, cargá todo lo que tenía.
4. Tocá **Cobrar**, elegí cómo le devolvés la plata (efectivo, transferencia…) y aceptá. La nota de crédito se autoriza en ARCA como una factura.

Después la pantalla vuelve sola al comprobante habitual para la venta siguiente.

Si la venta quedó con *CAE pendiente*, no hagas una nota de crédito: tocá **Reintentar CAE** (ver *Después de la venta*). Si no tenés **Nota de crédito** en el menú, tu usuario no tiene ese comprobante habilitado: pedíselo a quien administra el sistema.

## Reimprimir comprobantes

Menú ☰ → **Reimprimir comprobantes** (o **Ctrl+P**). Elegí el rango de fechas (por defecto hoy) y tocá **Buscar**. Se listan del más reciente al más viejo; al tocar uno se abre el recibo para imprimirlo o mandarlo por email. Las copias salen marcadas como **REIMPRESION**.

## Corte X y cierre de caja

Desde el menú ☰:

- [[bi:clipboard-check]] **Corte X:** arqueo parcial, por ejemplo en un cambio de cajero. Muestra el saldo inicial y el **saldo teórico** (saldo inicial más el efectivo cobrado en el turno). Podés contar el efectivo, cargar una observación (por ejemplo *relevo a Juan*) y tocar **Registrar corte X**. Te muestra la diferencia. **No cierra la caja.**
- [[bi:lock]] **Cerrar caja:** al final del turno. Contá el efectivo (con la grilla de billetes o cargando el total) en **Saldo final declarado**; se muestra la **diferencia** contra el saldo teórico. Para volver a vender hay que abrir un turno nuevo.

### Transferir a la caja recaudadora al cerrar

En la misma ventana de [[bi:lock]] **Cerrar caja**:

1. **Fondo que queda en la caja:** el efectivo que se deja para el turno siguiente (propone el saldo inicial del turno). La próxima **Abrir caja** lo propone como saldo inicial.
2. **Transferir a otra caja:** viene marcado y con la caja configurada en *TPV_CAJADESTINO* (por ejemplo, la caja recaudadora). Podés elegir otra.
3. La tabla muestra el saldo del turno de cada medio de pago (efectivo, tarjetas, cheques, débito) y cuánto se transfiere. El efectivo propuesto es **lo contado menos el fondo que queda**; el resto se pasa completo. Podés corregir cualquier importe o poner 0.
4. Tocá **Cerrar caja y transferir**. Al terminar te muestra el comprobante de la transferencia (por ejemplo *CJA 0001-00000016X*), el importe y el fondo que quedó.

La transferencia queda grabada igual que la del sistema de escritorio (Caja y Bancos → Transferencias), así que se ve en el cierre de caja y en los informes de la caja destino. Para cerrar sin transferir, desmarcá **Transferir a otra caja**.
- [[bi:cash-coin]] **Ver saldos por caja:** las cajas abiertas en ese punto de venta, con su usuario, desde cuándo están abiertas y su saldo teórico.

## Ingresos y egresos de caja

Menú ☰ → [[bi:cash-stack]] **Ingresos/Egresos de caja**, para registrar plata que entra o sale de la caja sin ser una venta (un retiro, un pago a un proveedor, un aporte de cambio):

1. Elegí **Ingreso** o **Egreso** y cargá el importe.
2. En **Imputación** elegí la cuenta contra la que va el movimiento.
3. Si querés, escribí el motivo y tocá **Confirmar**.

En [[bi:journal-text]] **Detalle de caja** ves los movimientos del día: el saldo por cuenta y las listas de ingresos y egresos, con hora y usuario.

## Pedidos de delivery y take away

Los puntos de venta en modo **Delivery** o **Take Away** trabajan desde el **tablero de pedidos**, que se abre al elegir ese punto de venta en el selector:

1. Tocá **+ Nuevo pedido**.
2. Elegí la **modalidad**: *Delivery* (envío) o *Take Away* (retira en el local).
3. Buscá el **cliente** (desde 3 letras, por nombre, CUIT o teléfono).
4. En delivery son obligatorios el **teléfono**, la **dirección** y la **fecha y hora de entrega**. En take away la hora de retiro es opcional (vacía = lo retira ahora).
5. Agregá observaciones si hace falta y tocá **Aceptar y cargar artículos**.

Se abre el Mostrador con un aviso arriba con los datos del pedido. Cargá los artículos y tocá **Guardar pedido**: se guarda sin cobrar y volvés al tablero. Para salir sin guardar, tocá [[bi:arrow-left]] **Volver a pedidos** en el aviso.

En el tablero cada pedido muestra su estado: *Pendiente*, *En preparación*, *Listo*, *En camino* (solo delivery), *Entregado* o *Anulado*. Desde ahí:

- Cambiás el estado a medida que avanza.
- **Cargar artículos** agrega o cambia lo pedido.
- **Cerrar** abre directamente la cobranza en el Mostrador. Al grabar, el pedido pasa a *Entregado* con su comprobante. Necesita un turno de caja abierto.
- **Cancelar** anula el pedido.

## Informe del punto de venta

En **Ventas → Punto de Venta → Informe punto de venta** ves cuánto se vendió:

- Arriba: total vendido, cantidad de comprobantes y puntos de venta.
- La tabla de ventas por unidad de negocio, con comprobantes, clientes, ticket promedio y total.
- Con la barra de búsqueda elegís el período (hoy, mes actual, mes anterior, últimos 30 días, etc., o un rango de fechas), y filtrás por cliente, usuario, comprobante o unidad. Tocá [[bi:search]] **Aplicar**.
- Con las opciones agregás el **resumen mensual**, la **venta por productos**, el **detalle por rubro**, el **detalle de cobranzas** y el **detalle de ventas** (hasta 500 comprobantes; tocando uno se abre el comprobante).

## Atajos de teclado

- **Ctrl+F:** cliente nuevo, con el cursor en el CUIT para consultar ARCA.
- **Ctrl+B:** vaciar el carrito.
- **F2:** cobrar o grabar; con una ventana abierta, acepta o guarda lo de esa ventana (igual que en Alfa Gestión).
- **Ctrl+P:** reimprimir comprobantes.
- **Esc:** cierra la ventana abierta; sin ventanas abiertas ofrece vaciar el carrito y, con el carrito vacío, salir.

La lista también está en el menú ☰ → **Atajos rápidos**. Desde ese menú, [[bi:download]] **Instalar Punto de Venta** lo agrega como aplicación en el equipo, y [[bi:box-arrow-left]] **Salir** vuelve al selector.

## Preguntas frecuentes

**No me deja cobrar.** Falta abrir el turno de caja (ver **Abrir la caja**). El turno es de tu caja en ese punto de venta: si otro usuario tiene otra caja, abre su propio turno.

**No aparece la factura proforma.** Solo se muestra si la empresa usa proforma y tu usuario tiene permiso para hacerlas.

**No sale la letra que esperaba.** La letra la define la condición de IVA del cliente. Revisá en el encabezado que el cliente sea el correcto y su condición de IVA.

**Los precios no coinciden.** Salen de la lista y la clase de precio del punto de venta, salvo que el cliente elegido tenga lista o clase propia; al cambiar de cliente se recalculan. Las ofertas solo valen dentro de sus fechas de vigencia.

**No aparece un artículo.** Revisá que su rubro esté entre los **rubros que vende** el punto de venta (en [[bi:pencil-square]] **Agregar o editar puntos**) y que no esté suspendido. El lector de códigos encuentra cualquier artículo, aunque sea de otro rubro.

**El email no sale.** Falta configurar el correo saliente (servidor, puerto, cuenta y clave). Consultá al administrador.

**ARCA no respondió.** Esperá unos minutos y tocá **Reintentar CAE** en el recibo (o buscalo en **Reimprimir comprobantes**). No entregues el comprobante como factura hasta que tenga CAE.

**Se cortó la conexión con una venta a medio cargar.** Al volver a entrar, aceptá *recuperar el comprobante pendiente* y volvé a cargar los pagos.
# Panel de ingreso rápido

En la configuración del Punto de Venta se puede activar **Habilitar panel de ingreso rápido**. La opción reutiliza `cfgCargaRapidaGrafica`; si está en `NO` (o no existe), el POS conserva su distribución y circuito habitual.

Con el panel habilitado se puede preparar una operación en dos modos:

- **Importe**: carga un importe y, al seleccionar un artículo, calcula la cantidad con el precio vigente. No modifica el precio unitario.
- **Cantidad**: carga una cantidad entera o decimal y la aplica al seleccionar el artículo, respetando si el artículo admite fracciones.

Los importes rápidos reutilizan `GOUR_IMPORTE1` a `GOUR_IMPORTE6`, con valores predeterminados 1.000, 2.000, 5.000, 10.000, 20.000 y 50.000. Se pueden editar desde la misma configuración del POS. Los botones rápidos acumulan valores; el teclado permite coma o punto decimal, borrar el último carácter, limpiar y confirmar.

El panel prepara la próxima incorporación y usa el mismo `AddToCart` del POS. Por eso conserva la acumulación de líneas, precios, ofertas y validaciones existentes, sin interceptar globalmente el teclado ni iniciar cobros o facturación.
