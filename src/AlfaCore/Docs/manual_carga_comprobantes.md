# Carga de comprobantes

Se entra desde **Ventas → Carga de Comprobantes**. Arriba hay dos pestañas: **Carga de Comprobantes** (para facturar) y **Ver comprobantes** (los ya emitidos).

Hay tres formas de facturar:

- **Desde pedidos o remitos** pendientes: la factura se arma con lo que quedó sin facturar.
- **Comprobante directo**: una factura, nota de crédito, nota de débito o proforma cargada a mano.
- **Facturación automática**: los abonos y conceptos fijos de los clientes.

Si la empresa factura con ARCA en producción, los comprobantes electrónicos son **reales**: piden CAE y tienen validez fiscal. En una base de pruebas se usa homologación y los botones dicen «de prueba».

## Buscar pendientes y filtrar

La pantalla lista los documentos pendientes de facturar (pedidos, remitos o clientes con facturación automática).

- En el buscador de la barra de arriba buscá por cliente, cuenta o número de comprobante.
- Tocá el embudo [[bi:funnel-fill]] (o la flecha de la derecha del buscador) para abrir los filtros:
  - **Origen**: **Pedidos**, **Remitos** o **Facturación automática**.
  - **Período**: rangos rápidos (incluye **Todo**) o **Fecha desde** y **Fecha hasta**. Sin fechas se ve todo lo pendiente.
  - **Comercial**: vendedor y zona del cliente.
  - **Documentos**: unidad de negocio y depósito.
- Tocá [[bi:search]] **Aplicar**. [[bi:eraser]] **Limpiar** saca los filtros. Los filtros en uso quedan como etiquetas al lado del buscador: su [[bi:x]] los quita.

## Facturar pedidos o remitos

1. Filtrá por **Origen** **Pedidos** o **Remitos** y buscá el cliente.
2. Tocá **Cargar** en el documento. Para juntar varios del mismo cliente en una factura, marcá sus casillas y tocá [[bi:check2-square]] **Cargar selección (N)** en la barra de arriba (hasta 30 documentos compatibles).
3. Elegí el **talonario** de la factura.
4. En cada renglón ajustá **A facturar** (cero lo deja afuera). Precio y descuento se pueden cambiar si tenés permiso; **Restablecer** vuelve a los originales.
5. Tocá [[bi:calculator]] **Simular factura** (arriba). Se arma la **Vista previa** con neto, IVA y total, sin grabar nada.
6. Tocá [[bi:cloud-check]] **Verificar electrónica**: revisa el punto de venta y la numeración en ARCA. No emite.
7. Tocá [[bi:check2-square]] **Validar grabación**: controla cuentas, fechas, vencimiento y stock. Tampoco graba.
8. Tocá [[bi:save]] **Emitir factura** y confirmá. Se pide el CAE y se graban la factura, la cuenta corriente, el asiento, el IVA, el stock y la aplicación al pedido o remito.
9. En **…** (más opciones) está [[bi:file-earmark-pdf]] **PDF factura**.

Si facturaste solo una parte, lo demás queda pendiente: **…** → **Nueva factura sobre pendientes** prepara otra. **Cambiar origen** vuelve a la lista.

Si cambiás una cantidad, un precio o el talonario después de simular, hay que simular otra vez.

## Comprobante directo

1. En la barra de arriba, tocá [[bi:plus-lg]] **Nuevo comprobante directo**.
2. En **Datos de la factura**, elegí:
   - **Cliente**: escribí código, nombre o CUIT y elegí con las flechas y Enter. También está [[bi:search]] **Buscar cliente** arriba. Si no existe, [[bi:person-plus]] **Nuevo cliente / CUIT** lo da de alta consultando ARCA. [[bi:person-lines-fill]] **Ver / editar cliente** abre su ficha.
   - **Tipo de comprobante** (factura electrónica, nota de crédito, nota de débito, proforma…).
   - **Unidad de negocio**, **Depósito**, **Talonario**, **Lista de precios**, **Clase de precio**, **Fecha** y **Vendedor**.
