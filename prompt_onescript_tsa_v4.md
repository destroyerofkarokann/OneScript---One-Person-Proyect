# PLAN MAESTRO DE ARQUITECTURA: ONESCRIPT ENGINE v2.0 + LA QUIMERA T.S.A. v4.0 (6 TURNOS)

> **Guía de Ejecución Operativa para Claude Opus 5.6:**
> Este documento contiene las especificaciones técnicas completas, contratos de API, esquemas JSON, arquitectura de shaders, modelado paramétrico y el orquestador multi-agente distribuido **T.S.A. (Three Steps Ahead — "La Quimera")**.
> - **Turnos 1 al 5:** Pégalos secuencialmente dentro de un mismo chat continuo en **Claude Opus 5.6**, adjuntando `OneScript - copia 4.zip` en el **Turno 1**.
> - **Turno 6:** Pégalo en un chat nuevo (o tras finalizar el Turno 5) para generar el sistema completo **ZeroScript T.S.A. v4.0** (Python + Extensión Chrome Manifest V3 + Cascada de Sub-Skills por Effort + SQLite FTS5 + Swarm / Swarm Ultra + Despachador MCP).

---

## CHECKLIST DE PROGRESO DEL BUILD

- [ ] **Turno 1 de 6:** Core HTTP/MCP Anti-Bucle, `MainThreadDispatcher`, Telemetría de Escena, Visión Base64 y Control Total de Cámara.
- [ ] **Turno 2 de 6:** `CharacterMotor` Relativo a Cámara, `PhysicsWorld` + Raycasting, `EditorCamera` (Blender/Unity), Gizmos 3D y Serialización de Escenas/Prefabs.
- [ ] **Turno 3 de 6:** Editor Visual Completo (Jerarquía con Undo/Redo, Inspector 100% Interactivo, Visor/Editor de Código con Roslyn, Consola, Play/Pause/Stop e Importador de Assets).
- [ ] **Turno 4 de 6:** Renderizado Anime (Cel-Shading 3 Bandas + Rim Light + Inverted Hull sin grietas + Sombras + Cielo + Agua + Post-Procesado), Partículas 3D, Ruido Procedural Tileable y `AudioSynth`.
- [ ] **Turno 5 de 6:** `MiniForma Studio` (Forma-Pipe, Booleanas CSG, Lathe, Sweep Splines, Catmull-Clark, Selectores Semánticos, Auto-UVs, Vertex AO, QuadView) + `UniversalRig18` (`AnimatorRig18`) + Cableado Final.
- [ ] **Turno 6 de 6:** La Quimera **ZeroScript T.S.A. v4.0** (4 Cabezas: DeepSeek + Qwen + Kimi + Gemini, Modos Relevo / Swarm / Swarm Ultra, Refactorización de `skills/` con Cascada de Sub-Skills por Effort, `[UPLOAD_IMAGE]`, SQLite FTS5, Git Checkpoints y Auto-Despachador MCP).

---

# TEXTO 1 DE 6: Puente Anti-Bucle (HTTP/MCP), MainThreadDispatcher, Telemetría y Control Total de Cámara
*(Pega este bloque en el Turno 1 junto con tu archivo `OneScript - copia 4.zip`)*

```text
Actúa como un Arquitecto Principal de Motores de Juegos 3D en C# (.NET 8, Raylib-cs, SharpGLTF, Microsoft.CodeAnalysis.CSharp / Roslyn) e Ingeniero de Sistemas MCP (Model Context Protocol).
Te adjunto el archivo ZIP de mi proyecto **OneScript Engine**.

================================================================================
REGLAS OBLIGATORIAS DE LECTURA, TOKENS Y ENTREGA (APLICAN A LOS TURNOS 1 AL 5)
================================================================================
1. **LECTURA QUIRÚRGICA (AHORRO ESTRICTO DE TOKENS):**
   Ignora por completo todas las carpetas heredadas/basura dentro del ZIP: `zeroscript-extension/`, `zeroscript_kit/`, `Legacy/`, `Engine/OneScript/`, `bin/`, `obj/`, `logs/` y los archivos `bridge.py` o `skills_manager.py`.
   Analiza y trabaja EXCLUSIVAMENTE sobre el motor real: `OneScript.csproj`, `Program.cs`, `onescript_mcp.py`, `compilar_exe.bat` y los archivos activos dentro de `Engine/`.
2. **ENTREGA ATÓMICA Y COMPLETA (CERO PLACEHOLDERS):**
   - **NUNCA** generes archivos `.zip`, diffs parciales ni scripts empaquetadores.
   - **NUNCA** escribas `// TODO`, `// implementar aquí`, `// resto del código igual` ni resumas métodos.
   - Entrega cada archivo modificado o nuevo en su propio bloque de código completo, precedido por su ruta exacta encima (`### Archivo: Engine/...`).
   - Si un turno contiene demasiadas líneas y te acercas al límite de salida de tu respuesta, termina íntegro el archivo actual y escribe `"Escribe 'continúa' para los archivos restantes de este turno"` en lugar de truncar.
3. **CONSISTENCIA DE CONTRATOS:**
   Respeta las versiones de paquetes NuGet ya instaladas en `OneScript.csproj` y mantén nombres de namespaces, clases, componentes y firmas consistentes a lo largo de los 5 turnos.

================================================================================
TAREA DEL TURNO 1: PUENTE HTTP/MCP ANTI-BUCLE, SEGURIDAD DE HILOS Y CÁMARA API
================================================================================

