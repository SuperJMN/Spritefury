# Spritefury en la pulsera

El juego completo en una Xiaomi Smart Band 11 (212 × 520). El móvil ejecuta el motor y guarda las partidas. La pulsera dibuja la pantalla y devuelve la posición tocada.

| Pieza | Dónde | Qué hace |
|---|---|---|
| Pantallas y navegación | `src/Spritefury.Arena.Band` | Batalla rápida, Torre y combatientes, convertidos en listas y combates |
| App del móvil | `src/Spritefury.Arena.Band.Android` | Instala un pack y atiende a la pulsera a través de SuppaBand |
| App de la pulsera | `band/src` | Menús, combate animado y reintentos |

El enlace Bluetooth es de [SuppaBand](https://github.com/SuperJMN/SuppaBand). Las dos apps del móvil y la de la pulsera deben llevar la misma firma.

## Mensajes

La pulsera pide `{id, r, a}`: elegir la posición `a` de la pantalla `r`. `a = -1` es volver, y `r = -1` pide la pantalla actual. Cada respuesta es `{id, n, k, d}`, el trozo `n` de `k`. Los demás se piden con `{id, n}`. Repetir un `id` repite la respuesta sin volver a jugarla. El móvil también puede contestar `{id, espera}` mientras carga el juego o `{id, error}`.

## Compilar

```bash
BAND_SIGN=… ANDROID_HOME=… JAVA_HOME=… band/apk
BAND_SIGN=… BAND_TOOLS=… band/compilar CARPETA_DE_PACK…
```

El APK no incluye ningún pack: se elige en el móvil. El RPK contiene los dibujos del pack indicado, así que queda en `artifacts/`, fuera del repositorio, y solo debe compartirse si la licencia del pack lo permite. Los dibujos salen de los recursos que declara cada `pack.json`: los de los combatientes (`…-front`, `…-back` y `…-icon`, animados o fijos), los fondos y las imágenes que nombran las animaciones. Para un pack que se apoya en otro, se indican las dos carpetas.

Las listas largas llevan un buscador (`BandSearch`): el móvil manda todos los nombres y la pulsera los filtra sola, con un teclado que se arrastra a lo ancho.

Las coreografías también son las del pack. El móvil las traduce a trazos sencillos en `BandChoreography`, que declara lo que la pulsera no sabe hacer; donde el pack usa `featureGate`, se toma su alternativa. No se dibujan los giros, los cambios de tamaño ni los sombreadores sin alternativa, y de las ráfagas se ven como mucho cuatro partículas a la vez. Si un ataque queda pobre, se corrige en el pack con una alternativa mejor.

Pruebas de la app de la pulsera: `cd band && npm test`.

## Diferencias con la versión de escritorio

- Animaciones de ataque sencillas, según el tipo de la técnica.
- Sin sonido.
- Si Android cierra la app del móvil a mitad de un combate, ese combate se pierde. La partida de la Torre se conserva como estaba al empezarlo.
