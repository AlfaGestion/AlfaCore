# Contabilidad

Las pantallas de **Gestión Contable** consultan la base activa. Los reportes no modifican asientos: solo los muestran y los exportan. La única pantalla que graba es **Asientos**, y solo si tu usuario tiene permiso.

## Cómo usar los reportes contables

**Libro diario**, **Subdiarios**, **Mayor**, **Sumas y saldos** y **Balance general** se usan de la misma forma:

1. Abrí el embudo de la barra superior. A la izquierda está la columna **Período** y a la derecha, **Opciones**.
2. En **Período** elegí un rango rápido (por ejemplo **Mes anterior** o **Trimestre actual**) o escribí **Desde** y **Hasta**. Al hacer clic en una fecha se abre el calendario. El rango elegido queda marcado en azul.
3. **Ejercicio** carga las fechas de ese ejercicio contable. Si elegís un rango rápido, el ejercicio se ajusta solo al que contiene la fecha Hasta.
4. En **Opciones** elegí la unidad de negocio y, según el reporte, subdiario, cuenta o casillas.
5. Pulsá **Aplicar** o **Generar**. Mientras no generes, los resultados que ves siguen siendo los del filtro anterior.

El chip del buscador resume el período aplicado, por ejemplo «Año actual» o «01/10/2026 a 31/10/2026».

**PDF** y [[bi:file-earmark-excel]] **Excel** se habilitan cuando hay resultados y exportan exactamente lo generado. **Incluir proformas** aparece solo si tu usuario puede ver proformas.

En cada movimiento que tiene comprobante aparece **Ver**. Abre el detalle del comprobante encima del reporte. Al cerrarlo seguís en el mismo lugar, con los mismos filtros.

## Plan de cuentas

Es la lista ordenada de las cuentas de la contabilidad. Los **títulos** agrupan cuentas (por ejemplo, Activo → Disponibilidades → Caja); en las cuentas **imputables** se registran los movimientos.

- Arriba se ve cuántas cuentas, títulos, imputables y cajas o bancos tiene el plan.
- Al entrar, el plan se muestra resumido hasta los rubros. Tocá un grupo (o su flecha) para abrirlo o cerrarlo; al lado del grupo cerrado se ve cuántas cuentas tiene. [[bi:arrows-expand]] **Expandir todo** y [[bi:arrows-collapse]] **Contraer todo** abren o cierran todos los grupos.
- La columna **Tipo** indica con una etiqueta si es Título, Imputable, Caja/Banco, Cliente o Proveedor, y si está dada de baja.
- **Tocá una cuenta imputable para abrir su Mayor** con el ejercicio actual.
- Escribí parte del código o de la descripción en el buscador: la lista se filtra mientras escribís, sin pulsar Enter. Por ejemplo, «caja» muestra las cuentas de caja y los títulos que las agrupan, con todo abierto. La **X** borra la búsqueda.
- En el embudo, **Opciones del plan** permite incluir las cuentas de clientes y proveedores y las dadas de baja. El chip indica qué incluye: «Cuentas activas», «Con clientes y proveedores», «Con dadas de baja» o «Con terceros y bajas».

[[bi:file-earmark-excel]] **Excel** y **PDF** respetan la búsqueda y las opciones aplicadas.

## Libro diario

Lista los asientos del período en orden cronológico. Cada asiento empieza con una fila de encabezado: fecha, número de asiento y comprobante de origen, con su botón **Ver**. Debajo están sus renglones: cuenta, descripción, detalle, debe y haber.

- Las tarjetas superiores muestran la cantidad de asientos y los totales del debe y del haber. Si no son iguales, se indica la **Diferencia**.
- En **Opciones → Subdiario** elegí **Todos los asientos** o **Diario general (sin subdiarios)**.
- La fila **Totales** queda fija al pie de la tabla mientras te desplazás.

Si hay diferencia entre debe y haber, revisá **Sumas y saldos**: ahí se listan los asientos que no balancean.

## Subdiarios

Funciona igual que el Libro diario, pero muestra un solo subdiario por vez (cobranzas, pagos, ventas, compras u otros).

- Elegí el subdiario en **Opciones → Subdiario**. Al entrar se usa el primero disponible.
- **Resumido: totales por cuenta** reemplaza el detalle de asientos por un total por cuenta.

## Mayor de cuentas

Muestra los movimientos de una cuenta con su saldo acumulado.

