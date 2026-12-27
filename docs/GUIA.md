# Guía de uso de LinkPulse

## 1. Instalar

Haz doble clic en `LinkPulse-Setup-X.Y.Z.exe` y sigue el asistente. No pide permisos de administrador ni necesita .NET.

Puedes elegir si arranca con Windows y si quieres un acceso en el escritorio. Como el programa no está firmado, Windows SmartScreen puede avisar la primera vez.

**Actualizar:** cuando haya una versión nueva, la aplicación te avisa; pulsa **Actualizar** y la descarga de GitHub, la comprueba y la instala. También puedes ejecutar el instalador nuevo encima, sin desinstalar. El aviso se quita en **Acerca de**. Cierra la aplicación guardando la sesión, cambia el programa y conserva biblioteca, historial, ajustes y calibración. La versión instalada se ve en **Configuración > Acerca de**.

**Cambiar de PC:** en **Configuración > Acerca de > Tus datos**, guarda una copia y recupérala en el otro. Lleva historial, fichas, ajustes, favoritos y juegos propios; no incluye tu cuenta de Discord ni los móviles vinculados.

**Idioma:** sigue al de Windows o el móvil. En el PC puedes elegirlo en **Configuración > Apariencia**.

**Si vienes de Switch 2 Discord Presence:** es la misma aplicación con otro nombre. Se actualiza encima, conserva tus datos y cambia los accesos directos. Si la tenías anclada en la barra de tareas, ese acceso puede conservar el nombre antiguo; vuelve a anclarla.

**Desinstalar:** Configuración de Windows > Aplicaciones > LinkPulse. Te pregunta si también quieres borrar tus datos.

Si usaste **Permitir en el cortafuegos**, la regla queda en Windows porque quitarla requiere permiso de administrador. Puedes borrarla desde un PowerShell de administrador:

```powershell
netsh advfirewall firewall delete rule name="LinkPulse (red local)"
```

## 2. Conectar con Discord

Hay dos formas, y puedes cambiar cuando quieras en **Configuración > Discord**:

- **Con tu cuenta, sin abrir Discord.** Pulsa **Conectar con Discord**, lee qué puede y qué no puede hacer LinkPulse e inicia sesión en la página oficial de Discord, que se abre dentro de la aplicación. LinkPulse no ve tu contraseña: solo guarda, cifrado en tu PC, el permiso para mostrar tu juego. Se conecta únicamente mientras hay un juego activo. Para quitarlo, pulsa **Desconectar**.
- **Con la app de Discord.** Si no conectas tu cuenta, LinkPulse usa el Discord que tengas abierto en el PC, con tu sesión.

En Discord, comprueba que está activado **Ajustes de usuario > Privacidad de actividad > Compartir mi actividad**. Sin cuenta conectada hace falta Discord de escritorio: la versión web no admite esta función.

## 3. Publicar un juego

Abre **Biblioteca**, escribe el nombre y haz clic en la portada. Se publica al momento. Si eliges otro, lo sustituye y guarda la sesión anterior.

