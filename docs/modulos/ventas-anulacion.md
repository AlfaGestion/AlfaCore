# Ventas → Anulación de comprobantes

Pantalla `/ventas/anulacion` (menú `D60-ANULACION`). Es el port de **Anulación** del Alfa Gestión
(`NMC_CONT\FrmAnulCpteVta.frm`, proyecto `V_MV_ANULACIONES.vbp`), pedido por Alberto el 22/12/2026: anular
comprobantes de ventas desde una pantalla aparte, con permiso, y no desde el visor.

## Qué se puede anular

Primera etapa: **FC** (no electrónicas), **NC**, **ND**, **RM**, **CB** y **CBCT**. La lista de tipos sale de la
tabla de comprobantes (`V_TA_CPTE`, sistema Ventas), filtrada a esos tipos y a los permisos del usuario.

Las facturas **electrónicas no se anulan** (igual que el legacy): se cancelan con una nota de crédito.

## Permisos

| Clave web | Qué habilita | Se da al actualizar a quien tenía en el legacy |
|---|---|---|
| `D60-ANULACION` | Abrir la pantalla | D6007 o alguna de D600401…D600406 |
| `D60-ANULACION-FC` … `-CBCT` | Anular ese tipo | D6007 (todos) o la opción del tipo (D600401 FC, 402 NC, 403 ND, 404 RM, 405 CB, 406 CBCT) |

Los usuarios sin permisos web cargados ven todo, como en el resto de AlfaCore. Se administran en Autorización de
tareas, debajo de Anulación de comprobantes.

## Cómo se usa

1. Elegir el tipo (o todos), el período y buscar por cliente, cuenta o número.
2. **Ver** abre el detalle del comprobante. En la lista solo está «Ver»: el botón **Anular…** está dentro del
   detalle, al lado de «Ver PDF», para anular siempre mirando el comprobante. Abre la revisión: muestra lo que lo impide, los comprobantes aplicados (hay que tildar «Anular
   igual», como el «¿Está seguro?» del legacy) y qué va a pasar.
3. **Anular comprobante** hace todo en una sola transacción. Si alguien cambió el comprobante desde la revisión,
   pide volver a abrirla.

## Validaciones (las del legacy)

- El comprobante existe (en `V_MV_CPTE` o en `MV_ASIENTOS`) y es de la unidad de negocio del usuario (salvo AdminCentral).
- No es electrónico (`V_MV_CPTE_ELECTRONICOS`).
- No está anulado (RM y FP se pueden volver a anular, como en el legacy). Una cobranza está anulada si su asiento quedó en cero.
- No es un anticipo descontado en otro comprobante vigente (`NroAnticipo`).
- Un remito no está en un informe de recepción (IR).
- Ninguna cuenta del asiento está en una conciliación bancaria finalizada (`VT_CUENTAS_CONC`).
- El asiento no está contabilizado (incluido en un asiento resumen).
- Cobranzas: los cheques recibidos siguen en cartera (`V_ChequesEnCartera`).
- Comprobantes aplicados (`MV_APLICACION` con este como origen, salvo repartos VJ y remito sobre remito): se avisa y se pide confirmar.

## Qué cambia en la base

**Comprobantes (FC, NC, ND, RM):**

- Remito o factura de un pedido (NP) o presupuesto (PR): devuelve lo preparado (`CANTIDADAFACTURAR`, `CANTIDADPREPARADA`).
- ND de un débito a proveedor (NCPE): libera la NCPE y borra su contraasiento.
- Asiento:
  - con `ComprobanteCNAnulaciones` configurado y Libro de IVA: contraasiento con ese TC, letra X, mismo número, asiento nuevo, Debe/Haber invertidos y los `LIVA_*` en negativo; se aplica al comprobante.
  - sin ese comprobante: importes y `LIVA_*` en cero (también el CMV).
  - en todos los casos `CABNOMBRE` = «Anulado ** …» y `DETALLE` = «ÿÿAnulado ** Importe (x) ** …».
- Borra las aplicaciones en las dos direcciones.
- RM: libera el origen, stock anulado, remito anulado y finalizado. Facturas: liberan el remito o pedido de origen.
- Anticipos, stock (incluye PE), bonos, mutuales, reservas, comandas, órdenes de trabajo y tropas, si esas tablas existen.

**Cobranzas (CB, CBCT):** asiento con «ANULADO ** Cpte (…) - Importe (…)», importes en cero y sin datos de cheque;
cobranza anulada; se borran sus aplicaciones (también las de `TC_PRINT`).

Además: historial del comprobante (`V_MV_CpteAcciones`, baja), auditoría de AlfaCore y una fila en
`ALFACORE_VENTA_ANULACION` por operación (evita anular dos veces por doble clic).

## Diferencias con el legacy (a propósito)

- Todo va en una sola transacción. El legacy ejecutaba el stock y las tablas auxiliares en transacciones aparte.
- Una cobranza ya anulada no se vuelve a anular (el legacy solo avisaba).
- Las órdenes de trabajo (`V_MV_CPTETAREAS.NROFACTURA`) se liberan solo al anular una factura; el legacy lo hacía con cualquier tipo.
- No toca la base del sistema integrado de transporte (`MV_CPORTE`, `MV_RUTEOCAB`, `MV_VIAJES`) ni la base remota del punto de venta (FP/CBFP).

## Pendiente

- Compras: hecho en `docs/modulos/compras-anulacion.md` (FCC, NCC, NDC, RMC, RC y PG).
- Otros tipos de ventas del legacy: TK, TKFC, NP, GF, FP.
