# partes_hook.py - parte de horas obligatorio en las sesiones de Claude Code de este repositorio.
#
# Los hooks de .claude/settings.json llaman a este archivo, que pasa el evento a la herramienta comun
# de partes de horas (NMC_CONT_DEV\Soporte\herramientas\partes.py): pregunta tecnico + cliente al
# empezar, mide el tiempo y envia el parte en BORRADOR a AlfaCore.
#
# partes.py se busca en la variable de entorno ALFAPARTES_PY o en la ruta del server de desarrollo.
# Si en este equipo no esta, igual se le pide a la IA que pregunte tecnico y cliente y avise que el
# parte no se registra. Nunca corta la sesion: siempre sale con codigo 0.
#
# Uso (lo ejecuta Claude Code): python .claude/hooks/partes_hook.py inicio|prompt|turno|fin
import json
import os
import subprocess
import sys

RUTA_SERVER = r'C:\NETSISTEMAS\SISTEMAS\NwSistemas\NMC_CONT_DEV\Soporte\herramientas\partes.py'
EVENTOS = {'inicio': 'SessionStart', 'prompt': 'UserPromptSubmit', 'turno': 'Stop', 'fin': 'SessionEnd'}


def ubicar_partes():
    for p in (os.environ.get('ALFAPARTES_PY') or '', RUTA_SERVER):
        if p and os.path.isfile(p):
            return p
    return ''


def main():
    nombre = sys.argv[1] if len(sys.argv) > 1 else ''
    if nombre not in EVENTOS:
        return
    try:
        datos = sys.stdin.buffer.read()
    except OSError:
        datos = b''
    partes = ubicar_partes()
    if partes:
        try:
            r = subprocess.run([sys.executable, partes, 'hook', nombre], input=datos,
                               capture_output=True, timeout=55)
            sys.stdout.buffer.write(r.stdout)
        except (OSError, subprocess.SubprocessError):
            pass
        return
    if nombre == 'inicio':  # sin la herramienta no hay estado: se avisa una vez por sesion
        texto = ('[Parte de horas] En este equipo no esta la herramienta de partes de horas (partes.py; se '
                 'busca en la variable ALFAPARTES_PY o en %s). ANTES de cualquier otra cosa preguntale al '
                 'tecnico su nombre y para que cliente trabaja (y ticket si hay; trabajo propio de Alfa = '
                 'INTERNO), y avisale que el parte de esta sesion NO se esta registrando: tiene que cargarlo a '
                 'mano en AlfaCore o configurar ALFAPARTES_PY con la ruta de partes.py.' % RUTA_SERVER)
        print(json.dumps({'hookSpecificOutput': {'hookEventName': EVENTOS[nombre], 'additionalContext': texto}},
                         ensure_ascii=False))


if __name__ == '__main__':
    try:
        main()
    except Exception:  # el parte nunca tiene que frenar la sesion
        pass
    sys.exit(0)
