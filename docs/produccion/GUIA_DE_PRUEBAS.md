# Guía de prueba: Producción (LANUEVA_PRUEBAS)

Ruta web: `LANUEVA/4290`. Fórmulas relevadas el 03/12/2026. Marcá cada casilla si sale bien; si falla, anotá qué pasó
(con captura y código de incidente) y seguí con el caso siguiente.

Se prueba el circuito **pedido → plan → orden → confirmación → stock**. Hacé los bloques en orden y todos el
mismo día, porque las fechas de la prueba son «hoy».

## Artículos

| Código | Artículo | Fórmula (por unidad) |
|---|---|---|
| 224 | Triples Jamón y Queso | 0,5 ft pan inglés · 13,85 gr mayonesa · 30,31 gr queso · 22,29 gr jamón |
| 68 | Chipá Queso x kg | 0,652 kg premezcla · 0,034 kg queso · 2,7 huevos |
| 1 | Pan Francés x kg | 4,28 gr levadura · 0,86 kg harina · 11,21 gr sal |
| 32 | Pan de Viena x u | 0,16 kg masa de Viena (la masa tiene fórmula propia) |

## 0. Preparación

- [ ] **Versión:** el servidor de prueba tiene la última versión y la aplicación arrancó sin errores de actualización
  (scripts `2026-12-11-004` a `007` y `2026-12-12-001` a `003`).
- [ ] **Permisos del usuario:** Pedidos (`D60-PEDIDOS`), Plan (`D80-PRODPLAN`), Órdenes (`D80-PRODOP`),
  **Movimientos de stock** (`D80-MOVSTOCK`, sin él no se puede confirmar) y Artículos.
- [ ] **Marcar los 4 artículos:** Artículos → ficha → Fórmula → tildar **«Artículo de producción»** → guardar.
  Anotá cuáles ya estaban tildados, para dejar todo como estaba (bloque 8).
  *Mientras estén marcados, al venderlos no se descuentan sus insumos.*
- [ ] **Stock inicial:** anotá el stock actual de los 4 (Stock → reportes, o la columna Stock del plan).
  Se espera que sea negativo; el plan lo toma como 0. Si alguno es positivo, restalo de lo esperado.

| Artículo | Stock antes | Stock después (bloque 4) |
|---|---|---|
| 224 | | |
| 68 | | |
| 1 | | |
| 32 | | |

## 0 bis. Sectores

En **Stock → Plan de producción**, abrí «Sectores de producción».

- [ ] Cargar la lista (por ejemplo `Panadería; Sándwiches`), asignar un sector a los rubros de 224, 68, 1 y 32 y guardar.
- [ ] El plan muestra el sector de cada artículo como «(rubro)» y el filtro de arriba funciona.
- [ ] Cambiar el sector de un artículo en su solapa **Fórmula**: el plan lo respeta.
- [ ] En Preparación de pedidos, elegir un sector: quedan solo sus pedidos y renglones. En el Obrador aparecen los botones de sector.

## 1. Pedidos

Cargá tres **notas de pedido (NP)** en el punto de venta, **todas con entrega hoy**:

| Pedido | Entrega | Artículos |
|---|---|---|
| A | hoy 23:00 | 10 × 224 |
| B | hoy 23:30 | 2,5 kg × 68 · 3 kg × 1 · 10 × 32 |
| C | hoy, una hora que ya pasó | 4 × 224 |

En **Ventas → Preparación de pedidos** (`/ventas/pedidos`):

- [ ] Los tres aparecen en **Nuevo**; C con la marca roja **Atrasado**.
- [ ] Arrastrar B a **Planificado** y devolverlo. Marcar A y B y moverlos juntos con los botones de arriba.
- [ ] La tarjeta muestra cliente, entrega, artículos y total (y seña y saldo si cargaste seña).
- [ ] Pasar A a **Planificado** con una nota: cambia de columna y queda en el historial con usuario y hora.
- [ ] El pedido sigue igual en el punto de venta (el estado no modifica el comprobante).

## 2. Plan de producción

**Stock → Plan de producción** (`/stock/plan-produccion`). Poné **Fecha = hoy** (viene mañana), **destildá «Sumar venta
esperada»** y tocá **Calcular**. Así la cuenta es exacta.

