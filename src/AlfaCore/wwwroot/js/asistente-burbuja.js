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
        resaltado.el.removeEventListener(resaltado.evento, resaltado.alTocar, true);
        clearTimeout(resaltado.reloj);
        clearInterval(resaltado.vigia);
        resaltado.globo.remove();
        window.removeEventListener("resize", resaltado.ubicar);
        window.removeEventListener("scroll", resaltado.ubicar, true);
        resaltado = null;
    }

    function visible(el) {
        const r = el.getBoundingClientRect();
        return r.width > 0 && r.height > 0 && getComputedStyle(el).visibility !== "hidden";
    }

    // Con una ventana abierta, lo de atrás no se puede tocar: se busca sólo adentro de la de más arriba.
    function alAlcance(el) {
        const ventanas = Array.from(document.querySelectorAll("[role=dialog]"))
            .filter(d => visible(d) && !d.closest(".asis, .asis-globo"));
        return ventanas.length === 0 || ventanas[ventanas.length - 1].contains(el);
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
            .filter(el => visible(el) && !el.closest(".asis, .asis-globo") && alAlcance(el));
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

    // Lo que el manual nombra en negrita sin ícono: una casilla (por su rótulo), una sección (por su título), una
    // solapa o un botón. Primero lo exacto, así "Contacto" es la casilla y no la solapa "Contactos".
    function sinMarcas(t) {
        return normalizar(t).replace(/[\s*:]+$/, "");
    }
    function fuera(el) {
        return visible(el) && !el.closest(".asis, .asis-globo") && alAlcance(el);
    }
    function campoDeRotulo(rotulo) {
        let campo = rotulo.htmlFor ? document.getElementById(rotulo.htmlFor) : null;
        if (!campo) campo = rotulo.querySelector("input, select, textarea");
        if (!campo && rotulo.parentElement) campo = rotulo.parentElement.querySelector("input, select, textarea");
        return campo && visible(campo) ? campo : rotulo;
    }
    function seccionDe(titulo) {
        const s = titulo.closest("section, fieldset");
        return s && s.getBoundingClientRect().height < window.innerHeight * 0.8 ? s : titulo;
    }
    function elementoPorNombre(etiqueta) {
        const buscada = normalizar(etiqueta);
        const rotulos = Array.from(document.querySelectorAll("label")).filter(fuera);
        const titulos = Array.from(document.querySelectorAll("h1, h2, h3, h4, h5, h6, legend")).filter(fuera);
        let r = rotulos.find(l => sinMarcas(l.innerText) === buscada);
        if (r) return campoDeRotulo(r);
        const campo = Array.from(document.querySelectorAll("input, select, textarea")).filter(fuera)
            .find(c => normalizar(c.getAttribute("placeholder")) === buscada || normalizar(c.getAttribute("aria-label")) === buscada);
        if (campo) return campo;
        const t = titulos.find(h => sinMarcas(h.innerText) === buscada);
        if (t) return seccionDe(t);
        const boton = botonPorNombre(null, etiqueta);
        if (boton) return boton.tagName === "LABEL" ? campoDeRotulo(boton) : boton;
        if (buscada.length <= 3) return null;
        r = rotulos.find(l => sinMarcas(l.innerText).startsWith(buscada));
        if (r) return campoDeRotulo(r);
        const t2 = titulos.find(h => sinMarcas(h.innerText).startsWith(buscada));
        return t2 ? seccionDe(t2) : null;
    }

    function seLlamaAsi(el, etiqueta) {
        const buscada = normalizar(etiqueta);
        if (sinMarcas(el.innerText) === buscada || normalizar(el.getAttribute("placeholder")) === buscada
            || normalizar(el.getAttribute("aria-label")) === buscada) return true;
        const rotulo = (el.labels && el.labels[0]) || (el.parentElement && el.parentElement.querySelector("label"));
        return !!rotulo && sinMarcas(rotulo.innerText) === buscada;
    }

    function tipo(el) {
        const tag = el.tagName;
        if (tag === "SELECT") return "lista";
        if (tag === "TEXTAREA") return "campo";
        if (tag === "INPUT") return /^(checkbox|radio)$/i.test(el.type) ? "marca" : /^(button|submit|reset)$/i.test(el.type) ? "boton" : "campo";
        if (el.getAttribute("role") === "tab") return "solapa";
        // Un rótulo sin casilla propia: una casilla de marcar escondida (se toca el rótulo) o un grupo, como las estrellas.
        if (tag === "LABEL") return el.querySelector("input[type=checkbox], input[type=radio]") ? "marca" : "seccion";
        if (/^(H[1-6]|LEGEND|SECTION|FIELDSET)$/.test(tag)) return "seccion";
        return "boton";
    }
    const QUE_HACER = {
        campo: e => "Completá «" + e + "».",
        lista: e => "Elegí «" + e + "».",
        marca: e => "Marcá «" + e + "» si corresponde.",
        solapa: e => "Tocá la solapa «" + e + "».",
        seccion: e => "Acá está «" + e + "».",
        boton: e => "Tocá «" + e + "»."
    };

    function buscar(selector, msMax) {
        return new Promise(resolve => {
            const fin = Date.now() + msMax;
            const intentar = () => {
                const el = typeof selector === "function" ? selector()
                    : Array.from(document.querySelectorAll(selector)).find(e => visible(e) && alAlcance(e));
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
    // Devuelve qué iluminó ("campo", "solapa", "boton"...) o null. Con corto, si no está enseguida no lo sigue buscando.
    async function resaltar(selector, texto, etiqueta, corto) {
        quitarResaltado();
        const mio = ++turno;
        let el = await buscar(selector, corto ? 3000 : 4000);
        if (mio !== turno) return null;
        if (!el && corto) return null;
        if (!el) {
            (async () => {
                const tarde = await buscar(() => mio === turno ? (typeof selector === "function" ? selector()
                    : Array.from(document.querySelectorAll(selector)).find(e => visible(e) && alAlcance(e))) || null : document.body, 10 * 60 * 1000);
                if (mio !== turno || !tarde || tarde === document.body) return;
                iluminar(tarde, texto, etiqueta, mio, selector);
                estado && estado.dotnet.invokeMethodAsync("BotonAparecio");
            })();
            return null;
        }
        return iluminar(el, texto, etiqueta, mio, selector);
    }

    // Botones y solapas avanzan al tocarlos; una casilla queda con el cursor adentro y avanza al salir de ella;
    // el título de una sección se muestra un momento y sigue solo.
    function iluminar(el, texto, etiqueta, mio, selector) {
        const clase = tipo(el);
        const grande = clase === "seccion";
        el.scrollIntoView({ block: grande ? "nearest" : "center", behavior: "smooth" });
        el.classList.add("asis-resaltado");
        const globo = document.createElement("div");
        globo.className = "asis-globo";
        globo.setAttribute("role", "status");
        globo.textContent = texto || QUE_HACER[clase](etiqueta || "esto");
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
        // Una casilla avanza al salir de ella ya cargada (aunque no se haya cambiado, como al volver atrás); no si
        // se sale tocando la propia burbuja (por ejemplo «Siguiente», que ya avanza).
        const evento = clase === "campo" ? "focusout" : (clase === "lista" || clase === "marca") && el.tagName !== "LABEL" ? "change" : "click";
        const alSalir = e => {
            if (e.relatedTarget && e.relatedTarget.closest(".asis, .asis-globo")) return;
            if ((el.value || "").trim() !== "") alTocar();
        };
        resaltado = { el, globo, alTocar: evento === "focusout" ? alSalir : alTocar, ubicar, evento, reloj: 0 };
        el.addEventListener(evento, resaltado.alTocar, true);
        if (clase === "campo" || clase === "lista") {
            try { el.focus({ preventScroll: true }); } catch { /* sin foco */ }
        }
        // Sólo de paso hacia las casillas de la misma línea; si la sección es todo el paso, espera a «Siguiente».
        if (grande && !texto) resaltado.reloj = setTimeout(() => { if (mio === turno && resaltado && resaltado.el === el) alTocar(); }, 2500);
        window.addEventListener("resize", ubicar);
        window.addEventListener("scroll", ubicar, true);
        // La pantalla puede volver a dibujar el elemento (Blazor cambia la clase o lo reemplaza): se vuelve a marcar.
        resaltado.vigia = setInterval(() => {
            if (mio !== turno || !resaltado || resaltado.el !== el) return;
            if (el.isConnected) {
                // Si se abrió una ventana encima, se apaga hasta que se cierre (no se puede tocar). Pero si lo que se
                // busca está en esa ventana (se marcó el título "Código" de la tabla de atrás mientras se abría
                // "Nuevo punto de venta"), se pasa a marcar el de la ventana.
                const tapado = !alAlcance(el);
                if (tapado) {
                    const otro = typeof selector === "function" ? selector()
                        : Array.from(document.querySelectorAll(selector)).find(e => visible(e) && alAlcance(e));
                    if (otro && otro !== el && alAlcance(otro)) {
                        const reloj = resaltado.reloj;
                        quitarResaltado();
                        iluminar(otro, texto, etiqueta, mio, selector);
                        if (reloj) clearTimeout(reloj);
                        return;
                    }
                }
                globo.hidden = tapado;
                el.classList.toggle("asis-resaltado", !tapado);
                return;
            }
            const nuevo = typeof selector === "function" ? selector()
                : Array.from(document.querySelectorAll(selector)).find(e => visible(e) && alAlcance(e));
            if (!nuevo) return;
            const reloj = resaltado.reloj;
            quitarResaltado();
            iluminar(nuevo, texto, etiqueta, mio, selector);
            if (reloj) clearTimeout(resaltado.reloj);
        }, 300);
        requestAnimationFrame(ubicar);
        setTimeout(ubicar, 400);
        return clase;
    }

    // Después de «Guardar»: si quedó una casilla en rojo o salió un aviso nuevo de error, no se guardó y la guía no
    // sigue (2026-12-15: el alta de cliente terminaba en "¡Listo!" con "Revisá los datos del cliente" en pantalla).
    const ERRORES = "[aria-invalid='true'], .has-error, .alfa-notification--warning, .alfa-notification--error, "
        + ".alfa-feedback-panel--warning, .alfa-feedback-panel--error, .editor-msg--warning, .editor-msg--error, [role=alert]";
    const CASILLA_EN_ROJO = "[aria-invalid='true'], .has-error";
    let erroresAntes = [];
    function errores() {
        return Array.from(document.querySelectorAll(ERRORES)).filter(e => visible(e) && !e.closest(".asis, .asis-globo"));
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
                hechos: (leer("hechos") || "").split(",").filter(x => x),
                // Rubro que confirmó o eligió en la bienvenida (vacío: todavía no).
                rubro: leer("rubro") || ""
            };
        },
        guardar(nombre, valor) { guardar(nombre, valor); },
        resaltar(selector, texto, corto) { return resaltar(selector, texto, null, !!corto); },
        resaltarElemento(icono, etiqueta, texto, corto) {
            // Mientras la pantalla termina de dibujarse, sólo lo que se llama exactamente así: si no, «Cambiar» (el
            // cliente de una cotización recién creada) encontraba antes «Cambiar tema», arriba.
            const desde = Date.now();
            return resaltar(() => {
                const el = icono ? botonPorNombre(icono, etiqueta) : elementoPorNombre(etiqueta);
                return el && Date.now() - desde < 1500 && !seLlamaAsi(el, etiqueta) ? null : el;
            }, texto, etiqueta, corto);
        },
        quitarResaltado() { turno++; quitarResaltado(); },
        anotarErrores() { erroresAntes = errores(); },
        async noSeGuardo(ms) {
            await new Promise(r => setTimeout(r, ms || 1800));
            return errores().some(e => e.matches(CASILLA_EN_ROJO) || !erroresAntes.includes(e));
        },
        pantallaAncha() { return window.innerWidth >= 900; },
        bajar(el) { if (el && el.scrollTo) el.scrollTo({ top: el.scrollHeight, behavior: "smooth" }); },
        abrirVentana(url) { window.open(url, "_blank", "noopener"); },
        // Recordatorio vencido (2026-12-17): Alfi se mueve, suena un "ding" y, si la pestaña no está a la vista,
        // el título parpadea hasta que vuelve. El sonido lo genera el navegador (sin archivos); si el navegador todavía
        // no deja reproducir audio (la persona no tocó nada en la página), avisa igual sin sonido.
        llamarAtencion(raiz, conSonido, texto) {
            const boton = raiz && raiz.querySelector(".asis-burbuja, .asis-pestana");
            if (boton) {
                boton.classList.remove("asis-burbuja--llamando");
                void boton.offsetWidth;
                boton.classList.add("asis-burbuja--llamando");
                setTimeout(() => boton.classList.remove("asis-burbuja--llamando"), 4200);
            }
            if (conSonido) sonar();
            if (document.hidden) parpadearTitulo(texto || "Recordatorio");
        },
        desconectar() { turno++; quitarResaltado(); estado = null; }
    };
    let audio = null;
    function sonar() {
        try {
            audio = audio || new (window.AudioContext || window.webkitAudioContext)();
            if (audio.state === "suspended") audio.resume();
            const t0 = audio.currentTime;
            [[880, 0], [1318.5, .18]].forEach(([f, d]) => {
                const o = audio.createOscillator(), g = audio.createGain();
                o.type = "sine"; o.frequency.value = f;
                g.gain.setValueAtTime(0.0001, t0 + d);
                g.gain.exponentialRampToValueAtTime(0.25, t0 + d + .02);
                g.gain.exponentialRampToValueAtTime(0.0001, t0 + d + .45);
                o.connect(g).connect(audio.destination);
                o.start(t0 + d); o.stop(t0 + d + .5);
            });
        } catch { /* sin audio: queda el movimiento y el aviso */ }
    }
    let parpadeo = null;
    function parpadearTitulo(texto) {
        if (parpadeo) return;
        const original = document.title;
        let on = false;
        parpadeo = setInterval(() => { on = !on; document.title = on ? "⏰ " + texto : original; }, 1000);
        const parar = () => {
            if (document.hidden) return;
            clearInterval(parpadeo); parpadeo = null; document.title = original;
            document.removeEventListener("visibilitychange", parar);
        };
        document.addEventListener("visibilitychange", parar);
    }
    // Entrada de texto (2026-12-16): Enter envía, Shift+Enter baja de renglón y el cuadro crece hasta 5 renglones.
    function ajustarAlto(t) { t.style.height = "auto"; t.style.height = Math.min(t.scrollHeight, 120) + "px"; }
    document.addEventListener("keydown", e => {
        const t = e.target;
        if (!(t instanceof HTMLTextAreaElement) || !t.classList.contains("asis-entrada__texto")) return;
        if (e.key !== "Enter" || e.shiftKey || e.isComposing) return;
        e.preventDefault();
        if (t.value.trim().length > 0 && t.form) t.form.requestSubmit();
    });
    document.addEventListener("input", e => {
        const t = e.target;
        if (t instanceof HTMLTextAreaElement && t.classList.contains("asis-entrada__texto")) ajustarAlto(t);
    });
    document.addEventListener("submit", e => {
        const t = e.target && e.target.querySelector && e.target.querySelector(".asis-entrada__texto");
        if (t) setTimeout(() => { t.style.height = ""; }, 0);
    }, true);
})();

// Alfi con vida (2026-12-21): pestañeo suelto, salto al tocarlo y gestos de vez en cuando en la pantalla completa.
// Todo en el navegador, sin ir al servidor. Quieto si la persona pidió "reducir movimiento", si la pestaña no se ve o
// mientras Alfi está pensando. Sólo anima los Alfi marcados (AlfiMascota Vivo / Trucos), nunca los de cada mensaje.
(function () {
    "use strict";
    const reducir = window.matchMedia ? window.matchMedia("(prefers-reduced-motion: reduce)") : { matches: false };
    const GESTOS = [["alfi--mira", 1600], ["alfi--estira", 1000], ["alfi--salta", 650], ["alfi--saluda", 900]];
    const azar = (min, max) => min + Math.random() * (max - min);
    const quieto = () => document.hidden || reducir.matches;

    function gesto(el, clase, ms) {
        if (el.classList.contains(clase)) return;
        el.classList.add(clase);
        setTimeout(() => el.classList.remove(clase), ms);
    }
    function visibles(selector) {
        return Array.from(document.querySelectorAll(selector))
            .filter(el => el.getClientRects().length > 0 && !el.classList.contains("alfi--pensando"));
    }
    function parpadear() {
        if (!quieto()) {
            for (const el of visibles("svg.alfi--vivo")) setTimeout(() => gesto(el, "alfi--parpadea", 220), azar(0, 700));
        }
        setTimeout(parpadear, azar(4000, 8000));
    }
    function hacerTruco() {
        if (!quieto()) {
            for (const el of visibles("svg.alfi--trucos")) {
                const [clase, ms] = GESTOS[Math.floor(Math.random() * GESTOS.length)];
                gesto(el, clase, ms);
            }
        }
        setTimeout(hacerTruco, azar(20000, 40000));
    }
    document.addEventListener("click", e => {
        const dueno = e.target && e.target.closest ? e.target.closest(".asis-burbuja, .asis-pestana, .cia-avatar--grande") : null;
        const el = dueno ? dueno.querySelector("svg.alfi--vivo") : null;
        if (!el || reducir.matches) return;
        gesto(el, "alfi--salta", 650);
        gesto(el, "alfi--parpadea", 220);
    }, true);
    setTimeout(parpadear, azar(2000, 5000));
    setTimeout(hacerTruco, azar(8000, 15000));
})();
