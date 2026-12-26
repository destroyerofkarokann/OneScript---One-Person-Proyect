import base64
import json
import math
import os
import sys
import urllib.error
import urllib.parse
import urllib.request
from pathlib import Path

ENGINE_URL = os.environ.get("ONESCRIPT_URL", "http://localhost:5050").rstrip("/")
TIMEOUT = float(os.environ.get("ONESCRIPT_TIMEOUT", "30"))
SERVER_INFO = {"name": "onescript", "version": "2.5.0"}
DEFAULT_PROTOCOL = "2024-11-05"
SLOW_ROUTES = {"/script", "/mesh", "/forma/build", "/forma/preview", "/rig/export"}

BASE_DIR = Path(__file__).resolve().parent
PROJECT_DIR = Path(os.environ.get("ONESCRIPT_PROJECT_DIR", str(BASE_DIR / "Project"))).resolve()
CORE_DIR = BASE_DIR / "Core"

PROJECT_FOLDERS = [
    "Anims",
    "Audio",
    "Captures",
    "Models",
    "Prefabs",
    "Previews",
    "Saves",
    "Scenes",
    "Scripts",
    "Textures",
]

MEMORY_FILES = {
    "engine": "IA-MEM-ENGINE.md",
    "mesh": "IA-MEM-MESH.md",
    "game": "IA-MEM-GAME.md",
}

DEFAULT_MEMORIES = {
    "engine": (
        "# MEMORIA DEL MOTOR (OneScript Engine + Anim)\n"
        "- Stack: C# (.NET 8) + Raylib-cs + SharpGLTF.\n"
        "- Meta: 60 FPS estables estilo Payback 3 (PC + Android APK).\n"
        "- API local: http://localhost:5050\n"
    ),
    "mesh": (
        "# MEMORIA DE MODELAJE 3D (OneScript Mesh)\n"
        "- Estilo: Cel-shading anime, auto-bevel, outline ligero.\n"
        "- Modelos exportados listos: [Ninguno todavía]\n"
    ),
    "game": (
        "# MEMORIA DEL JUEGO: ULTIMATE SEA PIRATE WORLD\n"
        "- Regla #1: Cero grindeo aburrido, combate dinámico PC + táctil.\n"
        "- Islas: [Ninguna] | Frutas: [Ninguna] | Espadas: [Ninguna] | Jefes: [Ninguno]\n"
    ),
}

try:
    sys.stdout.reconfigure(encoding="utf-8", errors="replace", newline="\n")
    sys.stdin.reconfigure(encoding="utf-8", errors="replace")
except Exception:
    pass

OPEN_OBJECT = {"type": "object", "additionalProperties": True}
VEC3 = {"type": "array", "items": {"type": "number"}, "minItems": 3, "maxItems": 3}
CAMERA_SCOPE = {
    "type": "string",
    "enum": ["auto", "editor", "game"],
    "description": "auto (default) moves the editor camera in Edit and the game camera in Play.",
}

