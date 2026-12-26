(() => {
  "use strict";
  if (window.__tsa) return;
  window.__tsa = true;

  const P = window.ZSProvider || ZSProvider;
  const ia = P.id;
  P.init({});

  let S = null;
  let envio = null;
  const espera = ms => new Promise(r => setTimeout(r, ms));
  const visible = e => {
    if (!e || e.closest("#zs-root")) return false;
    const r = e.getBoundingClientRect(), c = getComputedStyle(e);
    return r.width > 0 && r.height > 0 && c.display !== "none" && c.visibility !== "hidden";
  };
  const uno = lista => {
    for (const s of lista) for (const e of document.querySelectorAll(s)) if (visible(e)) return e;
    return null;
  };
  const todos = lista => {
    for (const s of lista) {
      const e = [...document.querySelectorAll(s)].filter(x => !x.closest("#zs-root"));
      if (e.length) return e;
    }
    return [];
  };
  const seguro = (f, d) => { try { const v = f(); return v === undefined ? d : v; } catch { return d; } };
  const hasta = async (f, ms) => {
    const fin = Date.now() + ms;
    while (Date.now() < fin) {
      if (seguro(f, false)) return true;
      await espera(100);
    }
    return seguro(f, false);
  };
  const plano = t => t.replace(/[\s#-]+/g, "");
  const BLOQUES = new Set(["P", "DIV", "LI", "UL", "OL", "H1", "H2", "H3", "H4", "H5", "H6", "PRE", "BLOCKQUOTE", "TABLE", "TR", "SECTION", "CODE-BLOCK"]);

  function legible(nodo) {
    if (nodo.nodeType === 3) return nodo.nodeValue;
    if (nodo.nodeType !== 1) return "";
    if (nodo.tagName === "BR") return "\n";
    if (nodo.tagName === "PRE" && !nodo.querySelector("div, p, br")) return "\n" + nodo.textContent + "\n";
    let t = "";
    for (const h of nodo.childNodes) t += legible(h);
    if (/^H[1-6]$/.test(nodo.tagName) && t.trim()) return "\n\n" + "#".repeat(+nodo.tagName[1]) + " " + t.trim() + "\n";
    if (nodo.tagName === "LI") return "\n- " + t.trim() + "\n";
    return BLOQUES.has(nodo.tagName) ? "\n" + t + "\n" : t;
  }

  function conSaltos(item, original) {
    if (!item || !original) return original;
    const raices = [...item.querySelectorAll(S[ia].respuesta[0].split(" ").pop())]
      .filter(e => !S[ia].pensamiento.some(s => e.closest(s)) && !e.parentElement.closest(S[ia].respuesta[0].split(" ").pop()));
    const t = raices.map(legible).join("\n").replace(/\n[^\S\n]*\n[^\S\n]*(\n[^\S\n]*)+/g, "\n\n").trim();
    return plano(t) === plano(original) ? t : original;
  }

  function captcha() {
    return [...document.querySelectorAll(S.captcha)].some(e => {
      if (!visible(e) || e.closest(".grecaptcha-badge")) return false;
      const r = e.getBoundingClientRect();
      return r.width > 60 && r.height > 40;
    });
  }

  function clasificar(texto) {
    if (new RegExp(S.limite, "i").test(texto)) return "limite";
    if (new RegExp(S.ocupado, "i").test(texto)) return "ocupado";
    return null;
  }

  function avisoVisible() {
    for (const e of document.querySelectorAll('[role="alert"],[class*="toast"],[class*="snack-bar"],[class*="notification"],[class*="message-notice"],[class*="error"]')) {
      if (!visible(e) || seguro(() => P.allItems().some(i => i.contains(e)), false)) continue;
      const t = (e.innerText || "").trim();
      const clase = t.length > 6 && t.length < 500 && clasificar(t);
      if (clase) return { clase, error: t.slice(0, 200) };
    }
    const largo = seguro(() => P.scanError(), null);
    return largo && P.getEditor() ? { clase: "lleno", error: largo } : null;
  }

  function esqueleto() {
    return [...document.querySelectorAll("textarea,[contenteditable],[role='textbox'],button")].filter(visible).slice(-25)
      .map(e => { const c = e.cloneNode(false); c.removeAttribute("style"); if ("value" in c) c.removeAttribute("value"); return c.outerHTML.slice(0, 220); }).join("\n").slice(0, 4000);
  }

  const fallo = (clase, error, extra = {}) => ({ ok: false, clase, error, ...extra });

  async function escribirReserva(texto, imagenes) {
    const editor = uno(S[ia].editor);
    if (!editor) return false;
    editor.focus();
    if (editor.tagName === "TEXTAREA") {
      Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, "value").set.call(editor, texto);
      editor.dispatchEvent(new Event("input", { bubbles: true }));
    } else {
      document.execCommand("selectAll");
      document.execCommand("insertText", false, texto);
    }
    if (imagenes.length) await seguro(() => P.attachImages(imagenes), Promise.resolve(false));
    await hasta(() => uno(S[ia].enviar), 2000);
    const boton = uno(S[ia].enviar);
    if (boton) boton.click();
    else for (const tipo of ["keydown", "keyup"]) editor.dispatchEvent(new KeyboardEvent(tipo, { key: "Enter", code: "Enter", keyCode: 13, which: 13, bubbles: true, cancelable: true }));
    return true;
  }

  async function enviar(m) {
    S = m.selectores;
    if (captcha()) return fallo("captcha", "La pagina pide un CAPTCHA");
    const listo = await hasta(() => P.getEditor() || uno(S[ia].editor), 15000);
    if (!listo) return fallo("sin_editor", "No se encontro el cuadro de texto: revisa selectors.json o que hayas iniciado sesion", { html: esqueleto() });
    if (seguro(() => P.overlayBlocking && P.overlayBlocking(), false)) return fallo("atencion", "Hay una ventana abierta que tapa el chat");
    if (seguro(() => P.isHardGenerating(), false)) return fallo("ocupado", "La IA todavia esta respondiendo a otro mensaje");
    if (seguro(() => P.editorText().trim(), "")) return fallo("atencion", "El cuadro de texto tiene un borrador tuyo");
    const reserva = !P.getEditor();
    if (!reserva) {
      const c = await P.ensureComposerReady("tsa");
      if (c && c.ready === false) return fallo("atencion", c.detail || "El chat no esta listo");
    }
    envio = {
      reserva, numero: m.numero, cuenta: seguro(() => P.assistantCount(), 0), item: seguro(() => P.lastAssistant(), null),
      clave: seguro(() => P.lastAssistantId && P.lastAssistantId(), null), burbujas: todos(S[ia].respuesta).length, continuar: 0
    };
    if (reserva) {
      await escribirReserva(m.texto, m.imagenes);
      return { ok: true, aviso: "se usaron los selectores de reserva" };
    }
    await P.typeAndSend(m.texto, m.imagenes.length ? m.imagenes : undefined);
    const salio = await hasta(() => !P.editorText().trim() || P.isHardGenerating() || nuevo(), 4000);
    if (!salio) return avisoVisible() || fallo("no_envio", "El mensaje no salio del cuadro de texto", { html: esqueleto() });
    return { ok: true };
  }

  function nuevo() {
    const item = P.lastAssistant();
    if (!item) return false;
    const clave = seguro(() => P.lastAssistantId && P.lastAssistantId(), null);
    if (clave != null && envio.clave != null) return clave !== envio.clave;
    return P.assistantCount() > envio.cuenta || (envio.item !== null && item !== envio.item && P.assistantCount() >= envio.cuenta);
  }

  function leer(m) {
    S = m.selectores;
    if (!envio || envio.numero !== m.numero) return fallo("recargada", "La pagina se recargo a mitad del turno");
    if (captcha()) return fallo("captcha", "La pagina pide un CAPTCHA");
    if (envio.reserva) {
      const b = todos(S[ia].respuesta);
      return { ok: true, nuevo: b.length > envio.burbujas, generando: !!uno(S[ia].generando), respuesta: b.length > envio.burbujas ? legible(b[b.length - 1]).trim() : "", pensamiento: "" };
    }
    if (!nuevo()) {
      const a = avisoVisible();
      return a ? fallo(a.clase, a.error) : { ok: true, nuevo: false, generando: seguro(() => P.isHardGenerating(), false), respuesta: "", pensamiento: "" };
    }
    if (seguro(() => P.isComparisonTurn && P.isComparisonTurn(P.lastAssistant()), false)) return fallo("atencion", "La pagina pide elegir entre dos respuestas");
    const r = P.readAssistant();
    const generando = seguro(() => P.isHardGenerating(), false) || seguro(() => P.isGenerating(), false);
    if (!generando) {
      const texto = r.reply || "";
      if (texto.length < 400 && !/\[[A-Z_ ]+:/.test(texto)) {
        if (seguro(() => P.isTooLongMsg(texto), false)) return fallo("lleno", texto.slice(0, 200));
        const clase = texto.length < 220 && clasificar(texto);
        if (clase) return fallo(clase, texto);
      }
      if (!texto) {
        const a = avisoVisible();
        if (a) return fallo(a.clase, a.error);
      }
      if (m.quieto && envio.continuar < 5 && seguro(() => P.findContinueBtn(), null)) {
        envio.continuar++;
        seguro(() => P.clickContinueBtn());
        return { ok: true, nuevo: true, generando: true, respuesta: texto, pensamiento: r.thinking };
      }
    }
    return { ok: true, nuevo: true, generando, respuesta: seguro(() => conSaltos(r.item, r.reply), r.reply), pensamiento: r.thinking || "" };
  }

  function insignia(activa) {
    let raiz = document.getElementById("zs-root");
    if (!activa) { if (raiz && raiz.dataset.tsa) raiz.remove(); return; }
    if (raiz) return;
    raiz = document.createElement("div");
    raiz.id = "zs-root";
    raiz.dataset.tsa = "1";
    raiz.style.cssText = "position:fixed;right:12px;bottom:12px;z-index:2147483647;pointer-events:none";
    const sombra = raiz.attachShadow({ mode: "closed" });
    const caja = document.createElement("div");
    caja.style.cssText = "font:600 12px system-ui;color:#fff;background:#4b2a8c;border-radius:6px;padding:6px 10px;box-shadow:0 2px 8px #0006";
    caja.textContent = "T.S.A. controla este chat";
    sombra.append(caja);
    document.documentElement.append(raiz);
  }

  chrome.runtime.onMessage.addListener((m, _, responder) => {
    const acciones = {
      "tsa-enviar": () => enviar(m),
      "tsa-leer": () => leer(m),
      "tsa-parar": () => { seguro(() => P.stopGeneration()); envio = null; return { ok: true }; },
      "tsa-nuevo": async () => { envio = null; await P.openNewChat(); return { ok: true }; },
      "tsa-listo": () => ({ ok: true, vacio: seguro(() => P.chatIsEmpty(), true), editor: !!P.getEditor() }),
      "tsa-insignia": () => { insignia(m.activa); return { ok: true }; }
    };
    if (!acciones[m.tipo]) return false;
    Promise.resolve().then(acciones[m.tipo]).then(responder, e => responder(fallo("error", String(e && e.message || e))));
    return true;
  });
  chrome.runtime.sendMessage({ tipo: "pagina", ia }).catch(() => {});
})();