- **Clic derecho** en una portada: favoritos, ficha del juego, editar, cambiar portada o eliminar un juego tuyo.
- **Listas**: crea las tuyas con icono y color, y añade juegos desde su ficha. **Filtros** combina consola, estado, puntuación, lista y favoritos, y puedes guardar cada combinación con un nombre.
- **Vistas**: cuadrícula, lista compacta o portadas grandes, con los botones que hay sobre los juegos.
- **Añadir juego**: para títulos que no estén en el catálogo. La portada debe ser una URL `https` pública, porque Discord la descarga de Internet; un archivo de tu PC no sirve.
- **Novedades** muestra lo que ha salido en los últimos tres meses y **Próximos**, lo que está por salir. Los nombres y las portadas vienen de la web de Nintendo: el PC y el móvil buscan solos los juegos nuevos dos veces al día, sin actualizar la aplicación.
- **DETENER ACTIVIDAD** la quita de Discord y guarda la sesión. **Pausar** la oculta y detiene el tiempo sin cerrar la sesión.
- Al cerrar la ventana, sigue en la bandeja. Para salir del todo: clic derecho en el icono > **Cerrar**. Ese menú también tiene **Jugar a**, con tus últimos juegos.
- **Si te olvidas de detenerla**, la partida se detiene sola tras 12 horas seguidas y te avisa. Se cambia en **Configuración > Inicio y ventana** y, en el móvil, en **Ajustes > Partidas**.
- **Atajos en el PC**: Ctrl+1 a Ctrl+5 cambian de página, en el orden del menú, y Ctrl+F busca un juego.
- **Historial** muestra los últimos siete días y tus partidas. **Sesiones** las ordena por día, con el total de cada uno. **Por juego** muestra el tiempo total de cada juego; púlsalo para ver qué días jugaste y cuánto. En el móvil, toca una partida para volver a jugar o eliminarla.
- **Borrar historial** (en el móvil, la papelera) elimina todas las partidas terminadas, también en el otro dispositivo cuando se conecten. Conserva las fichas y la partida en marcha. No se puede deshacer.
- **Actualizar el catálogo**: la forma **rápida** busca juegos nuevos y carga cada portada por Internet la primera vez que la ves. La **completa** guarda además las portadas de todo el catálogo, para siempre: unos 1,6 GB en el PC y 550 MB en el móvil. Puedes seguir usando la aplicación. Si se va Internet, espera y continúa sola; si la cierras, sigue al abrirla. Después solo se descargan las portadas que falten. En el móvil continúa con la pantalla apagada y no usa datos móviles sin que lo aceptes. Está en **Configuración > Biblioteca** y, en el móvil, en **Ajustes > Juegos**.
- **Ficha del juego**: márcalo como pendiente, jugando, terminado o abandonado, ponle de una a cinco estrellas y escribe un comentario que solo ves tú. En **Historial > Por juego** puedes ver solo los de un estado.
- **El mismo historial en el PC y el móvil**: al conectarse, cada uno copia lo que le falta del otro, también las fichas. Los tiempos se suman y se ven sin conexión. Si eliminas una partida en un lado, se elimina en el otro.

### Modo dock o portátil, jugadores y mensaje

Bajo el juego, tu perfil puede decir cómo juegas; por ejemplo, «Modo dock, 2 jugadores, Rey final». Se cambia en **Inicio** o, en el móvil, tocando esa línea en la tarjeta del juego. El tiempo no se reinicia.

- **Automático**: «Modo dock» si la capturadora recibe la consola y «Modo portátil» si no, o si inicias la partida desde el móvil. Si hay una capturadora pero no se puede confirmar la señal, por ejemplo porque la usa OBS, las partidas iniciadas en el PC cuentan como dock.
- **Dock** o **Portátil**: lo decides tú. Si elegiste portátil y vuelve la señal de la consola, pasa a automático.
- **No mostrar**: tu perfil no dice nada del modo.

Si juegas en la tele sin capturadora, elige **Dock**: la consola no comunica ese dato y la aplicación no puede saberlo. El modo se recuerda; los jugadores y el mensaje se borran al cambiar de juego.

### Perfiles y código de amigo

Un **perfil** decide qué cuenta Discord de tu partida y con qué palabras. Hay tres de serie (**Completo**, **Discreto** y **Con amigos**) y puedes crear los tuyos en **Configuración > Discord** (en el móvil, **Ajustes > Discord**). Cambia de uno a otro con un toque en **Inicio**.

- Cada perfil tiene dos líneas. Escribe lo que quieras y añade **piezas**: juego, consola, modo, jugadores, mensaje, horas jugadas y código de amigo. LinkPulse las cambia por el dato de cada partida, y las que no tengan nada que decir no se ven. La vista previa enseña el resultado.
- También guarda si se ve el tiempo y el botón para descargar LinkPulse.
- **Solo para un juego**: en su ficha, **Listas y Discord**, puedes darle su propio perfil, modo y mensaje. Se aplican cada vez que lo publiques.
- **Código de amigo**: guárdalo para tenerlo a mano y copiarlo. Solo sale en Discord si activas **Mostrar en Discord** y el perfil lleva esa pieza.

Discord no te enseña a ti los botones de tu propio perfil; los ven los demás.

## 4. Con o sin capturadora

La capturadora es un complemento. Biblioteca, Discord, portadas, tiempo e historial funcionan igual sin ella. **Inicio** muestra siempre el modo actual, y se cambia en **Configuración > Capturadora**.

