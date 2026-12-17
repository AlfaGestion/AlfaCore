# Alquiler de baños químicos: análisis de adaptación de AlfaCore (Bannex)

Fecha: 15/12/2026. Base: cuatro audios, la planilla en uso ("cuentas de clientes bannex BARILOCHE 26") y la planilla objetivo ("Bannex_Sistema_Gestion"). Revisión de código y documentación; no se probó nada contra una base.

## Conclusión

**Sí se puede, y conviene.** La parte administrativa y contable ya existe en AlfaCore. La operación del alquiler (contratos, disponibilidad, limpiezas, firma en obra) no existe y hay que construirla como un módulo nuevo, **Alquileres**.

El módulo sirve también para otros alquileres con servicio periódico (contenedores, obradores, andamios, grupos electrógenos), así que se puede vender.

## Qué pide el cliente

1. **Cuentas:** cuándo alquiló cada cliente, qué pagó, qué debe, cuándo le toca pagar y cuántos servicios se le cobran.
2. **Servicios:** quien hace la limpieza la registra en el celular, firma el capataz y la oficina lo ve sin volver a cargarlo.
3. **Control:** baños alquilados a una fecha, disponibilidad futura (un evento a 30 días), obra contra eventos, evolución mensual.

## Cómo trabajan hoy

- Planilla actual: 224 solapas, 216 de ellas cuentas corrientes de clientes, cargadas a mano.
- Saldos: según una suma de débitos menos créditos hecha para este análisis, unas 37 cuentas tienen saldo deudor, unos $5,6 millones en total. Es orientativo: hay 289 movimientos sin fecha y la planilla no está depurada.
- Planilla objetivo: es una especificación muy buena de lo que quieren ver. Tiene 14 hojas: tarifas por ciudad y zona, adicionales, contratos de obra y de eventos, limpiezas, caja, gastos, alertas, disponibilidad y reportes.

## Qué hay y qué falta

| Necesidad | AlfaCore hoy | Falta |
|---|---|---|
| Clientes, contactos, varias direcciones | Clientes y sucursales | La obra como dato propio del contrato (no es una sucursal fiscal) |
| Cuenta corriente, saldos, recibos, retenciones | Cobranzas | Nada relevante |
| Factura electrónica | ARCA (WSFE) | Nada relevante |
| Reclamo de deuda por WhatsApp y email | Reclamo de saldos (falta navegador y envío real) | Probarlo |
| Conciliación bancaria y Mercado Pago | Conciliación | Configurar sus bancos |
| Gastos, proveedores, pagos | Compras y Orden de pago | Nada relevante |
| Presupuestos para eventos | Cotizaciones (falta prueba en vivo) | Cálculo por zona, días y cantidad |
| Facturación mensual repetitiva | Facturación automática | No alcanza, ver abajo |
| Tarifas por zona y adicionales | Listas de precios | Tarifario por ciudad, zona, tipo y vigencia |
| Contratos de obra y eventos | No existe | Construir |
| Flota y disponibilidad por fecha | No existe | Construir |
| Entregas, retiros, recorrido semanal | Hay calendario, no recorridos | Construir |
| Registro en obra con firma | No existe | Construir |
| Reportes de ocupación y evolución | Tableros de ventas y contables | Reportes de alquiler |

### Por qué no alcanza la facturación automática actual

- El ciclo de Bannex va **de la fecha de entrega al mismo día del mes siguiente**. La regla actual "Mensual" factura por mes calendario.
- El importe cambia según el ciclo: cantidad de baños × tarifa + adicionales + limpieza extra cuando entran 5 semanas. Hoy son conceptos con importe fijo.

La solución es que Alquileres calcule los períodos a facturar y use el mismo motor de Carga de comprobantes para emitir.

## Problemas de la planilla objetivo que el sistema debe corregir

No conviene copiarla tal cual:

- **La deuda vieja desaparece.** "Saldo pendiente" y "Alertas de Pago" miran solo el ciclo actual. En AlfaCore la deuda sale de la cuenta corriente, con todos los períodos impagos.
- **Cambiar una tarifa puede recalcular lo anterior.** El precio tiene que quedar fijo en cada período generado.
- **Un cliente que vuelve pisa su contrato anterior.** Cada alquiler tiene que ser un contrato nuevo.
- **Tarifa de eventos ambigua.** El título de la configuración dice "por día" y la columna dice "mensual"; la fórmula multiplica por día.

