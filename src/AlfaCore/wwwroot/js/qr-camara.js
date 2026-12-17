// Lectura de QR con la cámara (o desde una foto) para las comandas. Usa BarcodeDetector si el navegador lo trae
// y, si no, jsQR (js/vendor/jsQR.js, que se carga recién cuando hace falta).
(function () {
    const base = document.currentScript ? document.currentScript.src : location.href;
    let jsQrPromesa = null;
    let sesion = null;

    function cargarJsQr() {
        if (window.jsQR) return Promise.resolve(window.jsQR);
        if (!jsQrPromesa) {
            jsQrPromesa = new Promise((ok, mal) => {
                const s = document.createElement('script');
                s.src = new URL('vendor/jsQR.js?v=20261217a', base).href;
                s.onload = () => ok(window.jsQR);
                s.onerror = () => { jsQrPromesa = null; mal(new Error('No se pudo cargar el lector de QR.')); };
                document.head.appendChild(s);
            });
        }
        return jsQrPromesa;
    }

    async function detectorNativo() {
        if (!('BarcodeDetector' in window)) return null;
        try {
            const formatos = await BarcodeDetector.getSupportedFormats();
            return formatos.includes('qr_code') ? new BarcodeDetector({ formats: ['qr_code'] }) : null;
        } catch { return null; }
    }

    async function decodificar(fuente, ancho, alto, canvas, nativo) {
        if (nativo) {
            try { const r = await nativo.detect(fuente); if (r && r.length) return r[0].rawValue || ''; } catch { }
            return '';
        }
        const jsQR = await cargarJsQr();
        const escala = Math.min(1, 720 / Math.max(ancho, alto));
        canvas.width = Math.max(1, Math.round(ancho * escala));
        canvas.height = Math.max(1, Math.round(alto * escala));
        const ctx = canvas.getContext('2d', { willReadFrequently: true });
        ctx.drawImage(fuente, 0, 0, canvas.width, canvas.height);
        const datos = ctx.getImageData(0, 0, canvas.width, canvas.height);
        const r = jsQR(datos.data, datos.width, datos.height, { inversionAttempts: 'attemptBoth' });
        return r ? r.data : '';
    }

    window.alfaQrCamara = {
        // Devuelve '' si arrancó, o el motivo por el que no pudo.
        async iniciar(video, ref) {
            this.detener();
            if (!navigator.mediaDevices || !navigator.mediaDevices.getUserMedia)
                return 'Este navegador no permite usar la cámara (hace falta una conexión segura https). Sacá una foto del QR o escribí el número.';
            let stream;
            try {
                stream = await navigator.mediaDevices.getUserMedia({ video: { facingMode: { ideal: 'environment' } }, audio: false });
            } catch (e) {
                return e && e.name === 'NotAllowedError' ? 'No diste permiso para usar la cámara.' : 'No se encontró una cámara disponible.';
            }
            video.srcObject = stream;
            try { await video.play(); } catch { }
            const canvas = document.createElement('canvas');
            const nativo = await detectorNativo();
            const mia = { stream, activa: true };
            sesion = mia;
            const paso = async () => {
                if (!mia.activa) return;
                try {
                    if (video.readyState >= 2 && video.videoWidth > 0) {
                        const texto = await decodificar(video, video.videoWidth, video.videoHeight, canvas, nativo);
                        if (texto && mia.activa) {
                            window.alfaQrCamara.detener();
                            await ref.invokeMethodAsync('AlLeerQr', texto);
                            return;
                        }
                    }
                } catch { }
                if (mia.activa) setTimeout(paso, 150);
            };
            paso();
            return '';
        },

        detener() {
            if (!sesion) return;
            sesion.activa = false;
            sesion.stream.getTracks().forEach(t => t.stop());
            sesion = null;
        },

        // Lee el QR de una foto elegida en un <input type="file">; devuelve el texto o ''.
        async leerArchivo(input) {
            const archivo = input && input.files && input.files[0];
            if (!archivo) return '';
            try {
                const bmp = await createImageBitmap(archivo);
                const texto = await decodificar(bmp, bmp.width, bmp.height, document.createElement('canvas'), await detectorNativo());
                input.value = '';
                return texto || '';
            } catch { return ''; }
        }
    };
})();
