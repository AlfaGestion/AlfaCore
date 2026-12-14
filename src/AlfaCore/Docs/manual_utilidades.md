# Utilidades y configuración

Utilidades reúne la configuración general del sistema y herramientas: Configuración General, Portal web, Diseñador de comprobantes, Diseñador de Consultas, Fechas de cierre, Estudio contable y Actualizaciones. Fechas de cierre y Estudio contable están explicados en el manual de Gestión contable; el Diseñador de Consultas tiene su propio manual.

## Dónde está cada configuración

- Lo de la **empresa** (datos, logo, correo saliente) está en **Utilidades → Configuración → Configuración General**.
- Lo de **cada módulo** está en la pestaña **Configuración** de ese módulo: Ventas, Artículos, Gestión contable, Conversaciones, Cotizaciones, Catálogos, etc.
- El **engranaje** de la barra superior es un buscador de todas las configuraciones: escribí lo que buscás (por ejemplo «certificado», «horario», «logo») y te lleva a la pantalla correcta. Solo muestra lo que tu usuario puede abrir.

## Datos de la empresa

En **Configuración General → Empresa** cargá **Razón Social**, domicilio, **Teléfonos**, **Condición de IVA**, **CUIT**, **Nro. Ing. Brutos**, **Fecha inicio de actividades**, el **Punto de venta principal** y la **Unidad de negocio**. Se usan en comprobantes, reportes y el portal. Pulsá [[bi:floppy]] **Guardar**; [[bi:x-lg]] **Cancelar** vuelve a lo grabado.

## Logo y estilo

En **Configuración General → Logo y Estilo** subí el **Logo de la empresa**. Indicá si se incluye en la impresión de comprobantes (**Incluir logo en la impresión de comprobantes**) y su **Ubicación**. [[bi:trash]] **Quitar** borra el logo. Pulsá [[bi:floppy]] **Guardar**.

## Correo saliente

En **Configuración General → Email** se configura la cuenta desde la que el sistema envía emails (comprobantes, órdenes de pago, reclamos, cierres de caja): **Servidor SMTP**, **Puerto**, **Cuenta**, **Contraseña** y si usa conexión segura (SSL). Pulsá [[bi:floppy]] **Guardar**.

## Portal web

En **Utilidades → Configuración → Configuración Web / Portal** se define cómo se presenta la empresa en el portal de autogestión de clientes: **Nombre de empresa**, **Dirección**, **Número**, **Teléfono**, **Email**, **Sitio web** (con https://) y el **Logo** (PNG, JPG, WEBP o GIF). La [[bi:eye]] **Vista previa** muestra cómo queda. Pulsá [[bi:floppy]] **Guardar**.

En **Email para avisos de nuevos pedidos** poné a quién avisar cada vez que un cliente confirma un pedido en el portal (se pueden poner varios, separados por coma). Si queda vacío, no se manda el aviso.

## Diseñador de comprobantes

En **Utilidades → Diseñador de comprobantes** se diseña cómo se imprimen facturas, remitos, recibos y otros documentos. Elegí el documento, usá [[bi:plus-lg]] **Nueva** (arriba a la izquierda) para crear un diseño o [[bi:shield-lock]] **Editar original** para partir del estándar, ubicá los campos y pulsá [[bi:floppy]] **Guardar**. En **Configuración** del diseñador se define el **Tema general** (tipografías y colores).

## Actualizaciones

En **Utilidades → Actualizaciones** se ve el estado de las actualizaciones de la base de datos: los **Scripts disponibles**, cuáles faltan aplicar y el [[bi:clock-history]] **Historial**. [[bi:play-circle]] **Ejecutar pendientes** aplica los que faltan; [[bi:arrow-clockwise]] **Recargar** vuelve a leer el estado. Normalmente las actualizaciones se aplican solas al iniciar el sistema; esta pantalla es para revisar o forzar. Si algo falla, se muestra el motivo y queda registrado.
