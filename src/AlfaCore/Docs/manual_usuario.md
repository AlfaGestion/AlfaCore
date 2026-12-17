# Manual General de AlfaCore

**AlfaCore** es la plataforma web de Alfa Gestión. Reúne en el navegador las herramientas de gestión, análisis, atención de clientes y administración de la empresa: ventas, compras, caja y bancos, stock, contabilidad, conversaciones, tickets, CRM y más. Cada usuario ve los módulos que tiene habilitados.

## Ingresar al sistema

1. Abrí en el navegador la dirección que te dio el área de sistemas.
2. Escribí tu **usuario** y tu **contraseña** y tocá **Ingresar**.
3. Si tenés acceso a varias empresas o bases, elegí con cuál querés trabajar.

Si no podés ingresar, revisá usuario y contraseña. Si sigue sin funcionar, avisá a soporte.

### Cambiar mi contraseña o si me olvidé la contraseña

Por ahora cada usuario no puede cambiar su propia contraseña desde AlfaCore: la cambia quien administra el sistema (un usuario con acceso a **Seguridad**). Pedíselo, y si te la olvidaste, lo mismo: te pone una nueva. Si sos vos quien administra, mirá *Cambiar la contraseña de un usuario* en el manual de Seguridad.

## La pantalla de inicio

Al ingresar se ve **Inicio**:

- Arriba, el buscador **Buscar una aplicación** (también se abre con **Ctrl + K**). Escribí lo que buscás, por ejemplo «clientes», «cierre de caja» o «compras», y elegí la pantalla.
- **Favoritos**: accesos directos a las pantallas que más usás. Para agregar una, buscala y tocá la estrella [[bi:star]] (**Agregar a favoritos**); se pone llena [[bi:star-fill]]. Para sacarla, tocá la estrella de nuevo o la **x** del favorito.
- **Módulos**: un cuadro por cada módulo (Archivos, Compras, Ventas, Caja y Bancos, Stock, Gestión Contable, Conversaciones, Tickets…). Tocá uno para ver sus pantallas.

## La barra de arriba

Está siempre visible, en todas las pantallas.

A la izquierda:

- El logo de **AlfaCore**, con el nombre del módulo en el que estás. [[bi:house]] (**Ir a Inicio**) vuelve a la pantalla de inicio.
- [[bi:chevron-left]] **Atrás** y [[bi:chevron-right]] **Adelante**: como las flechas del navegador.
- Al lado, las **pestañas del módulo** (por ejemplo, en Tickets: **Mesa de ayuda**, **Seguimiento**, **Configuración**). Si no entran, las demás están en **Más**.

A la derecha:

- **A cargo**: quién está de guardia o de turno ahora y quién sigue (aparece si se configuró en **Calendario → Indicador**). Tocalo para abrir el calendario.
- [[bi:chat-left-text]] **Mensajes**: los mensajes de Conversaciones sin leer. El número rojo dice cuántos hay.
- [[bi:bell]] **Avisos**: las notificaciones del sistema (por ejemplo, un ticket por vencer).
- [[bi:question-circle]] **Ayuda y chat con IA**: abre esta ayuda.
- [[bi:gear]] **Configuración**: todas las configuraciones del sistema, ordenadas por tema.
- [[bi:database]] **Base activa**: muestra con qué empresa o base estás trabajando.
- Tu usuario (por ejemplo **Administrador**): abre el menú con **Cambiar usuario o base**, **Tareas**, **Portal Cliente** (con [[bi:box-arrow-up-right]] para abrirlo y [[bi:clipboard]] para copiar el enlace) y **Ayuda**.

## Cómo es una pantalla de trabajo

Casi todas las pantallas tienen, debajo de la barra de arriba, una **barra de acciones**:

- **A la izquierda**, los botones de la pantalla. El principal es azul (por ejemplo [[bi:plus-circle]] **Nuevo cliente** o [[bi:floppy]] **Guardar**). [[bi:arrow-clockwise]] **Recargar** o **Actualizar** vuelve a consultar. **…** abre más opciones.
- **En el medio**, el buscador con sus filtros.
- **A la derecha**, la cantidad de registros, las flechas [[bi:chevron-left]] [[bi:chevron-right]] para pasar de página y la forma de ver: [[bi:table]] **Listado** o [[bi:kanban]] **Kanban**, según la pantalla.

Más abajo puede haber **tarjetas** con los números más importantes (por ejemplo, total vendido o pendiente de cobro), **solapas** para pasar de una parte a otra de la pantalla, y la tabla con el detalle.

Al pasar el mouse por un botón que solo tiene un dibujo, aparece un cartel con lo que hace.

## Filtros, búsquedas y listados

### Buscador y filtros de la barra de arriba

En casi todos los listados y reportes, la búsqueda y los filtros están en la barra de acciones, en el centro:

- Escribí en el buscador y pulsá Enter para buscar por texto (nombre, cuenta, número…).
- El **embudo** o la **flecha** de la derecha abren el panel de filtros. Está organizado en columnas con título, por ejemplo **Período**, **Comprobante** u **Opciones**.
- Los filtros aplicados se ven como etiquetas al lado del buscador, por ejemplo «Mes anterior». La **x** de cada etiqueta lo saca.
- Para cerrar el panel, hacé clic afuera o pulsá Esc.

En los listados, como Ver comprobantes o Asientos, tocar un rango rápido actualiza la lista enseguida. En los reportes, como Libro diario o Reporte de Ventas, elegís los filtros y después tocás **Generar** o **Aplicar**. Así no se recalcula un reporte grande con cada clic.

### Rangos rápidos de fecha

