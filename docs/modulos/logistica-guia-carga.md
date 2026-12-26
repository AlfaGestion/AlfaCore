# Logística: guía de carga, choferes y vehículos

Rutas `/logistica/guias-carga`, `/logistica/choferes` y `/logistica/vehiculos` (también con `/{idweb}/{idbase}`).
Menú: raíz Logística (`D010180`), opciones `D010180-GUIAS`, `D010180-CHOFERES` y `D010180-VEHICULOS`.

Port de `v_mv_Reparto.frm` (D8519), `MA_CHOF.frm` (D850110) y `MA_VEHIC.frm` (D850120). Usa las mismas tablas: lo que se
graba en un sistema se ve en el otro.

## Cómo funciona

- La guía es un `MV_VIAJES` con TC `VJ`; sus comprobantes son renglones de `MV_APLICACION`.
- `V_MV_CPTE.IdReparto`: -1 pendiente de reparto, -2 en una guía. Una nota de pedido que se quita vuelve a 0.
- Pendientes: `IdReparto = -1`, sin anular, de los tipos RM, FC, ND, FP, TK y TKFC (NC y NCFP con `IncluirEnRepartoNC = SI`).
- Al asignar: si el comprobante no tiene stock lo descarga con la fecha del reparto y lo marca `VJ <número>` en
  `ControladoPor`; graba `FechaEntrega`, `IdReparto = -2` y borra sus reservas.
- Al quitar: borra la aplicación y vuelve a -1. El stock no se toca.
- Al anular: `ANULADO = 1` y todo vuelve a -1. Con `DescargaStockxReparto = SI` además borra el stock de esos comprobantes.

| Configuración | Efecto |
|---|---|
| `TransporteCombustibles` | Notas de pedido como pendientes, finalizar guía y aviso de chofer con otra guía abierta |
| `IncluirEnRepartoNC` | Notas de crédito entre los pendientes |
| `IncluirEntregaParcialEnReparto` | Una fila por entrega parcial |
| `DescargaStockxReparto` | Al anular vuelve el stock |
| `RazonSocialPorUNeg` | No propone la unidad del usuario como filtro |
| `UnidadDeMedida_BL` vacía | Los bultos son la cantidad |

## Recorrido

`/logistica/guias-carga/recorrido?guia=<número>`, con el permiso de la guía (`D010180-GUIAS`). No existe en el legacy.

- Una parada es cuenta + domicilio + localidad normalizados (`GuiaRecorridoCalculo.Clave`).
- Tablas propias: `ALFACORE_LOGISTICA_RECORRIDO` y `_RECORRIDO_PARADA` (salida y orden de cada guía), `ALFACORE_LOGISTICA_UBICACION`
  (coordenadas por domicilio) y `ALFACORE_LOGISTICA_SALIDA` (salida habitual, una para toda la empresa: se graba con unidad vacía).
- Las coordenadas confirmadas del domicilio principal se graban además en `MA_CUENTASADIC` (`X` = latitud, `Y` = longitud), de donde
  las lee la app de pedidos por wsAlfa. Las aproximadas nunca van ahí.
- Direcciones (`DireccionesUbicador`): Georef y, si no la encuentra o no responde, Nominatim (OpenStreetMap; una consulta por segundo en todo
  el servidor). Públicos y sin clave. Reciben calle, altura y localidad; no el cliente. `NominatimUbicador` es copia de `geocode-cliente` de
  wsAlfa: AlfaCore no llama a wsAlfa. No se usa el
  geocodificador de Google porque sus coordenadas no se pueden guardar más de 30 días.
- Mapa: Google Maps JavaScript API (`wwwroot/js/logistica-mapa.js`). Clave general para todas las bases en
  `GoogleMaps:ApiKey` del `appsettings.json` del servidor; `TA_CONFIGURACION` `LOGISTICA_GOOGLE_MAPS_KEY` la reemplaza en una base. La
  general no se copia a la base. Llega al navegador: hay que restringirla por dominio en Google Cloud.
- Los enlaces a Google Maps son los mismos de AlfaGO-Pedidos (`/maps/dir/?api=1`), sin clave: hasta 10 lugares por enlace en la
  pantalla y 4 por QR, que es lo que admite el navegador de un celular.