## Diseño propuesto

- Tablas propias con prefijo `ALQ_`: zonas, tarifas con vigencia, contratos, adicionales del contrato, períodos, movimientos (entrega, retiro, cambio de lugar) y servicios.
- **Flota por cantidad** al principio (hay 60 baños). La numeración por equipo con QR queda para después.
- Disponibilidad = flota − entregados − reservados − fuera de servicio, a la fecha consultada.
- **App de campo:** se usa AlfaGO-Pedidos (ver la sección siguiente), no hace falta una página nueva.
- Todo configurable en `TA_CONFIGURACION` y en tablas; nada específico de Bannex en el código.

## App de campo: AlfaGO-Pedidos (verificado en código, 15/12/2026)

La pantalla "Nueva tarea" cubre la carga en obra: cliente, servicio, observación, nombre, documento y teléfono de quien firma, hasta 5 fotos, firma y ubicación. Guarda en el celular y sincroniza después, así que **funciona sin señal**. Del lado del servidor (`wsAlfa-main`, `/api/v3/task`) crea una orden de trabajo `OT` y adjunta las fotos.

Falta:

1. **La firma se pierde.** La app la envía, el servidor la lee (`routes/v3/task.py`) y no la graba; después la app borra la tarea local. Hay que corregirlo antes de usarlo.
2. **No hay recorrido del día.** Cada tarea se carga desde cero; faltan las limpiezas programadas y marcarlas como hechas.
3. **No se identifica la obra ni el contrato,** solo el cliente. Un cliente con varias obras queda indistinguible.
4. **La oficina no tiene listado de limpiezas.** El visor de comprobantes de AlfaCore lee la OT y sus adjuntos, pero las fotos quedan como rutas de disco del servidor de la API (`C:\TAREAS_CLIENTE`): AlfaCore tiene que poder leerlas.
5. **Robustez:** un apóstrofo en el nombre u observación rompe el SQL del envío (y permite inyección); si falla un adjunto se registra en el log pero la app igual borra la tarea; "Grabar" también abre el compartir.

No se probó en un celular ni contra el servidor. La copia de `sp_web_setTareas` del repositorio no coincide con los parámetros que envía el código, así que el servidor publicado puede ser distinto.

## Etapas

| Etapa | Contenido | Tamaño | Qué gana Bannex |
|---|---|---|---|
| 0 | Base nueva, clientes, saldos iniciales; usar Cobranzas, gastos y reclamo | Chica | Deja las 216 solapas |
| 1 | Zonas, tarifas, contratos, flota y disponibilidad | Media | Sabe qué tiene alquilado y qué puede reservar |
| 2 | Períodos y facturación por ciclo de entrega, alertas | Media | Cobra a tiempo y no se le escapan extras |
| 3 | Adaptar AlfaGO: firma, recorrido, contrato; listado en AlfaCore | Media | No se carga dos veces |
| 4 | Reportes de evolución y ocupación; cotizador de eventos | Chica a media | Visión del negocio |

**Recomendación:** presupuestar 0 a 2 como primer entregable y la 3 como segundo. La etapa 3 depende de que los contratos ya estén cargados. La carga con fotos y sin señal ya existe en AlfaGO.

Para la migración: traer clientes, contratos activos y **saldo inicial** por cliente. El historial de movimientos queda en la planilla como archivo.

## Preguntas para el cliente

1. **Flota:** ¿son 60 en total? La planilla actual marca 43 en obra en Bariloche y la objetivo 30 en El Bolsón: suman 73. O la lista está desactualizada o la flota no es esa. Conviene contar.
2. ¿Bariloche y El Bolsón son la misma empresa y CUIT? ¿Comparten equipos?
3. ¿Con qué facturan hoy? ¿Factura A y B?
4. ¿Se factura por adelantado o a período vencido? ¿Con cuántos días para pagar?
5. ¿La quinta limpieza del ciclo se cobra siempre?
6. Eventos: ¿la tarifa es por día? ¿Se pide seña?
7. ¿Los precios se actualizan? ¿Cada cuánto y afectan a contratos vigentes?
8. ¿Cuántas personas usan el sistema y cuántas salen a limpiar? ¿Qué celular usan? ¿Hay señal en las obras?
9. Un cliente con varias obras, ¿quiere una factura por obra o una sola?
10. ¿Alcanza con que el capataz firme en el celular, o necesita recibir un comprobante del servicio?
