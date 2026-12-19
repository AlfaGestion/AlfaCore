# Punto de Venta y La Nueva: plan y pendientes

Última actualización: 03/12/2026. Lista única: actualizarla al cerrar cada tema.

## Plan original (La Nueva, 01/12/2026)

| Ítem | Tema | Estado |
|---|---|---|
| A1-A3, A5 | Notas de pedido: precio, seña, edición, validaciones, listado por entrega | Programado, falta probar |
| A4 | Rubros completos en Artículos | Programado, falta probar |
| B1-B3 | Catálogo agrupado y Top, orden de rubros, panel y cantidades rápidas | Programado, falta probar |
| B4 | Etiqueta Oferta opcional | Programado, falta probar |
| B5-B7 | Franjas de entrega, WhatsApp de la NP, ticket 80 mm del anticipo | Programado, falta probar (WhatsApp necesita plantilla aprobada) |
| C1 | Salón: "Ya en la mesa" | Programado, falta probar |
| D1 | Stock en el POS y descarga de insumos (PE) | Programado, probado en base con reversión, falta pantalla |
| E1 | Cierre de notas de pedido vencidas (45 días) | Programado, falta probar |
| E2 | Saldar impagos de más de 2 años | **No hecho** |

Agregado después: notas de crédito con comprobante origen, claves de autorización y PE de insumos
en las cargas de ventas y compras.

## 1. Antes de usarlo en producción

- [x] Artículos con fórmula: verificado en LANUEVA_PRUEBAS que Alfa Gestión ya descarga los insumos al
      vender (PE con origen FC/FP, incluido el pan). El POS hace lo mismo; no hace falta marcar `PRODUCCION`.
- [ ] Confirmar con el cliente las fórmulas dudosas (`Documents\LaNueva_Articulos_con_formula.xlsx`, filas en amarillo).
- [ ] Dar permisos de nota de crédito (`D6054-COMPROBANTE-NC` / `-NCFP`).
- [ ] Cargar las claves de autorización (Configuración general de ventas).
- [ ] Verificar que corrieron los scripts de actualización en la base del cliente.
- [ ] Aprobar la plantilla de WhatsApp en Meta.

## Edición gráfica de la botonera táctil (requerimiento del 03/12)

Programado el 03/12 (compila y pasan las pruebas; no probado contra SQL ni en navegador). Script `2026-12-04-094`.

- [ ] Verificar que corrió el script y tildar «Editar botonera táctil» a los usuarios autorizados.
- [ ] Probar: mover rubros, intercambiar en el Top, cambiar un código, guardar, reiniciar, cancelar, que editar no venda.
- [ ] Probar en la pantalla táctil real: tocar origen y destino, mantener apretado.
- [ ] Copiar entre dos puntos de venta, ver desde otra terminal y editar la copia sin afectar el origen.

### Etapa 2 del pedido de La Nueva «Optimización de la pantalla táctil» (04/12)

Programada el 04/12 (compila y pasan las pruebas; scripts revisados solo con `PARSEONLY`, no ejecutados; sin navegador). Script `2026-12-04-095`. Todo se activa en «Editar botones» > «Opciones…»; apagado, el POS queda como antes.

- [ ] Probar color completo y franja, con y sin fotos, en tema claro y oscuro; excepción de color en un artículo y en un rubro.
- [ ] Top propio: activarlo (arranca con el general), «Sugerir por frecuencia», capacidad 40, quitar y agregar, guardar y cancelar.
- [ ] Buscar con TOP abierto, con la opción activada y sin ella.
- [ ] Pantalla inicial y columnas fijas en el monitor real; copiar todo a otro puesto.
- [ ] Vista móvil: respeta orden y colores de rubros; las tarjetas de artículos no usan la presentación por color.

### Etapa 3: grupos de botonera y rubros

Programada el 04/12 (compila y pasan las pruebas; script `2026-12-04-097` revisado solo con `PARSEONLY`; sin navegador).
Decisión: grupos propios del punto de venta; «Armar desde familias» manda cada rubro entero a la familia donde tiene más artículos. En LANUEVA_PRUEBAS, puesto PANADERIA (38 rubros): Panadería 11, Confitería 15, Sandwichería 3, Mostrador 3, Cafetería 2 y 4 en «Otros».