3. Cargá los artículos en la **fila de ingreso**, que queda siempre al pie de la lista y conserva el foco; lo cargado sube solo. Escribí en **Código**:
   - el código del artículo o su código de barras;
   - `cantidad*código` (por ejemplo `3*7791234567890` o `1,5*826`), que lo agrega directo con esa cantidad;
   - un código de balanza (si la base tiene el formato cargado en **Códigos y balanza**): toma el artículo y el peso o importe del código;
   - o tocá [[bi:search]] (**Buscar artículo**, también con la tecla F4). Si lo escrito no es un código, se abre la consulta con ese texto.
   Con Enter o Tab pasás a **Cantidad** y, si hace falta (precio en cero, **Pasar siempre por el precio** o un artículo que pide precio), a **Precio neto**; con el último Enter el renglón entra al comprobante. Si tocás **Grabar** con un artículo escrito y sin agregar, AlfaCore avisa y vuelve a **Cantidad**. En cada renglón cargado:
   - [[bi:pencil]] **Editar línea** sube sus datos a la fila de ingreso: Enter guarda el cambio en su lugar y Esc cancela.
   - [[bi:tags]] **Precios de la lista** muestra los precios de ese artículo.
   - [[bi:arrow-counterclockwise]] **Restablecer precio y descuento** vuelve a los de la lista.
   - [[bi:trash]] **Quitar línea** lo saca.
   El encabezado (cliente, tipo, fecha…) y los totales quedan fijos mientras recorrés la lista. La columna **Dto. %**, el selector de **Lista de precios** y el orden en que se recorre el encabezado dependen de la configuración (ver abajo).
4. Para cobrar algo que no es un artículo, en **Otros conceptos** tocá [[bi:plus-circle]] **Agregar concepto** y completá **Detalle**, **Importe sin IVA** o **No gravado**.
5. Para redondear o bonificar, en el pie cargá el **Desc. final %** o el **Desc. final $** (uno anula al otro). Con importe, el total queda exacto. Lo puede usar quien tenga el permiso de descuentos (Autorización de tareas) y se reparte entre los renglones, así el IVA y el asiento cierran.
   Si la condición de venta es de contado, al grabar se abre **Cobro de contado**: elegí el **Medio de pago** y el **Importe** de cada uno (podés [[bi:plus-circle]] **Agregar medio de pago**); tienen que sumar exactamente el total. F2 cobra y graba.
6. Escribí las **Observaciones** si hace falta.
7. Tocá **Emitir** (o **Grabar proforma**, o **Grabar**, o la tecla F2). El sistema valida y graba en un solo paso: si algo está mal, muestra el motivo y no graba nada. Si es un comprobante electrónico, antes pide confirmar (la ventana dice **Confirmar comprobante REAL** si es de producción).
8. Tocá [[bi:file-earmark-pdf]] **PDF** para bajarlo o [[bi:plus-lg]] **Nuevo comprobante** para hacer otro.

Los controles (precios, descuentos, stock, cuentas) se hacen al tocar **Grabar**; no hace falta un paso aparte.

### Precio, descuento y bultos

- **Precio neto** es el precio unitario **sin IVA y antes del descuento**. Solo se puede cambiar si tu usuario tiene permiso (se da en **Usuarios**), y siempre dentro de los límites del vendedor y de la condición de venta. **Validar** controla que la rebaja total no pase el máximo.
- **Bultos**: si cargás bultos, el sistema los convierte a unidades según las equivalencias del artículo. Mientras haya bultos, la **Cantidad** no se puede editar. Si falta la equivalencia, pide revisar el artículo.
- **Lista de precios** y **Clase de precio** vienen del cliente. Si tenés permiso, podés elegir otras: los precios manuales de los renglones se borran y hay que validar de nuevo.

## Notas de crédito y débito

1. En el comprobante directo, elegí el **Tipo de comprobante** **Nota de crédito electrónica** o **Nota de débito electrónica**.
2. Elegí la **Factura asociada** (del mismo cliente y unidad de negocio).
3. En una nota de crédito, agregá los artículos que se devuelven y sus cantidades: se usan los precios de la factura y no se puede acreditar más de lo facturado. Con [[bi:arrow-down-circle]] **Traer conceptos de la factura** se copian sus otros conceptos para ajustar el importe.
4. **Emitir** como en la factura (valida y graba).

La nota de crédito devuelve el stock e invierte el asiento y el IVA. La nota de débito usa los precios actuales del cliente.

## Modificar un comprobante grabado

Una **nota de pedido**, un **remito** o un **presupuesto** se puede corregir después de grabado, mientras no se haya facturado ni remitido y no vaya al libro de IVA.

1. En **Ver comprobantes**, buscá el comprobante y tocá [[bi:pencil]] **Editar** en su fila.
2. Se abre la carga con el comprobante ya cargado: cliente, fecha, artículos, cantidades, precios, descuentos, otros conceptos, lugar de entrega y observaciones. El **tipo** y el **talonario** quedan fijos.
3. Corregí lo que haga falta y grabá con **F2**. El comprobante se reemplaza con el **mismo número**: no se anula ni queda uno nuevo. En el historial figura como **Modificación**.

El botón **Editar** no aparece en los anulados ni en los comprobantes electrónicos. Si lo tocás y no se puede modificar, el aviso dice por qué:

- **Ya fue facturado o remitido** en otro comprobante: para cambiarlo, hay que anular o corregir ese otro.
- **Está aplicado a otro comprobante** (una cobranza, una factura o una nota).
- **Tiene asiento contable o va al libro de IVA**, o **tiene CAE**: se corrige con una nota de crédito.
- **Está anulado.**

