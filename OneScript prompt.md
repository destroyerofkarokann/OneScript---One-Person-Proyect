
TEXTO 1 DE 5: Puente Anti-Bucle (Gemini/DeepSeek), Visión Real y Control Total de Cámara

(Pega este junto con tu archivo OneScript - copia 4.zip)
text
Actúa como un Arquitecto Senior de Motores de Juegos 3D en C# (.NET 8, Raylib-cs, SharpGLTF, Roslyn) y Sistemas MCP.
Te adjunto el ZIP de mi proyecto **OneScript Engine**.

### REGLAS OBLIGATORIAS PARA TODA ESTA SESIÓN:
1. **AHORRO DE TOKENS:** Ignora por completo las carpetas heredadas/basura (`zeroscript-extension/`, `zeroscript_kit/`, `Legacy/`, `Engine/OneScript/`, `bin/`, `obj/`, `logs/` y los archivos `bridge.py` o `skills_manager.py`). Lee y trabaja EXCLUSIVAMENTE sobre `OneScript.csproj`, `Program.cs`, `onescript_mcp.py` y los archivos activos dentro de `Engine/`.
2. **ENTREGA LIMPIA:** No generes archivos `.zip` ni scripts empaquetadores. Entrega cada archivo modificado o nuevo en un bloque de código completo con su ruta exacta encima (`### Archivo: Engine/...`), sin placeholders (`// TODO`) ni métodos resumidos.
3. **COMPATIBILIDAD:** Respeta los paquetes NuGet ya declarados en `OneScript.csproj`.

### TAREA DE ESTE TURNO 1 (PUENTE HTTP/MCP ANTI-BUCLE Y CÁMARA API):
1. **Descubrimiento Inmediato (`GET /commands` y `onescript_help`):**
   - Implementa `GET /commands` en el servidor HTTP del motor y expón la herramienta `onescript_help` en `onescript_mcp.py` devolviendo el catálogo JSON completo de todos los comandos del motor con descripción, parámetros obligatorios/opcionales, tipos exactos y un `examplePayload` JSON listo para ejecutarse.
2. **Validación Estricta de Esquemas y Errores Accionables (`doNotRetrySamePayload`):**
   - Valida cada payload antes de ejecutarlo y captura los diagnósticos de compilación de Roslyn (`CSharpCompilation`) devolviendo archivo, línea, columna y mensaje exacto.
   - Si falta un campo, hay un error de tipo o falla Roslyn, devuelve siempre:
     `{ "ok": false, "errorCode": "INVALID_SCHEMA | ROSLYN_ERROR | ENTITY_NOT_FOUND", "message": "...", "expectedSchema": {...}, "examplePayload": {...}, "doNotRetrySamePayload": true }`.
   - En `onescript_mcp.py`, formatea este error para que DeepSeek o Gemini entiendan qué corregir y tengan prohibido reintentar el mismo payload.
3. **Visión Real Multimodal (`onescript_vision_check`):**
   - Actualiza la captura de viewport y `onescript_vision_check` para soportar `"includeBase64": true`, retornando la captura PNG de la escena en Base64 además de la ruta en disco.
4. **Control Total de Cámara vía API/MCP (`camera_set` y `camera_orbit`):**
   - Implementa `camera_set` (`position` `[x,y,z]`, `lookAt` `[x,y,z]`, `fov`, `mode`: `"orbital" | "free" | "follow" | "cutscene"`, `targetEntity`, `distance`, `offset`, `smoothSpeed`) y `camera_orbit` (`target` `[x,y,z]` o entidad, `yaw`, `pitch`, `distance`) para inspeccionar escenas desde cualquier ángulo.
Usa el código con precaución.

TEXTO 2 DE 5: Movimiento Relativo a Cámara, Física de Jugador y Cámara de Editor

