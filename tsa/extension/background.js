const PUERTO = 8765;
const SITIOS = {
  kimi: { url: "https://www.kimi.com/", patrones: ["https://www.kimi.com/*", "https://kimi.com/*", "https://www.kimi.ai/*", "https://kimi.ai/*"] },
  deepseek: { url: "https://chat.deepseek.com/", patrones: ["https://chat.deepseek.com/*"] },
  qwen: { url: "https://chat.qwen.ai/", patrones: ["https://chat.qwen.ai/*"] },
  gemini: { url: "https://gemini.google.com/app", patrones: ["https://gemini.google.com/*"] }
};
const CONSULTA_MS = 600;
const QUIETO_MS = 2500;

let ws = null;
let enlazado = false;
let ultimoError = "";
let pestanas = {};
const activos = {};
const espera = ms => new Promise(r => setTimeout(r, ms));
const cargado = chrome.storage.session.get("pestanas").then(d => { pestanas = d.pestanas || {}; });

function enviar(objeto) {
  if (ws && ws.readyState === WebSocket.OPEN) ws.send(JSON.stringify(objeto));
}

function avisar() {
  enviar({ tipo: "estado", conectadas: Object.keys(pestanas) });
  chrome.runtime.sendMessage({ tipo: "cambio" }).catch(() => {});
}

async function guardar() {
  await chrome.storage.session.set({ pestanas });
  avisar();
}

async function conectar() {
  await cargado;
  if (ws || !Object.keys(pestanas).length) return;
  const este = ws = new WebSocket(`ws://127.0.0.1:${PUERTO}`);
  este.onmessage = e => {
    let m;
    try { m = JSON.parse(e.data); } catch { return; }
    if (m.tipo === "hola" && m.app === "tsa") { enlazado = true; ultimoError = ""; avisar(); }
    else if (m.tipo === "rechazada") ultimoError = m.error;
    else if (m.tipo === "latido") enviar({ tipo: "latido" });
    else if (enlazado) atender(m);
  };
  este.onclose = () => {
    if (ws !== este) return;
    ws = null;
    enlazado = false;
    for (const a of Object.values(activos)) a.cancelado = true;
    chrome.runtime.sendMessage({ tipo: "cambio" }).catch(() => {});
    if (Object.keys(pestanas).length) setTimeout(conectar, 3000);
  };
}

async function mandar(ia, mensaje) {
  if (!(ia in pestanas)) return { ok: false, clase: "desconectada", error: "Pestana sin conectar" };
  try {
    return await chrome.tabs.sendMessage(pestanas[ia], mensaje) || { ok: false, clase: "error", error: "Sin respuesta de la pagina" };
  } catch (e) {
    return { ok: false, clase: "recargada", error: "La pagina no responde: recargala" };
  }
}

async function selectores() {
  return (await fetch(chrome.runtime.getURL("selectors.json"))).json();
}

async function turno(m) {
  const { ia, id } = m;
  const yo = activos[ia] = { id, cancelado: false };
  try {
    const s = await selectores();
    const salida = await mandar(ia, { tipo: "tsa-enviar", numero: id, texto: m.texto, imagenes: m.imagenes || [], selectores: s });
    if (!salida.ok) return salida;
    const inicio = Date.now();
    let ultimo = "", cambio = Date.now();
    while (!yo.cancelado) {
      await espera(CONSULTA_MS);
      const quieto = Date.now() - cambio;
      const r = await mandar(ia, { tipo: "tsa-leer", numero: id, selectores: s, quieto: quieto > QUIETO_MS });
      if (!r.ok) return r;
      const actual = r.respuesta + "\0" + r.pensamiento;
      if (actual !== ultimo) { ultimo = actual; cambio = Date.now(); continue; }
      if (r.nuevo && r.respuesta && quieto > QUIETO_MS && (!r.generando || quieto > 45000)) return { ok: true, respuesta: r.respuesta, pensamiento: r.pensamiento, aviso: salida.aviso };
      if (quieto > m.sin_avance_s * 1000 || Date.now() - inicio > m.limite_s * 1000) {
        await mandar(ia, { tipo: "tsa-parar" });
        return { ok: false, clase: "timeout", error: "Se quedo sin avanzar" };
      }
    }
    await mandar(ia, { tipo: "tsa-parar" });
    return { ok: false, clase: "cancelado", error: "Cancelado" };
  } finally {
    if (activos[ia] === yo) delete activos[ia];
  }
}