1. Al entrar se listan las cuentas con saldo o movimientos del período, con su debe, haber y saldo. Las de clientes y proveedores aparecen agrupadas por rubro.
2. Escribí en el buscador de arriba parte del código o del nombre (por ejemplo «caja»): la lista se filtra mientras escribís. Si queda una sola cuenta, Enter la abre.
3. Tocá una cuenta para ver su mayor. Si tocás un grupo de clientes o proveedores, se ve el mayor de todas sus cuentas juntas.
4. **Cuentas**, arriba a la izquierda, vuelve a la lista. Escribir de nuevo en el buscador también vuelve a la lista.

El chip del buscador muestra la cuenta y el período, por ejemplo «111010001 · Año actual». En el embudo podés cambiar el período y, en **Opciones**, elegir un rango de cuentas con **Cuenta** y **Hasta la cuenta**.

Cada cuenta empieza con su **saldo anterior** (movimientos del ejercicio anteriores a la fecha Desde, incluida la apertura). Después siguen los movimientos con su comprobante y **Ver**, y al final el total de la cuenta. Un saldo positivo es deudor y uno negativo, acreedor.

## Sumas y saldos

Muestra, para cada cuenta, saldo anterior, debe y haber del período y saldo final.

- **Agrupar clientes y proveedores** junta todas las cuentas de terceros en una sola fila por rubro.
- **Mostrar títulos** agrega las filas de títulos con sus totales.
- **Cuentas sin movimientos** incluye cuentas que no tuvieron movimientos en el período.
- Tocá una cuenta para abrir su **Mayor** con el mismo período.

Si el período tiene asientos que no balancean, aparece un aviso amarillo con la diferencia total. Tocalo para ver cuáles son, identificados por asiento, subdiario y comprobante. El legacy puede reutilizar el mismo número de asiento para distintos comprobantes: cada uno se controla por separado, sin atribuir a uno la diferencia de otro.

Las diferencias chicas suelen ser redondeos (por ejemplo, compras importadas de ARCA donde neto + IVA difiere del total en un centavo). Si tu usuario puede modificar asientos, dentro del aviso aparece **Ajustar redondeos**: agrega a cada asiento con diferencia de hasta la tolerancia configurada (*ToleranciaRedondeo*, por defecto $ 1) una línea por la diferencia en la cuenta de redondeo (*CuentaRedondeoAsientos* o, si no está, *CompraCuentaRedondeo*), con el detalle «Ajuste redondeo». Las diferencias mayores no se tocan: hay que revisar el comprobante. Tampoco se modifican asientos fuera de la fecha operativa ni de meses con el libro diario emitido.

## Balance general

Muestra los saldos acumulados del ejercicio, con la apertura incluida, hasta una fecha.

- En **Fecha de corte → Saldos al** elegí la fecha. El ejercicio se toma de esa fecha.
- **Detalle hasta el nivel** limita cuántos niveles del plan se muestran.
- **Comparativo con el ejercicio anterior** agrega una columna con el saldo a la misma fecha del ejercicio anterior.

Si los saldos no suman cero, el sistema avisa la diferencia: hay asientos desbalanceados. El detalle está en **Sumas y saldos**.

## Asientos

Permite consultar asientos y, con permiso, cargar o modificar asientos manuales.

**Buscar**

- Al entrar se ven los últimos asientos cargados, sin filtro de período.
- Escribí en la barra superior un número de asiento (por ejemplo 10-25), un comprobante, un detalle, una cuenta o un usuario y pulsá Enter. Para búsquedas por texto conviene elegir antes un período: sin período se busca en toda la historia y puede demorar.
- En el embudo, columna **Período**: al tocar un rango rápido la lista se actualiza enseguida. Si escribís las fechas a mano, pulsá **Aplicar**.
- Columna **Mostrar**: **Todos**, **Solo asientos manuales** o **Solo de comprobantes** (compras, ventas, cobranzas, pagos). En **Otros filtros** podés elegir la **Unidad** y **Con la cuenta**.
- Los filtros elegidos se ven como chips en el buscador; la **x** de un chip lo quita. **Limpiar** vuelve a los últimos asientos.

**Abrir y modificar**

