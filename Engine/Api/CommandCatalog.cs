using System.Collections.Specialized;
using System.Globalization;
using System.Text.Json;
using OneScript.Core;

namespace OneScript.Api;

public sealed record ParamSpec(string Name, string Type, string Description)
{
    public bool Required { get; init; }
    public object? Default { get; init; }
    public double? Min { get; init; }
    public double? Max { get; init; }
    public string[]? Options { get; init; }

    public ParamSpec Req() => this with { Required = true };
    public ParamSpec Def(object value) => this with { Default = value };
    public ParamSpec Range(double min, double max) => this with { Min = min, Max = max };
    public ParamSpec OneOf(params string[] options) => this with { Options = options };

    public Dictionary<string, object?> Describe(bool withName)
    {
        var d = new Dictionary<string, object?>();
        if (withName) d["name"] = Name;
        d["type"] = Type;
        d["description"] = Description;
        if (Default != null) d["default"] = Default;
        if (Min != null) d["min"] = Min;
        if (Max != null) d["max"] = Max;
        if (Options != null) d["enum"] = Options;
        return d;
    }
}

public sealed record CommandSpec(string Name, string Method, string Endpoint, string? Action, string Description, object Example, params ParamSpec[] Params)
{
    public bool Strict { get; init; }
    public string[]? AnyOf { get; init; }

    public Dictionary<string, object?> Schema()
    {
        var props = new Dictionary<string, object?>();
        if (Action != null) props["action"] = new Dictionary<string, object?> { ["type"] = "string", ["const"] = Action };
        foreach (var p in Params) props[p.Name] = p.Describe(false);
        var required = Params.Where(p => p.Required).Select(p => p.Name);
        if (Action != null) required = required.Prepend("action");
        var d = new Dictionary<string, object?>
        {
            ["type"] = "object",
            ["required"] = required.ToArray(),
            ["properties"] = props,
            ["additionalProperties"] = !Strict
        };
        if (AnyOf != null) d["requiresOneOf"] = AnyOf;
        return d;
    }

    public Dictionary<string, object?> Describe()
    {
        var d = new Dictionary<string, object?>
        {
            ["commandName"] = Name,
            ["httpMethod"] = Method,
            ["endpoint"] = Endpoint,
            ["description"] = Description,
            ["requiredParams"] = Params.Where(p => p.Required).Select(p => p.Describe(true)).ToArray(),
            ["optionalParams"] = Params.Where(p => !p.Required).Select(p => p.Describe(true)).ToArray(),
            ["examplePayload"] = Example,
            ["strict"] = Strict
        };
        if (Action != null) d["action"] = Action;
        if (AnyOf != null) d["requiresOneOf"] = AnyOf;
        return d;
    }
}

public static class CommandCatalog
{
    static ParamSpec P(string name, string type, string description) => new(name, type, description);

    static readonly string[] ShadingNames = { "lit", "cel", "unlit", "water" };
    static readonly string[] Primitives = { "cube", "sphere", "cylinder", "cone", "plane", "torus", "grid" };
    static readonly string[] NameOrId = { "name", "id" };

    static readonly ParamSpec EntityName = P("name", "string", "Nombre de la entidad");
    static readonly ParamSpec EntityId = P("id", "integer", "Id de la entidad (alternativa a name)");
    static readonly ParamSpec EntityRef = P("entity", "string", "Nombre de la entidad").Req();

    static readonly ParamSpec[] EntityFields =
    {
        P("primitive", "string", "Primitiva a dibujar").OneOf(Primitives),
        P("model", "string", "Modelo de Project/, p. ej. Models/arbol.glb, o una pieza en vivo: forma:box(1) | bevel(0.05)"),
        P("position", "vec3", "Posicion local [x,y,z]").Def(new[] { 0, 0, 0 }),
        P("rotation", "rotation", "Euler en grados [pitch,yaw,roll] o cuaternion [x,y,z,w]"),
        P("scale", "scale", "Escala uniforme o [x,y,z]").Def(1),
        P("color", "color", "#RRGGBB, #RRGGBBAA o [r,g,b,a]"),
        P("parent", "string|integer", "Entidad padre (nombre o id); null la suelta"),
        P("keepWorld", "boolean", "Conservar transform mundial al cambiar de padre").Def(false),
        P("tag", "string", "Etiqueta libre"),
        P("layer", "integer", "Capa"),
        P("active", "boolean", "Entidad activa").Def(true),
        P("shading", "string", "Modelo de sombreado").OneOf(ShadingNames),
        P("outline", "number|boolean", "Grosor del contorno"),
        P("outlineColor", "color", "Color del contorno"),
        P("rimColor", "color", "Color de la luz de borde (cel)"),
        P("rimIntensity", "number", "Intensidad de la luz de borde").Def(0.25).Range(0, 5),
        P("rimPower", "number", "Exponente Fresnel; mayor = borde mas fino").Def(3.5).Range(0.1, 32),
        P("shadowTint", "string", "Color de sombra propio #RRGGBB; vacio usa el de la escena"),
        P("castShadows", "boolean", "Proyecta sombra").Def(true),
        P("receiveShadows", "boolean", "Recibe sombra").Def(true),
        P("texture", "string", "Textures/x.png o gen:preset;size=256;seed=1"),
        P("normalMap", "string", "Mapa de normales: Textures/x_n.png o gen:preset;normal=2"),
        P("normalStrength", "number", "Relieve del mapa de normales").Def(1).Range(0, 10),
        P("tiling", "number|vec2", "Repeticion de la textura").Def(1),
        P("water", "object", "{amplitude, frequency, speed, scroll, deepColor, foamColor, foam, foamWidth, depthFade}"),
        P("collider", "object|boolean", "{shape:box|sphere|capsule, size, radius, height, trigger} o true"),
        P("camera", "object", "{mode:fixed|follow|orbit, target, offset, distance, yaw, pitch, fov, priority, followRotation, userOrbit, lookSpeed}"),
        P("rigidbody", "object|boolean", "{mass, velocity, gravity, kinematic, drag, friction, bounciness}"),
        P("motor", "object|boolean", "CharacterMotor {moveSpeed, rotationSpeed, jumpForce, gravity, acceleration, airControl, coyoteTime, jumpBuffer, slopeLimit, snapDistance, useInput, cameraRelative, axisX, axisY, jumpAction}"),
        P("navAgent", "object|boolean", "{speed, target}"),
        P("emitter", "object|boolean", "{preset, rate}"),
        P("light", "object|boolean", "Luz local {kind:point|spot|directional, color, intensity, range, spotAngle}; alumbra hacia +Z"),
        P("audio", "object|boolean", "{clip, loop, playOnStart, spatial}"),
        P("terrain", "object|boolean", "Ajustes de terreno"),
        P("scatter", "object|boolean", "Vegetacion instanciada"),
        P("rig", "object|boolean", "Rig universal"),
        P("animator", "object|boolean", "Animador"),
        P("rig18", "object|boolean", "Personaje de 18 huesos {preset, height, colors, shading, outline}"),
        P("animator18", "object|boolean", "AnimatorRig18 {clip, fade, speed, walkSpeed, runSpeed, intensity}"),
        P("components", "array", "[{type, ...}] componentes o scripts")
    };

    public static readonly CommandSpec[] All = Build();

    static readonly Dictionary<string, CommandSpec> ByKey = All.ToDictionary(c => Key(c.Method, c.Endpoint, c.Action), StringComparer.Ordinal);

    static string Key(string method, string endpoint, string? action) => $"{method} {endpoint} {action?.ToLowerInvariant()}";

