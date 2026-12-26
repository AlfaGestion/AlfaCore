// Carga directa de comprobantes (Ventas), teclas como en Alfa Gestión (2026-12-18):
// - F4 abre la ventana de consulta del campo donde está el cursor (en Alfa era F5, que en el navegador recarga la
//   página): en Cliente, la de clientes; en el resto, la de artículos. F5 hace lo mismo para que no recargue.
// - F2 graba, como en Alfa: hace lo mismo que el botón principal (Validar y, ya validado, Emitir/Grabar).
// Además mueve el foco entre los campos de la grilla.
window.cargaDirecta = (function () {
    let handler = null;

    function init(dotNetRef) {
        dispose();
        handler = function (event) {
            if ((event.key !== 'F2' && event.key !== 'F4' && event.key !== 'F5') || event.ctrlKey || event.altKey || event.metaKey) return;
            const target = event.target instanceof Element ? event.target : null;
            // Dentro de la ventana de consulta (u otra ventana) las teclas son de esa ventana (F4/F5 agregan el filtro).
            if (target && target.closest('.vc-dialogo, [role="dialog"]')) { if (event.key === 'F5') event.preventDefault(); return; }
            event.preventDefault();
            event.stopPropagation();
            if (event.key === 'F2') { dotNetRef.invokeMethodAsync('GrabarDesdeTeclado').catch(() => { }); return; }
            const enCliente = target && target.closest('.directa-cliente');
            dotNetRef.invokeMethodAsync(enCliente ? 'AbrirConsultaClientesDesdeTeclado' : 'AbrirBusquedaDesdeTeclado').catch(() => { });
        };
        document.addEventListener('keydown', handler, true);
    }

    function dispose() {
        if (handler) document.removeEventListener('keydown', handler, true);
        handler = null;
    }

    function focus(id) {
        // Reintenta unos cuadros: el campo puede habilitarse recién en el próximo render, y una ventana
        // (AlfaDialog) se enfoca a sí misma al abrir y le robaba el foco al buscador (2026-10-22).
        let intentos = 0, seleccionado = false;
        function intentar() {
            const el = document.getElementById(id);
            if (el && !el.disabled && document.activeElement !== el) {
                el.focus();
                // La fila de ingreso va al final: el visor baja para mostrar lo ultimo cargado sobre ella.
                const caja = el.closest('tr.directa-nueva') && el.closest('.directa-scroll');
                if (caja) caja.scrollTop = caja.scrollHeight;
                if (!seleccionado && typeof el.select === 'function') { el.select(); }
                seleccionado = true;
            } else if (el && document.activeElement === el) {
                seleccionado = true;
            }
            if (++intentos < 8) window.setTimeout(intentar, 50);
        }
        window.requestAnimationFrame(intentar);
    }

    function scrollIntoView(id) {
        const el = document.getElementById(id);
        if (el) el.scrollIntoView({ block: 'nearest' });
    }

    return { init: init, dispose: dispose, focus: focus, scrollIntoView: scrollIntoView };
})();
