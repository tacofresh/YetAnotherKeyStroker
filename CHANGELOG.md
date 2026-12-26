# Changelog

Formato basado en [Keep a Changelog](https://keepachangelog.com/es-ES/1.1.0/)
y versionado [SemVer](https://semver.org/lang/es/).

## [2.1.0] - 2026-12-26

Actualización de funciones: el HUD de combo deja de ser solo un número y avisa de
los hitos con imágenes propias.

### Añadido

#### Aviso de hitos (toast)

- **Aviso al alcanzar hitos**: al llegar a 50, 100, 150, 200, 250, 300, 350 y, a
  partir de ahí, de 100 en 100 (400, 500, 600…), aparece una imagen bajo el HUD de
  combo con la palabra «COMBO» y el número encima, usando la tipografía y el color
  del HUD.
- **Tu propia imagen**: el aviso acepta una o varias imágenes, sueltas o desde
  carpetas enteras (PNG, JPG, BMP y GIF). Con varias y la opción de aleatorio,
  cada aviso usa una distinta sin repetir la anterior.
- **Sin imagen también funciona**: si no hay ninguna configurada se dibuja un marco
  con los colores del HUD y el número dentro.
- **Ajustes en la pestaña Combo**: activar o desactivar, ancho, segundos en pantalla,
  opacidad, imagen aleatoria y cuándo se repite un hito: una vez por canción, cada
  vez que se alcanza o al recuperarlo después de una caída.
- **Un aviso por lectura**: si el combo pega un salto grande, avisa solo del hito
  más alto alcanzado en ese momento, sin encadenar todos los intermedios.
- **Recibe datos aunque el HUD esté oculto**: el aviso se dispara igualmente aunque
  hayas apagado el HUD de combo.
- **Colocación libre**: aparece justo debajo del HUD, y en modo edición se puede
  arrastrar a donde quieras.

#### Imágenes del aviso

- **Arrastrar y soltar en la ventana**: suelta archivos o carpetas de imágenes en
  cualquier punto de la ventana de ajustes y se añaden a la lista.
- **Botones separados**: «Añadir imágenes…» para archivos sueltos y «Añadir
  carpeta…» para directorios completos.
- **Lista con miniatura**: cada entrada muestra el nombre y una vista previa de la
  imagen; las carpetas usan la primera que encuentren. Se quitan con el botón o
  con la tecla `Supr`.

### Notas

- Los perfiles antiguos siguen funcionando: la sección del aviso se crea sola y
  queda desactivada hasta que la actives.
- Las rutas e imágenes se guardan en el perfil, así que cada perfil puede tener su
  propio conjunto y estilo de aviso.

## [2.0.1] - 2026-12-26

Parche de presentación: la aplicación deja de ser un ejecutable anónimo y muestra
su identidad al arrancar.

### Añadido

- **Icono del ejecutable**: el binario, las ventanas y la barra de tareas usan ya un
  icono propio en seis tamaños (16, 32, 48, 64, 128 y 256 px), así que se reconoce
  igual en el explorador, en el escritorio y en el conmutador de tareas.
- **Pantalla de arranque animada**: al abrir la app aparece una ventana sin fondo
  durante unos 2,4 s con el icono entrando con un rebote suave, un halo cian y magenta
  que late detrás, la imagen cruzada por un barrido de luz, el nombre del proyecto
  iluminándose de izquierda a derecha y una barra de progreso. Se puede saltar con
  clic, `Esc`, `Enter` o `Espacio`, y el overlay se muestra justo después.

### Notas

- No cambia el formato de los perfiles ni el comportamiento del overlay: solo se
  añaden recursos gráficos y la animación de arranque.

## [2.0.0] - 2026-12-26

Actualización mayor: el perfil deja de ser solo «teclas + estilo» y pasa a describir
también tipografía, marcos por tecla, notas de impacto y un puente con juegos de ritmo.
Todo lo nuevo es optativo: un perfil antiguo se carga sin tocar su aspecto y se migra
solo al guardarlo.

### Añadido

#### Apariencia

- **Selector de color HSV**: cualquier color del overlay (fondo, etiqueta, pie, barra
  de métricas, marcos y HUD de combo) se elige en un disco de color con brillo,
  opacidad y campo hexadecimal. Sustituye al diálogo de color de Windows para que el
  resultado sea el mismo en cualquier PC.
- **Marco por tecla**: color, grosor de 0 a 12 px y cinco animaciones propias
  (`Automática`, `Pulso`, `Respiración`, `Arcoíris` y `Destello`), independientes
  del motor de animación elegido. El botón **Aplicar marco a todas** copia el del
  teclado al resto.
- **Modo edición** (`Ctrl+Alt+E`): dibuja un marco blanco de 1 px alrededor de cada
  tecla para colocarlas con precisión sin ensuciar la captura.
- **Visualizador de notas**: al pulsar una tecla sale una nota que viaja por la
  franja del overlay. Cinco estilos (`Píldora`, `Cometa`, `Rombo`, `Anillo`,
  `Nota musical`), velocidad, tamaño, opacidad y dirección (arriba/abajo). Las notas
  largas arrastran una estela mientras la tecla está pulsada y la franja puede tener
  altura automática o fija entre 96 y 600 px. Viene desactivado para no alterar los
  perfiles existentes.
- **Tipografía configurable en cuatro grupos**: etiqueta de tecla, pie de tecla,
  barra de métricas y HUD de combo. Cada grupo elige familia, negrita y cursiva en
  desplegables que muestran **cada nombre dibujado con su propia fuente**. Vacío
  equivale al aspecto de siempre, así que un perfil antiguo no cambia.
- **Cuatro estilos para la barra de métricas**: `Clásica` (la caja de siempre),
  `Minimal` (sin caja, solo números con sombra), `Neón` (borde y halo del color del
  KPS) y `Píldora` (caja muy redondeada). Se elige en *Visual → HUD*.
- **Alineación del HUD**: TOTAL, KPS y PEAK se pueden pegar a la izquierda, centrar o
  llevar a la derecha de la barra. El nombre del perfil se aparta cuando hace falta
  para que no se pisen.

#### Juegos de ritmo

- **Puente con Friday Night Funkin'**: el overlay lee un archivo JSON que escribe el
  juego (`engine`, `session`, `song`, `combo`, `maxCombo`, `misses`, `score`,
  `accuracy`, `hits`, …) y dibuja un **HUD de combo** con número, estadísticas y
  MISS, cada parte con su propia animación (`Pulso`, `Pop`, `Rebote`, `Deslizar`,
  `Voltear`, `Quemar`), intensidad y color. El número hereda el color de las
  estadísticas si se deja vacío y el MISS es rojo por defecto.
- **Instalador del puente**: el panel elige el juego, copia el script en
  `mods/<mod>/data/scripts/KeyOverlayBridge.hx`, añade el bloque de arranque a
  `data/global.hx` entre marcadores y guarda copias de seguridad
  (`global.hx.keyoverlay-backup`). **Reparar instalación** vuelve a dejarlo bien
  usando el último juego guardado, incluso con el juego cerrado.
- Adaptadores por motor (Psych Engine, V-Slice y Codename) con su propia ruta de
  recepción; el HUD detecta el cambio de sesión o de canción y reinicia el combo,
  y también lo reinicia si los contadores retroceden.

#### Interfaz

- **Pestaña Combo** propia, entre *Visual* y *Tamaño*: el puente, el HUD del combo y
  sus animaciones ya no alargan *Visual*. El menú contextual gana **Combo (FNF)…** y
  `Ctrl+Alt+S` abre esta pestaña cuando el HUD está activo.
- **Pestaña Visual compactada**: solo se ven los controles del motor seleccionado; el
  resto de los nueve motores va en un desplegable.

### Cambiado

- El perfil JSON crece con las secciones nuevas. Al cargar, todo valor imposible se
  repara (colores, opacidades, tamaños, alturas de franja, nombres de fuente con
  caracteres no válidos y enums desconocidos) en vez de romper el dibujado.
- Un perfil guardado en otro PC mantiene las fuentes por nombre; si esa fuente no está
  instalada, se usa la de reserva sin avisar y sin tocar el perfil. Las fuentes no se
  empaquetan en el ejecutable.
- Sigue sin haber dependencias NuGet: todo es WPF y P/Invoke.
## [1.0.2] - 2026-12-24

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
