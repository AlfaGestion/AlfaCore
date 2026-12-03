"""Genera el modo claro de AlfaDesign v1 a partir de los estilos oscuros.

AlfaDesign v1 se diseñó en oscuro y muchas hojas tienen colores fijos (texto pastel, fondos azul noche,
bordes blancos translúcidos). Este script recorre las hojas de AlfaDesign y los .razor.css y, por cada regla
con un color pensado para fondo oscuro, agrega al final del MISMO archivo una regla acotada a
html[data-theme="light"] con el equivalente claro. El oscuro no cambia.

El bloque generado va entre marcadores y se reemplaza entero al volver a correr el script:
    /* === modo claro (generado por tools/modo_claro/generar_claro.py) === */ ... /* === fin modo claro === */
Los casos que la regla automática no resuelve bien se corrigen a mano en wwwroot/css/alfadesign-claro.css
(se carga última). Ver docs/modulos/modo-claro.md.

Uso:  python tools/modo_claro/generar_claro.py            (escribe)
      python tools/modo_claro/generar_claro.py --ver      (solo cuenta, no escribe)
"""
import colorsys
import os
import re
import sys

import tinycss2

RAIZ = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..', 'src', 'AlfaCore'))
INICIO = '/* === modo claro (generado por tools/modo_claro/generar_claro.py) === */'
FIN = '/* === fin modo claro === */'
PREFIJO = 'html[data-theme="light"]'

# Hojas globales de AlfaDesign (las legacy app.css / theme-overrides.css / auth.css / landing.css ya
# tienen su propio modo claro y no se tocan).
HOJAS_GLOBALES = [
    'wwwroot/css/alfacore-design.css', 'wwwroot/css/gestion-alfadesign.css', 'wwwroot/css/home-alfadesign.css',
    'wwwroot/css/modulos-alfadesign.css', 'wwwroot/css/admin-alfadesign.css', 'wwwroot/css/pos-salon.css',
    'wwwroot/css/informes.css', 'wwwroot/css/novedades.css', 'wwwroot/css/novedades-lectura.css',
    # Hoja del diseño anterior: ya tiene modo claro en theme-overrides.css; solo se completa lo que falta.
    'wwwroot/app.css',
]
# Reglas claras escritas a mano en otras hojas que valen para todo el sitio.
CLAROS_GLOBALES = ['wwwroot/theme-overrides.css', 'wwwroot/app.css']
A_MANO_GLOBAL = {}

PROPS_TEXTO = {'color', '-webkit-text-fill-color', 'caret-color'}
PROPS_FONDO = {'background', 'background-color'}
PROPS_BORDE = {'border-color', 'border', 'border-top', 'border-right', 'border-bottom', 'border-left',
               'border-top-color', 'border-right-color', 'border-bottom-color', 'border-left-color',
               'outline-color'}

# Palabras de selector que suelen indicar texto sobre un fondo de color (botón, badge): ahí el blanco
# está bien y no se oscurece.
SOBRE_COLOR = re.compile(r'btn|button|badge|chip|pill|tag|avatar|primary|is-active|active|selected|price|count|'
                         r'__n\b|dot|toggle|switch|kbd|swatch|cta|danger|success|warning|accent|fab|bubble--mine|'
                         r'--own|--mine|--out|outgoing|sent|bar\b|fill|progress|stamp|ribbon|marker|logo-mark|check|radio|__box|knob|icon|avatar|initials|iniciales',
                         re.I)

FAMILIAS = [  # (desde, hasta) grados de tono -> token claro
    (345, 360, 'rojo'), (0, 15, 'rojo'), (15, 35, 'naranja'), (35, 65, 'ambar'), (65, 165, 'verde'),
    (165, 200, 'cian'), (200, 250, 'azul'), (250, 290, 'violeta'), (290, 345, 'rosa'),
]

HEX = re.compile(r'#([0-9a-fA-F]{3,8})\b')
RGB = re.compile(r'rgba?\(([^)]*)\)')


