# YetAnotherKeyStroker

Overlay de teclas para juegos de ritmo (FNF, Roblox) y streaming en Windows.
Captura global de teclado y mouse, contadores por tecla, KPS en ventana móvil y
tres motores de animación. Se dibuja transparente, por encima del juego, y en
modo click-through el mouse pasa al juego como si no existiera.

Stack: **C# .NET 8 + WPF**, P/Invoke puro (`user32`/`kernel32`). Sin paquetes NuGet.

---

## 1. Arquitectura

Tres hilos, cada uno con una responsabilidad y sin locks compartidos en el camino caliente:

```
                     ┌──────────────────────┐
   teclado/mouse ───▶│ Hook (WH_KEYBOARD_LL)│  hilo propio, prioridad Highest
                     │     WH_MOUSE_LL      │  filtra autorepeat + input inyectado
                     └──────────┬───────────┘
                                │ InputEventQueue (SPSC, sin allocations)
                     ┌──────────▼───────────┐
                     │  FrameClock          │  hilo propio, timeBeginPeriod(1) + spin
                     │  60/120/144/240 Hz   │  backpressure: descarta tick si hay uno en vuelo
                     └──────────┬───────────┘
                                │ Dispatcher.BeginInvoke(Render)
                     ┌──────────▼───────────┐
                     │  OverlayWindow (UI)  │  drena cola → avanza animadores →
                     │  KeyVisual × N       │  muta brushes/transforms en sitio
                     └──────────────────────┘
```

**Por qué el hook va en su propio hilo.** Windows desinstala un hook de bajo nivel
si el callback tarda más de ~1 s. Poniéndolo en un hilo dedicado con su propio
message loop, un pico de GC o de layout de WPF en el hilo de UI no puede retrasar
la entrega de teclas ni hacer que el sistema te expulse el hook.

**Por qué el hook es pasivo.** Siempre devuelve `CallNextHookEx`, así que nunca
"se traga" una pulsación ni añade latencia perceptible al juego.

**Por qué la cola es SPSC sin locks.** Un único productor (hilo del hook) y un
único consumidor (hilo de UI). No hay contención, no hay allocations por evento y
no hay posibilidad de bloquear el callback del hook.

**Por qué se descartan ticks en vez de acumularlos.** Si el hilo de UI va un frame
atrasado, encolar más trabajo solo empeora el retraso. `FrameClock` se queda con
un tick en vuelo como máximo; los demás se cuentan en `DroppedTicks`.

**Honestidad sobre los FPS.** WPF compone a la frecuencia del monitor, así que con
un panel de 60 Hz verás 60 fps aunque la simulación corra a 240. Lo que sí aporta
la simulación a tasa alta es que la física de la animación es correcta en el
tiempo y no hay aliasing (barras que "saltan") cuando se suelta muy rápido. Para
240 Hz reales de salida hace falta el camino Direct2D/D3D, que no está en esta
entrega.

**Independencia del FPS.** Todos los animadores avanzan por delta time
(`Advance(dt)` + `Compute()`), no por número de frames. Cambiar el cap no cambia
la velocidad aparente de la animación, solo su suavidad.

---

## 2. Árbol de archivos

```
KeyOverlay.sln
preset_dfjk.json                  ← preset listo para copiar en %APPDATA%
src/
  KeyOverlay.Core/                ← lógica pura, sin WPF (net8.0)
    Models/OverlayProfile.cs      ← perfil, animación, AppSettings, opciones JSON
    Input/VirtualKeys.cs          ← VK de Windows + nombres + parser
    Input/InputEventQueue.cs      ← cola SPSC lock-free
    Input/Win32InputHook.cs       ← WH_KEYBOARD_LL / WH_MOUSE_LL en hilo propio
    Input/HotkeyMatcher.cs        ← "Ctrl+Alt+R" (orden de teclas indiferente)
    Stats/KeyStats.cs             ← contadores, KPS ventana móvil, pico
    Animation/KeyAnimator.cs      ← los nueve motores de animación
    Animation/Rgba.cs             ← color independiente de UI
    Storage/ProfileStore.cs       ← persistencia atómica en %APPDATA%
    Storage/FactoryPresets.cs     ← presets + generador GameMode(n) de 1K a 12K

  KeyOverlay.App/                 ← UI WPF (net8.0-windows)
    App.xaml(.cs)                 ← arranque explícito, sin StartupUri; tema y paleta
    OverlayWindow.xaml(.cs)       ← overlay: HUD, teclas, menú contextual, drag, mover
    SettingsWindow.xaml(.cs)      ← panel de configuración en 3 pestañas
    Localization/Loc.cs           ← idioma en caliente (ES/EN), sin dependencias
    Localization/Strings.es.xaml  ← textos en español
    Localization/Strings.en.xaml  ← textos en inglés
    Diagnostics/ErrorLog.cs       ← traza en %APPDATA%\KeyOverlay\error.log
    Interop/NativeMethods.cs      ← WS_EX_TRANSPARENT / NOACTIVATE / TOPMOST
    Rendering/FrameClock.cs       ← reloj de frames de alta resolución
    Rendering/KeyVisual.cs        ← visual de una tecla (muta, no recrea)
    Rendering/ColorInterop.cs     ← Rgba ↔ WPF Color/Brush
    app.manifest                  ← asInvoker + PerMonitorV2

  README.md                       ← este documento
tests/
  KeyOverlay.Smoke/               ← pruebas de humo del core (consola)
```