    static CommandSpec[] Build()
    {
        var list = new List<CommandSpec>();

        void Get(string name, string endpoint, string desc, object example, params ParamSpec[] ps) =>
            list.Add(new CommandSpec(name, "GET", endpoint, null, desc, example, ps) { Strict = true });

        void Post(string name, string endpoint, string desc, bool strict, object example, string[]? anyOf, params ParamSpec[] ps) =>
            list.Add(new CommandSpec(name, "POST", endpoint, null, desc, example, ps) { Strict = strict, AnyOf = anyOf });

        void Act(string endpoint, string action, string desc, bool strict, object example, string[]? anyOf, params ParamSpec[] ps) =>
            list.Add(new CommandSpec(endpoint[1..].Replace('/', '_') + "." + action, "POST", endpoint, action, desc, example, ps) { Strict = strict, AnyOf = anyOf });

        Get("help", "/help", "Resumen rapido de rutas, primitivas, componentes y presets", new { });
        Get("commands", "/commands", "Catalogo completo autodocumentado de comandos", new { name = "camera_set" },
            P("name", "string", "Filtra por commandName (contiene)"),
            P("endpoint", "string", "Filtra por ruta exacta, p. ej. /scene"));
        Get("status", "/status", "FPS, frametime, memoria, sistemas, camara y entidades", new { entities = false },
            P("entities", "boolean", "Incluir la lista de entidades").Def(true));
        Get("scene_state", "/scene/state", "Estado estructurado: entidades, camara activa, playState (Edit|Play|Pause), FPS y ultimos errores", new { details = true },
            P("details", "boolean", "Incluir los datos completos de cada componente").Def(false),
            P("entity", "string", "Devolver solo esta entidad y sus hijos"),
            P("errors", "integer", "Cuantos errores recientes de consola incluir").Def(10).Range(0, 100));
        Get("logs", "/logs", "Ultimos logs del motor", new { level = "error", limit = 20 },
            P("since", "integer", "Solo entradas con id mayor"),
            P("level", "string", "Nivel; mcp son los comandos recibidos, que solo salen si se piden").OneOf("info", "warn", "error", "mcp"),
            P("limit", "integer", "Maximo de entradas").Def(50).Range(1, 500));
        Get("screenshot", "/screenshot", "Captura a Project/Captures/<name>.png (usa viewport_capture para base64)", new { name = "shot", clean = true },
            P("name", "string", "Nombre del archivo sin extension").Def("shot"),
            P("clean", "boolean", "Solo el viewport, sin paneles ni gizmos").Def(false));

        Post("viewport_capture", "/viewport/capture", "Captura el viewport tras el render y devuelve filePath e imageBase64 (PNG)", true,
            new { name = "check", includeBase64 = true, width = 960, height = 540 }, null,
            P("name", "string", "Nombre del archivo en Project/Captures").Def("viewport"),
            P("includeBase64", "boolean", "Devolver el PNG en base64").Def(true),
            P("width", "integer", "Ancho de salida; sin height se calcula por proporcion").Range(64, 4096),
            P("height", "integer", "Alto de salida; sin width se calcula por proporcion").Range(64, 4096),
            P("showGizmos", "boolean", "Dibujar gizmos y seleccion del editor").Def(false));

        Post("camera_set", "/camera/set", "Coloca y configura la camara. En Edit mueve la del editor; en Play usa la entidad ApiCamera con prioridad alta", true,
            new { position = new[] { 6.0, 4.0, 8.0 }, lookAt = new[] { 0.0, 1.0, 0.0 }, fov = 60, mode = "free" }, null,
            P("position", "vec3", "Posicion mundial de la camara"),
            P("lookAt", "vec3|string", "Punto [x,y,z] o nombre de entidad a mirar"),
            P("fov", "number", "Campo de vision vertical en grados").Def(60).Range(15, 120),
            P("mode", "string", "Comportamiento de la camara").Def("free").OneOf("orbital", "free", "follow", "cutscene"),
            P("targetEntity", "string", "Entidad a seguir u orbitar (obligatoria en follow y orbital)"),
            P("distance", "number", "Distancia en modo orbital").Def(6).Range(0.5, 1000),
            P("offset", "vec3", "Desplazamiento respecto al objetivo en modo follow").Def(new[] { 0, 3, -6 }),
            P("smoothSpeed", "number", "Suavizado en Play; 0 es instantaneo").Def(8).Range(0, 60),
            P("scope", "string", "auto usa editor en Edit y game en Play").Def("auto").OneOf("auto", "editor", "game"),
            P("release", "boolean", "Elimina ApiCamera y devuelve el control a la camara del juego").Def(false));

        Post("camera_orbit", "/camera/orbit", "Situa la camara en orbita alrededor de un punto o entidad", true,
            new { target = new[] { 0.0, 1.0, 0.0 }, yaw = 45, pitch = 25, distance = 10 }, null,
            P("target", "vec3|string", "Punto [x,y,z] o nombre de entidad").Req(),
            P("yaw", "number", "Angulo horizontal en grados").Def(0),
            P("pitch", "number", "Angulo vertical en grados; se limita a -89..89").Def(20),
            P("distance", "number", "Distancia al objetivo").Def(8).Range(0.5, 1000),
            P("fov", "number", "Campo de vision vertical en grados").Range(15, 120),
            P("scope", "string", "auto usa editor en Edit y game en Play").Def("auto").OneOf("auto", "editor", "game"));

        var ray = new[]
        {
            P("origin", "vec3", "Origen").Req(),
            P("direction", "vec3", "Direccion; no hace falta normalizarla").Req(),
            P("maxDistance", "number", "Alcance").Def(1000).Range(0.001, 100000),
            P("ignore", "string", "Entidad a ignorar, con sus hijos"),
            P("triggers", "boolean", "Incluir triggers").Def(false)
        };
        var rayExample = new { origin = new[] { 0.0, 10.0, 0.0 }, direction = new[] { 0.0, -1.0, 0.0 }, maxDistance = 50 };
        Post("scene_raycast", "/scene/raycast", "Lanza un rayo contra colliders y terreno: {hit, entityName, point, normal, distance}", true, rayExample, null, ray);
        Post("scene_save", "/scene/save", "Guarda la escena completa en JSON", true, new { path = "Scenes/nivel1.scene.json" }, null,
            P("path", "string", "Destino .scene.json; por defecto la escena abierta"),
            P("name", "string", "Nombre de la escena"));
        Post("scene_load", "/scene/load", "Carga una escena .scene.json", true, new { path = "Scenes/demo.scene.json" }, null,
            P("path", "string", "Archivo .scene.json dentro de Project/").Req());
        Post("prefab_instantiate", "/prefab/instantiate", "Crea una copia de un prefab con toda su jerarquia", true,
            new { path = "Prefabs/Caja.prefab.json", name = "Caja2", position = new[] { 2.0, 0.0, 0.0 } }, null,
            P("path", "string", "Archivo .prefab.json dentro de Project/").Req(),
            P("name", "string", "Nombre de la copia"),
            P("position", "vec3", "Posicion"),
            P("rotation", "rotation", "Rotacion"),
            P("scale", "scale", "Escala"),
            P("parent", "string", "Entidad padre"));

        var shadows = P("shadows", "object|boolean", "{enabled, strength 0..1, distance 5..400, softness 0..6, resolution 256..4096}");
        var post = P("post", "object|boolean", "Postproceso {enabled, bloom, bloomThreshold, bloomIntensity, toneMapping, exposure, fxaa}");
        Post("sky_set", "/sky/set", "Cielo procedural, sol y luz de la escena; el preset se aplica primero y lo demas lo ajusta", true,
            new { preset = "sunset", stars = 0.2, post = new { enabled = true, bloomIntensity = 0.6 } }, null,
            P("preset", "string", "Ambiente listo").OneOf("day", "sunset", "night"),
            P("zenith", "color", "Color del cenit"),
            P("horizon", "color", "Color del horizonte"),
            P("ground", "color", "Color bajo el horizonte"),
            P("sunDirection", "vec3", "Direccion en la que viaja la luz"),
            P("sunColor", "color", "Color del sol"),
            P("sunIntensity", "number", "Intensidad del sol").Range(0, 20),
            P("sunSize", "number", "Radio del disco solar en grados; 0 lo oculta").Range(0, 45),
            P("glow", "number", "Halo del sol").Range(0, 5),
            P("stars", "number", "Brillo de estrellas").Range(0, 3),
            P("ambient", "color", "Luz ambiental"),
            P("shadowColor", "color", "Color de sombra cel"),
            P("celSoftness", "number", "Suavidad entre bandas cel").Range(0.001, 0.4),
            P("fog", "boolean", "Niebla activa"),
            P("fogColor", "color", "Color de niebla"),
            P("fogDensity", "number", "Densidad de niebla").Range(0, 1),
            shadows,
            post);
        Post("particle_spawn", "/particle/spawn", "Lanza particulas 3D: una rafaga o, con duration, una emision continua que puede seguir a una entidad", true,
            new { preset = "aura", entity = "Heroe", duration = 3 }, new[] { "position", "entity" },
            P("preset", "string", "spark, hit, dust, smoke, fire, explosion, magic, splash, aura, energy o uno definido").Def("spark"),
            P("position", "vec3", "Posicion mundial"),
            P("entity", "string", "Entidad de origen; con duration la sigue"),
            P("offset", "vec3", "Desplazamiento (local si hay entity)"),
            P("direction", "vec3", "Direccion de emision"),
            P("scale", "number", "Escala global").Def(1).Range(0, 100),
            P("count", "integer", "Particulas de la rafaga").Range(0, 2000),
            P("duration", "number", "Segundos de emision continua; 0 es rafaga").Def(0).Range(0, 600),
            P("rate", "number", "Particulas por segundo con duration").Range(0, 5000),
            P("lifetime", "number", "Vida en segundos").Range(0.02, 30),
            P("lifetimeJitter", "number", "Variacion de vida").Range(0, 1),
            P("speed", "number", "Velocidad inicial").Range(-200, 200),
            P("speedJitter", "number", "Variacion de velocidad").Range(0, 1),
            P("spread", "number", "Apertura del cono en grados").Range(0, 180),
            P("gravity", "number", "Aceleracion vertical").Range(-200, 200),
            P("drag", "number", "Frenado").Range(0, 100),
            P("radius", "number", "Radio de aparicion").Range(0, 100),
            P("size", "number", "Tamano inicial").Range(0, 100),
            P("endSize", "number", "Tamano final").Range(0, 100),
            P("sizes", "array", "Curva de tamano a lo largo de la vida, p. ej. [0.1, 0.5, 0]"),
            P("color", "color", "Color inicial"),
            P("endColor", "color", "Color final"),
            P("colors", "array", "Gradiente de color a lo largo de la vida, p. ej. [\"#FFFFFF\", \"#FF880080\", \"#FF000000\"]"),
            P("additive", "boolean", "Mezcla aditiva (brillo)"));
        Post("texture_generate", "/texture/generate", "Genera una textura procedural sin costuras, con mapa de normales opcional, y la guarda o la asigna", true,
            new { preset = "bricks", name = "muro", size = 512, seed = 3, normalMap = true }, null,
            P("preset", "string", "Tipo de textura").Req().OneOf(OneScript.Procedural.TextureGen.Presets),
            P("name", "string", "Nombre en Textures/ (por defecto preset_seed)"),
            P("size", "integer", "Lado en pixeles").Def(256).Range(16, 2048),
            P("seed", "integer", "Semilla; la misma da siempre el mismo resultado").Def(1),
            P("scale", "integer", "Multiplica el detalle").Def(1).Range(1, 16),
            P("colorA", "color", "Color oscuro o base"),
            P("colorB", "color", "Color claro o de junta"),
            P("normalMap", "boolean|number", "Genera tambien el mapa de normales; un numero fija la fuerza (true = 2)").Def(false).Range(0, 20),
            P("save", "boolean", "Guardar PNG; false devuelve una referencia gen: que se regenera sola").Def(true),
            P("entity", "string", "Entidad a la que asignarla"),
            P("tiling", "number|vec2", "Repeticion al asignarla"));
        var synth = new OneScript.Audio.SynthLayer(OneScript.Audio.Waveform.Sine);
        Post("audio_synth", "/audio/synth", "Sintetiza un sonido PCM 16-bit 44.1 kHz: un preset o una onda con ADSR. Devuelve clip, usable en audio y AudioSource", true,
            new { preset = "coin", seed = 2 }, new[] { "preset", "wave" },
            P("preset", "string", "Sonido listo").OneOf(OneScript.Audio.AudioSynth.Presets),
            P("wave", "string", "Oscilador").OneOf(Enum.GetNames<OneScript.Audio.Waveform>()),
            P("frequency", "number", "Frecuencia en Hz").Def(synth.Frequency).Range(20, 19000),
            P("frequencySlide", "number", "Barrido en Hz por segundo").Def(0).Range(-50000, 50000),
            P("attack", "number", "Ataque en segundos").Def(0.005).Range(0, 5),
            P("decay", "number", "Caida en segundos").Def(0.08).Range(0, 5),
            P("sustain", "number", "Nivel sostenido").Def(0.5).Range(0, 1),
            P("hold", "number", "Duracion del nivel sostenido").Def(0.05).Range(0, 5),
            P("release", "number", "Relajacion en segundos").Def(0.12).Range(0, 5),
            P("lowPass", "number", "Corte del filtro paso bajo en Hz; 0 lo desactiva").Def(0).Range(0, 20000),
            P("volume", "number", "Volumen").Def(1).Range(0, 1),
            P("seed", "integer", "Variacion de tono; 0 es el original").Def(0),
            P("name", "string", "Guarda Audio/<name>.wav"),
            P("save", "boolean", "Guardar en disco (por defecto solo si hay name)"),
            P("play", "boolean", "Reproducirlo").Def(true),
            P("position", "vec3", "Posicion 3D"));

        const string S = "/scene";
        Act(S, "spawn", "Crea una entidad con primitiva, modelo y componentes", false,
            new { action = "spawn", name = "Caja", primitive = "cube", position = new[] { 0.0, 0.5, 0.0 }, color = "#E07A3F", collider = true }, null,
            EntityFields.Prepend(EntityName with { Description = "Nombre unico; si falta se genera" }).ToArray());
        Act(S, "update", "Modifica una entidad existente", false,
            new { action = "update", name = "Caja", position = new[] { 2.0, 0.5, 0.0 }, scale = 1.5 }, NameOrId,
            EntityFields.Prepend(EntityId).Prepend(EntityName)
                .Append(P("rename", "string", "Nuevo nombre"))
                .Append(P("removeComponents", "array", "Tipos de componente a quitar")).ToArray());
        Act(S, "delete", "Elimina una entidad y sus hijos", true, new { action = "delete", name = "Caja" }, NameOrId, EntityName, EntityId);
        Act(S, "clear", "Vacia la escena", true, new { action = "clear", resetEnvironment = false }, null,
            P("resetEnvironment", "boolean", "Restaurar tambien el entorno").Def(false));
        Act(S, "get", "Devuelve la entidad serializada", true, new { action = "get", name = "Caja" }, NameOrId, EntityName, EntityId);
        Act(S, "list", "Lista todas las entidades", true, new { action = "list" }, null);
        Act(S, "load", "Carga una escena, prefab o modelo", false, new { action = "load", path = "Scenes/demo.scene.json" }, null,
            P("path", "string", ".scene.json, .prefab.json, .glb, .gltf u .obj dentro de Project/").Req(),
            P("name", "string", "Nombre para la instancia (prefab o modelo)"),
            P("parent", "string|integer", "Entidad padre (prefab o modelo)"),
            P("position", "vec3", "Posicion (prefab o modelo)"));
        Act(S, "save", "Guarda la escena", true, new { action = "save", path = "Scenes/nivel1.scene.json" }, null,
            P("path", "string", "Destino; por defecto la escena abierta"),
            P("name", "string", "Nombre de la escena"));
        Act(S, "save_prefab", "Guarda una entidad como prefab", true, new { action = "save_prefab", name = "Caja", path = "Prefabs/Caja.prefab.json" }, NameOrId,
            EntityName, EntityId, P("path", "string", "Destino .prefab.json"));
        Act(S, "environment", "Ajusta sol, ambiente, niebla y cielo", false, new { action = "environment", sunIntensity = 1.2, fogDensity = 0.01 }, null,
            P("sunDirection", "vec3", "Direccion del sol"),
            P("sunColor", "color", "Color del sol"),
            P("sunIntensity", "number", "Intensidad del sol").Range(0, 20),
            P("ambient", "color", "Luz ambiental"),
            P("shadowColor", "color", "Color de sombra"),
            P("fog", "boolean", "Niebla activa"),
            P("fogColor", "color", "Color de niebla"),
            P("fogDensity", "number", "Densidad de niebla").Range(0, 1),
            P("skyTop", "color", "Color del cenit"),
            P("skyHorizon", "color", "Color del horizonte"),
            P("skyGround", "color", "Color inferior"),
            P("sky", "array", "[cenit, horizonte, suelo]"),
            P("preset", "string", "Cielo y luz listos").OneOf("day", "sunset", "night"),
            P("celSoftness", "number", "Suavidad entre bandas cel").Def(0.03).Range(0.001, 0.4),
            P("sunSize", "number", "Radio del sol en grados").Range(0, 45),
            P("sunGlow", "number", "Halo del sol").Range(0, 5),
            P("stars", "number", "Brillo de estrellas").Range(0, 3),
            shadows,
            post,
            P("reset", "boolean", "Restaurar valores por defecto antes de aplicar"),
            P("environment", "object", "Bloque completo de entorno"));
        Act(S, "camera", "Efectos de camara (shake, fovKick) o agrega un componente Camera a una entidad", false,
            new { action = "camera", shake = new { intensity = 0.3, duration = 0.25 } }, null,
            EntityName, EntityId,
            P("shake", "object", "{intensity, duration}"),
            P("fovKick", "object", "{amount, duration}"),
            P("settings", "object", "Campos del componente Camera"),
            P("position", "vec3", "Posicion de la entidad camara"),
            P("rotation", "rotation", "Rotacion de la entidad camara"));
        Act(S, "editor_camera", "Mueve la camara del editor", true, new { action = "editor_camera", position = new[] { 8.0, 6.0, 10.0 }, target = new[] { 0.0, 0.0, 0.0 } }, null,
            P("position", "vec3", "Posicion"),
            P("target", "vec3", "Punto a mirar"),
            P("fov", "number", "Campo de vision").Range(10, 120),
            P("focus", "string", "Encuadra esta entidad"));
        Act(S, "input_map", "Define acciones y ejes de entrada", false,
            new { action = "input_map", map = new { actions = new { jump = new[] { "key:Space", "pad:RightFaceDown" } } } }, null,
            P("map", "object", "{actions:{accion:[...]}, axes:{eje:{negative, positive, analog}}}"));
        Act(S, "emit", "Emite un evento del juego", true, new { action = "emit", @event = "puerta_abierta", payload = new { id = 3 } }, null,
            P("event", "string", "Nombre del evento").Req(),
            P("payload", "any", "Datos del evento"));
        Act(S, "play", "Entra en Play", true, new { action = "play" }, null);
        Act(S, "stop", "Vuelve a Edit restaurando la escena", true, new { action = "stop" }, null);
        Act(S, "pause", "Pausa la simulacion sin salir de Play", true, new { action = "pause" }, null);
        Act(S, "resume", "Reanuda la simulacion pausada", true, new { action = "resume" }, null);
        Act(S, "step", "Avanza N frames fijos de 1/60 s estando en pausa", true, new { action = "step", frames = 1 }, null,
            P("frames", "integer", "Frames a avanzar").Def(1).Range(1, 600));
        Act(S, "select", "Selecciona una entidad en el editor; sin name ni id deselecciona", true, new { action = "select", name = "Caja" }, null, EntityName, EntityId);
        Act(S, "undo", "Deshace la ultima edicion hecha en el editor", true, new { action = "undo" }, null);
        Act(S, "redo", "Rehace la ultima edicion deshecha", true, new { action = "redo" }, null);
        Act(S, "open_code", "Abre un archivo de texto del proyecto en el editor de codigo", true, new { action = "open_code", path = "Scripts/Jugador.cs", line = 1 }, null,
            P("path", "string", "Ruta relativa a Project/").Req(),
            P("line", "integer", "Linea").Def(1));
        Act(S, "input", "Simula acciones o ejes de entrada en Play, para probar el juego sin teclado", true,
            new { action = "input", values = new { move_y = 1, jump = 1 }, seconds = 0.5 }, null,
            P("values", "object", "{accion_o_eje: valor -1..1}").Req(),
            P("seconds", "number", "Duracion").Def(0.2).Range(0.01, 60));
        Act(S, "view", "Aspecto del viewport, plataforma y herramienta de gizmo", true, new { action = "view", platform = "mobile", preset = "16:9" },
            new[] { "preset", "platform", "tool", "space", "gizmos" },
            P("preset", "string", "Relacion de aspecto").OneOf("pc", "16:9", "20:9", "mobile16x9", "mobile20x9"),
            P("platform", "string", "mobile muestra los controles tactiles; pc los oculta").OneOf("pc", "mobile"),
            P("tool", "string", "Gizmo de transformacion").OneOf("move", "rotate", "scale"),
            P("space", "string", "Ejes del gizmo").OneOf("global", "local"),
            P("gizmos", "boolean", "Mostrar gizmos"));
        Act(S, "gizmos", "Activa o desactiva los gizmos", true, new { action = "gizmos", enabled = true }, null,
            P("enabled", "boolean", "Sin valor alterna"));
        Act(S, "terrain", "Terreno procedural por chunks", false, new { action = "terrain", seed = 7, height = 12, scale = 0.012, viewDistance = 4, shading = "cel" }, null,
            P("entity", "string", "Entidad del terreno").Def("Terrain"),
            P("enabled", "boolean", "false lo elimina").Def(true),
            P("seed", "integer", "Semilla"),
            P("height", "number", "Altura maxima"),
            P("baseHeight", "number", "Altura base"),
            P("scale", "number", "Frecuencia del ruido; menor = colinas mas anchas").Range(0.0001, 10),
            P("octaves", "integer", "Octavas de ruido").Range(1, 8),
            P("persistence", "number", "Persistencia").Range(0.05, 1),
            P("lacunarity", "number", "Lacunaridad").Range(1, 4),
            P("sharpness", "number", "Exponente de picos").Range(0.2, 5),
            P("chunkSize", "number", "Tamano de chunk").Range(4, 512),
            P("resolution", "integer", "Celdas por lado de chunk").Range(4, 128),
            P("viewDistance", "integer", "Radio de carga en chunks").Range(1, 16),
            P("shading", "string", "Sombreado").OneOf(ShadingNames),
            P("colors", "object", "{sand, grass, rock, snow}"),
            P("levels", "object", "{sand, grass, rock} alturas de transicion"),
            P("position", "vec3", "Origen"));
        Act(S, "instancing", "Reparte muchas copias de un modelo con GPU instancing", false,
            new { action = "instancing", name = "Bosque", model = "Models/arbol.glb", count = 500, area = new[] { 120, 120 }, onTerrain = true }, null,
            P("name", "string", "Nombre del grupo"),
            P("model", "string", "Modelo o primitiva"),
            P("count", "integer", "Cantidad").Range(1, 100000),
            P("area", "vec2", "[ancho, fondo]"),
            P("circle", "boolean", "Area circular"),
            P("seed", "integer", "Semilla"),
            P("scaleRange", "vec2", "[min, max]"),
            P("onTerrain", "boolean", "Apoyar sobre el terreno"),
            P("clearRadius", "number", "Radio central despejado").Range(0, 1000),
            P("castShadows", "boolean", "Proyecta sombra").Def(true),
            P("shading", "string", "Sombreado").OneOf(ShadingNames),
            P("remove", "boolean", "Elimina el grupo"));
        Act(S, "physics", "Gravedad y estado de la fisica", true, new { action = "physics", gravity = new[] { 0.0, -20.0, 0.0 } }, null,
            P("gravity", "vec3", "Gravedad m/s2"),
            P("enabled", "boolean", "Fisica activa"));
        Act(S, "raycast", "Igual que scene_raycast, utilizable en batch", true,
            new { action = "raycast", rayExample.origin, rayExample.direction, rayExample.maxDistance }, null,
            ray.Select(p => p with { Required = false }).ToArray());
        Act(S, "nav", "Navegacion: construir malla, rutas y agentes", false,
            new { action = "nav", op = "build", center = new[] { 0.0, 0.0, 0.0 }, size = new[] { 60, 60 }, cellSize = 0.5 }, null,
            P("op", "string", "Operacion").Def("build").OneOf("build", "path", "move", "stop", "debug", "clear"),
            P("center", "vec3", "Centro (build)"),
            P("size", "vec2", "[ancho, fondo] (build)"),
            P("cellSize", "number", "Celda en metros (build)").Range(0.05, 20),
            P("agentRadius", "number", "Radio del agente (build)").Range(0, 20),
            P("agentHeight", "number", "Alto del agente (build)").Range(0, 20),
            P("stepHeight", "number", "Escalon maximo (build)").Range(0, 20),
            P("maxSlope", "number", "Pendiente maxima en grados (build)").Range(0, 90),
            P("debug", "boolean", "Dibujar la malla (build)"),
            P("enabled", "boolean", "Mostrar la malla (debug)"),
            P("from", "vec3", "Origen (path)"),
            P("to", "vec3", "Destino (path, move)"),
            P("entity", "string", "Agente (move, stop)"),
            P("target", "string", "Entidad a perseguir (move)"),
            P("speed", "number", "Velocidad (move)").Range(0, 200));
        Act(S, "particles", "Particulas: rafagas, presets y emisores", false,
            new { action = "particles", op = "burst", preset = "explosion", position = new[] { 0.0, 1.0, 0.0 } }, null,
            P("op", "string", "Operacion").Def("burst").OneOf("burst", "define", "emitter", "list", "clear"),
            P("preset", "string|object", "spark, hit, dust, smoke, fire, explosion, magic, splash, aura, energy o uno definido"),
            P("position", "vec3", "Posicion (burst)"),
            P("entity", "string", "Entidad (burst, emitter)"),
            P("offset", "vec3", "Desplazamiento local respecto a entity (burst)"),
            P("direction", "vec3", "Direccion (burst)"),
            P("scale", "number", "Escala").Range(0, 100),
            P("count", "integer", "Cantidad; -1 usa la del preset").Range(-1, 10000),
            P("color", "color", "Color"),
            P("name", "string", "Nombre del preset (define)"),
            P("base", "string", "Preset base (define)"));
        Act(S, "audio", "Sonidos, musica y volumen", false, new { action = "audio", op = "play", clip = "Audio/moneda.wav", volume = 0.8 }, null,
            P("op", "string", "Operacion").Def("play").OneOf("play", "stop", "stopAll", "music", "stopMusic", "volume", "list"),
            P("clip", "string", "Archivo en Project/Audio o synth:preset (jump, hit, explosion, coin, laser, footstep, powerup, ui_click)"),
            P("position", "vec3", "Posicion 3D"),
            P("entity", "string", "Entidad emisora"),
            P("volume", "number", "Volumen").Range(0, 4),
            P("pitch", "number", "Tono").Range(0.05, 8),
            P("loop", "boolean", "Repetir"),
            P("minDistance", "number", "Distancia a volumen pleno").Range(0, 10000),
            P("maxDistance", "number", "Distancia de silencio").Range(0, 10000),
            P("fade", "number", "Fundido en segundos").Range(0, 60),
            P("id", "integer", "Voz (stop)"),
            P("master", "number", "Volumen general").Range(0, 1),
            P("sfx", "number", "Volumen de efectos").Range(0, 1),
            P("music", "number", "Volumen de musica").Range(0, 1));

        const string U = "/ui";
        ParamSpec[] uiFields =
        {
            P("type", "string", "Tipo de elemento").OneOf("panel", "text", "bar", "image", "button", "joystick"),
            P("anchor", "vec2|string", "[0..1,0..1] o topLeft, top, topRight, left, center, right, bottomLeft, bottom, bottomRight"),
            P("pivot", "vec2", "Pivote [0..1,0..1]"),
            P("offset", "vec2", "Desplazamiento en px"),
            P("size", "vec2", "Tamano en px (referencia 1280x720)"),
            P("text", "string", "Texto"),
            P("fontSize", "integer", "Tamano de letra").Range(6, 200),
            P("align", "string", "Alineacion del texto").OneOf("left", "center", "right"),
            P("roundness", "number", "Redondeo de esquinas").Range(0, 1),
            P("visible", "boolean", "Visible").Def(true),
            P("color", "color", "Color principal"),
            P("background", "color", "Fondo"),
            P("fill", "color", "Color de relleno de la barra"),
            P("value", "number", "Valor de la barra").Range(0, 1),
            P("image", "string", "Textura de Project/Textures"),
            P("layer", "integer", "Orden de dibujo"),
            P("event", "string", "Evento al pulsar"),
            P("radius", "number", "Radio tactil, fraccion de pantalla").Range(0.01, 0.5),
            P("input", "string", "Accion de entrada; convierte el boton en control tactil"),
            P("label", "string", "Etiqueta tactil"),
            P("axisX", "string", "Eje horizontal del joystick"),
            P("axisY", "string", "Eje vertical del joystick"),
            P("floating", "boolean", "Joystick flotante"),
            P("zone", "rect", "Zona del joystick [x,y,w,h]")
        };
        var uiId = P("id", "string", "Id unico del elemento").Req();
        Act(U, "create", "Crea un elemento de UI o control tactil", false,
            new { action = "create", type = "text", id = "puntos", anchor = "topRight", offset = new[] { -20, 20 }, text = "0", fontSize = 28 }, null,
            uiFields.Prepend(uiId).Select(p => p.Name == "type" ? p.Req() : p).ToArray());
        Act(U, "update", "Modifica un elemento de UI", false, new { action = "update", id = "puntos", text = "100" }, null, uiFields.Prepend(uiId).ToArray());
        Act(U, "delete", "Elimina un elemento de UI", true, new { action = "delete", id = "puntos" }, null, uiId);
        Act(U, "clear", "Vacia la UI", true, new { action = "clear", scope = "canvas" }, null,
            P("scope", "string", "Que limpiar").Def("all").OneOf("all", "touch", "canvas"));
        Act(U, "list", "Lista la UI", true, new { action = "list" }, null);
        Act(U, "save", "Guarda la UI en Scenes/<name>.ui.json", true, new { action = "save", name = "hud" }, null, P("name", "string", "Nombre"));
        Act(U, "load", "Carga la UI de Scenes/<name>.ui.json", true, new { action = "load", name = "hud" }, null, P("name", "string", "Nombre"));

        Post("mesh", "/mesh", "Genera un modelo procedural y lo exporta a Models/<name>.glb con preview", false,
            new
            {
                name = "caja", shading = "cel", outline = true,
                parts = new object[] { new { type = "box", size = new[] { 1.0, 1.0, 1.0 }, color = "#B5651D", bevel = 0.05 } }
            }, new[] { "parts", "recipe" },
            P("name", "string", "Nombre del modelo").Def("mesh"),
            P("parts", "array", "[{type: box|sphere|cylinder|cone|prism|capsule|torus|extrude, position, rotation, scale, color, bevel, ...}]"),
            P("recipe", "object", "Receta completa (alternativa a parts)"),
            P("shading", "string", "Sombreado").OneOf(ShadingNames),
            P("outline", "number|boolean", "Contorno"),
            P("outlineColor", "color", "Color del contorno"),
            P("ao", "number", "Oclusion ambiental horneada en los vertices").Def(0).Range(0, 1),
            P("preview", "boolean", "Generar Previews/<name>.png").Def(true),
            P("wireframe", "boolean", "Dibujar los triangulos sobre la vista previa").Def(false),
            P("spawn", "boolean", "Instanciar en la escena").Def(false),
            P("entity", "string", "Nombre de la entidad al instanciar"),
            P("position", "vec3", "Posicion al instanciar"),
            P("rotation", "rotation", "Rotacion al instanciar"),
            P("scale", "scale", "Escala al instanciar"));

        var formaText = P("forma", "string|array", "Texto Forma-Pipe o lista de lineas: pieza | operacion(...) | ...; nombre = pieza para reutilizar; una linea por pieza. Operaciones: " + string.Join("; ", OneScript.Modeling.FormaParser.Operations.Select(o => $"{o.Name}({o.Signature})"))).Req();
        var wireframe = P("wireframe", "boolean", "Dibujar los triangulos sobre la vista previa").Def(false);
        const string muro = "muro = box(4,3,0.3) | bevel(0.03)\nventana = box(1,1,1) | move(0.8,0.2,0)\narco = cylinder(0.5,1) | rotate(90,0,0) | move(-0.8,-0.3,0)\nmuro | cut(ventana, arco) | color(#C9B28F) | color(#8C6A4A, top)";
        Post("forma_build", "/forma/build", "MiniForma: modelado parametrico con booleanas, bevel, lathe, sweep y subdivision; guarda Models/<name>.glb y puede ponerlo en la escena", true,
            new { name = "muro", forma = muro, spawn = true }, null,
            formaText, P("name", "string", "Nombre del modelo").Def("forma"),
            P("save", "boolean", "Guardar Models/<name>.glb; false deja la pieza solo en la escena como fuente forma:...").Def(true),
            P("spawn", "boolean", "Instanciar o actualizar la entidad").Def(false), P("entity", "string", "Nombre de la entidad (por defecto name)"),
            P("position", "vec3", "Posicion"), P("rotation", "rotation", "Rotacion"), P("scale", "scale", "Escala"),
            P("shading", "string", "Sombreado").OneOf(ShadingNames).Def("cel"), P("outline", "number|boolean", "Contorno").Def(0.012), P("outlineColor", "color", "Color del contorno"),
            P("preview", "boolean", "Generar Previews/<name>.png").Def(true), wireframe, P("includeBase64", "boolean", "Devolver la vista previa en base64").Def(false));
        Post("forma_preview", "/forma/preview", "Vista de 4 paneles (frente, perfil, superior, perspectiva) con cotas en metros, sin guardar modelo ni tocar la escena", true,
            new { forma = "lathe([[0,0],[0.4,0],[0.15,0.2],[0.3,0.8],[0.35,1]]) | shell(0.03, top)", wireframe = true }, null,
            formaText, P("name", "string", "Nombre del PNG").Def("forma_preview"), wireframe,
            P("shading", "string", "Sombreado").OneOf(ShadingNames).Def("cel"), P("outline", "number|boolean", "Contorno").Def(0.012), P("outlineColor", "color", "Color del contorno"),
            P("includeBase64", "boolean", "Devolver el PNG en base64").Def(true));

        var preset = P("preset", "string", "Proporciones").OneOf("anime", "chibi", "heroic").Def("anime");
        var height = P("height", "number", "Alto en metros (por defecto el del preset)").Range(0.2, 20);
        var rigColors = P("colors", "object", "{skin, hair, shirt, pants, shoes, eyes}");
        Post("rig_create", "/rig/create", "Crea o actualiza un personaje de 18 huesos con piel deformable y AnimatorRig18 (idle/walk/run/jump automaticos)", true,
            new { entity = "Heroe", preset = "anime", colors = new { shirt = "#2E86DE", hair = "#2C2C54" }, position = new[] { 0, 0, 0 }, controller = true }, null,
            EntityRef, preset, height, rigColors, P("position", "vec3", "Posicion"), P("rotation", "rotation", "Rotacion"), P("scale", "scale", "Escala"),
            P("shading", "string", "Sombreado").OneOf(ShadingNames[..3]), P("outline", "number|boolean", "Contorno").Def(0.012), P("outlineColor", "color", "Color del contorno"),
            P("animator", "object", "{clip: auto|idle|walk|run|jump, fade, speed, walkSpeed, runSpeed, intensity, moveSpeed}"),
            P("controller", "boolean", "Agrega capsula y CharacterMotor para jugar con el").Def(false));
        Post("rig_play", "/rig/play", "Reproduce un clip con mezcla suave; attack es una accion que vuelve sola, auto regresa a la seleccion por velocidad", true,
            new { entity = "Heroe", clip = "attack", fade = 0.08 }, null,
            EntityRef, P("clip", "string|object", "auto, idle, walk, run, jump, attack, un clip de Anims/ o {tracks|steps, events}").Req(),
            P("fade", "number", "Mezcla en segundos").Range(0, 5), P("loop", "boolean", "Repetir"), P("speed", "number", "Velocidad").Def(1).Range(0.01, 20));
        Post("rig_attach", "/rig/attach", "Acopla un arma o accesorio a cualquier hueso", true,
            new { entity = "Heroe", bone = "Hand_R", model = "forma:box(0.06,1,0.02) | move(0,0.5,0) | color(#C8D0DA)", rotation = new[] { 90, 0, 0 } }, new[] { "item", "model" },
            EntityRef, P("bone", "string", string.Join(", ", OneScript.Modeling.Rig18.Bones) + ", Foot_R, Cabeza_Top o Espalda").Req(),
            P("item", "string", "Entidad existente"), P("model", "string", "Modelo .glb, primitiva o forma:..."), P("name", "string", "Nombre de la entidad nueva"),
            P("position", "vec3", "Desplazamiento desde el hueso (por defecto la palma en las manos)"), P("rotation", "rotation", "Rotacion local"), P("scale", "scale", "Escala"),
            P("color", "color", "Tinte"), P("shading", "string", "Sombreado").OneOf(ShadingNames), P("outline", "number|boolean", "Contorno"));
        Post("rig_export", "/rig/export", "Exporta el personaje a Models/<name>.glb con esqueleto, JOINTS_0/WEIGHTS_0 y las 5 animaciones", true,
            new { entity = "Heroe", name = "heroe" }, null,
            P("entity", "string", "Personaje de la escena; sin el usa preset"), P("name", "string", "Nombre del archivo"), preset, height, rigColors,
            P("preview", "boolean", "Generar Previews/<name>.png").Def(true), wireframe, P("outline", "number|boolean", "Contorno de la vista previa"),
            P("includeBase64", "boolean", "Devolver la vista previa en base64").Def(false));

        const string A = "/anim";
        Act(A, "rig", "Crea el rig simple de 6 huesos con Animator (para personajes nuevos usa rig_create)", false, new { action = "rig", entity = "Heroe", position = new[] { 0.0, 0.0, 0.0 } }, new[] { "entity", "name" },
            EntityRef with { Required = false }, EntityName, P("colors", "object", "{hueso: color}"), P("shading", "string", "Sombreado").OneOf(ShadingNames),
            P("outline", "number|boolean", "Contorno"), P("position", "vec3", "Posicion"));
        Act(A, "save", "Guarda un clip en Anims/<name>.anim.json", false,
            new { action = "save", name = "saludo", clip = new { loop = false, tracks = new { Brazo_Der = new object[] { new { t = 0, rot = new[] { 0, 0, 0 } }, new { t = 0.4, rot = new[] { 0, 0, -140 } } } } } }, null,
            P("name", "string", "Nombre del clip").Req(), P("clip", "object", "{tracks | steps, events, loop}").Req());
        Act(A, "play", "Reproduce un clip", false, new { action = "play", entity = "Heroe", clip = "golpe", fade = 0.1 }, null,
            EntityRef, P("clip", "string|object", "Nombre o clip en linea").Req(), P("loop", "boolean", "Repetir"),
            P("speed", "number", "Velocidad").Range(-10, 10), P("fade", "number", "Mezcla en segundos").Range(0, 10));
        Act(A, "stop", "Detiene la animacion", false, new { action = "stop", entity = "Heroe" }, null, EntityRef);
        Act(A, "attach", "Sujeta un objeto a un socket del rig", false, new { action = "attach", entity = "Heroe", socket = "Mano_Der", item = "Espada" }, null,
            EntityRef, P("socket", "string", "Mano_Izq, Mano_Der, Cabeza_Top, Espalda, Pie_Izq o Pie_Der"),
            P("item", "string", "Entidad existente"), P("model", "string", "Modelo a instanciar"));
        Act(A, "list", "Lista los clips", false, new { action = "list" }, null);
        Act(A, "get", "Estado de animacion de una entidad", false, new { action = "get", entity = "Heroe" }, null, EntityRef);

        const string C = "/script";
        var scriptName = P("name", "string", "Nombre de la clase y del archivo").Req();
        var scriptRef = P("script", "string", "Clase del script").Req();
        const string code = "using OneScript.Core;\n\npublic class Girar : ScriptBehaviour\n{\n    public float Velocidad = 90f;\n    public override void Update(float dt) => Entity.Rotation *= System.Numerics.Quaternion.CreateFromYawPitchRoll(Velocidad * dt * 0.01745f, 0, 0);\n}\n";
        Act(C, "write", "Escribe Scripts/<name>.cs y compila en caliente; sin code crea plantilla", true, new { action = "write", name = "Girar", code }, null,
            scriptName, P("code", "string", "Codigo C# completo"));
        Act(C, "create", "Como write, pero falla si ya existe", true, new { action = "create", name = "Girar" }, null,
            scriptName, P("code", "string", "Codigo C# completo"));
        Act(C, "compile", "Recompila todos los scripts", true, new { action = "compile" }, null);
        Act(C, "list", "Tipos compilados y ultimo resultado", true, new { action = "list" }, null);
        Act(C, "get", "Devuelve el codigo de un script", true, new { action = "get", name = "Girar" }, null, scriptName);
        Act(C, "delete", "Borra un script y recompila", true, new { action = "delete", name = "Girar" }, null, scriptName);
        Act(C, "attach", "Agrega un script a una entidad", true, new { action = "attach", entity = "Caja", script = "Girar", fields = new { Velocidad = 120 } }, null,
            EntityRef, scriptRef, P("fields", "object", "Campos publicos a asignar"));
        Act(C, "detach", "Quita un script de una entidad", true, new { action = "detach", entity = "Caja", script = "Girar" }, null, EntityRef, scriptRef);

        return list.ToArray();
    }

