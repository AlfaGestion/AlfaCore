# Guía de prueba: Punto de Venta La Nueva (LANUEVA_PRUEBAS)

Ruta web: `LANUEVA/4290`. Datos tomados de la base el 03/12/2026. Anotá en cada caso **OK** o **Falla**
(con captura). Si algo falla, seguí con el caso siguiente.

## 0. Preparación (una sola vez)

1. **Claves de autorización:** en Configuración general de ventas (`/ventas/configuracion`) cargá las tres:
   cancelación, cantidad negativa y nota de crédito. Hoy están vacías.
2. **Permiso de nota de crédito:** dá a tu usuario `D6054-COMPROBANTE-NC` y `-NCFP`. Hoy nadie lo tiene.
3. **Cajas:** hay turnos abiertos desde el 26/11. En cada punto de venta, **Cerrar caja** y abrir uno nuevo.

| Punto de venta | Uso en la guía | Sucursal |
|---|---|---|
| PANADERIA (mostrador y producción) | casos 1 a 3 | 1007 |
| CONFITERIA (salón) | caso 4 | 1008 |

## 1. Pantalla del mostrador (PANADERIA)

| # | Qué hacer | Resultado esperado | OK / Falla |
|---|---|---|---|
| 1.1 | Entrar al punto de venta | El panel de ingreso rápido aparece plegado; al reabrir recuerda cómo lo dejaste | |
| 1.2 | Desplegar el panel | Cantidades rápidas 0,25 · 0,5 · 1 · 6 · 12 | |
| 1.3 | Mirar los rubros | Primero TOP, al final "Todos" | |
| 1.4 | En la configuración del punto, cambiar el orden de dos rubros | El mostrador respeta el orden nuevo | |
| 1.5 | Editar el catálogo Top y usar Detectar Top | Artículos agrupados por familia y rubro; se pueden reordenar | |
| 1.6 | Agregar varios artículos y una nota a uno | El carrito se desplaza al último; la nota se ve en el ticket | |

## 2. Venta y stock (PANADERIA, comprobante FP)

| # | Vender | Stock esperado | OK / Falla |
|---|---|---|---|
| 2.1 | 1 × **Factura x 12** (art. 100) | Una fila FP: art. 100 = -1. Sin PE | |
| 2.2 | 2 × **Triples Jamón y Queso** (art. 224) | FP: art. 224 = -2. PE: jamón -44,58 gr, mayonesa -27,7 gr, queso -60,62 gr, pan inglés -1 ft | |
| 2.3 | 1 × **Promo Café con Leche + 2 Medialunas** (art. 1281414) | FP: la promo = -1. PE: Factura x u -2, Café con leche -1 | |
| 2.4 | 1 × un artículo sin stock disponible | La venta se graba sin bloquear ni avisar | |
| 2.5 | Vaciar carrito (Ctrl+B) | Pide la clave de cancelación | |
| 2.6 | Cargar una cantidad negativa | Pide la clave de cantidad negativa | |

Para ver el stock, en SQL Server (solo lectura), reemplazando el número del comprobante:

```sql
DECLARE @id varchar(20) = '100700000017X';
SELECT TC, IDCOMPROBANTE, IDArticulo, Descripcion = (SELECT TOP 1 DESCRIPCION FROM dbo.V_MA_ARTICULOS a WHERE a.IDARTICULO = s.IDArticulo),
       Cantidad, IdUnidad
FROM dbo.V_MV_STOCK s
WHERE (TC = 'FP' AND IDCOMPROBANTE = @id) OR (TC = 'PE' AND TC_Origen = 'FP' AND IdComprobante_Origen = @id)
ORDER BY TC, Secuencia;
```

## 3. Notas de pedido (PANADERIA)

Caso del documento del cliente, con **Chipá Queso x kg** (art. 68, $36.000 en la lista del maestro;
si la lista del punto tiene otro precio, ajustá los importes).

| # | Qué hacer | Resultado esperado | OK / Falla |
|---|---|---|---|
| 3.1 | NP sin teléfono, o con "." | No deja grabar y marca el campo | |
| 3.2 | NP de 1 kg, entrega mañana (elegir franja), anticipo $1.000 | Total $36.000, saldo $35.000, **una sola** seña de $1.000; ticket de 80 mm del anticipo | |
| 3.3 | Intentar un anticipo mayor al total | No lo permite | |
| 3.4 | Consultar pedidos (F9) | Aparece ordenada por entrega y resaltada | |
| 3.5 | Editar la NP y pasar a 3 kg | Mismo número; **no pierde ítems**, fecha, hora ni observaciones; total $108.000, saldo $107.000; "MODIFICACIÓN N.º 1" | |
| 3.6 | Enviar por WhatsApp desde el recibo | Llega (requiere plantilla aprobada) | |
| 3.7 | Facturar la NP | Aplica la seña una vez; cobra $107.000; el stock se descarga al facturar, no al crear la NP | |
| 3.8 | En Consultar pedidos, **Cerrar vencidas** | Muestra vista previa; solo las de más de 45 días y sin seña. Cancelar si no querés cerrarlas | |

## 4. Salón (CONFITERIA)

| # | Qué hacer | Resultado esperado | OK / Falla |
|---|---|---|---|
| 4.1 | Abrir una mesa, cargar 2 artículos y enviar | Sale la comanda | |
| 4.2 | Agregar otro artículo a la misma mesa | Se ve "Ya en la mesa" en gris; la comanda trae solo lo nuevo | |
| 4.3 | Cobrar la mesa | Un comprobante con todo y su stock descontado | |

## 5. Nota de crédito

| # | Qué hacer | Resultado esperado | OK / Falla |
|---|---|---|---|
| 5.1 | Mirar los botones de comprobante | NC y NCFP no están a la vista, solo en el menú (NC también con Ctrl+N) | |
| 5.2 | Elegir NCFP | Pide la clave y el comprobante origen | |
| 5.3 | Cancelar la ventana de origen | No permite continuar como NC | |
| 5.4 | NCFP sobre la venta del caso 2.2 | Se graba con el origen; el stock vuelve (art. 224 = +2) y el PE devuelve los insumos | |

La aplicación contable de la nota de crédito **todavía no está hecha**: no la tomes como falla.

## 6. Artículos

| # | Qué hacer | Resultado esperado | OK / Falla |
|---|---|---|---|
| 6.1 | En la ficha de un artículo, abrir el combo de rubro | Lista completa (más de 30) | |
| 6.2 | En un artículo de prueba, solapa Fórmula, cambiar el costo de un insumo | Avisa los productos afectados y recalcula sus costos | |
| 6.3 | Cambiar un precio y revisar Borrador de precios | Si el borrador está activo, queda pendiente hasta aplicarlo | |

## 7. Fiscal (con ARCA en homologación)

| # | Qué hacer | Resultado esperado | OK / Falla |
|---|---|---|---|
| 7.1 | Emitir una factura electrónica y cobrarla | CAE, asiento y cobranza grabados | |
| 7.2 | Abrirla en Alfa Gestión (VB6) | Mismos renglones, cantidades, IVA y total | |

Antes del 7.1 confirmá que la base de pruebas apunte a **homologación**.

## Delivery

LANUEVA_PRUEBAS no tiene un punto de venta de delivery. Los pedidos DEMO están en la base de pruebas
`AW_112012807`, punto **Take Away Hambur**: probar cerrar el pedido #1027 (listo para retirar).
