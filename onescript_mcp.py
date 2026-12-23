import json
import os
import sys
import urllib.error
import urllib.parse
import urllib.request

ENGINE_URL = os.environ.get("ONESCRIPT_URL", "http://localhost:5050").rstrip("/")
TIMEOUT = float(os.environ.get("ONESCRIPT_TIMEOUT", "30"))
SERVER_INFO = {"name": "onescript", "version": "1.0.0"}
DEFAULT_PROTOCOL = "2024-11-05"

try:
    sys.stdout.reconfigure(encoding="utf-8", errors="replace", newline="\n")
    sys.stdin.reconfigure(encoding="utf-8", errors="replace")
except Exception:
    pass

OPEN_OBJECT = {"type": "object", "additionalProperties": True}

TOOLS = [
    {
        "name": "onescript_status",
        "description": "OneScript Engine: FPS, frametime, RAM, mode (Edit/Play), draw calls, culling, camera and the entity list.",
        "inputSchema": {
            "type": "object",
            "properties": {"entities": {"type": "boolean", "description": "Include the entity list (default true)."}},
        },
        "route": ("GET", "/status"),
    },
    {
        "name": "onescript_scene",
        "description": (
            "OneScript Engine scene control (POST /scene). Pass 'action' plus its fields, or {batch:[...]} for several. "
            "Actions: spawn {name, primitive:cube|sphere|cylinder|cone|plane|torus | model:'Models/x.glb', position:[x,y,z], "
            "rotation:[pitch,yaw,roll] degrees, scale, color:'#RRGGBB(AA)', parent, tag, layer, active, collider:{shape:box|sphere|capsule, size, radius, height, trigger} or true, "
            "camera:{mode:fixed|follow|orbit, target, offset, distance, yaw, pitch, fov, priority}, components:[{type,...}]}; "
            "update {name|id, same fields, rename, removeComponents}; delete {name|id}; clear; get {name}; list; "
            "load {path: Scenes/x.scene.json | Prefabs/x.prefab.json | Models/x.glb}; save {path}; save_prefab {name, path}; "
            "environment {sunDirection, sunColor, sunIntensity, ambient, fog, fogColor, fogDensity, skyTop, skyHorizon, skyGround}; "
            "camera {shake:{intensity,duration}, fovKick:{amount,duration}} or {name, ...camera fields}; editor_camera {position, target, fov, focus}; "
            "input_map {map:{actions:{jump:['key:Space','pad:RightFaceDown']}, axes:{move_x:{negative,positive,analog:['padaxis:LeftX']}}}}; "
            "emit {event, payload}; play; stop; select {name}; view {preset: pc|16:9|20:9, gizmos}; gizmos {enabled}. "
            "Primitive 'grid' is a subdivided 1x1 plane (scale it; use shading:'water'). Extra component shortcuts on spawn/update: "
            "rigidbody {mass, velocity, gravity, kinematic, drag, friction, bounciness}, navAgent {speed, target}, emitter {preset, rate}, "
            "audio {clip, loop, playOnStart, spatial}, shading lit|cel|unlit|water, outline. "
            "World: terrain {seed, height, scale, octaves, chunkSize, resolution, viewDistance, shading, colors{sand,grass,rock,snow}, position, enabled:false removes}; "
            "instancing {name, model, count, area:[w,d], circle, seed, scaleRange, onTerrain, shading, remove}; "
            "physics {gravity, enabled}; raycast {origin, direction, maxDistance}; "
            "nav {op: build {center, size:[w,d], cellSize, agentRadius, maxSlope, debug} | path {from,to} | move {entity, to | target, speed} | stop | debug | clear}; "
            "particles {op: burst {preset: spark|hit|dust|smoke|fire|explosion|magic|splash, position | entity, direction, scale, count, color} | define {name, base, ...} | emitter {entity, preset} | list | clear}; "
            "audio {op: play {clip:'Audio/x.wav', position | entity, volume, pitch, loop} | stop {id} | stopAll | music {clip, loop, fade} | stopMusic | volume {master,sfx,music} | list}."
        ),
        "inputSchema": OPEN_OBJECT,
        "route": ("POST", "/scene"),
    },
    {
        "name": "onescript_ui",
        "description": (
            "OneScript Engine runtime UI (POST /ui). action: create | update | delete | clear {scope: all|touch|canvas} | list | save {name} | load {name}. "
            "Canvas elements (1280x720 reference, auto-scaled): type panel | text | bar | image | button with {id, anchor:[0..1,0..1] or topLeft|top|topRight|left|center|right|bottomLeft|bottom|bottomRight, "
            "pivot, offset:[px,px], size:[px,px], text, fontSize, align, color, background, fill, value (0..1 for bar), image:'Textures/x.png', roundness, layer, event}. "
            "Canvas buttons emit 'ui:<id>' (or 'event') and 'ui:click'. "
            "Touch controls: type 'joystick' {id, anchor:[0..1,0..1], radius (fraction of screen), axisX, axisY, floating, zone:[x,y,w,h]} "
            "or 'button' WITH 'input' {id, anchor, radius, input (action name), label, color}."
        ),
        "inputSchema": OPEN_OBJECT,
        "route": ("POST", "/ui"),
    },
    {
        "name": "onescript_mesh",
        "description": "OneScript Engine procedural mesh factory (POST /mesh). Body: {name, parts:[{type: box|sphere|cylinder|cone|prism|capsule|torus|extrude, position, rotation, scale, color '#RRGGBB', bevel, smooth, size/radius/height/radiusTop/sides/tube/path}], shading: lit|cel|unlit|water, outline (width or true), outlineColor, preview (default true), spawn (default false), entity, position}. Writes Models/<name>.glb, Models/<name>.mesh.json and Previews/<name>.png (front, side, top, 45deg views). Open the png to check the result.",
        "inputSchema": OPEN_OBJECT,
        "route": ("POST", "/mesh"),
    },
    {
        "name": "onescript_anim",
        "description": "OneScript Engine animation (POST /anim). action: rig {entity, colors{bone:hex}, skin, legs, shading, outline, position} creates a 6-bone UniversalRig (Torso, Cabeza, Brazo_Izq, Brazo_Der, Pierna_Izq, Pierna_Der) + Animator; save {name, clip:{tracks:{bone:[{t, rot:[x,y,z], pos, ease: linear|easeIn|easeOut|cubic}]} or steps:[{pose, duration, hold, ease}], events:[{t, type: hitStop|cameraShake|particles|sound|event, duration, intensity, name}], loop}} -> Anims/<name>.anim.json; play {entity, clip: name|inline object, loop, speed, fade}; stop {entity}; attach {entity, socket: Mano_Izq|Mano_Der|Cabeza_Top|Espalda|Pie_Izq|Pie_Der, item or model}; list; get {entity}. Clips run in Edit mode too; hitStop/cameraShake only take effect while playing.",
        "inputSchema": OPEN_OBJECT,
        "route": ("POST", "/anim"),
    },
    {
        "name": "onescript_script",
        "description": "OneScript Engine C# scripting with hot reload (POST /script). action: write {name, code} (no code = template) | create | compile | list | get {name} | delete {name} | attach {entity, script, fields:{PublicField: value}} | detach {entity, script}. Scripts are classes deriving from ScriptBehaviour (overrides: Start, Update(dt), FixedUpdate(dt), OnDestroy, OnCollisionEnter(other, normal), OnTriggerEnter(other), OnTriggerExit(other)); helpers: Entity, Scene, Input, Physics, Audio, Particles, Ui, Nav, Events, Scheduler, Cameras, Saves, Time, Find, Spawn, Destroy, Print, On, Emit, After. Public float/int/bool/string/Vector2/Vector3/Color/enum fields are saved with the scene and kept across reloads. Compile errors come back with file, line and column; the previous version keeps running.",
        "inputSchema": OPEN_OBJECT,
        "route": ("POST", "/script"),
    },
    {
        "name": "onescript_screenshot",
        "description": "Capture the OneScript viewport to Project/Captures/<name>.png and return the path.",
        "inputSchema": {
            "type": "object",
            "properties": {
                "clean": {"type": "boolean", "description": "Viewport only, without editor panels."},
                "name": {"type": "string", "description": "File name without extension (default 'shot')."},
            },
        },
        "route": ("GET", "/screenshot"),
    },
    {
        "name": "onescript_logs",
        "description": "Latest OneScript Engine logs, warnings and exceptions.",
        "inputSchema": {
            "type": "object",
            "properties": {
                "since": {"type": "integer", "description": "Only entries with id greater than this."},
                "level": {"type": "string", "enum": ["info", "warn", "error"]},
                "limit": {"type": "integer", "description": "Max entries (default 50)."},
            },
        },
        "route": ("GET", "/logs"),
    },
]