- Hacé clic en un asiento para abrirlo. Arriba aparecen [[bi:check2]] **Grabar**, [[bi:trash]] **Anular**, [[bi:bookmark-plus]] **Guardar como modelo**, [[bi:shield-check]] **Controlar con ARCA** y **Volver** (o [[bi:x-lg]] **Cancelar** si hiciste cambios).
- [[bi:plus-lg]] **Nuevo asiento** solo se habilita si tu usuario puede cargar asientos.
- Muchos asientos se abren en **solo lectura** y la pantalla dice por qué. Por ejemplo: es de un comprobante del libro de IVA, es un asiento resumen o de cierre de ejercicio, tiene movimientos conciliados con el banco, o lo generó otro módulo (cobranzas, pagos, sueldos). En esos casos se corrige desde el comprobante o módulo de origen.
- En los asientos generados por comprobantes, **Ver** abre el comprobante de origen.

**Modelos**

**Guardar como modelo** guarda las cuentas del asiento, con o sin importes, para reutilizarlas. Al cargar un asiento nuevo podés elegir el modelo.

## Retenciones y percepciones

Lista las retenciones y percepciones del período y arma los archivos para presentar.

1. Elegí **Desde** y **Hasta**, o usá **Mes anterior** o **Este mes**.
2. En **Ver** elegí **Sufridas** (las que te practicaron), **Practicadas** (las que practicaste como agente) o **Todas**.
3. Opcional: filtrá por **Unidad**.
4. Tocá [[bi:search]] **Consultar**.

Arriba se resume el importe por impuesto. En la grilla, **Ver** abre el comprobante que originó cada movimiento (por ejemplo, la cobranza donde te retuvieron).

**Archivos para presentar** (sufridas): SIFERE de retenciones y percepciones de IIBB, y F.2002 de retenciones y percepciones de IVA.

**Archivos de agente** (practicadas): SICORE (Ganancias, sujetos retenidos y percepción de IVA), ARBA, ARCIBA y SIRCAR. Salen de las retenciones grabadas en órdenes de pago y de las percepciones del libro de IVA ventas.

Los avisos **Revisar** señalan datos que conviene completar antes de presentar, por ejemplo una cuenta de IIBB sin provincia o una retención sin número de certificado.

[[bi:gear]] **Configurar** abre los códigos que usan los archivos: régimen de ARCA, jurisdicción por defecto y presentación mensual o quincenal.

## Libros de IVA

Entrá en **Ventas → Libro de IVA Ventas** o **Compras → Libro de IVA Compras**.

Al entrar se genera el libro del mes anterior. El chip del buscador muestra el mes y la unidad, por ejemplo «Octubre 2026 · 1».

1. Abrí el embudo de la barra superior.
2. En **Período** tocá uno de los últimos seis meses, o usá **Otro mes**: escribí el mes o usá las flechas para ir al anterior o al siguiente.
3. En **Libro** elegí la **Unidad de negocio (CUIT)**: cada CUIT presenta su propio libro.

Cada cambio de mes o de unidad genera el libro enseguida. **Generar**, arriba a la izquierda, lo vuelve a consultar con los mismos datos.

Las tarjetas muestran la cantidad de comprobantes, el neto gravado, el IVA y el total. En la grilla, **Ver** abre cada comprobante.

Cuando el libro está presentado, usá **Cerrar ventas hasta** (o compras) para que no se carguen más comprobantes con esas fechas. El aviso indica hasta qué fecha está cerrado.

**PDF** y [[bi:file-earmark-excel]] **Excel** exportan el libro generado. **TXT ARCA** arma el archivo para presentar el libro en ARCA.

## Paquete para el estudio: libros de IVA

En **Contabilidad → Paquete estudio**, elegí el mes y marcá **Libros de IVA ventas y compras por unidad y General**.
El ZIP incluye PDF y Excel en `01_Libros_IVA`: una carpeta **General** con todas las unidades y una carpeta por cada unidad que tenga movimientos en ese libro. Una unidad puede tener ventas y no compras; en ese caso solo se genera su libro de ventas. Los movimientos sin unidad quedan identificados en **Sin_unidad** y también integran el General.

**Libro IVA Digital** genera los TXT para ARCA por CUIT, reuniendo las unidades que comparten el mismo CUIT. Controla documentos y dígito verificador de CUIT, duplicados, numeración, códigos y alícuotas admitidos, consistencia de netos/IVA/tributos con los totales, longitudes y correspondencia entre comprobantes y alícuotas. Los importes se exportan en pesos; al importarlos elegí esa opción en ARCA.

Si hay inconsistencias, no se genera el TXT de ese libro/CUIT. En `02_Libro_IVA_Digital` se incluye un informe **Validacion** con las observaciones y el `LEEME.txt` resume el problema. Los PDF y Excel siguen disponibles para revisar. Corregí los datos o la configuración de origen y generá nuevamente el paquete.

