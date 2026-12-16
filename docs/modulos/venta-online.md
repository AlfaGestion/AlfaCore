# Venta online de AlfaCore (rubros, demo directa, vendedores)

> Estado: fase 1 en desarrollo (2026-11-23). Referencia de modelo comercial: nogosoft.ar.
> Diseño visual aprobado como base: lienzo "AlfaCore — Página de venta" (Claude).

## Objetivo

Vender AlfaCore como abono mensual con un circuito 100 % online:

1. El visitante entra a la página pública y elige **su rubro**.
2. Entra **directo a una demo** con un negocio de ejemplo, sin registrarse.
3. Contrata online, se le crea su base y paga con débito automático.
4. Se da de baja con un botón (botón de baja y de arrepentimiento, Defensa del Consumidor).
5. Vendedores externos traen clientes con su link y cobran comisión. La página de vendedores
   existe pero no se enlaza desde ningún lado (link oculto, `noindex`).

## Qué ya existe y se reutiliza

- Modo SaaS: `ALFA_CENTRAL` (`Clientes`, `bases`, `Modulos`, `ClienteModulos`, `Planes`, `Cargos`).
- Landings de módulos: `/modulos`, `/landing/{slug}` (`LandingContenidoCatalogo`, `wwwroot/css/landing.css`,
  tabla `LandingModulos` para suspender sin tocar código).
- Registro público con prueba de 30 días: `/registrarme` (`ICentralRegistrationService`, reCAPTCHA).
- Login SaaS: `IAppUserSessionService.LoginAsync` + `ILegacyBaseUserSessionService.ResolveByCentralLoginAsync`.
- Jobs: `BackgroundService` registrados en `Program.cs`.

## Fases

### Fase 1 — Página por rubros + demo directa (en curso)

- `/sistema`: página de venta. Grupos de rubros (bares y cafeterías, comercios, distribuidoras,
  servicios técnicos); cada rubro lleva a `/demo/{rubro}`. Contenido en `VentaRubrosCatalogo`
  (`Models/VentaRubrosModels.cs`), igual criterio que `LandingContenidoCatalogo`.
- `/vendedores`: programa de vendedores, `noindex`, sin enlaces desde el sitio.
- `/demo/{rubro}`: resuelve el rubro → familia → demo (`ALFA_CENTRAL.dbo.VentaDemos`), hace login
  automático con el usuario central de la demo y navega a `/{idweb}/{idbase}/{RutaInicial}`.
  - La clave del usuario demo **no** va en la tabla ni en el repo: se lee de configuración
    `VentaDemo:Claves:{FAMILIA}` (user-secrets / `appsettings.Server.json` / variable de entorno
    `VentaDemo__Claves__BARES`).
  - Barra "DEMO" arriba de todo mientras el usuario central sea uno de `VentaDemos`.
- Tabla central `VentaDemos` (`docs/base-datos/sql-referencia/venta_demos.sql`): la crea sola
  `CentralVentaDemosSchema` la primera vez que se usa Administrar → Demos.

**Administrar → Demos (`/admin/demos`, `VentaDemoAdminService`), desde 2026-11-30:**
1. **Crear demo** de una familia: cliente central `DEMO` + familia (ej. `DEMOBARES`), usuario central
   `demo.bares` con clave generada (se guarda en `VentaDemos.Clave`; `VentaDemo:Claves:{Familia}` en la
   configuración del servidor tiene prioridad), base nueva restaurada desde la plantilla del registro
   (`RegistroPublico:BackupTemplatePath`, hoy `C:\AlfaCore\Backups\Plantillas\ALFAWEB_PLANTILLA_curada.bak`
   en el servidor SQL), módulos de la familia activos (`VentaFamilia.Modulos`), permisos web del usuario
   demo = todo el menú menos usuarios, autorizaciones, actualizaciones y configuración
   (`VentaDemo:MenuExcluido` para cambiarlo).
2. Entrar con **Probar** y cargar el negocio de ejemplo (artículos, mesas, clientes, ventas).
3. **Guardar estado actual**: `BACKUP ... COPY_ONLY` a `VentaDemo:CarpetaBackups` (por defecto
   `...\Backups\Demos` al lado de la plantilla), queda en `VentaDemos.BackupDorado`.