- [ ] Aparece el aviso de stock negativo y el de que no hay mínimos cargados.

| Artículo | Pedidos | A producir (sin tanda) | OK |
|---|---|---|---|
| 224 | 14 | 14 | ☐ |
| 68 | 2,5 | 3 (redondea a entero) | ☐ |
| 1 | 3 | 3 | ☐ |
| 32 | 10 | 10 | ☐ |

Cargá **tanda** 6 en 224 y 0,5 en 68, **sector** `Sandwicheria` en 224 y `Panaderia` en los otros tres. Tocá
**Guardar tandas y sectores** y **Recalcular propuesta con las tandas**.

- [ ] A producir: **224 = 18**, **68 = 2,5**, 1 = 3, 32 = 10.
- [ ] Materias primas:

| Insumo | Necesario |
|---|---|
| Pan inglés | 9 ft |
| Mayonesa | 249,3 gr |
| Queso barra | 545,58 gr |
| Jamón cocido | 401,22 gr |
| Premezcla pan de queso | 1,63 kg |
| Queso dambo | 0,085 kg |
| Huevos | 6,75 |
| Levadura | 12,84 gr |
| Harina | 2,58 kg |
| Sal | 33,63 gr |
| **Masa de Viena** (no la harina) | 1,6 kg |

La pantalla redondea a dos decimales.

La masa de Viena figura como **«se elabora»** y sus ingredientes se suman a la lista: por eso harina, sal y levadura
(y los que la masa agregue) dan **más** que los valores de arriba. Para comprobarlo, multiplicá la fórmula de la masa
por 1,6 y sumalo.

- [ ] La masa de Viena está marcada «se elabora» y **Copiar faltantes para Compras** no la incluye.

- [ ] Al salir y volver a entrar (con Fecha = hoy), las tandas y sectores se conservan.
- [ ] Tocar **Generar órdenes**: lleva a Órdenes de producción con **dos** órdenes, una por sector.
- [ ] Volver al plan y calcular: la columna **OP pendientes** muestra lo generado y A producir queda en **0**.
- [ ] En Preparación de pedidos, A, B y C pasaron solos a **Planificado** y la tarjeta muestra el número de orden.

## 2 bis. Packs y recetas dentro de recetas

Prueba que un pack se desglosa en el plan sin tocar el pedido del cliente. Armá estos artículos de prueba (los tres
con unidad «u» y tanda 0, y la receta del pack sin la marca de producción):

| Artículo | Marca de producción | Fórmula |
|---|---|---|
| PACK CENA | **No** | 1 gaseosa (cualquier artículo comprado) · 1 PIZZA J Y Q |
| PIZZA J Y Q | Sí | 1 PREPIZZA · 200 gr jamón |
| PREPIZZA | Sí | 0,3 kg harina |

Cargá una nota de pedido con **10 PACK CENA** (entrega en la fecha del plan) y, si querés el caso completo, dejá a
PREPIZZA una venta esperada o un pedido suelto de 10.

- [ ] En el plan aparece **PIZZA J Y Q con 10 en Pedidos** y **PREPIZZA con «+ 10 para otras recetas»**. El pack no tiene línea propia y la gaseosa no aparece.
- [ ] PREPIZZA propone **10** (o **20** si además tenía 10 sueltos): lo suyo más lo que lleva la pizza.
- [ ] La lista de materias primas pide harina para **toda** la prepizza a producir (3 kg con 10; 6 kg con 20) y jamón para 10 pizzas (2 kg).
- [ ] Filtrando por el sector de la pizza, la prepizza deja de verse pero la pizza sigue proponiendo lo mismo; filtrando por el sector de la prepizza ve las 10 o 20.
- [ ] Con stock de PREPIZZA (por ejemplo 4), la propuesta de PREPIZZA baja en 4.
- [ ] La nota de pedido del cliente sigue con **1 renglón (PACK CENA)**: no se agregaron la pizza ni la prepizza.
- [ ] No hace falta ninguna clave de configuración para que el pack se abra: se reconoce por tener fórmula y no tener la marca de producción.

## 3. Órdenes de producción

**Stock → Órdenes de producción** (`/stock/ordenes-produccion`).

