# Ventana de consulta (artículos, clientes y proveedores)

Pedido de Alberto (video del 18/12/2026): un buscador de artículos que funcione como el de Alfa Gestión, para que los
clientes que ya lo usan sepan usar AlfaCore. Implementado el 18/12/2026 en Ventas → Carga de comprobantes y en
Compras → Carga de comprobantes.

## Qué reproduce de Alfa Gestión

Referencia: `NMC_CONT\Lib_FrmCons3.frm` (la grilla), `CFGConsNTW.frm` (Configuración de consultas) y `ConsultaLike` en
`ModGlobal.bas` (cómo la llama `V_mv_vta.frm`, proyecto `V_MV_VENTAS.vbp`).

| Alfa Gestión | AlfaCore |
|---|---|
| F5 en el campo abre la consulta de lo que corresponde (en Cuenta, clientes; en Artículos, artículos) | **F4** (F5 recarga el navegador y F2 es Grabar en Alfa y editar en Windows). En Cliente/Proveedor abre clientes/proveedores; en el resto, artículos. F5 también, para que no recargue |
| Lo escrito en el campo es el primer filtro | Igual: el código que no es exacto (Tab o Enter) abre la consulta con ese texto |
| Columnas configurables (archivo `CONSULTAS.NTW` en la carpeta del programa) | Columnas configurables por base en `TA_CONFIGURACION` `CONSULTA-<TIPO>-COLUMNAS` (grupo CONSULTAS). Por defecto, las de Alfa |
| Un buscador arriba de cada columna: escribir ubica la fila; F5 agrega el filtro | Igual, con **F4 o Enter** (y F5). Cada filtro queda como etiqueta con X (en Alfa no se podía sacar uno solo) |
| Filtros que se suman ("búsqueda sobre búsqueda") | Igual |
| "Nueva búsqueda" vuelve a la consulta inicial | Igual |
| `UsaConsultaLIKE = SI`: contiene, los espacios son comodín; si no, empieza con y el `*` es comodín | Igual, misma clave |
| `TopConsArt` (1000 por defecto) | Igual, misma clave |
| Escribir sobre la grilla sigue en el último buscador | Igual |
| ↑ ↓ RePág AvPág, Enter o doble clic eligen, clic en el encabezado ordena (fechas como fechas) | Igual |
| Anchos ajustados se recuerdan (`CONSULTASLEN.NTW`) | Arrastrando el borde del encabezado; se graban solo si lo hace un administrador (valen para toda la base) |
| Colores por stock contra el punto de pedido | Rojo sin stock, amarillo debajo del punto de pedido, verde con stock. Un artículo sin movimientos tiene stock 0 |
| Clientes: sin dados de baja; bloqueados se ven pero al elegirlos avisa "La cuenta X se encuentra BLOQUEADA" | Igual, en la consulta y en la lista rápida del campo Cliente |
| Usuario con vendedor (`TA_USUARIOS.IdVendedor`): solo sus clientes | Igual, en la consulta y en la lista rápida |

Moverse en la línea de artículo: **Tab** como en Windows (pedido de Alberto); Enter también sirve. Código → Tab → Cantidad
→ Tab → Precio/Costo → Tab agrega la línea.

**F2 graba**, como en Alfa Gestión: hace lo mismo que el botón principal, con sus mismas confirmaciones. En Ventas, sin
validar todavía valida y ya validado emite o graba; en Compras abre la confirmación de "Registrar compra (F2)". Si el
botón está deshabilitado, F2 no hace nada.

## Configurar

Botón **Configurar** dentro de la ventana, solo para administradores (`TA_USUARIOS.AdminCentral`, la misma regla que la
configuración de la carga de comprobantes). Se eligen campos de la vista (`V_MA_ARTICULOS`, `VT_CLIENTES`,
`VT_PROVEEDORES`), el orden y el ancho. "Volver a las de Alfa Gestión" deja la clave vacía (= columnas por defecto).
Solo se aceptan columnas que existen en la vista: un nombre configurado nunca llega como SQL.

## Compras

Misma ventana para artículos y proveedores (F4 en Proveedor). Lo elegido se resuelve como un código exacto
(`ResolverCodigoArticuloAsync`: costo del proveedor, IVA, cuenta, artículos especiales) y desde un renglón leído por la IA
se asigna a ese renglón. El stock lo da `IVentanaConsultaService.GetStockAsync`, sin depender del permiso de Ventas.

## Código

- `Services/VentanaConsultaSql.cs`: armado de la consulta y reglas (sin base de datos; `VentanaConsultaSqlTests`).
- `Services/VentanaConsultaService.cs` (`IVentanaConsultaService`): configuración, campos, búsqueda, vendedor del usuario.
- `Components/Shared/VentanaConsulta.razor` (+ `.css`) y `wwwroot/js/ventana-consulta.js`.
- `Models/VentanaConsultaModels.cs`.
- `ConfiguracionSql.LeerLargoAsync` / `GrabarLargoAsync`: valores de más de 150 caracteres en `ValorAux`.
- No confundir con el Diseñador de Consultas (`IConsultasService`, `ConsultasModels`).

## Pendiente

- **DescRubro**: Alfa la arma con un join a rubros; en bases cuya `V_MA_ARTICULOS` no la tiene, no aparece.
- Otras pantallas que todavía usan F5 (Stock, Punto de venta) y el buscador viejo `ArticuloStockBuscadorDialog`.
- No verificado en celular.
