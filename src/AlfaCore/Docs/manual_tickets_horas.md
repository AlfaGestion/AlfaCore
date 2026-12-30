# Tickets y partes de horas

**Tickets** registra los pedidos de soporte de los clientes y su seguimiento, y ayuda a decidir qué atender primero. **Partes de horas** registra el trabajo hecho para cada cliente y lo controla contra su bolsa de horas.

En la barra de arriba de Tickets están las pestañas **Mesa de ayuda** (los tickets), **Seguimiento** (el tablero con los números) y **Configuración** (plazos, orden y avisos).

## La mesa de ayuda

Debajo de las pestañas hay una barra con:

- A la izquierda: [[bi:plus-circle]] **Nuevo** (crea un ticket), [[bi:arrow-clockwise]] **Recargar** y **…** (más opciones: [[bi:tags]] **Administrar etiquetas** y, en la vista Lista, [[bi:sliders]] **Configurar vista**).
- En el medio, el buscador **Buscar por ticket, cliente, contacto, teléfono, email o técnico**. La flecha de la derecha del buscador abre los filtros.
- A la derecha, la forma de ver los tickets: [[bi:kanban]] **Kanban** (columnas por etapa) o [[bi:list-ul]] **Lista** (una tabla).

### Bandejas

Debajo de la barra hay botones con un número al lado: son las **bandejas**. Cada una muestra un grupo de tickets abiertos y el número dice cuántos hay:

- [[bi:list-ul]] **Todos**.
- [[bi:person-check]] **Para mí**: los asignados a vos que esperan respuesta nuestra, más tus seguimientos de hoy.
- [[bi:reply]] **Esperan respuesta nuestra**: el cliente escribió o todavía nadie le contestó.
- [[bi:alarm]] **Vencidos y por vencer**: se pasaron o están por pasarse del plazo.
- [[bi:star]] **Clientes prioritarios**: clientes con abono o con una clasificación prioritaria.
- [[bi:person-dash]] **Sin asignar**: ningún técnico los tiene.
- [[bi:calendar-check]] **Seguimientos de hoy**: tickets con un recordatorio para hoy o ya pasado.
- [[bi:hourglass-split]] **Esperando al cliente**: el reloj del plazo está frenado.
- [[bi:robot]] **Creados por el bot**: los que abrió el asistente de IA.
- [[bi:inbox]] **Todos los abiertos**.

### Qué atender primero

Dentro de cada bandeja, los tickets están ordenados por **Atender primero**: arriba va lo más urgente (vencido, cliente prioritario, más horas esperando, cliente con muchos casos abiertos). Debajo del título de cada ticket se ve por qué está en ese lugar, por ejemplo «Prioridad alta · 28 casos abiertos del cliente».

En la vista Lista, si ordenás por otra columna tocando su título, aparece el botón [[bi:sort-down]] **Atender primero** para volver a este orden.

Cada ticket muestra también:

- El **plazo**, con un reloj [[bi:alarm]]: en rojo **Vencido hace…**, en amarillo si está por vencer, y frenado mientras se espera al cliente.
- **Esperando a**: [[bi:reply]] **Nosotros** (nos toca responder) o el cliente, y desde hace cuánto (en días u horas hábiles).

Los plazos se cuentan en horario laboral y se cambian en **Configuración**.

### Vistas y filtros

- **Kanban**: los tickets en columnas por etapa (**Nuevo**, **En proceso**, **En espera**, **Escalado**, **Cerrado**). Arrastrá una tarjeta a otra columna para cambiarla de etapa. Tocá la tarjeta para abrir el ticket.
- **Lista**: una tabla con **Ticket**, **Plazo**, **Prioridad**, **Asignado**, **Cliente**, **Tipo de cliente** y otras columnas. Tocá el título de una columna para ordenar. Las columnas se eligen en **…** → [[bi:sliders]] **Configurar vista** (con [[bi:arrow-up]] y [[bi:arrow-down]] cambiás el orden, y **Guardar vista**).