- [ ] Las dos órdenes están **Planificadas**, con sus artículos y materias primas.
- [ ] **Imprimir hoja** imprime solo la orden elegida (mirá la vista previa).
- [ ] La orden muestra **«Para qué se produce»**: en Sandwichería, C (4), A (10) y 4 para mostrador y reposición.
- [ ] Cargar un pedido **D**: 4 × 224, entrega hoy 23:45. En el plan (Fecha = hoy), tocar **Calcular** y después
  **Actualizar pedidos**: D pasa a **Planificado** con la orden de Sandwichería, sin generar otra.

## 4. Obrador y confirmación

**Stock → Obrador** (`/stock/obrador`), en la tablet si es posible. Muestra las órdenes abiertas hasta mañana, en dos grupos.

- [ ] Se ven las dos órdenes bajo «Para hoy y atrasadas», con botones − y + cómodos para el dedo.
- [ ] Generar en el plan una orden con fecha de mañana: aparece aparte, bajo «Para mañana». Ajustar una cantidad ahí
  no cambia la de hoy. Anularla desde Órdenes.
- [ ] En la de Sandwichería: **Empezar** → queda En producción, y A, C y D pasan a **En preparación**.
- [ ] Bajar 224 de 18 a **17** y tocar **Terminé**: la orden desaparece del obrador.
- [ ] En Órdenes (destildar «Solo abiertas») figura **Confirmada**, con un comprobante **IR** y **sin** salida VS.
- [ ] A y C pasan a **Listo**. D queda **En preparación** al **75 %**: como se produjo 17 y no 18, el que pierde es
  el de entrega más lejana.
- [ ] La de Panadería confirmarla desde Órdenes con **Confirmar producción**, sin cambiar cantidades: B pasa a **Listo**.
- [ ] Stock después = stock antes **+17** (224), **+2,5** (68), **+3** (1), **+10** (32). Anotalo en la tabla del bloque 0.
- [ ] Alfa Gestión ve el movimiento IR en el stock de esos artículos.

Consulta de control (solo lectura):

```sql
SELECT TOP 40 FECHA, LTRIM(RTRIM(TC)) AS TC, LTRIM(RTRIM(IDArticulo)) AS Articulo, CantidadUD
FROM dbo.V_MV_STOCK
WHERE LTRIM(RTRIM(TC)) IN ('IR','VS') AND ISNULL(Anulado,0) = 0 AND FECHA >= DATEADD(day, -1, GETDATE())
ORDER BY FECHA DESC;
```

- [ ] Hay **una sola** fila IR por artículo (no se duplicó).

## 5. Pedido listo y anulación

- [ ] En Preparación de pedidos, pasar D a **Listo** a mano. No se envía WhatsApp (el aviso viene apagado).
- [ ] Cargar un pedido **E**: 4 × 224, entrega hoy. En el plan (Fecha = hoy), 224 muestra **4** pedidos (solo E): los
  pedidos Listos no se vuelven a producir.
- [ ] Generar órdenes: E pasa a **Planificado**.
- [ ] **Anular** esa orden: E vuelve a **Nuevo**, no hay movimiento de stock y deja de contar como OP pendiente.

## 6. Rendimiento y compras (fase 6)

- [ ] Órdenes → **Ver rendimiento y merma** (Desde y Hasta = hoy): 224 planificado 18, real 17, diferencia −1, −5,6 %.
  Las órdenes anuladas no cuentan.
- [ ] Plan → **Copiar faltantes para Compras** y pegar en una planilla: código, descripción, cantidad y unidad.

## 7. Descuento de materias primas (opcional)

```sql
UPDATE dbo.TA_CONFIGURACION SET VALOR = 'SI' WHERE CLAVE = 'PROD_DESCUENTA_INSUMOS';
```

Generá una orden solo con 68 (en el plan, A producir = 0 en el resto) y confirmala. Se espera **una** de estas dos:

- [ ] Ingreso **IR** y salida **VS** con los insumos de la tabla del bloque 2 (proporcionales a la cantidad), o
- [ ] No confirma y avisa que la unidad de la fórmula difiere de la del artículo. No es una falla: anotá qué insumos
  nombra, porque hay que corregirlos antes de usar el descuento.

Volver a `'NO'` con la misma sentencia.

## 8. Dejar todo como estaba

