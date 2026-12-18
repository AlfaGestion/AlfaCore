# Guía de prueba: Producción (LANUEVA_PRUEBAS)

Reescrita el 18/12/2026. Ruta web: `LANUEVA/4290`. Marcá cada casilla si sale bien; si falla, anotá qué pasó (con captura y
código de incidente) y seguí con el caso siguiente.

Circuito: **sectores y artículos → pedido → plan → orden → obrador → stock**. Los bloques 1 a 8 van en orden y el mismo día,
porque usan la fecha de «hoy». Los bloques 11 a 17 son independientes y usan los 10 pedidos de prueba del 24/12.

## 0. Preparación

- [ ] **Versión:** AlfaCore con la última versión, conectado a LANUEVA_PRUEBAS, arrancó sin errores de actualización (scripts hasta `2026-12-17-105`).
- [ ] **Permisos del usuario:** Pedidos (`D60-PEDIDOS`), Comandas (`D60-PEDSECTOR`), Plan (`D80-PRODPLAN`), Órdenes (`D80-PRODOP`),
  Sectores (`D80-PRODSECTOR`), **Movimientos de stock** (`D80-MOVSTOCK`, sin él no se puede confirmar) y Artículos.

## 1. Sectores

**Stock › Sectores de producción** (`/stock/sectores-produccion`).

- [ ] Aparecen los 7 sectores (Panaderia, Confiteria, Sandwicheria, Cocina, Cafeteria, Armado de boxes, Varios), con el código alineado a la derecha.
- [ ] Alta con el código vacío: toma el siguiente número. Alta con un código de letras (por ejemplo `TOST`): queda alineado a la izquierda.
- [ ] No deja repetir código ni descripción, ni una descripción vacía o de más de 40 caracteres.
- [ ] Un sector en uso no se puede eliminar; uno de prueba sin uso, sí.
- [ ] Cambiar la descripción de un sector en uso: los artículos, el plan y las comandas muestran el nombre nuevo. Volver a dejarla como estaba.
- [ ] Desactivar un sector: deja de ofrecerse en el artículo, pero lo que ya lo tenía sigue andando. Volver a activarlo.
- [ ] En **Plan de producción**, abrir «Sectores de producción»: muestra el sector de cada rubro y deja cambiarlo y guardar.

## 2. Artículos

| Código | Artículo | Fórmula (por unidad, al 03/12) | Sector | Tanda cargada |
|---|---|---|---|---|
| 224 | Triples Jamón y Queso | 0,5 ft pan inglés · 13,85 gr mayonesa · 30,31 gr queso · 22,29 gr jamón | Sandwicheria | 24 |
| 68 | Chipá Queso x kg | 0,652 kg premezcla · 0,034 kg queso · 2,7 huevos | Panaderia | 5 |
| 1 | Pan Francés x kg | 4,28 gr levadura · 0,86 kg harina · 11,21 gr sal | Panaderia | 5 |
| 32 | Pan de Viena x u | 0,16 kg masa de Viena (la masa tiene fórmula propia) | Panaderia | 24 |

- [ ] En la ficha de cada uno, solapa **Fórmula**: tildar **«Artículo de producción»** si no lo está. Anotá cuáles cambiaste.
  *Mientras estén marcados, al venderlos no se descuentan sus insumos.*
- [ ] «Sector de producción» ofrece los sectores activos; dejar el de la tabla (o vacío, si el del rubro ya es ese).
- [ ] La casilla **«Es combo»** y «Artículo de producción» no quedan tildadas a la vez: al tildar una se destilda la otra.
- [ ] Guardar un combo sin fórmula, o con la fórmula vacía, da un mensaje claro.

## 3. Combos

Tienen que estar tildados «Es combo» solo los combos (al 18/12, los 7: `1281414`, `1282218`, `1281792`, `1281790`,
`1281789`, `1281791`, `1281168`). La marca no se carga sola: se tilda a mano.

