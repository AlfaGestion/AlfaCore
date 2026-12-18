# Movimientos de caja y bancos (AlfaCore)

Port de **CyB.exe** (Alfa Gestión, opción D7501 «Movimientos de Caja y Banco») a `/caja-bancos/movimientos`, menú web `D75-MOVCAJA`.

## Qué graba

Como el legacy, solo `MV_ASIENTOS` (sin cabecera): por cada renglón cargado, dos renglones de asiento (D y H) en un único asiento.

| Operación | Clave TC (TA_CONFIGURACION) | Debe | Haber |
|---|---|---|---|
| Ingreso de caja | EQU_CYB_DebitoCaja | medio | imputación |
| Egreso de caja | EQU_CYB_CreditoCaja | imputación | medio |
| Depósito de cheques | EQU_CYB_DepositoCheque | banco | cartera (CH) |
| Ingreso de banco | EQU_CYB_DebitoBanco | banco | imputación |
| Egreso de banco | EQU_CYB_CreditoBanco | imputación | banco |
| Emisión de cheques | EQU_CYB_EmisionCheque | imputación | banco (ChPropio=1) |

- Numeración: talonario contable de `V_TA_CPTE` (el de la unidad, si no el general) + `V_MV_CTROL_CPTE`; letra X.
- `TIPO_REG` = subdiario del TC (`MA_SUBDIARIOSCOMPROBANTES`); número de asiento MAX+1 por PERIODO+MES+TIPO_REG (`NumeracionAsiento`).
- Cheques: `IdBanco`, `NroComprobanteBancario` «serie-número», `Clearing`, `VENCIMIENTO`, `CuentaOrigen`/`CuentaDestino`. El depósito lleva el cheque en los dos renglones. `ChPropio` solo en la emisión (el legacy marcaba algunos de terceros y eso los escondía de la orden de pago web).
- Centros de costo (`MV_ASIENTOSCCOSTO`) solo en el renglón de la imputación. Moneda extranjera: cantidad × cotización.
- `V_MV_CPTEACCIONES` 'A'/'B' y `ALFACORE_CAJA_MOV_OPERACION` (idempotencia por `Operacion`).

## Controles (además del legacy)

Fecha (ejercicio abierto, FECHAOPERDESDE/HASTA, CIERRECAJA, libro rubricado — los de `AsientosService`), caja cerrada (`V_MV_CierreCaja`), período conciliado (`VT_CUENTAS_CONC`), cheque de terceros que ya está en cartera, cheque propio dentro de una chequera de la cuenta y no emitido (`V_ChequesFirmados`).

## Anular

Borra el asiento. Bloqueado si es de otro proceso (Tc/Cpte origen), está conciliado, tiene IVA, agrupa comprobantes o cajas, un cheque de terceros ya salió de la cartera (`ValidarChequesSinSalidaAsync`) o el cheque propio está conciliado. No hay modificar: anular y volver a cargar.

## Pendiente (fase 2)

Impresión del comprobante, transferencias entre cajas (CyBTrans), escaneo de cheques. La impresión de cheques no se porta: ya no se usa.

## Pruebas

`tests/AlfaCore.Tests/CajaMovimientosTests.cs`: renglones por operación (puro) y una prueba SQL con `CAJA_MOV_TEST_SQL` que graba y anula las operaciones en una base de pruebas.
