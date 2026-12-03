# Modo claro de AlfaDesign v1

AlfaDesign v1 se diseñó en oscuro. El modo claro reutiliza la misma estructura (componentes, espacios,
tamaños) y solo cambia colores y pesos de texto. **El modo oscuro no cambia**: todo lo del modo claro está
acotado a `html[data-theme="light"]`.

## Cómo se elige

- Botón sol / luna en la barra superior de AlfaDesign (`MainLayout.razor`, al lado de Ayuda). También
  existe en el encabezado clásico.
- Se guarda por navegador en `localStorage['dashboard.theme']` (`dark` por defecto) y se aplica antes de
  pintar (`App.razor`, `window.dashboardTheme`). No hay clave en `TA_CONFIGURACION`: es preferencia de cada
  persona y de cada equipo.

## Dónde está cada cosa

| Pieza | Archivo | Qué hace |
|---|---|---|
| Tokens claros | `wwwroot/css/alfacore-design.css` (bloque `html[data-theme="light"]`) | Versión clara de cada `--alfa-*` (fondos, texto, bordes, acento, estados) y `--alfa-on-accent` (texto sobre acento) y `--alfa-weight-*` (pesos de texto). |
| Ajustes a mano | `wwwroot/css/alfadesign-claro.css` (se carga última) | Paleta de estados (`--alfa-claro-rojo`, `-ambar`, `-verde`, `-azul`, `-violeta`, `-cian`, `-naranja`, `-rosa`), variables del diseño anterior (`--color-*`), alias de variables que se usaban sin existir, y casos puntuales (punto de venta, selector Listado/Kanban, badges, código). |
| Generado por hoja | Al final de cada hoja de AlfaDesign y de cada `.razor.css`, entre `/* === modo claro (generado ...) === */` y `/* === fin modo claro === */` | Versión clara de las reglas con colores fijos pensados para fondo oscuro. |
| Generado de páginas | `wwwroot/css/alfadesign-claro-paginas.css` | Lo mismo para los `<style>` escritos dentro de páginas `.razor` (punto de venta, Conversaciones, Tareas...). |
| Generador | `tools/modo_claro/generar_claro.py` | Arma los dos bloques generados. |
| Sombras | `tools/modo_claro/generar_sombras.py` | Unifica las sombras (ver abajo). |

## Criterios

- Texto normal ≥ 4.5:1 de contraste; texto grande (≥ 24 px o ≥ 18.66 px en negrita) ≥ 3:1; bordes de
  campos ≥ 3:1 (`--alfa-border-strong`).
- Paleta: texto primario `#111827` (17:1 sobre blanco), secundario `#3d4654` (9.5:1), acento `#1a5fc2`
  (6.1:1, y blanco sobre acento 6.1:1), danger `#c0282b`, success `#137a40`, warning `#8a5a00`.
- Pesos: en claro el texto de cuerpo pasa de 400 a 500 y las etiquetas a 700 (Manrope fino sobre blanco se
  lee débil).
- Las etiquetas de estado (chips, badges, contadores) en oscuro usan texto pastel sobre un tinte; en claro
  usan `--alfa-claro-*` sobre el mismo tinte (≥ 4.5:1).

## Fondo y sombras (03/12/2026)

- Fondo de página en claro: celeste suave `#e4eefa` (`--alfa-bg-canvas`); tarjetas, tablas, menús y ventanas en
  blanco (`--alfa-bg-surface`), superficies elevadas `#eff5fc`.
- Sombras, en los dos temas, sin sombras grandes y difusas (`tools/modo_claro/generar_sombras.py`):
  - `--alfa-shadow-borde`: bordecito de 1 px abajo (como las burbujas de WhatsApp) para tarjetas, paneles,
    botones, chips y burbujas del chat.
  - `--alfa-shadow-flotante`: corta (2 px) para lo que flota: menús, desplegables, ventanas, avisos, paneles
    laterales.
  - No se tocan sombras internas, aros de foco o selección ni sombras ya chicas. Las landing públicas de venta
    quedan como están.
  - El generador agrega al final de cada hoja un bloque `/* === sombras (generado ...) === */`; los `<style>` de
    páginas van a `wwwroot/css/alfadesign-sombras-paginas.css`. Volver a correrlo después de agregar sombras.

## Al agregar o cambiar estilos

1. Preferir siempre tokens (`var(--alfa-text-secondary)`, `var(--alfa-bg-surface)`...): se adaptan solos y no
   hace falta nada más. Usar nombres de token que existan (ver `alfacore-design.css`).
2. Si se usa un color fijo pensado para oscuro, correr `python tools/modo_claro/generar_claro.py` antes de
   subir: regenera los bloques sin tocar lo escrito a mano.
3. Si el resultado automático no queda bien, corregir en `alfadesign-claro.css` (o con una regla
   `html[data-theme="light"] ...` escrita a mano en la misma hoja: el generador la respeta y no la pisa).

## Reglas del generador

- Texto pastel con color (`#fca5a5`, `#86efac`...) → `--alfa-claro-<familia>` del mismo tono.
- Texto casi blanco o gris claro → texto primario o secundario. No toca el blanco de botones, badges, chips
  ni nada con fondo de color o de acento en la misma regla.
- Texto oscuro fijo sobre fondo de acento → `--alfa-on-accent` (blanco en claro).
- Fondos azul noche / casi negros → superficies claras; velos blancos translúcidos → velos oscuros suaves.
- Bordes blancos translúcidos u oscuros fijos → `--alfa-border-default`.
- Variables propias de una hoja (`--inf-soft`, `--nov-text`) según su nombre (texto / fondo / borde).
- Nunca toca valores con `var(...)` (ya siguen al tema), los tokens `--alfa-*` / `--color-*`, ni reglas que ya
  tienen su versión clara escrita a mano.

## Cómo se verificó (02/12/2026)

Con Playwright sobre la base de pruebas: las 159 pantallas internas, y menús, paneles y ventanas emergentes
(mensajes, avisos, configuración, usuario, base, ayuda, filtros, acciones, altas de cliente / artículo /
ticket / proveedor / cotización / usuario, punto de venta, plan de cuentas, demos). En cada una se midió el
contraste real de cada texto visible contra su fondo efectivo y se buscaron paneles oscuros. Para el modo
oscuro se compararon capturas píxel a píxel contra la versión anterior.
