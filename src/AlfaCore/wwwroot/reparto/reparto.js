// Página del chofer. Todo lo que marca se guarda primero en el teléfono (cola) y después se manda, en orden; sin señal queda esperando.
(function () {
    'use strict';
    var base = location.pathname.replace(/\/+$/, ''), clave = base.slice(-24), app = document.getElementById('app');
    var K = { datos: 'reparto.datos.' + clave, cola: 'reparto.cola.' + clave };
    var MOTIVOS = ['Estaba cerrado', 'No había quien reciba', 'No quiso recibir', 'La dirección está mal', 'No llegué a tiempo', 'Otro'];
    var datos = leer(K.datos, null), cola = leer(K.cola, []);
    var abierta = null, ultima = null, vigilando = null, sinPermiso = false, mandando = false, sinSenal = false, vencido = false, aviso = '', ultimoEnvioPosicion = 0, pantalla = null, envios = 0;

    function leer(k, otro) { try { return JSON.parse(localStorage.getItem(k)) || otro; } catch (e) { return otro; } }
    function guardar(k, v) { try { localStorage.setItem(k, JSON.stringify(v)); return true; } catch (e) { return false; } }

    // ── Estado ─────────────────────────────────────────────────────────────────────────────────

    // Lo que se ve es lo del servidor más lo que todavía no se mandó.
    function aplicar(d, e) {
        if (e.tipo === 'inicio') { d.iniciado = true; d.terminado = false; }
        if (e.tipo === 'fin') d.terminado = true;
        if (e.tipo === 'entrega') d.paradas.forEach(function (p) {
            if (p.clave === e.clave) { p.estado = e.estado; p.motivo = e.motivo; p.recibio = e.recibio; p.observacion = e.observacion; p.hora = hora(new Date(e.t)); p.espera = true; }
        });
    }
    function vista() {
        if (!datos) return null;
        var d = JSON.parse(JSON.stringify(datos));
        cola.forEach(function (e) { aplicar(d, e); });
        return d;
    }
    function hora(f) { return ('0' + f.getHours()).slice(-2) + ':' + ('0' + f.getMinutes()).slice(-2); }

    // sinLugar: el aviso no se marca en el domicilio y la ubicación del teléfono no dice nada de esa parada.
    function anotar(e, sinLugar) {
        e.t = Date.now();
        e.id = e.t + '-' + Math.random().toString(36).slice(2, 8);
        if (!sinLugar && ultima && e.t - ultima.t < 120000) { e.lat = ultima.lat; e.lng = ultima.lng; e.precision = ultima.precision; }
        // De las posiciones sin mandar interesa solo la última.
        if (e.tipo === 'posicion') cola = cola.filter(function (x) { return x.tipo !== 'posicion' || x.enviando; });
        cola.push(e);
        if (!guardar(K.cola, cola)) aviso = 'El teléfono no deja guardar datos: no cierres esta página hasta que se envíe todo.';
        mandar();
    }

    // ── Servidor ───────────────────────────────────────────────────────────────────────────────

    function pedir(ruta, opciones) {
        var corte = new AbortController(), reloj = setTimeout(function () { corte.abort(); }, 20000);
        return fetch(base + ruta, Object.assign({ cache: 'no-store', signal: corte.signal }, opciones)).finally(function () { clearTimeout(reloj); });
    }

    async function mandar() {
        if (mandando || vencido || !cola.length) return;
        mandando = true;
        try {
            while (cola.length) {
                var lote = cola.slice(0, 50), ahora = Date.now();
                lote.forEach(function (e) { e.enviando = true; });
                var r = await pedir('/eventos', {
                    method: 'POST', headers: { 'Content-Type': 'application/json' },
                    body: JSON.stringify({ eventos: lote.map(function (e) { return { tipo: e.tipo, clave: e.clave || '', estado: e.estado || '', motivo: e.motivo, recibio: e.recibio, observacion: e.observacion, hace: Math.max(0, ahora - e.t), lat: e.lat, lng: e.lng, precision: e.precision }; }) })
                });
                if (r.status === 404) { vencido = true; break; }
                if (!r.ok) throw new Error(r.status);
                sinSenal = false;
                var rechazados = (await r.json()).rechazados || [];
                lote.forEach(function (e, i) { if (rechazados.indexOf(i) < 0 && datos) { aplicar(datos, e); datos.paradas.forEach(function (p) { delete p.espera; }); } });
                if (rechazados.some(function (i) { return lote[i].tipo !== 'posicion'; })) { aviso = 'La oficina cambió la guía y algo de lo que marcaste no se pudo guardar. Revisá las paradas.'; setTimeout(actualizar, 0); }
                var ids = lote.map(function (e) { return e.id; });
                cola = cola.filter(function (e) { return ids.indexOf(e.id) < 0; }); envios++;
                guardar(K.cola, cola); guardar(K.datos, datos);
            }
        } catch (x) { sinSenal = true; }
        finally { cola.forEach(function (e) { delete e.enviando; }); mandando = false; dibujar(); }
    }

    async function actualizar() {
        if (vencido) return;
        var antes = envios;
        try {
            var r = await pedir('/datos');
            if (r.status === 404) { vencido = true; localStorage.removeItem(K.datos); dejarDeVigilar(); dibujar(); return; }
            if (!r.ok) throw new Error(r.status);
            var nuevos = await r.json();
            // Si mientras tanto se mandó algo, esta respuesta puede ser de antes: se pide otra vez.
            if (envios !== antes) return actualizar();
            datos = nuevos; sinSenal = false; guardar(K.datos, datos);
        } catch (x) { sinSenal = true; }
        dibujar(); vigilar(); mandar();
    }

    // ── Ubicación: solo con el reparto en curso ────────────────────────────────────────────────

    function vigilar() {
        var d = vista(), corre = d && d.abierta && d.iniciado && !d.terminado && !vencido;
        if (corre && vigilando === null && 'geolocation' in navigator && window.isSecureContext) {
            vigilando = navigator.geolocation.watchPosition(function (p) {
                sinPermiso = false;
                ultima = { t: Date.now(), lat: p.coords.latitude, lng: p.coords.longitude, precision: Math.round(p.coords.accuracy) };
                if (ultima.t - ultimoEnvioPosicion >= 60000) { ultimoEnvioPosicion = ultima.t; anotar({ tipo: 'posicion' }); }
            }, function (e) { if (e.code === 1) { sinPermiso = true; dejarDeVigilar(); dibujar(); } }, { enableHighAccuracy: true, maximumAge: 30000, timeout: 60000 });
        } else if (!corre) dejarDeVigilar();
        if (corre) despierta(); else if (pantalla) { pantalla.release().catch(function () { }); pantalla = null; }
    }
    function dejarDeVigilar() { if (vigilando !== null) { navigator.geolocation.clearWatch(vigilando); vigilando = null; } }
    // Con la pantalla apagada el navegador deja de informar la posición.
    function despierta() {
        if (pantalla || !('wakeLock' in navigator) || document.visibilityState !== 'visible') return;
        navigator.wakeLock.request('screen').then(function (w) { pantalla = w; w.addEventListener('release', function () { pantalla = null; }); }).catch(function () { });
    }

    // ── Pantalla ───────────────────────────────────────────────────────────────────────────────

    // Todo texto entra como texto, nunca como HTML.
    function el(tag, atributos) {
        var n = document.createElement(tag), hijos = Array.prototype.slice.call(arguments, 2);
        Object.keys(atributos || {}).forEach(function (k) {
            var v = atributos[k];
            if (v === false || v === null || v === undefined) return;
            if (k.slice(0, 2) === 'on') n.addEventListener(k.slice(2), v); else n.setAttribute(k, v === true ? '' : v);
        });
        hijos.flat().forEach(function (h) { if (h !== null && h !== undefined && h !== false && h !== '') n.append(h); });
        return n;
    }
    function cant(x) { return Number(x).toLocaleString('es-AR', { maximumFractionDigits: 2 }); }
    var NOMBRE = { E: 'Entregado', P: 'Entregado en parte', N: 'No entregado' };

    function dibujar() {
        if (document.querySelector('dialog[open]')) return;
        var d = vista(), y = window.scrollY;
        if (!d) {
            app.replaceChildren(el('div', { class: 'vacio' }, el('h1', {}, vencido ? 'El enlace ya no está disponible' : 'No se pudo abrir el reparto'),
                el('p', {}, vencido ? 'Pedile a la oficina uno nuevo.' : 'Revisá la señal y probá otra vez.'),
                !vencido && el('button', { class: 'principal', onclick: actualizar }, 'Reintentar')));
            return;
        }
        var hechas = d.paradas.filter(function (p) { return p.estado; }).length, total = d.paradas.length;
        var marca = d.abierta && d.iniciado && !d.terminado && !vencido, sigue = d.paradas.find(function (p) { return !p.estado; });
        var pendientes = cola.filter(function (e) { return e.tipo !== 'posicion'; }).length;
        document.title = 'Reparto ' + d.guia;
        app.replaceChildren.apply(app, [
            el('header', {},
                el('p', { class: 'empresa' }, d.empresa), el('h1', {}, 'Reparto del ' + d.fecha),
                el('p', {}, ['Guía ' + d.guia, d.chofer, d.vehiculo].filter(Boolean).join(' · ')),
                el('div', { class: 'avance' }, el('progress', { max: Math.max(1, total), value: hechas, 'aria-label': 'Entregas marcadas' }), el('strong', {}, hechas + ' de ' + total))),
            el('div', { class: 'avisos', role: 'status' },
                vencido && el('p', { class: 'mal' }, 'Este enlace ya no está disponible. Pedile a la oficina uno nuevo.' + (pendientes ? ' Quedó sin enviar lo último que marcaste: avisales.' : '')),
                !vencido && !d.abierta && el('p', {}, 'La oficina cerró esta guía: ya no se puede marcar.'),
                !vencido && pendientes > 0 && el('p', { class: 'espera' }, sinSenal ? 'Sin señal. Lo que marcaste está guardado en el teléfono y se envía solo.' : 'Enviando…'),
                !vencido && !pendientes && sinSenal && el('p', { class: 'espera' }, 'Sin señal. Podés seguir marcando.'),
                marca && sinPermiso && el('p', {}, 'La ubicación está desactivada para esta página. Las entregas se registran igual.'),
                aviso && el('p', { class: 'mal' }, aviso + ' ', el('button', { class: 'enlace', onclick: function () { aviso = ''; dibujar(); } }, 'Entendido'))),
            d.abierta && !vencido && !d.iniciado && el('section', { class: 'inicio' },
                el('button', { class: 'principal', onclick: function () { anotar({ tipo: 'inicio' }); vigilar(); dibujar(); } }, 'Iniciar el reparto'),
                el('p', {}, 'Mientras dure el reparto y esta página esté abierta, la oficina ve tu ubicación. Se corta al terminarlo.')),
            el('ol', { class: 'paradas' }, d.paradas.map(function (p, i) { return parada(p, i, marca, abierta === null ? p === sigue : abierta === p.clave); })),
            marca && el('footer', {}, el('button', { class: sigue ? 'secundario' : 'principal', onclick: terminar }, 'Terminar el reparto')),
            d.terminado && d.abierta && !vencido && el('footer', {}, el('p', {}, 'Reparto terminado.'),
                el('button', { class: 'secundario', onclick: function () { anotar({ tipo: 'inicio' }); vigilar(); dibujar(); } }, 'Seguir repartiendo'))].filter(Boolean));
        window.scrollTo(0, y);
    }

    function parada(p, i, marca, ver) {
        var detalle = 'parada-' + i;
        return el('li', { class: (p.estado ? 'hecha estado-' + p.estado : '') + (ver ? ' ver' : '') },
            el('button', { class: 'cabeza', 'aria-expanded': ver ? 'true' : 'false', 'aria-controls': detalle, onclick: function () { abierta = ver ? '' : p.clave; dibujar(); } },
                el('span', { class: 'numero' }, String(i + 1)),
                el('span', { class: 'quien' }, el('strong', {}, p.nombre), el('span', {}, p.domicilio || 'Sin domicilio'),
                    p.estado ? el('span', { class: 'estado' }, NOMBRE[p.estado] + ' ' + p.hora + (p.espera ? ' · sin enviar' : '')) : p.llega && el('span', { class: 'llega' }, 'Llegada estimada ' + p.llega))),
            ver && el('div', { class: 'detalle', id: detalle },
                p.lugar && el('p', {}, 'Entrega: ' + p.lugar),
                p.recibe && el('p', {}, 'Recibe: ' + p.recibe),
                p.indicaciones && el('p', { class: 'indicacion' }, p.indicaciones),
                el('p', { class: 'gris' }, p.comprobantes + ' · ' + cant(p.bultos) + ' bultos · ' + cant(p.kilos) + ' kg'),
                p.motivo && el('p', {}, 'Motivo: ' + p.motivo), p.recibio && el('p', {}, 'Recibió: ' + p.recibio), p.observacion && el('p', {}, p.observacion),
                el('div', { class: 'botones' },
                    p.navegar && el('a', { class: 'secundario', href: p.navegar, target: '_blank', rel: 'noopener noreferrer' }, 'Cómo llegar'),
                    p.telefono && el('a', { class: 'secundario', href: 'tel:' + p.telefono }, 'Llamar')),
                marca && !p.estado && el('div', { class: 'botones' },
                    el('button', { class: 'bien', onclick: function () { marcar(p, true); } }, 'Entregado'),
                    el('button', { class: 'no', onclick: function () { marcar(p, false); } }, 'No entregado')),
                marca && p.estado && el('button', { class: 'enlace', onclick: function () { abierta = p.clave; anotar({ tipo: 'entrega', clave: p.clave, estado: '' }); dibujar(); } }, 'Corregir')));
    }

    function dialogo(titulo, contenido, texto, clase, aceptar) {
        var caja = el('dialog', { 'aria-label': titulo }), error = el('p', { class: 'mal', role: 'alert' });
        function cerrar() { caja.close(); caja.remove(); dibujar(); }
        caja.append(el('form', { method: 'dialog', onsubmit: function (e) { e.preventDefault(); var mal = aceptar(); if (mal) error.textContent = mal; else cerrar(); } },
            el('h2', {}, titulo), contenido, error,
            el('div', { class: 'botones' }, el('button', { type: 'button', class: 'secundario', onclick: cerrar }, 'Cancelar'), el('button', { type: 'submit', class: clase }, texto))));
        caja.addEventListener('cancel', function (e) { e.preventDefault(); cerrar(); });
        document.body.append(caja); caja.showModal();
    }
    function campo(texto, atributos) { var i = el('input', Object.assign({ type: 'text', autocomplete: 'off' }, atributos)); return { nodo: el('label', {}, texto, i), valor: function () { return i.value.trim(); } }; }
    function opcion(nombre, valor, texto, elegida) { return el('label', { class: 'opcion' }, el('input', { type: 'radio', name: nombre, value: valor, checked: elegida }), texto); }

    function elegido() { var x = document.querySelector('dialog input[type=radio]:checked'); return x ? x.value : ''; }

    function marcar(p, entregado) {
        var obs = campo('Observación (opcional)', { maxlength: 200 });
        function listo(estado, motivo, recibio) { abierta = null; anotar({ tipo: 'entrega', clave: p.clave, estado: estado, motivo: motivo, recibio: recibio, observacion: obs.valor() }); }
        if (entregado) {
            var obligatorio = datos.recibioObligatorio, quien = campo(obligatorio ? 'Quién recibió' : 'Quién recibió (opcional)', { maxlength: 60, autocapitalize: 'words' });
            dialogo(p.nombre, el('div', { class: 'campos' }, el('fieldset', {}, el('legend', {}, 'Qué se entregó'), opcion('que', 'E', 'Todo', true), opcion('que', 'P', 'Una parte')), quien.nodo, obs.nodo), 'Confirmar', 'bien', function () {
                if (elegido() === 'P' && !obs.valor()) return 'Escribí en la observación qué quedó sin entregar.';
                if (obligatorio && !quien.valor()) return 'Escribí quién recibió.';
                listo(elegido(), '', quien.valor());
            });
        } else dialogo(p.nombre, el('div', { class: 'campos' }, motivos('Por qué no se entregó'), obs.nodo), 'Confirmar', 'no', function () {
            var m = elegido(), mal = faltaMotivo(m, obs.valor());
            if (mal) return mal;
            listo('N', m, '');
        });
    }
    function motivos(titulo) { return el('fieldset', {}, el('legend', {}, titulo), MOTIVOS.map(function (m) { return opcion('motivo', m, m); })); }
    function faltaMotivo(m, observacion) { return !m ? 'Elegí un motivo.' : m === 'Otro' && !observacion ? 'Contá en la observación qué pasó.' : ''; }
    // Ninguna parada queda sin explicar: las que faltan se dan por no entregadas, con un motivo.
    function terminar() {
        function sinMarcar() { return vista().paradas.filter(function (p) { return !p.estado; }); }
        function fin() { anotar({ tipo: 'fin' }); setTimeout(vigilar, 0); }
        var faltan = sinMarcar(), una = faltan.length === 1;
        if (!faltan.length) return dialogo('Terminar el reparto', el('p', {}, 'Ya marcaste todas las paradas.'), 'Terminar', 'principal', fin);
        var obs = campo('Observación (opcional)', { maxlength: 200 });
        dialogo('Terminar el reparto', el('div', { class: 'campos' },
            el('p', {}, una ? 'Queda 1 parada sin marcar:' : 'Quedan ' + faltan.length + ' paradas sin marcar:'),
            el('ul', { class: 'faltan' }, faltan.map(function (p) { return el('li', {}, p.nombre); })),
            el('p', { class: 'gris' }, (una ? 'Se va a registrar como no entregada.' : 'Se van a registrar como no entregadas, con el mismo motivo.') + ' Si entregaste alguna, cancelá y marcala.'),
            motivos(una ? 'Por qué no se entregó' : 'Por qué no se entregaron'), obs.nodo), 'Terminar', 'no', function () {
            var m = elegido(), mal = faltaMotivo(m, obs.valor());
            if (mal) return mal;
            abierta = null;
            sinMarcar().forEach(function (p) { anotar({ tipo: 'entrega', clave: p.clave, estado: 'N', motivo: m, recibio: '', observacion: obs.valor() }, true); });
            fin();
        });
    }

    // ── Arranque ───────────────────────────────────────────────────────────────────────────────

    window.addEventListener('online', actualizar);
    document.addEventListener('visibilitychange', function () { if (document.visibilityState === 'visible') actualizar(); });
    setInterval(mandar, 15000);
    setInterval(function () { if (document.visibilityState === 'visible') actualizar(); }, 120000);
    if ('serviceWorker' in navigator) navigator.serviceWorker.register(base.slice(0, base.lastIndexOf('/')) + '/sw.js').then(function () { return navigator.serviceWorker.ready; }).then(function (r) {
        r.active.postMessage({ guardar: [location.href.split('#')[0]].concat(Array.prototype.map.call(document.querySelectorAll('script[src],link[rel=stylesheet]'), function (n) { return n.src || n.href; })) });
    }).catch(function () { });
    // Los repartos anteriores no quedan en el teléfono, salvo que tengan algo sin enviar.
    try { Object.keys(localStorage).forEach(function (k) { if (k.indexOf('reparto.datos.') === 0 && k !== K.datos && !leer(k.replace('.datos.', '.cola.'), []).length) localStorage.removeItem(k); }); } catch (e) { }
    if (datos) dibujar();
    actualizar();
})();
