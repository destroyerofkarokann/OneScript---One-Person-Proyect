import asyncio
import json
import os
import re
import shlex
import shutil
import subprocess
from dataclasses import dataclass, field
from pathlib import Path

ARCHIVO = re.compile(r"\[ARCHIVO:\s*([^\]\n]+)\][^\S\n]*\n?(.*?)\n?[^\S\n]*\[/ARCHIVO\]", re.S)
EDITAR = re.compile(r"\[EDITAR:\s*([^\]\n]+)\](.*?)\[/EDITAR\]", re.S)
BLOQUE = re.compile(r"<{7} ?BUSCAR[^\S\n]*\n(.*?)\n?={7}[^\S\n]*\n(.*?)\n?>{7} ?REEMPLAZAR", re.S)
MEM = re.compile(r"\[ESTADO_MEM:\s*([^\]\n]+)\](.*?)\[/ESTADO_MEM\]", re.S)
DUMP = re.compile(r"\[SESSION_DUMP\](.*?)\[/SESSION_DUMP\]", re.S)
MCP = re.compile(r"\[MCP_CALL:\s*([\w.-]+)\s*\|\s*tool:\s*([\w./-]+)\s*\|\s*args:\s*")
SIMPLE = re.compile(r"\[(UPLOAD_IMAGE|BUILD_CHECK|SEARCH_MEM|LEER|TAREA):\s*([^\]\n]+)\]")
CAMBIO = re.compile(r"\[CAMBIO A:\s*([\w ]+?)\s*(?:\|\s*CARGAR:\s*([^\]\n]*))?\]", re.I)
CERCA = re.compile(r"\A[^\S\n]*```[\w+#.-]*[^\S\n]*\n(.*?)\n?[^\S\n]*```[^\S\n]*\Z", re.S)
IMAGENES = {".png": "image/png", ".jpg": "image/jpeg", ".jpeg": "image/jpeg", ".webp": "image/webp"}


@dataclass
class Salida:
    archivos: list = field(default_factory=list)
    ediciones: list = field(default_factory=list)
    mems: list = field(default_factory=list)
    mcp: list = field(default_factory=list)
    imagenes: list = field(default_factory=list)
    compilar: list = field(default_factory=list)
    buscar: list = field(default_factory=list)
    leer: list = field(default_factory=list)
    tareas: list = field(default_factory=list)
    cambio: str = ""
    cargar: list = field(default_factory=list)
    dump: str = ""
    errores: list = field(default_factory=list)
    fin: bool = False


def _sin_cerca(texto):
    m = CERCA.match(texto)
    return m.group(1) if m else texto


def interpretar(texto):
    s = Salida()
    texto = texto.replace("\r\n", "\n").replace("\u00a0", " ")

    def tomar(patron, accion):
        nonlocal texto
        texto = patron.sub(lambda m: (accion(m), "\n")[1], texto)

    def editar(m):
        cambios = BLOQUE.findall(m.group(2))
        if cambios:
            s.ediciones.append((m.group(1).strip(), cambios))
        else:
            s.errores.append(f"[EDITAR: {m.group(1).strip()}] sin bloques <<<<<<< BUSCAR / ======= / >>>>>>> REEMPLAZAR")

    tomar(ARCHIVO, lambda m: s.archivos.append((m.group(1).strip(), _sin_cerca(m.group(2)))))
    tomar(EDITAR, editar)
    tomar(MEM, lambda m: s.mems.append((m.group(1).strip(), m.group(2).strip())))
    tomar(DUMP, lambda m: setattr(s, "dump", m.group(1).strip()))
    for etiqueta in ("ARCHIVO", "EDITAR"):
        for m in re.finditer(rf"\[{etiqueta}:\s*([^\]\n]+)\]", texto):
            s.errores.append(f"[{etiqueta}: {m.group(1).strip()}] no tiene cierre [/{etiqueta}]; no se aplico")
            texto = texto[:m.start()]
            break

    decodificador = json.JSONDecoder(strict=False)
    for m in MCP.finditer(texto):
        try:
            argumentos, _ = decodificador.raw_decode(texto, m.end())
            if not isinstance(argumentos, dict):
                raise ValueError("args debe ser un objeto JSON")
            s.mcp.append((m.group(1), m.group(2), argumentos))
        except ValueError as e:
            s.errores.append(f"[MCP_CALL {m.group(1)}.{m.group(2)}] args no es JSON valido: {e}")
    destinos = {"UPLOAD_IMAGE": s.imagenes, "BUILD_CHECK": s.compilar, "SEARCH_MEM": s.buscar, "LEER": s.leer, "TAREA": s.tareas}
    for m in SIMPLE.finditer(texto):
        valor = m.group(2).strip()
        destinos[m.group(1)].append(valor if m.group(1) in ("BUILD_CHECK", "TAREA") else valor.strip("\"'"))
    for m in CAMBIO.finditer(texto):
        s.cambio = m.group(1).strip().lower()
        s.cargar = [c for c in re.split(r"[,\s]+", m.group(2) or "") if c]
    s.fin = bool(re.search(r"^\W*listo,? terminamos\W*$", texto, re.I | re.M))
    return s