- Horarios de recepción, minutos de descarga e indicaciones, por cuenta y domicilio: `ALFACORE_LOGISTICA_ENTREGA` y `_ENTREGA_HORARIO`
  (día 1 = lunes, horas en minutos desde las 0). Sin renglones de horario recibe a cualquier hora.
- **Armar recorrido** (`GuiaRecorridoOptimizador`) corre en el servidor, sin servicios externos ni costo por parada. Prioridad: menos
  paradas fuera de horario, terminar antes, menos kilómetros. Las fijas conservan su posición y las sin ubicar van al final. Es una
  búsqueda local con reinicios y tope de 3 segundos: con muchas paradas el resultado es bueno, no necesariamente el óptimo.
- Los tiempos salen de la distancia en línea recta × 1,3 a velocidad promedio, sin calles ni tránsito. Si llega antes de que abra, espera.
  `TA_CONFIGURACION`: `LOGISTICA_RECORRIDO_MINUTOS` (10 por parada) y `LOGISTICA_RECORRIDO_KMH` (30).
- Pendiente: capacidad del vehículo en el armado y tiempos con tránsito real.

## Seguimiento del reparto

El chofer marca las entregas en `/{idweb}/reparto/{clave}`, sin usuario. La oficina lo ve en la pantalla del recorrido (relee cada 30 s) y en la lista de guías.

- Autoriza solo la clave (`ALFA_PUBLIC_LINK`, tipo `REPARTO`, `IdReferencia` = `ALFACORE_LOGISTICA_SEGUIMIENTO.Id`). La primera vez que se usa el tipo,
  `CentralPublicLinkService` amplía el CHECK de esa tabla en la central. Deja de abrir si la guía se anula o a los 7 días; finalizada, solo se consulta.
- No expone importes ni saldos (`RepartoDatos`). Límite: 240 pedidos por minuto por conexión y 200 avisos por envío.
- La página es HTML propio (`wwwroot/reparto`, `RepartoChoferEndpoints`), no Blazor, para que ande sin señal: los avisos van a una cola en `localStorage`
  y se mandan en orden; un service worker con alcance `/{idweb}/reparto/` guarda la página.
- El teléfono manda hace cuánto pasó cada cosa, no la hora: la fecha la pone la base. Repetir un envío no cambia nada y un aviso viejo no pisa a uno nuevo.
- Tablas: `ALFACORE_LOGISTICA_SEGUIMIENTO` (inicio, fin y última posición; no se guarda el trayecto) y `_SEGUIMIENTO_ENTREGA` (E entregada, P en parte, N no entregada).
- Al terminar con paradas sin marcar, la página pide un motivo y las manda como `N`, sin ubicación (no se marcaron en el domicilio).
- `TA_CONFIGURACION` `LOGISTICA_RECIBIO_OBLIGATORIO` (`SI`/`NO`, por defecto no): lo exige la página. El servidor no rechaza una entrega sin ese dato:
  puede venir de un teléfono que estaba sin señal cuando se cambió la opción.
- No modifica `V_MV_CPTE`, el stock ni la guía: una entrega no hecha se resuelve desde la guía.
- El navegador corta la ubicación con la página en segundo plano o la pantalla bloqueada, y la exige con HTTPS. Seguimiento continuo requiere una app nativa.
- No hay foto ni firma de quien recibe.

## Diferencias con el legacy

- Cada operación va en una transacción. `ALFACORE_LOGISTICA_OPERACION` evita grabar dos veces la misma guía.
- Las entregas parciales se aplican con el número del comprobante (el legacy grababa `> 0001...`). El comprobante sigue
  pendiente hasta que se entregó todo y todas las entregas están en guías.
- Un comprobante agregado a una guía ya grabada también descarga stock y graba la fecha de entrega.
- Los totales de la cabecera se actualizan al agregar, mover o quitar.
- No se elimina un chofer o vehículo usado en guías.
- Los impresos tienen diseño propio (los `.rpt` no se reutilizan).
- No están: Carga de tarifas ni las acciones de modificar la NP o generar el remito desde la guía.

## Pruebas

`GuiaCargaTests`, `GuiaRecorridoTests`, `GuiaSeguimientoTests` (abre la página del chofer en Chrome, con y sin conexión) y `GuiaCargaUiTests`. Las de base requieren `LOGISTICA_TEST_SQL` apuntando a la base de pruebas ALFANET;
graban, anulan y restauran lo que tocan. `LOGISTICA_UI_SHOTS` deja capturas y los reportes.
