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
  (coordenadas por domicilio) y `ALFACORE_LOGISTICA_SALIDA` (salida habitual por unidad de negocio).
- Las coordenadas confirmadas del domicilio principal se graban además en `MA_CUENTASADIC` (`X` = latitud, `Y` = longitud), de donde
  las lee la app de pedidos por wsAlfa. Las aproximadas nunca van ahí.
- Direcciones: Georef (`GeorefUbicador`), público y sin clave. Recibe calle, altura y localidad; no el cliente. No se usa el
  geocodificador de Google porque sus coordenadas no se pueden guardar más de 30 días.
- Mapa: Google Maps JavaScript API (`wwwroot/js/logistica-mapa.js`). Clave en `TA_CONFIGURACION` `LOGISTICA_GOOGLE_MAPS_KEY` o, si falta,
  `GoogleMaps:ApiKey` del servidor. Llega al navegador: hay que restringirla por dominio en Google Cloud.
- Los enlaces a Google Maps son los mismos de AlfaGO-Pedidos (`/maps/dir/?api=1`), sin clave: hasta 10 lugares por enlace en la
  pantalla y 4 por QR, que es lo que admite el navegador de un celular.
- Pendiente: orden automático con horarios de recepción y tiempos de descarga, y seguimiento de entregas.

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

`GuiaCargaTests`, `GuiaRecorridoTests` y `GuiaCargaUiTests`. Las de base requieren `LOGISTICA_TEST_SQL` apuntando a la base de pruebas ALFANET;
graban, anulan y restauran lo que tocan. `LOGISTICA_UI_SHOTS` deja capturas y los reportes.