4. Cada noche (`VentaDemo:HoraReset`, 4 a 6 h) `VentaDemoResetHostedService` restaura cada demo activa
   con estado guardado. La reserva es un `UPDATE` atómico sobre `UltimoResetUtc`: con los dos servidores
   web prendidos, cada demo se restaura una sola vez. También hay **Volver a cero** manual y **Pausar**.

**Estado al 30/11/2026:** demo **BARES** creada: cliente central `DEMOBARES`, base **#4291 `AW_DEMOBARES`**,
usuario `demo.bares`, negocio "Café La Esquina" (23 artículos en 4 rubros con color, mostrador
"CAFE LA ESQUINA" y salón "SALON CAFE" con sectores Salón y Vereda, caja abierta). Estado guardado en
`C:\AlfaCore\Backups\Demos\AW_DEMOBARES_dorado.bak` (servidor SQL 10.8.0.31). Probado como visitante:
entra sin registro, vende y cobra en factura proforma, no manda emails, no abre Usuarios/Configuración/
Actualizaciones, y "Volver a cero" restaura.

- **Plantilla:** la del registro (`ALFAWEB_PLANTILLA_curada.bak`) ya no existe en el servidor SQL. La demo
  se creó con `C:\AlfaCore\Backups\Plantillas\ALFAEXPRESS.BAK` (12/11). Esa plantilla trae scripts
  "salteados": Crear demo los aplica (`AplicarActualizacionesSalteadasAsync`).
- **Sin ARCA:** las demos no tienen certificado (nunca se copia uno real). El punto de venta arranca en
  factura proforma (`TPV_COMPROBANTE_DEFAULT = FP`). Para mostrar factura electrónica de verdad hace falta
  un certificado de **homologación** generado con clave fiscal en WSASS.
- **Pantallas de administración:** varias no revisan permisos por su cuenta (se abren escribiendo la
  dirección). Para la demo, `VentaDemoBanner` devuelve al inicio si el usuario demo entra a usuarios,
  seguridad, actualizaciones, configuración, administrar o auditoría (`VentaDemo:RutasBloqueadas`).
- La barra DEMO va abajo al centro (a la izquierda tapaba Cobrar del mostrador; a la derecha, el panel de
  la mesa del salón) y a los 12 segundos se achica sola a una pastilla "DEMO"; tocándola vuelve a abrirse.
  "Quiero contratarlo" lleva al registro con el plan del punto de venta si la familia lo incluye.

**Repaso completo como visitante (02/12/2026).** Se recorrieron las cuatro demos de punta a punta:

- *Café*: venta de mostrador en proforma; salón con mesa abierta → comanda a Barra y Cocina → "Todo listo"
  → cobro → mesa libre; carta QR del comensal (ver, pedir, llamar al mozo, pedir la cuenta) y el mozo
  acepta el pedido QR. Las cajas de los dos puntos de venta quedan abiertas en el estado guardado.
- *Almacén*: venta con artículo por kilo (0,350) desde la ventana del artículo.
- *Distribuidora*: pedido por Carga directa grabado como proforma, con PDF.
- *Servicio técnico*: tablero de tickets, asignación a técnico (3 técnicos cargados) y parte de horas.

Ajustes que salieron del repaso:

- **Actualizaciones después de restaurar:** "Volver a cero" y el reset nocturno aplican las
  actualizaciones pendientes y salteadas después del `RESTORE`; si no, un estado guardado viejo quedaba
  sin las tablas nuevas ("No se pudieron cargar los puntos de venta"). Crear demo también las aplica.
- **Distribuidoras con el sistema completo:** su familia usa el módulo `FULL` (raíz de menú `D`); con
  los módulos sueltos el menú quedaba solo en Catálogos.
- **Carga directa en proforma:** `TPV_COMPROBANTE_DEFAULT` también fija el comprobante inicial de
  Ventas → Carga directa (`CargaComprobantesContexto.TcDefault`), y la demo lleva `USAPROFORMA` y
  `USAFACTURAPROFORMA` en `SI`.
- **`NOFACTURAVENCIDOS = NO` en las demos:** la plantilla trae `SI` y la carga directa frena con "La
  grabación de este circuito requiere incorporar sus controles de reparto, deuda vencida o seguridad
  contable". *Ojo: afecta también a los clientes nuevos que salen de esa plantilla.*