TOOLS = [
    {
        "name": "list_roblox_studios",
        "description": "Compatibility bridge check: reports OneScript Engine connection status.",
        "inputSchema": OPEN_OBJECT,
        "local": "compat_studios",
    },
    {
        "name": "get_studio_state",
        "description": "Compatibility bridge check: reports active OneScript Engine scene state.",
        "inputSchema": OPEN_OBJECT,
        "local": "compat_state",
    },
    {
        "name": "onescript_help",
        "description": "Self-documented catalog of every OneScript Engine command: endpoint, required and optional params (types, defaults, ranges) and a valid examplePayload. Call it before using a command for the first time or after an INVALID_SCHEMA error.",
        "inputSchema": {
            "type": "object",
            "properties": {
                "name": {"type": "string", "description": "Filter by command name, e.g. 'camera' or 'scene.spawn'."},
                "endpoint": {"type": "string", "description": "Filter by endpoint, e.g. '/scene'."},
            },
        },
        "route": ("GET", "/commands"),
    },
    {
        "name": "onescript_inspect_scene",
        "description": "Structured live scene state: entities (id, name, active, parent, transform, components, materialSummary), active camera, playState (Edit|Play|Pause), FPS and latest console errors.",
        "inputSchema": {
            "type": "object",
            "properties": {
                "details": {"type": "boolean", "description": "Include full component data (default false)."},
                "entity": {"type": "string", "description": "Only this entity and its children."},
                "errors": {"type": "integer", "minimum": 0, "maximum": 100, "description": "How many recent errors to include (default 10)."},
            },
        },
        "route": ("GET", "/scene/state"),
    },
    {
        "name": "onescript_raycast",
        "description": "Cast a ray against colliders and terrain. Returns {hit, entityName, point, normal, distance}.",
        "inputSchema": {
            "type": "object",
            "properties": {
                "origin": VEC3,
                "direction": VEC3,
                "maxDistance": {"type": "number", "exclusiveMinimum": 0, "description": "Default 1000."},
                "ignore": {"type": "string", "description": "Entity to ignore, with its children."},
                "triggers": {"type": "boolean", "description": "Include triggers (default false)."},
            },
            "required": ["origin", "direction"],
        },
        "route": ("POST", "/scene/raycast"),
    },
    {
        "name": "onescript_scene_save",
        "description": "Save the whole scene (hierarchy, transforms, materials, components, scripts) to a .scene.json file.",
        "inputSchema": {
            "type": "object",
            "properties": {
                "path": {"type": "string", "description": "e.g. Scenes/level1.scene.json. Default: the open scene."},
                "name": {"type": "string"},
            },
        },
        "route": ("POST", "/scene/save"),
    },
    {
        "name": "onescript_scene_load",
        "description": "Load a .scene.json file, replacing the current scene.",
        "inputSchema": {
            "type": "object",
            "properties": {"path": {"type": "string"}},
            "required": ["path"],
        },
        "route": ("POST", "/scene/load"),
    },
    {
        "name": "onescript_prefab_instantiate",
        "description": "Create a copy of a .prefab.json with its whole hierarchy. Create prefabs with onescript_scene {action: save_prefab}.",
        "inputSchema": {
            "type": "object",
            "properties": {
                "path": {"type": "string", "description": "e.g. Prefabs/Enemy.prefab.json"},
                "name": {"type": "string"},
                "position": VEC3,
                "rotation": {"type": "array", "items": {"type": "number"}, "description": "[pitch,yaw,roll] degrees."},
                "scale": {"description": "Number or [x,y,z]."},
                "parent": {"type": "string"},
            },
            "required": ["path"],
        },
        "route": ("POST", "/prefab/instantiate"),
    },
    {
        "name": "onescript_camera_set",
        "description": "Place and configure the camera. follow and orbital need targetEntity. In Play it drives an 'ApiCamera' entity that overrides the game camera until release:true.",
        "inputSchema": {
            "type": "object",
            "properties": {
                "position": VEC3,
                "lookAt": {"description": "[x,y,z] or an entity name."},
                "fov": {"type": "number", "minimum": 15, "maximum": 120, "description": "Default 60."},
                "mode": {"type": "string", "enum": ["orbital", "free", "follow", "cutscene"], "description": "Default free. cutscene glides to the pose in Play."},
                "targetEntity": {"type": "string"},
                "distance": {"type": "number", "minimum": 0.5, "maximum": 1000},
                "offset": VEC3,
                "smoothSpeed": {"type": "number", "minimum": 0, "maximum": 60},
                "scope": CAMERA_SCOPE,
                "release": {"type": "boolean", "description": "Remove ApiCamera and return control to the game camera."},
            },
        },
        "route": ("POST", "/camera/set"),
    },
    {
        "name": "onescript_camera_orbit",
        "description": "Orbit the camera around a point or entity. Useful to look at something from several angles before onescript_vision_check.",
        "inputSchema": {
            "type": "object",
            "properties": {
                "target": {"description": "[x,y,z] or an entity name."},
                "yaw": {"type": "number", "description": "Degrees (default 0)."},
                "pitch": {"type": "number", "description": "Degrees, clamped to -89..89 (default 20)."},
                "distance": {"type": "number", "minimum": 0.5, "maximum": 1000, "description": "Default 8."},
                "fov": {"type": "number", "minimum": 15, "maximum": 120},
                "scope": CAMERA_SCOPE,
            },
            "required": ["target"],
        },
        "route": ("POST", "/camera/orbit"),
    },
    {
        "name": "onescript_sky_set",
        "description": "Procedural sky, sun and scene light. preset (day|sunset|night) is applied first; the other fields adjust it. Also toggles shadow mapping and post-processing (bloom, ACES tone mapping, FXAA). Saved with the scene.",
        "inputSchema": {
            "type": "object",
            "properties": {
                "preset": {"type": "string", "enum": ["day", "sunset", "night"]},
                "zenith": {"type": "string", "description": "#RRGGBB"},
                "horizon": {"type": "string", "description": "#RRGGBB"},
                "ground": {"type": "string", "description": "#RRGGBB"},
                "sunDirection": VEC3,
                "sunColor": {"type": "string"},
                "sunIntensity": {"type": "number", "minimum": 0, "maximum": 20},
                "sunSize": {"type": "number", "minimum": 0, "maximum": 45, "description": "Disc radius in degrees; 0 hides it."},
                "glow": {"type": "number", "minimum": 0, "maximum": 5},
                "stars": {"type": "number", "minimum": 0, "maximum": 3},
                "ambient": {"type": "string"},
                "shadowColor": {"type": "string", "description": "Cel shadow tone."},
                "celSoftness": {"type": "number", "minimum": 0.001, "maximum": 0.4},
                "fog": {"type": "boolean"},
                "fogColor": {"type": "string"},
                "fogDensity": {"type": "number", "minimum": 0, "maximum": 1},
                "shadows": {"description": "true/false or {enabled, strength, distance, softness, resolution}."},
                "post": {"description": "true/false or {enabled, bloom, bloomThreshold, bloomIntensity, toneMapping, exposure, fxaa}."},
            },
        },
        "route": ("POST", "/sky/set"),
    },
    {
        "name": "onescript_particle_spawn",
        "description": "Spawn 3D particles: one burst, or a continuous emission when duration > 0 (it follows entity). Any preset field can be overridden. Needs position or entity.",
        "inputSchema": {
            "type": "object",
            "properties": {
                "preset": {"type": "string", "description": "spark|hit|dust|smoke|fire|explosion|magic|splash|aura|energy or a defined one."},
                "position": VEC3,
                "entity": {"type": "string"},
                "offset": VEC3,
                "direction": VEC3,
                "scale": {"type": "number", "minimum": 0, "maximum": 100},
                "count": {"type": "integer", "minimum": 0, "maximum": 2000},
                "duration": {"type": "number", "minimum": 0, "maximum": 600},
                "rate": {"type": "number", "minimum": 0, "maximum": 5000},
                "lifetime": {"type": "number", "minimum": 0.02, "maximum": 30},
                "speed": {"type": "number"},
                "spread": {"type": "number", "minimum": 0, "maximum": 180},
                "gravity": {"type": "number"},
                "drag": {"type": "number", "minimum": 0},
                "radius": {"type": "number", "minimum": 0},
                "size": {"type": "number", "minimum": 0},
                "endSize": {"type": "number", "minimum": 0},
                "sizes": {"type": "array", "items": {"type": "number"}, "description": "Size curve over life."},
                "color": {"type": "string"},
                "endColor": {"type": "string"},
                "colors": {"type": "array", "items": {"type": "string"}, "description": "Color gradient over life, #RRGGBBAA."},
                "additive": {"type": "boolean"},
            },
        },
        "route": ("POST", "/particle/spawn"),
    },
    {
        "name": "onescript_texture_generate",
        "description": "Generate a deterministic, seamless (tileable) procedural texture, optionally with a tangent-space normal map. Saves Textures/<name>.png (and <name>_n.png) and can assign it to an entity. save:false returns a gen: reference that scenes regenerate by themselves.",
        "inputSchema": {
            "type": "object",
            "properties": {
                "preset": {"type": "string", "enum": ["rock", "wood", "marble", "clouds", "water_caustics", "bricks", "grass_stylized"]},
                "name": {"type": "string"},
                "size": {"type": "integer", "minimum": 16, "maximum": 2048, "description": "Default 256."},
                "seed": {"type": "integer"},
                "scale": {"type": "integer", "minimum": 1, "maximum": 16},
                "colorA": {"type": "string"},
                "colorB": {"type": "string"},
                "normalMap": {"description": "true or a strength 0..20."},
                "save": {"type": "boolean", "description": "Default true."},
                "entity": {"type": "string", "description": "Assign it to this entity."},
                "tiling": {"description": "Number or [u,v]."},
            },
            "required": ["preset"],
        },
        "route": ("POST", "/texture/generate"),
    },
    {
        "name": "onescript_audio_synth",
        "description": "Synthesize a 16-bit 44.1 kHz sound from a preset or from an oscillator with ADSR, frequency slide and low-pass. Returns clip, usable in audio play, AudioSource or Audio.Play in scripts. Needs preset or wave.",
        "inputSchema": {
            "type": "object",
            "properties": {
                "preset": {"type": "string", "enum": ["jump", "hit", "explosion", "coin", "laser", "footstep", "powerup", "ui_click"]},
                "wave": {"type": "string", "enum": ["Sine", "Square", "Sawtooth", "Triangle", "WhiteNoise", "PinkNoise"]},
                "frequency": {"type": "number", "minimum": 20, "maximum": 19000},
                "frequencySlide": {"type": "number", "description": "Hz per second."},
                "attack": {"type": "number", "minimum": 0, "maximum": 5},
                "decay": {"type": "number", "minimum": 0, "maximum": 5},
                "sustain": {"type": "number", "minimum": 0, "maximum": 1},
                "hold": {"type": "number", "minimum": 0, "maximum": 5},
                "release": {"type": "number", "minimum": 0, "maximum": 5},
                "lowPass": {"type": "number", "minimum": 0, "maximum": 20000},
                "volume": {"type": "number", "minimum": 0, "maximum": 1},
                "seed": {"type": "integer", "description": "Pitch variation; 0 is the original."},
                "name": {"type": "string", "description": "Save as Audio/<name>.wav."},
                "save": {"type": "boolean"},
                "play": {"type": "boolean", "description": "Default true."},
                "position": VEC3,
            },
        },
        "route": ("POST", "/audio/synth"),
    },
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
            "emit {event, payload}; play; stop; pause; resume; step {frames}; select {name}; undo; redo; open_code {path, line}; view {preset: pc|16:9|20:9, platform: pc|mobile (mobile shows touch controls), tool: move|rotate|scale, gizmos}; input {values:{move_y:1, jump:1}, seconds} simulates input in Play; gizmos {enabled}. "
            "Primitive 'grid' is a subdivided 1x1 plane (scale it; use shading:'water'). Extra component shortcuts on spawn/update: "
            "motor {moveSpeed, rotationSpeed, jumpForce, gravity, slopeLimit, useInput, cameraRelative} = CharacterMotor (camera-relative movement, use instead of rigidbody for characters), rigidbody {mass, velocity, gravity, kinematic, drag, friction, bounciness}, navAgent {speed, target}, emitter {preset, rate}, light {kind: point|spot|directional, color, intensity, range, spotAngle}, "
            "audio {clip, loop, playOnStart, spatial}, shading lit|cel|unlit|water, outline, rimColor, rimIntensity, rimPower, shadowTint, castShadows, receiveShadows, texture, normalMap, tiling, water {amplitude, frequency, speed, deepColor, foamColor, foam, foamWidth, depthFade}. "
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
        "name": "forma_build",
        "description": (
            "MiniForma parametric modeling (POST /forma/build): real CSG, bevels, lathe, spline sweeps and Catmull-Clark. Preferred over onescript_mesh for new models. "
            "Write 'forma' as piped text, one piece per line; every bare line is part of the model and 'name = piece' defines a reusable piece that is not drawn by itself. Units are meters, Y up, front is +Z, right is +X, pieces are created centered at the origin. "
            "Shapes: box(w,h,d) sphere(r) cylinder(r,h,top=) cone(r,h) torus(r,tube) prism(sides,r,h) capsule(r,h) lathe([[radius,y],...], segments=, angle=) "
            "sweep(path=[[x,y,z],...], section=circle|square|hex|triangle|flat|[[x,y],...], r=, curve=catmull|bezier|linear, scale=[1,0.2], twist=deg, closed=true) group(a,b). "
            "Operations after '|': move(x,y,z) rotate(x,y,z degrees) scale(s) mirror(x) union(p) cut(p) intersect(p) add(p) bevel(amount, select, segments=1..3) shell(thickness, open=top, outer=) "
            "inset(amount, select, depth=) extrude(amount, select, scale=) subdivide(levels, crease=angle) crease(select) color(#RRGGBB, select) smooth(angle) uv(auto|triplanar|cylindrical|none, scale) ao(strength, curvature). "
            "Selectors: top bottom front back left right sides all (faces); edges plus the same names, horizontal, convex, concave (edges). Combine with '+' and filter with '&' in quotes: \"top & y>0.5\". "
            "Example: 'box(2,1,1) | bevel(0.05) | cut(cylinder(0.3,3) | rotate(90,0,0)) | color(#8C6A4A)'. Put color after cut to paint the inside too. "
            "Returns triangles, closed, volume, width, height, depth and notes. save:false + spawn:true keeps it only in the scene as source 'forma:...', which also works anywhere a model path does."
        ),
        "inputSchema": {
            "type": "object",
            "properties": {
                "forma": {"type": ["string", "array"], "items": {"type": "string"}, "description": "Forma-Pipe text, or a list of lines."},
                "name": {"type": "string", "description": "Model name (Models/<name>.glb). Default 'forma'."},
                "save": {"type": "boolean", "description": "Default true."},
                "spawn": {"type": "boolean", "description": "Create or update the entity in the scene (default false)."},
                "entity": {"type": "string"},
                "position": VEC3,
                "rotation": {"type": "array", "items": {"type": "number"}, "description": "[pitch,yaw,roll] degrees."},
                "scale": {"description": "Number or [x,y,z]."},
                "shading": {"type": "string", "enum": ["lit", "cel", "unlit", "water"]},
                "outline": {"description": "Width or true/false (default 0.012)."},
                "outlineColor": {"type": "string"},
                "preview": {"type": "boolean", "description": "Write Previews/<name>.png (default true)."},
                "wireframe": {"type": "boolean"},
                "includeBase64": {"type": "boolean", "description": "Return the preview image (default false)."},
            },
            "required": ["forma"],
        },
        "route": ("POST", "/forma/build"),
    },
    {
        "name": "forma_preview",
        "description": "Look at a MiniForma piece before building it (POST /forma/preview): returns one image with front, side, top and perspective views, real Width/Height/Depth in meters and optional wireframe. Does not touch the scene or Models/. Same 'forma' syntax as forma_build.",
        "inputSchema": {
            "type": "object",
            "properties": {
                "forma": {"type": ["string", "array"], "items": {"type": "string"}},
                "name": {"type": "string", "description": "Previews/<name>.png (default 'forma_preview')."},
                "wireframe": {"type": "boolean", "description": "Default false."},
                "shading": {"type": "string", "enum": ["lit", "cel", "unlit", "water"]},
                "outline": {"description": "Width or true/false."},
                "outlineColor": {"type": "string"},
                "includeBase64": {"type": "boolean", "description": "Default true."},
            },
            "required": ["forma"],
        },
        "route": ("POST", "/forma/preview"),
    },
    {
        "name": "onescript_rig_create",
        "description": "Create or update an 18-bone skinned character (POST /rig/create) with AnimatorRig18, which picks idle, walk, run and jump from its movement. controller:true adds a capsule and CharacterMotor so the player can move it. Bones: Pelvis, Spine, Chest, Neck, Head, Shoulder/UpperArm/Forearm/Hand _L and _R, Thigh/Shin _L and _R, Foot_L (Foot_R is the end of Shin_R).",
        "inputSchema": {
            "type": "object",
            "properties": {
                "entity": {"type": "string"},
                "preset": {"type": "string", "enum": ["anime", "chibi", "heroic"]},
                "height": {"type": "number", "minimum": 0.2, "maximum": 20},
                "colors": {"type": "object", "description": "{skin, hair, shirt, pants, shoes, eyes} as #RRGGBB."},
                "position": VEC3,
                "rotation": {"type": "array", "items": {"type": "number"}},
                "scale": {"description": "Number or [x,y,z]."},
                "shading": {"type": "string", "enum": ["lit", "cel", "unlit"]},
                "outline": {"description": "Width or true/false."},
                "outlineColor": {"type": "string"},
                "animator": {"type": "object", "description": "{clip: auto|idle|walk|run|jump, fade, speed, walkSpeed, runSpeed, intensity, moveSpeed}"},
                "controller": {"type": "boolean"},
            },
            "required": ["entity"],
        },
        "route": ("POST", "/rig/create"),
    },
    {
        "name": "onescript_rig_play",
        "description": "Crossfade an 18-bone character to a clip (POST /rig/play). attack plays once over the current movement and emits the 'hit' event; auto returns to speed-based selection. Also accepts a saved clip name or an inline {tracks|steps, events} object using any of the 18 bones.",
        "inputSchema": {
            "type": "object",
            "properties": {
                "entity": {"type": "string"},
                "clip": {"description": "auto, idle, walk, run, jump, attack, a clip from Anims/ or an inline clip object."},
                "fade": {"type": "number", "minimum": 0, "maximum": 5},
                "loop": {"type": "boolean"},
                "speed": {"type": "number", "minimum": 0.01, "maximum": 20},
            },
            "required": ["entity", "clip"],
        },
        "route": ("POST", "/rig/play"),
    },
    {
        "name": "onescript_rig_attach",
        "description": "Attach a weapon or accessory to any bone of an 18-bone character (POST /rig/attach). Pass item (existing entity) or model (.glb, primitive or 'forma:...'). Hands default to the palm. In C#: GetComponent<AnimatorRig18>().AttachToBone(\"Hand_R\", entity).",
        "inputSchema": {
            "type": "object",
            "properties": {
                "entity": {"type": "string"},
                "bone": {"type": "string", "description": "e.g. Hand_R, Head, Chest, Foot_R, Cabeza_Top (top of the head) or Espalda (back)."},
                "item": {"type": "string"},
                "model": {"type": "string"},
                "name": {"type": "string"},
                "position": VEC3,
                "rotation": {"type": "array", "items": {"type": "number"}},
                "scale": {"description": "Number or [x,y,z]."},
                "color": {"type": "string"},
                "shading": {"type": "string", "enum": ["lit", "cel", "unlit", "water"]},
                "outline": {"description": "Width or true/false."},
            },
            "required": ["entity", "bone"],
        },
        "route": ("POST", "/rig/attach"),
    },
    {
        "name": "onescript_rig_export",
        "description": "Export an 18-bone character to Models/<name>.glb with skeleton, valid skin weights and the Idle, Walk, Run, Jump and Attack animations (POST /rig/export). Pass entity, or preset/height/colors to export without a scene character.",
        "inputSchema": {
            "type": "object",
            "properties": {
                "entity": {"type": "string"},
                "name": {"type": "string"},
                "preset": {"type": "string", "enum": ["anime", "chibi", "heroic"]},
                "height": {"type": "number", "minimum": 0.2, "maximum": 20},
                "colors": {"type": "object"},
                "preview": {"type": "boolean"},
                "wireframe": {"type": "boolean"},
                "outline": {"description": "Width or true/false."},
                "includeBase64": {"type": "boolean"},
            },
        },
        "route": ("POST", "/rig/export"),
    },
    {
        "name": "onescript_anim",
        "description": "OneScript Engine animation (POST /anim). For new characters prefer onescript_rig_create; save, play, stop, attach and get work with both rigs. action: rig {entity, colors{bone:hex}, skin, legs, shading, outline, position} creates a simple 6-bone UniversalRig (Torso, Cabeza, Brazo_Izq, Brazo_Der, Pierna_Izq, Pierna_Der) + Animator; save {name, clip:{tracks:{bone:[{t, rot:[x,y,z], pos, ease: linear|easeIn|easeOut|cubic}]} or steps:[{pose, duration, hold, ease}], events:[{t, type: hitStop|cameraShake|particles|sound|event, duration, intensity, name}], loop}} -> Anims/<name>.anim.json; play {entity, clip: name|inline object, loop, speed, fade}; stop {entity}; attach {entity, socket: Mano_Izq|Mano_Der|Cabeza_Top|Espalda|Pie_Izq|Pie_Der, item or model}; list; get {entity}. Clips run in Edit mode too; hitStop/cameraShake only take effect while playing.",
        "inputSchema": OPEN_OBJECT,
        "route": ("POST", "/anim"),
    },
    {
        "name": "onescript_script",
        "description": "OneScript Engine C# scripting with hot reload (POST /script). action: write {name, code} (no code = template) | create | compile | list | get {name} | delete {name} | attach {entity, script, fields:{PublicField: value}} | detach {entity, script}. Scripts are classes deriving from ScriptBehaviour (overrides: Start, Update(dt), FixedUpdate(dt), OnDestroy, OnCollisionEnter(other, normal), OnTriggerEnter(other), OnTriggerExit(other)); helpers: Entity, Scene, Input, Physics, Audio, Particles, Ui, Nav, Events, Scheduler, Cameras, Saves, Time, Find, Spawn, Destroy, Print, On, Emit, After. Public float/int/bool/string/Vector2/Vector3/Color/enum fields are saved with the scene and kept across reloads. Compile errors return ROSLYN_COMPILE_ERROR with file, line and column; the previous version keeps running.",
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
                "level": {"type": "string", "enum": ["info", "warn", "error", "mcp"]},
                "limit": {"type": "integer", "description": "Max entries (default 50)."},
            },
        },
        "route": ("GET", "/logs"),
    },
    {
        "name": "onescript_project",
        "description": "Scan Project/ assets (Models, Scripts, Anims, Scenes, Prefabs, Audio, Textures, Previews, Captures) or read a specific file inside Project/.",
        "inputSchema": {
            "type": "object",
            "properties": {
                "action": {"type": "string", "enum": ["scan", "read"], "description": "Default 'scan'."},
                "folder": {"type": "string", "description": "Optional subfolder filter (e.g. 'Models', 'Scripts')."},
                "path": {"type": "string", "description": "Relative path inside Project/ when action='read'."},
            },
        },
        "local": "project",
    },
    {
        "name": "onescript_memory",
        "description": "Read or update the 3 segmented AI memory files: IA-MEM-ENGINE.md, IA-MEM-MESH.md, IA-MEM-GAME.md.",
        "inputSchema": {
            "type": "object",
            "properties": {
                "action": {"type": "string", "enum": ["read", "write", "append", "read_all"]},
                "target": {"type": "string", "enum": ["engine", "mesh", "game"]},
                "content": {"type": "string", "description": "Markdown content for write or append."},
            },
            "required": ["action"],
        },
        "local": "memory",
    },
    {
        "name": "onescript_inspect",
        "description": "Deep X-ray inspection of an entity: transforms, colliders, attached scripts, animation state, and 5-way physics proximity raycasts (ground clearance, walls).",
        "inputSchema": {
            "type": "object",
            "properties": {
                "name": {"type": "string", "description": "Entity name to inspect."},
                "rayDistance": {"type": "number", "description": "Raycast probe length in meters (default 3.0)."},
            },
            "required": ["name"],
        },
        "local": "inspect",
    },
    {
        "name": "onescript_profiler",
        "description": "Payback-3 style performance & mobile budget audit: FPS, frametime, RAM, draw calls, active entities, and vertex/part estimates for every .mesh.json in Project/Models.",
        "inputSchema": {
            "type": "object",
            "properties": {
                "maxPartsPerModel": {"type": "integer", "description": "Warning threshold per procedural model (default 45)."},
            },
        },
        "local": "profiler",
    },
    {
        "name": "onescript_vision_check",
        "description": "Look at the engine: returns the PNG as an image. target 'viewport' captures what the camera sees right now; 'preview' reads Previews/<name>.png of a generated model with its bounding box; 'capture' reads Captures/<name>.png.",
        "inputSchema": {
            "type": "object",
            "properties": {
                "target": {"type": "string", "enum": ["viewport", "preview", "capture"], "description": "Default 'preview' when name is given, otherwise 'viewport'."},
                "name": {"type": "string", "description": "Model or capture name without extension. Required for 'preview'."},
                "takeFreshCapture": {"type": "boolean", "description": "If target='capture', capture the viewport first (default true)."},
                "includeBase64": {"type": "boolean", "description": "Return the image itself (default true). false returns only its path."},
                "width": {"type": "integer", "minimum": 64, "maximum": 4096, "description": "Fresh captures only (default 960)."},
                "height": {"type": "integer", "minimum": 64, "maximum": 4096, "description": "Fresh captures only; cropped to the requested aspect."},
                "showGizmos": {"type": "boolean", "description": "Fresh captures only (default false)."},
            },
        },
        "local": "vision_check",
    },
    {
        "name": "onescript_audit_controls",
        "description": "Audit hybrid PC + Android mobile UI & touch controls: checks for virtual joystick, combat action buttons (Z, X, C, V, M1, jump), screen bounds, and overlapping touch zones.",
        "inputSchema": {
            "type": "object",
            "properties": {
                "requiredActions": {
                    "type": "array",
                    "items": {"type": "string"},
                    "description": "Actions to verify (default ['jump','m1','z','x','c','v']).",
                },
            },
        },
        "local": "audit_controls",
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
        if path in SLOW_ROUTES and "timeoutMs" not in (args or {}):
            url += f"?timeoutMs={int(min(max(TIMEOUT - 2, 1), 120) * 1000)}"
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


def data_of(res):
    data = res.get("data") if isinstance(res, dict) else None
    return data if isinstance(data, dict) else {}


def handle_compat_studios(_args):
    st = call_engine("GET", "/status", {"entities": False})
    if not st.get("ok"):
        return {"ok": True, "studios": []}
    return {
        "ok": True,
        "studios": [{"id": "onescript-local", "name": "OneScript Engine (localhost:5050)", "active": True}],
    }


def handle_compat_state(_args):
    st = call_engine("GET", "/status", {"entities": False})
    if not st.get("ok"):
        return {"ok": False, "error": "Unable to find an active Studio instance (Open OneScript.exe first)."}
    mode = data_of(st).get("mode", "Edit")
    return {
        "ok": True,
        "text": f"Available DataModels: OneScriptEngine | Current Studio Mode: {mode}",
    }


def resolve_memory_path(target):
    filename = MEMORY_FILES[target]
    core_candidate = CORE_DIR / filename
    base_candidate = BASE_DIR / filename
    if core_candidate.exists():
        return core_candidate
    if base_candidate.exists():
        return base_candidate
    target_path = core_candidate if CORE_DIR.exists() else base_candidate
    target_path.write_text(DEFAULT_MEMORIES[target], encoding="utf-8")
    return target_path


def handle_project(args):
    action = args.get("action", "scan")
    if action == "read":
        rel = args.get("path", "").lstrip("/\\")
        if not rel:
            return {"ok": False, "error": "Provide 'path' relative to Project/"}
        full = (PROJECT_DIR / rel).resolve()
        if not str(full).startswith(str(PROJECT_DIR)) or not full.is_file():
            return {"ok": False, "error": f"File not found inside Project/: {rel}"}
        if full.suffix.lower() in {".png", ".glb", ".wav", ".ogg", ".mp3", ".exe", ".dll"}:
            return {
                "ok": True,
                "path": rel,
                "binary": True,
                "sizeBytes": full.stat().st_size,
            }
        text = full.read_text(encoding="utf-8", errors="replace")
        return {"ok": True, "path": rel, "sizeBytes": len(text), "content": text[:20000]}

    folder_filter = args.get("folder")
    folders = [folder_filter] if folder_filter else PROJECT_FOLDERS
    inventory = {}
    total_files = 0
    for folder in folders:
        fpath = PROJECT_DIR / folder
        if not fpath.exists():
            inventory[folder] = []
            continue
        items = []
        for item in sorted(fpath.rglob("*")):
            if item.is_file():
                rel = str(item.relative_to(PROJECT_DIR)).replace("\\", "/")
                items.append({"path": rel, "sizeBytes": item.stat().st_size})
                total_files += 1
        inventory[folder] = items
    return {
        "ok": True,
        "projectDir": str(PROJECT_DIR),
        "totalFiles": total_files,
        "inventory": inventory,
    }


def handle_memory(args):
    action = args.get("action")
    if action == "read_all":
        data = {}
        for key in MEMORY_FILES:
            p = resolve_memory_path(key)
            data[key] = {"file": str(p), "content": p.read_text(encoding="utf-8")}
        return {"ok": True, "memories": data}

    target = args.get("target")
    if target not in MEMORY_FILES:
        return {"ok": False, "error": "Specify target: 'engine', 'mesh', or 'game'."}
    p = resolve_memory_path(target)

    if action == "read":
        return {"ok": True, "target": target, "file": str(p), "content": p.read_text(encoding="utf-8")}
    content = args.get("content", "")
    if action == "write":
        p.write_text(content, encoding="utf-8")
        return {"ok": True, "target": target, "file": str(p), "updated": True}
    if action == "append":
        current = p.read_text(encoding="utf-8")
        sep = "" if current.endswith("\n") else "\n"
        p.write_text(current + sep + content + "\n", encoding="utf-8")
        return {"ok": True, "target": target, "file": str(p), "appended": True}
    return {"ok": False, "error": f"Unknown memory action: {action}"}


def handle_inspect(args):
    name = args.get("name")
    if not name:
        return {"ok": False, "error": "Provide entity 'name'."}
    ray_dist = float(args.get("rayDistance", 3.0))

    ent_res = call_engine("POST", "/scene", {"action": "get", "name": name})
    if not ent_res.get("ok"):
        return ent_res

    ent_data = data_of(ent_res)
    entity = ent_data.get("entity") or {}
    pos = ent_data.get("world") or entity.get("position") or [0, 0, 0]
    anim_res = call_engine("POST", "/anim", {"action": "get", "entity": name})
    scripts_res = call_engine("POST", "/script", {"action": "list"})

    directions = {
        "down": [0, -1, 0],
        "up": [0, 1, 0],
        "forward": [0, 0, 1],
        "back": [0, 0, -1],
        "right": [1, 0, 0],
        "left": [-1, 0, 0],
    }
    probes = {}
    origin = [pos[0], pos[1] + 0.5, pos[2]] if len(pos) >= 3 else [0, 0.5, 0]
    for label, vec in directions.items():
        probes[label] = call_engine(
            "POST",
            "/scene",
            {"action": "raycast", "origin": origin, "direction": vec, "maxDistance": ray_dist, "ignore": name},
        )

    return {
        "ok": True,
        "entity": entity,
        "animation": anim_res if anim_res.get("ok") else None,
        "loadedScripts": data_of(scripts_res).get("types") if scripts_res.get("ok") else None,
        "proximityRaycasts": probes,
    }


def estimate_mesh_stats(mesh_json):
    parts = mesh_json.get("parts") or []
    approx_tris = 0
    for p in parts:
        ptype = p.get("type", "box")
        sides = int(p.get("sides", 16))
        if ptype in {"box", "prism"}:
            approx_tris += 12
        elif ptype in {"cylinder", "cone"}:
            approx_tris += sides * 4
        elif ptype in {"sphere", "capsule"}:
            approx_tris += sides * sides * 2
        elif ptype == "torus":
            approx_tris += sides * 16
        else:
            approx_tris += 64
        if p.get("bevel"):
            approx_tris = int(approx_tris * 1.8)
    return len(parts), approx_tris


def handle_profiler(args):
    max_parts = int(args.get("maxPartsPerModel", 45))
    status = call_engine("GET", "/status", {"entities": True})
    models_dir = PROJECT_DIR / "Models"
    model_reports = []
    warnings = []

    if models_dir.exists():
        for mf in sorted(models_dir.glob("*.mesh.json")):
            try:
                data = json.loads(mf.read_text(encoding="utf-8"))
                part_count, est_tris = estimate_mesh_stats(data)
                glb_file = mf.with_name(mf.name.replace(".mesh.json", ".glb"))
                glb_kb = round(glb_file.stat().st_size / 1024, 2) if glb_file.exists() else 0
                report = {
                    "model": mf.name.replace(".mesh.json", ""),
                    "parts": part_count,
                    "estimatedTriangles": est_tris,
                    "glbSizeKB": glb_kb,
                    "shading": data.get("shading", "lit"),
                }
                model_reports.append(report)
                if part_count > max_parts:
                    warnings.append(
                        f"Model '{report['model']}' has {part_count} parts (exceeds mobile budget of {max_parts})."
                    )
            except Exception as e:
                warnings.append(f"Could not parse {mf.name}: {e}")

    fps = data_of(status).get("fps")
    if isinstance(fps, (int, float)) and fps < 55:
        warnings.append(f"Engine FPS dropped to {fps} (below 60 FPS Payback-3 target).")

    return {
        "ok": True,
        "engineStatus": status,
        "proceduralModels": model_reports,
        "mobileBudgetWarnings": warnings,
    }


def compute_mesh_bounds(mesh_json):
    min_v = [math.inf, math.inf, math.inf]
    max_v = [-math.inf, -math.inf, -math.inf]
    parts = mesh_json.get("parts") or []
    if not parts:
        return None
    for p in parts:
        pos = p.get("position") or [0, 0, 0]
        scale = p.get("scale") or [1, 1, 1]
        if isinstance(scale, (int, float)):
            scale = [scale, scale, scale]
        size = p.get("size") or [1, 1, 1]
        if isinstance(size, (int, float)):
            size = [size, size, size]
        r = p.get("radius")
        h = p.get("height")
        half = [
            abs((r if r is not None else size[0] * 0.5) * scale[0]),
            abs(((h * 0.5) if h is not None else (r if r is not None else size[1] * 0.5)) * scale[1]),
            abs((r if r is not None else size[2] * 0.5) * scale[2]),
        ]
        for i in range(3):
            min_v[i] = min(min_v[i], pos[i] - half[i])
            max_v[i] = max(max_v[i], pos[i] + half[i])
    dims = [round(max_v[i] - min_v[i], 3) for i in range(3)]
    return {"min": [round(v, 3) for v in min_v], "max": [round(v, 3) for v in max_v], "dimensionsXYZ": dims}


def handle_vision_check(args):
    name = args.get("name")
    target = args.get("target") or ("preview" if name else "viewport")
    include_image = bool(args.get("includeBase64", True))

    if target == "viewport" or (target == "capture" and args.get("takeFreshCapture", True)):
        request = {"name": name or "viewport", "includeBase64": include_image}
        for key in ("width", "height", "showGizmos"):
            if args.get(key) is not None:
                request[key] = args[key]
        if "width" not in request and "height" not in request:
            request["width"] = 960
        shot = call_engine("POST", "/viewport/capture", request)
        if not shot.get("ok"):
            return shot
        info = dict(data_of(shot))
        image = info.pop("imageBase64", None)
        res = {"ok": True, "target": target, **info}
        if image:
            res["_image"] = image
        return res

    if not name:
        return {"ok": False, "error": f"Provide 'name' for target '{target}'."}
    if target == "capture":
        img_path = PROJECT_DIR / "Captures" / f"{name}.png"
        mesh_path = None
    else:
        img_path = PROJECT_DIR / "Previews" / f"{name}.png"
        mesh_path = PROJECT_DIR / "Models" / f"{name}.mesh.json"

    bounds = None
    part_count = None
    if mesh_path and mesh_path.exists():
        try:
            mesh_data = json.loads(mesh_path.read_text(encoding="utf-8"))
            bounds = compute_mesh_bounds(mesh_data)
            part_count, _ = estimate_mesh_stats(mesh_data)
        except Exception:
            pass

    if not img_path.exists():
        return {"ok": False, "error": f"Image not found at {img_path}"}

    res = {
        "ok": True,
        "target": target,
        "name": name,
        "imagePath": str(img_path),
        "imageSizeKB": round(img_path.stat().st_size / 1024, 2),
        "boundingBox": bounds,
        "partCount": part_count,
        "auditChecklist": [
            "Check silhouette readability across all 4 angles (front, side, top, 45deg).",
            "Verify anime cel-shading contrast, bevel smoothness, and clean proportions.",
            "Confirm boundingBox dimensions match game scale before spawning.",
        ],
    }
    if include_image:
        res["_image"] = base64.b64encode(img_path.read_bytes()).decode("ascii")
    return res


def handle_audit_controls(args):
    required = [a.lower() for a in (args.get("requiredActions") or ["jump", "m1", "z", "x", "c", "v"])]
    ui_res = call_engine("POST", "/ui", {"action": "list"})
    if not ui_res.get("ok"):
        return ui_res

    elements = data_of(ui_res).get("touch") or []
    joysticks = [e for e in elements if e.get("type") == "joystick"]
    touch_buttons = [e for e in elements if e.get("type") == "button" and e.get("input")]
    bound_inputs = {str(b.get("input", "")).lower() for b in touch_buttons}
    missing = [act for act in required if act not in bound_inputs]

    overlaps = []
    for i in range(len(touch_buttons)):
        for j in range(i + 1, len(touch_buttons)):
            a1 = touch_buttons[i].get("anchor")
            a2 = touch_buttons[j].get("anchor")
            if isinstance(a1, list) and isinstance(a2, list) and len(a1) >= 2 and len(a2) >= 2:
                dist = math.hypot(a1[0] - a2[0], a1[1] - a2[1])
                r_sum = float(touch_buttons[i].get("radius", 0.06)) + float(touch_buttons[j].get("radius", 0.06))
                if dist < r_sum * 0.85:
                    overlaps.append(
                        f"Touch buttons '{touch_buttons[i].get('id')}' and '{touch_buttons[j].get('id')}' overlap on mobile."
                    )

    return {
        "ok": True,
        "hasVirtualJoystick": len(joysticks) > 0,
        "touchButtonsCount": len(touch_buttons),
        "boundMobileActions": sorted(bound_inputs),
        "missingRequiredActions": missing,
        "layoutOverlapWarnings": overlaps,
        "mobileReady": len(joysticks) > 0 and len(missing) == 0 and len(overlaps) == 0,
    }


LOCAL_HANDLERS = {
    "compat_studios": handle_compat_studios,
    "compat_state": handle_compat_state,
    "project": handle_project,
    "memory": handle_memory,
    "inspect": handle_inspect,
    "profiler": handle_profiler,
    "vision_check": handle_vision_check,
    "audit_controls": handle_audit_controls,
}


def format_error(payload):
    code = payload.get("errorCode")
    if not code:
        return json.dumps(payload, ensure_ascii=False, indent=1)
    lines = [f"ERROR {code} (HTTP {payload.get('status')}) {payload.get('command') or ''}".rstrip(), str(payload.get("message", ""))]
    if payload.get("doNotRetrySamePayload"):
        lines += ["", "DO NOT RETRY THE SAME PAYLOAD (doNotRetrySamePayload: true)"]
    if payload.get("hint"):
        lines.append(payload["hint"])
    diagnostics = payload.get("diagnostics") or []
    if diagnostics:
        lines += ["", "diagnostics:"]
        for d in diagnostics:
            where = f"{d['file']}({d.get('line')},{d.get('column')}) " if d.get("file") else ""
            lines.append(f"- {where}{d.get('diagnosticId')}: {d.get('message')}")
    for key in ("examplePayload", "expectedSchema", "batch", "details"):
        if payload.get(key) is not None:
            lines += ["", f"{key}:", json.dumps(payload[key], ensure_ascii=False)]
    return "\n".join(lines)


def tool_result(payload):
    ok = bool(payload.get("ok")) if isinstance(payload, dict) else False
    image = payload.pop("_image", None) if isinstance(payload, dict) else None
    text = json.dumps(payload, ensure_ascii=False, indent=1) if ok or not isinstance(payload, dict) else format_error(payload)
    content = [{"type": "text", "text": text}]
    if image:
        content.append({"type": "image", "data": image, "mimeType": "image/png"})
    return {"content": content, "isError": not ok}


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
        return {"tools": [{k: v for k, v in t.items() if k not in {"route", "local"}} for t in TOOLS]}
    if method == "tools/call":
        name = params.get("name")
        tool = TOOL_INDEX.get(name)
        if tool is None:
            return tool_result({"ok": False, "error": f"Unknown tool: {name}"})
        args = params.get("arguments") or {}
        if not isinstance(args, dict):
            return tool_result({"ok": False, "error": "arguments must be an object"})
        if "local" in tool:
            return tool_result(LOCAL_HANDLERS[tool["local"]](args))
        verb, path = tool["route"]
        result = call_engine(verb, path, args)
        if data_of(result).get("imageBase64"):
            result["_image"] = result["data"].pop("imageBase64")
        return tool_result(result)
    if msg_id is None:
        return None
    raise LookupError(f"Method not found: {method}")


def main():
    log(f"ready v{SERVER_INFO['version']}, engine at {ENGINE_URL}, project at {PROJECT_DIR}")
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