def parse_color(texto):
    """Primer color literal del valor -> (r, g, b, a) o None. Ignora var(...) (tokens ya temáticos)."""
    texto = texto.strip()
    m = HEX.search(texto)
    if m and (not RGB.search(texto) or m.start() < RGB.search(texto).start()):
        h = m.group(1)
        if len(h) in (3, 4):
            h = ''.join(c * 2 for c in h)
        r, g, b = (int(h[i:i + 2], 16) for i in (0, 2, 4))
        a = int(h[6:8], 16) / 255 if len(h) == 8 else 1.0
        return r, g, b, a
    m = RGB.search(texto)
    if m:
        partes = [p for p in re.split(r'[\s,/]+', m.group(1).strip()) if p]
        try:
            r, g, b = (float(p.rstrip('%')) * (2.55 if p.endswith('%') else 1) for p in partes[:3])
            a = float(partes[3].rstrip('%')) / (100 if partes[3].endswith('%') else 1) if len(partes) > 3 else 1.0
            return r, g, b, a
        except ValueError:
            return None
    if re.search(r'\bwhite\b', texto):
        return 255, 255, 255, 1.0
    return None


def luminancia(r, g, b):
    def canal(c):
        c /= 255
        return c / 12.92 if c <= 0.03928 else ((c + 0.055) / 1.055) ** 2.4
    return 0.2126 * canal(r) + 0.7152 * canal(g) + 0.0722 * canal(b)


def familia(r, g, b):
    h, _, _ = colorsys.rgb_to_hls(r / 255, g / 255, b / 255)
    grados = h * 360
    for desde, hasta, nombre in FAMILIAS:
        if desde <= grados < hasta:
            return nombre
    return 'azul'


def es_tematico(valor):
    # Un var(--token, #respaldo) ya sigue al tema: el color fijo es solo el respaldo.
    return 'var(' in valor


def texto_claro(rgba, selector, fondo_de_la_regla):
    """Color de texto equivalente en claro, o None si no hace falta / no conviene tocarlo."""
    r, g, b, a = rgba
    lum = luminancia(r, g, b)
    _, l, s = colorsys.rgb_to_hls(r / 255, g / 255, b / 255)
    if fondo_de_la_regla == 'acento':  # en claro el acento es más oscuro: el texto va blanco
        return 'var(--alfa-on-accent)' if lum < 0.15 else None
    if fondo_de_la_regla == 'color':  # la misma regla pinta un fondo de color: el texto claro va bien
        return None
    if lum >= 0.30:  # texto claro (pensado para fondo oscuro)
        if s >= 0.35 and l < 0.86:  # pastel con color; los muy pálidos (#dbeafe) hacen de blanco
            return f'var(--alfa-claro-{familia(r, g, b)})'
        if lum >= 0.80 and a >= 0.95 and SOBRE_COLOR.search(selector):
            return None
        return 'var(--alfa-text-primary)' if (lum >= 0.55 and a >= 0.8) else 'var(--alfa-text-secondary)'
    if 0.10 <= lum < 0.30 and s < 0.30:  # gris medio (#64748b): sobre gris claro queda < 4.5
        return 'var(--alfa-text-secondary)'
    if 0.10 <= lum < 0.30 and s >= 0.30 and not SOBRE_COLOR.search(selector):  # color medio (#38bdf8 bajo)
        return f'var(--alfa-claro-{familia(r, g, b)})'
    return None


CORTINA = re.compile(r'(backdrop|overlay|scrim|__fondo|-fondo)(--[a-z0-9-]+)?$', re.I)
VELO = 'rgba(15, 23, 42, 0.32)'


def es_cortina(selector):
    """La capa semitransparente detrás de ventanas y paneles (no el panel que va encima)."""
    for parte in selector.split(','):
        ultimo = re.split(r'[' + chr(92) + 's>+~]+', parte.strip())[-1]
        ultimo = re.sub(r'::?[a-z-]+(' + chr(92) + '([^)]*' + chr(92) + '))?', '', ultimo)
        clases = [c for c in ultimo.split('.') if c]
        if clases and any(CORTINA.search(c) for c in clases):
            return True
    return False


def fondo_claro(rgba):
    r, g, b, a = rgba
    lum = luminancia(r, g, b)
    if a < 0.02:
        return None
    if lum < 0.07 and a >= 0.35:  # azul noche / casi negro
        return 'var(--alfa-bg-surface)' if a >= 0.9 else 'var(--alfa-bg-surface-raised)'
    if lum > 0.85 and a <= 0.25:  # velo blanco sobre oscuro -> velo oscuro sobre claro
        return f'rgba(15, 23, 42, {max(0.03, round(a * 0.55, 3))})'
    return None


