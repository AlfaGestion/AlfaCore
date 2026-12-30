# Interface_Art (VB6) → AlfaCore `/costos`: equivalencias

Fuente: `NMC_CONT\Interface_Art.vbp` (`FrmSincronizar.frm`, `FrmAsistenteImportarPrecios.frm`, `ModAsistBorrador.bas`).
Estado: lectura del código hecha (fase 0). Falta validar contra la base real (FERNANDEZF2, solo lectura).
Las referencias FS:/FA: son líneas de `FrmSincronizar.frm` / `FrmAsistenteImportarPrecios.frm`.

## Modos del legacy
- Manual (`Cmdiniciar_Click`, FS:4158), asistente (FA, paso 1 archivo / 2 preproceso / 3 grilla) y silencioso (`SincronizarListaSilenciosa`, FS:4087, por tarea programada).

## Tablas
| Tabla | Uso |
|---|---|
| `V_TA_INTERODBC` | Config de cada lista (clave `Proveedor`): Tabla (archivo), Hoja, Sentencia, CuentaProveedor, SoloAlta, SoloModificacion, GeneraListaC/V, CamposClave, PreProceso, PreProcesoGeneraArchivo, UltimoHashProcesado y resultados (FHACTUALIZACION, Altas, Actualizados, SinCambios, Errores). Tiene columnas de credenciales del origen: NO copiarlas. |
| `TA_CONFIGURACION` (Cfg) | PIVA, MaestroArticuloConIVA, ClasePrecioVenta, ClaveCodigoBarra, ClasePrecioListaProv (0=costo, N=precioN), NoRemplazarPolitica, PreciosSinUnidad_<lista>, TxtDescuento_<lista>, ProveedoresAsociados_<cuenta> |
| `V_MA_ARTICULOS` | Maestro: COSTO, PRECIO1-8, IMPUESTOS, TASAIVA, UTILIDAD, rubro/marca/familia, CUENTAPROVEEDOR, CODIGOARTPROVEEDOR, CODIGOBARRA, PRESENTACION (=lista), Dto1-9, Rec1-3, FHULTIMOCOSTO, DESDETRIGGER |
| `V_MA_PRECIOS` / `V_MA_PRECIOSCAB` / `MA_CUENTASADIC` | Listas C/V por artículo, cabecera de lista, lista del proveedor |
| `MV_TRANSMISIONES` | Un número por corrida (Tipo 'P'), ANULADO, observaciones |
| `V_MV_PreciosProvHis` | Historial de precio de proveedor (Tipo A/M) |
| `V_MV_PreciosSnapshot` | Foto previa por transmisión (IdLista='' = maestro) para anular exacto |
| `V_MV_AsistPreciosBorrador(+Det)`, `IA_ProveedorArticuloUdsXBl` | Borradores del asistente, bultos recordados |
| `TA_TAREAS_AUTOMATICAS` | Programación (`INTERFACE_ART_SYNC_<LISTA>`) |

## Algoritmo (Cmdiniciar_Click, FS:4158-5600)
1. Lee Cfg; clase de precio proveedor = `costo` o `precioN`.
2. Número de transmisión + asegura tabla de snapshot.
3. Por cada lista tildada: carga config, valida, preproceso (script; .xlsx sin script usa conversor), abre el origen y recorre filas.
4. Mapeo por alias `ART_*`: CODIGO, CODIGOPROV (limpia, 25 car.), CODIGODEBARRA, LINEA/RUBRO/MARCA/FAMILIA1-6 (se dan de alta por descripción), UNIDADMEDIDA, PRECIOPROV (aplica `TxtDescuento_<lista>` y PrecioPor), PRECIO1-8, IMPUESTOS, TASAIVA, ART_MONEDA, ART_UTILIDAD, SEXO/TALLE/COLOR.
5. Matching (FS:4873-4990): por IDARTICULO; por barra; por clave Marca/Rubro con CODIGOARTPROVEEDOR + PRESENTACION=lista + descripción; luego proveedores asociados (no roba titularidad); en solo-update con lista de compra, por `IDARTICULOPROVEEDOR` en V_MA_PRECIOS.
6. Alta (FS:5035-5144) si no es SoloModificacion: ID = máximo + 1, política de lista o familia, INSERT en V_MA_ARTICULOS (+ V_MA_PRECIOS si hay listas C/V), historial 'A'.
7. Modificación (FS:5145-5360): snapshot previo, política (lista > familia > artículo, o conservar), campos vacíos conservan lo actual; costo solo si difiere más de 0,01; PRECIO1-8/IMPUESTOS solo si vinieron informados (-1 = no informado); historial; upsert de listas C/V; utilidad → precio de venta (con IVA si MaestroArticuloConIVA); insumos; `CorrigeCosto` (FS:1875) en retail (Dto/Rec) y MKUP (FS:1993).
8. Cierra la transmisión y guarda contadores en `V_TA_INTERODBC`.

## Anular (FS:2836-3050)
Con snapshot: restaura maestro y V_MA_PRECIOS con DESDETRIGGER=1; sin snapshot reconstruye desde historial (ventana 6 h). Las altas se borran.

## Puntos delicados a respetar al portar
- `DESDETRIGGER` 0/1 controla triggers de recálculo; el anular lo usa en 1.
- Matching con descripción exacta puede pisar precios de otro proveedor.
- Número de transmisión y de artículo nuevo son MAX+1 sin lock (en la web: tomar el número dentro de la transacción).
- IDs de 25 caracteres con relleno (`CodigoPk.Format`).
- Descuento de lista y PrecioPor se aplican antes de la conversión de unidad: el orden importa.
- Hardcodes del legacy que NO se portan (casos de clientes puntuales en FS:~3343 y ~4651).

## Qué existe ya en AlfaCore (`CostosService`)
Solo costo de artículos existentes (match por código de proveedor / descripción), revisión, aplicar y deshacer. Reutilizable: `CompraCargaService.Costos.cs` (costo, lista de compra, MKUP) y `ArticulosService.PropagarCostosAsync` (cascada de fórmulas).

## Fases
1. Formatos (.xls) y mapeo manual de columnas guardado en el perfil.
2. Cruce completo (código proveedor, barra, asociados, IDARTICULO; SoloAlta/SoloModificacion; vista previa modifica/alta/sin cambios).
3. Aplicar como el legacy (altas, descuentos, clases de precio, utilidad, listas, snapshot y anular), transaccional.
4. (Después) bultos/talle/color/insumos. 5. (Después) job programado, borradores, IA.