TOOL_INDEX = {t["name"]: t for t in TOOLS}


def log(msg):
    try:
        sys.stderr.write(f"[onescript-mcp] {msg}\n")
        sys.stderr.flush()
    except Exception:
        pass


def send(message):
    sys.stdout.write(json.dumps(message, ensure_ascii=False) + "\n")
    sys.stdout.flush()


def call_engine(method, path, args):
    url = ENGINE_URL + path
    data = None
    headers = {"Accept": "application/json"}
    if method == "GET":
        query = {k: str(v).lower() if isinstance(v, bool) else str(v) for k, v in (args or {}).items() if v is not None}
        if query:
            url += "?" + urllib.parse.urlencode(query)
    else:
        data = json.dumps(args or {}, ensure_ascii=False).encode("utf-8")
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(url, data=data, headers=headers, method=method)
    try:
        with urllib.request.urlopen(req, timeout=TIMEOUT) as resp:
            return json.loads(resp.read().decode("utf-8") or "{}")
    except urllib.error.HTTPError as e:
        body = e.read().decode("utf-8", errors="replace")
        try:
            return json.loads(body)
        except ValueError:
            return {"ok": False, "status": e.code, "error": body or str(e)}
    except (urllib.error.URLError, TimeoutError, ConnectionError, OSError) as e:
        reason = getattr(e, "reason", e)
        return {
            "ok": False,
            "status": 0,
            "error": f"OneScript Engine is not reachable at {ENGINE_URL} ({reason}). Open OneScript.exe first.",
        }