(Pega este cuando Claude termine el Texto 1)
text
Excelente. Manteniendo las mismas reglas (archivos completos con su ruta exacta encima, sin placeholders y sin generar `.zip`), vamos con el **TURNO 2: MOVIMIENTO, FÍSICA Y CÁMARA DE EDITOR**:

1. **Corregir el Bug de Movimiento en Ejes Fijos (`Engine/Gameplay/CharacterMotor.cs`):**
   - Actualmente el personaje se mueve en ejes globales fijos X/Z sin importar hacia dónde apunta la cámara.
   - Reescribe `CharacterMotor` para que el jugador avance, retroceda y haga strafe en el plano XZ **100% relativo a la orientación horizontal de la cámara activa** (proyectando los vectores `Forward` y `Right` de la cámara sobre el plano `Y = 0` y normalizándolos).
   - **Rotación Suave:** Haz que el personaje rote suavemente (`Quaternion.Slerp` o interpolación angular más corta con `rotationSpeed` configurable) hacia la dirección en la que se mueve.
   - Incluye salto con gravedad configurable, detección de suelo (`isGrounded`), *coyote time* breve y colisiones AABB/cápsula limpias contra el escenario.
2. **Cámara de Editor Profesional (`Engine/Rendering/EditorCamera.cs`):**
   - Implementa navegación fluida estilo Blender/Unity en el viewport de edición:
     * Clic derecho mantenido + `WASD` para desplazamiento libre, `Q/E` para bajar/subir, `Shift` para acelerar.
     * Clic central (o `Alt` + clic izquierdo) para orbitar alrededor del pivote; `Shift` + clic central para paneo (*pan*); rueda del ratón para zoom suave; tecla `F` para enfocar suavemente la entidad seleccionada.
3. **UI Limpia según Plataforma (`Engine/UI/`):**
   - Oculta por completo los controles táctiles virtuales (joystick y botones en pantalla) cuando la configuración de plataforma esté en modo `PC` (valor por defecto), mostrándolos únicamente en modo `Mobile`.
Usa el código con precaución.

TEXTO 3 DE 5: Inspector 100% Interactivo, Visor/Editor de Código e Importador de Assets

(Pega este cuando Claude termine el Texto 2)
text
Perfecto. Ahora vamos con el **TURNO 3: EDITOR VISUAL REAL (`Engine/UI/`)**, entregando cada archivo completo con su ruta exacta encima y sin placeholders:

1. **Panel Inspector 100% Interactivo (`Engine/UI/InspectorPanel.cs`):**
   - Haz editables en tiempo real desde la interfaz todos los campos clave de la entidad seleccionada: `Name`, `Active` (checkbox), `Position` (X, Y, Z), `Rotation` (X, Y, Z en grados) y `Scale` (X, Y, Z).
   - Propiedades de Material y Renderizado: selector de `Color` (RGBA), selector de `ShadingMode` (`CelShading`, `Standard`, `Unlit`), toggle de `Outline` (activado/desactivado), `OutlineThickness`, `OutlineColor` y `RimIntensity`.
   - Propiedades específicas de Luz (intensidad, color, dirección/rango) y Cámara (`FOV`, modo).
   - Botón funcional **`+ Añadir Componente`** con menú desplegable para agregar `CharacterMotor`, `RigidBody/Collider`, `AudioSource`, `Light`, `AnimatorRig18` o un `CSharpScript` existente, además de poder quitar componentes.
2. **Visor y Editor de Código Integrado (`Engine/UI/CodeEditorPanel.cs`):**
   - Al hacer clic en cualquier archivo `.cs`, `.json` o `.glsl` dentro del explorador de archivos del proyecto, ábrelo en una pestaña central del editor (alternable con la vista 3D o acoplada).
   - Permite leer con números de línea, editar texto directamente dentro de OneScript Engine, crear nuevos scripts `.cs` y guardar cambios con `Ctrl+S` (disparando recompilación automática en caliente mediante Roslyn).
