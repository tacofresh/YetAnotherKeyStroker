# Changelog

Formato basado en [Keep a Changelog](https://keepachangelog.com/es-ES/1.1.0/)
y versionado [SemVer](https://semver.org/lang/es/).

## [1.0.1] — 2026-12-24

### Añadido

- Atajo `Ctrl+Alt+C` para alternar el click-through sin abrir ningún panel. Es la
  vía rápida cuando el ratón atraviesa el overlay y no se puede llegar al menú
  contextual; el atajo aparece también en el menú junto a la entrada *Click-through*.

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

[1.0.0]: https://github.com/tacofresh/YetAnotherKeyStroker/releases/tag/v1.0.0