---

## 3. Compilar y ejecutar

Requiere el **SDK de .NET 8** (no basta con el runtime).

```powershell
# Compilar
dotnet build src/KeyOverlay.App/KeyOverlay.App.csproj -c Release

# Ejecutar
.\src\KeyOverlay.App\bin\Release\net8.0-windows\KeyOverlay.exe
```

Si `dotnet` no está en el PATH pero el SDK se instaló por usuario:

```powershell
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" build src/KeyOverlay.App/KeyOverlay.App.csproj -c Release
```

Para una carpeta portable:

```powershell
dotnet publish src/KeyOverlay.App/KeyOverlay.App.csproj -c Release -r win-x64 --self-contained false
```

### Tests

```powershell
dotnet run --project tests/KeyOverlay.Smoke/KeyOverlay.Smoke.csproj -c Release
```

Sin framework ni NuGet: imprime una línea por aserción y devuelve código de salida
distinto de cero si algo falla, así que se puede colgar de un script de build.
Cubre cola SPSC (orden, descarte, `Drain` acotado), métricas (pares Down/Up,
autorepeat, KPS en ventana, caducidad, pico, reset), `VirtualKeys`, atajos en
cualquier orden, independencia del FPS en los animadores, parser de `Rgba` y
round-trip JSON de los perfiles.

Además, desde la entrega de configuración:

- **Modos de juego**: `GameMode(n)` genera exactamente n teclas para 1..12, recorta
  fuera de rango, no repite virtual-keys, coloca `Space` en la columna central de
  los modos impares y deja los colores espejados respecto al eje.
- **Escala**: `KeyScale` multiplica el tamaño de contenido sin escribir nada en los
  `KeyBinding` (subir y bajar varias veces no degrada las posiciones), se sanea a
  1.0 si vale 0 y se recorta a 4x; `Padding` se suma al contenido.
- **Canvas**: `CanvasWidth`/`CanvasHeight` fuerzan el tamaño y al ponerlos a `null`
  vuelve a ajustarse al contenido.
- **Migración**: un JSON de la versión anterior (sin escala, margen, canvas ni
  tipografía de HUD) carga con valores por defecto sanos, el round-trip conserva
  todos los campos nuevos y `ProfileStore` normaliza duplicados, colores vacíos,
  anchos negativos y escalas inválidas.

Total actual: **133 aserciones**.

> El test de migración usa una carpeta temporal propia y la borra al terminar; el
> resto no toca `%APPDATA%`.

> **No ejecutar como administrador.** Un proceso elevado no recibe la entrada de
> ventanas no elevadas (UIPI), así que el hook dejaría de ver el juego. El
> manifiesto fija `asInvoker` a propósito.

---

## 4. Uso

### Atajos globales

| Atajo | Acción |
|---|---|
| `Ctrl+Alt+R` | Reinicia contadores y KPS |
| `Ctrl+Alt+S` | Abre el panel de configuración (sale de click-through) |
| `Ctrl+Alt+C` | Alterna el click-through sin abrir nada |
| `Ctrl+Alt+E` | Alterna modo edición (solo si ya está fuera de click-through) |
| `Ctrl+Alt+M` | Entra o sale del modo mover ventana |
| `Ctrl+Alt+Q` | Cierra la aplicación |

Los atajos **no usan `RegisterHotKey`**: se detectan observando el flujo del hook.
Eso significa que la combinación sigue llegando al juego (no se la robamos) y que
funcionan aunque el juego esté en primer plano. El detector ignora el orden: vale
`Ctrl→Alt→R` o `R→Alt→Ctrl`.

