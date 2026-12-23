// Teclas comunes de todo AlfaCore, como en Alfa Gestión (pedido de Alberto, 2026-12-23).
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

    window.addEventListener('keydown', alPresionar);

    return { botonDeGrabar: botonDeGrabar };
})();
