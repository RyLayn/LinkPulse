# Compilar y publicar

## Compilar

Requiere el SDK de .NET 10.

```powershell
dotnet run --project src/Switch2Presence.App
```

```powershell
dotnet test tests/Switch2Presence.Tests
```

## Crear una versión nueva

Después de cualquier cambio:

```powershell
powershell -ExecutionPolicy Bypass -File tools\publicar.ps1
```

Pasa las pruebas, sube la versión (1.0.3 → 1.0.4) y crea `dist\LinkPulse-Setup-1.0.4.exe` y `dist\LinkPulse-Android-1.0.4.apk`. Al terminar, borra de `dist` los instaladores y APK de versiones anteriores. Si algo falla, no crea nada ni cambia la versión.

| Opción | Efecto |
|---|---|
| `-Instalar` | Al terminar, actualiza la copia instalada en este PC |
| `-Version 1.1.0` | Fija la versión |
| `-SinPruebas` | Omite las pruebas |
| `-SinAndroid` | Crea solo el instalador de Windows |

### Android

Necesita JDK 17 o posterior y el SDK de Android (plataforma 37.2). La ruta del SDK va en `android/local.properties`.

- **Clave de firma:** está en `%USERPROFILE%\.switch2presence`, fuera del proyecto. Guarda una copia en un lugar seguro y no la compartas: sin ella, el móvil no acepta actualizaciones y hay que desinstalar la app.
- **SDK de Discord:** para publicar sin el PC, copia `discord_partner_sdk.aar` (versión 1.10 o posterior) en `android/app/libs`. Se descarga del portal de desarrolladores de Discord y no debe subirse al repositorio (ya está en `.gitignore`). Si falta, el APK se crea igual, pero solo muestra el juego a través del PC. Para conectar la cuenta en Windows, copia también `discord_partner_sdk.dll` (en el ZIP de C++, carpeta `bin/release`) en `src/Switch2Presence.Core/sdk`. Sin ella, la aplicación funciona igual con Discord abierto y no ofrece conectar la cuenta.

Necesita [Inno Setup 6](https://jrsoftware.org/isinfo.php): `winget install --id JRSoftware.InnoSetup --exact --scope user`. El instalador se define en `installer/LinkPulse.iss`. No cambies su `AppId`: identifica el programa entre versiones.

| Carpeta | Contenido |
|---|---|
| `src/Switch2Presence.Core` | Lógica sin interfaz: `Discord`, `Library`, `Covers`, `Sessions`, `Capture`, `Data`, `Infrastructure` |
| `src/Switch2Presence.App` | Interfaz WPF y bandeja del sistema |
| `android` | App de Android (Kotlin y Jetpack Compose) |
| `src/Switch2Presence.Diagnostics` | Diagnóstico de consola para el Discord y la capturadora reales |
| `tests` | Pruebas automáticas |
| `data` | Catálogo inicial (20.665 juegos) |
| `assets` | Icono, banner e imágenes de GitHub |
| `tools`, `installer` | Generación del catálogo, icono, paquete e instalador |

## Aplicación de Discord

LinkPulse se identifica ante Discord con un Application ID, el mismo para todos sus usuarios. No es una contraseña ni da acceso a ninguna cuenta, pero las [condiciones de Discord](https://support-dev.discord.com/hc/en-us/articles/8562894815383-Discord-Developer-Terms-of-Service) lo consideran una credencial del desarrollador y no permiten incluirlo en proyectos de código abierto. Por eso no está en el repositorio: se añade al compilar.

Para compilar tu propia copia:

1. Crea una aplicación en el [portal de Discord](https://discord.com/developers/applications). Su nombre se ve en el modo compatible.
2. Guarda su Application ID, solo el número, en `%USERPROFILE%\.switch2presence\discord-app-id.txt`.
3. Para que se pueda conectar la cuenta, abre **OAuth2**, activa **Public Client** («Cliente público» con el portal en español) (LinkPulse no tiene servidor donde guardar un secreto) y añade estos **Redirects**, con tu Application ID en el segundo:
   - `http://127.0.0.1/callback` (Windows)
   - `discord-APPLICATION_ID:/authorize/callback` (Android)

Sin ese archivo todo compila y las pruebas pasan, pero no se publica nada en Discord. En el PC puedes probar otro sin compilar: escríbelo en `DiscordApplicationId`, en `configuracion.json`.

No borres la aplicación del portal mientras haya gente usando LinkPulse: dejaría de funcionar para todos.

## Icono e imágenes

Las imágenes originales están en `assets`. Si cambias `icon.png` o `tray-icon.png`, ejecuta `python tools/make_icon.py` para regenerar los iconos de Windows, del instalador y de Android. Hasta 32 px se usa el simplificado, porque el detallado no se distingue.

## Nombres internos

La aplicación se llamó Switch 2 Discord Presence hasta la versión 1.3.0. Estos nombres no deben cambiar, porque permiten actualizar sin perder datos: `AppId` del instalador, `Switch2DiscordPresence.exe`, la carpeta `%LOCALAPPDATA%\Switch2DiscordPresence` y el paquete Android `com.switch2presence.mobile`.
