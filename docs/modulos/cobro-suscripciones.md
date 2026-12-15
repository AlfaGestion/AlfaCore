# Cobro de suscripciones por adelantado con Mercado Pago

Aplica solo a los planes marcados **"Cobro por adelantado, con aviso por mail y link de pago"**
(`/admin/modulos/{id}/planes`). El resto de los planes se cobra como siempre.

## Circuito

1. Se contrata el plan. El primer cargo sale en la hora siguiente (o al terminar los días de prueba).
2. El mail con el botón de pago va al **mail de facturación**, que se carga al contratar el plan
   (se cambia en "Cambiar plan" eligiendo el mismo plan). Sin cargar, va a un solo usuario del cliente.
3. El cargo vence al día siguiente; con **días de gracia** hay un segundo aviso antes de suspender.
4. Al pagar, Mercado Pago avisa, AlfaCore consulta el pago, cancela el cargo, programa el próximo
   y reactiva el módulo.
5. Sin pago al terminar la gracia, el módulo se suspende (el conector IA deja de responder).

Cargar al menos 5 días de gracia en el plan: con 0, se suspende al día siguiente y no hay segundo aviso.

## Puesta en marcha

1. Correr en ALFA_CENTRAL `2026-12-14-002__alfa_central_cobro_mercadopago.sql` y
   `2026-12-14-003__alfa_central_mail_facturacion.sql` (en `docs/base-datos/sql-referencia/`).
2. En el `appsettings.json` del servidor (no va al repo; la actualización lo preserva):

```json
"Billing": {
  "MercadoPagoAccessToken": "",
  "UrlPublica": "https://DIRECCION-PUBLICA-DE-ALFACORE",
  "ClaveEnlaces": "",
  "DatosTransferencia": "Alias: ...  -  Titular: ..."
}
```

- `MercadoPagoAccessToken`: credencial de producción de la aplicación de Mercado Pago de ALFA NET.
- `ClaveEnlaces`: texto largo al azar para firmar los links. Si falta, se usa la credencial de
  Mercado Pago (cambiarla invalida los links ya enviados).
- El mail sale con `RegistroPublico:Email*`.
3. Publicar AlfaCore y marcar la opción en cada plan **antes** de contratarlo. Un contrato ya
   hecho conserva su fecha de cobro: volver a contratar el plan para que se cobre ya.

## Qué revisar

- Un pago menor al cargo, o de un cargo ya pagado o anulado, se registra con una observación y
  no cancela nada: mirarlo en `/admin` → Pagos. No hay devoluciones automáticas.
- Las transferencias se siguen registrando a mano.
- No emite la factura electrónica.
- Errores en `AUX_ERR`, módulo `CobroSuscripciones` o `Billing`.