def borde_claro(rgba):
    r, g, b, a = rgba
    lum = luminancia(r, g, b)
    if lum > 0.55 and a <= 0.6:  # borde blanco/gris translúcido
        return 'var(--alfa-border-default)'
    if lum < 0.07 and a >= 0.5:  # borde oscuro fijo (#333640)
        return 'var(--alfa-border-default)'
    return None


def variable_clara(nombre, valor):
    """Variable propia de una hoja (--inf-soft: #b8c9dc): se deduce el uso por el nombre y, si no dice,
    por el color (claro = texto, oscuro = fondo)."""
    # Los tokens de AlfaDesign y las variables del tema anterior ya tienen su versión clara a mano
    # (alfacore-design.css / app.css): generarlos acá los volvería a pisar.
    if nombre.startswith(('--alfa-', '--color-', '--text-', '--surface-', '--input-', '--hover-', '--accent', '--ui-')):
        return None
    if re.search(r'radius|space|gap|size|width|height|shadow|font|z-|duration|ease|blur', nombre):
        return None
    if re.search(r'gradient|color-mix', valor):
        return mezcla_clara(valor)
    c = parse_color(valor)
    if not c:
        return None
    if c[3] < 0.6 and luminancia(*c[:3]) >= 0.07:
        return None  # tinte translúcido (fondo de fila, de chip): sobre claro se ve bien
    if re.search(r'border|line|stroke|divider|outline', nombre):
        return borde_claro(c)
    if re.search(r'(^|-)(bg|surface|panel|card|canvas|fill|backdrop|overlay|layer)(-|$)', nombre):
        return fondo_claro(c)
    if re.search(r'muted|soft|subtle|secondary|dim|faint', nombre):
        t = texto_claro(c, nombre, None)
        return 'var(--alfa-text-secondary)' if t == 'var(--alfa-text-primary)' else t
    if re.search(r'text|ink|fg|title|label|heading|copy|strong|color', nombre):
        return texto_claro(c, nombre, None)
    lum = luminancia(*c[:3])
    return texto_claro(c, nombre, None) if lum >= 0.30 else fondo_claro(c)


def clasificar_fondo_regla(decls):
    """'color' si la regla pinta un fondo saturado/medio o un token de acento (texto claro esperado)."""
    for nombre, valor, _ in decls:
        if nombre not in PROPS_FONDO:
            continue
        if re.search(r'var\(--(alfa-)?(accent|color-primary|primary)', valor):
            return 'acento'
        if re.search(r'var\(--(alfa-)?(success|danger|warning|color-secondary)', valor):
            return 'color'
        c = parse_color(valor)
        if c and c[3] >= 0.6:
            r, g, b, _ = c
            _, l, s = colorsys.rgb_to_hls(r / 255, g / 255, b / 255)
            lum = luminancia(r, g, b)
            if s >= 0.35 and 0.04 < lum < 0.6:
                return 'color'
    return None


COLOR_LITERAL = re.compile(r'#[0-9a-fA-F]{3,8}\b|rgba?\([^)]*\)')


def parada_clara(c):
    """Un color dentro de un degradé o color-mix, pasado a claro (None = se deja igual)."""
    r, g, b, a = c
    lum = luminancia(r, g, b)
    if lum < 0.07 and a >= 0.5:
        return 'var(--alfa-bg-surface)'
    if lum < 0.07:
        return f'rgba(15, 23, 42, {max(0.02, round(a * 0.18, 3))})'
    if lum > 0.85 and a <= 0.25:
        return f'rgba(15, 23, 42, {max(0.03, round(a * 0.55, 3))})'
    return None


def mezcla_clara(valor):
    """Degradé o color-mix con colores oscuros fijos (aunque use var()): se cambia cada color oscuro."""
    if not re.search(r'gradient|color-mix', valor):
        return None
    cambiado = False

    def cambiar(m):
        nonlocal cambiado
        c = parse_color(m.group(0))
        nuevo = parada_clara(c) if c else None
        if nuevo:
            cambiado = True
            return nuevo
        return m.group(0)

    resultado = COLOR_LITERAL.sub(cambiar, valor)
    return resultado if cambiado else None