3. **Importador de Assets Externos (`Engine/UI/AssetImporter.cs`):**
   - Añade un botón visible `"Importar Asset"` en el explorador de archivos (usando diálogo nativo de Windows `GetOpenFileName` vía P/Invoke sin dependencias externas pesadas + soporte de arrastrar y soltar archivos a la ventana con `IsFileDropped()` de Raylib).
   - Copia los archivos seleccionados (`.glb`, `.gltf`, `.obj`, `.png`, `.jpg`, `.wav`, `.ogg`, `.mp3`) a la carpeta `Assets/` del proyecto activo, los registra en el índice de recursos y permite instanciarlos en escena o asignar texturas/audios con un clic.
Usa el código con precaución.

TEXTO 4 DE 5: Gráficos Anime (Cel-Shading + Rim Light), Ruido Procedural y AudioSynth

(Pega este cuando Claude termine el Texto 3)
text
Genial. Ahora vamos con el **TURNO 4: RENDERIZADO ANIME, TEXTURAS PROCEDURALES POR RUIDO Y AUDIO PROCEDURAL**, entregando cada archivo completo con su ruta exacta encima:

1. **Renderizado Anime Profesional y Optimización (`Engine/Rendering/`):**
   - **Shader Cel-Shading de 3 Bandas + Rim Light (`CelShader.cs` + GLSL 330):** Implementa un shader GLSL 330 compatible con Raylib con iluminación toon cuantizada en **3 bandas** suaves (`smoothstep`: luz directa, medio tono y sombra estilizada con color configurable) + **Rim Light** Fresnel configurable por material.
   - **Contorno Inverted Hull sin Grietas (`OutlineRenderer.cs`):** Renderizado de contorno *inverted hull* (extrusión en vertex shader con culling frontal) calculando **normales suaves promediadas por posición espacial de vértice** (`SmoothNormals`) al procesar la malla para que los bordes jamás se abran en esquinas duras o cubos.
   - **Atmósfera, Sombras y Agua:** Shadow Mapping direccional suave desde la luz principal, cielo procedural (`ProceduralSky.cs`) con gradiente dinámico (`Day`, `Sunset`, `Night`) y shader de agua estilizada (`WaterShader.cs`) con ondas animadas y espuma de borde.
   - **Optimización:** *Frustum Culling* por AABB contra los 6 planos de la cámara y soporte de *Mesh Instancing* (`DrawMeshInstanced`) para vegetación/props repetidos.
2. **Generador Nativo de Texturas Procedurales (`Engine/Procedural/TextureGen.cs`):**
   - Implementa algoritmos puros en C# deterministas (con semilla `seed`) de **Perlin Noise 2D/3D**, **Simplex Noise 2D**, **Voronoi / Cellular Noise** (F1, F2, F2-F1) y **Fractal Brownian Motion (`FBM`)**.
   - Expón métodos C# y comando HTTP/MCP `texture_generate` generando `Texture2D` en tiempo real y guardando `.png` opcional en `Assets/`: presets `rock`, `wood`, `marble`, `clouds`, `water_caustics`, `bricks`, `grass_stylized` y conversor automático a **Normal Map**.
3. **Sintetizador de Audio Procedural (`Engine/Audio/AudioSynth.cs`):**
   - Sintetizador en C# puro generando audio PCM 16-bit / 44.1 kHz con cabecera WAV RIFF válida en memoria/disco para Raylib (`LoadWaveFromMemory` / `LoadSound`) sin archivos externos.
   - Osciladores (`Sine`, `Square`, `Sawtooth`, `Triangle`, `WhiteNoise`, `PinkNoise`), envolvente `ADSR`, barrido de frecuencia (`frequencySlide`), filtro paso bajo y presets listos vía código y HTTP/MCP (`audio_synth`): `jump`, `hit`, `explosion`, `coin`, `laser`, `footstep`, `powerup` y `ui_click`.
Usa el código con precaución.