def tool_result(payload):
    ok = bool(payload.get("ok")) if isinstance(payload, dict) else False
    return {
        "content": [{"type": "text", "text": json.dumps(payload, ensure_ascii=False, indent=1)}],
        "isError": not ok,
    }


def handle(msg):
    method = msg.get("method")
    msg_id = msg.get("id")
    params = msg.get("params") or {}

    if method == "initialize":
        version = params.get("protocolVersion") or DEFAULT_PROTOCOL
        return {
            "protocolVersion": version,
            "capabilities": {"tools": {"listChanged": False}},
            "serverInfo": SERVER_INFO,
        }
    if method == "ping":
        return {}
    if method == "tools/list":
        return {"tools": [{k: v for k, v in t.items() if k != "route"} for t in TOOLS]}
    if method == "tools/call":
        name = params.get("name")
        tool = TOOL_INDEX.get(name)
        if tool is None:
            return tool_result({"ok": False, "error": f"Unknown tool: {name}"})
        args = params.get("arguments") or {}
        if not isinstance(args, dict):
            return tool_result({"ok": False, "error": "arguments must be an object"})
        verb, path = tool["route"]
        return tool_result(call_engine(verb, path, args))
    if msg_id is None:
        return None
    raise LookupError(f"Method not found: {method}")


def main():
    log(f"ready, engine at {ENGINE_URL}")
    for line in sys.stdin:
        line = line.strip()
        if not line:
            continue
        try:
            msg = json.loads(line)
        except ValueError as e:
            send({"jsonrpc": "2.0", "id": None, "error": {"code": -32700, "message": f"Parse error: {e}"}})
            continue
        if not isinstance(msg, dict):
            continue
        msg_id = msg.get("id")
        try:
            result = handle(msg)
            if msg_id is not None:
                send({"jsonrpc": "2.0", "id": msg_id, "result": result if result is not None else {}})
        except LookupError as e:
            if msg_id is not None:
                send({"jsonrpc": "2.0", "id": msg_id, "error": {"code": -32601, "message": str(e)}})
        except Exception as e:
            log(f"error handling {msg.get('method')}: {e}")
            if msg_id is not None:
                send({"jsonrpc": "2.0", "id": msg_id, "error": {"code": -32603, "message": str(e)}})


if __name__ == "__main__":
    main()
