// Seleccionar texto arrastrando desde adentro de una ventana y soltar el mouse afuera (sobre el fondo oscuro)
// puede generar un click en el ancestro común, que suele ser el fondo que cierra la ventana.
// Si el gesto empezó en un campo de texto, el click en el ancestro no fue directo al fondo,
// incluso si el navegador no expone el rango seleccionado (por ejemplo, en un campo de correo).
(function () {
    let elementoApretado = null;

    window.addEventListener('mousedown', function (e) {
        if (e.button === 0)
            elementoApretado = e.target;
    }, true);

    window.addEventListener('click', function (e) {
        const inicio = elementoApretado;
        elementoApretado = null;
        if (e.detail === 0 || !inicio || inicio === e.target || !(e.target instanceof Node) || !e.target.contains(inicio))
            return;

        const inicioEnCampoDeTexto = inicio instanceof HTMLTextAreaElement
            || (inicio instanceof HTMLInputElement
                && (inicio.selectionStart !== null || inicio.type === 'email' || inicio.type === 'number'));
        const seleccion = window.getSelection();
        if (!inicioEnCampoDeTexto && (!seleccion || seleccion.isCollapsed || !seleccion.toString().trim()))
            return;

        // En la fase de captura de window: ni Blazor ni otros scripts llegan a ver este click.
        e.stopImmediatePropagation();
        e.preventDefault();
    }, true);
})();