Como consecuencia, si tu juego usa `Ctrl+Alt+S` para algo, cámbialo en el perfil
(`ResetHotkey`) o evita ese combo. Las pulsaciones con modificador de atajo no
cuentan para las estadísticas (`IgnoreHotkeyModifierKeys`).

### Modos

- **Click-through ON** (modo juego): `WS_EX_TRANSPARENT` + `WS_EX_NOACTIVATE`. El
  mouse atraviesa el overlay y la ventana nunca roba el foco al juego.
- **Click-through OFF**: la ventana recibe clics. Aquí puedes arrastrar teclas.
  Es el estado de fábrica: al arrancar por primera vez el overlay acepta clics para
  que puedas abrir el menú sin conocer ningún atajo.
- **Modo edición**: activa el arrastre de teclas con snap a 2 px. Las posiciones se
  guardan en el perfil al soltar.

### Banda de controles

Mientras el overlay está visible pero el ratón puede (o va a dejar de) llegar a él, el
overlay muestra una banda con los tres controles básicos. Aparece:

- en el **primer clic izquierdo** de la sesión, y
- cada vez que queda **activo el click-through**, incluido al salir del modo mover.

Se retira sola a los 4 segundos, y también al instante en cuanto pulsas una tecla
mapeada en el perfil: si ya estás jugando, el aviso sobra.

### Actualizaciones

Una sola consulta por sesión, en segundo plano y tras el primer frame:

- `UpdateChecker` (`KeyOverlay.Core/Updates/ReleaseInfo.cs`) parsea la respuesta de
  `https://api.github.com/repos/tacofresh/YetAnotherKeyStroker/releases/latest`,
  descarta el prefijo `v`, los sufijos `-beta`/`+build` y compara con la versión del
  ensamblado (`<Version>` del `.csproj`).
- `UpdateService` (App) hace la petición con un `HttpClient` de 8 s de timeout y
  `User-Agent` propio; GitHub responde 403 sin él. Cualquier fallo devuelve `null` y la
  app sigue como si no hubiera novedades.
- `UpdateWindow` enseña el changelog, ya convertido de Markdown a texto plano con
  `ToPlainText` (encabezados, viñetas y enlaces resueltos).

Al arrancar solo aparece un `MessageBox` escueto; la ventana con el changelog se abre
desde el menú. La versión descartada se guarda en `settings.json`
(`DismissedVersion`) y solo se avisa de versiones posteriores.

### Menú contextual

Con click-through **desactivado** (el estado de fábrica), un **clic izquierdo** sobre
el overlay abre el menú:

| Entrada | Qué hace |
|---|---|
| Configuración visual… | Abre el panel en la pestaña **Visual** |
| Tamaño de ventana… | Abre el panel en la pestaña **Tamaño** |
| Configuración de teclas… | Abre el panel en la pestaña **Teclas** |
| Modo de juego | Submenú con `1K`…`12K`, `DFJK`, `WASD` y `ZXNM` |
| Mover ventana | Entra en modo mover (igual que `Ctrl+Alt+M`) |
| Click-through / Modo edición / Mostrar métricas | Toggles directos (marcados con el estado actual) |
| Idioma | Submenú **Español** / **English**; el elegido se guarda al instante |
| Reiniciar contadores | Igual que `Ctrl+Alt+R` |
| Guardar perfil | Escribe el perfil actual en disco |
| Buscar actualizaciones… | Consulta GitHub y abre el changelog; cambia a *Actualización disponible (vX.Y.Z)…* si hay una nueva |
| Salir | Cierra la aplicación |

En modo click-through el sistema no entrega clics al overlay, así que el menú no se
puede abrir con el ratón: usa `Ctrl+Alt+C` para salir del click-through (o `Ctrl+Alt+S`
para abrir el panel directamente).

Al elegir un **modo de juego** se regenera el layout completo, pero se conservan la
escala, el margen y los ajustes visuales del perfil actual. Si había posiciones
arrastradas sin guardar, se pide confirmación antes de descartarlas.

### Idioma

La interfaz está en **español** e **inglés** y se cambia **en caliente**, sin reiniciar:

- En el **menú contextual** del overlay → **Idioma** → *Español* / *English*.
- En la **cabecera del panel de configuración**, a la derecha de *Click-through* y
  *Edición*, con el desplegable *Idioma*.

