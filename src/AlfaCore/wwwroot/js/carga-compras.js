// El movimiento de foco reutiliza cargaDirecta.focus (Ventas). Cada editor posee su handler;
// cerrar una página anterior no elimina los atajos de la nueva.
const handlers = new Map();
export function init(id, ref) {
    dispose(id);
    const handler = event => {
        if (!document.getElementById(id) || event.ctrlKey || event.altKey || event.metaKey) return;
        if (event.target?.dataset?.compraArticulos === id && ['ArrowUp', 'ArrowDown', 'Enter'].includes(event.key)) { event.preventDefault(); return; }
        // Tab en el código sin resolver: lo resuelve el servidor (como Enter) y lleva el foco a cantidad; sin esto el foco
        // saltaría primero al siguiente campo habilitado. Vacío o ya resuelto (cantidad habilitada), Tab navega normal.
        if (event.key === 'Tab' && !event.shiftKey && event.target?.id === id + '-codigo' && event.target.value.trim()
            && document.getElementById(id + '-cantidad')?.disabled) { event.preventDefault(); return; }
        // Teclas como en Alfa Gestión (2026-12-18): F4 abre la ventana de consulta del campo donde está el cursor (en Alfa
        // era F5, que en el navegador recarga): en Proveedor, la de proveedores; en el resto, la de artículos. F5 hace lo
        // mismo para que no recargue. F2 graba, como en Alfa (lo mismo que el botón "Registrar compra").
        // Dentro de una ventana (la consulta u otra), las teclas son de esa ventana: F4/F5 agregan el filtro.
        if (event.key !== 'F5' && event.key !== 'F4' && event.key !== 'F2') return;
        const target = event.target instanceof Element ? event.target : null;
        if (target && target.closest('.vc-dialogo, [role="dialog"]')) { if (event.key === 'F5') event.preventDefault(); return; }
        event.preventDefault();
        event.stopPropagation();
        if (event.key === 'F2') { ref.invokeMethodAsync('GrabarDesdeTeclado').catch(() => {}); return; }
        const enProveedor = target && target.closest('.compra-proveedor');
        ref.invokeMethodAsync(enProveedor ? 'BuscarProveedorDesdeTeclado' : 'BuscarArticuloDesdeTeclado').catch(() => {});
    };
    handlers.set(id, handler);
    document.addEventListener('keydown', handler, true);
}
export function dispose(id) {
    const handler = handlers.get(id);
    if (handler) document.removeEventListener('keydown', handler, true);
    handlers.delete(id);
}
