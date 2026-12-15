# Bandeja «Administrativo bancario»

Caja y Bancos → Conciliación bancaria → solapa **Administrativo bancario**.

## Etapa 1: simulación (implementada, 14/12/2026)

No graba nada: la transacción de la simulación siempre se revierte y no hay tarea automática.
No requiere actualización SQL, clave de menú ni permisos nuevos (usa `D75-CONCILIA-IA`).

| Grupo | Criterio |
|---|---|
| Vincular recibo | Un único recibo CB/CBFP/CBCT sin usar en la misma cuenta bancaria (importe y días de «Conciliar cuenta»), y que no dispute otro movimiento. Si no, un único recibo del cliente por el mismo importe en ±15 días. |
| Cobranza nueva | Cliente seguro (a mano, CUIT, alias exacto, CUIT compartido con importe exacto) y saldo actual de una o varias facturas de una sola unidad que sume exactamente lo que entró al banco. |
| Gastos e impuestos | Movimientos que reconoce el asiento de gastos bancarios, agrupados por cuenta y mes, con sus cuentas, renglones y el control del IVA. |
| Dudosos | Todo lo demás, con el motivo. |
| Traspasos propios | Solo con evidencia: marca manual, texto del banco («banking propia», «cuenta propia»…), CUIT propio en una transferencia o contrapartida en otra cuenta propia. |
| Excluidos | Lo que sacó el usuario. |

Una regla genérica que marque «TransferenciaInterna» **no alcanza** para excluir: queda como dudoso.

CUIT propios: `V_TA_UnidadNegocio.CUIT`, `CUIT`, `WSFE_CUIT` y la clave opcional
`CONCILIACION-CUITS-PROPIOS` (grupo `CAJA`, separados por coma) para los CUIT/CUIL personales de los titulares.

Reutiliza: `DeterministicMatchingService` (con un repositorio que no escribe), los saldos, medios, talonarios y
`ValidarImportes` de `CobranzasService`, y `ConciliacionGastosBancarios`.

Código: `ConciliacionBancariaService.Bandeja.cs`, `ConciliacionBandejaReglas.cs`, `CobranzasService.Bandeja.cs`,
`ConciliacionBandejaPanel.razor`, `ConciliacionBandejaModels.cs`.

Pruebas: `ConciliacionBandejaTests.cs`. Las SQL piden `CONCILIACION_BANDEJA_TEST_SQL` apuntando a
`ALFANET2007_PRUEBA` y revierten todo.

### Límites de la etapa 1

- Las correcciones viven en la pantalla: se pierden al salir.
- Cobranzas con retenciones, diferencias de centavos y anticipos quedan como dudosas.
- Los pagos a proveedores no se proponen.
- Período máximo: 94 días.

## Etapa 2: aprobación por lote e historial (diseño, sin implementar)

### Tablas (script nuevo, idempotente)

```
BK_BandejaLote    (LoteId, Usuario, CreadoUtc, Desde, Hasta, Estado)
BK_BandejaItem    (ItemId, LoteId, Tipo, Operacion uniqueidentifier, MovimientoId NULL, Cuenta, Anio, Mes,
                   Huella, SolicitudJson, Estado, Resultado, Error, ActualizadoUtc)
BK_BandejaItemMov (ItemId, MovimientoId, Activo)        -- índice único filtrado: un movimiento activo una sola vez
BK_BandejaEvento  (EventoId, ItemId, Usuario, FechaUtc, Accion, Detalle)   -- solo inserciones
```

`Tipo`: Vincular, Reconocer, Cobranza, Gastos. `Estado`: Aprobado → Grabando → Grabado | Fallido | Obsoleto.

### Flujo

1. **Aprobar**: el servidor vuelve a simular con las correcciones recibidas. No confía en importes ni propuestas
   del navegador. Guarda por ítem la `Operacion` y la solicitud **exacta** (incluida la fecha y el talonario).
2. **Grabar**: un ítem por transacción serializable; uno fallido no detiene a los demás. Antes de grabar se
   revalida: huella del movimiento, que siga pendiente y el saldo actual. Lo hacen los servicios existentes dentro
   de la misma transacción; si no cumple, el ítem pasa a `Obsoleto` y se vuelve a simular.
3. **Reintentar**: se reenvía la misma `Operacion` y el mismo `SolicitudJson`. Nunca se arma una solicitud nueva
   para un ítem ya aprobado.

| Tipo | Servicio | Qué impide duplicar |
|---|---|---|
| Cobranza | `CobranzasService.CobrarAsync` | `ALFACORE_COBRANZA_OPERACION` (misma operación devuelve el mismo recibo; un movimiento no se cobra dos veces) |
| Vincular | `ConciliarAsync` | `BK_Conciliacion.Operacion` |
| Reconocer | `ReconocerCobroAsync` | `BK_CobroExistente` (un recibo, un movimiento) |
| Gastos | `GenerarGastosAsync` | `BK_AsientoGastos.Operacion` y el estado `Registrado` de los movimientos |

El estado del ítem y la registración deben confirmarse **en la misma transacción** (variantes
`...EnTransaccionAsync`, ya existentes), para que un corte no deje el recibo grabado y el ítem «pendiente».

### Trabajo que falta antes de grabar

- **Gastos por cuenta y mes**: `GenerarGastosAsync` hoy trabaja por importación. Hace falta una variante que
  reciba los ids de movimientos, porque un mes suele venir repartido en varios extractos.
- **Cliente corregido**: `CobrarAsync` exige que el cliente del movimiento coincida con el de la factura; antes de
  cobrar hay que persistirlo con «Asignar cliente».
- **Reconocer sin vincular**: los recibos cargados fuera de la cuenta bancaria van por `ReconocerCobroAsync`.
- **Permisos**: clave propia para aprobar, separada de la de consultar.
- **Historial**: pantalla de lotes con usuario, fecha, resultado por ítem y enlace al comprobante.
- La tarea automática queda fuera de ambas etapas.