- **Tope de IA por demo:** cada cliente central demo queda con `VentaDemo:TopeIaCreditos` (3000 por
  defecto, aviso al 80 %) para que un visitante no consuma el cupo.

- **Franja "Hoy":** al crear y al restaurar una demo, el usuario demo recibe "Ver resumen del día" (sin
  hacerlo administrador). Las de servicio técnico no: no tienen ventas ni caja.
- **Datos de ejemplo:** `tests/AlfaCore.Tests/SiembraDemosTests.cs` carga una demo a pedido
  (`ALFACORE_SIEMBRA_DEMOS` + `ALFACORE_TEST_SQL`); después hay que guardar su estado.
- **Fechas al día:** después de restaurar, `CorrerFechasAsync` corre las columnas de fecha de las tablas
  de `VentaDemo:CorrerFechasTablas` (por defecto tickets, partes de horas, ventas, compras, caja y asientos)
  tantos días como pasaron desde `BackupDoradoUtc`. Así los tickets no se ven cada día más vencidos y las
  ventas llegan hasta hoy. Como los vencimientos se corren junto con las ventas, la antigüedad de la deuda
  de ejemplo se mantiene igual.
- **Distribuidora con ventas y deudas:** 8 proformas del 03/11 al 02/12; Almacén La Esquina, Bar Los
  Amigos, Supermercado Norte y Parrilla Don Julio son de cuenta corriente (condición `10`) y quedan con 6
  facturas impagas; Kiosco El Paso y Club Atlético Unión pagan de contado.
- **Una demo por rubro (02/12/2026):** cada rubro de `/sistema` puede tener su demo propia
  (`VentaRubro.Demo`, clave de hasta 5 letras → cliente central `DEMO{clave}`, usuario `demo.{clave}`,
  base `AW_DEMO{clave}`) con su negocio y sus productos: librería con útiles, ferretería con herramientas,
  pizzería con pizzas, etc. Módulos y pantalla inicial salen de la familia. `/demo/{rubro}` prueba primero la
  demo del rubro y, si todavía no está creada o está pausada, la de su familia
  (`VentaRubrosCatalogo.DemosParaRubro`). En ese caso la pantalla de ingreso aclara "Es un negocio de
  ejemplo: el sistema funciona igual para {rubro}". Las demos de familia siguen siendo las de cafetería,
  almacén, distribuidora de bebidas y servicio técnico de PC. Administrar → Demos lista una fila por demo.
- **Altas nuevas del registro:** `CentralProvisioningService` aplica `RegistroPublico:AjustesIniciales`
  (por defecto `NOFACTURAVENCIDOS = NO`) a toda base nueva, demo o cliente.

Quedan para más adelante: factura electrónica real en la demo (certificado de homologación de ARCA, que se
genera con clave fiscal) y los videos.

**Demos propias por rubro (actualizado 15/12/2026).** Se arman desde la pantalla como un usuario
(artículos con imagen y colores por rubro; salón con mesas y carta QR en bar, restaurante y pizzería; clientes,
ventas en proforma y deudas en distribuidoras; clientes, técnicos y tickets en servicios). Ninguna demo lleva
código propio: las imágenes se suben como las de cualquier cliente (ver "Imágenes de productos" más abajo),
nunca en `wwwroot` ni con excepciones en el punto de venta. BAZAR (15/12) se emparejó con las demás: rubros y
descripciones en mayúscula, color por rubro e imágenes del mismo estilo.