### 1. SEGURIDAD DE HILOS (`Engine/Core/MainThreadDispatcher.cs`)
Actualmente, las peticiones HTTP entrantes llegan en hilos de fondo y mutan entidades o recursos OpenGL/Raylib fuera del hilo principal, provocando bloqueos, excepciones de contexto gráfico o *race conditions*.
- Implementa `MainThreadDispatcher` usando `ConcurrentQueue<Action>` y `TaskCompletionSource<T>` con timeout configurable (por defecto `5000ms`).
- Toda mutación de escena, creación de mallas, compilación de scripts o captura de pantalla disparada desde el servidor HTTP debe encolarse y ejecutarse de forma segura dentro del bucle principal (`Update` / `Render`) de `Program.cs`.

### 2. DESCUBRIMIENTO INMEDIATO Y TELEMETRÍA EN VIVO (`Engine/Api/` + `onescript_mcp.py`)
- **`GET /commands` y tool MCP `onescript_help`:**
  Devuelve el catálogo JSON completo y auto-documentado de todos los endpoints/comandos soportados por OneScript Engine, incluyendo: `commandName`, `httpMethod`, `endpoint`, `description`, `requiredParams`, `optionalParams` (con tipos exactos, valores por defecto y rangos) y un `examplePayload` JSON válido listo para copiarse.
- **`GET /scene/state` y tool MCP `onescript_inspect_scene`:**
  Devuelve la telemetría completa de la escena activa en tiempo real: lista de entidades (`id`, `name`, `active`, `parent`, `position`, `rotation`, `scale`, `components`, `materialSummary`), estado de la cámara activa, estado de reproducción (`Edit | Play | Pause`), FPS actuales y últimos errores de consola.

### 3. VALIDACIÓN ESTRICTA DE ESQUEMAS Y ERRORES ACCIONABLES (`doNotRetrySamePayload`)
Cuando agentes IA (como DeepSeek, Qwen o Gemini) envían payloads mal formados o código con errores de sintaxis, entran en bucles infinitos de `exit 1`.
- Reemplaza cualquier esquema abierto genérico por validación estricta de tipos, campos obligatorios y rangos antes de ejecutar cada comando.
- Si una petición falla por esquema inválido, entidad no encontrada, parámetro fuera de rango o error de compilación Roslyn:
  * Captura los diagnósticos de `CSharpCompilation` devolviendo `file`, `line`, `column`, `diagnosticId` y `message` exactos.
  * Responde siempre con código HTTP adecuado (`400` / `404` / `422`) y este contrato JSON estricto:
    ```json
    {
      "ok": false,
      "errorCode": "INVALID_SCHEMA | ROSLYN_COMPILE_ERROR | ENTITY_NOT_FOUND | DISPATCH_TIMEOUT",
      "message": "Descripción clara y accionable del fallo",
      "diagnostics": [],
      "expectedSchema": { ... },
      "examplePayload": { ... },
      "doNotRetrySamePayload": true
    }
    ```
- En `onescript_mcp.py`, formatea este bloque de error resaltando `doNotRetrySamePayload: true` y el `examplePayload` para que el LLM corrija su llamada al instante sin repetirla.

### 4. VISIÓN REAL MULTIMODAL (`onescript_vision_check`)
- Actualiza el endpoint de captura de viewport (`POST /viewport/capture`) y la tool MCP `onescript_vision_check` para aceptar `"includeBase64": true`, `"width"` opcional, `"height"` opcional y `"showGizmos"` opcional.
- Ejecuta `LoadImageFromScreen()` en el hilo principal tras el renderizado del frame, guarda el `.png` en disco y devuelve tanto `filePath` como `imageBase64` limpio en el JSON de respuesta.

### 5. CONTROL TOTAL DE CÁMARA VÍA API/MCP (`camera_set` y `camera_orbit`)
- Implementa `POST /camera/set` (`camera_set`) soportando:
  * `position`: `[x, y, z]`
  * `lookAt`: `[x, y, z]`
  * `fov`: `float` (15 a 120, default 60)
  * `mode`: `"orbital" | "free" | "follow" | "cutscene"`
  * `targetEntity`: `string` (para modos `follow` u `orbital`)
  * `distance`: `float`, `offset`: `[x, y, z]`, `smoothSpeed`: `float`
- Implementa `POST /camera/orbit` (`camera_orbit`) aceptando `target` (`[x, y, z]` o nombre de entidad), `yaw` (grados), `pitch` (grados, clamped entre `-89` y `89`) y `distance` (zoom) para posicionar la cámara orbitalmente alrededor de cualquier objeto e inspeccionarlo desde múltiples ángulos.
```

---

# TEXTO 2 DE 6: Movimiento Relativo a Cámara, Física + Raycasting, Cámara de Editor, Gizmos 3D y Escenas JSON
*(Pega este bloque en el mismo chat cuando Claude termine el Texto 1)*

```text
Excelente. Manteniendo exactamente las mismas reglas (archivos completos con su ruta exacta encima, sin placeholders `// TODO`, sin generar `.zip` y manteniendo consistencia con el Turno 1), vamos con el **TURNO 2: MOVIMIENTO RELATIVO A CÁMARA, FÍSICA + RAYCASTING, CÁMARA DE EDITOR, GIZMOS 3D Y ESCENAS**:

### 1. MOVIMIENTO RELATIVO A CÁMARA Y CONTROLADOR DE PERSONAJE (`Engine/Gameplay/CharacterMotor.cs`)
- **Corregir el bug de movimiento en ejes fijos:** El personaje actualmente se mueve sobre ejes globales X/Z fijos sin importar hacia dónde mira la cámara.
- Reescribe `CharacterMotor` para que el desplazamiento en el plano horizontal XZ sea **100% relativo a la orientación de la cámara activa**:
  * Calcula `camForward = Vector3.Normalize(new Vector3(camera.Target.X - camera.Position.X, 0f, camera.Target.Z - camera.Position.Z))` (con fallback seguro si mira verticalmente).
  * Calcula `camRight = Vector3.Normalize(Vector3.Cross(camForward, Vector3.UnitY))`.
  * Combina `moveDir = camForward * inputVertical + camRight * inputHorizontal`, normalizando cuando `moveDir.LengthSquared() > 1f`.
