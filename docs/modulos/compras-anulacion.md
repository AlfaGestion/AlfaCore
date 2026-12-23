# Compras → Anulación de comprobantes

Pantalla `/compras/anulacion` (menú `D50-ANULACION`). Es el port de la rama de Compras de **Anulación** del Alfa
Gestión (`NMC_CONT\FrmAnulCpteVta.frm` con `GestionCompras = True`, proyecto `V_MV_ANULACIONES.vbp`), pedido por
Alberto el 22/12/2026 junto con la de Ventas (`docs/modulos/ventas-anulacion.md`): anular desde una pantalla aparte,
con permiso, y no desde el visor.

## Qué se puede anular

Primera etapa: **FCC**, **NCC**, **NDC**, **RMC**, **RC** y **PG**. La lista de tipos sale de la tabla de
comprobantes (`V_TA_CPTE`, sistema Compras), filtrada a esos tipos y a los permisos del usuario. Si un tipo no está
en `V_TA_CPTE` de la base (por ejemplo RC), no aparece.

Como en el legacy, **el comprobante se identifica por tipo, número y proveedor**: dos proveedores pueden mandar el
mismo número.

## Permisos

| Clave web | Qué habilita | Se da al actualizar a quien tenía en el legacy |
|---|---|---|
| `D50-ANULACION` | Abrir la pantalla | D5009 o alguna de D500301, 302, 304, 306, 307 |
| `D50-ANULACION-FCC` … `-PG` | Anular ese tipo | D5009 (todos) o la opción del tipo (D500301 FCC, 302 NCC, 304 NDC, 306 RMC, 307 PG). RC solo con D5009 |

Los usuarios sin permisos web cargados ven todo. Se administran en Autorización de tareas, debajo de Anulación de
comprobantes (Compras).

## Cómo se usa

1. Elegir el tipo (o todos), el período y buscar por proveedor, cuenta o número.
2. **Ver** abre el detalle (el de Ver comprobantes de Compras; los pagos, el visor de comprobantes).
3. **Anular…** está dentro del detalle, al lado de los demás botones (en la lista solo está «Ver»). Abre la revisión: lo que lo impide, los comprobantes aplicados o el comprobante asociado al pago (hay
   que tildar «Anular igual», como el «¿Está seguro?» del legacy) y qué va a pasar.
4. **Anular comprobante** hace todo en una sola transacción. Si alguien cambió el comprobante desde la revisión,
   pide volver a abrirla.

## Validaciones (las del legacy)

- El comprobante existe y es de la unidad de negocio del usuario (salvo AdminCentral).
- No está anulado. Un pago está anulado si tiene `ANULADA = 1` o su asiento quedó en cero.
- NCC: no generó una nota de crédito pendiente (`MV_ASIENTOS` con TC `NCPE` y este comprobante como origen).
- El asiento no está contabilizado (incluido en un asiento resumen). En pagos el legacy no lo controla.
- Ninguna cuenta del asiento que se borra está en una conciliación bancaria finalizada (`VT_CUENTAS_CONC`).
- Comprobantes aplicados (`MV_APLICACION` con este como origen y el mismo proveedor, salvo repartos VJ): se avisa y se pide confirmar.
- Pago con comprobante asociado (`TCORIGEN`/`IDCOMPROBANTEORIGEN`): se avisa que se anula también y se pide confirmar.

## Qué cambia en la base

**Comprobantes (FCC, NCC, NDC, RMC, RC): se borran, como en el legacy.**

- Stock: borra los movimientos de `V_MV_STOCK` del comprobante; el PE generado queda anulado; la orden de compra de
  origen recalcula su recepción y `ControladoPor`; si era una FCC, saca el `NroFCC` del informe de recepción.
- Borra el asiento (por período, mes y número del asiento del proveedor): sale del Libro de IVA Compras.
- Borra las aplicaciones en las dos direcciones (con el proveedor).
- Borra `C_MV_CPTEINSUMOS`, `C_MV_CPTETAREAS`, `C_MV_CPTE_OBSERV`, `C_MV_CPTE` y `C_MV_CPTE_PERCEPCIONES`.
- FCC: la orden de compra o el remito de origen vuelve a quedar pendiente (`Finalizado = 0`) y, si existe, se libera
  `MV_VIAJES.Factura_PROVEEDOR`.

**Pagos (PG): no se borran.** Se marca el comprobante asociado y el pago como anulados (`ANULADA = 1`), se borra el
asiento (los cheques de terceros vuelven a cartera), las aplicaciones (también las de `TC_PRINT`) y las percepciones.

Además: historial del comprobante (`V_MV_CpteAcciones`, baja), auditoría de AlfaCore y una fila en
`ALFACORE_COMPRA_ANULACION_COPIA` con **una copia en JSON de todas las filas que se borraron** (asiento,
aplicaciones, percepciones, comprobante, renglones, observaciones y stock). Sirve para reconstruir el comprobante si
hiciera falta y para no anular dos veces (doble clic o reconexión).

## Diferencias con el legacy (a propósito)

- Todo va en una sola transacción. El legacy ejecutaba el stock y el comprobante en transacciones aparte.
- Copia de lo borrado en `ALFACORE_COMPRA_ANULACION_COPIA` (el legacy no guardaba nada).
- Al recalcular la recepción de la orden de compra se toma la última recepción que queda, sin contar el comprobante
  anulado (el legacy tomaba una fila cualquiera, incluso la del comprobante que estaba anulando).

- La conciliación se controla en todos los renglones del asiento. El legacy miraba solo los renglones con
  `CABCUENTA` = proveedor, que en la práctica es solo el del proveedor: un pago con el banco en una conciliación
  cerrada se borraba igual.
- Si un trigger del Alfa Gestión rechaza el borrado (cierre de compras, rango operativo, ejercicio cerrado,
  `BLOQUEA_ELIMINACION`), se muestra su mensaje y no se anula nada.

## Antes en el visor

El visor de Compras (Ver comprobantes) tenía un botón **Anular** para las compras cargadas desde AlfaCore, que las
marcaba como anuladas. Se sacó: ahora se anula solo desde esta pantalla, como en el legacy.
`CompraCargaService.AnularCompraAsync` quedó sin uso desde la pantalla.

## Pendiente

- Otros tipos de Compras del legacy: NCPE, NDPR, OPG y OC (la OC se marca anulada, no se borra).