Caso: **Promo Café con leche + 2 medialunas** (`1281414`).

- [ ] En la promo, solapa Fórmula: «Es combo» tildado y las 2 medialunas como componente.
- [ ] En esa medialuna: «Artículo de producción» tildado, con sector.
- [ ] En el plan (fecha 22/12/2026, «Pedidos de los próximos» 0, sin venta esperada) anotar los **Pedidos** de la medialuna (si no aparece, 0).
- [ ] Cargar una NP con **10 promos** para el 22/12 y calcular de nuevo: la medialuna suma **20**, la promo no tiene línea propia y la nota de pedido sigue con la promo sola.
- [ ] Destildar «Es combo» y calcular: las 20 desaparecen. Volver a tildarlo.
- [ ] Anular la NP de prueba.

Receta dentro de receta (opcional, con artículos de prueba): combo PACK = 1 gaseosa + 1 PIZZA; PIZZA (producción) = 1 PREPIZZA;
PREPIZZA (producción) = harina. Con 10 PACK: PIZZA muestra 10 en Pedidos y PREPIZZA «+ 10 para otras recetas»; la harina
alcanza para toda la prepizza, y con stock de prepizza la propuesta baja en esa cantidad.

## 4. Pedidos

Antes de cargarlos, abrí el plan con fecha de hoy y sin venta esperada, y anotá los **Pedidos** que ya tengan 224, 68, 1 y 32
(quedan pedidos atrasados de otras pruebas): a lo esperado de abajo sumale eso.

Cargá tres notas de pedido, **todas con entrega hoy**:

| Pedido | Entrega | Artículos |
|---|---|---|
| A | hoy 23:00 | 60 × 224 |
| B | hoy 23:30 | 20 kg × 68 · 50 kg × 1 · 130 × 32 |
| C | hoy, una hora que ya pasó | 40 × 224 |

En **Ventas → Preparación de pedidos** (`/ventas/pedidos`):

- [ ] Los tres aparecen en **Nuevo**; C con la marca roja **Atrasado**.
- [ ] Arrastrar B a **Planificado** y devolverlo. Marcar A y B y moverlos juntos con los botones de arriba.
- [ ] La tarjeta muestra cliente, entrega, artículos y total (y seña y saldo si cargaste seña).
- [ ] Pasar A a **Planificado** con una nota: cambia de columna y queda en el historial con usuario y hora.
- [ ] El pedido sigue igual en el punto de venta (el estado no modifica el comprobante).

## 5. Plan de producción

**Stock → Plan de producción** (`/stock/plan-produccion`). Fecha = hoy (viene mañana), «Pedidos de los próximos» 0, turno
«Todo el día», todos los sectores, **sin «Sumar venta esperada»**. Tocá **Calcular**.

La cuenta de cada renglón es: **Pedidos + Mínimo − Stock (si es negativo cuenta 0) − OP pendientes**, redondeado hacia arriba a la tanda.

Ejemplo con el stock cargado el 17/12. **Si la columna Stock muestra otra cosa, hacé la cuenta con lo que muestra.**

| Artículo | Pedidos | Stock | Falta | Tanda | A producir | OK |
|---|---|---|---|---|---|---|
| 224 | 100 | 60 | 40 | 24 | 48 | ☐ |
| 68 | 20 | 15 | 5 | 5 | 5 | ☐ |
| 1 | 50 | 40 | 10 | 5 | 10 | ☐ |
| 32 | 130 | 100 | 30 | 24 | 48 | ☐ |

Anotá el stock de cada uno antes de producir: 224 ____ · 68 ____ · 1 ____ · 32 ____

- [ ] Cambiar la tanda de 224 a 6 y tocar **Recalcular propuesta con las tandas**: propone 42. Volver a 24 y recalcular (48). No guardar la de 6.
- [ ] Cambiar el sector de un artículo en la columna Sector, **Guardar tandas y sectores**, salir y volver: se conserva. Dejar el original.
- [ ] El filtro de sector muestra solo ese sector.
- [ ] Materias primas, para las cantidades del ejemplo (la pantalla redondea a dos decimales):

