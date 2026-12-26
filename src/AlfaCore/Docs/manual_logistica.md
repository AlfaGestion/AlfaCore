# Logística: viajes y guías de carga

**Carga de viajes** registra los viajes que se hacen para los clientes, con lo que se le cobra al cliente y lo que se le paga al chofer o fletero. Sus pestañas son **Viajes**, **Tarifas**, **Choferes**, **Destinos**, **Tipo vehículo**, **Reportes**, **Liquidaciones** y **Configuración**.

Para el reparto de remitos y facturas propios están además las **guías de carga**, con sus **Choferes** y **Vehículos** (menú **Logística › Guía de carga**).

## Guía de carga

La guía de carga reúne los comprobantes que salen en un reparto: remitos, facturas, notas de débito y tickets que están pendientes de reparto. Es la misma guía del Alfa Gestión: las que se hacen en un lado se ven en el otro.

### Armar una guía

1. En **Guía de carga**, pulsá [[bi:plus-circle]] **Nueva guía**.
2. Completá la **Fecha de reparto**, el **Chofer**, el **Vehículo**, el **Precinto** y las **Observaciones**. Solo la fecha es obligatoria.
3. Tildá los comprobantes. Tocando una **zona pendiente** ves solo los de esa zona, y con [[bi:funnel-fill]] filtrás por fecha comprometida, zona, chofer, unidad de negocio o vendedor. Lo que ya tildaste no se pierde al cambiar el filtro.
4. Para sumar uno puntual, escribí su número (por ejemplo **RM 1-317 X**) o leé el código de barras en **Agregar comprobante**.
5. Mirá los totales: bultos, kilos, m³ e importe. Si elegiste un vehículo con capacidad cargada, dice cuánto queda o en cuánto se excede.
6. Pulsá [[bi:floppy]] **Grabar**. El sistema informa el número y ofrece imprimir.

Al grabar, los comprobantes dejan de estar pendientes. Si alguno todavía no había descargado stock, lo descarga con la fecha del reparto.

Si un comprobante tiene **entregas parciales**, se eligen las entregas y no el comprobante entero.

### Cambiar una guía ya grabada

Abrí la guía desde la lista. Para sumar comprobantes:

- [[bi:list-check]] **Elegir pendientes** muestra los pendientes de reparto, con las mismas zonas y filtros que al armar una guía. Tildá los que quieras y pulsá [[bi:plus-circle]] **Agregar a la guía**. Entran todos juntos: si alguno no se puede agregar, avisa cuál y no entra ninguno.
- [[bi:plus-circle]] **Agregar** suma uno por su número o código de barras, aunque no esté marcado para reparto. Si está en otra guía abierta, pregunta si lo pasás.

Para sacar comprobantes, tildalos y elegí:

- [[bi:arrow-left-right]] **Mover a otra guía**: los pasa a otra guía abierta.
- [[bi:box-arrow-left]] **Pasar a pendiente**: salen de la guía y vuelven a la lista de pendientes.
- [[bi:geo-alt]] **Mover a zona**: salen de la guía y quedan pendientes en la zona elegida.

La fecha, el chofer y el vehículo de una guía grabada no se cambian. Una guía anulada o finalizada solo se consulta.

### Imprimir

Si la guía tiene un recorrido grabado, los comprobantes salen en orden de entrega y se suma la **Hoja de recorrido para el chofer**.

[[bi:printer]] **Imprimir** saca en PDF o Excel la **Guía de carga**, el **Consolidado de artículos** (todo lo que hay que cargar, sumado por artículo) y la **Cuenta corriente de los clientes** del reparto, que puede dejar afuera los comprobantes del día de la guía.

### Anular

[[bi:x-circle]] **Anular** está en el menú de más acciones. Los comprobantes vuelven a pendiente. Si la empresa descarga el stock por reparto, el stock también vuelve.

## Recorrido de la guía

El recorrido es el orden en que se entregan los comprobantes de una guía, con su mapa. Abrí la guía y pulsá [[bi:signpost-split]] **Recorrido**. Los comprobantes de un mismo cliente y domicilio forman una sola parada.

