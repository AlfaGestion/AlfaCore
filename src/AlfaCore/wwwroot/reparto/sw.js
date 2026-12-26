// Página del chofer sin señal: primero la red y, si no hay, la última copia. Los datos y los avisos no pasan por acá (los guarda reparto.js).
const CACHE = 'reparto-v1';
self.addEventListener('install', () => self.skipWaiting());
self.addEventListener('activate', e => e.waitUntil(self.clients.claim()));
self.addEventListener('message', e => {
    if (!e.data || !Array.isArray(e.data.guardar)) return;
    e.waitUntil((async () => {
        const cache = await caches.open(CACHE), quedan = new Set(e.data.guardar);
        for (const url of quedan) try { const r = await fetch(url, { cache: 'reload' }); if (r.ok) await cache.put(url, r); } catch { /* sin señal: queda la copia anterior */ }
        // Se conservan los últimos repartos abiertos, no todos los de la historia.
        const viejas = (await cache.keys()).filter(k => !quedan.has(k.url));
        await Promise.all(viejas.slice(0, Math.max(0, viejas.length - 6)).map(k => cache.delete(k)));
    })());
});
self.addEventListener('fetch', e => {
    if (e.request.method !== 'GET' || /\/datos$/.test(new URL(e.request.url).pathname)) return;
    e.respondWith((async () => {
        try {
            const r = await fetch(e.request, { signal: AbortSignal.timeout(6000) });
            if (r.ok || r.status < 500) return r;
            return await caches.match(e.request) || r;
        } catch (x) {
            const copia = await caches.match(e.request, { ignoreVary: true });
            if (copia) return copia;
            throw x;
        }
    })());
});