- [ ] Destildar «Artículo de producción» en los artículos que no lo tenían antes.
- [ ] `PROD_DESCUENTA_INSUMOS` = `NO`.
- [ ] Anular las órdenes abiertas y los pedidos de prueba (A a E).

Los movimientos IR y VS de la prueba quedan en la base de prueba; si molestan, se anulan desde Movimientos de stock.

## Aviso por WhatsApp (aparte)

Requiere una plantilla de solo texto aprobada por Meta ({{1}} cliente, {{2}} pedido, {{3}} entrega). Con la plantilla:
`PROD_WA_LISTO_PLANTILLA` = id, `PROD_WA_LISTO_PRUEBA` = tu celular y `PROD_AVISO_LISTO_WHATSAPP` = `SI`.

- [ ] Al pasar un pedido a Listo llega el mensaje al celular de prueba con los tres datos.

## 9. Comandas y cierre por sector (17/12/2026)

Datos de prueba (solo `LANUEVA_PRUEBAS`, ya cargados el 17/12): `DATOS_PRUEBA_LA_NUEVA.sql` (sectores, fórmulas, marcas de
producción, tandas y stock inicial inventado) y `PEDIDOS_PRUEBA_24_12.sql` (10 pedidos del 24/12, números `999800000101X` a `110X`).
Ambos se ensayan con `-v Modo=ROLLBACK` y se deshacen con las sentencias DELETE del encabezado.

Ventas > Comandas (`/ventas/pedidos/sectores`), fecha **24/12/2026**:

- [ ] Comandas: aparecen los 10 pedidos; el filtro Turno separa 6 de mañana y 4 de tarde.
- [ ] Filtrar Sector = Sandwichería e **Imprimir comandas**: un ticket por pedido con triples, cliente, retiro y QR.
- [ ] Un pedido con box (101): salen comandas de *Armado de boxes* y de *Confitería* (chips y saladitos), cada una con su QR.
- [ ] Cierre por sector: escribir `101` (o el texto del QR) abre el pedido; completar operario, bultos y ubicación y **Marcar terminado**.
  Sin ubicación o con 0 bultos avisa y no graba.
- [ ] Al cerrar el primer sector el pedido pasa a *En preparación* en Preparación de pedidos; al cerrar todos, a *Listo*.
- [ ] **Reabrir** deja el sector pendiente y el pedido vuelve a *En preparación*.
- [ ] Reunión de bultos (F9): el pedido figura con bultos y ubicación por sector; **Reunir bultos** de cada uno; con todos reunidos
  muestra el aviso para pasar por Caja. **Imprimir hoja F9** imprime la hoja con casillas.
- [ ] Un sector con bultos reunidos ya no se puede cerrar de nuevo ni reabrir.

## 10. Pedidos internos entre sectores (17/12/2026)

Misma pantalla, pestaña **Pedidos internos**, fecha 24/12/2026 (con los 10 pedidos de prueba):

- [ ] Rutas esperadas: Sandwichería → Cafetería (pedidos 106 y 108: 20 y 32 triples), Sandwichería / Confitería / Cocina → Armado de boxes (pedidos con box).
- [ ] **Imprimir pedido interno** de Sandwichería → Cafetería: total por producto y el detalle por pedido, con espacio para firmas.
- [ ] Intentar **Recibido** sin haber marcado **Enviado**: avisa que todavía no fue enviado.
- [ ] En Cierre por sector, pedido 106, sector Cafetería: no deja cerrar y dice qué falta recibir. Con `PROD_INTERNOS_BLOQUEAN_CIERRE` = `NO` sí deja.
- [ ] Marcar enviado y luego recibido: ahora Cafetería puede cerrar el pedido 106.
- [ ] La comanda de Cafetería lista «Recibís de otros sectores» y la de Sandwichería, «Preparás para otros sectores».
- [ ] El filtro de Sector muestra las rutas que ese sector prepara y las que recibe; el de Turno separa mañana y tarde.

## 11. Turno en el plan y las órdenes (17/12/2026)

Stock > Plan de producción, fecha 24/12/2026 (con los 10 pedidos de prueba):

