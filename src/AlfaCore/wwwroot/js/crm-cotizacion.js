window.crmCotizacion = {
    setHtml: function (el, html) {
        if (el) el.innerHTML = html || '';
    },
    getHtml: function (el) {
        return el ? el.innerHTML : '';
    },
    exec: function (command) {
        document.execCommand(command, false, null);
    },
    insertText: function (text) {
        document.execCommand('insertText', false, text);
    },
    focus: function (el) {
        if (el) el.focus();
    },
    copy: function (text) {
        if (navigator.clipboard && navigator.clipboard.writeText) {
            navigator.clipboard.writeText(text).catch(function () { });
        } else {
            var ta = document.createElement('textarea');
            ta.value = text;
            document.body.appendChild(ta);
            ta.select();
            try { document.execCommand('copy'); } catch (e) { }
            document.body.removeChild(ta);
        }
    },
    insertImage: function (el) {
        if (!el) return;
        var input = document.createElement('input');
        input.type = 'file';
        input.accept = 'image/*';
        input.onchange = function () {
            var file = input.files && input.files[0];
            if (!file) return;
            var reader = new FileReader();
            reader.onload = function () {
                el.focus();
                var img = '<img src="' + reader.result + '" style="max-width:100%;height:auto;" />';
                document.execCommand('insertHTML', false, img);
            };
            reader.readAsDataURL(file);
        };
        input.click();
    }
};

// Tablero de CRM: el navegador solo dispara "drop" si algún dragover hace preventDefault. El
// @ondragover:preventDefault de Blazor no alcanzaba (la tarjeta se arrastraba pero nunca se
// soltaba en otra etapa); acá se acepta el arrastre dentro del tablero y el drop lo sigue
// resolviendo Crm.razor (mover oportunidad o reordenar etapas).
// Uso genérico: cualquier contenedor con el atributo data-alfa-dropzone recibe el mismo trato
// (ej. reordenar el catálogo Top en PuntoVentaAdministracion.razor); el drop lo resuelve Blazor.
var ALFA_DROPZONE_SELECTOR = '.crm-kanban, [data-alfa-dropzone]';
document.addEventListener('dragstart', function (e) {
    // Firefox no inicia el arrastre si no hay datos en el dataTransfer.
    if (e.target && e.target.closest && e.target.closest('[data-alfa-dropzone]') && e.dataTransfer) {
        e.dataTransfer.effectAllowed = 'move';
        try { e.dataTransfer.setData('text/plain', 'alfa-reorder'); } catch (err) { }
    }
});
document.addEventListener('dragover', function (e) {
    if (e.target && e.target.closest && e.target.closest(ALFA_DROPZONE_SELECTOR)) {
        e.preventDefault();
        if (e.dataTransfer) e.dataTransfer.dropEffect = 'move';
    }
});
document.addEventListener('drop', function (e) {
    if (e.target && e.target.closest && e.target.closest(ALFA_DROPZONE_SELECTOR)) {
        e.preventDefault();
    }
});