| Insumo | Necesario |
|---|---|
| Pan inglés | 24 ft |
| Mayonesa | 664,8 gr |
| Queso barra | 1.454,88 gr |
| Jamón cocido | 1.069,92 gr |
| Premezcla pan de queso | 3,26 kg |
| Queso dambo | 0,17 kg |
| Huevos | 13,5 |
| Levadura | 42,8 gr |
| Harina | 8,6 kg |
| Sal | 112,1 gr |
| **Masa de Viena** | 7,68 kg |

La masa de Viena figura como **«se elabora»** y sus ingredientes se suman a la lista: harina, sal y levadura dan **más** que
arriba. Para comprobarlo, multiplicá la fórmula de la masa por 7,68 y sumalo. Si otros artículos tienen demanda, también suman.

- [ ] La masa de Viena está marcada «se elabora» y **Copiar faltantes para Compras** no la incluye.
- [ ] **Generar órdenes**: lleva a Órdenes con una orden por sector (Sandwicheria y Panaderia).
- [ ] Volver al plan y calcular: **OP pendientes** muestra lo generado y A producir queda en 0.
- [ ] En Preparación de pedidos, A, B y C pasaron a **Planificado**.

## 6. Órdenes de producción

**Stock → Órdenes de producción** (`/stock/ordenes-produccion`).

- [ ] Las órdenes están **Planificadas**, con sus artículos y materias primas.
- [ ] **Imprimir hoja** imprime solo la orden elegida (mirá la vista previa).
- [ ] La de Sandwicheria muestra **«Para qué se produce»**: la parte de A que no cubre el stock, y el resto para mostrador y reposición.
- [ ] Cargar un pedido **D**: 4 × 224, hoy 23:45. En el plan tocar **Calcular** y **Actualizar pedidos**: D pasa a
  **Planificado** con la orden que ya existe, sin generar otra.

## 7. Obrador y confirmación

**Stock → Obrador** (`/stock/obrador`), en la tablet si es posible.

- [ ] Se ven las órdenes bajo «Para hoy y atrasadas», con botones − y + cómodos para el dedo.
- [ ] Aparecen los botones de sector; en Preparación de pedidos, al elegir un sector quedan solo sus pedidos y renglones.
- [ ] En la de Sandwicheria: **Empezar** → queda En producción y sus pedidos pasan a **En preparación**.
- [ ] Bajar 224 de 48 a **39** (menos de lo que necesitan los pedidos) y tocar **Terminé**: la orden sale del obrador.
- [ ] En Órdenes (destildar «Solo abiertas») figura **Confirmada**, con un comprobante **IR** y sin salida VS.
- [ ] D (el de entrega más lejana) no llega a **Listo**, y A tampoco queda completo. Anotá en qué estado y porcentaje quedan A, C y D.
- [ ] Confirmar la de Panaderia desde Órdenes con **Confirmar producción**, sin cambiar cantidades: B pasa a **Listo**.
- [ ] Stock después = stock antes **+39** (224), **+5** (68), **+10** (1), **+48** (32).

Consulta de control (solo lectura):

```sql
SELECT TOP 40 FECHA, LTRIM(RTRIM(TC)) AS TC, LTRIM(RTRIM(IDArticulo)) AS Articulo, CantidadUD
FROM dbo.V_MV_STOCK
WHERE LTRIM(RTRIM(TC)) IN ('IR','VS') AND ISNULL(Anulado,0) = 0 AND FECHA >= DATEADD(day, -1, GETDATE())
ORDER BY FECHA DESC;
```

- [ ] Hay **una sola** fila IR por artículo (no se duplicó).
- [ ] Alfa Gestión ve el movimiento IR en el stock de esos artículos.

