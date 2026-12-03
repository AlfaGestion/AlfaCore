"""Unifica las sombras de AlfaCore (oscuro y claro): nada de sombras grandes y difusas.

- Elementos fijos (tarjetas, paneles, botones, chips, burbujas): var(--alfa-shadow-borde), un bordecito de 1 px
  abajo, como las burbujas de WhatsApp.
- Elementos que flotan (menús, desplegables, ventanas, avisos, paneles laterales, tooltips):
  var(--alfa-shadow-flotante), una sombra corta de 2 px para que se despeguen de lo de abajo.
- No se tocan: sombras internas (inset), aros de foco o selección (0 0 0 Npx), sombras ya chicas (difuminado
  ≤ 3 px) ni text-shadow.

Igual que generar_claro.py, agrega al final de cada hoja un bloque entre marcadores que se reemplaza entero al
volver a correr; los estilos originales no se tocan. Los <style> de páginas .razor van a
wwwroot/css/alfadesign-sombras-paginas.css. Los tokens se definen en alfacore-design.css.

Uso: python tools/modo_claro/generar_sombras.py [--ver]
"""
import os
import re
import sys

import tinycss2

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import generar_claro as gc  # noqa: E402  (mismas hojas, lectura y escritura)

INICIO = '/* === sombras (generado por tools/modo_claro/generar_sombras.py) === */'
FIN = '/* === fin sombras === */'
HOJA_PAGINAS = os.path.join(gc.RAIZ, 'wwwroot', 'css', 'alfadesign-sombras-paginas.css')
HOJAS_EXTRA = ['wwwroot/theme-overrides.css', 'wwwroot/css/carga-viajes.css', 'wwwroot/css/sticky-list-headers.css',
               'wwwroot/css/auth.css']
FLOTA = re.compile(r'modal|dialog|menu|popover|popout|dropdown|toast|notif|drawer|tooltip|picker|suggest|lookup__list|'
                   r'listbox|overlay|flyout|sheet|lightbox|palette|panel__|search__panel|context-menu|callout|'
                   r'autocomplete|options|opciones|desplegable|flotante|popup|hint|preview', re.I)
LONGITUD = re.compile(r'(-?\d*\.?\d+)(px|rem|em)?')


def partes_sombra(valor):
    """Divide 'a, b, c' respetando paréntesis (rgba(...))."""
    partes, nivel, actual = [], 0, ''
    for ch in valor:
        if ch == '(':
            nivel += 1
        elif ch == ')':
            nivel -= 1
        if ch == ',' and nivel == 0:
            partes.append(actual.strip())
            actual = ''
        else:
            actual += ch
    if actual.strip():
        partes.append(actual.strip())
    return partes


def es_grande(sombra):
    s = sombra.strip()
    if not s or s == 'none' or 'inset' in s or s.startswith('var('):
        return False
    sin_color = re.sub(r'rgba?\([^)]*\)|hsla?\([^)]*\)|#[0-9a-fA-F]{3,8}\b|color-mix\([^)]*\)|var\([^)]*\)|[a-z]+$', ' ', s)
    numeros = []
    for valor, unidad in LONGITUD.findall(sin_color):
        n = float(valor)
        numeros.append(n * 16 if unidad in ('rem', 'em') else n)
    if len(numeros) < 2:
        return False
    x, y = numeros[0], numeros[1]
    blur = numeros[2] if len(numeros) > 2 else 0
    spread = numeros[3] if len(numeros) > 3 else 0
    if blur == 0 and x == 0 and y == 0:
        return False  # aro (0 0 0 Npx)
    if blur <= 3 and abs(y) <= 2 and abs(x) <= 2:
        return False  # ya es chica
    return True


def sombra_nueva(valor, selector):
    if valor.strip().startswith('var(') or 'var(--alfa-shadow' in valor:
        return None
    partes = partes_sombra(valor)
    if not any(es_grande(p) for p in partes):
        return None
    quedan = [p for p in partes if not es_grande(p)]
    token = 'var(--alfa-shadow-flotante)' if FLOTA.search(selector) else 'var(--alfa-shadow-borde)'
    return ', '.join(quedan + [token])


SOLO_CON_CLASE = False


def prefijar(selector):
    sel = selector.strip()
    if SOLO_CON_CLASE and not re.search(r'[.#]', sel):
        return None
    if not sel or sel.startswith('::deep') or sel.startswith('@'):
        return None
    if sel.startswith(':root'):
        return None
    m = re.match(r'(html(\[[^\]]*\])*)(\s+body\b)?', sel)
    if m and m.group(0):
        if m.group(3):
            return sel  # ya dice html body: el bloque va después y gana por orden
        return m.group(1) + ' body' + sel[len(m.group(1)):]
    return 'html body ' + sel


