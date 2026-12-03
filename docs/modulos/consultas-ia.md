# Consultas con IA (fase 1)

Pantallas `/consultas-ia` y `/consultas-ia/configuracion`. El usuario pregunta en lenguaje común y un modelo de OpenAI responde llamando a las mismas herramientas de negocio que el conector MCP. Manual de usuario: `src/AlfaCore/Docs/manual_consultas_ia.md`.

## Piezas

| Pieza | Dónde | Qué hace |
|---|---|---|
| Herramientas | `src/AlfaCore.Dir` (Tools, Infra, Security) | Biblioteca compartida por `AlfaCore.Mcp` y `AlfaCore`. Se movió desde `AlfaCore.Mcp` sin cambiar el comportamiento del MCP. |
| Catálogo | `AlfaCore.Dir/Tools/CatalogoHerramientas.cs` | Lee los métodos `[McpServerTool]` por reflexión, arma el JSON schema de cada uno y los invoca con argumentos JSON. `TiposNegocio` = `NegocioTools`, `FichaTools`, `ComprasTools`. |
| Conexión | `Services/ConsultasIa/ConsultasIaConexion.cs` | `ConsultasIaConexionResolver` (`IConexionResolver`). Toma la base de la sesión, lee `ALFA_CENTRAL.MCP_BASE` y arma la conexión con el login `mcp_ro_<idbase>`. Nunca usa la conexión SQL de la sesión. Corta con un mensaje si no hay base en la sesión, si la base no está habilitada, si el usuario no es `mcp_ro_<idbase>` o si la clave no se puede descifrar (DPAPI de otra máquina). Guarda el resultado 30 segundos. |
| Servicio | `Services/ConsultasIa/ConsultasIaService.cs` | Ciclo de OpenAI `chat/completions` con herramientas: hasta 6 rondas, y en la última `tool_choice=none`. Antes de cada pregunta controla los topes. Cada llamada se registra en `IA_USO` con la función `CONSULTAS_DATOS`. También guarda el historial. |
| Herramientas para la IA | `Services/ConsultasIa/ConsultasIaHerramientas.cs` | Filtra lo que se ofrece al modelo. Saca costos cuando el usuario no tiene permiso. Recorta lo que se le manda al modelo (40.000 caracteres). Maneja las fechas relativas de las frecuentes. |
| Configuración | `Services/ConsultasIa/ConsultasIaConfigService.cs` | Permisos por usuario, el modelo y el estado de los créditos. |

En `Program.cs`, `ToolRunner` se registra con `ToolRunnerOptions { ExigirMcpHabilitado = false }`. En AlfaCore la habilitación la dan dos cosas: la fila en `MCP_BASE` y el permiso del usuario. No se mira el interruptor `IA_MCP_HABILITADO` del conector. La auditoría sigue yendo a `IA_LOG_CONSULTAS` con el usuario `web:<usuario>`.

## Qué herramientas ve la IA

Solo las de negocio: ventas, compras, fichas, rankings, deuda y stock. Nunca se ofrecen las de soporte (tickets, conversaciones, encuestas, partes), ni `consultar_sql`, ni `describir_esquema`. `ConsultasIaTests.ElCatalogoSoloOfreceHerramientasDeNegocio` lo verifica.

Sin el permiso **Ve costos y márgenes**:

- `QuitarCostos` elimina las columnas, totales, advertencias y oraciones del criterio que mencionan costo, margen, ganancia, rentabilidad o utilidad. Eso pasa antes de mandar el resultado al modelo y antes de guardarlo.
- `ranking_articulos` se fuerza a `criterio=facturacion`.
- El prompt de sistema le prohíbe al modelo calcular o estimar esos valores.

## Créditos y modelo

- Antes de cada pregunta se controlan dos topes. Primero el del cliente, con `IIaConsumoService.GetTopeEstadoBaseActivaAsync`. Después el tope propio del usuario, si tiene uno: es la suma de `CONSULTAS_IA_MENSAJE.Creditos` del mes.
- Los créditos de cada respuesta salen de `IA_PRECIO_MODELO` (la coincidencia de prefijo más larga) dividido `IA_CONFIG.USD_POR_CREDITO`.
- El modelo sale de la tabla central `ALFA_CENTRAL.dbo.CONSULTAS_IA_MODELO`, con columnas `IdCliente`, `IdBase` (0 = todo el cliente) y `Modelo`. El servicio la crea la primera vez que la necesita. El orden de prioridad es: el modelo de la base, después el del cliente, después `AsistenteModeloPorDefecto`.
- Solo el SuperAdmin puede cambiar el modelo. Las opciones son las de `AsistenteModelosDisponibles`.

## Historial (base del cliente)

Update `2026-12-03-071__consultas_ia_historial_menu_web.sql`:

- `CONSULTAS_IA_USUARIO`: los permisos de cada usuario y su tope propio.
- `CONSULTAS_IA_PROYECTO`, `CONSULTAS_IA_CONVERSACION` (con las marcas `Fijada` y `Baja`) y `CONSULTAS_IA_MENSAJE`. Cada mensaje guarda las herramientas en `HerramientasJson`, los tokens y los créditos.
- `CONSULTAS_IA_FRECUENTE`: las llamadas guardadas, con las fechas como marcas `{inicio_mes}`, `{hoy}`, `{fin_mes_anterior}`, etc., y el último resultado. Al actualizar una frecuente se ejecutan las herramientas directamente, sin pasar por la IA.
- Menú web: el módulo `D-WEB-CONSULTAS-IA`, con `PadreClave='D'` y `OrdenWeb` 97, y el permiso de acción `D-WEB-CONSULTAS-IA-CONFIG`. No se usó `D97` porque ya existe en el `TA_MENU` legacy.

El historial se lee y se graba con la conexión de la sesión. El login `mcp_ro` solo puede leer el esquema `dir`.

## Permisos

- Si el usuario no tiene fila en `CONSULTAS_IA_USUARIO`: el Administrador del sistema tiene todos los permisos y el resto no puede usarlo. El SuperAdmin siempre tiene todos.
- La pantalla de configuración la ven el SuperAdmin, el `TA_USUARIOS.Administrador` y quien tenga el permiso explícito `D-WEB-CONSULTAS-IA-CONFIG`.

## Habilitar una base

La base tiene que tener fila en `MCP_BASE`, con `Habilitada=1`, el login `mcp_ro_<idbase>` y la clave cifrada con DPAPI. Se habilita desde `/admin` (`CentralMcpService.HabilitarBaseAsync`) **en el servidor donde corre AlfaCore**. Una clave cifrada en otra máquina no se puede descifrar, y la pantalla muestra un aviso para volver a habilitarla.

## Pendiente (fases siguientes)

- Gráficos en las respuestas.
- Compartir una consulta con otros usuarios.
- Programar las frecuentes por mail.