Para filtrar, tocá la flecha a la derecha del buscador. Ahí están los filtros rápidos (**Todos**, **Abiertos**, **Sin asignar**, **Con mensajes**, **Creados hoy**, **Actualizados 7 días**), el cliente, el contacto, las búsquedas guardadas (**Alta prioridad abiertos**, **Seguimiento soporte**) y **Guardar búsqueda actual**. Tocá [[bi:search]] **Aplicar** o [[bi:eraser]] **Limpiar**. Los filtros que están en uso se ven al lado del buscador; tocá su [[bi:x]] para sacarlos.

## Crear un ticket

1. En la barra de arriba, tocá [[bi:plus-circle]] **Nuevo** (el botón azul de la izquierda).
2. Completá **Nombre del ticket**.
3. En **Cliente / empresa** buscá y elegí el cliente; en **Usuario / contacto**, la persona que lo pidió.
4. En **Asignado a**, elegí el técnico.
5. En **Prioridad**, tocá las estrellas: una es Baja, dos Media y tres Alta. Con [[bi:stars]] **Sugerir con IA** la IA propone la prioridad según el pedido: tocá **Aplicar** para usarla o **Descartar**.
6. En **Etiquetas**, tocá [[bi:tag]] para agregar etiquetas.
7. En la solapa **Descripción**, escribí el problema. Escribí **/** (o tocá [[bi:three-dots-vertical]]) para insertar títulos, listas, casillas o enlaces.
8. Tocá **Guardar**, arriba a la izquierda.

También se crea desde una conversación con el botón [[bi:life-preserver]] **Crear ticket desde mensajes** (ver el manual de **Conversaciones**).

## Trabajar un ticket

Tocá un ticket (en el Kanban o en la Lista) para abrir su ficha. Arriba de todo está el número y el título; abajo, los datos y las solapas.

- **Etapa**: la barra de flechas (**Nuevo**, **En proceso**, **En espera**, **Escalado**, **Cerrado**): tocá la etapa a la que pasa el ticket.
- Arriba, el recuadro de atención muestra el plazo, a quién se espera y los motivos. **Ver los N casos abiertos de…** abre los otros tickets de ese cliente.
- Solapas:
  - **Descripción**: el detalle del problema.
  - **Mensajes**: los mensajes de la conversación que se guardaron en el ticket. [[bi:chat-dots]] **Ver chat** abre la conversación y [[bi:person-lines-fill]] **Ver contacto**, el contacto.
  - **Actividad**: el historial. Escribí en **Nueva nota** y tocá [[bi:chat-left-text]] **Registrar nota** para dejar una nota interna.
  - **Partes de horas**: las horas cargadas a este ticket. [[bi:stopwatch]] **Cargar parte de horas** carga una nueva.
  - **Informes**: los informes para el cliente (ver **Informes para el cliente**).
- Al terminar, tocá **Guardar** (arriba a la izquierda). **Cancelar** vuelve sin guardar.

## Recordarme: que un ticket vuelva a aparecer otro día

Si un ticket tiene que esperar (por ejemplo, el cliente prueba algo y avisa), posponelo con un recordatorio (seguimiento) en vez de dejarlo en la lista:

1. En la ficha del ticket, arriba a la derecha, tocá [[bi:alarm]] **Recordarme…**.
2. Elegí [[bi:sunrise]] **Mañana**, [[bi:calendar3]] **En 3 días**, [[bi:calendar-week]] **La semana que viene**, o elegí una fecha y tocá **Programar**.

El ticket sale de **Esperan respuesta nuestra** y vuelve solo el día elegido, en **Seguimientos de hoy**. Si el cliente escribe antes, vuelve enseguida. Para sacar el recordatorio, [[bi:x-circle]] **Quitar seguimiento**.

## Informes para el cliente

En la ficha del ticket, solapa **Informes**:

1. Tocá [[bi:file-earmark-plus]] **Nuevo informe** para escribirlo, o [[bi:stars]] **Generar con IA** para que la IA lo redacte con lo que tiene el ticket.
2. Revisalo y tocá [[bi:save]] **Guardar**.
3. Tocá [[bi:link-45deg]] **Publicar y copiar link**: el informe queda disponible en un link para el cliente y el link se copia. [[bi:box-arrow-up-right]] **Ver como cliente** muestra cómo lo ve.
4. Mandalo con [[bi:envelope]] **Enviar por mail** o [[bi:whatsapp]] **WhatsApp** ([[bi:send]] **Enviar por WhatsApp** o [[bi:box-arrow-up-right]] **Abrir en WhatsApp**).

**WhatsApp con plantilla.** [[bi:send]] **Enviar por WhatsApp** manda siempre una plantilla aprobada por Meta, así le llega al cliente aunque no haya escrito en las últimas 24 horas. En el panel se ve el mensaje tal cual le llega. La respuesta del cliente queda en Conversaciones.

La primera vez no hay plantilla: tocá [[bi:plus-lg]] **Crear plantilla para informes**. Se abre **Conversaciones → Plantillas** con la plantilla ya armada (nombre, número de ticket, título y link del informe). Guardala y enviala a aprobación; cuando Meta la apruebe, el botón la usa sola. Para usar otra plantilla, poné su nombre en la configuración `TICKETS-WA-INFORME-PLANTILLA` (grupo TICKETS).

El cliente responde desde el link con **Conforme** o **Tengo una consulta**: el informe muestra [[bi:check2-circle]] o [[bi:question-circle]] según lo que eligió. Además, al responsable del ticket le llega un aviso en la campana [[bi:bell]] (y una notificación en el celular o la PC si las tiene activadas) con lo que contestó el cliente. Si el ticket no tiene técnico asignado, el aviso va a los coordinadores de Tickets y, si no hay, a quien escribió el informe.

Si cargás el WhatsApp de soporte en la configuración `TICKETS-INFORME-WHATSAPP-SOPORTE` (grupo TICKETS), la consulta va directo a WhatsApp: el cliente escribe su consulta en la página, toca **Enviar por WhatsApp** y se le abre WhatsApp con ese mismo texto, que empieza diciendo quién es y de qué ticket se trata. Solo tiene que enviarlo. La consulta igual queda en el ticket y el responsable recibe el aviso. [[bi:file-earmark-pdf]] **Descargar PDF** lo baja, [[bi:eye-slash]] **Despublicar** corta el link y [[bi:trash]] **Eliminar** lo borra.

## Trabajar varios tickets a la vez

En la vista [[bi:list-ul]] **Lista**, marcá la casilla a la izquierda de cada ticket (la casilla del título marca todos). Arriba aparecen los botones:

- [[bi:arrow-left-right]] **Cambiar etapa**.
- [[bi:person-check]] **Asignar**.
- [[bi:flag]] **Prioridad**.
- [[bi:x-circle]] **Quitar selección**.

Elegí el valor nuevo en la ventana y confirmá: se aplica a todos los marcados.

## Etiquetas

En la barra de arriba, tocá **…** → [[bi:tags]] **Administrar etiquetas**. Con [[bi:plus-circle]] **Nueva** creás una, y en cada etiqueta [[bi:pencil]] **Editar** o [[bi:trash]] **Eliminar**. Guardá con [[bi:floppy]].

## Seguimiento de tickets

En la pestaña **Seguimiento** (barra de arriba) está el tablero de la mesa de ayuda. Arriba a la derecha elegí el período: **Últimos 30 días**, **Últimos 90 días** o **Últimos 180 días**.

- Recuadros de arriba: **Abiertos**, **Esperan respuesta nuestra**, **Plazo vencido**, **Esperando al cliente**, **Seguimientos vencidos** y **De clientes prioritarios**.
- **Entradas y cierres por semana**: si entran más de los que se cierran, la pila crece.
- **Abiertos por antigüedad**: cuántos días hace que se abrieron.
- **Cumplimiento de plazos**: **Primera respuesta a tiempo** y **Resueltos a tiempo**, y el tiempo promedio de resolución en horas hábiles.

[[bi:list-ul]] **Ir a la lista** (arriba a la izquierda) vuelve a la mesa de ayuda.

## Asistencia remota

En la pestaña **Asistencia remota** (barra de arriba) está todo lo necesario para conectarse a los equipos de un cliente. Son los mismos datos que se cargan en la Mesa de Ayuda: lo que se graba en un lado se ve en el otro.

- Buscá el cliente por nombre o código en el buscador de arriba (Enter). Sin buscar, la lista muestra los clientes atendidos en los últimos 30 días.
- A la izquierda quedan los **Equipos** del cliente; el servidor principal aparece en azul con [[bi:hdd-stack]] y se abre solo. [[bi:arrow-left]] **Clientes** vuelve a la lista de clientes.
- Arriba se ven los datos del cliente: contacto, teléfonos, mail y la carpeta de documentos (tocala para copiarla).
- **Notas**: lo que se escribió sobre el equipo (usuarios, sistema operativo, SQL, red, puertos...).
- **Historial de conexiones**: las órdenes de trabajo cargadas para ese equipo. Debajo, **Quién se conectó o vio claves desde AlfaCore**.

La pantalla también se puede abrir con el cliente ya elegido: `/tickets/asistencia-remota?cliente=<código>` (y `&equipo=<nombre>`). Desde un ticket, [[bi:display]] **Equipos y conexión** (arriba, junto a **Ver chat**) la abre con el cliente del ticket y deja anotado el ticket en el registro de conexiones. En Conversaciones, los equipos del cliente se ven en el panel de la derecha.

### Conectarse a un equipo

Cada programa cargado (AnyDesk, RustDesk, TeamViewer) tiene su tarjeta con el ID y la clave.

- [[bi:box-arrow-up-right]] **Conectar** abre el programa en esta computadora con ese ID y deja la clave copiada: pegala con Ctrl+V cuando el programa la pida. La primera vez el navegador pregunta si puede abrir el programa.
- En **Escritorio remoto**, **Conectar** descarga un archivo .rdp: abrilo para conectarte.
- [[bi:copy]] copia el ID, [[bi:eye]] muestra la clave y [[bi:key]] la copia.
- Cada vez que alguien se conecta, ve o copia una clave queda registrado con su usuario, la fecha y la hora. Ver las claves requiere el permiso **Ver claves de asistencia remota**.

### Cargar o modificar un equipo

[[bi:plus-lg]] **Nuevo equipo** o [[bi:pencil]] **Editar** (arriba a la izquierda). Al terminar, [[bi:floppy]] **Grabar** (o F2).

- **Nombre de la conexión**: hasta 20 caracteres, es el que se usa en las órdenes de trabajo. Para renombrar un equipo usá la Mesa de Ayuda.
- **Servidor principal**: marcalo si el equipo es el servidor o tiene la base de datos, y poné el nombre del servidor.
- En cada programa, el **ID** y la **Clave**. Si dejás la clave vacía no cambia; **Quitar la clave** la borra.
- **Notas**: si tenían formato (negritas, colores) en la Mesa de Ayuda y las cambiás acá, quedan como texto simple.
- Las claves se guardan cifradas. En los IDs y las claves no se puede usar «;», «¦» ni saltos de línea.

### Credenciales adicionales

Para guardar usuario y clave de Windows, SQL, el router, la VPN, etc. Se guardan solo cifradas (no quedan en texto plano en la base). Tocá [[bi:plus-lg]] **Agregar**, completá **Descripción**, **Usuario** y **Clave**, y **Grabar credencial**. Conviene pasar acá las claves que estén escritas en las notas.

### Bases del cliente

Debajo de los datos del cliente, la tarjeta [[bi:database]] **Bases del cliente** muestra las bases SQL con las que AlfaCore entra al cliente: **Servidor**, **Base**, **Usuario** y cómo es la **Clave**. La base principal (la del servidor) va primero, con [[bi:hdd-stack]].

- [[bi:copy]] copia el dato. Para la clave: [[bi:eye]] la muestra y [[bi:copy]] la copia, con el permiso **Ver claves de asistencia remota**. Queda registrado quién la pidió.
- **Túnel activo** / **Túnel caído** indica el estado de WireGuard del servidor. **Sin WireGuard** avisa que el servidor no es una IP 10.8.x.x: puede que desde la oficina no se llegue.
- Si la principal que se eligió sola no es la correcta, tocá **Marcar principal** en la que corresponde. Es la que usa la herramienta de soporte al registrar el parte de horas.
- Los datos se cargan en la central (son los mismos con los que entra AlfaCore): acá solo se consultan. La tarjeta solo se ve desde la base de ALFA NET.

### Cifrar las claves ya cargadas

[[bi:shield-lock]] **Cifrar claves cargadas** (arriba) copia al almacén cifrado todas las claves de AnyDesk, TeamViewer y RustDesk que se cargaron desde la Mesa de Ayuda. La Mesa de Ayuda sigue funcionando igual. Lo puede usar quien tenga el permiso **Cifrar claves de asistencia remota** (el administrador del sistema lo tiene).

## Configuración de tickets

En la pestaña **Configuración** (barra de arriba). Al terminar, tocá [[bi:floppy]] **Guardar configuración**, arriba a la izquierda.

- **Plazos por prioridad**: para cada prioridad (**Alta**, **Media**, **Baja**, **Sin prioridad**), las horas hábiles para la **Primera respuesta** y para la **Resolución**. **«Por vencer» desde** dice a qué porcentaje del plazo se marca en amarillo. **Estados en los que se espera al cliente** son las etapas en las que el reloj se frena (por ejemplo, EN_ESPERA).
- **Tipo de cliente**: cuántos niveles sube la prioridad según la clasificación del cliente (**No sube**, **Sube 1 nivel**…). **Cualquier cliente con abono activo** fija un mínimo para los clientes con abono.
- **Orden «Atender primero»**: los puntos que suma cada cosa (**Plazo vencido**, **Plazo por vencer**, **Por cada nivel de prioridad**, **Cliente prioritario**, **Cliente con varios casos abiertos**, **Por cada hora hábil esperando**, **Seguimiento vencido**). Más puntos, más arriba en la lista.
- **Avisos automáticos**: notificaciones (las de la campana) cuando un ticket está por vencer, vencido o con el seguimiento vencido. En **Usuarios que coordinan** van los usuarios que reciben lo que no tiene técnico. También se elige a qué hora sale el **Resumen diario a cada técnico**. [[bi:bell]] **Revisar avisos ahora** manda en el momento lo pendiente. Abajo se ven los **Últimos avisos enviados**.

## Partes de horas

Se entra desde el menú, en **Partes de horas**. Arriba se ven los totales del período: **Total**, **Facturable**, **Excedente** y **Pendientes**.

### Cargar un parte

1. Tocá [[bi:plus-circle]] **Nuevo parte** (el botón azul de arriba a la izquierda).
2. Elegí la **Fecha** y el **Cliente**.
3. En **Ticket**, tocá [[bi:search]] **Buscar** y después **Usar** en el ticket que corresponde.
4. En **Trabajo realizado**, completá una línea por tarea: **Técnico**, **Tipo**, **Tarea** (la descripción) y los **Minutos**. Con [[bi:plus-circle]] **Agregar línea** sumás otra; [[bi:trash]] la quita. Cada línea tiene que ser mayor a cero y de hasta 24 horas.
5. Tocá [[bi:floppy]] **Guardar**.

También se carga desde el ticket (solapa **Partes de horas** → [[bi:stopwatch]] **Cargar parte de horas**) o al cerrar una conversación.

### Estados de un parte

Cada parte está en uno de estos estados (columna **Estado**):

- **Borrador**: cargado pero todavía sin revisar. Es el estado de los partes que genera solo una sesión de IA de soporte o desarrollo (columna **Origen**: *Claude* o *Codex*). Mientras siga en Borrador, si la sesión de IA manda de nuevo el mismo parte, se actualiza; una vez aprobado o rechazado ya no se pisa.
- **Presentado**: el técnico lo cargó a conciencia desde un ticket o desde una conversación y espera la revisión del responsable.
- **Aprobado**: el responsable lo revisó y lo dio por bueno.
- **Rechazado**: el responsable lo revisó y no lo aceptó.

**Borrador** y **Presentado** son los partes **pendientes de revisión** (el recuadro **Pendientes** de arriba los cuenta) y son los únicos que se pueden modificar con **Editar**.

La columna **Origen** dice de dónde vino el parte: **Manual** (cargado en AlfaCore), **Conversación** (generado al atender una conversación), **Claude**, **Codex** o **IA** (generado por una sesión de IA). Pasá el mouse sobre el origen para ver la explicación.

### Consultar y aprobar partes

En **Partes registrados** se ven los partes del período, de a una página por vez. Para filtrar, usá el buscador de arriba (**Buscar por cliente o número de ticket**) y la flecha de su derecha (fechas, cliente, técnico, estado, facturables, excedentes); después **Aplicar**. Para revisar, lo más cómodo es filtrar por estado **Borrador** o **Presentado**.

En cada parte, en **Acciones**:

- **Editar**: abre el parte para corregirlo.
- **Aprobar**: pasa el parte a Aprobado.
- **Rechazar**: pasa el parte a Rechazado. Pide confirmación.
- **Anular**: da de baja el parte y deja de aparecer en la lista. Pide confirmación.

### Aprobar, rechazar o anular varios partes a la vez

1. En la tabla, marcá la casilla a la izquierda de cada parte que quieras. La casilla del título marca (o desmarca) todos los de la página.
2. Arriba de la tabla, al lado de **Partes registrados**, aparece la barra con la cantidad de partes seleccionados y los botones **Aprobar**, **Rechazar**, **Anular** y **Limpiar** (saca la selección).
3. Tocá la acción. **Rechazar** y **Anular** piden confirmación: leé la cantidad y tocá el botón del diálogo, o **Cancelar** para no hacer nada.
4. Al terminar aparece un resumen, por ejemplo «12 parte(s) aprobado(s)». Si alguno no se pudo procesar, el aviso dice cuántos fueron y esos quedan marcados para que puedas reintentar.

Tené en cuenta:

- «Todos» marca solo los partes de la **página que estás viendo**. La selección se mantiene al cambiar de página, así que podés marcar partes en varias páginas y aplicar la acción una sola vez.
- Cada parte se procesa por separado, igual que con los botones de cada fila.

### Informe de horas (en pantalla, PDF y Excel)

Para ver las horas de un cliente o de un técnico en un período, entrá a la solapa **Informe de horas** (junto a **Partes registrados** y **Consumo y bolsa de horas**):

1. En **Informe** elegí **Por cliente** o **Por técnico / usuario**, y después el cliente (escribí el código o parte del nombre y elegí de la lista) o el técnico.
2. Completá **Desde** y **Hasta**.
3. En **Agrupar** elegí **Por día**, **Por semana** (de lunes a domingo), **Por mes** o **Por año**.
4. En **Partes incluidos** elegí **Todos menos los rechazados** (la opción inicial), **Solo aprobados** o **Todos, incluso rechazados**. Los partes anulados nunca entran.
5. Tocá [[bi:search]] **Ver informe**: abajo aparece el resumen de horas por período (**Partes**, **Horas**, **Facturables** y **Excedente**), un segundo resumen (por técnico en el informe de un cliente, por cliente en el de un técnico) y el detalle de cada parte.
6. Para llevarlo, usá los botones de arriba, en la barra de acciones: [[bi:file-earmark-excel]] **Excel** y [[bi:file-earmark-pdf]] **PDF**. Quedan activos después de tocar **Ver informe** y exportan lo que se ve en pantalla.

El PDF muestra las horas como «3h 30m» y agrupa el detalle con un subtotal por período; el Excel las trae en decimal (3,50) para poder sumarlas, con el detalle en una hoja aparte lista para filtrar.

### Consumo y bolsa de horas por cliente

Está en la solapa **Consumo y bolsa de horas**, debajo de los totales (**Partes registrados** es la tabla de partes). Con [[bi:file-earmark-excel]] **Excel** y [[bi:file-earmark-pdf]] **PDF**, arriba en la barra de acciones, exportás el consumo por cliente del período filtrado: trabajado, facturable, incluido en la bolsa, excedente, costo interno y tickets.

- **Consumo por cliente** muestra, por cliente, las horas **Trabajado**, **Facturable**, **Incluido** y **Excedente** del período.
- **Bolsa mensual por cliente**: elegí el **Cliente**, cargá las **Horas incluidas** por mes y la **Tolerancia minutos**, marcá **Activa** y tocá **Guardar bolsa**. Las horas que pasan la bolsa se marcan como excedente.
