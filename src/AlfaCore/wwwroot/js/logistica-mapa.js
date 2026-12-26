// Mapa de Google del recorrido de una guía de carga (LogisticaRecorrido.razor). El servidor manda los puntos ya ordenados; de acá
// vuelven dos cosas: un pin arrastrado y un clic en el mapa. La clave es de navegador: se restringe por dominio en Google Cloud.
window.alfaLogisticaMapa = (function () {
    var carga = null, mapas = new WeakMap();

    function cargar(clave) {
        if (window.google && window.google.maps && window.google.maps.Map) return Promise.resolve();
        if (carga) return carga;
        carga = new Promise(function (ok, mal) {
            window.__alfaMapaListo = function () { ok(); };
            var s = document.createElement('script');
            s.src = 'https://maps.googleapis.com/maps/api/js?key=' + encodeURIComponent(clave) + '&v=weekly&language=es&region=AR&loading=async&callback=__alfaMapaListo';
            s.async = true;
            s.onerror = function () { carga = null; s.remove(); mal(new Error('No se pudo cargar Google Maps.')); };
            document.head.appendChild(s);
        });
        return carga;
    }

    async function dibujar(el, ref, clave, datos) {
        if (!el) return false;
        // Google avisa por acá si la clave no sirve, está vencida o no admite este dominio.
        window.gm_authFailure = function () { ref.invokeMethodAsync('ClaveRechazada'); };
        await cargar(clave);
        if (!el.isConnected) return false;
        var m = mapas.get(el);
        if (!m) {
            m = {
                mapa: new google.maps.Map(el, { center: { lat: -34.6, lng: -58.45 }, zoom: 5, streetViewControl: false, mapTypeControl: false, clickableIcons: false, gestureHandling: 'cooperative' }),
                pines: [], linea: null, encuadre: ''
            };
            m.mapa.addListener('click', function (e) { ref.invokeMethodAsync('MapaTocado', e.latLng.lat(), e.latLng.lng()); });
            mapas.set(el, m);
        }
        m.pines.forEach(function (p) { p.setMap(null); });
        if (m.linea) m.linea.setMap(null);
        m.pines = datos.puntos.map(function (p) {
            var pin = new google.maps.Marker({
                map: m.mapa, position: { lat: p.lat, lng: p.lng }, title: p.titulo, draggable: datos.editable, zIndex: p.clave ? 1 : 2,
                label: { text: p.etiqueta, color: '#fff', fontSize: '12px', fontWeight: '600' },
                icon: { path: google.maps.SymbolPath.CIRCLE, scale: 13, fillColor: p.clave === '' ? '#1f2937' : p.estado === 'E' ? '#15803d' : p.estado === 'N' ? '#b91c1c' : p.estado === 'P' ? '#7c3aed' : p.confirmada ? '#1d4ed8' : '#b45309', fillOpacity: 1, strokeColor: '#fff', strokeWeight: 2 }
            });
            pin.addListener('dragend', function (e) { ref.invokeMethodAsync('PinMovido', p.clave, e.latLng.lat(), e.latLng.lng()); });
            return pin;
        });
        // El chofer va aparte: se mueve y no entra en el encuadre, para no cambiarle la vista a quien está mirando.
        if (datos.chofer) m.pines.push(new google.maps.Marker({
            map: m.mapa, position: { lat: datos.chofer.lat, lng: datos.chofer.lng }, title: datos.chofer.titulo, zIndex: 3,
            label: { text: '🚚', fontSize: '18px' }, icon: { path: google.maps.SymbolPath.CIRCLE, scale: 17, fillColor: '#fff', fillOpacity: 1, strokeColor: '#111827', strokeWeight: 3 }
        }));
        m.linea = new google.maps.Polyline({ map: m.mapa, path: datos.linea, strokeColor: '#1d4ed8', strokeOpacity: .7, strokeWeight: 3, icons: [{ icon: { path: google.maps.SymbolPath.FORWARD_CLOSED_ARROW, scale: 2.5 }, repeat: '90px', offset: '45px' }] });
        m.mapa.setOptions({ draggableCursor: datos.ubicando ? 'crosshair' : null });
        // Se vuelve a encuadrar solo si aparecen o se van puntos: al reordenar o mover un pin el usuario conserva su vista.
        var encuadre = datos.puntos.map(function (p) { return p.clave; }).sort().join('\n');
        if (datos.puntos.length && encuadre !== m.encuadre) {
            var caja = new google.maps.LatLngBounds();
            datos.puntos.forEach(function (p) { caja.extend({ lat: p.lat, lng: p.lng }); });
            if (datos.puntos.length === 1) { m.mapa.setCenter(caja.getCenter()); m.mapa.setZoom(15); }
            else m.mapa.fitBounds(caja, 48);
        }
        m.encuadre = encuadre;
        return true;
    }

    function centrar(el, lat, lng) {
        var m = el && mapas.get(el);
        if (!m) return;
        m.mapa.panTo({ lat: lat, lng: lng });
        if (m.mapa.getZoom() < 15) m.mapa.setZoom(15);
    }

    function soltar(el) { if (el) mapas.delete(el); window.gm_authFailure = undefined; }

    return { dibujar: dibujar, centrar: centrar, soltar: soltar };
})();
