# Consultas con IA

Módulo **Consultas IA** (`/consultas-ia`). Le hacés preguntas en lenguaje común sobre los datos de tu base ("¿cuánto vendimos en noviembre comparado con octubre?", "¿a qué proveedores les debo?") y la IA responde con un resumen y la tabla con el detalle. Las respuestas salen de tus datos: ventas, compras, artículos, clientes, proveedores, cuenta corriente y stock. Los importes de ventas son netos de IVA y las notas de crédito restan.

La IA solo puede **leer** un conjunto de vistas preparadas para consultas: no ve el resto de la base, no puede modificar nada y no ve los tickets ni las conversaciones del servicio de soporte.

Para usarlo hace falta que ALFA NET haya habilitado la base para consultas con IA y que tu usuario tenga el permiso (lo da quien administra el sistema en la pestaña **Configuración**). Cada pregunta gasta créditos de IA del plan del cliente.

## Hacer una consulta

1. Tocá [[bi:plus-lg]] **Nueva consulta** (arriba) o elegí una de las sugerencias.
2. Escribí la pregunta abajo y tocá **Enviar** (o Ctrl+Enter). Si querés, elegí antes en qué **Proyecto** guardarla.
3. Arriba de la respuesta se ve qué datos se consultaron y cuánto tardó. Debajo, la tabla con el detalle y los totales. Si aparece un aviso amarillo (por ejemplo, ventas sin costo registrado), tenelo en cuenta: puede afectar el resultado.
4. Podés seguir preguntando en la misma consulta ("¿y qué artículos explican esa suba?"): la IA tiene en cuenta lo que se habló antes.

Consejos: nombrá el período ("en octubre", "este año", "del 1 al 15 de noviembre"); para un cliente, proveedor o artículo puntual, decí su nombre o código. Si hay varios parecidos, la IA te pregunta cuál es.

Las preguntas de ejemplo que aparecen al empezar dependen del rubro de tu negocio (por ejemplo, un corralón y un kiosco ven ejemplos distintos). El rubro lo configura ALFA NET.

### Preguntar cómo se usa el sistema

También podés preguntar cómo se hace algo: «¿cómo cargo un cheque?», «¿dónde anulo una factura?». La IA te explica los pasos y en qué menú está, según los manuales de AlfaCore. Si tu empresa usa también el programa **Alfa Gestión**, busca además en la base de conocimientos de Alfa Gestión: si la tarea se puede hacer en los dos, primero te explica cómo es en AlfaCore y al final cómo es en Alfa Gestión. Al final de la respuesta dice de dónde sacó la información. Si no hay documentación de esa tarea, te lo dice en lugar de inventar pasos.

### Copiar o exportar una respuesta

**Copiar** deja la respuesta y sus tablas en el portapapeles, listas para pegar en una planilla o un mail. **Exportar a Excel** (arriba de cada tabla) baja la tabla en un archivo de Excel, con los números como números.

### Enviar por email

Si la base lo tiene habilitado y tu usuario tiene el permiso, debajo de cada tabla aparece **Enviar por email**. Escribís a quién se lo mandás (varios, separados por «;»), el asunto y el mensaje, y la tabla va adjunta en Excel. Sale con la cuenta de correo de tu usuario o, si no tenés una, con la de la empresa, y queda en el historial de emails.

Si además la base eligió que **la IA prepare el email**, podés pedírselo directamente: por ejemplo, «mandale a contador@estudio.com el listado de deudores». La IA arma el email y lo deja en pantalla, debajo de la respuesta, con el destinatario, el asunto, el mensaje y los adjuntos. **No sale hasta que lo revisás y tocás Enviar.** Podés corregir cualquier dato antes, o tocar **Descartar** para que no se mande.

### Créditos

Si tu usuario ve los créditos, arriba a la izquierda está lo usado en el mes por el cliente (todas las funciones de IA: bot, informes y consultas) y lo que usaste vos. Cada respuesta muestra cuántos créditos gastó. Al llegar al tope del cliente, o a tu tope propio si tenés uno, las consultas se cortan hasta el mes siguiente o hasta que se amplíe.

### Costos y márgenes

Si tu usuario no tiene el permiso **Ve costos y márgenes**, las columnas de costo, margen y ganancia no se muestran ni se le mandan a la IA, y los rankings por ganancia se ordenan por facturación.

## Organizar el historial

Todas tus consultas quedan guardadas y solo las ves vos.

### Proyectos

Agrupan consultas por tema ("Ventas mensuales", "Cobranzas"). Con [[bi:plus-lg]] al lado de **Proyectos** creás uno; tocando un proyecto se ven solo sus consultas. Para mover una consulta, abrila y usá **Mover a proyecto**. Al borrar un proyecto sus consultas no se pierden: quedan sin proyecto.

### Fijar, renombrar y borrar

**Fijar** deja la consulta arriba, en **Fijadas**. En el menú de los tres puntos podés cambiarle el título o borrarla. El buscador de arriba busca en los títulos, las preguntas y las respuestas.

### Consultas frecuentes

En una respuesta, **Guardar como consulta frecuente** guarda qué datos se consultaron. Después, en **Consultas frecuentes**, la tocás para ver el último resultado y con [[bi:arrow-clockwise]] la actualizás: se vuelven a traer los datos **sin pasar por la IA y sin gastar créditos**. Las fechas como "este mes", "el mes pasado", "este año" u "hoy" se corren solas: "ventas de este mes" guardada en noviembre muestra diciembre cuando la actualizás en diciembre.

## Configuración de Consultas con IA

Pestaña **Configuración** del módulo (`/consultas-ia/configuracion`). La ven el administrador del sistema y quien tenga el permiso **Configurar Consultas con IA** (Seguridad > Autorización de tareas).

### Permisos de cada usuario

Para cada usuario se tilda:

- **Puede usar:** puede hacer consultas. Los usuarios que todavía no se configuraron no pueden, salvo el administrador del sistema.
- **Ve los créditos:** ve el consumo del mes y lo que gastó cada respuesta.
- **Ve costos y márgenes:** ve las columnas de costo, margen y ganancia. Sin este permiso esos datos no le llegan ni a la IA.
- **Envía emails:** puede mandar tablas por email desde las consultas (ver más abajo).
- **Tope propio por mes:** créditos que puede gastar ese usuario en el mes (vacío = sin tope propio; igual rige el tope del cliente).

Tocá **Grabar** (arriba) para guardar.

### Envío de emails

Quien configura elige cómo se mandan los emails desde las consultas en esta base:

- **No se mandan emails:** nadie puede mandar emails desde las consultas. Las tablas igual se pueden bajar en Excel.
- **Solo con el botón "Enviar por email":** es lo que viene configurado. El usuario escribe el destinatario y el mensaje.
- **El botón y, además, la IA prepara el email:** si el usuario se lo pide, la IA deja el email preparado. Siempre lo tiene que confirmar el usuario.

En cualquier caso, solo mandan emails los usuarios que tienen tildado **Envía emails**.

### Modelo y créditos

El modelo de IA lo elige ALFA NET para el cliente y, si hace falta, uno distinto para una base. El avanzado responde mejor preguntas complejas pero gasta unas 10 veces más créditos. La tarjeta **Créditos del cliente** muestra el plan y lo usado en el mes.
