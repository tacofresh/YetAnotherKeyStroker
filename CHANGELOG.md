# Changelog

Formato basado en [Keep a Changelog](https://keepachangelog.com/es-ES/1.1.0/)
y versionado [SemVer](https://semver.org/lang/es/).

## [1.0.2] — 2026-12-24

### Añadido

- **Alta de teclas desde el panel**: la pestaña *Teclas* incorpora el botón **Añadir tecla
  (pulsa una)**, que escucha la siguiente tecla física y la añade al perfil; mientras
  escucha, el overlay no cuenta ni anima esa pulsación. Como alternativa hay un
  desplegable con **todo el teclado agrupado** (letras, números, función, navegación,
  teclado numérico, modificadores, sistema, multimedia, navegador y botones del ratón).
- **Botón Quitar tecla**: elimina de la lista la tecla seleccionada sin tener que editar
  el JSON del perfil.
- Si la tecla que intentas añadir ya está en el perfil, se avisa y se selecciona la
  existente en lugar de crear un duplicado.

### Corregido

- Se reconocen todas las teclas del teclado: además de las flechas, home/end, funciones y
  numpad que ya existían, ahora tienen nombre propio `Clear`, `Kana`, la tecla **Menú**,
  volumen (`Mute`, `Vol Up`, `Vol Down`), control multimedia (`Media Play`, `Media Next`,
  `Media Prev`, `Media Stop`), navegador (`Browser Back`, `Browser Forward`, `Browser
  Refresh`, …) y las teclas de idioma/IME.
- **La tecla nueva ya no aparece descolocada**: se añadía al borde derecho global, así
  que en un perfil tipo DFJK la quinta tecla salía lejos de la fila y el overlay la
  pintaba en un orden distinto al de la lista (`DFKJ` en vez de `DFJK`). Ahora se coloca
  junto a la fila superior con el mismo hueco que las demás y la lista del panel se
  ordena por posición (arriba-abajo y luego izquierda-derecha), de modo que panel y
  overlay coinciden siempre.
- **Perfil sin teclas**: al borrar todas las teclas, el overlay se quedaba con los
  visuales antiguos en pantalla (una tecla fantasma) porque solo se reconstruía cuando
  cambiaba el *número* de teclas. Ahora se compara el conjunto real y, si no hay
  ninguna, se oculta el canvas: quedan solo TOTAL, KPS y PEAK, con el ancho y el alto
  justos y sitio reservado para la barra de *mover ventana*.
- **El panel de configuración sube al frente**: si ya estaba abierto detrás del overlay
  (que es `Topmost`), el clic en el menú contextual no lo traía adelante. Ahora se
  restaura si estaba minimizado y se fuerza el orden Z.

### Cambiado

- Los nombres desconocidos (`VK 0xXX`) se pueden volver a leer al parsear, así que un
  perfil antiguo con teclas sin nombre sigue siendo editable desde el panel.
- Los paquetes de descarga pasan a llamarse `YetAnotherKeyStroker-vX.Y.Z-*.zip`, igual
  que el programa, en lugar de `KeyOverlay-*`.

## [1.0.1] — 2026-12-24

### Añadido

- **Comprobador de actualizaciones**: al arrancar se consulta el último release de
  GitHub y, si hay una versión más nueva, aparece un aviso con la versión y la ruta
  al menú. Desde *Buscar actualizaciones…* se abre una ventana con el changelog
  completo y dos botones: **Actualizar ahora** (descarga el paquete) y **Ver en
  GitHub**. Una versión descartada no vuelve a avisar, pero sí cualquier posterior.
- **Atajo `Ctrl+Alt+C`** para alternar el click-through sin abrir ningún panel. Es la
  vía rápida cuando el ratón atraviesa el overlay y no se puede llegar al menú
  contextual; el atajo aparece también en el menú junto a la entrada *Click-through*.
- **Banda de controles** sobre el overlay: recuerda el clic izquierdo, `Ctrl+Alt+C` y
  `Ctrl+Alt+S`. Sale con el primer clic de la sesión y cada vez que queda activo el
  click-through; se retira sola a los 4 segundos o en cuanto pulsas una tecla del
  perfil, para no molestar mientras juegas.

### Corregido

- En el primer arranque el overlay llegaba con el click-through **activado**, así que
  el ratón lo atravesaba y no había forma de abrir el menú contextual ni el panel sin
  conocer de antemano los atajos. Ahora arranca **desactivado** y el primer clic
  izquierdo funciona directamente.
- Los avisos del menú contextual que se generan por código (estado de click-through,
  modo edición, métricas, idioma y actualización disponible) no se reescribían al
  cambiar de idioma en caliente; ahora se refrescan al instante.

### Cambiado

- La versión del ejecutable se toma del ensamblado (`1.0.1`) para poder compararla
  con la etiqueta del release de GitHub.
- El menú contextual incorpora la entrada *Buscar actualizaciones…* después de
  *Guardar perfil*.

## [1.0.0] — 2026-12-24

Primera versión pública.

### Añadido

- Captura global de teclado y ratón con `WH_KEYBOARD_LL` / `WH_MOUSE_LL` en un hilo
  dedicado. Funciona con el juego en primer plano y descarta el input inyectado.
- Nueve motores de animación independientes del FPS (cap 60/120/144/240): barra de
  mantenimiento, pulso y brillo, rebote y onda, neón, impacto, relleno ascendente,
  destello, barrido de luz y latido.
- Contadores por tecla, KPS en ventana móvil, pico de KPS y HUD de métricas.
- Modos de juego de 1K a 12K, más presets DFJK, WASD y ZXNM.
- Click-through real y transparencia por píxel para OBS, o chroma key sólido.
- Panel de configuración en tres pestañas (Visual, Tamaño, Teclas) con previsualización
  en vivo, escala global, canvas automático o manual y arrastre de teclas.
- Perfiles JSON con escritura atómica en `%APPDATA%\KeyOverlay\profiles\`.
- Interfaz en español e inglés con cambio en caliente, sin reiniciar.
- Modo mover ventana (`Ctrl+Alt+M`) con barra de arrastre.
- Registro de errores en `%APPDATA%\KeyOverlay\error.log`, con rotación a 512 KB.
- Paquetes de distribución: ligero (~320 KB, requiere el runtime de .NET 8 Desktop)
  y autónomo (~57 MB, sin requisitos).

[1.0.2]: https://github.com/tacofresh/YetAnotherKeyStroker/releases/tag/v1.0.2
[1.0.1]: https://github.com/tacofresh/YetAnotherKeyStroker/releases/tag/v1.0.1
[1.0.0]: https://github.com/tacofresh/YetAnotherKeyStroker/releases/tag/v1.0.0