    public static CommandSpec? Find(string method, string endpoint, JsonElement body)
    {
        if (endpoint == "/") endpoint = "/help";
        if (ByKey.TryGetValue(Key(method, endpoint, null), out var spec)) return spec;
        return body.ValueKind == JsonValueKind.Object && body.TryGetProperty("action", out var a) && a.ValueKind == JsonValueKind.String
            ? ByKey.GetValueOrDefault(Key(method, endpoint, a.GetString()))
            : null;
    }

    public static CommandSpec Check(string endpoint, JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Object)
            throw new ApiError(400, ErrorCodes.InvalidSchema, "El cuerpo debe ser un objeto JSON");
        var spec = Find("POST", endpoint, body);
        if (spec == null) throw UnknownAction(endpoint, body);

        var issues = new List<ApiDiagnostic>();
        foreach (var prop in body.EnumerateObject())
        {
            if (prop.Name is "timeoutMs" || prop.Name == "action" && spec.Action != null) continue;
            var p = Array.Find(spec.Params, x => x.Name == prop.Name);
            if (p == null) Unknown(spec, prop.Name, issues);
            else if (prop.Value.ValueKind == JsonValueKind.Null) continue;
            else if (!p.Type.Split('|').Any(t => Matches(prop.Value, t))) Bad(issues, p, $"debe ser {Human(p.Type)}, llego {Describe(prop.Value)}");
            else CheckLimits(p, prop.Value, issues);
        }
        Missing(spec, key => body.TryGetProperty(key, out var v) && v.ValueKind != JsonValueKind.Null, issues);
        ThrowIfAny(spec, issues);
        return spec;
    }

    public static void CheckQuery(CommandSpec spec, NameValueCollection query)
    {
        var issues = new List<ApiDiagnostic>();
        foreach (string? key in query.AllKeys)
        {
            if (string.IsNullOrEmpty(key) || key == "timeoutMs") continue;
            var p = Array.Find(spec.Params, x => x.Name == key);
            string value = query[key] ?? "";
            if (p == null) { Unknown(spec, key, issues); continue; }
            switch (p.Type)
            {
                case "boolean" when value.ToLowerInvariant() is not ("true" or "false" or "1" or "0"):
                    Bad(issues, p, $"debe ser true o false, llego '{value}'");
                    break;
                case "integer" when !long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out _):
                    Bad(issues, p, $"debe ser entero, llego '{value}'");
                    break;
                case "integer":
                    CheckRange(p, long.Parse(value, CultureInfo.InvariantCulture), issues);
                    break;
                case "string" when p.Options != null && value.Length > 0 && !p.Options.Contains(value, StringComparer.OrdinalIgnoreCase):
                    Bad(issues, p, $"debe ser uno de: {string.Join(", ", p.Options)}; llego '{value}'");
                    break;
            }
        }
        Missing(spec, key => !string.IsNullOrEmpty(query[key]), issues);
        ThrowIfAny(spec, issues);
    }

    static ApiError UnknownAction(string endpoint, JsonElement body)
    {
        var options = All.Where(c => c.Method == "POST" && c.Endpoint == endpoint && c.Action != null).ToArray();
        string given = body.TryGetProperty("action", out var a) ? a.ValueKind == JsonValueKind.String ? a.GetString()! : a.GetRawText() : "";
        string? near = Closest(given, options.Select(o => o.Action!));
        string message = given.Length == 0 ? "Falta 'action'" : $"Accion desconocida en {endpoint}: '{given}'";
        if (near != null) message += $". Quisiste decir '{near}'?";
        var names = options.Select(o => o.Action!).ToArray();
        return new ApiError(400, ErrorCodes.InvalidSchema, message)
        {
            Diagnostics = new[] { new ApiDiagnostic(null, null, null, "OS4005", message, Param: "action") },
            ExpectedSchema = new Dictionary<string, object?>
            {
                ["type"] = "object",
                ["required"] = new[] { "action" },
                ["properties"] = new Dictionary<string, object?> { ["action"] = new Dictionary<string, object?> { ["type"] = "string", ["enum"] = names } }
            },
            Example = options.FirstOrDefault(o => o.Action == near)?.Example ?? options.FirstOrDefault()?.Example
        };
    }

    static void Unknown(CommandSpec spec, string name, List<ApiDiagnostic> issues)
    {
        string? near = Closest(name, spec.Params.Select(p => p.Name));
        if (!spec.Strict && near == null) return;
        string message = near != null
            ? $"'{name}' no es un parametro de {spec.Name}. Quisiste decir '{near}'?"
            : $"'{name}' no es un parametro de {spec.Name}. Validos: {string.Join(", ", spec.Params.Select(p => p.Name))}";
        issues.Add(new ApiDiagnostic(null, null, null, "OS4001", message, Param: name));
    }

    static void Missing(CommandSpec spec, Func<string, bool> has, List<ApiDiagnostic> issues)
    {
        foreach (var p in spec.Params)
            if (p.Required && !has(p.Name))
                issues.Add(new ApiDiagnostic(null, null, null, "OS4002", $"Falta el parametro obligatorio '{p.Name}' ({Human(p.Type)})", Param: p.Name));
        if (spec.AnyOf != null && !spec.AnyOf.Any(has))
            issues.Add(new ApiDiagnostic(null, null, null, "OS4002", $"Falta uno de: {string.Join(" o ", spec.AnyOf.Select(x => $"'{x}'"))}", Param: spec.AnyOf[0]));
    }

    static void CheckLimits(ParamSpec p, JsonElement v, List<ApiDiagnostic> issues)
    {
        if (v.ValueKind == JsonValueKind.Number) CheckRange(p, v.GetDouble(), issues);
        else if (v.ValueKind == JsonValueKind.String && p.Options != null && !p.Options.Contains(v.GetString(), StringComparer.OrdinalIgnoreCase))
            Bad(issues, p, $"debe ser uno de: {string.Join(", ", p.Options)}; llego '{v.GetString()}'");
    }

    static void CheckRange(ParamSpec p, double value, List<ApiDiagnostic> issues)
    {
        if (p.Min is { } min && value < min || p.Max is { } max && value > max)
            issues.Add(new ApiDiagnostic(null, null, null, "OS4004", FormattableString.Invariant($"'{p.Name}' fuera de rango: {value} (permitido {p.Min}..{p.Max})"), Param: p.Name));
    }

    static void Bad(List<ApiDiagnostic> issues, ParamSpec p, string message) =>
        issues.Add(new ApiDiagnostic(null, null, null, "OS4003", $"'{p.Name}' {message}", Param: p.Name));

    static void ThrowIfAny(CommandSpec spec, List<ApiDiagnostic> issues)
    {
        if (issues.Count == 0) return;
        throw new ApiError(400, ErrorCodes.InvalidSchema, $"{spec.Name}: {string.Join("; ", issues.Select(i => i.Message))}")
        {
            Command = spec,
            Diagnostics = issues.ToArray()
        };
    }

    static bool Matches(JsonElement v, string type) => type switch
    {
        "any" => true,
        "string" => v.ValueKind == JsonValueKind.String,
        "number" => v.ValueKind == JsonValueKind.Number,
        "integer" => v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out _),
        "boolean" => v.ValueKind is JsonValueKind.True or JsonValueKind.False,
        "object" => v.ValueKind == JsonValueKind.Object,
        "array" => v.ValueKind == JsonValueKind.Array,
        "vec2" => v.ValueKind == JsonValueKind.Object || Numbers(v, 2),
        "vec3" => v.ValueKind == JsonValueKind.Object || Numbers(v, 3),
        "rotation" => v.ValueKind == JsonValueKind.Object || Numbers(v, 3) || Numbers(v, 4),
        "scale" => v.ValueKind is JsonValueKind.Number or JsonValueKind.Object || Numbers(v, 3),
        "rect" => Numbers(v, 4),
        "color" => v.ValueKind == JsonValueKind.String || Numbers(v, 3) || Numbers(v, 4),
        _ => false
    };

    static bool Numbers(JsonElement v, int count)
    {
        if (v.ValueKind != JsonValueKind.Array || v.GetArrayLength() != count) return false;
        foreach (var x in v.EnumerateArray())
            if (x.ValueKind != JsonValueKind.Number) return false;
        return true;
    }

    static string Human(string type) => string.Join(" o ", type.Split('|').Select(t => t switch
    {
        "string" => "texto",
        "number" => "numero",
        "integer" => "entero",
        "boolean" => "true/false",
        "object" => "objeto",
        "array" => "lista",
        "vec2" => "[x, y]",
        "vec3" => "[x, y, z]",
        "rotation" => "[pitch, yaw, roll] o [x, y, z, w]",
        "scale" => "numero o [x, y, z]",
        "rect" => "[x, y, ancho, alto]",
        "color" => "\"#RRGGBB\" o [r, g, b, a]",
        _ => "cualquier valor"
    }));

    static string Describe(JsonElement v)
    {
        string raw = v.GetRawText();
        return raw.Length > 60 ? raw[..60] + "..." : raw;
    }

    static string? Closest(string text, IEnumerable<string> options)
    {
        if (text.Length < 3) return null;
        string low = text.ToLowerInvariant();
        int limit = low.Length >= 8 ? 2 : 1;
        string? best = null;
        int bestDistance = limit + 1;
        foreach (string option in options)
        {
            int d = Distance(low, option.ToLowerInvariant());
            if (d >= bestDistance) continue;
            best = option;
            bestDistance = d;
        }
        return best;
    }

    static int Distance(string a, string b)
    {
        if (Math.Abs(a.Length - b.Length) > 2) return 99;
        var prev = new int[b.Length + 1];
        var row = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) prev[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            row[0] = i;
            for (int j = 1; j <= b.Length; j++)
                row[j] = Math.Min(Math.Min(row[j - 1] + 1, prev[j] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            (prev, row) = (row, prev);
        }
        return prev[b.Length];
    }
}