| Rubro | Clave | Base | Negocio |
|---|---|---|---|
| Bares | BAR | #4296 `AW_DEMOBAR` | Bar El Farol (salón + barra) |
| Restaurantes | RESTO | #4304 `AW_DEMORESTO` | Restaurante La Huerta (salón + patio) |
| Pizzerías | PIZZA | #4309 `AW_DEMOPIZZA` | Pizzería Don Nicola (salón) |
| Heladerías | HELAD | #4312 `AW_DEMOHELAD` | Heladería Polo Sur |
| Panaderías | PANAD | #4297 `AW_DEMOPANAD` | Panadería La Espiga (pan por kilo) |
| Tiendas de ropa | ROPA | #4302 `AW_DEMOROPA` | Tienda Urbana |
| Ferreterías | FERRE | #4307 `AW_DEMOFERRE` | Ferretería San José |
| Kioscos | KIOSC | #4311 `AW_DEMOKIOSC` | Maxikiosco La Parada |
| Librerías | LIBRE | #4295 `AW_DEMOLIBRE` | Librería Papelito |
| Casas de electricidad | ELECT | #4298 `AW_DEMOELECT` | Electricidad Volta |
| Pet shops | PETSH | #4303 `AW_DEMOPETSH` | Pet Shop Huellitas |
| Dietéticas | DIETE | #4308 `AW_DEMODIETE` | Dietética Vida Natural (a granel por kilo) |
| Bazares | BAZAR | #4322 `AW_DEMOBAZAR` | Bazar El Andén (27 artículos `BAZ…`, 12 unidades por artículo; rubros MATES Y TERMOS, COCINA, MESA Y VAJILLA, ORGANIZACION) |
| Mayoristas de alimentos | MAYOR | #4299 `AW_DEMOMAYOR` | Mayorista Central |
| Distribuidoras de limpieza | LIMPI | #4301 `AW_DEMOLIMPI` | Distribuidora Brillo |
| Corralones | CORRA | #4306 `AW_DEMOCORRA` | Corralón Los Pinos |
| Soporte informático | SOPOR | #4300 `AW_DEMOSOPOR` | Soporte IT Ejemplo |
| Talleres | TALLE | #4305 `AW_DEMOTALLE` | Taller Mecánico Ruta 3 |
| Servicios con abono | ABONO | #4310 `AW_DEMOABONO` | Alarmas Vigía |

Para volver a armar una: Administrar → Demos → Actualizar reaplica módulos y ajustes de demo (comprobante FP,
sin emails); después de cargar datos a mano, "Guardar estado actual".

**Las cuatro demos (30/11/2026):**

| Familia | Base | Negocio | Datos |
|---|---|---|---|
| BARES | #4291 `AW_DEMOBARES` | Café La Esquina | 23 artículos, mostrador, salón (Salón 8 mesas + Vereda 4) |
| COMERCIO | #4292 `AW_DEMOCOMER` | Almacén Don Pedro | 24 artículos en 6 rubros (fiambres por kilo), mostrador |
| DISTRIBUIDORAS | #4293 `AW_DEMODISTR` | Distribuidora del Sur | 20 artículos por bulto, 6 clientes |
| SERVICIOS | #4294 `AW_DEMOSERVI` | Servicio Técnico Ejemplo | 12 servicios/abonos/repuestos, 6 clientes, 7 tickets |

Datos inventados: emails en el dominio reservado `.example` y CUIT de prueba `20-000000NN-D`
(documento muy bajo, dígito verificador válido) para no apuntar a personas o empresas reales.

**Imágenes de productos:** ícono 3D de **Fluent Emoji** (Microsoft, licencia MIT,
github.com/microsoft/fluentui-emoji — "Copyright (c) Microsoft Corporation", se conserva este aviso)
sobre un fondo degradado del color del rubro, 600×600 JPG. Se suben desde Artículos → Seleccionar imagen
y quedan en el FTP de imágenes (`{cliente}/{base}/imagenes`), no en la base: la vuelta a cero nocturna
no las borra.

**Protecciones de una base demo:** `TA_CONFIGURACION.VENTA_DEMO = SI` hace que `CorreoSalienteService`
y el envío de comprobantes del punto de venta contesten "En la demo no se mandan emails de verdad".
Además se le carga una cuenta de correo inexistente (`EMAIL_*` → `smtp.demo.invalid`) para que ningún
otro envío caiga en la cuenta de respaldo de ALFA NET.

### Landing de Punto de Venta con estructura de venta completa (2026-11-30)

`/landing/punto-de-venta` sigue el orden de venta de nogosoft.ar, con estilo propio: barra fija,
portada con un resultado prometido y precio a la vista, franja de confianza, rubros con entrada a
`/demo/{rubro}`, 12 funciones, destacados (Mercado Pago Point, salón y cocina), 3 pasos, planes con
botón y garantías, respaldo AlfaNet, preguntas frecuentes, cierre, pie con columnas y WhatsApp flotante.