| Modo | Cuándo | Quién detiene la actividad |
|---|---|---|
| Automático, con capturadora | Hay una conectada | Tú, o la aplicación si la consola se apaga |
| Automático, sin capturadora | No hay ninguna | Solo tú |
| Siempre manual | Lo eliges tú | Solo tú; la señal HDMI no se mira |

Si desconectas la capturadora mientras juegas, recibes un aviso y pasas al modo sin capturadora. El juego, el tiempo y Discord siguen igual. Al volver a conectarla, se detecta sola y la sesión continúa; hasta que no vuelva a ver la señal no dará la consola por apagada.

### Conectar una capturadora

Conéctala por USB. Si es la única, se elige sola; si hay varias, elige en Configuración. Una cámara web nunca se abre salvo que la elijas tú.

**Calíbrala una vez.** Muchas capturadoras USB siguen enviando vídeo aunque la consola esté apagada, y Windows no ofrece un indicador universal de señal.

1. Configuración > Capturadora > **Calibrar señal…**
2. Mide con la consola encendida y un juego en movimiento.
3. Mide con la consola apagada o sin el cable HDMI.

La aplicación busca qué cambia en tu modelo. Si no cambia nada, te lo dice y no hará nada automáticamente.

Cierra OBS durante la calibración. Después, mientras OBS use la capturadora, el estado será «Capturadora en uso» y tu actividad no cambiará.

### Ver la consola sin OBS (en prueba)

1. Conecta la capturadora por USB y cierra OBS: solo puede usarla un programa a la vez.
2. Abre **Consola** y pulsa **Ver la consola**. Si la desconectas y la vuelves a conectar, se abre sola.
3. **Pantalla completa**: botón, F11 o doble clic en la imagen. Se sale con Esc. La barra del volumen aparece al llevar el ratón arriba y se oculta sola a los dos segundos. La tecla M silencia.

En **Imagen y sonido** eliges los altavoces o auriculares, el volumen, el aspecto (Original, Viva, Cine o Nítida) y cada ajuste por separado. Doble clic en un mando lo devuelve a cero. Si la imagen se ve lavada o se pierden las sombras, cambia **Niveles de negro**; si los rojos y verdes no parecen los de la consola, **Norma de color**. Si juegas en HDR y todo se ve apagado, elige **HDR10** en **Norma de color** o desactiva el HDR en la consola.

- Debajo de la imagen aparece el retraso que añade LinkPulse. La capturadora, el monitor y los altavoces suman el suyo, y los auriculares Bluetooth bastante más: para jugar, mejor con cable.
- **Dispositivo**, arriba, elige qué se muestra. LinkPulse nunca abre una cámara por su cuenta; si elegiste una por error, escoge tu capturadora o **Buscar la capturadora**.
- **Resolución** muestra los modos que Switch 2 saca por el dock: 4K a 60 Hz, 1440p y 1080p a 120 o 60, y 720p a 60. En gris, los que no da tu capturadora. Elige el mismo que tengas en la consola (Configuración de la consola > Pantalla).
- En automático elige sola lo máximo que dé tu capturadora: con **más fluidez**, hasta 120 Hz; con **más detalle**, hasta 4K a 60 Hz. Si tu equipo no puede, baja un escalón y lo avisa.
- **Menos retraso**: usa 1080p a 120 Hz y auriculares o altavoces con cable. Mientras ves la consola, LinkPulse puede reservar el sonido de la capturadora y otros programas no podrán usarlo.
- Para llegar a 120 Hz hacen falta también la consola (su configuración de pantalla), un juego compatible, una capturadora que lo admita por USB y una pantalla de 120 Hz. En una de 60 Hz verás 60.
- **En un portátil**, conecta el cargador y quita el ahorro de batería para usar 4K, 1440p a 120 Hz o los modos comprimidos: exigen más al procesador.
- Si juegas en **HDR** y la imagen se ve apagada, elige **HDR10** en **Norma de color** o desactiva el HDR en la consola. Los modos de **10 bits (HDR)** dan degradados más suaves; si tu capturadora manda por ellos la imagen normal, los colores se respetan.
- Si el sonido va por delante de la imagen, sube **Retrasar el sonido** hasta que coincidan. Si va por detrás, déjalo en 0 y usa altavoces o auriculares con cable.
- Si no se oye, elige la entrada de tu capturadora en **Entrada**. LinkPulse nunca usa un micrófono por su cuenta.
- El sonido sigue al cambiar de página y se detiene al cerrar la ventana.
- La imagen y el sonido no salen de tu PC. Solo se guarda lo que tú pidas.

