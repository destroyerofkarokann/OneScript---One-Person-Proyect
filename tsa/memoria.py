import re
import sqlite3
import time
from pathlib import Path

LIMITES = {"GLOBAL.mem": 29, "DEBUG.mem": 25, "LAST_THOUGHT.mem": 12}
LIMITE_MODULO = 45
RESERVADOS = {"DEBUG.mem", "LAST_THOUGHT.mem"}
NOMBRE = re.compile(r"[A-Z0-9_]{1,40}\.mem")
RELLENO = re.compile(
    r"^\W*(claro|por supuesto|perfecto|excelente|genial|gran (idea|trabajo)|buen trabajo|espero que|aqui tienes|aquí tienes|"
    r"en resumen|como puedes ver|con gusto|sure|of course|great|certainly|here is|hope this)\b", re.I)
FIRMAS = {
    ".cs": re.compile(r"^\s*(?:\[[^\]]*\]\s*)*((?:public|protected|internal|private|static|sealed|abstract|partial|override|virtual|async|readonly|record|class|struct|interface|enum)\b[^;{=]*)", re.M),
    ".py": re.compile(r"^\s*((?:async\s+)?def\s+\w+\([^)]*\)|class\s+\w+[^:]*)", re.M),
    ".js": re.compile(r"^\s*((?:export\s+)?(?:async\s+)?function\s+\w+\([^)]*\)|class\s+\w+)", re.M),
}


def nombre_mem(texto):
    nombre = texto.strip().strip("[]\"'` ")
    if not nombre.lower().endswith(".mem"):
        nombre += ".mem"
    nombre = nombre[:-4].upper().replace("-", "_").replace(" ", "_") + ".mem"
    return nombre if NOMBRE.fullmatch(nombre) else None


class Memoria:
    def __init__(self, carpeta, datos):
        self.carpeta = Path(carpeta)
        self.carpeta.mkdir(parents=True, exist_ok=True)
        Path(datos).mkdir(parents=True, exist_ok=True)
        self.db = sqlite3.connect(Path(datos) / "RAG_INDEX.db")
        self.db.execute("CREATE VIRTUAL TABLE IF NOT EXISTS indice USING fts5(tipo, clave, texto, fecha UNINDEXED, tokenize='unicode61 remove_diacritics 2')")
        self.db.commit()

    def leer(self, nombre):
        ruta = self.carpeta / nombre
        return ruta.read_text(encoding="utf-8").strip() if ruta.exists() else ""

    def lista(self):
        return sorted(p.name for p in self.carpeta.glob("*.mem"))

    def linter(self, nombre, texto):
        limite = LIMITES.get(nombre, LIMITE_MODULO)
        limpias, vistas, avisos = [], set(), []
        for linea in texto.replace("\r", "").split("\n"):
            linea = linea.rstrip()[:240]
            clave = linea.strip().lower()
            if not clave or clave.startswith("```"):
                continue
            if RELLENO.match(linea) or (clave in vistas and len(clave) > 12):
                avisos.append("relleno")
                continue
            vistas.add(clave)
            limpias.append(linea)
        if len(limpias) > limite:
            avisos.append(f"recortado de {len(limpias)} a {limite} lineas")
            limpias = limpias[-limite:] if nombre in RESERVADOS else limpias[:limite]
        return "\n".join(limpias), sorted(set(avisos))

    def guardar(self, nombre, texto):
        limpio, avisos = self.linter(nombre, texto)
        ruta = self.carpeta / nombre
        temporal = ruta.with_suffix(".tmp")
        temporal.write_text(limpio + "\n", encoding="utf-8")
        temporal.replace(ruta)
        if nombre not in RESERVADOS:
            self.indexar("memoria", nombre, limpio)
        return avisos

    def borrar(self, nombre):
        (self.carpeta / nombre).unlink(missing_ok=True)

    def indexar(self, tipo, clave, texto, reemplazar=True):
        if reemplazar:
            self.db.execute("DELETE FROM indice WHERE tipo = ? AND clave = ?", (tipo, clave))
        self.db.execute("INSERT INTO indice VALUES (?, ?, ?, ?)", (tipo, clave, texto[:6000], time.strftime("%Y-%m-%d %H:%M")))
        self.db.commit()

    def indexar_archivo(self, relativa, texto):
        patron = FIRMAS.get(Path(relativa).suffix.lower())
        firmas = [" ".join(m.group(1).split())[:200] for m in patron.finditer(texto)][:120] if patron else []
        self.indexar("archivo", relativa, "\n".join(firmas) or texto[:1500])

    def buscar(self, consulta, cantidad=10):
        terminos = re.findall(r"\w+", consulta)[:12]
        if not terminos:
            return []
        for union in (" ", " OR "):
            expresion = union.join(f'"{t}"*' for t in terminos)
            filas = self.db.execute(
                "SELECT tipo, clave, snippet(indice, 2, '', '', ' ... ', 40), fecha FROM indice WHERE indice MATCH ? ORDER BY bm25(indice) LIMIT ?",
                (expresion, cantidad)).fetchall()
            if filas:
                return filas
        return []

    def cerrar(self):
        self.db.close()