- **Rotación Suave (`Quaternion.Slerp`):** Cuando `moveDir.LengthSquared() > 0.001f`, calcula la rotación objetivo mirando hacia `moveDir` e interpola suavemente la orientación de la entidad con `Quaternion.Slerp` (o interpolación angular más corta) usando `RotationSpeed` configurable.
- **Salto y Gravedad:** Implementa `JumpForce`, `Gravity`, `IsGrounded`, *coyote time* (`0.12s`) y *jump buffering* (`0.12s`) para que el control se sienta responsivo y fluido.

### 2. MOTOR DE FÍSICA LIGEROY RAYCASTING (`Engine/Physics/PhysicsWorld.cs`)
- Implementa `PhysicsWorld` con soporte de colliders (`BoxCollider`, `SphereCollider`, `CapsuleCollider`), cuerpos estáticos y dinámicos (`RigidBody`), resolución de colisiones deslizantes (*slide*) para `CharacterMotor` y triggers (`OnTriggerEnter` / `Exit`).
- Implementa **Raycasting 3D (`PhysicsWorld.Raycast`)** y expón el comando HTTP/MCP `scene_raycast` (`origin` `[x,y,z]`, `direction` `[x,y,z]`, `maxDistance`) devolviendo `{ "hit": bool, "entityName": string, "point": [x,y,z], "normal": [x,y,z], "distance": float }`.

### 3. CÁMARA DE EDITOR PROFESIONAL Y GIZMOS 3D (`Engine/Rendering/EditorCamera.cs` + `Engine/UI/TransformGizmo.cs`)
- **`EditorCamera` (Navegación fluida tipo Blender/Unity en modo Edit):**
  * Clic derecho mantenido + `WASD` para desplazamiento libre, `Q/E` para bajar/subir, `Shift` para duplicar velocidad.
  * Clic central (o `Alt` + clic izquierdo) para orbitar alrededor del pivote; `Shift` + clic central para paneo (*pan*); rueda del ratón para zoom suave; tecla `F` para enfocar suavemente la entidad seleccionada.
- **Gizmos 3D Interactivos (`TransformGizmo.cs`):**
  * Dibuja ejes X (Rojo), Y (Verde), Z (Azul) sobre la entidad seleccionada en el viewport 3D con selección por raycast de ratón.
  * Permite cambiar entre modos con teclas **`W` (Mover)**, **`E` (Rotar)** y **`R` (Escalar)**, arrastrando los ejes directamente en pantalla con snap opcional (`Ctrl`).
- **UI Limpia según Plataforma (`Engine/UI/`):**
  * Oculta por completo los controles táctiles virtuales (joystick y botones en pantalla) cuando `PlatformMode == PlatformMode.PC` (valor por defecto), mostrándolos únicamente cuando se cambie explícitamente a `PlatformMode.Mobile`.

### 4. SERIALIZACIÓN DE ESCENAS Y PREFABS (`.json`) (`Engine/Core/SceneSerializer.cs`)
- Implementa guardado y carga completa de escenas (`scene_save`, `scene_load`) y prefabs reutilizables (`prefab_instantiate`) en formato JSON legible, preservando jerarquía padre-hijo, transformaciones, materiales, shaders, componentes y referencias a scripts/assets.
```

---

# TEXTO 3 DE 6: Editor Visual Completo (Jerarquía + Undo/Redo, Inspector Interactivo, Editor de Código, Consola, Play/Pause e Importador)
*(Pega este bloque en el mismo chat cuando Claude termine el Texto 2)*

```text
Perfecto. Manteniendo las mismas reglas (archivos completos con su ruta exacta encima, sin placeholders `// TODO` y sin `.zip`), vamos con el **TURNO 3: EDITOR VISUAL INTERACTIVO COMPLETO (`Engine/UI/` + `Engine/Core/`)**:

### 1. JERARQUÍA DE ESCENA Y SISTEMA UNDO/REDO (`Engine/UI/HierarchyPanel.cs` + `Engine/Core/CommandHistory.cs`)
- **`CommandHistory` (Deshacer / Rehacer):** Implementa el patrón Command (`IEditorCommand`) con pilas `Undo` (`Ctrl+Z`) y `Redo` (`Ctrl+Y`) para creación/eliminación de entidades, cambios de transformación (`Position`, `Rotation`, `Scale`), edición de propiedades y parentesco.
- **`HierarchyPanel`:** Muestra el árbol completo de entidades de la escena con soporte de búsqueda/filtro, creación rápida (`+ Entidad Vacía`, `+ Cubo`, `+ Esfera`, `+ Luz`, `+ Cámara`, `+ Personaje Rig18`), duplicación (`Ctrl+D`), eliminación (`Supr`), renombrado y drag-and-drop para emparentar entidades.

### 2. PANEL INSPECTOR 100% INTERACTIVO (`Engine/UI/InspectorPanel.cs`)
- Convierte el panel Inspector de solo lectura en un editor en tiempo real completo para la entidad seleccionada:
  * Edición en vivo de `Name`, `Active` (checkbox), `Tag`, `Position` (X, Y, Z), `Rotation` (X, Y, Z en grados) y `Scale` (X, Y, Z).
  * **Propiedades de Material y Renderizado:** Selector de `Color` (RGBA), `ShadingMode` (`CelShading`, `Standard`, `Unlit`), toggle `OutlineEnabled`, `OutlineThickness`, `OutlineColor`, `RimIntensity`, `RimColor` y asignación de `Texture2D`.
  * **Propiedades de Componentes Específicos:** Edición en vivo de `Light` (tipo, intensidad, color, rango), `Camera` (`FOV`, `mode`, `smoothSpeed`), `CharacterMotor` (`MoveSpeed`, `RotationSpeed`, `JumpForce`, `Gravity`) y `RigidBody/Collider`.
  * **Botón `+ Añadir Componente`:** Despliega menú para adjuntar `CharacterMotor`, `BoxCollider`, `SphereCollider`, `RigidBody`, `AudioSource`, `Light`, `AnimatorRig18` o cualquier `CSharpScript` del proyecto, además de permitir quitar componentes.