1. Completá **Sale de** y **Localidad** con la dirección del depósito, y la **Hora** de salida. Con **Usarla en las próximas guías** tildado, no hay que volver a cargarlos.
2. Tocá [[bi:search]] **Buscar en el mapa** (o Enter): la salida aparece marcada con la letra **S**. Si no es ahí, arrastrala. Con [[bi:geo-alt]] **Ubicar direcciones** el sistema busca también las paradas que no tienen ubicación.
3. Revisá las **aproximadas** (en naranja). Si el lugar es correcto, tocá **Está bien**; si no, arrastrá el pin en el mapa.
4. Pulsá [[bi:magic]] **Armar recorrido** para que el sistema proponga el orden, y cambialo si hace falta arrastrando las paradas o con las flechas. [[bi:arrow-down-up]] **Invertir el orden** da vuelta todo el recorrido.
5. Pulsá [[bi:floppy]] **Grabar**.

Las ubicaciones quedan guardadas para las próximas guías. Las confirmadas del domicilio principal del cliente las usa también la app de pedidos.

### Cómo se arma el recorrido

**Armar recorrido** ubica solo lo que falte y busca primero que ninguna entrega caiga fuera del horario del cliente, y después terminar antes y con menos kilómetros. No graba: podés revisar el orden y corregirlo.

Si una entrega tiene que ir sí o sí en un lugar del orden, tocá [[bi:unlock]] en la parada para fijarla: **Armar recorrido** acomoda las demás alrededor. Las paradas sin ubicación quedan al final.

La hora de llegada, los kilómetros y la hora de vuelta son estimados: salen de la distancia y de una velocidad promedio, sin contar el tránsito. Los minutos por parada y la velocidad se cambian en [[bi:gear]] **Configurar**, en el menú de más acciones.

### Horarios en que recibe el cliente

Tocá [[bi:clock]] en la parada y destildá **Recibe a cualquier hora**. Tildá los días y cargá hasta dos horarios por día; **Copiar el lunes de martes a viernes** evita repetirlos. Ahí también van los **Minutos de descarga**, si ese cliente demora distinto, y las **Indicaciones para el chofer**, que salen en la hoja impresa.

Quedan guardados para ese domicilio al grabar el recorrido. Si una entrega cae fuera de horario, la parada lo avisa pero deja grabar.

### Si una dirección no aparece

Hace falta calle, altura y localidad. Podés sumar la provincia después de una coma, por ejemplo **San Martín, Mendoza**: conviene si hay otra localidad con el mismo nombre. La búsqueda usa los servicios públicos Georef y OpenStreetMap (© colaboradores de OpenStreetMap); a veces el punto queda sobre la calle, pero no a la altura exacta. Si no la encuentra, tocá [[bi:pin-map]] en la parada: podés corregir la calle y volver a **Buscar** (no cambia la ficha del cliente), marcarla en el mapa o pegar las coordenadas copiadas de Google Maps.

### Seguir el reparto

Con el recorrido grabado, pulsá [[bi:phone]] **Enviar al chofer**. El chofer escanea el código QR o recibe el enlace por WhatsApp; no necesita usuario ni instalar nada. Si el chofer tiene el **celular** cargado en su ficha, WhatsApp se abre directo con él.

En el teléfono, el chofer:

1. Toca **Iniciar el reparto** y acepta compartir la ubicación.
2. En cada parada tiene **Cómo llegar**, **Llamar** y las indicaciones. Al terminar toca **Entregado** (todo o una parte, y quién recibió) o **No entregado** (con el motivo). Con **Corregir** deshace lo que marcó.
3. Al final toca **Terminar el reparto**. Si quedaron paradas sin marcar, le muestra cuáles son y le pide un motivo: se registran como **no entregadas**. Con **Seguir repartiendo** puede volver y corregirlas.

Si se queda sin señal puede seguir marcando: queda guardado en el teléfono y se envía solo, con la hora en que lo marcó.

En la pantalla del recorrido ves cuántas entregas lleva, cuáles no se hicieron y por qué, el atraso y su última posición; se actualiza cada medio minuto. La lista de guías también muestra cuántas lleva.

- Para que el chofer no pueda marcar una entrega sin anotar quién recibió, tildá **El chofer tiene que anotar quién recibió** en [[bi:gear]] **Configurar**, en el menú de más acciones. Vale para toda la empresa.
- La ubicación llega solo mientras el chofer tiene esa página a la vista. Con Google Maps abierto o el teléfono bloqueado queda la última, y dice hace cuánto fue.
- **Marcada a … km del domicilio** avisa que el teléfono estaba lejos al registrar la entrega.
- Una entrega **no entregada** sigue en la guía: para volver a repartirla, sacala con **Pasar a pendiente**.
- Quien tenga el enlace ve los clientes de esa guía, sin importes, y puede marcar. Si se mandó a otra persona, usá **Anular este enlace y crear otro**. Deja de funcionar a los 7 días.