async function nuevoChat(ia) {
  const antes = await mandar(ia, { tipo: "tsa-listo" });
  if (!antes.ok) return antes;
  await mandar(ia, { tipo: "tsa-nuevo" });
  for (let i = 0; i < 60; i++) {
    await espera(500);
    const r = await mandar(ia, { tipo: "tsa-listo" });
    if (r.ok && r.vacio && r.editor) { await mandar(ia, { tipo: "tsa-insignia", activa: true }); return { ok: true }; }
  }
  return { ok: false, clase: "error", error: "No se pudo abrir un chat nuevo" };
}

async function atender(m) {
  if (m.tipo === "cancelar") {
    if (activos[m.ia] && activos[m.ia].id === m.id) activos[m.ia].cancelado = true;
    return;
  }
  if (m.tipo !== "turno" && m.tipo !== "nuevo_chat") return;
  let r;
  try {
    r = activos[m.ia] ? { ok: false, clase: "ocupado", error: "Ya tiene un turno en marcha" } : m.tipo === "turno" ? await turno(m) : await nuevoChat(m.ia);
  } catch (e) {
    r = { ok: false, clase: "error", error: String(e) };
  }
  enviar({ tipo: "respuesta", id: m.id, ...r });
}

async function resumen() {
  await cargado;
  const ias = {};
  for (const [ia, s] of Object.entries(SITIOS)) {
    const abiertas = await chrome.tabs.query({ url: s.patrones });
    ias[ia] = { url: s.url, abierta: abiertas.length > 0, conectada: ia in pestanas };
  }
  return { ias, enlazado, error: ultimoError };
}

async function alternar(ia) {
  await cargado;
  if (ia in pestanas) {
    await mandar(ia, { tipo: "tsa-insignia", activa: false });
    if (activos[ia]) activos[ia].cancelado = true;
    delete pestanas[ia];
    await guardar();
    if (!Object.keys(pestanas).length && ws) ws.close();
    return { ok: true };
  }
  const abiertas = await chrome.tabs.query({ url: SITIOS[ia].patrones });
  const elegida = abiertas.sort((a, b) => (b.active - a.active) || ((b.lastAccessed || 0) - (a.lastAccessed || 0)))[0];
  if (!elegida) { await chrome.tabs.create({ url: SITIOS[ia].url }); return { ok: false, error: "Inicia sesion en la pestana y vuelve a pulsar Conectar" }; }
  pestanas[ia] = elegida.id;
  const r = await mandar(ia, { tipo: "tsa-insignia", activa: true });
  if (!r.ok) { delete pestanas[ia]; return { ok: false, error: "Recarga la pestana y vuelve a intentarlo" }; }
  await guardar();
  conectar();
  return { ok: true };
}

chrome.runtime.onMessage.addListener((m, origen, responder) => {
  if (m.tipo === "pagina") {
    cargado.then(() => { if (origen.tab && pestanas[m.ia] === origen.tab.id) chrome.tabs.sendMessage(origen.tab.id, { tipo: "tsa-insignia", activa: true }).catch(() => {}); });
    return false;
  }
  const accion = { resumen, alternar: () => alternar(m.ia) }[m.tipo];
  if (!accion || origen.tab && !origen.url.startsWith(chrome.runtime.getURL(""))) return false;
  accion().then(responder, e => responder({ ok: false, error: String(e) }));
  return true;
});

chrome.tabs.onRemoved.addListener(async id => {
  await cargado;
  for (const [ia, t] of Object.entries(pestanas)) if (t === id) { delete pestanas[ia]; await guardar(); }
});
chrome.alarms.create("tsa", { periodInMinutes: 0.5 });
chrome.alarms.onAlarm.addListener(conectar);
conectar();