def procesar(reglas, salida):
    for regla in reglas:
        if regla.type == 'at-rule':
            if regla.lower_at_keyword in ('media', 'supports', 'container') and regla.content is not None:
                internas = []
                procesar(tinycss2.parse_rule_list(regla.content, skip_whitespace=True, skip_comments=True), internas)
                if internas:
                    cab = f'@{regla.at_keyword} {tinycss2.serialize(regla.prelude).strip()}'
                    salida.append(cab + ' {\n' + '\n'.join('    ' + l for b in internas for l in b.splitlines()) + '\n}')
            continue
        if regla.type != 'qualified-rule':
            continue
        selector = tinycss2.serialize(regla.prelude).strip()
        if re.fullmatch(r'(from|to|\d+%)(\s*,\s*(from|to|\d+%))*', selector):
            continue
        nuevas = []
        for nombre, valor, importante in gc.declaraciones(regla):
            if nombre == 'box-shadow' or (nombre.startswith('--') and 'shadow' in nombre and not nombre.startswith('--alfa-shadow')):
                nuevo = sombra_nueva(valor, selector + ' ' + nombre)
                if nuevo:
                    nuevas.append(f'    {nombre}: {nuevo}{" !important" if importante else ""};')
        if not nuevas:
            continue
        selectores = [s for s in (prefijar(x) for x in selector.split(',')) if s]
        if selectores:
            salida.append(',\n'.join(selectores) + ' {\n' + '\n'.join(nuevas) + '\n}')


def quitar_bloque(texto):
    i = texto.find(INICIO)
    if i < 0:
        return texto
    j = texto.find(FIN, i)
    return texto[:i].rstrip() + '\n' + (texto[j + len(FIN):].lstrip('\r\n') if j >= 0 else '')


def archivos():
    vistos = set()
    for ruta in list(gc.archivos()) + [os.path.join(gc.RAIZ, r) for r in HOJAS_EXTRA]:
        if ruta not in vistos and os.path.exists(ruta):
            vistos.add(ruta)
            yield ruta


def main():
    solo_ver = '--ver' in sys.argv
    total = archivos_con = 0
    for ruta in archivos():
        crudo = open(ruta, 'rb').read()
        bom = crudo.startswith(b'\xef\xbb\xbf')
        texto = crudo.decode('utf-8-sig')
        crlf = '\r\n' in texto
        base = quitar_bloque(texto.replace('\r\n', '\n'))
        # El bloque de modo claro también tiene sombras: se procesa todo el archivo.
        generadas = []
        procesar(tinycss2.parse_stylesheet(base, skip_whitespace=True, skip_comments=True), generadas)
        if generadas:
            total += len(generadas)
            archivos_con += 1
        if solo_ver or (not generadas and INICIO not in texto):
            continue
        nuevo = base.rstrip() + '\n'
        if generadas:
            nuevo += '\n' + INICIO + '\n' + '\n\n'.join(generadas) + '\n' + FIN + '\n'
        if crlf:
            nuevo = nuevo.replace('\n', '\r\n')
        if nuevo != texto:
            open(ruta, 'wb').write((b'\xef\xbb\xbf' if bom else b'') + nuevo.encode('utf-8'))
    # <style> dentro de páginas (van a una hoja global: solo reglas con clase o id)
    global SOLO_CON_CLASE
    SOLO_CON_CLASE = True
    partes, en_paginas = [], 0
    for ruta, css in gc.paginas_con_estilos():
        generadas = []
        procesar(tinycss2.parse_stylesheet(css, skip_whitespace=True, skip_comments=True), generadas)
        if generadas:
            en_paginas += len(generadas)
            partes.append(f'/* --- {os.path.relpath(ruta, gc.RAIZ).replace(os.sep, "/")} --- */\n' + '\n\n'.join(generadas))
    if not solo_ver:
        cab = ('/* Sombras de los estilos escritos dentro de las páginas (<style> en .razor).\n'
               '   GENERADO por tools/modo_claro/generar_sombras.py: no editar a mano. */\n\n')
        open(HOJA_PAGINAS, 'w', encoding='utf-8', newline='\n').write(cab + '\n\n'.join(partes) + '\n')
    print(f'archivos: {archivos_con}, reglas: {total}, en páginas: {en_paginas}')


if __name__ == '__main__':
    main()