Si cambiás el cliente por uno que usa otra letra de comprobante, no se puede grabar: anulá este y cargá uno nuevo. El seguimiento de la preparación y la producción del pedido (estado, órdenes, comandas) se conserva, pero lo que ya se produjo con las cantidades anteriores no se recalcula: revisá el plan de producción.

## Anular una factura o una venta hecha mal

Una factura electrónica que ya tiene CAE **no se borra ni se anula**: ARCA no lo permite. Para dejarla sin efecto se hace una **nota de crédito** por lo que hay que devolver: por el total si toda la venta estuvo mal, o solo por los artículos que se devuelven o se cobraron de más.

- **Desde acá:** en el comprobante directo elegí el Tipo **Nota de crédito electrónica**, la **Factura asociada** y los artículos (ver *Notas de crédito y débito*). **Emitir** (valida y graba).
- **Desde el punto de venta:** menú ☰ → **Nota de crédito (NC)** y elegí la venta a corregir (ver el manual del Punto de Venta).

Si la factura salió con un dato equivocado (cliente, CUIT, precio), hacé la nota de crédito por el total y después una factura nueva bien hecha.

Si la emisión dio error o no sabés si salió, **no hagas otra factura ni una nota de crédito**: primero tocá **Recuperar operación** (ver *Historial y recuperación*). Si ARCA la rechazó, no existe: corregila con **Corregir comprobante**.

Una **factura proforma** (sin CAE) se corrige igual, con una **nota de crédito proforma**.

## Factura proforma

En el comprobante directo, elegí **Factura proforma**. No pide CAE ni entra al libro de IVA, pero sí genera asiento y mueve stock según el talonario. Tocá **Grabar proforma** (valida y graba). La proforma aparece solo si está habilitada en **Ventas → Configuración** (Habilitar proforma en Carga de Comprobantes), tu usuario tiene permiso (**Autorización de tareas → Ver proforma**) y la base tiene su talonario en la tabla de comprobantes. No depende de «Emitir comprobantes reales», porque no va a ARCA. El PDF se baja desde la carga o desde el historial.

## Facturación automática

Sirve para los conceptos que se facturan todos los períodos (abonos), cargados en la ficha de cada cliente, solapa **Facturación automática**.

1. En el embudo, elegí **Origen** **Facturación automática** y la **Fecha a facturar**. Se listan los clientes a los que les corresponde factura en esa fecha, según su periodicidad y su última factura.
2. Marcá los clientes.
3. Tocá [[bi:eye]] **Vista previa (N)** para revisar, y después [[bi:send-check]] **Emitir (N)** en la barra de arriba. Confirmá.

En cada cliente: [[bi:file-earmark-pdf]] muestra el PDF previo, [[bi:file-earmark-text]] **Emitir proforma** la emite como proforma (sin CAE) y [[bi:envelope]] manda la factura por mail. [[bi:pencil-square]] **Asunto y mensaje del mail** cambia el texto del mail.

## Historial y recuperación

En la barra de arriba, **…** → [[bi:clock-history]] **Últimas emisiones** (en bases de prueba, **Comprobantes de prueba**) muestra las últimas facturas, notas y proformas. Desde ahí se baja el PDF de las grabadas o se recuperan las pendientes.

Si una emisión da error o un resultado dudoso, **no hagas otra factura**: tocá [[bi:arrow-repeat]] **Recuperar operación**. Consulta el comprobante en ARCA y, si ya tenía CAE, termina de grabarlo con ese mismo CAE. La misma operación nunca se graba dos veces.

Si ARCA rechazó el comprobante, [[bi:pencil]] **Corregir comprobante** conserva los datos para corregirlos y emitir de nuevo.

## Ver comprobantes

En la pestaña **Ver comprobantes** (arriba) se listan los comprobantes de venta emitidos.

**Buscar**

- En el buscador de arriba escribí el cliente (nombre o cuenta) o el número de comprobante: la lista se actualiza mientras escribís.
- En el embudo [[bi:funnel-fill]], **Período**: al tocar un rango rápido la lista se actualiza enseguida. Si escribís las fechas a mano, tocá [[bi:search]] **Aplicar**.
- **Comprobante**: elegí el **Tipo** y si querés **Incluir anulados**.

Las tarjetas muestran la cantidad de comprobantes, el importe sin anulados y cuántos hay en la página. Tocá el título de una columna para ordenar.

**Acciones por comprobante** (a la derecha de cada fila)

