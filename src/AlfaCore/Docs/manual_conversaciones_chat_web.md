# Manual - Chat del sitio web

Con el chat del sitio web, los visitantes de tu página (por ejemplo, un sitio WordPress) pueden
escribirte desde una burbuja en la esquina de la pantalla. Los mensajes llegan a **Conversaciones**,
junto con los de WhatsApp, Instagram, Facebook y Mercado Libre.

## Activarlo

1. Entrá a **Conversaciones → Configuración → Canales → Chat del sitio web**.
2. Tocá [[bi:key]] **Generar clave**. Se hace una sola vez por base.
3. Tildá **Activar chat del sitio web**.
4. Elegí el título, el color y el mensaje de bienvenida que ve el visitante.
5. En **Dominios permitidos** escribí el dominio de tu sitio (por ejemplo `misitio.com`). Así el chat
   solo funciona desde tu página. Si lo dejás vacío, funciona desde cualquier sitio que tenga el código.
6. Tocá **Guardar chat del sitio web**.
7. Tocá [[bi:clipboard]] **Copiar código** y pegalo en tu sitio, antes de `</body>`. En WordPress podés usar un plugin
   para insertar código en el pie de página, o un bloque **HTML personalizado** dentro de una entrada.

## Distinguir desde qué página escriben

El código tiene un campo `data-contexto=""`. Si pegás el código en una entrada puntual, podés
completarlo con un texto corto que la identifique, por ejemplo:

```html
data-contexto="actualizacion-v3-2"
```

En la bandeja, la conversación muestra la página desde la que escribió el visitante y ese contexto.

## Atender las consultas

- Las conversaciones del sitio aparecen en la bandeja con el ícono de globo [[bi:globe2]], en **Todos** o filtrando
  por **Chat del sitio web**.
- Si el **Bot de Conversaciones** está activo y tiene marcado el canal **Chat del sitio web** (Configuración →
  Bot de Conversaciones → General → Canales), responde primero. Cuando no puede resolver la consulta, la deriva
  a un agente y, si está activada la opción, genera un ticket y le pasa el número al visitante.
- Con la opción **Pedir el número de WhatsApp y la razón social al visitante**, el asistente los pide
  una sola vez, junto con su primera respuesta. Cuando el visitante los manda, quedan guardados en la
  conversación (se ve una nota "Datos del visitante del chat web") y, si el número coincide con un
  contacto cargado, la conversación queda vinculada a ese cliente.
- Para responder vos, escribí normalmente en la conversación. El visitante ve tu respuesta en
  unos segundos, mientras tenga el chat abierto.

## Tené en cuenta

- El visitante no se identifica al entrar: aparece como "Visitante web" salvo que deje su nombre o
  pase sus datos cuando el asistente se los pide. Mientras no quede vinculado a un cliente, el
  asistente no informa saldos ni pedidos.
- No se pueden enviar archivos adjuntos por este canal.
- La conversación se mantiene mientras el visitante navega por el sitio. Si cierra la pestaña o el
  navegador, la próxima vez empieza una charla nueva (la anterior queda en la bandeja).
- El visitante puede empezar de cero cuando quiera con el botón "Nueva conversación" (la flecha
  circular arriba de la burbuja). En la bandeja aparece como otra conversación.
