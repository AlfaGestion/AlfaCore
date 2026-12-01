// Reordenar elementos arrastrando (genérico). Todo el arrastre ocurre en el navegador: durante el movimiento
// no hay viajes al servidor, y al soltar se informa UNA vez el orden final de las claves a Blazor.
// Uso: el contenedor lo crea el componente AlfaSortable; cada hijo directo lleva data-sort-key y draggable="true".
window.alfaSortable = (function () {
    var instancias = new WeakMap();

    function fila(el, objetivo) {
        var r = objetivo && objetivo.closest ? objetivo.closest('[data-sort-key]') : null;
        return r && r.parentElement === el ? r : null;
    }

    function limpiar(el) {
        el.querySelectorAll('.is-drop-before,.is-drop-after,.is-dragging').forEach(function (x) {
            x.classList.remove('is-drop-before', 'is-drop-after', 'is-dragging');
        });
    }

    function attach(el, ref) {
        if (!el || instancias.has(el)) return;
        var arrastrada = null, destino = null, despues = false;

        function onDragStart(e) {
            var r = fila(el, e.target);
            if (!r) return;
            arrastrada = r.dataset.sortKey;
            if (e.dataTransfer) {
                e.dataTransfer.effectAllowed = 'move';
                try { e.dataTransfer.setData('text/plain', arrastrada); } catch (err) { }
            }
            r.classList.add('is-dragging');
        }
        function onDragOver(e) {
            if (arrastrada === null) return;
            e.preventDefault();
            if (e.dataTransfer) e.dataTransfer.dropEffect = 'move';
            el.querySelectorAll('.is-drop-before,.is-drop-after').forEach(function (x) { x.classList.remove('is-drop-before', 'is-drop-after'); });
            var r = fila(el, e.target);
            destino = null;
            if (r && r.dataset.sortKey !== arrastrada) {
                var caja = r.getBoundingClientRect();
                despues = e.clientY > caja.top + caja.height / 2;
                r.classList.add(despues ? 'is-drop-after' : 'is-drop-before');
                destino = r;
            }
        }
        function onDrop(e) {
            if (arrastrada === null) return;
            e.preventDefault();
            var origen = arrastrada, objetivo = destino, tras = despues;
            limpiar(el);
            arrastrada = null; destino = null;
            if (!objetivo) return;
            var claves = Array.prototype.slice.call(el.children)
                .map(function (x) { return x.dataset ? x.dataset.sortKey : undefined; })
                .filter(function (k) { return k !== undefined && k !== origen; });
            var i = claves.indexOf(objetivo.dataset.sortKey);
            claves.splice(tras ? i + 1 : i, 0, origen);
            ref.invokeMethodAsync('OnSorted', claves);
        }
        function onDragEnd() { limpiar(el); arrastrada = null; destino = null; }

        el.addEventListener('dragstart', onDragStart);
        el.addEventListener('dragover', onDragOver);
        el.addEventListener('drop', onDrop);
        el.addEventListener('dragend', onDragEnd);
        instancias.set(el, function () {
            el.removeEventListener('dragstart', onDragStart);
            el.removeEventListener('dragover', onDragOver);
            el.removeEventListener('drop', onDrop);
            el.removeEventListener('dragend', onDragEnd);
        });
    }

    function dispose(el) {
        var quitar = el && instancias.get(el);
        if (quitar) { quitar(); instancias.delete(el); }
    }

    return { attach: attach, dispose: dispose };
})();