- [[bi:eye]] **Ver** (o doble clic en la fila) abre el detalle: artículos, otros conceptos, comprobantes aplicados, asientos e historial.
- [[bi:printer]] **Reimprimir** abre el PDF del comprobante.
- [[bi:share]] **Compartir** le manda el comprobante en PDF al cliente. Elegí el **Canal**:
  - **Email**: revisá los destinatarios, el asunto y el mensaje y tocá [[bi:send]] **Enviar**.
  - **WhatsApp**: revisá el **Celular** (se completa con el del contacto de cobranzas o el del cliente) y la **Plantilla**, mirá la vista previa y tocá **Enviar**. La factura va como PDF adjunto y la conversación queda en **Conversaciones**, donde se ven las respuestas del cliente.

  Se envía en segundo plano. La columna **Último envío** muestra el último envío por cualquiera de los dos canales.

**Enviar varios por mail**

Marcá las casillas de la izquierda (la del título marca toda la página). Arriba aparece **Enviar por mail (N)**: cada comprobante se envía a los mails de su cliente con el asunto y el mensaje de **Ventas → Configuración → Mail de facturación**. [[bi:x-lg]] **Quitar selección** desmarca todo. Los anulados no se pueden seleccionar.

**Exportar**

[[bi:file-earmark-excel]] **Excel** y [[bi:printer]] **PDF** (en la barra de arriba) exportan **todas las páginas** del filtro aplicado, no solo la visible. [[bi:arrow-clockwise]] **Actualizar** vuelve a consultar con el mismo filtro.

### Mandar una factura por WhatsApp o por mail

1. Entrá a **Ventas → Carga de comprobantes** y tocá la pestaña **Ver comprobantes**, arriba.
2. Buscá la factura (por cliente o número).
3. En su fila tocá [[bi:share]] **Compartir**.
4. En **Canal** elegí **WhatsApp** o **Email**, revisá el celular o el mail y tocá **Enviar**. Por WhatsApp va como PDF adjunto.

Para WhatsApp hace falta tener WhatsApp conectado en **Conversaciones** y una plantilla aprobada para facturas (ver abajo). En el punto de venta, al terminar la venta también se puede mandar el comprobante por mail desde la ventana del ticket.

**WhatsApp: la primera vez**

WhatsApp solo deja escribirle a un cliente con una **plantilla aprobada por Meta**, y para mandar la factura la plantilla tiene que llevar un **documento en el encabezado**. Si todavía no hay ninguna, en el diálogo aparece **Crear plantilla para facturas**: abre **Conversaciones → Plantillas** con una plantilla ya armada (nombre del cliente y detalle del comprobante). Guardala, enviala a aprobación y, cuando Meta la apruebe, ya podés compartir por WhatsApp.

## Configuración

Los parámetros están en **Ventas → Configuración**, solapa **Carga de comprobantes**: precios, IVA, descuentos, proforma y fechas. Por ejemplo:

- **Exigir lista de precios** y **Permitir cambiar clase de precio**.
- **Artículos exentos en columna Exento**: cómo se informan en el libro de IVA.
- **Pantalla de carga**: **Mostrar % de descuento por renglón**, permitir editar precio o descuento, **Pasar siempre por el precio**, y **Mostrar imagen del artículo que se carga** (muestra la foto junto a los totales; se puede ocultar con el botón [[bi:image-fill]]).
- **Códigos y balanza**: **Formato del código de balanza** (por ejemplo `0CCCCCPPPPPP`: C = código, P = peso, Q = cantidad, T = importe) y **Decimales del importe/peso**.
- **Orden de ingreso**: posición 1 a 99 de cada campo del encabezado (cliente, tipo, fecha, lista, clase, depósito, vendedor), como en Alfa Gestión; con 0 conserva su lugar. La lista de precios solo aparece si la base usa listas de precios.

La factura electrónica (certificado, punto de venta, ambiente) está en la solapa **Facturación electrónica** y el texto del mail en **Mail de facturación**, donde también se elige el número de WhatsApp que envía, la plantilla predeterminada y un **celular de prueba** (si lo cargás, todos los WhatsApp de comprobantes van a ese número y no a los clientes). Los permisos para cambiar precios o descuentos se dan en **Usuarios**. Talonarios y puntos de venta se configuran en **Archivos → Tablas → Tabla de comprobantes**.

## Qué todavía no se puede facturar desde acá

Si el comprobante necesita algo de esta lista, el sistema lo avisa al validar y no deja grabar (se hace desde Alfa Gestión):

- Clientes o artículos con percepciones (en comprobantes electrónicos).
- Artículos con lotes, series o imputaciones contables particulares.
- Impuestos internos sin la cuenta contable configurada.
- Moneda extranjera.
- Mezclar pedidos con remitos, o documentos de clientes distintos.
- Un mismo artículo repetido en varios renglones del pedido (hay que elegir el renglón).

Ante un error, lo que cargaste se conserva para corregirlo.