- [ ] «Todo el día»: pide lo de los 10 pedidos. «Turno mañana» y «Turno tarde»: los pedidos se reparten (6 y 4) y suman lo del día.
- [ ] En «Turno tarde», lo que sobra del stock de la mañana baja lo que hay que producir; con la OP de la mañana ya generada no se duplica.
- [ ] **Generar órdenes** en turno Mañana y luego en Tarde: en Stock > Órdenes aparece la columna Turno y se puede filtrar.
- [ ] El Obrador muestra el turno de cada orden.

## 12. Previsión por evento (17/12/2026)

Stock > Plan de producción, panel «Eventos»:

- [ ] Agregar «Navidad» del 24/12/2026 al 24/12/2026, año anterior desde 24/12/2025, +10 %. Guardar.
- [ ] Calcular el plan del 24/12 con «Sumar venta esperada»: aparece el aviso «Evento «Navidad»…» y la venta esperada (mostrador) es la del 24/12/2025 más 10 % menos los encargos de ese artículo; producido total = objetivo, no objetivo + encargos.
- [ ] Desmarcar «Activo» y volver a calcular: vuelve el promedio de semanas, sin aviso de evento.
- [ ] Un evento con «desde» igual o anterior al del año pasado, o sin nombre, no se deja guardar y explica por qué.

## 13. Lectura de QR con cámara (17/12/2026)

Ventas > Comandas > Cierre por sector, en un celular o notebook con cámara y en https:

- [ ] «Leer QR con cámara»: pide permiso, muestra la imagen y, al apuntar al QR de una comanda impresa, abre solo el pedido con el sector de esa comanda.
- [ ] Probar con el QR de una comanda de 80 mm real (papel térmico) y con luz baja.
- [ ] «Cerrar cámara» apaga la cámara (se apaga la luz del equipo); al salir de la pantalla también.
- [ ] Negar el permiso: avisa que no se dio permiso y se puede seguir escribiendo el número.
- [ ] «Leer QR de una foto»: sacar una foto al QR y abre el pedido; con una foto sin QR avisa.
- [ ] Probar en Chrome de Android y en Chrome/Edge de Windows (usan distinto lector).

## 14. Promedio de mostrador sin encargos (17/12/2026)

Stock > Plan de producción, fecha de un día con ventas facturadas desde pedidos en las últimas semanas:

- [ ] Con «Mostrador sin encargos» marcada, la venta esperada de los artículos que se vendieron por pedido baja respecto de la casilla desmarcada.
- [ ] Un artículo que solo se vende en mostrador no cambia entre una opción y otra.
- [ ] Con un evento activo para esa fecha, la casilla no cambia nada (rige el objetivo menos encargos).
- [ ] Poner `PROD_MOSTRADOR_SIN_ENCARGOS` = `NO` en la configuración: el plan abre con la casilla desmarcada.

## 16. Maestro de sectores y «Es combo» (17/12/2026)

- [ ] **Stock › Sectores de producción** abre la pantalla y muestra los sectores que ya había (Panadería, Confitería…) con código numérico alineado a la derecha.
- [ ] Alta con el código vacío: toma el siguiente número. Alta con un código de letras (por ejemplo `TOST`): queda alineado a la izquierda.
- [ ] No deja repetir código ni descripción, ni una descripción vacía o de más de 40 caracteres.
- [ ] Cambiar la descripción de un sector que ya usa un artículo: el artículo, el plan y las comandas pasan a mostrar el nombre nuevo.
- [ ] Desactivar un sector: deja de ofrecerse en el artículo y en el plan, pero lo que ya lo tenía sigue andando. Un sector en uso no se puede eliminar; uno sin uso sí.
- [ ] **Maestro de artículos › Fórmula** de un artículo de producción: «Sector de producción» ofrece los sectores activos del maestro; sin sectores avisa dónde crearlos. También aparece al dar de alta un artículo nuevo.
- [ ] Casilla **«Es combo»**: al tildarla se destilda «Artículo de producción» y al revés. Guardar un combo sin fórmula, o con la fórmula vacía, da un mensaje claro.
- [ ] Con PACK CENA marcado «Es combo» el plan lo desglosa (bloque 2 bis). Con la casilla destildada, el pack deja de abrirse aunque tenga fórmula.
- [ ] Al instalar la versión ningún artículo queda tildado «Es combo»: se marcan a mano desde el maestro de artículos.