### 3. VISOR Y EDITOR DE CÓDIGO INTEGRADO + CONSOLA (`Engine/UI/CodeEditorPanel.cs` + `Engine/UI/ConsolePanel.cs`)
- **`CodeEditorPanel`:** Al hacer clic en cualquier archivo `.cs`, `.json` o `.glsl` en el explorador de archivos del proyecto, ábrelo en una pestaña central del editor (alternable con el viewport 3D o dividida). Permite leer con números de línea, editar texto directamente dentro de OneScript Engine, crear nuevos scripts `.cs` y guardar cambios con `Ctrl+S` (disparando recompilación automática en caliente vía Roslyn).
- **`ConsolePanel`:** Muestra logs del motor (`Info`, `Warning`, `Error`, `MCP`) con filtros por nivel, botón `Clear` y salto directo al archivo y línea exacta en `CodeEditorPanel` al hacer clic sobre un error de compilación de Roslyn.

### 4. CONTROLES PLAY / PAUSE / STEP / STOP E IMPORTADOR DE ASSETS (`Engine/Runtime/PlayModeManager.cs` + `Engine/UI/AssetImporter.cs`)
- **`PlayModeManager`:** Barra superior con botones **`Play`**, **`Pause`**, **`Step` (1 frame)** y **`Stop`**. Al pulsar `Play`, serializa un snapshot completo de la escena en memoria; al pulsar `Stop`, restaura exactamente el estado original anterior a la ejecución para que las pruebas en tiempo real jamás ensucien la escena editada.
- **`AssetImporter`:** Botón `"Importar Asset"` en el explorador de archivos usando diálogo nativo de Windows (`GetOpenFileName` vía P/Invoke sin dependencias externas pesadas) + soporte de arrastrar y soltar archivos a la ventana (`Raylib.IsFileDropped()`). Copia e indexa archivos `.glb`, `.gltf`, `.obj`, `.png`, `.jpg`, `.wav`, `.ogg` y `.mp3` en `Assets/`, permitiendo instanciar modelos 3D o asignar texturas/audios con un clic.
```

---

# TEXTO 4 DE 6: Gráficos Anime (Cel-Shading + Rim Light), Post-Procesado, Partículas 3D, Ruido Tileable y AudioSynth
*(Pega este bloque en el mismo chat cuando Claude termine el Texto 3)*

```text
Genial. Manteniendo las mismas reglas (archivos completos con su ruta exacta encima, sin placeholders `// TODO` y sin `.zip`), vamos con el **TURNO 4: RENDERIZADO ANIME PROFESIONAL, POST-PROCESADO, PARTÍCULAS 3D, RUIDO PROCEDURAL TILEABLE Y AUDIOSYNTH**:

### 1. RENDERIZADO ANIME PROFESIONAL Y OPTIMIZACIÓN (`Engine/Rendering/`)
- **Shader Cel-Shading de 3 Bandas + Rim Light (`CelShader.cs` + GLSL 330):**
  * Implementa un shader GLSL 330 real compatible con Raylib con iluminación toon cuantizada en **3 bandas suaves** (`smoothstep`: luz directa, medio tono y sombra estilizada con color configurable por material/escena en lugar de negro sucio).
  * Incluye **Rim Light (luz de borde)** Fresnel (`pow(1.0 - max(dot(N, V), 0.0), rimPower)`) con color e intensidad configurables por material.
- **Contorno Inverted Hull sin Grietas (`OutlineRenderer.cs`):**
  * Renderiza el contorno estilo anime mediante segunda pasada *inverted hull* (culling frontal, extruyendo vértices a lo largo de su normal en el vertex shader).
  * **Solución anti-grietas obligatoria:** Al procesar mallas con caras planas (cubos, prismas, piezas hard-surface), calcula y almacena **normales suaves promediadas por posición espacial de vértice** (`SmoothNormals`) para que la extrusión jamás abra grietas en las esquinas.
- **Atmósfera, Sombras y Agua:**
  * **Shadow Mapping Direccional:** Mapa de profundidad ortográfico desde la luz direccional principal proyectado suavemente sobre el shader cel-shading.
  * **Cielo Procedural (`ProceduralSky.cs`):** Cúpula atmosférica con gradiente dinámico de cenit, horizonte y disco solar, con presets instantáneos (`Day`, `Sunset`, `Night`) configurables por código y API (`sky_set`).
  * **Agua Estilizada (`WaterShader.cs`):** Superficie animada con ondas sinusoidales/ruido en vértices, gradiente de profundidad y espuma animada en crestas y bordes.
- **Post-Procesado y Partículas (`PostProcessPipeline.cs` + `ParticleSystem3D.cs`):**
  * **Post-Procesado:** Renderizado a `RenderTexture2D` con pase de **Bloom suave** (extracción de altas luces + blur separable) y **Tone Mapping ACES Filmic** activables por escena.
  * **Sistema de Partículas 3D (`ParticleSystem3D.cs`):** Emisores configurables (tasa de emisión, vida, velocidad inicial, gravedad, gradiente de color y escala en el tiempo, billboard) con comando HTTP/MCP `particle_spawn` para explosiones, chispas, humo y auras anime.