## 8. Pedido listo y anulación

- [ ] Pasar A, C y D a **Listo** a mano. No se envía WhatsApp (el aviso viene apagado).
- [ ] Cargar un pedido **E**: 200 × 224, hoy. En el plan, 224 muestra en Pedidos solo E (más lo anotado en el bloque 4): los Listos no se vuelven a producir.
- [ ] Generar órdenes: E pasa a **Planificado**.
- [ ] **Anular** esa orden: E vuelve a **Nuevo**, no hay movimiento de stock y deja de contar como OP pendiente. Anular E.

## 9. Rendimiento y compras

- [ ] Órdenes → **Ver rendimiento y merma** (Desde y Hasta = hoy): 224 planificado 48, real 39, diferencia −9, −18,8 %. Las anuladas no cuentan.
- [ ] Plan → **Copiar faltantes para Compras** (aparece solo si falta algún insumo) y pegar en una planilla: código, descripción, cantidad y unidad.

## 10. Descuento de materias primas (opcional)

```sql
UPDATE dbo.TA_CONFIGURACION SET VALOR = 'SI' WHERE CLAVE = 'PROD_DESCUENTA_INSUMOS';
```

Generá una orden solo con 68 (en el plan, A producir = 0 en el resto) y confirmala. Se espera **una** de estas dos:

- [ ] Ingreso **IR** y salida **VS** con los insumos de la tabla del bloque 5 (proporcionales a la cantidad), o
- [ ] No confirma y avisa que la unidad de la fórmula difiere de la del artículo. No es una falla: anotá qué insumos
  nombra, porque hay que corregirlos antes de usar el descuento.

Volver a `'NO'` con la misma sentencia.

## 11. Comandas y cierre por sector

Antes, pasar a Listo o anular los pedidos que hayan quedado pendientes de los bloques 3 a 8.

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

## 12. Pedidos internos entre sectores

Misma pantalla, pestaña **Pedidos internos**, fecha 24/12/2026 (con los 10 pedidos de prueba):

- [ ] Rutas esperadas: Sandwichería → Cafetería (pedidos 106 y 108: 20 y 32 triples), Sandwichería / Confitería / Cocina → Armado de boxes (pedidos con box).
- [ ] **Imprimir pedido interno** de Sandwichería → Cafetería: total por producto y el detalle por pedido, con espacio para firmas.
- [ ] Intentar **Recibido** sin haber marcado **Enviado**: avisa que todavía no fue enviado.
- [ ] En Cierre por sector, pedido 106, sector Cafetería: no deja cerrar y dice qué falta recibir. Con `PROD_INTERNOS_BLOQUEAN_CIERRE` = `NO` sí deja.
- [ ] Marcar enviado y luego recibido: ahora Cafetería puede cerrar el pedido 106.
- [ ] La comanda de Cafetería lista «Recibís de otros sectores» y la de Sandwichería, «Preparás para otros sectores».
- [ ] El filtro de Sector muestra las rutas que ese sector prepara y las que recibe; el de Turno separa mañana y tarde.

## 13. Turno en el plan y las órdenes

Stock > Plan de producción, fecha 24/12/2026 (con los 10 pedidos de prueba):

- [ ] «Todo el día»: pide lo de los 10 pedidos. «Turno mañana» y «Turno tarde»: los pedidos se reparten (6 y 4) y suman lo del día.
- [ ] En «Turno tarde», lo que sobra del stock de la mañana baja lo que hay que producir; con la OP de la mañana ya generada no se duplica.
- [ ] **Generar órdenes** en turno Mañana y luego en Tarde: en Stock > Órdenes aparece la columna Turno y se puede filtrar.
- [ ] El Obrador muestra el turno de cada orden.

## 14. Previsión por evento

Stock > Plan de producción, panel «Eventos»:

