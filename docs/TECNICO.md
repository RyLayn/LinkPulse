# Investigación, arquitectura y pruebas

## Portadas en Discord

Discord admite una **URL externa** en `large_image`, según su documentación:

- [Rich Presence con el Embedded App SDK](https://docs.discord.com/developers/rich-presence/using-with-the-embedded-app-sdk): si hay más de 300 recursos o las imágenes están en otro sitio, se puede indicar una URL externa en `large_image` o `small_image`.
- [Activity Asset Image](https://docs.discord.com/developers/events/gateway-events): la URL se envía como valor del campo y Discord la sirve por su proxy con el prefijo `mp:`. Admite cualquier imagen pública.

Por eso no se suben portadas al portal, que tiene un límite de 300. La aplicación lee la respuesta de Discord y solo indica «Discord ha registrado la portada» si la imagen vuelve con el prefijo `mp:`.

### Campos usados

Comando [`SET_ACTIVITY`](https://docs.discord.com/developers/topics/rpc) por la tubería local de Discord, con `type` 0 (Playing).

| Campo | Modo automático | Modo compatible |
|---|---|---|
| `name` | Juego | (nombre de la aplicación) |
| `details` | Jugando en Nintendo Switch 2 | Juego |
| `state` | | Jugando en Nintendo Switch 2 |
| `status_display_type` | | 2: muestra `details` en la lista de miembros |
| `assets.large_image`, `large_text` | Portada y título | Igual |
| `assets.small_image`, `small_text` | Opcional | Igual |
| `timestamps.start` | Inicio, descontando pausas | Igual |

La documentación se contradice sobre `name`: el Social SDK permite cambiarlo y el Embedded App SDK no. La aplicación lo pide, compara la respuesta y, si Discord no lo aplicó, repite en modo compatible.

### Limitaciones

- La página de RPC dice que los comandos requieren autenticación; la del Social SDK dice que Rich Presence no. Esta aplicación no se autentica, como las bibliotecas habituales (pypresence). Si Discord cambiara esto, habría que adaptarla.
- Para proyectos nuevos Discord recomienda su Social SDK. Se eligió el canal RPC, también documentado, porque evita incluir una biblioteca nativa.
- Discord no publica límites de longitud para RPC. Se aplican límites prudentes: 128 bytes por texto y 256 caracteres por URL.
- Documenta 5 cambios de estado cada 20 s; se envían como máximo 4 y, si cambias muy rápido, gana el último.

## Catálogo

Fuente: buscador público de la web de Nintendo Europa. Aporta nombre oficial, plataforma, fecha, editor, descripción en español y portada cuadrada de 500×500. El 21-12-2026 tenía 20.665 títulos (821 de Switch 2) y solo dos sin portada cuadrada.

- **Actualización automática.** Al compilar se incluye una copia. Después, cada aplicación pide dos veces al día solo las fichas cuya fecha `change_date` es posterior a la suya, con dos días de margen: unas 11 al día. El PC repasa el catálogo completo cada 30 días. El móvil guarda lo nuevo aparte (`novedades.txt`) y lo descarta cuando una versión nueva de la app trae un catálogo más reciente.
- No necesita clave, pero **no es una API documentada** y puede cambiar. La copia local seguiría funcionando.
- Es el catálogo europeo: los juegos exclusivos de Japón o América pueden faltar. Se añaden a mano.
- Alternativa evaluada: IGDB. Requiere credenciales de Twitch de cada usuario.

## Señal HDMI

Una capturadora UVC aparece ante Windows como una cámara, y ese estándar no incluye «hay señal HDMI». Las comprobaciones, en orden:

1. ¿Está conectada? Windows avisa de los cambios; no hay sondeo.
2. Indicador DirectShow `HorizontalLocked`, si el dispositivo lo ofrece (sobre todo tarjetas internas).
3. ¿Entrega fotogramas? Se abre alrededor de un segundo, se cuentan y se descartan.
4. Calibración: si sigue entregando vídeo sin señal, se busca una diferencia en sus formatos o en el **tamaño en bytes** de los fotogramas MJPEG.

Nunca se decodifica ni se examina una imagen. Sin calibrar, el estado es «Señal sin verificar»; solo se retira la actividad si la capturadora deja de enviar vídeo por completo durante el intervalo configurado. Una pantalla negra del juego solo podría confundirse si la capturadora emitiera también negro al perder la señal; para reducirlo, la medida debe coincidir durante todo el intervalo configurado (30 s por defecto).

**Modos.** `CaptureMonitor.Mode` es `WithCard`, `WithoutCard` o `Manual`. Cambiar de modo nunca llama a `ActivityController`: solo lo hacen `Lost` (pérdida de señal confirmada) y `Restored`. `DeviceRemoved` se confirma a los 5 s y únicamente genera un aviso. Tras desconectar o cambiar de dispositivo hay que ver señal de nuevo antes de aceptar una pérdida. Cualquier fallo de captura, incluida la ausencia de Media Foundation en Windows N, deja la aplicación en modo sin capturadora.

La resolución de entrada HDMI tampoco se expone: «cambio de formato» se refiere a los formatos que ofrece la capturadora.

**UGREEN CM700 (25173).** Fichas de tiendas citan MJPEG, YUY2, NV12, P010 y otros, con hasta 4K60 en MJPEG ([ejemplo](https://computechstore.in/product/ugreen-cm700-video-capture-card-25173/)). No se encontró su VID/PID publicado ni qué emite sin señal. Se usa siempre lo que declare el dispositivo conectado.

## Tecnología

**C# con .NET 10 y WPF, SQLite, Media Foundation.** Acceso directo a las API de Windows, lista virtualizada para 20.000 portadas y una sola dependencia externa (`Microsoft.Data.Sqlite`). Python con PySide6 también serviría, pero su paquete es mayor y el acceso a Media Foundation necesita capas añadidas.

- El tiempo jugado se mide con el contador del equipo, no con la hora: si Windows la corrige, no cambia.
- La interfaz no contiene lógica; `ActivityController` es el único que decide qué se publica.
- Las ediciones del usuario van en columnas aparte, así que actualizar el catálogo no las borra.
- El progreso se guarda cada minuto: un corte de luz pierde como mucho ese minuto.
- Al cerrar la ventana se destruye; solo queda el icono de la bandeja.

### Pantallas

- **PC.** Cada página reparte sus bloques según el ancho y el alto disponibles, desde 460 × 380. Por debajo de 900 de ancho, la barra lateral se queda en iconos. La primera vez la ventana ocupa como mucho el 94 % de la zona útil; después recuerda su sitio, y `WindowFit` la recoloca si cambian los monitores. Los diálogos se desplazan si no caben.
- **Android.** Desde 600 dp de ancho, o con el móvil apaisado, el menú pasa a un lado. Desde 700 dp, Inicio y Ajustes usan dos columnas. Con poca altura, la portada y los datos van en paralelo.

### Apariencia

`Palette.cs` (PC) y `Skin.kt` (Android) hacen el mismo cálculo: de un color principal y uno secundario salen todos los de la interfaz, aclarando u oscureciendo los textos hasta alcanzar un contraste de 4,5:1. Las pruebas lo comprueban con todos los temas y 36 tonos libres, y que ambas listas coincidan. Los temas inspirados en juegos usan nombres propios, sin marcas ni imágenes.

El color del juego se obtiene de la portada reducida a 32 píxeles: es el tono vivo más abundante. Esa miniatura, suavizada y ampliada, sirve también de fondo difuminado sin aplicar filtros en cada fotograma. Solo se usa la portada del catálogo, nunca la imagen de la capturadora. Las animaciones son breves y mueven posición, tamaño u opacidad; ninguna queda en marcha de forma permanente.

## Móvil

**Kotlin, Jetpack Compose y el mismo catálogo del PC.** El mínimo es Android 8.

### Control del PC por la red local

- Desactivado hasta que se marca la casilla. Puerto 47262, TCP para las órdenes y UDP para encontrar el PC si cambia de dirección. El PC no se anuncia: solo contesta a quien ya conoce su identificador.
- TLS con un certificado propio del PC. Su huella viaja en el código QR y el móvil no acepta otro, así que nadie de la red puede suplantarlo.
- El código QR lleva un secreto de un solo uso que caduca a los 5 minutos. A cambio, el móvil recibe un token de 256 bits. El PC guarda solo su resumen SHA-256; el móvil lo cifra con una clave de Android Keystore. El certificado del PC se guarda cifrado con DPAPI.
- Se rechazan las direcciones que no son de red privada. Todo lo que llega se valida, y desvincular corta la conexión en el acto.
- Los favoritos se unen al conectar y tras cada cambio. Gana el cambio más reciente; se envía su antigüedad y no la hora, por si los relojes difieren. Los guardados antes de la 1.5.0 no tienen fecha: se suman.
- La conexión existe solo con la app del móvil a la vista. El PC sigue publicando aunque se cierre.

### Publicar sin el PC

El único camino permitido es el [SDK social de Discord](https://docs.discord.com/developers/discord-social-sdk/overview), que desde la versión 1.10 admite *Rich Presence* por RPC en Android sin iniciar sesión, siempre que la app de Discord esté instalada y con sesión. Las alternativas que circulan (tokens de usuario, conexión directa a la pasarela) son *self-bots* y pueden costar la cuenta: no se usan.

El SDK no se puede descargar sin la cuenta de desarrollador ni redistribuir en el código. El puente está en `android/app/src/main/cpp/presence.cpp` y solo se compila si existe `android/app/libs/discord_partner_sdk.aar`. La documentación no dice si la actividad se mantiene con la app en segundo plano; por eso la partida corre en un servicio en primer plano con notificación.

Detalles comprobados con la versión 1.11.25943:

- El SDK se enlaza al servicio `com.discord.socialsdk.rpc.IDiscordRpcService` de la app de Discord a través de la `Activity` que recibe. Se le entrega una que nunca se muestra y usa el contexto de la aplicación: así la conexión sobrevive al cerrar la pantalla y al reinicio del servicio.
- Si Android reinicia Discord, el SDK reconecta pero no reenvía la actividad. La app la reenvía cada 30 segundos; si no llega respuesta, deja de decir «Enviado a Discord» y sigue reintentando.
- Que el SDK responda bien solo significa que la app de Discord recibió la actividad, no que la muestre en el perfil. Por eso la app dice «Enviado» y no «Visible». Comprobado el 22-12-2026 en un Galaxy S24+ (Android 17, Discord 359.24): el proceso de Discord respondía bien a todo y no publicaba nada, ni siquiera con una actividad mínima. Al forzar su cierre, el mismo envío apareció. El fallo es intermitente y depende de cada arranque de Discord: con la 1.4.1 volvió a pasar una vez tras forzar su cierre (reiniciar solo LinkPulse no lo arregló, forzar otra vez el cierre de Discord sí). No se conoce la causa y no se ha podido reproducir a voluntad, ni reinstalando ni tras partidas de 9 minutos con la pantalla apagada.
- El fallo anterior sigue sin causa conocida. Con la 1.5.0 se repitió el mismo día. Un proceso de Discord atascado ignora también las actividades distintas y las que llegan con Discord en pantalla; tras forzar su cierre, el mismo envío aparece. No depende de quién abre Discord primero.
- **Partidas «fantasma».** Si Discord se cierra a la fuerza con una actividad publicada, su servidor la conserva aunque LinkPulse ya no esté en marcha: caducó sola entre 15 y 19 minutos después. No es un fallo de «Detener»: al elegir otro juego se muestra el nuevo y, al detenerlo, reaparece el fantasma. Por eso la ayuda pide detener antes de forzar el cierre. Al medir, hay que usar juegos distintos: el icono de mando no distingue una partida real de una fantasma.
- El SDK añade permisos de micrófono, audio y Bluetooth y una pantalla de inicio de sesión. Se retiran en el manifiesto porque no se usan.
- El APK lleva `arm64-v8a` y `armeabi-v7a`. `-Pemulador=1` añade `x86_64` para el móvil virtual.

## Pruebas (22-12-2026, Intel i5-8250U)

**Comprobado**

- 65 pruebas automáticas: protocolo de Discord contra un servidor simulado, reconexión, límites, sesiones, catálogo, caché, clasificación de dispositivos, calibración y lectura real con Media Foundation sobre un archivo de audio de Windows.
- Aplicación real manejada por automatización: buscar, publicar, cambiar, pausar, detener, historial, añadir juego y actualizar el catálogo por Internet.
- Instalador en una carpeta aislada: instalación limpia, actualización de 1.0.1 a 1.0.2 con un juego en marcha (sesión guardada, ajustes intactos, archivos viejos retirados, vuelta a la bandeja) y desinstalación con la aplicación abierta.
- Discord real: aceptó Mario Kart World y Mario Kart 8 Deluxe seguidos, aplicó cada juego como título y registró ambas portadas en su proxy (`mp:external/…`).
- Vista en el perfil de Discord de escritorio: Mario Kart World, Mario Kart 8 Deluxe y de nuevo World con el diagnóstico; Mario Kart World y Donkey Kong Bananza con la aplicación. Portada, título, texto de plataforma y cronómetro correctos; al detener, desaparece.

- App de Android (APK firmado, Android 14 virtual) contra la aplicación real del PC: vincular con el QR de la pantalla, buscar, publicar en Discord, pausar, reanudar y detener en ambos sentidos. Con el PC cerrado: partida local, recuperación tras matar el proceso, cesión al PC cuando este empieza otro juego y traspaso de la sesión al historial sin duplicarla.
- Publicación sin PC en Android 14 virtual contra un servicio de Discord simulado: empezar, pausar, reanudar, detener, cerrar la app, matar el proceso, reiniciar el móvil, reiniciar Discord, rechazo, y desinstalar y reinstalar Discord.
- Versión 1.5.0: 15 fichas cambiadas descargadas de Nintendo (6 juegos nuevos en el PC) sin intervención; favoritos en ambos sentidos entre la app real del PC y el móvil virtual; actualización de 1.4.1 a 1.5.0 con un juego en marcha en Windows y conservando favoritos en Android; temas, fondos y animaciones revisados en pantalla.
- Versión 1.6.0, tamaños: PC de 460 × 380 a 2300 × 768, y diálogos limitados a 430 px de alto; Android virtual de 320 × 568 dp con letra al 150 %, 411 × 914, apaisado 914 × 411 y tableta de 1280 × 800.
- Versión 1.6.0, coordinación entre el Android virtual y el PC: girar con la vinculación abierta, no reabrirla desde «Recientes», reanudar en el móvil retira la partida del PC, y un favorito cambiado sin conexión llega al reconectar.
- Galaxy S24+ físico con la 1.5.0: publicar, ver la partida en el perfil (juego, portada, texto y tiempo), cambiar de juego y verla desaparecer al detener; apertura en 0,14 s con la app ya cargada en caché de disco; al cambiar de pestaña y desplazarse, el 98 % de 873 fotogramas llegó a tiempo.
- 14 pruebas unitarias en Android y 9 del servidor: códigos caducados o ya usados, certificado distinto, órdenes sin vincular, datos incorrectos, desvinculación y modo portátil.

**Pendiente, necesita tu equipo o tu cuenta**

- Móvil físico y PC: el Galaxy S24+ con la 1.6.0 se conecta por Wi-Fi a la aplicación instalada; falta probar el control prolongado y el ahorro de batería del fabricante.
- Guardado con la pantalla apagada (la alarma queda programada, pero no se ha medido durante horas en un móvil real).
- Protección contra el doble clic al elegir un juego y pausa al suspender el PC, probadas con ratón y suspensión reales.
- Cualquier medida con la UGREEN CM700 u otra capturadora. No estaba conectada.
- Conectar y desconectar una capturadora física, y ver el aviso de Windows. Los cambios de modo se probaron con dispositivos simulados.
- Arranque tras reiniciar Windows.
- Sesiones reales de muchas horas (el cálculo de 30 h se probó con reloj simulado).

**Consumo medido** sin capturadora, en intervalos de 9 a 14 s, con las dos versiones alternadas en el mismo PC:

| Estado | CPU total | Memoria privada 1.2.0 | Memoria privada 1.3.0 |
|---|---|---|---|
| Bandeja, arranque con Windows | 0,00 % | 72 MB | 41 MB |
| Ventana abierta, jugando | 0,1-0,3 % | 97-113 MB | 66-80 MB |
| Bandeja tras cerrar la ventana | 0,04 % | 62 MB | 56 MB |

**Rapidez medida** (mediana; Android en un móvil virtual, así que solo vale la comparación):

| Operación | 1.2.0 | 1.3.0 |
|---|---|---|
| PC: ventana visible al abrir | 1.940 ms | 960 ms |
| PC: editar o añadir un juego | 145 ms | 1 ms |
| Android: CPU gastada al abrir | 1.100 ms | 650 ms |
| Android: reconexión si cambió la dirección del PC | 3.220 ms | 1.190 ms |

Cómo se consigue:

- **PC:** la biblioteca se lee en segundo plano mientras se crea la ventana; los ajustes se leen con código generado al compilar; el icono de la bandeja y la página de la biblioteca se crean después; al cambiar un juego se relee solo ese; las portadas a la vista se descargan antes que las que ya pasaron.
- **Android:** el catálogo se ordena y prepara al compilar (`prepararCatalogo`); el servicio en segundo plano no lo carga; el reloj se redibuja solo; el SDK de Discord se atiende cada 5 s en reposo; se prueban a la vez todas las direcciones del PC.

**1.5.0 frente a 1.4.1**, alternadas en el mismo equipo:

| Medida (mediana) | 1.4.1 | 1.5.0 |
|---|---|---|
| PC: ventana visible al abrir | 1.510 ms | 1.310 ms |
| PC: memoria privada en uso al abrir | 86 MB | 64 MB |
| Android virtual: ventana visible al abrir | 1.110 ms | 1.070 ms |
| Android virtual: memoria (PSS) | 49 MB | 50 MB |

La diferencia en Android está dentro del margen de error: la 1.5.0 no es más rápida al abrir, pero tampoco más lenta pese a los temas y las animaciones. Jugando, el PC gasta un 0,6 % de CPU con la ventana abierta y un 0,00 % en la bandeja (14 s de medida).

Objetivos: menos del 1 % de CPU y de 150 MB de memoria privada. Se cumplen sin capturadora; falta medirlo con ella.