class Disco:
    def __init__(self, raiz, config, datos):
        self.raiz = Path(raiz).resolve()
        self.config = config
        self.datos = Path(datos).resolve()
        self.escritura = {e.lower() for e in config["extensiones_escritura"]}
        self.prohibidas = [p.lower().strip("/") for p in config["rutas_protegidas"]]

    def ruta(self, texto, escribir=False):
        texto = texto.strip().strip("\"'`").replace("\\", "/")
        if not texto or ":" in texto or texto.startswith("/"):
            raise ValueError(f"'{texto}' debe ser una ruta relativa al proyecto")
        completa = (self.raiz / texto).resolve()
        if not completa.is_relative_to(self.raiz) or completa == self.raiz:
            raise ValueError(f"'{texto}' queda fuera del proyecto")
        relativa = completa.relative_to(self.raiz).as_posix()
        partes = relativa.lower().split("/")
        if any(p.startswith(".") or p.rstrip(" .") != p for p in partes):
            raise ValueError(f"'{relativa}' esta protegida")
        if re.search(r"(secret|credential|password|token|\.pem$|\.key$|\.pfx$|\.keystore$)", partes[-1]):
            raise ValueError(f"'{relativa}' esta protegida")
        if escribir:
            baja = relativa.lower()
            if any(baja == p or baja.startswith(p + "/") for p in self.prohibidas):
                raise ValueError(f"'{relativa}' esta protegida contra escritura")
            if completa.suffix.lower() not in self.escritura:
                raise ValueError(f"No se permite escribir archivos '{completa.suffix or 'sin extension'}'")
        return completa, relativa

    def leer(self, texto, maximo=12000):
        base, _, rango = texto.partition("#")
        completa, relativa = self.ruta(base)
        if completa.is_dir():
            return relativa, "\n".join(sorted(p.name + ("/" if p.is_dir() else "") for p in completa.iterdir() if not p.name.startswith("."))[:200])
        if not completa.is_file():
            raise ValueError(f"No existe '{relativa}'")
        contenido = completa.read_text(encoding="utf-8-sig", errors="replace")
        lineas = contenido.splitlines()
        m = re.fullmatch(r"L?(\d+)(?:-L?(\d+))?", rango.strip())
        if m:
            desde = max(int(m.group(1)), 1)
            hasta = int(m.group(2) or desde + 200)
            contenido = "\n".join(lineas[desde - 1:hasta])
            relativa += f" (lineas {desde}-{min(hasta, len(lineas))} de {len(lineas)})"
        if len(contenido) > maximo:
            contenido = contenido[:maximo] + f"\n... cortado: el archivo tiene {len(lineas)} lineas; pide un tramo con [LEER: ruta#L1-L200]"
        return relativa, contenido

    def imagen(self, texto):
        completa, relativa = self.ruta(texto)
        tipo = IMAGENES.get(completa.suffix.lower())
        if not tipo or not completa.is_file():
            raise ValueError(f"'{relativa}' no es una imagen existente")
        if completa.stat().st_size > 8 * 1024 * 1024:
            raise ValueError(f"'{relativa}' pesa mas de 8 MB")
        return completa, tipo

    def escribir(self, completa, contenido):
        completa.parent.mkdir(parents=True, exist_ok=True)
        crlf, bom = False, False
        if completa.exists():
            crudo = completa.read_bytes()
            crlf, bom = b"\r\n" in crudo, crudo.startswith(b"\xef\xbb\xbf")
        contenido = contenido.replace("\r\n", "\n")
        if not contenido.endswith("\n"):
            contenido += "\n"
        datos = (contenido.replace("\n", "\r\n") if crlf else contenido).encode("utf-8")
        temporal = completa.with_name(completa.name + ".tsa_tmp")
        temporal.write_bytes((b"\xef\xbb\xbf" if bom else b"") + datos)
        os.replace(temporal, completa)

    def preparar(self, salida):
        nuevos, errores = {}, list(salida.errores)
        for texto, contenido in salida.archivos:
            try:
                completa, relativa = self.ruta(texto, True)
                if len(contenido) > 400000:
                    raise ValueError(f"'{relativa}' es demasiado grande")
                nuevos[relativa] = (completa, contenido)
            except ValueError as e:
                errores.append(str(e))
        for texto, cambios in salida.ediciones:
            try:
                completa, relativa = self.ruta(texto, True)
                if relativa in nuevos:
                    actual = nuevos[relativa][1]
                elif completa.is_file():
                    actual = completa.read_text(encoding="utf-8-sig").replace("\r\n", "\n")
                else:
                    raise ValueError(f"No existe '{relativa}'; usa [ARCHIVO: ...] para crearlo")
                for i, (viejo, nuevo) in enumerate(cambios, 1):
                    veces = actual.count(viejo) if viejo.strip() else 0
                    if veces != 1:
                        raise ValueError(f"'{relativa}', cambio {i}: el texto BUSCAR aparece {veces} veces (debe ser 1). No se aplico nada en ese archivo")
                    actual = actual.replace(viejo, nuevo, 1)
                nuevos[relativa] = (completa, actual)
            except (ValueError, UnicodeDecodeError) as e:
                errores.append(str(e))
        return nuevos, errores