La columna **Período** ofrece los mismos rangos en todas las pantallas: **Hoy**, **Esta semana**, **Últimos 7 días**, **Mes actual**, **Mes anterior**, **Últimos 30 días**, **Últimos 3 meses**, **Trimestre actual**, **Trimestre anterior** y **Año actual**. **Todo** aparece donde la consulta lo admite. El rango elegido queda marcado en azul.

Por ejemplo, con fecha de hoy 04/11/2026: Últimos 7 días va del 29/10 al 04/11; Mes anterior, del 01/10 al 31/10; Trimestre actual, del 01/10 al 04/11; Trimestre anterior, del 01/07 al 30/09.

Debajo están **Desde** y **Hasta**. Al hacer clic en una fecha se abre el calendario.

### Ordenar y pasar de página

- Tocá el título de una columna para ordenar por ella; otro toque invierte el orden.
- Cuando hay muchos resultados, la tabla se divide en páginas: usá las flechas de arriba a la derecha o **Anterior** / **Siguiente** abajo. En algunas tablas podés elegir cuántos ver por página (por ejemplo **50 por página**).

## Ver el detalle y exportar

### Abrir un comprobante

En los listados que muestran comprobantes (reportes contables, cuentas corrientes, libros de IVA, retenciones, asientos) aparece [[bi:eye]] **Ver** junto al número. Abre el detalle del comprobante encima de la pantalla. Al cerrarlo seguís en el mismo lugar, con el listado, los filtros y la página.

### Exportar

Según la pantalla, podés bajar el resultado en [[bi:file-earmark-excel]] **Excel** (para trabajarlo) o [[bi:file-earmark-pdf]] **PDF** (para imprimir o compartir). Los botones están en la barra de acciones o en **…**.

## Ayuda y chat con IA

Tocá [[bi:question-circle]] (**Ayuda y chat con IA**) en la barra de arriba. La ayuda se abre encima de la pantalla y, al cerrarla, volvés a lo que estabas haciendo sin perder nada.

### Guías

La ayuda abre directo la explicación de la pantalla en la que estás. Arriba podés elegir otro **Manual** de la lista. En el buscador **Buscá en toda la ayuda** escribí lo que necesitás (por ejemplo «facturar», «alta de cliente», «cerrar la caja»): busca en todos los manuales. Tocá una tarea de la izquierda para leerla. **Ver manual completo** muestra el manual entero.

Los dibujitos dentro del texto (por ejemplo [[bi:life-preserver]] o [[bi:floppy]]) son los mismos íconos de los botones de la pantalla: buscá ese dibujo para saber qué tocar.

### Preguntar a IA

1. Tocá [[bi:stars]] **Preguntar a IA**, arriba a la derecha de la ayuda. Si ya habías escrito algo en el buscador de Guías, la pregunta aparece cargada.
2. Escribí tu consulta y tocá [[bi:arrow-up]] o Enter. Por ejemplo: «¿Cómo creo un ticket?» o «¿Cómo cobro dos facturas juntas?».
3. La respuesta te dice cómo llegar desde la pantalla en la que estás y qué botones tocar. Debajo aparecen los manuales que usó: tocá uno para leerlo.

Podés seguir preguntando sobre lo mismo. [[bi:stop-fill]] cancela una consulta en curso, [[bi:plus-lg]] **Nueva conversación** empieza otra y [[bi:clock-history]] **Historial** muestra tus consultas anteriores (se guardan unos dos meses; [[bi:trash3]] borra una).

El chat explica cómo se hacen las cosas según los manuales: no consulta saldos ni movimientos. Si el tema no está en los manuales, lo dice.

Cerrá la ayuda con la **X**, **Volver a la operación** o Esc.

## Buenas prácticas

- **Confirmá la base activa** antes de mirar datos o cargar algo: es lo que define con qué empresa estás trabajando.
- **Filtrá antes de analizar**: acotá el período, el cliente o el módulo.
- **Primero el resumen, después el detalle**: mirá las tarjetas, después la tabla, después abrí el detalle.
- **Una alerta no es un error confirmado**: muchos módulos muestran avisos para revisar, no conclusiones.

## Preguntas frecuentes

### ¿AlfaCore reemplaza a Alfa Gestión?

No. Es la parte web que complementa y moderniza el acceso a la información y a los procesos de Alfa Gestión.

### ¿Todos los usuarios ven los mismos módulos?

No. Depende de los permisos de cada usuario, de los módulos que tiene la empresa y de la configuración.

### ¿Qué hago si una pantalla no carga o da error?

Revisá la base activa y tu conexión. Si sigue, pasale a soporte el **código de incidente** que muestra el mensaje de error.

### ¿Qué hago si no encuentro una opción?

Usá el buscador de **Inicio** (Ctrl + K), la [[bi:question-circle]] ayuda o **Preguntar a IA**.

## Tareas

Cada persona lleva sus pendientes en **Tareas**. Se abre desde el menú de tu usuario (arriba a la derecha) → **Tareas**.

- Escribí la tarea y, si querés, la fecha y el grupo. Las tareas se organizan en **Grupos de tareas**.
- Tocá [[bi:circle]] (**Marcar como hecha**) cuando la termines; [[bi:check-circle-fill]] **Restaurar** la vuelve a pendiente.
- [[bi:arrow-up]] **Subir tarea** y [[bi:arrow-down]] **Bajar tarea** cambian el orden; [[bi:three-dots-vertical]] **Más opciones** muestra el resto.
- [[bi:box-arrow-up-right]] **Ir al módulo de tareas** abre la pantalla completa, con **Recargar** para volver a leer la lista.
