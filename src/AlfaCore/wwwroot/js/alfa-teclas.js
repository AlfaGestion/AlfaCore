// Teclas comunes de todo AlfaCore, como en Alfa Gestión (pedido de Alberto, 2026-12-23): F2 graba, Enter = Tab y
// F4 consulta clientes, artículos o proveedores (Enter y F4, más abajo).
// F2 graba: acciona el botón de grabar de la ventana que esté abierta arriba de todo o, si no hay ventana, el de la
// pantalla. Si hay una ventana abierta y no tiene botón de grabar, F2 no hace nada: nunca graba la pantalla de atrás.
// Qué botón se acciona:
//   1. El marcado con data-f2 (si hay varios visibles, el último: es el de más arriba).
//   2. Si no hay ninguno marcado, el que dice Guardar…, Grabar…, Aceptar o Confirmar. Si hay más de uno, el de la
//      sección donde está el cursor y, si no, el principal; si sigue sin quedar uno solo, no acciona ninguno (mejor no grabar que grabar otra cosa).
//   data-f2="false" deja a un botón afuera (las confirmaciones de borrar o anular: F2 nunca borra).
// Las pantallas que ya manejan F2 por su cuenta (carga de comprobantes, de compras, punto de venta) cortan la tecla
// antes, y este manejador no actúa (escucha en window, después que todas, y respeta defaultPrevented).
window.alfaTeclas = (function () {
    const MODALES = [
        '[aria-modal="true"]', '[role="dialog"]', '[role="alertdialog"]', 'dialog[open]',
        '[class*="modal-backdrop"]', '[class*="modal-overlay"]', '.alfa-dialog__backdrop'
    ].join(',');
    const NO_MODALES = '[class*="popover"], [class*="dropdown"], [class*="menu"], [role="menu"], [role="listbox"]';
    const PRINCIPAL = '.alfa-button--primary, .btn--primary, .btn-primary, .main-page-header__action--primary';

    function visible(el) {
        return el.getClientRects().length > 0 && !el.closest('[hidden], [aria-hidden="true"], [inert]');
    }

    function normalizar(texto) {
        return (texto || '').normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/\s+/g, ' ').trim().toLowerCase();
    }

    // "Guardar", "Guardar cambios", "Grabar factura", "Aceptar", "Confirmar"; no "Salir sin guardar".
    function esDeGrabar(boton) {
        const texto = normalizar(boton.innerText || boton.value || boton.getAttribute('aria-label'));
        if (!texto || /\bsin\b/.test(texto)) return false;
        return /^(guardar|grabar)\b/.test(texto) || texto === 'aceptar' || texto === 'confirmar';
    }

    // La ventana abierta de más arriba (la última visible en la página), o null si no hay ninguna.
    // Algunas ventanas tienen el fondo oscuro aparte, vacío, y el contenido al lado (Tareas, Calendario): ahí la
    // ventana es lo que sigue al fondo.
    function ventanaActiva() {
        const abiertas = Array.from(document.querySelectorAll(MODALES))
            .filter(el => visible(el) && !el.matches(NO_MODALES));
        if (!abiertas.length) return null;
        const ventana = abiertas[abiertas.length - 1];
        if (ventana.querySelector('button, input, select, textarea')) return ventana;
        const siguiente = ventana.nextElementSibling;
        return siguiente && visible(siguiente) ? siguiente : ventana.parentElement;
    }

    // Con varios botones de grabar (una pantalla con dos secciones, cada una con su Guardar), el de la sección
    // donde está el cursor.
    function elDeLaSeccionActiva(candidatos) {
        let nodo = document.activeElement;
        if (!nodo || nodo === document.body) return null;
        for (nodo = nodo.parentElement; nodo && nodo !== document.body; nodo = nodo.parentElement) {
            const adentro = candidatos.filter(b => nodo.contains(b));
            if (adentro.length === 1) return adentro[0];
            if (adentro.length > 1) return null;
        }
        return null;
    }

    function botonDeGrabar() {
        const ventana = ventanaActiva();
        const enAlcance = b => ventana ? ventana.contains(b) : !b.closest(MODALES);
        const botones = Array.from(document.querySelectorAll('button, input[type="submit"], input[type="button"], [role="button"]'))
            .filter(b => visible(b) && enAlcance(b));

        const marcados = botones.filter(b => b.hasAttribute('data-f2') && b.getAttribute('data-f2') !== 'false');
        if (marcados.length) return marcados[marcados.length - 1];

        // data-f2="false" excluye al botón (por ejemplo, confirmar un borrado: F2 nunca borra).
        const candidatos = botones.filter(b => b.getAttribute('data-f2') !== 'false' && esDeGrabar(b));
        if (candidatos.length === 1) return candidatos[0];
        if (candidatos.length > 1) {
            const cercano = elDeLaSeccionActiva(candidatos);
            if (cercano) return cercano;
        }
        const principales = candidatos.filter(b => b.matches(PRINCIPAL));
        if (principales.length === 1) return principales[0];
        return null;
    }

    // Lo recién tipeado se confirma antes de grabar: los campos avisan su valor al perder el foco.
    function confirmarCampoActivo() {
        const campo = document.activeElement;
        if (campo && campo.matches('input, textarea, select')) {
            campo.blur();
            campo.focus();
        }
    }

    function alPresionar(event) {
        if (event.key !== 'F2' || event.defaultPrevented || event.ctrlKey || event.altKey || event.metaKey || event.shiftKey) return;
        event.preventDefault();
        if (event.repeat) return;
        const boton = botonDeGrabar();
        if (!boton || boton.disabled || boton.getAttribute('aria-disabled') === 'true') return;
        confirmarCampoActivo();
        boton.click();
    }

    // ---- Enter = Tab (2026-12-23) ----
    // Enter avanza al campo siguiente, igual que Tab: el campo que se deja avisa su valor al perder el foco, así que
    // valida lo mismo (código de cliente, de artículo...). No actúa:
    //   - en textos de varias líneas, botones, enlaces ni buscadores (type="search", encabezado de la pantalla);
    //   - en un campo con lista abierta (aria-expanded="true");
    //   - donde la pantalla ya usa las teclas: el campo o un contenedor suyo tiene su propio manejador de teclas en
    //     Blazor (@onkeydown/@onkeyup/@onkeypress), como el buscador de cliente o la grilla de la carga de comprobantes;
    //   - con data-enter="propio" en el campo o un contenedor. data-enter="tab" lo fuerza aunque haya manejador.
    // En un formulario, Enter en el último campo hace lo de siempre (por ejemplo, ingresar en el login).
    const CAMPOS = 'input:not([type="hidden"]):not([type="button"]):not([type="submit"]):not([type="reset"]):not([type="image"]):not([type="file"]), select, textarea';
    const SIN_ENTER_TAB = '[data-enter="propio"], input[type="search"], [role="search"], .main-page-header, .vc-dialogo, [contenteditable="true"]';
    const RAICES = new Set([document.documentElement, document.body]);

    function manejaTeclas(el) {
        for (const clave in el) {
            if (clave.indexOf('_blazorEvents_') !== 0) continue;
            const handlers = el[clave] && el[clave].handlers;
            if (handlers && (handlers.keydown || handlers.keyup || handlers.keypress)) return true;
        }
        return false;
    }

    // ¿La pantalla ya usa las teclas en este campo? Mira el campo y sus contenedores hasta la ventana o la página.
    function tieneTeclasPropias(campo, hasta) {
        for (let el = campo; el && !RAICES.has(el); el = el.parentElement) {
            if (el.getAttribute && el.getAttribute('data-enter') === 'tab') return false;
            if (manejaTeclas(el)) return true;
            if (el === hasta) break;
        }
        return false;
    }

    function seMueveConEnter(campo) {
        if (!(campo instanceof HTMLInputElement || campo instanceof HTMLSelectElement)) return false;
        if (campo.closest(SIN_ENTER_TAB)) return false;
        if (campo.getAttribute('aria-expanded') === 'true') return false;
        return true;
    }

    function enfocable(el) {
        if (!visible(el) || el.disabled || el.readOnly || el.tabIndex < 0 || el.closest('[data-enter="saltar"]')) return false;
        // Dentro de una sección plegada (<details> cerrado) o invisible por estilo: no recibe el foco.
        const plegado = el.closest('details:not([open])');
        if (plegado && !el.closest('summary')) return false;
        if (typeof el.checkVisibility === 'function' && !el.checkVisibility({ visibilityProperty: true, opacityProperty: false })) return false;
        return true;
    }

    // La zona de la pantalla del campo: el panel lateral donde está o, si no, el contenido principal (sin paneles
    // laterales como el de tareas rápidas).
    function zonaDe(el) {
        const lateral = el.closest('aside');
        if (lateral) return lateral;
        let principal = null;
        for (let m = el.closest('main'); m; m = m.parentElement && m.parentElement.closest('main')) principal = m;
        return principal;
    }

    // El campo que sigue en el orden de la página, dentro de la misma ventana o, sin ventana, en la misma zona de la
    // pantalla (sin entrar a ventanas ni pasar a un panel lateral).
    function campoSiguiente(campo, alcance) {
        const zona = alcance ? null : zonaDe(campo);
        const enAlcance = el => alcance ? alcance.contains(el) : !el.closest(MODALES) && zonaDe(el) === zona;
        const campos = Array.from((alcance || document).querySelectorAll(CAMPOS)).filter(el => enAlcance(el) && enfocable(el));
        for (const el of campos) {
            if (el !== campo && (campo.compareDocumentPosition(el) & Node.DOCUMENT_POSITION_FOLLOWING)) return el;
        }
        return null;
    }

    function alPresionarEnter(event) {
        if (event.key !== 'Enter' || event.defaultPrevented || event.isComposing
            || event.ctrlKey || event.altKey || event.metaKey || event.shiftKey) return;
        const campo = event.target;
        if (!seMueveConEnter(campo)) return;
        const ventana = ventanaActiva();
        if (ventana && !ventana.contains(campo)) return;
        if (tieneTeclasPropias(campo, ventana)) return;

        const siguiente = campoSiguiente(campo, ventana);
        const formulario = campo.form;
        // En un formulario, el último campo deja que Enter envíe (login, buscadores con botón).
        if (formulario && (!siguiente || !formulario.contains(siguiente))) return;
        if (!siguiente) return;
        event.preventDefault();
        siguiente.focus();
        if (typeof siguiente.select === 'function' && siguiente instanceof HTMLInputElement
            && /^(text|number|tel|email|url|password|)$/.test(siguiente.type)) {
            try { siguiente.select(); } catch (e) { /* algunos tipos no permiten seleccionar */ }
        }
    }

    // ---- F4 = consultar clientes, artículos o proveedores (2026-12-23) ----
    // La ventana es una sola para toda la sesión (ConsultaRapidaHost, en el layout).
    //   - Campo marcado con data-f4="clientes|articulos|proveedores" (o un contenedor suyo): abre la consulta con lo
    //     escrito y, al elegir, escribe el código en el campo como si se hubiera tipeado (la pantalla lo valida igual).
    //   - data-f4-propio: el componente maneja F4 él mismo (AlfaLookup y LookupAutocomplete con ConsultaF4).
    //   - Fuera de un campo (en el listado o el buscador del encabezado), sin ventana abierta: si la pantalla es un
    //     maestro (Clientes, Proveedores, Artículos), abre la consulta y después lo elegido.
    // Las cargas de comprobantes de ventas y compras tienen su propio F4 y cortan la tecla antes.
    let consulta = null;

    function registrarConsulta(referencia) { consulta = referencia; }

    function escribirEnCampo(campo, valor) {
        const proto = campo instanceof HTMLTextAreaElement ? HTMLTextAreaElement.prototype : HTMLInputElement.prototype;
        const setter = Object.getOwnPropertyDescriptor(proto, 'value').set;
        setter.call(campo, valor);
        campo.dispatchEvent(new Event('input', { bubbles: true }));
        campo.dispatchEvent(new Event('change', { bubbles: true }));
        campo.focus();
        if (typeof campo.select === 'function') { try { campo.select(); } catch (e) { /* tipos sin selección */ } }
    }

    async function alPresionarF4(event) {
        if (event.key !== 'F4' || event.defaultPrevented || event.ctrlKey || event.altKey || event.metaKey || event.shiftKey) return;
        if (!consulta) return;
        const objetivo = event.target instanceof Element ? event.target : null;
        if (objetivo && objetivo.closest('.vc-dialogo, [data-f4-propio]')) return;
        const marcado = objetivo && objetivo.closest('[data-f4]');
        if (marcado) {
            event.preventDefault();
            if (event.repeat) return;
            const campo = marcado.matches('input, textarea') ? marcado : marcado.querySelector('input:not([type="hidden"]), textarea');
            try {
                const clave = await consulta.invokeMethodAsync('ConsultarCampoAsync', marcado.getAttribute('data-f4'), campo ? campo.value : '');
                if (campo && clave !== null && clave !== undefined) escribirEnCampo(campo, clave);
                else if (campo) campo.focus();
            } catch (e) { /* circuito cerrado */ }
            return;
        }
        if (ventanaActiva()) return;
        // Dentro de un formulario que se está cargando, F4 no abre otro registro (se perdería lo cargado): solo desde
        // el listado o el buscador del encabezado.
        if (objetivo && objetivo.matches('input, select, textarea') && !objetivo.closest('.main-page-header')) return;
        event.preventDefault();
        if (event.repeat) return;
        consulta.invokeMethodAsync('ConsultarPantallaAsync').catch(() => { });
    }

    window.addEventListener('keydown', alPresionar);
    window.addEventListener('keydown', alPresionarF4);
    // Enter escucha en captura, antes que el navegador envíe un formulario o haga clic en un botón por defecto; los
    // manejadores propios de la pantalla se detectan arriba (tieneTeclasPropias), no por el orden.
    document.addEventListener('keydown', alPresionarEnter, true);

    return { registrarConsulta: registrarConsulta, botonDeGrabar: botonDeGrabar, campoSiguiente: campoSiguiente, seMueveConEnter: seMueveConEnter, tieneTeclasPropias: tieneTeclasPropias, ventanaActiva: ventanaActiva };
})();