class Compilador:
    def __init__(self, raiz, config, datos):
        self.raiz = Path(raiz)
        self.permitidos = [shlex.split(c) for c in config["comandos_permitidos"]]
        self.salida = Path(datos).resolve() / "compilacion"
        self.limite = config["limite_compilar_s"]

    def comando(self, texto):
        partes = shlex.split(texto.strip().strip("`"))
        if not any(partes[:len(p)] == p for p in self.permitidos):
            raise ValueError(f"Comando no permitido: {texto}. Permitidos: {', '.join(' '.join(p) for p in self.permitidos)}")
        for p in partes[2:]:
            if not re.fullmatch(r"[\w./=:-]+", p) or ".." in p or p.startswith("/") or re.match(r"[A-Za-z]:", p):
                raise ValueError(f"Argumento no permitido: {p}")
            if p.startswith("-") and p.split("=")[0].split(":")[0] not in ("-c", "--configuration", "--nologo", "-v", "--verbosity", "--no-restore"):
                raise ValueError(f"Opcion no permitida: {p}")
        if partes[:2] == ["dotnet", "build"]:
            partes += ["--nologo", "-v", "q", "-o", str(self.salida)]
        return partes

    async def correr(self, texto):
        partes = self.comando(texto)
        ejecutable = shutil.which(partes[0])
        if not ejecutable:
            return 127, f"No se encontro '{partes[0]}'"
        proceso = await asyncio.create_subprocess_exec(
            ejecutable, *partes[1:], cwd=self.raiz, stdin=asyncio.subprocess.DEVNULL,
            stdout=asyncio.subprocess.PIPE, stderr=asyncio.subprocess.STDOUT)
        try:
            salida, _ = await asyncio.wait_for(proceso.communicate(), self.limite)
        except (asyncio.TimeoutError, asyncio.CancelledError) as e:
            subprocess.run(["taskkill", "/T", "/F", "/PID", str(proceso.pid)], capture_output=True) if os.name == "nt" else proceso.kill()
            if isinstance(e, asyncio.CancelledError):
                raise
            return 124, f"Se paso de {self.limite} s"
        texto = salida.decode("utf-8", "replace").replace("\r", "")
        if proceso.returncode:
            utiles = list(dict.fromkeys(l.strip() for l in texto.split("\n") if re.search(r"\berror\b|FAIL|Exception", l)))
            texto = "\n".join(utiles or texto.strip().split("\n")[-25:])
        return proceso.returncode, texto.strip()


