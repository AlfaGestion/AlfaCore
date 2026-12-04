# Rubros de negocio

Qué tipo de negocio es cada cliente (corralón, kiosco, restaurante...). Es un dato de todo AlfaCore, no de un módulo. Hoy lo usa Consultas con IA para las preguntas sugeridas y el contexto de la IA. Lo administra **solo ALFA NET** (SuperAdmin) en **Administrar → Rubros** (`/admin/rubros`).

## Datos (ALFA_CENTRAL)

`RubrosService` crea las tablas solas la primera vez que se usan. Si `RUBRO` está vacía, carga el catálogo inicial de `RubrosSemilla`.

- `RUBRO`: tiene dos niveles. Los **grupos** (`IdPadre` NULL) son las familias de la página de venta, con clave `grupo-<familia>`. Los **rubros** son los de `VentaRubrosCatalogo` y usan el mismo slug como `Clave`. Cada uno guarda:
  - `ContextoIa`: un texto que va en las instrucciones de la IA. Si el rubro no tiene, se usa el de su grupo.
  - `ActividadesArca`: códigos de actividad de ARCA separados por coma. Se comparan por los primeros dígitos.
  - `Orden` y `Activo`.
- `RUBRO_PREGUNTA`: las preguntas sugeridas de un rubro o grupo. Si `IdRubro` es NULL, sirven para todos. `RequiereCostos` saca la pregunta a quien no tiene permiso para ver costos.
- `RUBRO_ASIGNACION`: `(IdCliente, IdBase, IdRubro, Principal)`. Con `IdBase = 0` son los rubros del cliente para todas sus bases. Si una base tiene filas propias, reemplazan a las del cliente. Hay **un principal y cualquier cantidad de secundarios**. Solo se asignan rubros, no grupos.

## Propuesta desde ARCA

En el diálogo de rubros de un cliente, **Proponer desde ARCA** hace esto:

1. Lee el CUIT de la base: `TA_CONFIGURACION` `CUIT` o, si no está, `WSFE_CUIT`.
2. Consulta la constancia de inscripción con el certificado central (`ArcaPadronCentralService`, con `conActividades`, que vuelve a preguntar si lo guardado no tiene actividades).
3. Arma la propuesta. Para cada actividad, la principal primero, toma el rubro cuyo código coincide con más dígitos. La primera actividad que coincide da el principal y las demás, los secundarios.

No graba nada: se revisa y se toca Grabar. Si la base no tiene rubros propios, la propuesta se aplica al cliente.

Los códigos de la semilla son un punto de partida y hay que revisarlos. Cuando una actividad no coincide, se agrega su código al rubro que corresponde.

## Uso en Consultas con IA

- **Sugerencias** (`GetSugerenciasAsync`, 4 por defecto), en este orden:
  1. Hasta 2 del rubro principal.
  2. 1 de cada secundario.
  3. El resto de esos mismos rubros.
  4. Las de sus grupos.
  5. Las generales.
  
  Si la central no responde o la base no tiene rubro, la pantalla muestra las sugerencias fijas de siempre.
- **Contexto** (`GetContextoIaAsync`): "Rubro del negocio: X (principal); también Y." más los textos de contexto. Va en las instrucciones de la IA. Los datos siempre salen de las herramientas.

## Pendiente

- Usar el rubro en otras partes: indicadores del tablero, configuración inicial del POS, plantillas del bot, Monitor de Clientes.
- Guardar el rubro que elige el cliente en el registro público.
- Preguntas propias de cada base y el orden de las sugerencias por uso.