**Fotos y clips.** La cámara (o la tecla **F**) guarda una foto. Activa **Poder guardar los últimos segundos** en **Imagen y sonido** y el botón de guardar (o **C**) convierte en un vídeo MP4 los últimos 15, 30, 60 o 120 segundos. Mientras está activado, esos segundos se tienen en memoria, hasta unos 250 MB con 2 minutos a 1080p. Todo queda en **Vídeos\LinkPulse**, en una carpeta por juego.

**Mini ventana.** El botón de la flecha (o **V**) deja la consola en una ventana pequeña siempre visible. Arrástrala por la imagen, agrándala por los bordes y vuelve con doble clic.

## 5. Usar el móvil Android

La app **LinkPulse** sirve para cambiar de juego sin tocar el PC, por ejemplo en modo portátil.

**Instalar:** copia `LinkPulse-Android-X.Y.Z.apk` al móvil, ábrelo y permite instalar desde esa aplicación cuando Android lo pida. Necesita Android 8 o posterior. Para actualizar, instala el APK nuevo encima: conserva historial y vinculación.

### Vincular con el PC

1. En el PC: **Configuración > Móvil**, activa la casilla y pulsa **Permitir en el cortafuegos**. Windows pedirá permiso de administrador; solo se abre para tu red local.
2. Pulsa **Vincular móvil…**.
3. En el móvil: **Ajustes > Tu PC > Escanear código**.

Después, elige un juego en el móvil y el PC lo publicará. Pausar, reanudar y detener funcionan desde los dos sitios. Las partidas iniciadas en el móvil no se detienen por falta de señal HDMI, porque en modo portátil no la hay; al volver al dock, la señal vuelve a contar.

Para retirar el acceso a un móvil, pulsa **Desvincular** en el PC.

### Sin el PC

Con el PC apagado, el móvil puede publicar por sí solo mediante el SDK oficial de Discord. Lo recomendable es conectar tu cuenta en **Ajustes > Discord > Conectar con Discord**: la página oficial de Discord se abre en una pestaña y ya no necesitas su app. Mientras juegas, LinkPulse mantiene la conexión también con la pantalla apagada, lo que gasta algo más de batería. Si prefieres no conectarla, basta con tener la app de Discord instalada en el móvil con la sesión iniciada. Elige un juego y, cuando Discord lo acepte, verás «Enviado a Discord». Si no sale en tu perfil, pulsa **¿No aparece en tu perfil?** y sigue los pasos: activar «Compartir mi actividad» en Discord y cerrar Discord del todo. Puedes cerrar la app: la notificación mantiene la partida y permite pausarla o detenerla. El tiempo jugado pasa al historial del PC cuando se conecte.

Si la partida se corta con la pantalla apagada, quita la restricción de batería a **LinkPulse** y a **Discord** en los ajustes de Android.

En **Ajustes > Discord > Quién lo muestra**, «Automático» usa el PC cuando está conectado y el móvil cuando no. Nunca publican los dos a la vez.

**Botón en los ajustes rápidos:** en **Ajustes > Partidas** pulsa **Añadir el botón** (Android 13 o posterior) o arrástralo desde el editor de ese panel. Detiene la partida del móvil o vuelve al último juego sin abrir la app.

## 6. Personalizar

En **Configuración > Apariencia** (en el móvil, **Ajustes > Apariencia**):