class Checkpoints:
    def __init__(self, raiz, datos):
        self.raiz = Path(raiz).resolve()
        self.repo = Path(datos).resolve() / "checkpoints.git"
        self.tocados = set()
        self.bueno = None
        self.listo = shutil.which("git") is not None

    def _git(self, *partes, entrada=None):
        r = subprocess.run(
            ["git", f"--git-dir={self.repo}", f"--work-tree={self.raiz}", "-c", "core.autocrlf=false", "-c", "core.safecrlf=false",
             "-c", "user.name=tsa", "-c", "user.email=tsa@localhost", "-c", "commit.gpgsign=false", "-c", "core.hooksPath=/dev/null", *partes],
            cwd=self.raiz, input=entrada, capture_output=True, text=True, encoding="utf-8", errors="replace")
        if r.returncode:
            raise RuntimeError(f"git {partes[0]}: {r.stderr.strip()[:300]}")
        return r.stdout.strip()

    def iniciar(self):
        if self.listo and not (self.repo / "HEAD").exists():
            self.repo.parent.mkdir(parents=True, exist_ok=True)
            subprocess.run(["git", "init", "--bare", "-q", str(self.repo)], capture_output=True, check=True)
            self._git("symbolic-ref", "HEAD", "refs/heads/tsa-checkpoint")

    def _commit(self, mensaje):
        for relativa in sorted(self.tocados):
            if (self.raiz / relativa).exists():
                self._git("add", "-f", "--", relativa)
            else:
                self._git("rm", "-q", "--cached", "--ignore-unmatch", "--", relativa)
        self._git("commit", "-q", "--allow-empty", "-m", mensaje)
        return self._git("rev-parse", "HEAD")

    def antes(self, relativas, mensaje):
        if not self.listo:
            return
        nuevas = set(relativas) - self.tocados
        self.tocados |= nuevas
        commit = self._commit(f"antes: {mensaje}")
        if self.bueno is None:
            self.bueno = commit
        elif nuevas:
            self._sumar_a_bueno(nuevas, commit)

    def _sumar_a_bueno(self, nuevas, commit):
        actual = self._git("rev-parse", "HEAD")
        self._git("read-tree", self.bueno)
        for relativa in sorted(nuevas):
            entrada = self._git("ls-tree", commit, "--", relativa)
            if entrada:
                modo, _, resto = entrada.split(" ", 2)
                self._git("update-index", "--add", "--cacheinfo", f"{modo},{resto.split()[0]},{relativa}")
        arbol = self._git("write-tree")
        self.bueno = self._git("commit-tree", arbol, "-p", actual, "-m", "base funcional")
        self._git("update-ref", "refs/heads/tsa-checkpoint", self.bueno)

    def marcar_bueno(self, mensaje):
        if self.listo and self.tocados:
            self.bueno = self._commit(f"funciona: {mensaje}")

    def restaurar(self):
        if not self.listo or self.bueno is None:
            return []
        self._commit("roto: copia antes de restaurar")
        vueltos = []
        for relativa in sorted(self.tocados):
            ruta = self.raiz / relativa
            if self._git("ls-tree", self.bueno, "--", relativa):
                self._git("checkout", "-q", self.bueno, "--", relativa)
            elif ruta.exists():
                ruta.unlink()
            vueltos.append(relativa)
        return vueltos

    def cerrar_tarea(self):
        self.tocados.clear()
        self.bueno = None
