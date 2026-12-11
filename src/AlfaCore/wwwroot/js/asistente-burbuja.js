// Asistente Alfa (burbuja de ayuda, 2026-12-11): mover la burbuja, esconderla e iluminar el botón de cada paso.
// Blazor maneja el panel y la conversación; acá sólo lo que necesita el DOM.
(function () {
    "use strict";
    const PREFIJO = "alfa-asistente:";
    const UMBRAL_ARRASTRE = 6;
    let estado = null;

    function clave(nombre) {
        return PREFIJO + (estado ? estado.usuario : "") + ":" + nombre;
    }
    function leer(nombre) {
        try { return localStorage.getItem(clave(nombre)); } catch { return null; }
    }
    function guardar(nombre, valor) {
        try {
            if (valor === null || valor === undefined) localStorage.removeItem(clave(nombre));
            else localStorage.setItem(clave(nombre), String(valor));
        } catch { /* modo privado: no se recuerda */ }
    }

    function aplicarPosicion(raiz) {
        let pos = null;
        try { pos = JSON.parse(leer("posicion") || "null"); } catch { pos = null; }
        const lado = pos && pos.lado === "izq" ? "izq" : "der";
        const alto = window.innerHeight;
        const y = pos && typeof pos.y === "number" ? Math.min(Math.max(pos.y, 80), alto - 80) : null;
        raiz.classList.toggle("asis--izq", lado === "izq");
        raiz.style.setProperty("--asis-bottom", y === null ? "" : Math.max(16, alto - y - 32) + "px");
    }

    function iniciarArrastre(raiz, boton, zona) {
        let inicio = null, moviendo = false, sinClick = false;

        boton.addEventListener("pointerdown", e => {
            if (e.button !== 0) return;
            inicio = { x: e.clientX, y: e.clientY };
            moviendo = false;
            boton.setPointerCapture(e.pointerId);
        });
        boton.addEventListener("pointermove", e => {
            if (!inicio) return;
            if (!moviendo && Math.hypot(e.clientX - inicio.x, e.clientY - inicio.y) < UMBRAL_ARRASTRE) return;
            moviendo = true;
            raiz.classList.add("asis--arrastrando");
            zona.classList.add("is-visible");
            boton.style.left = (e.clientX - 28) + "px";
            boton.style.top = (e.clientY - 28) + "px";
            zona.classList.toggle("is-encima", dentro(zona, e.clientX, e.clientY));
        });
        const terminar = e => {
            if (!inicio) return;
            inicio = null;
            if (!moviendo) return;
            sinClick = true;
            // Antes de esconder la zona: escondida mide 0 y nunca "cae adentro".
            const esconder = dentro(zona, e.clientX, e.clientY);
            raiz.classList.remove("asis--arrastrando");
            zona.classList.remove("is-visible", "is-encima");
            boton.style.left = "";
            boton.style.top = "";
            if (esconder) {
                estado.dotnet.invokeMethodAsync("OcultarDesdeArrastre");
                return;
            }
            guardar("posicion", JSON.stringify({ lado: e.clientX < window.innerWidth / 2 ? "izq" : "der", y: e.clientY }));
            aplicarPosicion(raiz);
        };
        boton.addEventListener("pointerup", terminar);
        boton.addEventListener("pointercancel", terminar);
        // Un arrastre no abre el panel.
        boton.addEventListener("click", e => {
            if (sinClick) { sinClick = false; e.stopImmediatePropagation(); e.preventDefault(); }
        }, true);
    }

    function dentro(el, x, y) {
        const r = el.getBoundingClientRect();
        return x >= r.left - 20 && x <= r.right + 20 && y >= r.top - 20 && y <= r.bottom + 20;
    }

    // ---- Iluminar el botón del paso ----
    let resaltado = null;

    function quitarResaltado() {
        if (!resaltado) return;
        resaltado.el.classList.remove("asis-resaltado");
        resaltado.el.removeEventListener("click", resaltado.alTocar, true);
        resaltado.globo.remove();
        window.removeEventListener("resize", resaltado.ubicar);
        window.removeEventListener("scroll", resaltado.ubicar, true);
        resaltado = null;
    }

    function visible(el) {
        const r = el.getBoundingClientRect();
        return r.width > 0 && r.height > 0 && getComputedStyle(el).visibility !== "hidden";
    }

    function normalizar(t) {
        return (t || "").normalize("NFD").replace(/[\u0300-\u036f]/g, "").replace(/\s+/g, " ").trim().toLowerCase();
    }

    // El botón que el manual nombra "[[bi:icono]] **Etiqueta**": por su texto (o su título), y si hay varios, el que
    // tiene ese ícono. Sólo con el ícono, si en la pantalla hay uno solo. Nunca dentro de la propia burbuja.
    function botonPorNombre(icono, etiqueta) {
        const buscada = normalizar(etiqueta);
        const candidatos = Array.from(document.querySelectorAll(
            "button, a[href], [role=button], [role=tab], [role=menuitem], summary, label"))
            .filter(el => visible(el) && !el.closest(".asis, .asis-globo"));
        const conIcono = el => !!icono && !!el.querySelector(".bi-" + CSS.escape(icono));
        let mejor = null, puntos = 0;
        for (const el of candidatos) {
            const texto = normalizar(el.innerText);
            const titulo = normalizar((el.getAttribute("title") || "") + " " + (el.getAttribute("aria-label") || ""));
            let p = 0;
            if (texto === buscada) p = 4;
            else if (buscada.length > 3 && (texto.includes(buscada) || titulo.includes(buscada))) p = 2;
            if (p === 0) continue;
            if (conIcono(el)) p += 2;
            if (p > puntos) { mejor = el; puntos = p; }
        }
        if (mejor) return mejor;
        const soloIcono = candidatos.filter(conIcono);
        return soloIcono.length === 1 ? soloIcono[0] : null;
    }

    function buscar(selector, msMax) {
        return new Promise(resolve => {
            const fin = Date.now() + msMax;
            const intentar = () => {
                const el = typeof selector === "function" ? selector()
                    : Array.from(document.querySelectorAll(selector)).find(visible);
                if (el) return resolve(el);
                if (Date.now() > fin) return resolve(null);
                setTimeout(intentar, 200);
            };
            intentar();
        });
    }

    // Cada paso nuevo invalida la espera del anterior.
    let turno = 0;

    // Si el botón todavía no está (aparece después de hacer algo, como abrir una ficha), devuelve false pero lo
    // sigue buscando unos minutos: cuando aparece lo ilumina y avisa a la burbuja.
    async function resaltar(selector, texto) {
        quitarResaltado();
        const mio = ++turno;
        let el = await buscar(selector, 4000);
        if (mio !== turno) return false;
        if (!el) {
            (async () => {
                const tarde = await buscar(() => mio === turno ? (typeof selector === "function" ? selector()
                    : Array.from(document.querySelectorAll(selector)).find(visible)) || null : document.body, 10 * 60 * 1000);
                if (mio !== turno || !tarde || tarde === document.body) return;
                iluminar(tarde, texto);
                estado && estado.dotnet.invokeMethodAsync("BotonAparecio");
            })();
            return false;
        }
        iluminar(el, texto);
        return true;
    }

    function iluminar(el, texto) {
        el.scrollIntoView({ block: "center", behavior: "smooth" });
        el.classList.add("asis-resaltado");
        const globo = document.createElement("div");
        globo.className = "asis-globo";
        globo.setAttribute("role", "status");
        globo.textContent = texto;
        document.body.appendChild(globo);
        const ubicar = () => {
            const r = el.getBoundingClientRect();
            const ancho = globo.offsetWidth;
            const izquierda = Math.min(Math.max(8, r.left + r.width / 2 - ancho / 2), window.innerWidth - ancho - 8);
            const abajo = r.bottom + 12 + globo.offsetHeight < window.innerHeight;
            globo.classList.toggle("asis-globo--arriba", !abajo);
            globo.style.left = izquierda + "px";
            globo.style.top = (abajo ? r.bottom + 12 : r.top - globo.offsetHeight - 12) + "px";
        };
        const alTocar = () => {
            quitarResaltado();
            estado && estado.dotnet.invokeMethodAsync("PasoHecho");
        };
        resaltado = { el, globo, alTocar, ubicar };
        el.addEventListener("click", alTocar, true);
        window.addEventListener("resize", ubicar);
        window.addEventListener("scroll", ubicar, true);
        requestAnimationFrame(ubicar);
        setTimeout(ubicar, 400);
    }

    window.asistenteBurbuja = {
        // Devuelve lo que la burbuja recuerda de este usuario en este equipo.
        iniciar(dotnet, raiz, usuario) {
            estado = { dotnet, raiz, usuario: (usuario || "").toLowerCase() };
            const boton = raiz.querySelector(".asis-burbuja");
            const zona = raiz.querySelector(".asis-zona-ocultar");
            if (boton && zona && !boton.dataset.asisListo) {
                boton.dataset.asisListo = "1";
                iniciarArrastre(raiz, boton, zona);
            }
            aplicarPosicion(raiz);
            if (!raiz.dataset.asisResize) {
                raiz.dataset.asisResize = "1";
                window.addEventListener("resize", () => aplicarPosicion(raiz));
            }
            return {
                oculta: leer("oculta") === "1",
                vista: leer("vista") === "1",
                hechos: (leer("hechos") || "").split(",").filter(x => x)
            };
        },
        guardar(nombre, valor) { guardar(nombre, valor); },
        resaltar,
        resaltarBoton(icono, etiqueta, texto) { return resaltar(() => botonPorNombre(icono, etiqueta), texto); },
        quitarResaltado() { turno++; quitarResaltado(); },
        bajar(el) { if (el && el.scrollTo) el.scrollTo({ top: el.scrollHeight, behavior: "smooth" }); },
        abrirVentana(url) { window.open(url, "_blank", "noopener"); },
        desconectar() { turno++; quitarResaltado(); estado = null; }
    };
})();