def reemplazar_color(valor, nuevo):
    """Cambia el primer color literal del valor (border: 1px solid X -> ... nuevo)."""
    m = HEX.search(valor)
    m2 = RGB.search(valor)
    if m2 and (not m or m2.start() < m.start()):
        m = m2
    if not m:
        return re.sub(r'\bwhite\b', nuevo, valor, count=1)
    return valor[:m.start()] + nuevo + valor[m.end():]


SOLO_CON_CLASE = False  # en estilos de páginas (<style> en .razor) que van a una hoja global


def tiene_clase(selector):
    """El selector apunta a algo con clase o id (h2, td, body a secas no)."""
    return bool(re.search(r'[.#]', selector))


def prefijar(selector):
    sel = selector.strip()
    if SOLO_CON_CLASE and not tiene_clase(sel):
        return None  # un 'h2' de una página no puede pasar a todo el sistema
    if not sel or 'data-theme' in sel or sel.startswith('::deep') or sel.startswith('@'):
        return None
    if sel.startswith(':root'):
        return PREFIJO + sel[len(':root'):]
    if re.match(r'html\b', sel):
        return PREFIJO + sel[4:]
    return f'{PREFIJO} {sel}'


def declaraciones(regla):
    salida = []
    for d in tinycss2.parse_declaration_list(regla.content, skip_whitespace=True, skip_comments=True):
        if d.type != 'declaration':
            continue
        salida.append((d.lower_name, tinycss2.serialize(d.value).strip(), d.important))
    return salida


def normalizar_selector(sel):
    sel = re.sub(r'html\[data-theme=.?light.?\]', '', sel)
    sel = re.sub(r':root\[data-theme=.?light.?\]', '', sel)
    return re.sub(r'\s+', ' ', sel).strip()


def claros_a_mano(reglas, acumulado=None):
    """{selector normalizado: {propiedades}} de las reglas claras escritas a mano en el archivo."""
    acumulado = {} if acumulado is None else acumulado
    for regla in reglas:
        if regla.type == 'at-rule' and regla.content is not None and regla.lower_at_keyword in ('media', 'supports', 'container'):
            claros_a_mano(tinycss2.parse_rule_list(regla.content, skip_whitespace=True, skip_comments=True), acumulado)
            continue
        if regla.type != 'qualified-rule':
            continue
        sel = tinycss2.serialize(regla.prelude)
        if not re.search(r'data-theme=.?light', sel):
            continue
        props = {d[0] for d in declaraciones(regla)}
        for parte in sel.split(','):
            acumulado.setdefault(normalizar_selector(parte), set()).update(props)
    return acumulado


A_MANO = {}