Los importes de cada comprobante se redondean a centavos antes de sumar, para que el General coincida con las unidades y el detalle. La contabilidad conserva sus cuatro decimales originales.

Estos controles son locales: no confirman la existencia de un CUIT en el padrón, ni comprueban presentaciones de otros períodos. La aceptación definitiva corresponde a la importación y validación en ARCA.

### Revisión previa y Control ARCA

El paquete muestra el estado de compras contra **Mis Comprobantes Recibidos** y ventas contra **Mis Comprobantes Emitidos**, por mes y CUIT. Si existe un archivo descargado o subido a Control ARCA, vuelve a compararlo con la base actual. La fecha del archivo queda visible: confirmar contra ese archivo no garantiza que ARCA no haya incorporado nuevos comprobantes después.

Cuando no está el archivo, propone **Validar en Control ARCA**, conservando el mes y el tipo. Allí podés subir un Excel/CSV o usar **Descargar y comparar**. Los controles manuales quedan en el historial y sus archivos mensuales identificados por CUIT se conservan para volver a comparar. [[bi:arrow-left]] **Volver al paquete** permite revisar nuevamente antes de generar. Un control histórico sin su archivo se muestra como pendiente de actualización, no como validación vigente.

**Duplicados y diferencias** muestra primero posibles repeticiones y descuadres, con comprobante, cuenta, CUIT e importes. **Revisar asiento** abre la búsqueda del comprobante para revisar también las otras cuentas. Las correcciones usan las opciones existentes y los permisos del usuario; los comprobantes que no admitan edición contable deben corregirse en su módulo de origen. Para ver documentos inválidos y demás observaciones elegí **Todas las observaciones** o **Datos fiscales**.

La carpeta `00_Revision` del ZIP conserva el estado de controles y el CSV completo de observaciones. Los controles pendientes se advierten sin impedir descargar los libros.

Desde el portal del estudio, el botón **Paquete estudio** de cada empresa lleva directamente al mes seleccionado. Está incluido en los perfiles Consulta y Completo.

### Compras con el mismo número y distintas cuentas

El botón **Ver** del libro de IVA abre la compra de la cuenta indicada en esa fila. El detalle, los artículos, las aplicaciones y las acciones respetan esa cuenta; el asiento muestra todas sus líneas, sin mezclar otro proveedor con el mismo número de comprobante.

Al importar Mis Comprobantes Recibidos, AlfaCore controla tipo, punto de venta, número, letra y CUIT del emisor en las compras y asientos existentes, aunque estén en Proveedores varios u otra cuenta. Se usa el CUIT guardado en el movimiento; si no está informado, se consulta el del proveedor. El control se repite dentro de la transacción antes de grabar. Si ya existe, indica la cuenta y no lo vuelve a importar ni crea una cuenta nueva por ese comprobante. Dos proveedores con distintos CUIT pueden tener el mismo número de factura.

Los duplicados anteriores no se eliminan automáticamente: revisalos en su módulo de origen y resolvelos con las opciones y permisos correspondientes.

## Posición de IVA

En **Gestión contable → Posición de IVA** se compara el IVA débito (ventas) con el IVA crédito (compras) del período elegido en la barra superior. Muestra **IVA Débito vs. Crédito por mes**, el **Saldo IVA de los últimos 12 meses**, el **Detalle por concepto** y el resumen por alícuota de ventas y de compras. Es una consulta: no genera asientos ni presentaciones.

## Control contra ARCA

En **Gestión contable → Control ARCA** se controla lo cargado en el sistema contra **Mis Comprobantes** de ARCA (emitidos o recibidos).

