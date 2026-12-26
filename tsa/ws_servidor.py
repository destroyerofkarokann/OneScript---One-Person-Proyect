import asyncio
import base64
import hashlib
import json
import struct

GUID = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11"
MAX_MENSAJE = 32 * 1024 * 1024


class Conexion:
    def __init__(self, lector, escritor, origen):
        self.lector = lector
        self.escritor = escritor
        self.origen = origen
        self.abierta = True
        self._candado = asyncio.Lock()

    async def _marco(self, codigo, datos):
        largo = len(datos)
        if largo < 126:
            cabecera = struct.pack("!BB", 0x80 | codigo, largo)
        elif largo < 65536:
            cabecera = struct.pack("!BBH", 0x80 | codigo, 126, largo)
        else:
            cabecera = struct.pack("!BBQ", 0x80 | codigo, 127, largo)
        async with self._candado:
            self.escritor.write(cabecera + datos)
            await self.escritor.drain()

    async def enviar(self, objeto):
        if not self.abierta:
            raise ConnectionError("La extension no esta conectada")
        await self._marco(1, json.dumps(objeto, ensure_ascii=False).encode("utf-8"))

    async def mensajes(self):
        partes = bytearray()
        while True:
            a, b = await self.lector.readexactly(2)
            codigo, largo = a & 15, b & 127
            if not b & 128:
                raise ConnectionError("Marco sin mascara")
            if largo == 126:
                largo = struct.unpack("!H", await self.lector.readexactly(2))[0]
            elif largo == 127:
                largo = struct.unpack("!Q", await self.lector.readexactly(8))[0]
            if largo + len(partes) > MAX_MENSAJE:
                raise ConnectionError("Mensaje demasiado grande")
            mascara = await self.lector.readexactly(4)
            crudo = await self.lector.readexactly(largo)
            clave = (mascara * (largo // 4 + 1))[:largo]
            datos = (int.from_bytes(crudo, "big") ^ int.from_bytes(clave, "big")).to_bytes(largo, "big") if largo else b""
            if codigo == 8:
                await self._marco(8, datos[:2])
                return
            if codigo == 9:
                await self._marco(10, datos)
                continue
            if codigo == 10:
                continue
            partes += datos
            if a & 128:
                texto = bytes(partes).decode("utf-8", "replace")
                partes.clear()
                try:
                    objeto = json.loads(texto)
                except ValueError:
                    continue
                if isinstance(objeto, dict):
                    yield objeto

    async def cerrar(self):
        self.abierta = False
        try:
            self.escritor.close()
            await self.escritor.wait_closed()
        except (OSError, ConnectionError):
            pass


async def _saludo(lector, escritor):
    peticion = (await asyncio.wait_for(lector.readuntil(b"\r\n\r\n"), 10)).decode("latin-1")
    cabeceras = {}
    for linea in peticion.split("\r\n")[1:]:
        clave, _, valor = linea.partition(":")
        cabeceras[clave.strip().lower()] = valor.strip()
    origen = cabeceras.get("origin", "")
    llave = cabeceras.get("sec-websocket-key")
    if not llave or not origen.startswith("chrome-extension://"):
        escritor.write(b"HTTP/1.1 403 Forbidden\r\nContent-Length: 0\r\nConnection: close\r\n\r\n")
        await escritor.drain()
        return None
    firma = base64.b64encode(hashlib.sha1((llave + GUID).encode()).digest()).decode()
    escritor.write(
        f"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {firma}\r\n\r\n".encode()
    )
    await escritor.drain()
    return origen


async def servir(puerto, al_conectar):
    async def atender(lector, escritor):
        conexion = None
        try:
            origen = await _saludo(lector, escritor)
            if origen is None:
                return
            conexion = Conexion(lector, escritor, origen)
            await al_conectar(conexion)
        except (asyncio.IncompleteReadError, asyncio.LimitOverrunError, asyncio.TimeoutError, ConnectionError, OSError):
            pass
        finally:
            if conexion:
                await conexion.cerrar()
            else:
                escritor.close()

    return await asyncio.start_server(atender, "127.0.0.1", puerto)