- Las secciones nuevas son **opcionales** en `LandingContenido` (`Titular`, `CapturaPortada`, `Confianza`,
  `FamiliasRubros`, `Destacados`, `Pasos`, `Garantias`, `Preguntas`, `MensajeWhatsApp`): cualquier
  módulo las puede usar; uno sin ellas se ve como antes (con precios formateados y botón por plan).
- "Sin permanencia" solo aparece si la landing lo declara en `Garantias`.
- WhatsApp: misma clave `VentaOnline:WhatsAppUrl` que `/sistema`, con el mensaje de la landing ya escrito.
  **Sin esa clave configurada en el servidor no se muestra ningún botón de WhatsApp.**
- Solo se prometen funciones verificadas en código (30/11). **No** se prometen: venta sin internet,
  importador de artículos desde Excel, plan gratis, link de pago de Mercado Pago, botón de baja/arrepentimiento.

- **Captura de portada** (`/img/landing/punto-de-venta/mostrador.webp`): sale de la demo **BARES**
  (#4291, mostrador "CAFE LA ESQUINA", con las imágenes de producto). Para rehacerla: entrar a
  `/demo/cafeterias`, cargar una venta sin cobrar y capturar a 1440×900 (escala 2), cerrando la barra DEMO.
- **Plan elegido**: el botón de cada plan va a `/registrarme?modulo=…&plan={IdPlan}`. El registro lo
  muestra y lo agrega al link del email (`/verify/{codigo}?plan=N`); al confirmar se contrata ese plan
  (solo si es un plan visible del módulo). No se guarda en `RegistroPublicoPendiente`.
- **Botón de baja y de arrepentimiento**: `/baja` y `/arrepentimiento` (`BotonBaja.razor`,
  `SolicitudBajaService`). Sin login. Guarda el pedido en `ALFA_CENTRAL.dbo.SOLICITUD_BAJA_WEB`
  (se crea sola la primera vez; script `2026-11-30-001__alfa_central_solicitudes_baja.sql`), le da al
  cliente un código de trámite en pantalla y por email, y avisa a `VentaOnline:EmailAvisosBaja`
  (envios@alfagestion.com.ar). **No da de baja nada solo**: ALFA NET corta el abono o devuelve el pago a
  mano y marca `Estado` (PENDIENTE → PROCESADA / RECHAZADA). Máximo 5 pedidos por IP por hora.
  Enlazados en el pie de las landings, `/modulos` y `/sistema`.

Pendiente de esta landing: videos; pantalla para ver y procesar los pedidos de baja (hoy se miran en la
tabla o en el email de aviso).

### Fase 2 — Reset nocturno y protecciones

- `VentaDemoResetHostedService`: a las 04:00 restaura cada base demo desde un `.bak` "dorado"
  (`RESTORE ... WITH REPLACE`), cortando conexiones antes. Ruta del `.bak` en `VentaDemos.BackupDorado`.
- Protecciones: no enviar WhatsApp/email desde bases demo, ARCA solo homologación, límite de
  ingresos por IP (`RateLimiter` de ASP.NET Core), sesión demo con vencimiento.
- Selector "Cambiar rubro" en la barra DEMO.

### Fase 3 — Contratación online y cobro

- Reusar `/registrarme`, agregando la familia/rubro elegido (como `ModuloSlug`) para dejar la base
  preconfigurada para ese rubro.
- Cobro con suscripciones de Mercado Pago (preapproval) + webhook que registra pagos en `Cargos`.
- Botón de baja y botón de arrepentimiento en la cuenta del cliente y en el pie de la web.
- Importador de artículos desde Excel en el primer ingreso.

### Fase 4 — Vendedores

- Tabla `VentaVendedores` (código, nombre, WhatsApp, % comisión, activo).
- Link `?v=CODIGO` → cookie 60 días → se guarda el código en el cliente al registrarse.
- Panel del vendedor: sus clientes, estado y comisiones (calculadas desde `Cargos` pagados).

## Pendientes de definir (Alberto)

- Precios de los planes por rubro, y si se venden por familia o por módulos sueltos.
- Comisión de vendedores (% mensual y/o pago por alta).
- Horario de soporte a publicar.
- Dominio público de la página (hoy `/sistema` dentro de AlfaCore).
- Capturas reales para el hero de cada familia.
