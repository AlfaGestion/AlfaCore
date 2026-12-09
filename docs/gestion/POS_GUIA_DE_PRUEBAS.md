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
| 3.9 | NP con seña: imprimirla al cobrar, desde **Consultar pedidos** y desde Reimprimir | En el mismo pedido salen total, cada anticipo con su medio de pago, saldo y fecha y hora de retiro (o domicilio) | |
| 3.10 | NP con seña: **enviarla por correo** | El mail trae total, anticipo con su medio de pago, saldo y retiro; la vista previa no tarda más de unos segundos | |

## 4. Salón (CONFITERIA)

| # | Qué hacer | Resultado esperado | OK / Falla |
|---|---|---|---|
| 4.1 | Abrir una mesa, cargar 2 artículos y enviar | Sale la comanda | |
| 4.2 | Agregar otro artículo a la misma mesa | Se ve "Ya en la mesa" en gris; la comanda trae solo lo nuevo | |
| 4.3 | Cobrar la mesa | Un comprobante con todo y su stock descontado | |
| 4.4 | En la ventana de cobranza, cambiar entre **EFC** y **FP** | Cambia sin cerrar la ventana y conserva los pagos cargados. Si la proforma admite solo efectivo y hay otro medio cargado, avisa y no cambia | |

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

## 8. Botonera táctil: edición en pantalla (PANADERIA)

Antes: confirmar que corrieron los scripts `2026-12-04-094`, `095` y `097`, y tildar **Editar botonera táctil**
(Autorización de tareas) al usuario que configura. Se edita desde una pantalla ancha: en la vista móvil no aparece.

Mientras se edita: se arrastra para mover; clic derecho o mantener apretado abre las opciones del botón.
En pantalla táctil, un artículo se mueve tocando origen y destino; un rubro, con mantener apretado → **Mover** →
tocar el destino.

| # | Qué hacer | Resultado esperado | OK / Falla |
|---|---|---|---|
| 8.1 | Entrar con un usuario sin el permiso | No aparece **Editar botones** | |
| 8.2 | **Editar botones** y tocar varios artículos | No se agrega nada a la venta | |
| 8.3 | Arrastrar un rubro sobre otro; arrastrar otro a un lugar libre "+" | El primero intercambia; el segundo se traslada y deja el hueco | |
| 8.4 | En TOP, intercambiar dos artículos y **Guardar** | Quedan en el lugar nuevo; los rubros originales no cambian | |
| 8.5 | Clic derecho en un artículo, buscar otro por código y elegirlo | Ocupa la misma posición con su descripción | |
| 8.6 | Quitar un botón, usar **Deshacer**; mover varios y **Cancelar** | Deshacer repone; Cancelar deja todo como estaba | |
| 8.7 | Recargar con F5 y abrir el mismo puesto desde otra PC | Se ve la distribución guardada | |
| 8.8 | **Copiar…** hacia CONFITERIA | Pide confirmación si ya tenía botonera; queda igual al origen | |
| 8.9 | Modificar la copia en CONFITERIA | PANADERIA no cambia | |

## 9. Presentación por puesto (Editar botones → Opciones…)

| # | Qué hacer | Resultado esperado | OK / Falla |
|---|---|---|---|
| 9.1 | Botones de artículos: **Color completo**, sin fotos | Cada artículo toma el color de su rubro; descripción y precio legibles | |
| 9.2 | Cambiar a **Franja de color**, con fotos | Banda lateral del color; fondo normal | |
| 9.3 | Clic derecho en un artículo → elegir **Color** → Guardar | Solo ese artículo cambia, también dentro del TOP | |
| 9.4 | Activar **Lista Top propia** (capacidad 40) | Arranca con los mismos artículos del Top general | |
| 9.5 | En TOP, **Sugerir por frecuencia** | Completa hasta 40 sin mover los que ya estaban | |
| 9.6 | Guardar y mirar CONFITERIA | Su Top no cambió | |
| 9.7 | Activar **Buscar en todo el catálogo**; con TOP abierto, buscar un artículo que no esté en el Top | Aparece | |
| 9.8 | Fijar **Pantalla inicial** y **Columnas**; salir y volver a entrar | Abre donde se indicó y con esa cantidad de columnas | |
| 9.9 | Cambiar entre tema claro y oscuro | Todo se lee en los dos | |

## 10. Grupos y rubros

En **Opciones…** elegir Navegación: **Grupos y rubros**. Se abre **Grupos**: **Armar desde familias**, revisar y
guardar. Con la base del 04/12, PANADERIA (38 rubros) debería proponer cerca de: Panadería 11, Confitería 15,
Sandwichería 3, Mostrador 3, Cafetería 2 y 4 en "Otros".

| # | Qué hacer | Resultado esperado | OK / Falla |
|---|---|---|---|
| 10.1 | Tocar un grupo | Muestra sus rubros debajo y abre **Todos** | |
| 10.2 | Mirar **Todos** del grupo | Artículos seguidos rubro por rubro, sin títulos ni huecos | |
| 10.3 | Tocar un rubro del grupo | Solo sus artículos; la fila de grupos sigue visible | |
| 10.4 | Tocar **TOP** | Desaparece la fila de rubros y los artículos ganan ese espacio | |
| 10.5 | Tocar **Todo** (fila de grupos) | Catálogo completo del puesto | |
| 10.6 | Ordenar los artículos de un rubro, guardar y volver a **Todos** del grupo | Respeta ese orden | |
| 10.7 | Mover un grupo y un rubro dentro del grupo, guardar y recargar | Se mantienen las posiciones | |
| 10.8 | **Grupos…**: cambiar nombre y color, pasar un rubro a otro grupo | La pantalla lo refleja; la ficha del artículo no cambia | |
| 10.9 | **Copiar…** a otro puesto | Copia también los grupos | |
| 10.10 | Medir en el monitor real cuánto ocupan las dos filas | El cliente queda conforme con el lugar para artículos | |

Para volver atrás: **Opciones…** → Navegación **Solo rubros** y botones **Como siempre**.

## 11. Configuración y comprobantes

| # | Qué hacer | Resultado esperado | OK / Falla |
|---|---|---|---|
| 11.1 | Editar PANADERIA en Puntos de venta, recorrer las pestañas y guardar | Conserva datos, rubros y orden | |
| 11.2 | **Rubros y destacados → Editar destacados** | Ventana a pantalla completa y listas legibles | |
| 11.3 | Diseñador de comprobantes → **Factura proforma (letra X)** | Carga sin error y permite editar la plantilla | |
| 11.4 | Reimprimir una proforma en la térmica | Sale en 80 mm. Si propone A4, revisar el tamaño de papel de la impresora y sacar captura del diálogo | |

## Delivery

LANUEVA_PRUEBAS no tiene un punto de venta de delivery. Los pedidos DEMO están en la base de pruebas
`AW_112012807`, punto **Take Away Hambur**: probar cerrar el pedido #1027 (listo para retirar).
