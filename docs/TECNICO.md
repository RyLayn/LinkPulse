# Investigación, arquitectura y pruebas

## Cuenta de Discord (sin abrir Discord)

- OAuth 2.0 con PKCE y cliente público, permisos `openid sdk.social_layer_presence`. Después, el [SDK social](https://docs.discord.com/developers/discord-social-sdk/overview) se conecta con ese permiso y publica la actividad. No se usa ningún token de usuario.
- Windows abre la página en WebView2, en modo privado, con carpeta temporal y navegación limitada a discord.com. Android la abre en una pestaña personalizada del navegador.
- El permiso se guarda cifrado con DPAPI en Windows y con AndroidKeyStore en Android. Dura siete días y se renueva solo.
- Solo hay conexión mientras hay un juego activo. Con cuenta se publica por el SDK; sin ella, por la app de Discord; nunca por ambas vías.
- En Android se mantiene el procesador despierto durante la partida, solo con la cuenta conectada.
- Comprobado el 24-12-2026: la página oficial carga en la ventana de Windows, y el SDK real rechaza un permiso falso en Windows y en Android 14 virtual.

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
| `state` | Modo dock, 2 jugadores, mensaje | Jugando en Nintendo Switch 2, modo dock… |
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

Fuente: buscador público de la web de Nintendo Europa. Aporta nombre oficial, plataforma, fecha, editor, descripción (en español o inglés, según el idioma de la app) y portada cuadrada de 500×500. El 21-12-2026 tenía 20.665 títulos (821 de Switch 2) y solo dos sin portada cuadrada.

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

**Modos.** `CaptureMonitor.Mode` es `WithCard`, `WithoutCard` o `Manual`. Cambiar de modo nunca detiene ni reinicia la partida: eso solo lo hacen `Lost` (pérdida de señal confirmada) y `Restored`. `ActivityController.OnCapture` deduce además si la consola está en el dock, únicamente para el texto que se publica; desconectar la capturadora a media partida no lo cambia. `DeviceRemoved` se confirma a los 5 s y únicamente genera un aviso. Tras desconectar o cambiar de dispositivo hay que ver señal de nuevo antes de aceptar una pérdida. Cualquier fallo de captura, incluida la ausencia de Media Foundation en Windows N, deja la aplicación en modo sin capturadora.

La resolución de entrada HDMI tampoco se expone: «cambio de formato» se refiere a los formatos que ofrece la capturadora.

**UGREEN CM700 (25173).** Fichas de tiendas citan MJPEG, YUY2, NV12, P010 y otros, con hasta 4K60 en MJPEG ([ejemplo](https://computechstore.in/product/ugreen-cm700-video-capture-card-25173/)). No se encontró su VID/PID publicado ni qué emite sin señal. Se usa siempre lo que declare el dispositivo conectado.

## Visor de la consola (en prueba)

`ConsoleViewer` reserva la capturadora con `CaptureMonitor.HoldAsync`: la vigilancia deja de abrirla y su estado sale de si llegan fotogramas (`Viewing`).

- **Imagen**: Media Foundation en modo de baja latencia → último fotograma, sin cola → texturas de Direct3D 11 → un sombreador que convierte el color y aplica los ajustes → `Present` sin esperar al refresco, en una ventana incrustada (`VideoHost`). Fuera de la página no se dibuja.
- **Comparación con OBS**: se revisó cómo se comporta (win-dshow, libdshowcapture, win-wasapi, monitorización y escalado) y se aplicaron ideas con código propio; no se copió código, porque su licencia es GPL. Coinciden la matriz y el rango de color por defecto sin comprimir (BT.709 limitado en HD) y el reintento cada 3 s. LinkPulse usa el periodo mínimo de WASAPI; la monitorización de OBS corrige solo a partir de 75 ms de desfase.
- **Ampliación**: Catmull-Rom con nueve lecturas en brillo; el color usa el filtro bilineal.
- **MS2109 y MS210x**: anuncian un canal a 96 kHz y mandan dos a 48 kHz (lo documenta `sound/usb/quirks-table.h` de Linux). Se recomponen y se descarta la primera muestra.
- **Formatos**: NV12, YUY2, UYVY, I420, YV12 y RGB32 se dibujan sin convertir; MJPEG se descomprime. P010 (10 bits) solo se usa si se elige. Se trata como BT.709, porque algunas capturadoras mandan por ahí la imagen SDR; solo se convierte de HDR10 a SDR si el controlador indica la curva PQ o si se elige HDR10 en Norma de color, que también vale para los formatos de 8 bits. Los niveles de negro salen de lo que indica el controlador, salvo en las capturadoras que se ha medido que lo indican mal (`ViewerFormats.LimitedOnly`). H.264 no se ofrece.
- **Medido con una UGREEN 25173** (USB 3188:1000, RTX 4060, 26-12-2026, sin consola, con su pantalla «No Signal»): 1080p120 a 120,0 por segundo y 10,3 ms; 4K60 a 60,0 y 9,2 ms; YUY2 1440p50 a 49,7 y 22,2 ms; P010 1080p60 a 60,0 y 24,9 ms, con un fotograma descartado de cada seis. Sonido, 44 a 53 ms sin cortes. El retraso cuenta desde la marca de tiempo de la capturadora, así que incluye el paso del fotograma por el USB.
- **De dónde sale el retraso de la imagen**: en la 25173, siete medidas encajan con bytes por fotograma / 380 MB/s + unos 2 ms de LinkPulse. Por eso, a igualdad de modo, NV12 va antes que YUY2.
- **Energía**: mientras se ve la consola se pide a Windows que no ralentice el proceso (`PowerUse.KeepFast`, `ProcessPowerThrottling`). Descomprimiendo MJPEG 4K en un i5-8250U con esa ralentización forzada, la 1.10.6 baja de 39 a 28 por segundo; con la petición se mantiene en 39. No se usa MMCSS para la imagen: Windows puede tratar esos hilos como «Media», con la frecuencia reducida ([QoS](https://learn.microsoft.com/windows/win32/procthread/quality-of-service)). En la 1.10.7 se probó y, en un portátil con RTX 4060, MJPEG 1440p144 pasó de 69 a 37 por segundo.
- **Descompresión**: sin gráfica, la capturadora entrega MJPEG y `JpegTeam` lo reparte entre 2 y 6 hilos, cada uno con su decodificador de Windows (`JpegDecoder`). Solo espera la última imagen y las que acaban tarde se descartan. En un i5-8250U, MJPEG 4K pasa de 39 a 87-90 por segundo, también con la ralentización de Windows forzada.
- **Retraso del sonido**: entrada en exclusiva con bloques de unos 3 ms si la capturadora lo admite (si no abre o no trae sonido en 1 s, compartida); un solo bloque en la salida cuando es de 10 ms, dos si Windows avisa tarde dos veces en un minuto, y vuelve a uno tras un rato sin retrasos (`OutputMargin`). Solo se reserva la entrada de la propia capturadora, nunca un micrófono elegido a mano; si dejan de llegar bloques 3 s, pasa a compartida. El nivel del búfer cuenta la edad del último paquete. Medido en compartido, 10 + 10 ms: 33 ms sin cortes en 45 s. En exclusiva con la 25173: 26 ms sin cortes. Al cerrar hay que soltar también `IAudioCaptureClient`; si no, el equipo sigue ocupado y no se puede reabrir (fallo de la 1.10.5). Desde la 1.10.5 la cifra es la media real hasta que Windows recoge el sonido; la anterior sumaba algún bloque de más.
- **Modo real**: al descomprimir hay que repetir tamaño y velocidad en el tipo de salida; si no, el lector de Windows puede quedarse con otro modo NV12 de la capturadora (la 1.10.4 entregaba 119 por segundo al pedir 4K60). Después se compara con lo que devuelve `GetCurrentMediaType`.
- **Elección automática**: hasta 120 Hz y 4K. `LoadGuard` baja un escalón si durante 5 s se pierde más del 25 % de los fotogramas o el retraso pasa de 40 ms; descomprimiendo con el procesador, el tope es 1080p a 60.
- **Sonido**: WASAPI compartido con el periodo mínimo del controlador (`IAudioClient3`). `AudioBuffer` guarda lo imprescindible y corrige hasta un 0,5 % la velocidad, porque los relojes de la capturadora y de los altavoces nunca coinciden. La entrada se empareja por el identificador del aparato (`ContainerId`); nunca se elige un micrófono solo.
- La imagen solo se lee para copiarla a la tarjeta gráfica, para una foto o para un clip.
- **Fotos y clips** (`FrameTap`, `ClipRecorder`): después de `Present` se dibuja una copia aparte y se recoge en un fotograma posterior con `D3D11_MAP_FLAG_DO_NOT_WAIT`, sin esperar a la gráfica. El vídeo se comprime en H.264 con Media Foundation, en otro hilo, en tramos independientes de 5 segundos en memoria; al guardar se unen sin recomprimir y se añade el sonido en AAC. Máximo 1080p60, o 30 por segundo si no hay codificador en la gráfica.
- Medido el 26-12-2026 en un i5-8250U con Intel UHD 620 y un vídeo sintético de 720p60: de 1,6 a 2,1 ms añadidos a la imagen sin clips y de 1,2 a 1,4 ms con ellos; la CPU pasa de un 4 a un 6-12 %.

MJPEG se descomprime con la tarjeta gráfica (`MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS`); si falla o no llega nada en 4 s, con el procesador. El retraso cuenta desde la hora que da el controlador de la capturadora (`MFSampleExtension_DeviceTimestamp`), si es verosímil, y si no desde que Windows entrega el fotograma. La entrada de sonido se abre en modo directo, sin los efectos de Windows para micrófonos.

Medido el 26-12-2026 en un i5-8250U con Intel UHD 620, con un vídeo sintético MJPEG de 1920×1080 a 60 Hz: 59-60 fotogramas por segundo, 1,3 a 1,7 ms desde que Windows entrega el fotograma hasta `Present` (percentil 99, 4 a 6 ms), 2 a 6 % de CPU y unos 200 MB. Descomprimir cada fotograma: unos 4 ms con la gráfica y 10 con el procesador (percentil 99, 10-15 y 31-34). Sonido, con la salida del propio equipo como entrada: 28 ms de mediana y ningún corte en 15 s con los altavoces del equipo (periodo de 2,7 ms); 43 ms y ningún corte en 20 s con unos auriculares Bluetooth como salida (periodo de 10 ms), sin contar lo que tarda el propio Bluetooth. Al máximo de la consola, con MJPEG y la gráfica: 1080p120 y 1440p120 a 120 por segundo (1,3 y 2,4 ms) y 4K60 a 60 (5,2 ms), con un 5 a 11 % de CPU; solo con el procesador, 80, 48 y 34 por segundo. **Sin probar con una capturadora real**; no incluye el retraso de la capturadora, el monitor o los altavoces.

## Tecnología

**C# con .NET 10 y WPF, SQLite, Media Foundation.** Acceso directo a las API de Windows, lista virtualizada para 20.000 portadas y una sola dependencia externa (`Microsoft.Data.Sqlite`). Python con PySide6 también serviría, pero su paquete es mayor y el acceso a Media Foundation necesita capas añadidas.

- El tiempo jugado se mide con el contador del equipo, no con la hora: si Windows la corrige, no cambia.
- La interfaz no contiene lógica; `ActivityController` es el único que decide qué se publica.
- Las ediciones del usuario van en columnas aparte, así que actualizar el catálogo no las borra.
- El progreso se guarda cada minuto: un corte de luz pierde como mucho ese minuto.
- Al cerrar la ventana se destruye; solo queda el icono de la bandeja.

### Texto de Discord

`PresenceLines` (PC) y `Lines` (Android) cambian cada pieza `{…}` por su dato. Una pieza vacía se lleva la coma que la acompaña. Los perfiles de serie se guardan solo si se cambian y siguen el idioma de la app. La actividad se vuelve a enviar únicamente si cambia lo que se ve.

### Barra de título e iconos

- La barra del PC (`CaptionButtons`) usa `WindowChrome`. Contesta `HTMAXBUTTON` sobre «maximizar» para conservar los diseños de acoplado de Windows 11; en pantalla completa vuelve el marco normal.
- Cada icono de Android es un `activity-alias` y solo uno está activo. El cambio se aplica al salir de la app, activando primero el nuevo. El alias `.MainActivity` conserva los accesos creados por versiones anteriores.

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
- El historial y las fichas se igualan en los dos sentidos (`sync`, desde la 1.12.0). Cada partida lleva un identificador único y cada cambio del PC, un número creciente: el móvil pide solo lo posterior al último que vio. Los borrados dejan marca, para que la partida no vuelva desde el otro equipo; en las fichas gana el último cambio, enviado como antigüedad. Si el móvil se vincula a otro PC, o a uno con la base de datos nueva, manda todo otra vez; lo repetido se ignora. Con un equipo anterior a la 1.12.0 sigue el comportamiento de antes: el móvil envía sus partidas y muestra el resumen del PC mientras está conectado.
- Lo personal (`personal`, desde la 1.14.0): perfiles, perfil activo, código de amigo, listas, datos por juego, filtros y temas son filas `{k, i, d, ago}` (tipo, identificador, JSON o nulo si se borró, y antigüedad). Gana el último cambio. Se envían por trozos para no pasar del límite de 256 KB por línea y todo lo recibido se valida (`PersonalStore`, `Personal.kt`). Un equipo anterior ignora la orden y todo lo demás sigue igual.
- Las portadas vistas se guardan en disco. En el PC se elimina primero la que lleva más tiempo sin verse, nunca las de juegos jugados, favoritos, con ficha o propios; en Android el límite es de 400 MB.
- La descarga completa del catálogo (1.13.0) queda fuera de esos límites. Baja seis portadas a la vez y solo las que no están en disco. Un fallo de red o del servidor se reintenta: tras doce seguidos espera entre 5 y 30 segundos y sigue donde iba; una portada que ya no existe se da por resuelta. Se detiene sola únicamente si queda poco espacio libre (500 MB en el PC, 300 MB en el móvil). Android las guarda en WebP de 384 píxeles y usa un servicio en primer plano.
- Mostrar lo guardado en el PC (1.13.2): `CoverLoader` lee y reduce las portadas en 2 a 4 hilos. Atiende antes la última pedida, descarta las que ya pasaron y prepara las dos pantallas siguientes y la anterior, sin pasar de 96 MB, que se sueltan al cerrar la ventana. `CardRow` reutiliza las tarjetas de cada fila. En un i5-8250U con las 20.694 portadas en disco, bajando a 60 y a 150 píxeles por fotograma los huecos vacíos pasaron del 97 % al 0 %, y un salto con la barra, de 222 a 83 ms de media.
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

- 82 pruebas automáticas (incluidas las de la cuenta de Discord): protocolo de Discord contra un servidor simulado, reconexión, límites, sesiones, catálogo, caché, clasificación de dispositivos, calibración y lectura real con Media Foundation sobre un archivo de audio de Windows.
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
- 22 pruebas unitarias en Android y las del servidor: códigos caducados o ya usados, certificado distinto, órdenes sin vincular, datos incorrectos, desvinculación y modo portátil.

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

Objetivos: menos del 1 % de CPU y de 150 MB de memoria privada. Se cumplen sin capturadora.