TEXTO 5 DE 5: Mini-Forma Studio + Rig Universal de 18 Huesos + Cableado Final

(Pega este cuando Claude termine el Texto 4)
text
Por último, vamos con el **TURNO 5: MINI-FORMA STUDIO, RIG UNIVERSAL DE 18 HUESOS E INTEGRACIÓN FINAL**, entregando cada archivo completo con su ruta exacta encima:

1. **Mini-Forma Studio (`Engine/Modeling/MiniForma.cs`):**
   - Reemplaza por completo el antiguo apilador primitivo de bloques por un motor real de modelado paramétrico exportable a `.glb` vía SharpGLTF y renderizable directo en escena con Cel-Shading y contornos sin grietas.
   - **Sintaxis Declarativa Forma-Pipe (Fluent API en C# + Parser MCP `forma_build`):**
     * Primitivas: `box`, `sphere`, `cylinder`, `cone`, `torus`, `prism`.
     * Transformaciones: `move`, `rotate`, `scale`, `mirror` (con corte en plano de simetría y soldadura automática de vértices centrales).
     * Edición de malla: `bevel` (biselado real de aristas seleccionadas), `shell` (ahvecado con grosor), `inset` y `extrude` de caras.
   - **Operaciones Booleanas CSG Reales:** `union`, `subtract` (`cut`) e `intersect` sobre mallas trianguladas con división en intersección y limpieza de vértices degenerados.
   - **Modelado Orgánico y Hard-Surface Avanzado:**
     * **`lathe`:** Revolución de perfiles 2D `(radio, altura)` alrededor de un eje con cierre de tapas.
     * **`sweep` por Splines:** Extrusión de secciones 2D a lo largo de curvas **Bezier** o **Catmull-Rom 3D** usando *Rotation-Minimizing Frames* con control de escala y torsión.
     * **Subdivisión Catmull-Clark con Crease Edges:** Suavizado iterativo respetando aristas marcadas como duras (`crease`).
   - **Selectores Semánticos, Auto-UVs, Vertex AO y QuadView:**
     * **Selectores semánticos:** `"top"`, `"bottom"`, `"front"`, `"back"`, `"left"`, `"right"`, `"sides"`, `"edges"`.
     * **Auto-UVs:** Proyección UV automática (cilíndrica, spline y triplanar).
     * **Vertex Ambient Occlusion (Vertex AO) + Curvatura** horneados en colores de vértice.
     * **QuadView + Cotas (`forma_preview`):** Vista simultánea de 4 paneles (Perspectiva, Frontal, Superior, Lateral) con wireframe opcional y etiquetas de medidas reales en metros (`Width`, `Height`, `Depth`).
2. **Rig Universal de 18 Huesos (`Engine/Modeling/UniversalRig18.cs`):**
   - Generador paramétrico de personajes articulados con jerarquía estándar de **18 huesos** (`Pelvis`, `Spine`, `Chest`, `Neck`, `Head`, `Shoulder_L`, `UpperArm_L`, `Forearm_L`, `Hand_L`, `Shoulder_R`, `UpperArm_R`, `Forearm_R`, `Hand_R`, `Thigh_L`, `Shin_L`, `Foot_L`, `Thigh_R`, `Shin_R` con pies integrados en cadena).
   - Geometría con cápsulas suavizadas y **uniones esféricas redondeadas** en articulaciones para evitar cortes feos al animar, presets de proporciones (`Anime`, `Chibi`, `Heroic`), skinning válido (`JOINTS_0`, `WEIGHTS_0`), animaciones procedurales (`Idle`, `Walk`, `Run`, `Jump`, `Attack`) y exportación `.glb` con SharpGLTF.
3. **Cableado Completo y Verificación:**
   - Entrega `Program.cs`, el enrutador HTTP actualizado y `onescript_mcp.py` con **todos** los comandos de los Turnos 1 a 5 registrados y documentados en `GET /commands` y `onescript_help`, verificando que `OneScript.csproj` compile sin errores con `dotnet build`.

TEXTO 6 DE 6: ZeroScript AI Group Chat (Orquestador Multi-IA en CMD + Extensión Chrome)

(Pega este como paso final o en un proyecto aparte para conectar Gemini, DeepSeek y Kimi en tu CMD)
text
Actúa como un Ingeniero Senior de Automatización Web (Chrome Extensions Manifest V3) y Python (`asyncio` + `websockets`).

### ¿QUÉ VAS A CONSTRUIR? (LEE ESTO PRIMERO PARA NO DESVIARTE)
Vas a construir **ZeroScript AI Group Chat**: un chat grupal entre **Gemini, DeepSeek y Kimi** que ocurre **100% DENTRO DE LA VENTANA DE LA CMD (Terminal de Windows)** del usuario.
- **NO uses APIs de pago ni pidas API Keys.**
- **¿De dónde salen las respuestas?** El usuario deja abiertas 3 pestañas normales en Google Chrome con sus cuentas gratuitas ya iniciadas (`https://gemini.google.com`, `https://chat.deepseek.com` y `https://www.kimi.com` / `https://kimi.moonshot.cn`).
- **¿Cómo se conectan?** Una extensión de Chrome (Manifest V3) actúa como puente invisible en esas 3 pestañas: recibe texto desde la CMD vía WebSocket, lo escribe en el cuadro de chat de la página web, presiona Enter, lee en tiempo real el pensamiento y la respuesta que van apareciendo en el DOM de la página y los envía de vuelta a la CMD.
- **¿Dónde interactúa el usuario?** El usuario **nunca tiene que mirar ni tocar las pestañas de Chrome**; él lee todo el debate en colores dentro de su CMD y escribe sus mensajes y comandos directamente en la CMD.

Entrega el código COMPLETO, limpio y funcional de cada archivo en bloques de código separados con su ruta exacta encima, sin placeholders ni "// TODO".

### ARCHIVOS A ENTREGAR
1. `orchestrator.py`: Servidor WebSocket local (`ws://localhost:8765`) + Interfaz de chat grupal en tiempo real dentro de la CMD con colores ANSI (`colorama` o secuencias ANSI nativas de Windows) e input asíncrono no bloqueante (usando `aioconsole` o hilo dedicado con `asyncio.Queue`).
2. `selectors.json`: Configuración externa editable con los selectores CSS/XPath de caja de texto, botón enviar, bloque de pensamiento, burbuja de respuesta, indicador de "generando" y frases de error para Gemini, DeepSeek y Kimi.
3. `extension/manifest.json`: Extensión Chrome Manifest V3 (`tabs`, `scripting`, `storage`, `alarms` y permisos para las URLs de Gemini, DeepSeek y Kimi).
4. `extension/background.js`: Service Worker con alarma Keep-Alive cada 20s (para evitar que Chrome suspenda el WebSocket), detección automática de qué pestaña abierta corresponde a Gemini, DeepSeek y Kimi, reconexión automática si el servidor Python se reinicia y enrutamiento de mensajes.
5. `extension/content.js`: Script inyectado en cada pestaña web que:
   - Cuenta cuántas burbujas de respuesta existen antes de enviar para leer **únicamente la nueva respuesta** sin mezclarse con mensajes anteriores.
   - Simula escritura humana real (`focus()`, `execCommand('insertText')` / actualización de `value` o `contenteditable` + disparo de `InputEvent` + clic en botón enviar o tecla `Enter` con pequeño delay) para que React/Angular en Gemini, DeepSeek y Kimi habiliten el envío incluso con textos largos o saltos de línea.
   - Observa el DOM con `MutationObserver` + polling de respaldo hasta que la IA termina de generar (detectando cuando desaparece el botón de "Stop" y el texto deja de cambiar durante 1.5s).
   - Extrae por separado el bloque de razonamiento interno (`[PENSAMIENTO]`) y la respuesta final (`[RESPUESTA]`).
6. `iniciar_chat.bat` y `README.md`: Script de arranque rápido en Windows (instalando dependencias si faltan) e instrucciones claras para cargar la extensión descomprimida en Chrome.

### REGLAS OBLIGATORIAS DEL SISTEMA

1. **FORMATO DE SALIDA EN LA CMD Y FILTRO DE MEMORIA:**
   - En la CMD, cada intervención se imprime con este formato exacto y colores distintos:
     * `[PENSAMIENTO DE KIMI]: ...` (en gris tenue — visible si `pensamientos` está en `on`).
     * `[KIMI]: ...` (en color brillante: Cian para Kimi, Verde para Gemini, Azul/Morado para DeepSeek).
   - **Regla de contexto limpio:** Cuando el orquestador le pasa lo que dijo una IA a la siguiente IA, **NUNCA envía `[PENSAMIENTO DE ...]`**, únicamente envía `[NOMBRE_IA]: <respuesta final>` para no saturar la memoria de las pestañas web.

2. **FLUJO DE CRÍTICA CRUZADA (SIN COMPLACENCIA):**
   Cada vez que el usuario escribe un tema o tarea en la CMD, se inicia una ronda automática de 3 pasos entre las pestañas abiertas:
   - **Paso 1 — KIMI (El Constructor):** Recibe la tarea del usuario y genera la propuesta o código completo sin recortes.
   - **Paso 2 — DEEPSEEK (El Auditor Implacable):** Recibe `[KIMI]: <respuesta>`. Tiene **prohibido elogiar**; debe responder estrictamente en dos bloques: `## QUÉ QUEDÓ BIEN` y `## QUÉ QUEDÓ MAL / ERRORES`.
   - **Paso 3 — GEMINI (El Sintetizador):** Recibe la propuesta de Kimi + la auditoría de DeepSeek, aplica las correcciones exactas, entrega el resultado final limpio en la CMD y cierra con la frase exacta `listo, terminamos`.

3. **RELEVO AUTOMÁTICO ANTE "SERVER IS BUSY" O TIMEOUT (FAILOVER):**
   - Si una página web muestra `"The server is busy. Please try again later."`, `"Too many requests"`, `"Network error"`, `"Something went wrong"`, o tarda más de `120 segundos` sin responder:
     1. `content.js` / `orchestrator.py` detecta el fallo al instante.
     2. La CMD imprime en rojo/amarillo: `⚠️ [IA_FALLIDA] ocupada/caída -> Transfiriendo su trabajo a [SIGUIENTE_IA_LIBRE]...`
     3. Pone a la IA caída en `cooldown` por `180 segundos` y le envía automáticamente exactamente el mismo prompt y rol a una de las otras IAs disponibles para que el chat grupal en la CMD **nunca se detenga ni pierda el turno**.

4. **COMANDOS EN VIVO DENTRO DE LA CMD:**
   Mientras las IAs platican y trabajan, el usuario puede escribir en cualquier momento en la CMD:
   - `estado`: Muestra qué pestañas de IA están conectadas, libres o en cooldown.
   - `pausa` / `reanudar`: Detiene o reanuda el avance automático entre turnos.
   - `pensamientos on` / `pensamientos off`: Activa o desactiva la impresión en vivo de los bloques `[PENSAMIENTO DE ...]`.
   - `cambio a [kimi|deepseek|gemini] [instrucción opcional]`: Toma el último mensaje y le pasa el turno inmediatamente a la IA elegida.
   - `listo, terminamos` o `stop`: Detiene la ronda inmediatamente.
   - `guardar`: Exporta toda la sesión del chat grupal de la CMD a un archivo `.md` con fecha y hora.
   - Límite de seguridad configurable de máximo `4 turnos` por ronda automática (o corte inmediato cuando una IA escribe `listo, terminamos`).