// Ventana de consulta (artículos, clientes, proveedores) como la de Alfa Gestión (2026-12-18).
// Las flechas mueven la fila elegida sin desplazar la página, la fila activa queda a la vista y al cerrar se leen
// los anchos que el usuario ajustó en los encabezados.
window.ventanaConsulta = (function () {
    const teclasGrilla = ['ArrowUp', 'ArrowDown', 'PageUp', 'PageDown', 'Home', 'End'];

    function init(grilla) {
        if (!grilla || grilla.__ventanaConsulta) return;
        grilla.__ventanaConsulta = true;
        grilla.addEventListener('keydown', function (e) {
            // F5 (costumbre de Alfa) agrega el filtro como F4: nunca recarga la página.
            if (e.key === 'F5') { e.preventDefault(); return; }
            // En un buscador de columna, Inicio/Fin mueven el cursor del texto; el resto de las flechas, la fila.
            const enCaja = e.target instanceof HTMLInputElement;
            if (enCaja && (e.key === 'Home' || e.key === 'End')) return;
            if (teclasGrilla.indexOf(e.key) >= 0) e.preventDefault();
        });
    }

    function focus(id) {
        // Reintenta unos cuadros: la ventana (AlfaDialog) se enfoca a sí misma al abrir.
        let intentos = 0;
        function intentar() {
            const el = document.getElementById(id);
            if (el && document.activeElement !== el) {
                el.focus();
                if (typeof el.select === 'function') el.select();
            }
            if (++intentos < 8) window.setTimeout(intentar, 40);
        }
        window.requestAnimationFrame(intentar);
    }

    function verFila(id) {
        const el = document.getElementById(id);
        if (el) el.scrollIntoView({ block: 'nearest' });
    }

    function sumar(cols) {
        return cols.reduce(function (s, c) { return s + (parseFloat(c.style.width) || 0); }, 0);
    }

    // Mide el ancho natural de cada columna (con los anchos configurados ya aplicados), lo deja fijo y activa el
    // arrastre del borde derecho de cada título. Desde ahí el ancho no cambia con el contenido: solo si se arrastra.
    function fijarAnchos(tablaId) {
        const tabla = document.getElementById(tablaId);
        if (!tabla) return;
        const cols = Array.from(tabla.querySelectorAll('colgroup col'));
        const ths = Array.from(tabla.querySelectorAll('thead tr:first-child th'));
        if (cols.length === 0 || cols.length !== ths.length) return;
        cols.forEach(function (c) { if (!(parseInt(c.dataset.config, 10) > 0)) c.style.width = ''; delete c.dataset.fijado; });
        tabla.style.tableLayout = 'auto';
        tabla.style.width = '';
        tabla.style.minWidth = '';
        // La configurada se respeta tal cual; el resto toma su ancho natural.
        const medidos = ths.map(function (th, i) {
            const config = parseInt(cols[i].dataset.config, 10);
            return config > 0 ? config : Math.max(48, Math.ceil(th.getBoundingClientRect().width));
        });
        cols.forEach(function (c, i) { c.style.width = medidos[i] + 'px'; });
        // Ya fija, la tabla mide la suma de sus columnas (no se estira al ancho de la ventana): el ancho que se ve
        // es el que se graba.
        tabla.style.minWidth = '0';
        tabla.style.width = sumar(cols) + 'px';
        tabla.style.tableLayout = 'fixed';

        ths.forEach(function (th, i) {
            const asa = th.querySelector('.vc-resize');
            if (!asa) return;
            asa.onclick = function (e) { e.stopPropagation(); };
            asa.onpointerdown = function (e) {
                e.preventDefault();
                e.stopPropagation();
                const col = cols[i];
                const x0 = e.clientX;
                const w0 = parseFloat(col.style.width) || th.getBoundingClientRect().width;
                asa.setPointerCapture(e.pointerId);
                th.classList.add('is-redimensionando');
                asa.onpointermove = function (ev) {
                    col.style.width = Math.max(40, Math.round(w0 + ev.clientX - x0)) + 'px';
                    col.dataset.fijado = '1';
                    tabla.style.width = sumar(cols) + 'px';
                };
                asa.onpointerup = asa.onpointercancel = function () {
                    asa.onpointermove = null;
                    th.classList.remove('is-redimensionando');
                };
            };
        });
    }

    // Ancho de cada columna de datos para grabar: el que el usuario arrastró, o el configurado (0 = automático).
    // No se devuelve el ancho medido: ese depende del contenido y no es una elección del usuario.
    function anchos(tablaId) {
        const tabla = document.getElementById(tablaId);
        if (!tabla) return [];
        return Array.from(tabla.querySelectorAll('colgroup col.vc-col')).map(function (c) {
            if (c.dataset.fijado === '1') return Math.round(parseFloat(c.style.width) || 0);
            return parseInt(c.dataset.config, 10) || 0;
        });
    }

    return { init: init, focus: focus, verFila: verFila, fijarAnchos: fijarAnchos, anchos: anchos };
})();