### Llevar el recorrido en el teléfono

**Navegar**, en cada parada, abre Google Maps con el camino desde donde está el teléfono. La hoja impresa trae códigos QR que abren el recorrido de a cuatro paradas.

### Activar el mapa

Para ver el mapa hace falta una clave de Google Maps. Si Alfa ya cargó la clave general, el mapa aparece solo y no hay que hacer nada. Si no, o si la empresa quiere usar la suya, se carga una sola vez en [[bi:gear]] **Configurar**, en el menú de más acciones; dejando el campo vacío se vuelve a la general. Sin ninguna clave se puede ordenar, grabar, imprimir y abrir el recorrido en Google Maps.

## Choferes de las guías de carga

En **Logística › Choferes** están los choferes de las guías, con su registro, seguro, vehículo habitual y cuenta de proveedor. [[bi:plus-circle]] **Nuevo chofer** propone el código siguiente. Si hay una fecha vencida, avisa antes de grabar.

Un chofer que ya está en una guía no se puede eliminar: destildá **Activo** y deja de ofrecerse. No son los choferes de **Carga de viajes**, que tienen su propia lista.

## Vehículos

En **Logística › Vehículos** cargás la patente, la clase (**Tractor**, **Semi** o **Camión**), el semi asociado, la capacidad en kilos, m³ y pallets, y los vencimientos de VTV, cédula verde y seguro. La capacidad es la que usa la guía para avisar si la carga se excede.

Al grabar un vehículo se crea su centro de costo. Un vehículo que ya está en una guía no se puede eliminar.

## Cargar un viaje

1. En **Viajes**, pulsá [[bi:plus-circle]] **Nuevo viaje**.
2. Completá la **Fecha**, el **Cliente**, el **Destino**, el **Chofer** y el **Tipo vehículo**.
3. El sistema busca la tarifa que corresponde y calcula el **Total cliente** y el **Total fletero**. Revisalos.
4. Pulsá [[bi:floppy]] **Guardar**.

El listado se filtra con el buscador; [[bi:sliders]] **Configurar vista** elige las columnas y [[bi:floppy]] **Guardar vista** la deja así. [[bi:file-earmark-excel]] **Exportar Excel** descarga los viajes filtrados.

## Tarifas

En **Tarifas** se cargan los precios por destino y tipo de vehículo, generales o por cliente. [[bi:plus-circle]] **Nueva tarifa** agrega una. [[bi:percent]] **Aumento de tarifa** sube varias tarifas a la vez por porcentaje. [[bi:stars]] **Actualizar con IA** propone tarifas nuevas a partir de una lista o un archivo; revisalas antes de grabar.

## Choferes, destinos y tipos de vehículo

Son los maestros del módulo. En cada pestaña usá [[bi:plus-circle]] **Nuevo chofer**, [[bi:plus-circle]] **Nuevo destino** o [[bi:plus-circle]] **Nuevo tipo de vehículo**, completá **Código**, **Descripción** y si está **Activo**, y [[bi:floppy]] **Guardar**.

## Reportes de viajes

En **Reportes** elegí el período y los filtros (cliente, chofer, destino) y pulsá [[bi:search]] **Buscar**. [[bi:printer]] **Imprimir** y [[bi:file-earmark-excel]] **Exportar Excel** sacan el reporte.

## Liquidaciones a choferes y fleteros

En **Liquidaciones** elegí el chofer o fletero y el período para ver los viajes a pagar.

1. Seleccioná los viajes a liquidar.
2. Revisá el total y la vista previa ([[bi:printer]] **Imprimir** genera la liquidación).
3. Pulsá [[bi:cash-coin]] **Marcar pagados** y [[bi:check2-circle]] **Confirmar pago**. Los viajes ya pagados no se vuelven a liquidar; si se pagó una parte, se informa como pago parcial.

## Configuración

En **Configuración** se definen los parámetros del módulo (por ejemplo, cómo se calculan los totales). Pulsá [[bi:pencil-square]] **Editar configuración**, hacé los cambios y [[bi:floppy]] **Guardar**.