1. Elegí si controlás ventas (emitidos) o compras (recibidos), el mes y la **Unidad de negocio**.
2. Subí el Excel o CSV descargado de ARCA, o usá la descarga automática si está configurada ([[bi:gear]] **Configurar descarga**: CUIT de ingreso, clave fiscal y CUIT representado; la clave queda guardada protegida).
3. El sistema marca qué comprobantes coinciden, cuáles faltan en el sistema y cuáles tienen diferencias. Si todo coincide, lo informa.
4. Los comprobantes que faltan se pueden importar, tanto compras como ventas; para proveedores nuevos se usa la **Condición de compra** elegida. Domicilio, localidad, provincia, código postal, teléfono, tipo de documento, condición de compra o venta y vendedor (en ventas) se toman de la ficha del proveedor o cliente, porque ARCA no los informa.
5. La cuenta de compras o ventas del asiento sale, en este orden: la **cuenta de la ficha** del proveedor o cliente; si no tiene, la de su **motivo de compra o venta**; y si tampoco, la **elegida en la importación**. Antes de importar, cada comprobante muestra la cuenta y de dónde sale, y el resultado lo repite.
6. ARCA informa un solo importe de **Otros tributos**. Para cada comprobante que lo tenga, indicá mirando la factura cuánto es **percepción de IVA** y cuánto **de Ingresos Brutos** (o usá **Todo IVA**, **Todo IIBB** o **No es percepción**). El resto va al costo como no gravado. Los que queden sin indicar no se importan.

   Para no hacerlo a mano, en ese mismo cuadro podés subir los archivos de percepciones (uno o varios, Excel o CSV):
   - **Mis Retenciones** (ARCA, impuestos 216 y 767, percepciones): trae las percepciones de **IVA**.
   - **Percepciones de ARBA** del mismo CUIT: trae las de **Ingresos Brutos** de provincia de Buenos Aires.

   Se completan solos los comprobantes en los que lo informado coincide con los Otros tributos. Si es menos, se muestra cuánto falta y podés **usar lo informado (el resto al costo)**; si es más, se avisa y no se completa nada. Lo que escribiste a mano no se pisa. Dónde bajarlos (la pantalla lo explica en **¿De dónde bajo estos archivos?**): Mis Retenciones, en arca.gob.ar con clave fiscal → *Mis Retenciones* → *Nueva consulta* → impuesto IVA y fechas del mes → exportar a CSV; ARBA, en arba.gov.ar con clave CIT → *Ingresos Brutos* → *DDJJ y deducciones* → *Deducciones informadas por los Agentes de Recaudación* → *Consulta y descarga* → período → detalle de percepciones en Excel. Los archivos quedan guardados por CUIT y mes: la próxima vez se aplican solos, y subir uno nuevo agrega lo que falte. Si subiste uno de otro contribuyente, usá **Olvidar lo guardado**. Las percepciones de otras provincias no están en el archivo de ARBA: revisá la factura y cargalas antes de mandar el resto al costo.

Sobre el resultado podés **buscar** (nombre, CUIT, número, importe u observación), filtrar por tipo, letra, fechas y estado, y **ordenar** tocando el título de cada columna. [[bi:x-circle]] **Limpiar** quita la búsqueda y los filtros.

[[bi:clock-history]] **Historial** muestra los controles anteriores. [[bi:file-earmark-excel]] **Excel** descarga el resultado. [[bi:arrow-left]] **Volver al paquete** regresa al Paquete para el estudio si llegaste desde ahí.

## Fechas de cierre

En **Utilidades → Fechas de cierre** se define hasta qué fecha está cerrado cada tipo de movimiento: no se pueden cargar ni modificar movimientos con fecha anterior al cierre (por ejemplo, después de presentar el libro de IVA).

Cambiá las fechas y tocá [[bi:floppy]] **Grabar** (arriba a la izquierda); [[bi:arrow-counterclockwise]] **Deshacer cambios** vuelve a lo grabado. Para volver a habilitar un período ya cerrado usá **Reabrir períodos cerrados**, elegí **Desde** / **Hasta** y confirmá con **Reabrir y grabar**: queda registrado en la auditoría.

## Estudio contable

En **Utilidades → Estudio contable** le das acceso a tu contador para que consulte la empresa desde el portal del estudio.

1. Pulsá [[bi:person-plus]] **Invitar estudio**.
2. Cargá el **Email del contador** y el **Perfil**: **Completo (recomendado)** o **Solo consulta**. Opcionalmente, el **Usuario en la empresa** con el que va a figurar.
3. Tocá [[bi:send]] **Crear invitación**: el contador recibe un enlace para entrar.

**Nuevo enlace** genera una invitación nueva si la anterior venció. **Quitar acceso** le saca el permiso al estudio. Solo quien administra los usuarios de la empresa puede dar o quitar el acceso.

## Configuración contable

En **Gestión contable → Configuración** se definen el plan de cuentas (dígitos, niveles y codificación), los índices de ajuste, los centros de costo y las fechas del ejercicio. Pulsá [[bi:floppy]] **Guardar** para aplicar o [[bi:x-lg]] **Cancelar** para volver a leer lo grabado.