El idioma es una preferencia de la aplicación, no del perfil: se guarda al instante
en `settings.json` (campo `Language`, `"Spanish"` o `"English"`) aunque no pulses
*Guardar perfil*. Por omisión arranca en español.

La implementación no usa ninguna dependencia externa: dos diccionarios de recursos
WPF hermanos (`src/KeyOverlay.App/Localization/Strings.es.xaml` y `Strings.en.xaml`)
que se intercambian en `Application.Resources.MergedDictionaries` desde
`Localization/Loc.cs`. Todo lo que en XAML usa `{DynamicResource}`
se redibuja solo; lo que se escribe por código (pie de estado, etiquetas calculadas,
avisos) se refresca con el evento `Loc.Changed`.

Al añadir un texto nuevo hay que crear la clave en **ambos** archivos: si falta, la
interfaz muestra el nombre de la clave en lugar del texto.

### Panel de configuración

Tres pestañas, todas con previsualización en vivo sobre el overlay:

**Visual**

- Motor de animación: nueve opciones con parámetros propios y cap de FPS (60/120/144/240).
  - `ScrollingLane` — barra que crece al mantener y se desliza al soltar.
  - `PulseGlow` — flash con borde iluminado y decaimiento exponencial.
  - `ScalePopRipple` — rebote elástico de escala + onda expansiva.
  - `NeonEdge` — borde neón encendido con anillo que sale del contorno.
  - `ImpactShake` — hundimiento y vibración con amplitud decreciente.
  - `RippleFill` — relleno de color que sube desde la base al mantener.
  - `BeatFlash` — destello blanco seco y corto.
  - `LightSweep` — banda de luz que cruza la tecla.
  - `HeartbeatPulse` — latido doble mientras la tecla está mantenida.
- Opacidad del cuerpo de las teclas y radio de esquina global.
- Brillo: intensidad del halo (0–2) y decaimiento del flash.
- Rebote: amplitud y duración de la onda expansiva.
- Barra de mantenimiento: velocidad de crecimiento, de deslizamiento, alto máximo y
  desvanecido al soltar.
- Neón: duración y expansión del anillo.
- Impacto: amplitud y frecuencia de la sacudida.
- Relleno ascendente: tiempo en llenar y en vaciar.
- Destello: caída e intensidad del blanco.
- Barrido de luz: duración y ancho de la banda.
- Latido: periodo e intensidad.
- Tipografía: mostrar etiquetas / contadores / KPS, tamaños y colores de etiqueta y pie.
- HUD: mostrar HUD, columnas `TOTAL` y `PEAK`, color y opacidad de fondo.
- OBS: fondo chroma key sólido con color configurable.
- Entrada: capturar botones del mouse.

**Tamaño**

- Escala global con presets 100 / 125 / 150 / 200 / 300 % y slider de 25 a 400 %.
  Se aplica al dibujar, así que no degrada las posiciones guardadas.
- Margen interior del canvas (aire alrededor de las teclas).
- Tamaño del canvas: automático (ajustar al contenido) o ancho/alto manuales, con
  botón **Ajustar al contenido** para volver al modo automático.
- **Centrar el layout en el canvas** para normalizar posiciones tras mover teclas.

**Teclas**

- Botonera de modos de juego `1K`…`12K` con confirmación si hay cambios sin guardar.
- Lista de teclas del perfil y, por cada una: etiqueta visible, color, ancho, alto,
  posición X/Y y radio de esquina.
- **Añadir tecla (pulsa una)**: captura la siguiente tecla física y la añade al perfil.
  Mientras escucha, el overlay no cuenta ni anima esa pulsación. Si la tecla ya existe
  se avisa y se selecciona la existente en vez de duplicarla.
- **Desplegable con todo el teclado**, agrupado en letras, números, función (F1–F24),
  navegación, teclado numérico, modificadores, sistema, multimedia, navegador y botones
  del ratón. Sirve para las teclas raras que cuesta pulsar a mano.
- **Quitar tecla seleccionada** para dar de baja un binding sin editar el JSON.
- **Aplicar color a todas** y **Reiniciar contadores**.

---

## 5. Archivos de perfil

Se guardan en `%APPDATA%\KeyOverlay\profiles\<Nombre>.json` y las preferencias de
ventana en `%APPDATA%\KeyOverlay\settings.json`. La escritura es atómica
(archivo temporal + `File.Move` con overwrite), así que un corte a mitad de guardado
no deja un JSON truncado.

En el primer arranque se crean automáticamente los cinco presets de fábrica.

