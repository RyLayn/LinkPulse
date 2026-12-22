# Guía de uso de LinkPulse

## 1. Instalar

Haz doble clic en `LinkPulse-Setup-X.Y.Z.exe` y sigue el asistente. No pide permisos de administrador ni necesita .NET.

Puedes elegir si arranca con Windows y si quieres un acceso en el escritorio. Como el programa no está firmado, Windows SmartScreen puede avisar la primera vez.

**Actualizar:** ejecuta el instalador nuevo encima, sin desinstalar. Cierra la aplicación guardando la sesión, cambia el programa y conserva biblioteca, historial, ajustes y calibración. La versión instalada se ve en **Configuración > Acerca de**.

**Si vienes de Switch 2 Discord Presence:** es la misma aplicación con otro nombre. Se actualiza encima, conserva tus datos y cambia los accesos directos. Si la tenías anclada en la barra de tareas, ese acceso puede conservar el nombre antiguo; vuelve a anclarla.

**Desinstalar:** Configuración de Windows > Aplicaciones > LinkPulse. Te pregunta si también quieres borrar tus datos.

Si usaste **Permitir en el cortafuegos**, la regla queda en Windows porque quitarla requiere permiso de administrador. Puedes borrarla desde un PowerShell de administrador:

```powershell
netsh advfirewall firewall delete rule name="LinkPulse (red local)"
```

## 2. Conectar con Discord

No hay que configurar nada ni crear cuentas. LinkPulse usa el Discord que tengas abierto en el PC, con tu sesión, y nunca pide contraseñas.

En Discord, comprueba que está activado **Ajustes de usuario > Privacidad de actividad > Compartir mi actividad**. Usa Discord de escritorio: la versión web no admite esta función.

## 3. Publicar un juego

Abre **Biblioteca**, escribe el nombre y haz clic en la portada. Se publica al momento. Si eliges otro, lo sustituye y guarda la sesión anterior.

- **Clic derecho** en una portada: favoritos, editar, cambiar portada o eliminar un juego tuyo.
- **Añadir juego**: para títulos que no estén en el catálogo. La portada debe ser una URL `https` pública, porque Discord la descarga de Internet; un archivo de tu PC no sirve.
- **Novedades** muestra lo que ha salido en los últimos tres meses y **Próximos**, lo que está por salir. Los nombres y las portadas vienen de la web de Nintendo: el PC y el móvil buscan solos los juegos nuevos dos veces al día, sin actualizar la aplicación.
- **DETENER ACTIVIDAD** la quita de Discord y guarda la sesión. **Pausar** la oculta y detiene el tiempo sin cerrar la sesión.
- Al cerrar la ventana, sigue en la bandeja. Para salir del todo: clic derecho en el icono > **Cerrar**.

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

Con el PC apagado, el móvil puede publicar por sí solo mediante el SDK oficial de Discord. Solo hace falta tener la app de Discord instalada en el móvil con la sesión iniciada; no hay que vincular nada ni escribir contraseñas. Elige un juego y, cuando Discord lo acepte, verás «Enviado a Discord». Si no sale en tu perfil, pulsa **¿No aparece en tu perfil?** y sigue los pasos: activar «Compartir mi actividad» en Discord y cerrar Discord del todo. Puedes cerrar la app: la notificación mantiene la partida y permite pausarla o detenerla. El tiempo jugado pasa al historial del PC cuando se conecte.

Si la partida se corta con la pantalla apagada, quita la restricción de batería a **LinkPulse** y a **Discord** en los ajustes de Android.

En **Ajustes > Discord > Quién lo muestra**, «Automático» usa el PC cuando está conectado y el móvil cuando no. Nunca publican los dos a la vez.

## 6. Personalizar

En **Configuración > Apariencia** (en el móvil, **Ajustes > Apariencia**):

- **Tema**: claro, oscuro, negro o el que use el sistema.
- **Color**: 17 combinaciones, 9 de ellas inspiradas en videojuegos; **Color del juego**, que cambia con la portada del que elijas; o **A tu gusto**, con el tono que quieras.
- **Fondo**: liso, degradado o la portada del juego difuminada.
- **Portadas**: pequeñas, medianas o grandes.
- **Animaciones**: se pueden quitar. Si las desactivaste en Windows o Android, la aplicación lo respeta.

La ventana del PC recuerda su tamaño y se adapta: si es estrecha, el menú se queda en iconos. En el móvil, al girarlo o en una tableta, el menú pasa a un lado.

Cada dispositivo guarda su propia apariencia. Los favoritos sí se comparten entre el móvil y el PC cuando están conectados.

## 7. Si algo falla

| Qué ves | Qué hacer |
|---|---|
| Discord está cerrado | Abre Discord de escritorio. Si Discord se ejecuta como administrador, ábrelo de forma normal. |
| Discord no reconoce LinkPulse | Instala la última versión. |
| Conectado, pero no se ve en el perfil | Revisa «Compartir mi actividad» y que no estés en modo invisible. |
| Se ve el nombre de la aplicación en vez del juego | Discord no aceptó el título personalizado; el juego aparece en la línea siguiente. |
| El móvil dice «Enviado a Discord», pero no se ve | En Discord: Configuración > Contenido y redes sociales > Compartir mi actividad. Después, pulsa «Detener» en LinkPulse, fuerza el cierre de Discord, ábrelo y elige otra vez el juego. Si sigue sin verse, repítelo. |
| Detuviste la partida y Discord la sigue mostrando | Pasa si Discord se cerró a la fuerza con la partida en marcha: su servidor la conserva un rato. Desaparece sola; mientras tanto, elegir otro juego lo muestra correctamente. |
| El móvil no encuentra el PC | Usa la misma red Wi-Fi (no la de invitados), deja la aplicación del PC abierta y pulsa «Permitir en el cortafuegos». |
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

El primero publica dos juegos seguidos en tu perfil durante unos 30 segundos y muestra qué respondió Discord. Tus datos y los registros están en `%LOCALAPPDATA%\Switch2DiscordPresence`.

Si vas a compartir un registro, revísalo antes: contiene los juegos que publicaste, el nombre de tu móvil y rutas de Windows que pueden incluir tu usuario.