- **Optimización de Rendimiento:**
  * *Frustum Culling* por AABB contra los 6 planos extraídos de la cámara activa.
  * Soporte nativo de *Mesh Instancing* (`Raylib.DrawMeshInstanced`) para vegetación, rocas y props repetidos.

### 2. GENERADOR NATIVO DE TEXTURAS PROCEDURALES TILEABLE (`Engine/Procedural/TextureGen.cs`)
- Implementa algoritmos puros en C# deterministas (con semilla `seed`) de:
  * **Perlin Noise 2D/3D** (con variante **periódica / tileable sin costuras** para texturas repetibles), **Simplex Noise 2D**, **Voronoi / Cellular Noise** (`F1`, `F2`, `F2 - F1`) y **Fractal Brownian Motion (`FBM`)**.
- Expón métodos C# y comando HTTP/MCP `texture_generate` generando `Texture2D` en tiempo real y guardando `.png` opcional en `Assets/`:
  * Presets listos: `rock`, `wood`, `marble`, `clouds`, `water_caustics`, `bricks`, `grass_stylized`.
  * Conversor automático de cualquier heightmap procedural a **Normal Map** en espacio tangente.

### 3. SINTETIZADOR DE AUDIO PROCEDURAL (`Engine/Audio/AudioSynth.cs`)
- Implementa un sintetizador en C# puro que genera audio PCM de 16-bit / 44.1 kHz con cabecera WAV RIFF válida en memoria y opcionalmente en disco (`Assets/Audio/`), cargándolo nativamente con Raylib (`LoadWaveFromMemory` / `LoadSound`) sin depender de archivos externos.
- Incluye osciladores (`Sine`, `Square`, `Sawtooth`, `Triangle`, `WhiteNoise`, `PinkNoise`), envolvente `ADSR` (`Attack`, `Decay`, `Sustain`, `Release`), barrido de frecuencia (`frequencySlide`) y filtro paso bajo.
- Presets instantáneos por código y comando HTTP/MCP `audio_synth`: `jump`, `hit`, `explosion`, `coin`, `laser`, `footstep`, `powerup` y `ui_click`.
```

---

# TEXTO 5 DE 6: Mini-Forma Studio + Rig Universal de 18 Huesos + Cableado Final
*(Pega este bloque en el mismo chat cuando Claude termine el Texto 4)*

```text
Por último, manteniendo las mismas reglas (archivos completos con su ruta exacta encima, sin placeholders `// TODO` y sin `.zip`), vamos con el **TURNO 5: MINI-FORMA STUDIO, RIG UNIVERSAL DE 18 HUESOS E INTEGRACIÓN FINAL**:

### 1. MINI-FORMA STUDIO (`Engine/Modeling/MiniForma.cs`)
Reemplaza por completo cualquier apilador primitivo de cubos por un verdadero motor de modelado paramétrico en C#, exportable a `.glb` estándar vía **SharpGLTF** y renderizable directo en escena con Cel-Shading y contornos sin grietas.
- **Sintaxis Declarativa Forma-Pipe (Fluent API en C# + Parser MCP `forma_build`):**
  * Primitivas base: `box`, `sphere`, `cylinder`, `cone`, `torus`, `prism`.
  * Transformaciones: `move`, `rotate`, `scale`, `mirror` (con corte en el plano de simetría y soldadura automática de vértices en el eje).
  * Edición de malla: `bevel` (biselado real de aristas seleccionadas), `shell` (ahuecado con grosor interno/externo), `inset` y `extrude` de caras.
- **Operaciones Booleanas CSG Reales:**
  * Implementa `union`, `subtract` (`cut`) e `intersect` sobre mallas trianguladas con división de triángulos en intersección y limpieza de vértices degenerados, permitiendo tallar ventanas, arcos, ranuras y piezas hard-surface limpias.
- **Modelado Orgánico y Hard-Surface Avanzado:**
  * **`lathe`:** Revolución de perfiles 2D `(radio, altura)` alrededor de un eje con segmentos configurables y cierre de tapas.
  * **`sweep` por Splines:** Extrusión de secciones cerradas 2D a lo largo de curvas **Bezier** o **Catmull-Rom 3D** usando *Rotation-Minimizing Frames* (para evitar torsiones artificiales), con control de escala y torsión a lo largo del recorrido.
  * **Subdivisión Catmull-Clark con Crease Edges:** Suavizado iterativo de mallas respetando aristas marcadas como duras (`crease`) para combinar curvas orgánicas con bordes afilados.
- **Selectores Semánticos, Auto-UVs, Vertex AO y QuadView:**
  * **Selectores semánticos:** Selección automática de caras o aristas por orientación/región (`"top"`, `"bottom"`, `"front"`, `"back"`, `"left"`, `"right"`, `"sides"`, `"edges"`) para aplicar `extrude`, `inset`, `bevel` o materiales sin depender de índices numéricos.
  * **Auto-UVs:** Proyección UV automática (cilíndrica, a lo largo del recorrido del spline y triplanar) para mapear texturas procedurales o importadas sin estiramiento.
  * **Vertex Ambient Occlusion (Vertex AO) + Curvatura:** Cálculo automático de oclusión ambiental y curvatura horneados en colores de vértice para dar volumen inmediato incluso sin texturas.
  * **QuadView + Cotas (`forma_preview`):** Vista de inspección simultánea de 4 paneles (Perspectiva, Frontal, Superior, Lateral) con wireframe opcional y etiquetas de medidas reales en metros (`Width`, `Height`, `Depth`).

### 2. RIG UNIVERSAL DE 18 HUESOS Y ANIMACIÓN (`Engine/Modeling/UniversalRig18.cs` + `Engine/Gameplay/AnimatorRig18.cs`)
- **Esqueleto Estándar de 18 Huesos:**
  `1. Pelvis`, `2. Spine`, `3. Chest`, `4. Neck`, `5. Head`, `6. Shoulder_L`, `7. UpperArm_L`, `8. Forearm_L`, `9. Hand_L`, `10. Shoulder_R`, `11. UpperArm_R`, `12. Forearm_R`, `13. Hand_R`, `14. Thigh_L`, `15. Shin_L`, `16. Foot_L`, `17. Thigh_R`, `18. Shin_R` *(con extremo de pie derecho integrado en la cadena cinemática)*.
- **Geometría Articulada Limpia:** Construye torso, cabeza y extremidades mediante cápsulas suavizadas y **uniones esféricas redondeadas** en articulaciones (hombros, codos, rodillas, cadera) para que al animarse nunca aparezcan cortes bruscos ni huecos.
- **Proporciones, Skinning y Animación Procedural (`AnimatorRig18`):**
  * Presets de proporciones (`Anime`, `Chibi`, `Heroic`), skinning válido (`JOINTS_0`, `WEIGHTS_0`) y exportación `.glb` funcional con SharpGLTF.
  * Controlador `AnimatorRig18` con mezcla suave (*crossfade*) entre clips procedurales (`Idle`, `Walk`, `Run`, `Jump`, `Attack`) y soporte para acoplar armas, espadas o accesorios directamente a cualquier hueso (`AttachToBone("Hand_R", entity)`).

### 3. CABLEADO TOTAL Y VERIFICACIÓN DE COMPILACIÓN
- Entrega `Program.cs`, el enrutador HTTP actualizado y `onescript_mcp.py` con **todos** los endpoints y herramientas MCP de los Turnos 1 al 5 registrados, validados y documentados en `GET /commands` y `onescript_help`.
- Verifica que `OneScript.csproj` compile limpio con `dotnet build` sin errores ni dependencias faltantes.
```

---

# TEXTO 6 DE 6: La Quimera — ZeroScript T.S.A. v4.0 (4 Cabezas + Swarm / Swarm Ultra + Sub-Skills por Effort + SQLite FTS5 + Git Checkpoints + MCP)
*(Pega este bloque en un chat nuevo o tras terminar el Turno 5 para construir todo el sistema distribuido T.S.A. sobre ZeroScript)*

```text
Actúa como un Ingeniero Principal de Sistemas Distribuidos en Python (`asyncio`, `websockets`, `sqlite3`), Automatización Web (Chrome Extensions Manifest V3) y Protocolos MCP (`stdio` / HTTP).

================================================================================
¿QUÉ VAS A CONSTRUIR? (LEE ESTO PRIMERO PARA ENTENDER LA ARQUITECTURA COMPLETA)
================================================================================
Vas a construir **ZeroScript T.S.A. v4.0 ("La Quimera" — Three Steps Ahead)**: un sistema de orquestación multi-agente de producción continua a costo **$0 USD/mes** que conecta 4 modelos web gratuitos abiertos en Google Chrome (**DeepSeek, Qwen, Kimi y Gemini**) directamente dentro de una interfaz de chat grupal en la **CMD de Windows**, integrado con el bucle de ejecución de **ZeroScript**, memoria modular atómica (`.mem`), índice semántico local **SQLite FTS5**, **Git Checkpoints** automáticos, cascada de **Sub-Skills por nivel de esfuerzo (`effort`)** y ejecución de herramientas **MCP** (`onescript_mcp.py`, `blender-mcp`, `aseprite-mcp`, `bfxr2-mcp`).

- **CERO APIs DE PAGO:** No uses APIs comerciales ni pidas API Keys.
- **¿De dónde salen las respuestas?** El usuario deja abiertas pestañas normales en Google Chrome con sus cuentas gratuitas logueadas en:
  1. `https://chat.deepseek.com` (**DeepSeek** — Cirugía en C#, lógica pesada, `bfxr2-mcp` y auditoría implacable sin elogios).
  2. `https://chat.qwen.ai` (**Qwen / Qwen4-Max** — Shaders GLSL, UI/Web Dev agéntico, 1M tokens y respaldo de código).
  3. `https://www.kimi.com` / `https://kimi.moonshot.cn` (**Kimi K3.2 Flash** — Producción 3D/2D en `blender-mcp` y `aseprite-mcp`, estructuración y compresión `SESSION_DUMP.md`).
  4. `https://gemini.google.com` (**Gemini 4** — Visión global, auditoría visual con `[UPLOAD_IMAGE]`, lectura de repositorios completos y síntesis final).
- **¿Dónde ocurre la interacción?** Todo el debate, logs de compilación, comandos MCP y controles del usuario ocurren **100% dentro de la ventana de la CMD**. Chrome trabaja en segundo plano mediante una extensión Manifest V3 conectada por WebSocket (`ws://localhost:8765`).

Entrega el código COMPLETO, limpio y funcional de cada archivo en bloques de código separados con su ruta exacta encima (`### Archivo: ...`), sin placeholders (`// TODO`) ni métodos resumidos.

================================================================================
ARCHIVOS A ENTREGAR
================================================================================
1. `tsa_orchestrator.py`: Motor central en Python (`asyncio` + `websockets` + `sqlite3`) con interfaz de chat grupal en vivo en CMD (colores ANSI), input asíncrono no bloqueante (`asyncio.Queue`), modos **Relevo / Swarm / Swarm Ultra**, aduana linter de `.mem`, índice semántico **SQLite FTS5**, **Git Checkpoints**, gestor de **Sub-Skills por Effort** y cliente **MCP (`stdio` + auto-descubrimiento `tools/list`)**.
2. `selectors.json`: Configuración externa editable con selectores semánticos y CSS/XPath de respaldo para DeepSeek, Qwen, Kimi y Gemini (cuadro de entrada, botón enviar, acordeón *Thinking*, burbuja de respuesta, indicador de streaming, botón *Nuevo Chat* y frases de error/CAPTCHA).
3. `mcp_servers.json`: Registro configurable de servidores MCP locales (`onescript`, `blender`, `aseprite`, `bfxr2`) con auto-descubrimiento dinámico de herramientas (`tools/list`).
4. `memory/GLOBAL.mem`: Plantilla inicial (< 30 líneas) con reglas de disciplina, tonos técnicos por cabeza y estructura del proyecto.
5. `skills/` (Refactorización de carpeta `skills/` de Roblox Studio hacia sistema universal modular por Effort):
   - `skills/manifest.json` (mapeo de skills y sub-skills por nivel `low | medium | high | max`).
   - `skills/csharp_engine/` (`low.md`, `medium.md`, `high.md`, `max.md` — reglas de C# .NET 8, OneScript y BepInEx para mods como Muck).
   - `skills/shaders_ui/` (`low.md`, `medium.md`, `high.md`, `max.md` — GLSL 330, Cel-Shading e interfaces).
   - `skills/assets_3d_2d/` (`low.md`, `medium.md`, `high.md`, `max.md` — `blender-mcp`, `aseprite-mcp`, `bfxr2-mcp` y validación visual).
6. `extension/manifest.json`: Extensión Chrome Manifest V3 (`tabs`, `scripting`, `storage`, `alarms`, `clipboardWrite` y host permissions para DeepSeek, Qwen, Kimi y Gemini).
7. `extension/background.js`: Service Worker con Keep-Alive cada 20s, registro de múltiples instancias por IA (`deepseek#1`, `deepseek#2`, `qwen#1`, `gemini#1`, etc. para **Swarm Ultra**), apertura/cierre automático de pestañas en **Reseteo Táctico** y reconexión automática.
8. `extension/content.js`: Script inyectado en cada pestaña web con:
   - Auto-detección semántica de selectores (`role="textbox"`, `contenteditable`, `aria-label`) + fallback a `selectors.json` + reporte HTML mínimo si cambia el DOM para auto-reparación.
   - Conteo previo de burbujas para leer **únicamente la nueva respuesta**.
   - Simulación humana real de escritura (`focus()`, `execCommand('insertText')` / `InputEvent`) + jitter humano (`2–5s`) + envío por botón o `Enter`.
   - **Subida real de imágenes (`[UPLOAD_IMAGE]`):** Recibe una imagen en Base64 desde Python, la convierte a `File`/`Blob` en el navegador y dispara un `ClipboardEvent('paste')` / `DragEvent('drop')` sobre el cuadro de texto de Gemini, Qwen o Kimi para cerrar el bucle visual.
   - Despliegue automático del bloque *Thinking* y extracción separada de `[PENSAMIENTO]` y `[RESPUESTA]`.
9. `iniciar_tsa.bat` y `README.md`: Arranque automático en Windows (creando entorno/dependencias si faltan) e instrucciones de instalación de la extensión en Chrome.

================================================================================
REGLAS Y MECÁNICAS OBLIGATORIAS DE LA QUIMERA T.S.A. v4.0
================================================================================

### 1. TRES MODOS DE EJECUCIÓN EN LA CMD (`modo relevo | swarm | swarm ultra`)
- **`modo relevo` (Por defecto):** Flujo secuencial con crítica cruzada sin complacencia:
  1. **Kimi (Constructor / Assets):** Genera arquitectura inicial o assets 3D/2D.
  2. **DeepSeek (Auditor Implacable y Cirujano C#):** Tiene **prohibido elogiar**; responde estrictamente en `## QUÉ QUEDÓ BIEN` y `## QUÉ QUEDÓ MAL / BUGS`, y pica el código C# / audio.
  3. **Qwen (Especialista Shaders / UI / Refuerzo):** Refina lógica, shaders o interfaces.
  4. **Gemini (Visión Global y Síntesis):** Inspecciona capturas (`[UPLOAD_IMAGE]`), integra el resultado limpio y cierra con `listo, terminamos`.
- **`swarm` (Swarm Normal — Paralelismo 4x):** Dispara simultáneamente (`asyncio.gather`) subtareas especializadas sobre las 4 pestañas base (ej. DeepSeek escribe C#, Qwen escribe shader/UI, Kimi modela en Blender/Aseprite y Gemini sintetiza audio y prepara auditoría), consolidando los `.mem` al finalizar.
- **`swarm ultra` (Pool Multi-Instancia):** Habilita el balanceador de carga dinámico sobre múltiples pestañas abiertas de la misma familia (`deepseek#1`, `deepseek#2`, `qwen#1`, `qwen#2`, `kimi#1`, `gemini#1`, `gemini#2`), repartiendo archivos o módulos independientes en paralelo a máxima velocidad.

### 2. CASCADA DE SUB-SKILLS POR NIVEL DE ESFUERZO (`effort: low | medium | high | max`)
Refactoriza la carpeta `skills/` (que proviene de base Roblox Studio) eliminando código específico de Luau/Roblox y convirtiéndola en un motor jerárquico de capacidades progresivas:
- **`effort: low` (1–2 sub-skills):** Carga solo sintaxis directa y formato de salida. Inyecta orden de respuesta breve (< 150 palabras) sin bloque de razonamiento largo.
- **`effort: medium` (4–6 sub-skills):** Suma validación de esquemas, reglas de compilación del proyecto activo y actualización estricta de `.mem`.
- **`effort: high` (8–10 sub-skills):** Añade auditoría de arquitectura, optimización de rendimiento y detección de casos borde.
- **`effort: max` (Arsenal completo):** Desbloquea **todas** las sub-skills disponibles: pensamiento profundo activo, auditoría implacable sin elogios, consultas históricas a **SQLite FTS5**, verificación visual cruzada (`[UPLOAD_IMAGE]`) y auto-corrección en bucle cerrado.

### 3. MEMORIA ATÓMICA (`.mem`), TELEPATÍA CONTROLADA, SQLITE FTS5 Y RESETEO TÁCTICO
- **Archivos `.mem` con Aduana Linter:** `GLOBAL.mem` (< 30 líneas), `[MODULO].mem` (máx. 45 líneas; si una IA intenta escribir relleno, Python lo recorta o exige compresión antes de guardar) y `DEBUG.mem` (últimas 25 líneas de error real).
- **`LAST_THOUGHT.mem` (Efímero):** Sobrescrito en cada turno con un resumen técnico (máx. 12 líneas) del `[PENSAMIENTO]` del agente saliente e inyectado **únicamente al siguiente agente** (nunca se acumula en el historial).
- **Índice Semántico Local (`RAG_INDEX.db` con SQLite FTS5):** Indexa automáticamente firmas de clases, métodos, archivos modificados y decisiones de cada ronda. Las IAs pueden consultar `[SEARCH_MEM: "término"]` para recibir las 10 coincidencias más relevantes del pasado sin inflar su ventana.
- **Reseteo Táctico Automático de Chat (`SESSION_DUMP.md`):** Cuando una pestaña alcanza `18 turnos` (o detecta saturación/límite de mensajes), Python pide una compresión de emergencia en `SESSION_DUMP.md` (máx. 35 líneas), ordena a `background.js` abrir un chat nuevo de esa misma IA, pega todo el paquete de relevo (`GLOBAL.mem` + `[MODULO].mem` + `SESSION_DUMP.md`) y cierra la pestaña vieja para liberar RAM.

### 4. CONTRATO DE SALIDA, DESPACHADOR MCP, GIT CHECKPOINTS Y FAILOVER
- **Etiquetas parseables al cierre de cada turno:**
  * `[MCP_CALL: <servidor> | tool: <herramienta> | args: {<json>}]` -> Ejecuta la herramienta real en `onescript`, `blender`, `aseprite` o `bfxr2` e inyecta el resultado al siguiente turno.
  * `[UPLOAD_IMAGE: <ruta_png>]` -> Ordena a la extensión pegar esa imagen real en el chat de la siguiente IA para inspección visual.
  * `[BUILD_CHECK: <comando>]` -> Ejecuta `dotnet build` (u otro comando de compilación); si devuelve `exit 1`, vuelca el error en `DEBUG.mem` y activa auto-corrección.
  * `[ESTADO_MEM: <ARCHIVO.mem>]` y `[CAMBIO A: <IA> | CARGAR: <lista.mem>]`.
- **Git Checkpoints Automáticos:** Antes de aplicar ediciones de código en disco, `tsa_orchestrator.py` crea un commit silencioso en una rama `tsa-checkpoint`. Si una ronda rompe la compilación 2 veces seguidas, ejecuta `git reset --hard` al último checkpoint funcional (`exit 0`) y reintenta con otro enfoque.
- **Failover en Caliente y Regla de 3 Strikes:**
  * Ante `"The server is busy"`, `"Too many requests"`, `"Network error"`, CAPTCHA o timeout de `120s`, pone al worker en `cooldown` de `180s` y transfiere el mismo turno y `.mem` a otro worker disponible al instante.
  * Tras **3 strikes** sin progreso en un mismo `.mem`, detiene el bucle y empaqueta el contexto mínimo en `ESCALAR_OPUS.txt` listo para pasárselo a **Claude Opus 5.6**.

### 5. COMANDOS EN VIVO DENTRO DE LA CMD
- `estado`: Muestra workers conectados (`deepseek#1`, `qwen#1`, `kimi#1`, `gemini#1`...), turnos por pestaña, servidores MCP descubiertos y cooldowns.
- `modo [relevo|swarm|swarm ultra]`: Cambia la topología de ejecución en caliente.
- `effort [auto|low|medium|high|max]`: Fija el nivel de esfuerzo y cascada de sub-skills.
- `pausa` / `reanudar` / `stop` / `listo, terminamos`: Control de flujo inmediato.
- `pensamientos [on|off]`: Muestra u oculta `[PENSAMIENTO DE <IA>]: ...` en la CMD.
- `recargar [ia]`: Fuerza el **Reseteo Táctico** (`SESSION_DUMP.md` + pestaña fresca) de esa IA.
- `cambio a [ia] [instrucción opcional]`: Fuerza pase de turno manual.
- `guardar`: Exporta la sesión completa de la CMD a un `.md` con fecha y hora.
```

---

## PLANTILLA INICIAL DE REFERENCIA: `memory/GLOBAL.mem`
*(Guarda esta plantilla base para estrenar T.S.A. tanto en OneScript Engine como en tu primer proyecto de prueba, por ejemplo el mod de Muck)*

```text
# GLOBAL.mem — Contrato Maestro del Proyecto
- Proyecto: OneScript Engine v2.0 / Mod Muck (C# .NET / BepInEx)
- Arquitectura Base: Definida por Claude Opus 5.6 (No alterar firmas públicas sin contrato).
- Regla de Tono: Técnico, frío, directo al código y comandos MCP. Cero relleno ni elogios.
- Regla de Memoria: Actualizar únicamente el [MODULO].mem asignado (máx. 45 líneas).
- Verificación Obligatoria: Todo cambio en C# debe validarse con [BUILD_CHECK: dotnet build] antes de cerrar.
```