- [ ] Agregar «Nochebuena» del 24/12/2026 al 24/12/2026, año anterior desde 24/12/2025, +10 %. Guardar.
- [ ] Calcular el plan del 24/12 con «Sumar venta esperada»: aparece el aviso «Evento «Nochebuena»…» y la venta esperada (mostrador) es la del 24/12/2025 más 10 % menos los encargos de ese artículo; producido total = objetivo, no objetivo + encargos.
- [ ] Desmarcar «Activo» y volver a calcular: vuelve el promedio de semanas, sin aviso de evento.
- [ ] Un evento con «desde» igual o anterior al del año pasado, o sin nombre, no se deja guardar y explica por qué.

## 15. Lectura de QR con cámara

Ventas > Comandas > Cierre por sector, en un celular o notebook con cámara y en https:

- [ ] «Leer QR con cámara»: pide permiso, muestra la imagen y, al apuntar al QR de una comanda impresa, abre solo el pedido con el sector de esa comanda.
- [ ] Probar con el QR de una comanda de 80 mm real (papel térmico) y con luz baja.
- [ ] «Cerrar cámara» apaga la cámara (se apaga la luz del equipo); al salir de la pantalla también.
- [ ] Negar el permiso: avisa que no se dio permiso y se puede seguir escribiendo el número.
- [ ] «Leer QR de una foto»: sacar una foto al QR y abre el pedido; con una foto sin QR avisa.
- [ ] Probar en Chrome de Android y en Chrome/Edge de Windows (usan distinto lector).

## 16. Promedio de mostrador sin encargos

Stock > Plan de producción, fecha de un día con ventas facturadas desde pedidos en las últimas semanas:

- [ ] Con «Mostrador sin encargos» marcada, la venta esperada de los artículos que se vendieron por pedido baja respecto de la casilla desmarcada.
- [ ] Un artículo que solo se vende en mostrador no cambia entre una opción y otra.
- [ ] Con un evento activo para esa fecha, la casilla no cambia nada (rige el objetivo menos encargos).
- [ ] Poner `PROD_MOSTRADOR_SIN_ENCARGOS` = `NO` en la configuración: el plan abre con la casilla desmarcada.

## 17. Planificar mostrador

*Todavía no está en main: solo aparece corriendo el código local con esos cambios.*

Stock > Plan de producción, fecha 24/12/2026, con el evento «Nochebuena» cargado (24/12/2025, +10 %):

- [ ] Abrir «Planificar mostrador»: con «Mismo evento del año anterior» muestra la referencia 24/12/2025 y el nivel 110 %.
- [ ] Cambiar a «Objetivo total del mismo evento»: el mostrador previsto es el total menos los encargos (nunca negativo).
- [ ] «Promedio de los últimos días equivalentes» no necesita evento.
- [ ] Corregir a mano encargos, referencia, stock o tanda: «Fabricar» y el total se recalculan en el momento.
- [ ] Sin evento para la fecha, avisa y pasa al promedio.
- [ ] «Generar órdenes» crea las órdenes por sector con lo que figura en «Fabricar», y «Imprimir» saca la hoja.

## 18. Aviso por WhatsApp

Requiere una plantilla de solo texto aprobada por Meta ({{1}} cliente, {{2}} pedido, {{3}} entrega). Con la plantilla:
`PROD_WA_LISTO_PLANTILLA` = id, `PROD_WA_LISTO_PRUEBA` = tu celular y `PROD_AVISO_LISTO_WHATSAPP` = `SI`.

- [ ] Al pasar un pedido a Listo llega el mensaje al celular de prueba con los tres datos.

## 19. Dejar todo como estaba

- [ ] Destildar «Artículo de producción» en los artículos que cambiaste en el bloque 2.
- [ ] `PROD_DESCUENTA_INSUMOS` = `NO`.
- [ ] Anular las órdenes abiertas y los pedidos de prueba (A a E).

Los movimientos IR y VS de la prueba quedan en la base de prueba; si molestan, se anulan desde Movimientos de stock.