- [ ] «Opciones…» > Navegación «Grupos y rubros» > «Armar desde familias», revisar y guardar.
- [ ] Grupo → «Todos» ordenado por rubro; rubro específico; TOP oculta la fila de rubros; «Todo» muestra el catálogo completo.
- [ ] Arrastrar grupos y rubros dentro de un grupo, ordenar artículos de un rubro y verlo reflejado en «Todos».
- [ ] Probar en la pantalla táctil real y copiar a otro puesto.
- [ ] Vista móvil: sigue con la lista plana de rubros.
- [ ] Pedir al cliente `ALFA_CORE_Simulacion_ventas.html` y comparar.

## 2. Pruebas en pantalla (nada de esto se probó en navegador)

Guía paso a paso con datos y resultados esperados: [POS_GUIA_DE_PRUEBAS.md](POS_GUIA_DE_PRUEBAS.md).
Verificado el 03/12 en la base: las ventas FP de hoy ya graban stock y PE con las mismas cantidades que Alfa Gestión.

- [ ] NP: alta con seña, que la seña no se duplique; "Editar NP" sin ítems perdidos.
- [ ] NP: caso $36.000 con anticipo $1.000, modificar a $108.000, saldo $107.000, mismo número.
- [ ] POS: venta y control del stock (artículo común y pack).
- [ ] POS: nota de crédito desde el menú, origen y claves.
- [ ] Salón, adicionales y Delivery manual (pedidos demo en "Take Away Hambur").
- [ ] Artículos: fórmula, cascada de costos y borrador de precios.
- [ ] Factura con CAE (homologación), asiento y cobranza; abrirla en Alfa Gestión VB6.
- [ ] Opciones por punto de venta (19/12, script `2026-12-19-001`): teclado al costado del ticket, renglones compactos y remitos solo del día. Compila y pasan las pruebas; el script no se ejecutó todavía.

## 3. Desarrollo chico pendiente

- [ ] Nota de crédito: aplicación contable en `MV_APLICACION` (falta decidir modelo; recomendado: como los datos reales, 2 filas).
- [ ] E2: ajustes de saldos viejos, cuenta "AJUSTES DE SALDOS", con vista previa y validación del contador.
- [ ] PE del POS: en `V_MV_STOCK` graba `IdUnidadBase` = unidad del insumo y `EQUIV_UDBASE` = 1; Alfa Gestión graba `1` y 0.
      Las cantidades coinciden; igualar el formato.
- [ ] Regla única para `NO_CONTROLA_STOCK` (recomendado: no registrar stock en ningún circuito).
- [ ] Activar `STOCK_INSUMOS_CARGA_VENTAS` / `_COMPRAS` tras probar una factura real.
- [ ] Salón: recuperación automática de un cierre interrumpido (CAE, asiento, cobranza). Según reporte del 01/12.
- [ ] Verificar: que anular una venta cargada revierta el stock; depósito por defecto en la Carga de ventas.
- [ ] Pantalla de configuración para las claves que hoy solo están en la base (`NP_*`, `POS_MUEVE_STOCK`, `STOCK_INSUMOS_CARGA_*`).

## 4. Etapas grandes (no empezadas o muy parciales)

Según `LA_NUEVA_ESTADO_PROYECTO.md` (auditoría del 28/11) y `docs/modulos/adicionales-y-delivery.md`.

- [ ] **La Nueva, producción por sectores:** sectores, agenda, comandas, inicio y fin de preparación, QR.
- [ ] **La Nueva, paquetes y entrega:** ubicaciones, consolidación desde F9, entrega parcial y completa.
- [ ] La Nueva, detalles de la NP: dos copias del ticket y agrupado por familia/rubro (verificar contra el código).
- [ ] Reporte diario de "qué fabricar".
- [ ] Pedido web: adicionales en carta QR y carrito, tarifas y cobertura, Mercado Pago Checkout Pro, repartidor.
- [ ] Salón: propina, dividir cuenta, platos por tiempos, reservas, cierre X/Z propio.

## Dónde está el detalle

- Auditoría La Nueva: `docs/gestion/LA_NUEVA_ESTADO_PROYECTO.md` (es del 28/11: varios puntos de la etapa A ya cambiaron).
- Cambios del 26/11: `docs/gestion/2026-11-26-pos-mejoras-la-nueva.md`.
- Adicionales y delivery: `docs/modulos/adicionales-y-delivery.md`.
- Salón: `docs/modulos/pos-salon.md`.