- **Tema**: claro, oscuro, negro o el que use el sistema.
- **Color**: 17 combinaciones, 9 de ellas inspiradas en videojuegos; **Color del juego**, que cambia con la portada del que elijas; o **A tu gusto**, con el tono que quieras.
- **Fondo**: liso, degradado o la portada del juego difuminada.
- **Portadas**: pequeñas, medianas o grandes.
- **Animaciones**: elige su ritmo o quítalas. Si las desactivaste en Windows o Android, la aplicación lo respeta.
- **Esquinas**, **paneles** (más o menos transparentes) y **tamaño del texto**.
- **Mis temas**: guarda el aspecto de ahora y vuelve a él cuando quieras. **Compartir** da un código que empieza por «LP1.»; quien lo reciba lo pega en **Importar**.
- **Personalizar Inicio**: qué bloques se ven y en qué orden, también tus listas.
- **Icono de la app** (Android): seis para elegir. Cambia al salir de la app y, si la tenías en la pantalla de inicio, puede que tengas que ponerla otra vez.

La ventana del PC recuerda su tamaño y se adapta: si es estrecha, el menú se queda en iconos. En el móvil, al girarlo o en una tableta, el menú pasa a un lado.

Cada dispositivo guarda su propia apariencia. Los favoritos, el historial, las fichas, las listas, los filtros, los perfiles, el código de amigo y los temas guardados sí se comparten entre el móvil y el PC cuando están conectados.

## 7. Si algo falla

| Qué ves | Qué hacer |
|---|---|
| Discord está cerrado | Conecta tu cuenta en Configuración > Discord o abre Discord de escritorio. Si Discord se ejecuta como administrador, ábrelo de forma normal. |
| Aparece «Vuelve a conectar tu cuenta» | El permiso caducó o lo quitaste en Discord. Pulsa «Volver a conectar». |
| Discord no reconoce LinkPulse | Instala la última versión. |
| Conectado, pero no se ve en el perfil | Revisa «Compartir mi actividad» y que no estés en modo invisible. |
| Se ve el nombre de la aplicación en vez del juego | Discord no aceptó el título personalizado; el juego aparece en la línea siguiente. |
| El móvil dice «Enviado a Discord», pero no se ve | En Discord: Configuración > Contenido y redes sociales > Compartir mi actividad. Después, pulsa «Detener» en LinkPulse, fuerza el cierre de Discord, ábrelo y elige otra vez el juego. Si sigue sin verse, repítelo. |
| Detuviste la partida y Discord la sigue mostrando | Pasa si Discord se cerró a la fuerza con la partida en marcha: su servidor la conserva un rato. Desaparece sola; mientras tanto, elegir otro juego lo muestra correctamente. |
| El móvil no encuentra el PC | Usa la misma red Wi-Fi (no la de invitados), deja la aplicación del PC abierta y pulsa «Permitir en el cortafuegos». |
| Discord no responde | Está abierto, pero no contesta. Ciérralo del todo desde su icono junto al reloj y ábrelo de nuevo. |
| «Otro programa está usando la capturadora» | Cierra OBS, o la app Cámara. La consola se abrirá sola. |
| Windows bloquea el sonido de la capturadora | Windows > Privacidad y seguridad > Micrófono: permite el acceso a aplicaciones de escritorio. |
| Error de captura | Windows > Privacidad y seguridad > Cámara: permite el acceso a aplicaciones de escritorio. |

Diagnóstico desde la carpeta del programa (`%LOCALAPPDATA%\Programs\LinkPulse`, o `Switch 2 Discord Presence` si la instalaste antes de la 1.4.0):

```powershell
.\Diagnostico.exe discord
```

```powershell
.\Diagnostico.exe capturadoras --formatos
```

```powershell
.\Diagnostico.exe medir
```

```powershell
.\Diagnostico.exe consola
```

El último abre la consola en una ventana, mide imagen, color y sonido en cada modo de tu capturadora y guarda un informe. Si hay un monitor conectado al portátil, la prueba se abre en él. Cierra antes OBS y la página Consola, y deja la consola en una pantalla quieta, como un menú o el juego en pausa: así puede comparar los colores de cada modo y decirte qué ajuste los iguala. No guarda imagen ni sonido.

El primero publica dos juegos seguidos en tu perfil durante unos 30 segundos y muestra qué respondió Discord. Tus datos y los registros están en `%LOCALAPPDATA%\Switch2DiscordPresence`.

Si vas a compartir un registro, revísalo antes: contiene los juegos que publicaste, el nombre de tu móvil y rutas de Windows que pueden incluir tu usuario.
