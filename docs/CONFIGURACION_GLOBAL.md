# Modelo de Configuración Central - TA_CONFIGURACION

## Modelos de etiquetas de artículos

El grupo `ARTICULOS` conserva un formato por base y por modelo en `ARTICULOS-ETIQUETAS-ARTICULO` y `ARTICULOS-ETIQUETAS-GONDOLA`. Se graban en `VALOR` al guardar desde **Artículos → Etiquetas → Configurar modelo**. Al faltar una clave, se usa el modelo estándar de 58 × 30 mm para artículo o de 75 × 40 mm para góndola. La actualización `2026-12-03-060` incorpora el menú y el permiso explícito de diseño. [Uso e impresión](../src/AlfaCore/Docs/manual_archivos.md#imprimir-etiquetas-de-artículos-y-góndolas).

## Infraestructura del servidor: lectores documentales

Excepción de instalación (no funcional ni por usuario): **Administrar → Servidor** configura Python y, opcionalmente, script/carpeta de trabajo de Recepción documental para todas las bases de esta instancia. Solo SuperAdmin autenticado puede consultar la administración, guardar o ejecutar la prueba. Se persiste atómicamente en `App_Data/servidor/lectores.json`, excluido del repositorio y de la publicación; el actualizador preserva esa carpeta. No escribe appsettings.json ni .env. Cambios efectivos sin reiniciar, con auditoría central y errores AUX_ERR. Si falla la auditoría, se restituye la configuración anterior. En instalaciones con varios servidores, se configura cada instancia.

Prioridad de Python: excepción explícita `TARJETAS-PYTHON` (solo tarjetas) → Python común del servidor → `InterfacesIaComprasPythonExe` anterior de la base → `python` del PATH. Vacío o `python` en TARJETAS-PYTHON heredan el valor común. Script y carpeta de compras usan los valores comunes cuando están informados, y mantienen sus valores anteriores por base cuando están vacíos. Las bases nuevas heredan automáticamente. Recepción documental ya no ofrece edición de rutas ni las persiste al guardar opciones funcionales; la prueba obtiene las rutas persistidas en el servidor y no ejecuta rutas enviadas desde el formulario.

La actualización `2026-10-30-002__administrar_servidor_menu_web.sql` registra metadatos web sin tocar menú/permisos legacy. El acceso se publica en la navegación de Administrar y se mantiene oculto en el menú funcional de bases; la guarda SuperAdmin del servicio es independiente de permisos funcionales. Ver [manual de instalación](../src/AlfaCore/Docs/manual_admin_servidor.md).

## Recepción documental de tarjetas

`TARJETAS-DOCUMENTAL-HABILITADO` (CAJA, SI inicial) habilita el worker de tarjetas para esta base. `TARJETAS-DOCUMENTAL-MINUTOS` (CAJA, 20 inicial; 1..120) limita cada intento. Se agregan con `2026-10-31-003`, sin sustituir valores existentes. El worker usa la selección central explícita de bases de recepción y la asignación de instancia existentes; no depende de InterfacesIaComprasHabilitado ni de su lector de facturas. Respeta ProcesosSegundoPlano:Deshabilitados. Los límites de agrupación/IA y el Python siguen siendo los de tarjetas; el usuario/criterios/propuestas se conservan en los auxiliares operativos, no como configuración de usuario. [Circuito y operación](../src/AlfaCore/Docs/manual_conciliacion_tarjetas.md).

## Búsqueda automática de tarjetas

`TARJETAS-BUSQUEDA-AUTOMATICA` (CAJA, SI inicial), `TARJETAS-AUTO-MAX-DIAS` (3; 1..7) y `TARJETAS-AUTO-MAX-INTENTOS` (1000000; 100..1000000 por pasada) se incorporan con `2026-10-31-004`. Los valores de la pantalla son temporales. La búsqueda elige alcances dentro del filtro y límites autorizados; no amplía tolerancias ni modifica configuración compartida. Puede consultar un plan IA para una segunda pasada y usar después los lotes de movimientos existentes. No hace bucles ilimitados, confirma ni desconcilia. Desactivar el modo conserva el motor anterior y su máximo de intentos. Se reutilizan la credencial/modelo existentes y los permisos por cuenta/unidad; [contrato técnico](modulos/conciliacion-tarjetas.md).

## Conciliación de tarjetas

La actualización `2026-10-31-001__caja_tarjetas_agrupaciones_parametros.sql` incorpora en CAJA `TARJETAS-AGRUPA-MAX-MOV` (200; 1..500 por día/grupo), `TARJETAS-AGRUPA-MAX-LOTES` (4; 1..6 conceptos del mismo lote/presentación/terminal) y `TARJETAS-AGRUPA-MAX-INTENTOS` (100000; 100..1000000), sin reemplazar valores existentes. Sin esas claves se usan los mismos iniciales. Junto con TARJETAS-IA-DIAS y TARJETAS-IA-MAX-FILAS se leen en Asistir con IA → Criterios de búsqueda; los cambios del formulario son temporales para la página y se revalidan en el servicio. Valores de la base los recarga. No se cambia TARJETAS-TOLERANCIA ni se escriben asientos. El motor local busca totales diarios y subconjuntos positivos con cantidad e importe, respetando fecha y sucursal. El modelo recibe los restantes y conserva su límite de 20; las propuestas locales de mayor tamaño pueden confirmarse en bloque, hasta 500 por lado/grupo, con revalidación de huellas y aceptación individual de diferencias.

`TARJETAS-IA-DIAS` (CAJA, inicial `3`, de 0 a 31) define la cercanía entre fechas de operación/presentación de ambos lados. `TARJETAS-IA-MAX-FILAS` (CAJA, inicial `2000`, de 50 a 2000) limita pendientes por lado en cada petición a la IA, incluyendo otras páginas. Si el período lo supera, se planifican lotes de fechas con el margen completo de candidatos; no se recortan filas. Si un solo día y sus candidatos exceden el límite, se rechaza el plan antes de enviar peticiones y se informa la fecha para filtrar por sucursal o conciliar parte de ese día. Se agregan mediante `2026-10-27-004`, sin cambiar valores existentes. La IA respeta `TARJETAS-TOLERANCIA` y reutiliza `OPENAI_API_KEY`, `OPENAI_MODEL` y el registro de consumo CONCILIACION existentes. La lectura del PDF sigue siendo local; **Asistir con IA** envía solo el detalle necesario de liquidación y movimientos autorizados, no el PDF. Las propuestas pueden revisarse individualmente o seleccionarse para confirmar juntas como vínculos independientes, siempre con confirmación explícita y aceptación/motivo para diferencias; no registra LT/IVA ni cambia importes.

La actualización `2026-10-27-002` registra en CAJA `TARJETAS-PYTHON` (ejecutable Python: vacío o el valor inicial `python` reutilizan `InterfacesIaComprasPythonExe` de Recepción documental; una ruta explícita permite una instalación propia; requiere pypdf en ese intérprete del servidor), `TARJETAS-TOLERANCIA` (importe absoluto por selección, inicial `1.00`, válido de 0 a 100) y `TARJETAS-ASOCIACIONES` (ValorAux JSON, inicial `[]`). Cada asociación tiene Banco, Comercio, Tarjeta, Cuenta y Sucursal; se recuerda solo al importar con la opción explícita. No se fija 0001/Nación ni 0002/Patagonia. Las cuentas se validan contra MA_CUENTAS TJ activa, imputable y en pesos. La tolerancia no modifica importes y requiere motivo para diferencias. No registra LT, asientos ni IVA. Ver [módulo](modulos/conciliacion-tarjetas.md).

La detección de cuenta al seleccionar un PDF reutiliza `TARJETAS-IA-DIAS` para consultar las fechas de operación con margen, y `TARJETAS-TOLERANCIA` para la evidencia orientativa de bruto diario de lotes. No agrega claves ni usa IA en esa detección; los pares individuales se comparan por importe exacto. Las asociaciones recordadas se validan contra las cuentas TJ activas en pesos. La elección automática es una sugerencia revisable, no confirma conciliaciones.

## Adjuntos de Conversaciones

Los archivos nuevos de Conversaciones se guardan una sola vez por contenido (SHA-256) en `App_Data/uploads/conversaciones/<base>/_contenido/`, y en `CONV_ADJUNTOS.ArchivoContenido` queda una sola copia por hash (las demás filas quedan `SQL_COMPARTIDO` y leen la de la fila más antigua). El job `ConversacionesAdjuntosCompactacionHostedService` compacta lo grabado antes, de a lotes. Claves (grupo `CONVERSACIONES`, agregadas por `2026-11-13-001` sin reemplazar valores): `CONVERSACIONES-ADJUNTOS-COMPACTAR` (SI inicial; NO lo apaga en esa base), `CONVERSACIONES-ADJUNTOS-COMPACTAR-LOTE` (50; 1..500 adjuntos por pasada) y `CONVERSACIONES-ADJUNTOS-BORRAR-HUERFANOS` (NO inicial). Los archivos de las carpetas de conversación que ninguna fila usa (huérfanos, de más de 2 días) primero solo se informan en la auditoría (`CompactarAdjuntosHuerfanos`, con cantidad y bytes); se borran recién con esa clave en SI. Liberar `ArchivoContenido` no achica el archivo de la base: el espacio queda libre adentro para lo nuevo, y achicarlo es una tarea del DBA. Respeta `ProcesosSegundoPlano:Deshabilitados`.

## Base de demostración reiniciable

`DEMO-BASE-REINICIABLE` (CAJA) identifica únicamente `ALFANET_DEMO` en `SERVER-ALFAVB6`. Su valor debe ser `ALFANET_DEMO`. La herramienta de restablecimiento exige esta marca además de validar servidor, nombre interno del respaldo y archivos físicos antes de cerrar conexiones o restaurar. No habilita un reinicio en otras bases ni se distribuye por el actualizador general. Ver [operación y respaldo de la demo](../tools/conciliacion_demo/README.md).

## Demos de venta (Administrar → Demos)

Las carga sola `VentaDemoAdminService` en cada base demo (grupo SISTEMA). No se cargan a mano:

- `VENTA_DEMO` = `SI`: marca la base como demo de venta. Desde ahí no se manda ningún email real
  (`CorreoSalienteService.EsBaseDemoAsync`).
- `EMAIL_SERVER` / `EMAIL_PORT` / `EMAIL_CTA` / `EMAIL_PASS` / `EMAIL_SSL`: cuenta inexistente
  (`smtp.demo.invalid`) para que ningún envío caiga en la cuenta de respaldo de ALFA NET.
- `TPV_COMPROBANTE_DEFAULT` = `FP`: comprobante con el que arranca el punto de venta cuando el equipo no
  tiene uno propio (`{equipo}_GOUR_CPTE_PC`). Sirve para cualquier base; en la demo evita la factura
  electrónica, porque no tiene certificado de ARCA. En la demo se borran los `{equipo}_GOUR_CPTE_PC`
  que trae la plantilla. También fija el comprobante inicial de Ventas → Carga directa (si está entre los
  tipos habilitados).
- `USAPROFORMA` / `USAFACTURAPROFORMA` = `SI` y `NOFACTURAVENCIDOS` = `NO`: para que las demos graben
  proformas sin frenar por deuda vencida (la carga directa ya aplica el control con `SI`, ver abajo).

Configuración del servidor (`appsettings` / `.env`): `VentaDemo:TopeIaCreditos` (3000) es el tope de
créditos de IA que se le pone a cada cliente central demo. `VentaDemo:CorrerFechasTablas` (lista de patrones
LIKE; por defecto `TICK[_]%` y `ALFACORE[_]PARTES[_]HORAS%`): tablas cuyas fechas se corren al día al volver
a cero.

Alta de bases nuevas (registro público y demos): `RegistroPublico:AjustesIniciales` (clave → valor) cambia
el valor de claves de `TA_CONFIGURACION` que trae la plantilla. Sin la sección se aplica
`NOFACTURAVENCIDOS = NO`: con `SI`, Ventas → Carga de comprobantes no factura (FC/FP) a un cliente con
comprobantes impagos vencidos hace más de 7 días y que no sea de contado (igual que Alfa Gestión: usa
`NW_ComprobantesVencidos`, ignora saldos de hasta $1 y respeta la autorización `MA_CLAVEPIN` motivo 10 del
cliente); una base nueva no tiene a quién cobrarle. Solo cambia claves que existen; no toca el grupo.

## FTP de ALFA NET (imágenes de artículos)

Las imágenes de artículos (maestro, catálogos, carrito, punto de venta) se leen y suben al FTP de ALFA NET. Sus credenciales **no** están en el código ni en `TA_CONFIGURACION`: se toman de las variables de entorno `ALFANET_FTP_HOST`, `ALFANET_FTP_USUARIO` y `ALFANET_FTP_CLAVE`, cargadas por el mismo `.env` del servidor (y del equipo de desarrollo). Las lee `AlfaNetFtpCredenciales`. Sin ellas, las imágenes ya cacheadas se siguen viendo, no se descargan ni suben nuevas, y queda un aviso en el log. Interfaces usa ese mismo FTP como destino por defecto cuando su configuración no tiene host, usuario o clave propios. El script `scripts/subir_imagenes_articulos.bat` usa las mismas variables (o las pregunta).

## Ayuda global con IA

El chat del icono **?** reutiliza `OPENAI_API_KEY` y `OPENAI_MODEL` del servidor, cargados por el mecanismo `.env` existente, con el mismo fallback general que las otras funciones de IA. No agrega parámetros propios ni guarda credenciales en `TA_CONFIGURACION`. El consumo se identifica como `AYUDA`. Sin clave configurada, las guías siguen disponibles. Ver [arquitectura de ayuda](arquitectura/ayuda-contextual.md).

Los **informes al cliente** de los tickets (solapa Informes, botón **Generar con IA**) usan `OPENAI_API_KEY` y el modelo de `OPENAI_MODEL_INFORMES` (variable de entorno del servidor, cargada por el mismo `.env`); si está vacía usan `OPENAI_MODEL` como el resto de la IA. Se recomienda un modelo más capaz que el general (por ejemplo `gpt-5.6`): el informe lo lee el cliente y se pide pocas veces. El consumo se registra con la función `INFORME_TICKET`. Requiere la actualización 2026-11-19-061__tickets_informes_cliente.sql.

## Llave común de los servidores (Asistente IA)

Variable de entorno **de máquina** `ALFACORE_LLAVE_COMUN` (decisión de Alberto, 21/12/2026). Con ella se cifra la clave del login de solo lectura que el Asistente IA y el MCP usan para cada base (`ALFA_CENTRAL.MCP_BASE.ClaveCifrada`), y cualquier servidor que tenga la **misma** llave la puede leer. Sin la variable se sigue cifrando con DPAPI, que solo puede leer el servidor donde se habilitó la base.

- Valor: 32 bytes al azar en base64. **El mismo en todos los servidores web** (.32 y .53). Nunca va al repo, a la base ni a un `.env` del proyecto; la copia de respaldo se guarda en el administrador de contraseñas de ALFA NET.
- Generarla una sola vez (PowerShell): `$b = New-Object byte[] 32; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b); [Convert]::ToBase64String($b)` (sirve en Windows PowerShell 5.1; el atajo `RandomNumberGenerator::GetBytes(32)` solo existe en PowerShell 7)
- Cargarla en cada servidor: Panel de control → Sistema → Configuración avanzada → Variables de entorno → **Variables del sistema** → Nueva → `ALFACORE_LLAVE_COMUN`. Después reiniciar el servidor (IIS no toma variables de máquina nuevas hasta reiniciar). El MCP corre en .53 (`AlfaCoreMcp`) y tiene que estar publicado con `scripts\actualizar_mcp.bat` en una versión que lea "aes:" antes de pasar las bases.
- Al arrancar, cada servidor que tiene la llave pasa solo a la llave común las claves que él guardó con DPAPI (`McpLlaveComunHostedService`, 45 s después de iniciar; se apaga con `ProcesosSegundoPlano:Deshabilitados`). O sea: cargar la llave y reiniciar alcanza. A mano está el botón **Pasar a la llave común** en Administrar → Bases registradas, que hace lo mismo en el servidor donde se aprieta (cada uno solo puede leer las "dpapi:" que se habilitaron desde él). Vuelve a cifrar la clave ("dpapi:" → "aes:") sin tocar los logins SQL ni revocar las conexiones de Claude/ChatGPT (`MCP_REFRESH_TOKEN`); por eso es mejor que deshabilitar y volver a habilitar. Las bases habilitadas después ya se guardan con "aes:".
- Si se pierde la llave: generar una nueva, cargarla en los servidores y volver a habilitar las bases. No se pierden datos.

## Conciliación bancaria inteligente

`CONCILIACION-COBRANZA-AJUSTE` (CAJA, ValorAux JSON) conserva `Cuenta` (vacía inicialmente) y `Limite`
(inicial `1.00`, permitido 0..100 pesos, dos decimales; 0 deshabilita ajustes). Se incorpora por
`2026-10-29-001__caja_cobranza_ajuste_centavos.sql` sin reemplazar valores existentes. La cobranza no
activa ajustes automáticamente: el operador agrega uno y elige cuenta, importe con signo y motivo.
Recordar cuenta se ejecuta únicamente al confirmar exitosamente la CB, en su misma transacción.
Se ofrecen cuentas activas, imputables y en pesos, sin medio de pago ni pertenencia a clientes o
proveedores, con nombres de ajustes/redondeos/diferencias/gastos/otros ingresos o egresos. Se excluyen
impuestos, retenciones, IVA y diferencias de cambio. La configuración recordada nunca habilita una
cuenta que dejó de cumplir el catálogo. Un importe positivo aumenta la cancelación del cliente
contra débito de la cuenta de ajuste; uno negativo la reduce contra crédito. No modifica el importe
del extracto ni genera libros fiscales. Requiere aceptación del operador al confirmar el recibo.

La lectura de extractos PDF reutiliza `InterfacesIaComprasPythonExe` de Recepción documental en la base activa, con fallback a `python` del PATH del servicio si no hay ruta configurada. Requiere pypdf instalado en ese mismo intérprete. No agrega una clave propia ni usa TARJETAS-PYTHON como configuración bancaria; ambos lectores comparten el transporte local y conservan sus formatos y validaciones específicos.


`CONCILIACION-IA-MAX-FILAS` (CAJA): máximo de pendientes por lista en un análisis, inicial 300, permitido 50 a 1000. Si se excede se requiere acotar filtros; no se envía una muestra parcial. `CONCILIACION-IA-MODELO` (CAJA): modelo opcional para esta función; vacío reutiliza OPENAI_MODEL del servidor y su fallback vigente. La clave proviene de OPENAI_API_KEY, cargada por el mecanismo .env existente, y no se guarda en la base del cliente. El consumo se registra con función CONCILIACION. La IA utiliza tolerancia, margen de días y referencia del circuito banco/Alfa; no cambia esos criterios ni confirma automáticamente. Requiere actualización 2026-10-23-001__caja_conciliacion_ia.sql.

`CONCILIACION-ASIENTOS` (CAJA, ValorAux JSON): subdiario y reglas de conceptos para proponer contrapartidas de CC desde extractos. La regla identifica nombre, clasificación, cuenta bancaria opcional, texto contenido en la descripción, contrapartida y detalle predeterminado. Las reglas por banco/texto tienen prioridad; los empates no se resuelven automáticamente. El subdiario vacío conserva el comportamiento observado de CC legacy. No hay cuentas predeterminadas inventadas: deben elegirse del catálogo contable activo en pesos. Ver el módulo de conciliación y su manual.

`CONCILIACION-GASTOS-BANCARIOS` (CAJA, ValorAux JSON): cuentas por concepto (Gastos, IvaCredito, IvaPercepcion, Iibb, Ganancias, Idc), alícuota de IVA (21), detalle y textos opcionales por concepto del asiento mensual de gastos e impuestos bancarios. Se crea al generar el primer asiento, con las cuentas tomadas del asiento modelo. `CONCILIACION-GASTOS-MODELO` (CAJA, VALOR): nombre del asiento modelo de Alfa Gestión usado solo para sugerir las cuentas la primera vez (inicial `GASTOS BANCARIOS`).

Si no hay reglas, el editor propone un borrador a partir de descripciones específicas y únicas del catálogo activo: gastos/comisiones bancarios, intereses pagados/ganados, retenciones bancarias de IIBB, IVA específico de comisiones bancarias y Ley 25.413. Los códigos se toman de la base, sin códigos fijos. Se conserva el subdiario; la propuesta no se guarda ni participa del matching hasta que el usuario guarda la configuración. Las reglas existentes nunca se completan ni sustituyen automáticamente.

Desde **Conciliar cuenta → Criterios de propuestas** se guardan en esta base las claves `CONCILIACION-TOLERANCIA-BANCO` (importe absoluto por par, inicial `1.00`, de 0 a 100 con dos decimales), `CONCILIACION-COMPARAR-FECHA` (SI inicial) y `CONCILIACION-COMPARAR-REFERENCIA` (NO inicial). Se utiliza el margen existente `CONCILIACION-DIAS-BANCO`. La cuenta, moneda y sentido siempre deben coincidir. Referencia activada exige un valor no vacío e igual, sin espacios exteriores. Desactivar fecha elimina solo la prueba de cercanía: se conserva el período consultado. Se distinguen estas claves del matching de facturas/cobranzas y su tolerancia existente. La tolerancia no modifica importes ni genera ajustes contables. Confirmar una diferencia dentro del margen exige aceptación explícita y motivo; se auditan diferencia, tolerancia usada y motivo original en BK_Conciliacion.

`CONCILIACION-DIAS-BANCO` (CAJA): margen de fecha para sugerencias banco/Alfa, valor inicial `3`, entero entre 0 y 31. Se conserva el valor existente al actualizar. No confirma vínculos ni habilita diferencias de importe.

`CONCILIACION-TOLERANCIA` (grupo `CAJA`): margen para sugerencias exactas y múltiples, con valor inicial `1.00` y punto decimal. Se conserva el valor existente durante la actualización. No habilita ajustes contables automáticos. Ver [documentación del módulo](modulos/conciliacion-bancaria.md).

## ⚠️ Regla crítica del sistema

La tabla `TA_CONFIGURACION` es el **repositorio único de configuración del sistema**.

👉 TODO parámetro configurable debe registrarse en esta tabla.  
👉 NO se deben hardcodear valores en código.  
👉 NO se deben crear tablas paralelas de configuración sin justificación.

## ⛔ Regla absoluta: nunca vaciar `TA_CONFIGURACION`

`TA_CONFIGURACION` funciona como el **registro/configuración central de Alfa Gestión y AlfaCore**.

Nunca debe incluirse en scripts de limpieza, reinicio, depuración, pruebas, vaciado de colas, borrado masivo o mantenimiento general.

Prohibido ejecutar sobre esta tabla, salvo pedido explícito y acotado sobre claves concretas:

- `DELETE FROM TA_CONFIGURACION`
- `TRUNCATE TABLE TA_CONFIGURACION`
- borrados por `GRUPO` completo
- updates masivos sin `WHERE CLAVE = ...`
- cualquier limpieza automática que la trate como tabla operativa

Si una tarea necesita limpiar datos de un módulo, se deben identificar únicamente sus tablas operativas. `TA_CONFIGURACION` solo puede modificarse clave por clave, con objetivo claro y verificable.

---

## 🧱 Estructura de la tabla

```sql
TA_CONFIGURACION
```

| Campo                   | tipo | Descripción |
|------------------------|------------|
| GRUPO                  | [nvarchar](50) NOT NULL| Agrupación funcional (COMPRAS, VENTAS, DATOS, CONVERSACIONES, etc.) |
| CLAVE                  | [nvarchar](50) NOT NULL| Identificador único de configuración (NO se repite) |
| VALOR                  | [nvarchar](150) NULL|Valor principal (SI/NO, texto corto, código, etc.) |
| ValorAux               | [ntext] NULL|Valor extendido (JSON, texto largo, configuraciones complejas) |
| DESCRIPCION            | [nvarchar](50) NULL| Descripción funcional para el usuario |
| FechaHora_Grabacion    |  [datetime] NULL| Auditoría |
| FechaHora_Modificacion |  [datetime] NULL| Auditoría |

---

## 🧠 Concepto de diseño

La combinación:

GRUPO + CLAVE

es la clave primaria lógica del sistema de configuración.

👉 El sistema SIEMPRE debe buscar configuraciones por `CLAVE`.

---

## 📌 Reglas de uso obligatorias

### 1. Uso de CLAVE

- Debe ser única en todo el sistema
- Debe ser descriptiva
- Debe seguir una convención clara

Ejemplos:

CUENTA-CAJA  
WHATSAPP-TOKEN  
CONVERSACIONES-AUTOASIGNACION  
STOCK-CONTROL-NEGATIVO  

---

### 2. Uso de GRUPO

COMPRAS  
VENTAS  
STOCK  
CAJA  
CONTABILIDAD  
CONVERSACIONES  
SISTEMA  
USUARIOS  

IMPORTANTE: El GRUPO es organizativo, NO es clave de búsqueda principal.
---

### 3. Uso de VALOR
Para valores simples:
SI / NO  
CODIGOS  
NUMEROS  
TEXTOS CORTOS  

Ejemplo: CLAVE: CONVERSACIONES-HABILITADO VALOR: SI

SI el valor a grabar supera los 150 caracteres (maximo para el campo valor) debe dejar valor en blanco y grabar en valor_aux
al leer si valor esta vacio y valor_aux tiene datos debe tomar valor_aux
---

### 4. Uso de ValorAux

Para configuraciones complejas: 
JSON Texto largo 
Estructuras avanzadas 
Ejemplo: { "timeout": 30, "autoAsignacion": true, "usuarios": [1,2,3] }

SI el valor a grabar supera los 150 caracteres (maximo para el campo valor) debe dejar valor en blanco y grabar en valor_aux
al leer si valor esta vacio y valor_aux tiene datos debe tomar valor_aux
---

### 5. Configuración por usuario
Cuando la configuración es específica de usuario:
Se debe usar esta convención en CLAVE:
USUARIO_{ID}_{CLAVE}

Ejemplo:
USUARIO_5_CUENTA-CAJA

Ejemplo: USUARIO_5_CUENTA-CAJA USUARIO_3_CONVERSACIONES-FILTRO
Alternativa válida (si ya la usás): USUARIO_CUENTA-CAJA 
(Pero la recomendación es incluir ID para evitar ambigüedad)
---
### 6. Descripción 
Debe explicar claramente: 
Qué hace la configuración Para qué sirve 
Ejemplo: "Define si el módulo de conversaciones está habilitado"

---

## 🚫 Anti-patrones

- Hardcodear valores
- Duplicar claves
- Crear tablas paralelas

---
## Uso en desarrollo (obligatorio)
Antes de agregar lógica configurable: 
Verificar si ya existe la CLAVE 
Si no existe → crear en TA_CONFIGURACION 
Documentar en este archivo si es relevante 
Usar siempre acceso centralizado (service/helper)

Ejemplos reales 
Habilitar módulo 
GRUPO: CONVERSACIONES 
CLAVE: CONVERSACIONES-HABILITADO 
VALOR: SI 

Carga de viajes
GRUPO: VIAJES
CLAVE: VIAJES-PORCENTAJES-ADICIONALES-HABILITADOS
VALOR: 3
DESCRIPCION: Cantidad de porcentajes adicionales habilitados en carga de viajes

Login central multi-cliente
ConnectionStrings:AlfaCentral
Debe apuntar a la base ALFA_CENTRAL y contiene users, Clientes y bases.
El selector de bases del sistema toma la conexión activa desde esa estructura.

Token WhatsApp 
GRUPO: CONVERSACIONES 
CLAVE: WHATSAPP-TOKEN 
VALOR: (vacío) 
ValorAux: token largo Cuenta por usuario 
GRUPO: CAJA 
CLAVE: USUARIO_5_CUENTA-CAJA 
VALOR: 110101

## Beneficio 
Permite que el sistema sea: 
Configurable sin deploy 
Escalable 
Multiempresa 
Adaptable a distintos clientes

### Decisión arquitectónica
Esta tabla funciona como: 
Feature flags 
Configuración funcional 
Parametrización por cliente 
Parametrización por usuario 
Integración con APIs externas

---
## 🔒 Regla final

👉 Si algo puede configurarse, debe vivir en TA_CONFIGURACION


### Cuentas para vista previa LT de tarjetas

`TARJETAS-LT-CUENTAS` (CAJA): JSON en `ValorAux` con la relación de conceptos a cuentas por banco/comercio/tarjeta/cuenta TJ. Configuración por base; se crea al guardar desde Preparar LT. No contiene credenciales y no registra comprobantes.

- `CONCILIACION-GASTOS-COMPROBANTE` (grupo `CAJA`, `VALOR`, por defecto `GB`): tipo de comprobante contable (letra X) del asiento mensual de gastos bancarios de la conciliación. El script `2026-11-11-008` da de alta `GB` ("GASTO BANCARIO", X del 1 al 99999999, próximo 1, código ARCA 039) en la tabla de comprobantes solo si no existe; si ya está, no se toca. Si el comprobante configurado no existe, se usa `CC`.