def procesar_reglas(reglas, salida, contexto=None):
    for regla in reglas:
        if regla.type == 'at-rule':
            nombre = regla.lower_at_keyword
            if nombre in ('media', 'supports', 'container') and regla.content is not None:
                internas = []
                procesar_reglas(tinycss2.parse_rule_list(regla.content, skip_whitespace=True, skip_comments=True), internas)
                if internas:
                    cabecera = f'@{regla.at_keyword} {tinycss2.serialize(regla.prelude).strip()}'
                    salida.append(cabecera + ' {\n' + '\n'.join('    ' + l for b in internas for l in b.splitlines()) + '\n}')
            continue
        if regla.type != 'qualified-rule':
            continue
        selector_txt = tinycss2.serialize(regla.prelude).strip()
        if 'data-theme' in selector_txt or '@keyframes' in selector_txt or re.fullmatch(r'(from|to|\d+%)(\s*,\s*(from|to|\d+%))*', selector_txt):
            continue
        decls = declaraciones(regla)
        fondo_regla = clasificar_fondo_regla(decls)
        nuevas = []
        for nombre, valor, importante in decls:
            if nombre in PROPS_FONDO | {'background-image'} and re.search(r'gradient|color-mix', valor):
                nuevo = VELO if es_cortina(selector_txt) and nombre != 'background-image' else mezcla_clara(valor)
                if nuevo and not all(nombre in A_MANO.get(normalizar_selector(x), ()) for x in selector_txt.split(',')):
                    nuevas.append(f'    {nombre}: {nuevo}{" !important" if importante else ""};')
                continue
            if nombre in PROPS_TEXTO and 'color-mix' in valor and re.search(r'#fff(fff)?' + chr(92) + 'b|' + chr(92) + 'bwhite' + chr(92) + 'b', valor, re.I):
                # Texto = color mezclado con blanco (se aclara para fondo oscuro): en claro, con negro.
                def oscurecer(m):
                    return f'{max(60, int(m.group(1)))}%, #000'
                claro = re.sub(r'(' + chr(92) + 'd+)%,' + chr(92) + 's*(#fff(?:fff)?' + chr(92) + 'b|white' + chr(92) + 'b)', oscurecer, valor, flags=re.I)
                if claro != valor and not all(nombre in A_MANO.get(normalizar_selector(x), ()) for x in selector_txt.split(',')):
                    nuevas.append(f'    {nombre}: {claro}{" !important" if importante else ""};')
                continue
            if nombre.startswith('--') and re.search(r'gradient|color-mix', valor):
                nuevo = variable_clara(nombre, valor)
                if nuevo:
                    nuevas.append(f'    {nombre}: {nuevo}{" !important" if importante else ""};')
                continue
            if es_tematico(valor):
                continue
            nuevo = None
            original = nombre
            if nombre.startswith('--'):
                nuevo = variable_clara(nombre, valor)
            elif nombre in PROPS_TEXTO:
                c = parse_color(valor)
                if c:
                    nuevo = texto_claro(c, selector_txt, fondo_regla)
            elif nombre in PROPS_FONDO:
                if 'gradient' in valor:
                    colores = [parse_color(x.group(0)) for x in re.finditer(r'#[0-9a-fA-F]{3,8}\b|rgba?\([^)]*\)', valor)]
                    colores = [c for c in colores if c]
                    if colores and all(luminancia(*c[:3]) < 0.07 for c in colores):
                        nuevo = 'var(--alfa-bg-surface)'
                else:
                    c = parse_color(valor)
                    if c and es_cortina(selector_txt) and luminancia(*c[:3]) < 0.07 and c[3] >= 0.3:
                        nuevo = VELO  # cortina: velo semitransparente, nunca sólida
                    elif c:
                        nuevo = fondo_claro(c)
                        if nuevo and nombre == 'background':
                            if re.search(r'url\(', valor):
                                nuevo = reemplazar_color(valor, nuevo)
                            else:
                                nombre = 'background-color'  # solo el color: no borra imágenes de otras reglas
                    if nuevo == VELO and nombre == 'background':
                        nombre = 'background-color'
            elif nombre in PROPS_BORDE:
                c = parse_color(valor)
                if c:
                    claro = borde_claro(c)
                    if claro:
                        if nombre.endswith('-color'):
                            nuevo = reemplazar_color(valor, claro) if ' ' in valor.strip() else claro
                        else:
                            # Forma abreviada (border: 1px solid X): se escribe solo el color. Repetir el grosor y
                            # el estilo volvería a poner un borde que otra regla posterior había sacado.
                            nombre = 'border-color' if nombre == 'border' else nombre + '-color'
                            nuevo = claro
            if nuevo and all(A_MANO.get(normalizar_selector(x), set()) & {nombre, original}
                             for x in selector_txt.split(',')):
                nuevo = None  # ya tiene su versión clara escrita a mano
            if nuevo:
                nuevas.append(f'    {nombre}: {nuevo}{" !important" if importante else ""};')
        if not nuevas:
            continue
        selectores = [prefijar(s) for s in selector_txt.split(',')]
        if any(s is None for s in selectores):
            selectores = [s for s in selectores if s]
            if not selectores:
                continue
        salida.append(',\n'.join(selectores) + ' {\n' + '\n'.join(nuevas) + '\n}')


def quitar_bloque(texto):
    i = texto.find(INICIO)
    if i < 0:
        return texto
    j = texto.find(FIN, i)
    return (texto[:i].rstrip() + '\n') if j < 0 else (texto[:i].rstrip() + '\n' + texto[j + len(FIN):].lstrip('\r\n'))