### `settings.json`

Preferencias que no pertenecen a ningún layout:

```json
{
  "ActiveProfile": "4K",
  "WindowLeft": 1399,
  "WindowTop": 616,
  "ClickThrough": false,
  "MetricsVisible": true,
  "Language": "Spanish"
}
```

`Language` acepta `"Spanish"` o `"English"` y, si falta o es nulo, se usa español.

### Registro de errores

La app escribe `%APPDATA%\KeyOverlay\error.log` cuando algo falla: excepciones de
la interfaz, del dominio de aplicación y de tareas del pool. Cada entrada lleva
fecha, origen (`UI`, `AppDomain`, `Task`) y la excepción completa con su pila:

```
==== 2026-12-23 21:14:05  [UI] ====
System.InvalidOperationException: ...
   at ...
```

- Un fallo de la interfaz muestra un diálogo escueto con la ruta del archivo; el
  detalle completo queda solo en el log.
- Si el archivo pasa de 512 KB se rota a `error.log.old` (se sobrescribe el
  anterior), así que nunca crece sin control.
- Registrar nunca lanza: si el log no se puede escribir, el fallo original sigue
  siendo el que se reporta.
- El archivo no se borra al arrancar. Si vas a reportar un problema, ábrelo después
  del fallo y copia la última entrada completa.

### `preset_dfjk.json`

El archivo `preset_dfjk.json` de la raíz es el preset DFJK tal como lo genera la
app. Para usarlo o versionarlo:

```powershell
Copy-Item preset_dfjk.json "$env:APPDATA\KeyOverlay\profiles\DFJK.json" -Force
```

### Formato

```json
{
  "Version": 1,
  "Name": "7K",
  "ResetHotkey": "Ctrl+Alt+R",
  "IgnoreHotkeyModifierKeys": true,
  "CaptureMouseButtons": true,
  "KeyScale": 1.0,
  "Padding": 0,
  "CanvasWidth": null,
  "CanvasHeight": null,
  "Keys": [
    { "VirtualKey": 68, "Label": "D", "Color": "#FF53D8FF",
      "X": 0, "Y": 0, "Width": 64, "Height": 72, "CornerRadius": 12 }
  ],
  "Animation": {
    "Mode": "ScrollingLane",
    "TargetFps": 120,
    "LaneGrowthSpeed": 260, "LaneMaxHeight": 96,
    "NeonRingDuration": 0.5, "NeonRingMaxScale": 0.55,
    "ShakeAmount": 4.5, "ShakeFrequency": 48,
    "FillRiseSeconds": 0.18, "FillFadeSeconds": 0.3,
    "FlashDuration": 0.09, "FlashStrength": 0.85,
    "SweepDuration": 0.38, "SweepWidth": 0.45,
    "HeartbeatPeriod": 0.85, "HeartbeatStrength": 1.0,
    "BackgroundOpacity": 0.34,
    "ShowLabels": true, "ShowCounters": true, "ShowKps": true,
    "ShowTotal": true, "ShowPeak": true,
    "KeyCornerRadius": 12,
    "LabelFontSize": 22, "LabelColor": "#FFFFFFFF",
    "FooterFontSize": 11, "FooterColor": "#DCFFFFFF",
    "HudBackgroundColor": "#CC0E1118", "HudOpacity": 1.0,
    "ChromaKeyEnabled": false, "ChromaKeyColor": "#FF00FF00"
  }
}
```

Notas:

- `VirtualKey` es un virtual-key de Windows (A=65, D=68, F=70, J=74, K=75, Space=32).
- Los botones de mouse usan códigos bajos: `0x01` izquierdo, `0x02` derecho,
  `0x04` central, `0x05` y `0x06` los laterales.
- `Color` es `#AARRGGBB`. `#FF53D8FF` = cian opaco.
- `Mode` se serializa como texto, no como número.
- Los `X`/`Y` son relativos al canvas de teclas, no a la pantalla.
- `KeyScale` multiplica todas las posiciones y tamaños **al dibujar**; los `X`/`Y`
  del JSON nunca se reescriben por cambiar la escala. Rango útil 0.25–4.0.
- `Padding` es aire alrededor de las teclas, en píxeles, dentro del canvas.
- `CanvasWidth` / `CanvasHeight` en `null` significan «ajustar al contenido».
  Con un número se fuerza ese tamaño (útil para dejar aire fijo para OBS).
- `KeyCornerRadius` global manda sobre el `CornerRadius` de cada tecla; `0`
  significa «usa el radio de la tecla» para no perder los presets redondeados.
