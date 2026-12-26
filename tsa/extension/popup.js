const NOMBRES = { kimi: "Kimi", deepseek: "DeepSeek", qwen: "Qwen", gemini: "Gemini" };
const $ = id => document.getElementById(id);

async function pintar() {
  const r = await chrome.runtime.sendMessage({ tipo: "resumen" });
  const alguna = Object.values(r.ias).some(i => i.conectada);
  $("enlace").textContent = r.error || (r.enlazado ? "Orquestador conectado" : alguna ? "Abre iniciar_tsa.bat" : "Conecta las pestanas que quieras usar");
  $("ias").replaceChildren(...Object.entries(r.ias).map(([ia, i]) => {
    const fila = document.createElement("div"), nombre = document.createElement("span"), boton = document.createElement("button");
    fila.className = "fila";
    nombre.textContent = NOMBRES[ia];
    boton.textContent = i.conectada ? "Desconectar" : i.abierta ? "Conectar" : "Abrir";
    boton.className = i.conectada ? "si" : "";
    boton.dataset.ia = ia;
    boton.onclick = async () => {
      const x = await chrome.runtime.sendMessage({ tipo: "alternar", ia });
      $("aviso").textContent = x.error || "";
      pintar();
    };
    fila.append(nombre, boton);
    return fila;
  }));
}

chrome.runtime.onMessage.addListener(m => { if (m.tipo === "cambio") pintar(); });
pintar();
