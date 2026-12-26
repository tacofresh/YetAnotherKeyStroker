# YetAnotherKeyStroker

Overlay de teclado en tiempo real para **juegos de ritmo y streaming** en Windows.
Muestra las teclas que pulsas con animaciones fluidas, contadores por tecla y métricas
de KPS, y se captura limpiamente en OBS con transparencia real por píxel.

Hecho en **C# / .NET 8 + WPF**, con P/Invoke puro y **sin ninguna dependencia externa**:
nada de NuGet, nada de frameworks de UI de terceros.

<div align="center">

<a href="https://github.com/tacofresh/YetAnotherKeyStroker/releases/latest">
<img src="docs/banner-repo.png" width="100%" alt="YetAnotherKeyStroker — overlay de teclado para juegos de ritmo y streaming">
</a>

</div>

[![Descargar](https://img.shields.io/badge/descargar-%C3%BAltima%20versi%C3%B3n-brightgreen?style=for-the-badge&logo=windows&logoColor=white)](https://github.com/tacofresh/YetAnotherKeyStroker/releases/latest)
[![Licencia MIT](https://img.shields.io/badge/licencia-MIT-blue?style=for-the-badge)](LICENSE)
[![.NET 8](https://img.shields.io/badge/.NET-8.0-512BD4?style=for-the-badge&logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/download/dotnet/8.0)

<div align="center">

![Vista previa del overlay](docs/preview.png)

</div>

## Descargar

Ve a la [última release](https://github.com/tacofresh/YetAnotherKeyStroker/releases/latest) y baja el paquete que te corresponda:

| Archivo | Tamaño | Para quién |
|---|---|---|
| `YetAnotherKeyStroker-v2.0.0-win-x64.zip` | ~350 KB | Ya tienes el [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) instalado |
| `YetAnotherKeyStroker-v2.0.0-win-x64-selfcontained.zip` | ~58 MB | No quieres instalar nada: lleva el runtime dentro |

Requiere **Windows 10 u 11 de 64 bits**. Descomprime y ejecuta `KeyOverlay.exe` (el nombre del archivo se mantiene para no romper tus accesos directos); cada ZIP incluye un `LEEME.txt` con los primeros pasos.

### Aviso de SmartScreen

El ejecutable **no está firmado digitalmente**, así que Windows puede mostrar *«Windows protegió tu PC»*. Es lo normal en un binario nuevo sin reputación acumulada, no significa que tenga un virus.

Para abrirlo: **Más información → Ejecutar de todas formas**. Si prefieres no fiarte de un binario ajeno, compila el proyecto desde el código fuente con las instrucciones de abajo: un ejecutable compilado por ti no lleva la marca de Internet y no muestra ningún aviso.

## Qué hace

- **Captura global** de teclado y ratón mediante hooks de bajo nivel (`WH_KEYBOARD_LL`,
  `WH_MOUSE_LL`) en un hilo dedicado. Funciona aunque el juego esté en primer plano.
- **Contadores y métricas**: pulsaciones totales, KPS en ventana móvil, pico de KPS y
  contador/KPS individual por tecla.
- **Nueve motores de animación** independientes del FPS (cap configurable 60/120/144/240):
  barra de mantenimiento, pulso y brillo, rebote y onda, borde neón, impacto, relleno
  ascendente, destello, barrido de luz y latido.
- **Modos de juego de 1K a 12K** con un clic, más presets DFJK, WASD y ZXNM.
- **Click-through real**: el ratón atraviesa el overlay y la ventana nunca roba el foco
  al juego. Arranca **desactivado** para que puedas hacer clic y configurarlo, y se
  alterna con `Ctrl+Alt+C` o desde el menú.
- **Listo para OBS**: transparencia real con `AllowsTransparency`, o fondo chroma key
  sólido configurable si prefieres ese flujo.
- **Panel de configuración** en cuatro pestañas (Visual, Combo, Tamaño, Teclas) con
  previsualización en vivo, escala global, tamaño de canvas automático o manual,
  arrastre de teclas directo sobre el overlay y **alta de teclas** desde el propio
  panel: un botón que captura la siguiente tecla física o un desplegable con todo el
  teclado agrupado, incluidas flechas, F13–F24, numpad, multimedia y la tecla Menú.
- **Apariencia configurable**: selector de color HSV, marco y animación por tecla,
  cuatro estilos para la barra de métricas (clásica, minimal, neón y píldora), su
  alineación (izquierda, centro o derecha), tipografía propia en cuatro grupos y un
  visualizador de notas al pulsar (cinco estilos, con notas largas que dejan estela).
- **HUD de combo para juegos de ritmo**: puente con **Friday Night Funkin'** (Psych
  Engine, V-Slice y Codename) que lee el combo y las estadísticas de la partida y las
  dibuja con animaciones por partes e instalación asistida desde el panel.
- **Perfiles en JSON** en `%APPDATA%\KeyOverlay\profiles\`, editables a mano y con
  escritura atómica (un corte a mitad de guardado no corrompe el archivo).
- **Interfaz en español e inglés**, con cambio en caliente sin reiniciar.

## Motores de animación

| Motor | Nombre técnico | Qué hace |
|---|---|---|
| Barra de mantenimiento | `ScrollingLane` | Barra que crece mientras mantienes la tecla y se desliza |
| Pulso y brillo | `PulseGlow` | Halo que se enciende y decae |
| Rebote y onda | `ScalePopRipple` | Rebote de escala con onda expansiva |
| Neón | `NeonEdge` | Anillo que recorre el borde de la tecla |
| Impacto | `ImpactShake` | Sacudida y vibración al pulsar |
| Relleno ascendente | `RippleFill` | Relleno que sube desde la base |
| Destello | `BeatFlash` | Flash blanco tipo beat |
| Barrido de luz | `LightSweep` | Banda de luz que cruza la tecla |
| Latido | `HeartbeatPulse` | Latido con envolvente de doble pulso |

Todos usan envolventes exponenciales o gaussianas en función del tiempo, no del número
de frames, así que se ven igual a 60, 144 o 240 fps.

## Atajos globales

| Atajo | Acción |
|---|---|
| `Ctrl+Alt+S` | Abrir el panel de configuración |
| `Ctrl+Alt+C` | Alternar el click-through |
| `Ctrl+Alt+E` | Alternar modo edición |
| `Ctrl+Alt+M` | Mover la ventana del overlay |
| `Ctrl+Alt+R` | Reiniciar contadores y KPS |
| `Ctrl+Alt+Q` | Salir |

Los atajos no usan `RegisterHotKey`: se detectan observando el flujo del hook, así que
la combinación **sigue llegando al juego**.

## Actualizaciones

El programa consulta el último release de este repositorio **una vez al arrancar**. Si
hay una versión más nueva, muestra un aviso con el número de versión y la ruta al menú.
Desde el menú contextual, **Buscar actualizaciones…** abre el changelog completo con dos
botones:

- **Actualizar ahora**: abre la descarga del paquete correspondiente.
- **Ver en GitHub**: abre la página del release en el navegador.

La comprobación no envía nada del equipo: solo una petición `GET` al release público y
sin token. No se repite durante la sesión y no hay sondeos periódicos. Si la descartas,
no vuelve a avisar de esa versión, pero sí de las siguientes.

La actualización se instala a mano: descomprimes el ZIP y sustituyes tu `KeyOverlay.exe`
(o la carpeta entera). Los perfiles de `%APPDATA%\KeyOverlay\` se conservan.

## Requisitos

- Windows 10 u 11 (x64)
- Para ejecutar: **runtime de .NET 8 Desktop**
- Para compilar: **SDK de .NET 8**

## Compilar y ejecutar

```powershell
dotnet build src/KeyOverlay.App/KeyOverlay.App.csproj -c Release
.\src\KeyOverlay.App\bin\Release\net8.0-windows\KeyOverlay.exe
```

Pruebas de humo del core (sin framework de tests, solo un ejecutable):

```powershell
dotnet run --project tests/KeyOverlay.Smoke/KeyOverlay.Smoke.csproj -c Release
```

## Documentación

- [`src/README.md`](src/README.md) — arquitectura, formato de los perfiles JSON, ajustes
  de OBS, sistema de idioma y registro de errores.

## Notas

- El overlay descarta el input inyectado (`LLKHF_INJECTED`), así que las pruebas de
  captura y arrastre son manuales.
- WPF compone a la frecuencia del monitor: 240 fps de simulación no equivalen a
  240 frames visibles.
- Los errores inesperados se registran en `%APPDATA%\KeyOverlay\error.log`.

## Licencia

MIT — ver [LICENSE](LICENSE).