def archivos():
    for rel in HOJAS_GLOBALES:
        yield os.path.join(RAIZ, rel)
    for carpeta, _, nombres in os.walk(os.path.join(RAIZ, 'Components')):
        for n in sorted(nombres):
            if n.endswith('.razor.css'):
                yield os.path.join(carpeta, n)


ESTILOS_EN_PAGINA = re.compile(r'<style[^>]*>(.*?)</style>', re.S)
HOJA_PAGINAS = os.path.join(RAIZ, 'wwwroot', 'css', 'alfadesign-claro-paginas.css')
NL = chr(10)


def paginas_con_estilos():
    """Páginas .razor con <style> propio (estilos globales, no aislados)."""
    for carpeta, _, nombres in os.walk(os.path.join(RAIZ, 'Components')):
        for n in sorted(nombres):
            if n.endswith('.razor'):
                ruta = os.path.join(carpeta, n)
                texto = open(ruta, encoding='utf-8-sig').read()
                bloques = ESTILOS_EN_PAGINA.findall(texto)
                if bloques:
                    yield ruta, NL.join(b.replace('@@', '@') for b in bloques)


def generar_paginas(solo_ver):
    global SOLO_CON_CLASE
    SOLO_CON_CLASE = True
    partes, total = [], 0
    for ruta, css in paginas_con_estilos():
        A_MANO.clear()
        reglas = tinycss2.parse_stylesheet(css, skip_whitespace=True, skip_comments=True)
        A_MANO.update(claros_a_mano(reglas))
        generadas = []
        procesar_reglas(reglas, generadas)
        if generadas:
            total += len(generadas)
            rel = os.path.relpath(ruta, RAIZ).replace(os.sep, '/')
            partes.append(f'/* --- {rel} --- */' + NL + (NL + NL).join(generadas))
    if not solo_ver:
        cabecera = NL.join([
            '/* Modo claro de los estilos escritos dentro de las páginas (<style> en .razor).',
            '   GENERADO por tools/modo_claro/generar_claro.py: no editar a mano; los ajustes manuales van en',
            '   alfadesign-claro.css. */', '', ''])
        open(HOJA_PAGINAS, 'w', encoding='utf-8', newline=NL).write(cabecera + (NL + NL).join(partes) + NL)
    SOLO_CON_CLASE = False
    return total


def main():
    solo_ver = '--ver' in sys.argv
    for rel in CLAROS_GLOBALES:
        css = quitar_bloque(open(os.path.join(RAIZ, rel), encoding='utf-8-sig').read())
        for k, v in claros_a_mano(tinycss2.parse_stylesheet(css, skip_whitespace=True, skip_comments=True)).items():
            A_MANO_GLOBAL.setdefault(k, set()).update(v)
    total_reglas = total_archivos = 0
    for ruta in archivos():
        if not os.path.exists(ruta):
            continue
        crudo = open(ruta, 'rb').read()
        bom = crudo.startswith(b'\xef\xbb\xbf')
        texto = crudo.decode('utf-8-sig')
        crlf = '\r\n' in texto
        base = quitar_bloque(texto.replace('\r\n', '\n'))
        reglas = tinycss2.parse_stylesheet(base, skip_whitespace=True, skip_comments=True)
        A_MANO.clear()
        A_MANO.update({k: set(v) for k, v in A_MANO_GLOBAL.items()})
        for k, v in claros_a_mano(reglas).items():
            A_MANO.setdefault(k, set()).update(v)
        generadas = []
        procesar_reglas(reglas, generadas)
        if generadas:
            total_archivos += 1
            total_reglas += len(generadas)
        if solo_ver or (not generadas and INICIO not in texto):
            continue
        nuevo = base.rstrip() + '\n'
        if generadas:
            nuevo += '\n' + INICIO + '\n' + '\n\n'.join(generadas) + '\n' + FIN + '\n'
        if crlf:
            nuevo = nuevo.replace('\n', '\r\n')
        if nuevo != texto:
            open(ruta, 'wb').write((b'\xef\xbb\xbf' if bom else b'') + nuevo.encode('utf-8'))
    print(f'archivos con modo claro generado: {total_archivos}, reglas: {total_reglas}')
    print(f'reglas de estilos dentro de páginas: {generar_paginas(solo_ver)}')


if __name__ == '__main__':
    main()
