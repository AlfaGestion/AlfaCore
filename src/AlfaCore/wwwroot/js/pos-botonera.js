// Gestos del modo edición de la botonera táctil del Punto de Venta: arrastrar y soltar, clic derecho y
// pulsación prolongada. Los botones editables llevan data-boton-tipo ("G" grupo, "R" rubro, "A" artículo) y data-boton-pos.
// Solo está activo mientras Blazor lo pide (modo edición); al servidor se avisa recién al soltar o abrir opciones.
window.alfaPosBotonera = (function () {
    var ref = null, origen = null, espera = null, inicio = null, ultimaApertura = 0, anularClic = false;

    function boton(objetivo) {
        return objetivo && objetivo.closest ? objetivo.closest('[data-boton-pos]') : null;
    }

    function datos(b) {
        return { tipo: b.getAttribute('data-boton-tipo'), pos: Number(b.getAttribute('data-boton-pos')) };
    }

    function limpiar() {
        document.querySelectorAll('[data-boton-pos].is-destino').forEach(function (x) { x.classList.remove('is-destino'); });
    }

    function abrir(b) {
        // Android dispara además "contextmenu" al mantener apretado: se abre una sola vez.
        if (Date.now() - ultimaApertura < 900) return;
        ultimaApertura = Date.now();
        var d = datos(b);
        ref.invokeMethodAsync('BotonOpciones', d.tipo, d.pos);
    }

    function cancelarEspera() {
        if (espera) clearTimeout(espera);
        espera = null;
    }

    var eventos = {
        dragstart: function (e) {
            var b = boton(e.target);
            if (!b) return;
            cancelarEspera();
            origen = datos(b);
            if (e.dataTransfer) {
                e.dataTransfer.effectAllowed = 'move';
                try { e.dataTransfer.setData('text/plain', String(origen.pos)); } catch (err) { }
            }
        },
        dragover: function (e) {
            var b = boton(e.target);
            if (!origen || !b || datos(b).tipo !== origen.tipo) return;
            e.preventDefault();
            limpiar();
            b.classList.add('is-destino');
        },
        drop: function (e) {
            var b = boton(e.target);
            if (!origen || !b) return;
            e.preventDefault();
            var d = datos(b), o = origen;
            origen = null;
            limpiar();
            if (d.tipo === o.tipo && d.pos !== o.pos) ref.invokeMethodAsync('BotonMovido', o.tipo, o.pos, d.pos);
        },
        dragend: function () { origen = null; limpiar(); },
        contextmenu: function (e) {
            var b = boton(e.target);
            if (!b) return;
            e.preventDefault();
            cancelarEspera();
            abrir(b);
        },
        pointerdown: function (e) {
            anularClic = false;
            var b = boton(e.target);
            if (!b || e.pointerType === 'mouse') return;
            cancelarEspera();
            inicio = { x: e.clientX, y: e.clientY };
            espera = setTimeout(function () { espera = null; anularClic = true; abrir(b); }, 600);
        },
        pointermove: function (e) {
            if (espera && inicio && Math.abs(e.clientX - inicio.x) + Math.abs(e.clientY - inicio.y) > 12) cancelarEspera();
        },
        pointerup: cancelarEspera,
        pointercancel: cancelarEspera,
        click: function (e) {
            // El clic que sigue a una pulsación prolongada no debe además seleccionar el botón.
            if (!anularClic || !boton(e.target)) return;
            anularClic = false;
            e.preventDefault();
            e.stopPropagation();
        }
    };

    function desactivar() {
        if (!ref) return;
        Object.keys(eventos).forEach(function (n) { document.removeEventListener(n, eventos[n], true); });
        cancelarEspera();
        limpiar();
        ref = null;
        origen = null;
    }

    function activar(dotnet) {
        desactivar();
        ref = dotnet;
        Object.keys(eventos).forEach(function (n) { document.addEventListener(n, eventos[n], true); });
    }

    return { activar: activar, desactivar: desactivar };
})();