- `HudBackgroundColor` acepta alfa en el propio color (`#CC…` = 80 % opaco) y
  `HudOpacity` lo escala además en tiempo de ejecución.
- `ChromaKeyEnabled` pinta un fondo sólido del color indicado y desactiva la
  transparencia real; sirve para escenas de OBS que no respetan
  *Allow Transparency*.
- Los perfiles guardados con una versión anterior cargan sin problema: los campos
  nuevos toman sus valores por defecto.

---

## 6. Usar con OBS

Hay dos formas de capturar el overlay. La primera es la recomendada porque da
transparencia real (bordes suaves, halos y esquinas redondeadas limpios); la
segunda es el plan B cuando la primera no funciona en tu equipo.

### Opción A — transparencia real (recomendada)

1. Añade una fuente **Window Capture** apuntando a `KeyOverlay`.
2. En las propiedades de la fuente, activa **Allow Transparency**. Sin esto OBS
   compone el fondo negro y verás un rectángulo opaco.
3. Coloca y escala la fuente sobre tu escena. El overlay ya está en `Topmost`,
   así que no tapa tus otras fuentes.

Si tu captura es **Game Capture**, la ventana del overlay no aparecerá: Game
Capture solo captura el proceso del juego. Usa Window Capture, o pon el juego en
ventana sin borde y captura el escritorio.

### Opción B — chroma key sólido

Útil cuando OBS no respeta *Allow Transparency* (drivers antiguos, captura por
hardware, algunos entornos virtuales) o cuando prefieres recortar por color.

1. En el panel, pestaña **Visual**, activa **Fondo chroma key sólido** y elige un
   color que no aparezca en tus teclas (verde `#FF00FF00` o magenta `#FFFF00FF`).
   Con el chroma activo el overlay deja de ser transparente y pinta un fondo
   sólido de ese color.
2. En OBS, sobre la fuente del overlay, añade el filtro **Chroma Key** y ajusta
   *Key Color* a ese mismo color (sube *Similarity* hasta que desaparezca por
   completo).
3. Las teclas conservan su opacidad y su halo; lo que se recorta es solo el fondo.

Nota: con el chroma activo, el borde exterior del canvas queda duro (sin
antialiasing hacia el fondo), así que en escenas con degradados puede notarse una
línea de 1 px. Para máxima calidad usa la opción A.

Recomendaciones de rendimiento para streaming:

- No subas el cap a 240 sin necesidad: con un canvas 1080p60, 120 Hz de simulación
  ya es indistinguible y ahorra CPU.
- Deja `BackgroundOpacity` bajo (0.2–0.4) para que las teclas se lean sobre
  cualquier escena sin tapar el juego.
- Si usas chroma, evita colores del propio juego en las teclas o el filtro
  recortará también parte de la tecla.

---

## 7. Cómo está resuelto el autorepeat y el input inyectado

Un `WH_KEYBOARD_LL` recibe un `WM_KEYDOWN` repetido mientras mantienes la tecla.
Si contaras cada uno, el KPS sería absurdo. La solución no usa el bit de estado
previo del driver (poco fiable): el hook mantiene un `HashSet<int>` de teclas
abajo. Un `Down` solo cuenta si la tecla **entra** en el set; un `Up` solo cuenta
si estaba. Como el set lo toca solo el hilo del hook, no hace falta ningún lock.

El input inyectado (`SendInput`, macros, teclados virtuales) se descarta con
`LLKHF_INJECTED` / `LLMHF_INJECTED`, así que no se cuentan pulsaciones que no son
físicas.

`ReleaseAllHeld()` no toca el set desde otro hilo: publica `WM_APP_RELEASE_ALL` al
message loop del hook, que emite los `Up` pendientes desde el hilo correcto. Se
llama al cambiar de perfil y al cerrar la app, para que no queden teclas
"encendidas".

---

## 8. Mejoras futuras

- **Salida Direct2D/D3D**: único camino para 240 Hz reales de composición.
- **Editor completo**: selector de atajo de reset en la UI e import/export de perfiles.
- **Exportar sesión a CSV** (timestamps por pulsación) para analizar patrones.
- **Heatmap** de teclas más usadas y gráfico de KPS en el tiempo.
- **Soporte de gamepad y MIDI** para juegos de ritmo con control.
- **Botón/tray icon** para modo edición sin atajos.
- **Vista previa en miniatura dentro del panel** para no tener que mirar el overlay.
