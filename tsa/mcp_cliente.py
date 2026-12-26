import asyncio
import json
import os
import shutil
import sys
from pathlib import Path

LIMITE_LINEA = 64 * 1024 * 1024


class ServidorMcp:
    def __init__(self, nombre, datos, raiz):
        self.nombre = nombre
        self.datos = datos
        self.raiz = raiz
        self.proceso = None
        self.herramientas = {}
        self.error = ""
        self._id = 0
        self._espera = {}
        self._lectura = None

    @property
    def vivo(self):
        return self.proceso is not None and self.proceso.returncode is None

    def _comando(self):
        comando = self.datos.get("command", "")
        if not comando:
            raise ValueError("falta 'command' en mcp_servers.json")
        if comando.lower() in ("python", "python3"):
            return sys.executable
        ruta = shutil.which(comando)
        if not ruta:
            raise ValueError(f"no se encontro '{comando}'")
        return ruta

    async def iniciar(self):
        try:
            self.proceso = await asyncio.create_subprocess_exec(
                self._comando(), *[str(a) for a in self.datos.get("args", [])],
                stdin=asyncio.subprocess.PIPE, stdout=asyncio.subprocess.PIPE, stderr=asyncio.subprocess.DEVNULL,
                cwd=self.raiz, env={**os.environ, **self.datos.get("env", {})}, limit=LIMITE_LINEA)
            self._lectura = asyncio.create_task(self._leer())
            await self._pedir("initialize", {
                "protocolVersion": "2024-11-05", "capabilities": {}, "clientInfo": {"name": "tsa", "version": "4.0"}}, 60)
            await self._escribir({"jsonrpc": "2.0", "method": "notifications/initialized"})
            lista = await self._pedir("tools/list", {}, 60)
            self.herramientas = {h["name"]: h for h in lista.get("tools", [])}
            self.error = ""
        except (OSError, ValueError, RuntimeError, asyncio.TimeoutError) as e:
            self.error = str(e) or type(e).__name__
            await self.cerrar()

    async def _escribir(self, objeto):
        if not self.vivo:
            raise RuntimeError(f"El servidor MCP '{self.nombre}' no esta activo")
        self.proceso.stdin.write((json.dumps(objeto, ensure_ascii=False) + "\n").encode("utf-8"))
        await self.proceso.stdin.drain()

    async def _pedir(self, metodo, parametros, limite):
        self._id += 1
        numero = self._id
        futuro = asyncio.get_running_loop().create_future()
        self._espera[numero] = futuro
        try:
            await self._escribir({"jsonrpc": "2.0", "id": numero, "method": metodo, "params": parametros})
            respuesta = await asyncio.wait_for(futuro, limite)
        finally:
            self._espera.pop(numero, None)
        if "error" in respuesta:
            raise RuntimeError(str(respuesta["error"].get("message", respuesta["error"])))
        return respuesta.get("result", {})

    async def _leer(self):
        try:
            while linea := await self.proceso.stdout.readline():
                try:
                    objeto = json.loads(linea)
                except ValueError:
                    continue
                futuro = self._espera.get(objeto.get("id")) if isinstance(objeto, dict) else None
                if futuro and not futuro.done():
                    futuro.set_result(objeto)
        except (ValueError, OSError):
            pass
        for futuro in self._espera.values():
            if not futuro.done():
                futuro.set_exception(RuntimeError(f"El servidor MCP '{self.nombre}' se cerro"))

    async def llamar(self, herramienta, argumentos, limite):
        if not self.vivo:
            await self.iniciar()
        if not self.vivo:
            raise RuntimeError(self.error or "servidor caido")
        if herramienta not in self.herramientas:
            raise ValueError(f"'{herramienta}' no existe en {self.nombre}. Disponibles: {', '.join(self.herramientas)}")
        resultado = await self._pedir("tools/call", {"name": herramienta, "arguments": argumentos}, limite)
        contenido = resultado.get("content", [])
        texto = "\n".join(c.get("text", "") for c in contenido if c.get("type") == "text")
        imagenes = [{"data": c["data"], "mimeType": c.get("mimeType", "image/png")} for c in contenido if c.get("type") == "image" and c.get("data")]
        return not resultado.get("isError", False), texto, imagenes

    async def cerrar(self):
        proceso, self.proceso = self.proceso, None
        if self._lectura:
            self._lectura.cancel()
            self._lectura = None
        if proceso and proceso.returncode is None:
            try:
                proceso.kill()
                await proceso.wait()
            except (OSError, ProcessLookupError):
                pass


class Mcp:
    def __init__(self, archivo, raiz):
        datos = json.loads(Path(archivo).read_text(encoding="utf-8"))
        self.servidores = {n: ServidorMcp(n, d, raiz) for n, d in datos.get("mcpServers", {}).items() if d.get("activo", True)}
        self.apagados = [n for n, d in datos.get("mcpServers", {}).items() if not d.get("activo", True)]

    async def iniciar(self):
        await asyncio.gather(*(s.iniciar() for s in self.servidores.values()))

    async def cerrar(self):
        await asyncio.gather(*(s.cerrar() for s in self.servidores.values()))

    async def llamar(self, servidor, herramienta, argumentos, limite=120):
        s = self.servidores.get(servidor)
        if not s:
            raise ValueError(f"No hay servidor MCP '{servidor}'. Activos: {', '.join(self.servidores) or 'ninguno'}")
        return await s.llamar(herramienta, argumentos, limite)

    def catalogo(self, maximo=7000):
        lineas = []
        for s in self.servidores.values():
            for h in s.herramientas.values():
                esquema = h.get("inputSchema", {})
                pedidos = esquema.get("required", [])
                campos = ", ".join(c if c in pedidos else c + "?" for c in list(esquema.get("properties", {}))[:14])
                lineas.append(f"- {s.nombre} | {h['name']}({campos}): {' '.join(h.get('description', '').split())[:110]}")
        texto = "\n".join(lineas)
        if len(texto) > maximo:
            texto = "\n".join(l.split("): ")[0] + ")" for l in lineas)
        return texto[:maximo] or "- (ninguno conectado)"
