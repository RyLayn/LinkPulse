# Prueba, compila y crea en dist\ el instalador de Windows y el APK de Android. Cada ejecución sube sola la última cifra de la versión.
#   publicar.ps1                    1.0.3 -> 1.0.4
#   publicar.ps1 -Version 1.1.0     fija la versión
#   publicar.ps1 -Instalar          al terminar, actualiza la copia instalada en este PC
#   publicar.ps1 -SinAndroid        solo el instalador de Windows
param([ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version, [switch]$Instalar, [switch]$SinPruebas, [switch]$SinAndroid)
$ErrorActionPreference = 'Stop'
$raiz = Split-Path $PSScriptRoot
$dist = Join-Path $raiz 'dist'; $app = Join-Path $dist 'app'; $props = Join-Path $raiz 'Directory.Build.props'
$texto = [IO.File]::ReadAllText($props)
$actual = [version][regex]::Match($texto, '<Version>(.+?)</Version>').Groups[1].Value
if (-not $Version) { $Version = '{0}.{1}.{2}' -f $actual.Major, $actual.Minor, ($actual.Build + 1) }
elseif ([version]$Version -lt $actual) { throw "La versión $Version es anterior a la actual ($actual)." }

$iscc = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe" | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Falta Inno Setup 6. Instálalo con: winget install --id JRSoftware.InnoSetup --exact --scope user' }

if (-not (Test-Path "$raiz\src\Switch2Presence.Core\sdk\discord_partner_sdk.dll")) { Write-Warning 'Falta el SDK de Discord en src\Switch2Presence.Core\sdk: la aplicación de Windows necesitará Discord abierto.' }
if (-not $SinPruebas) {
    Write-Host 'Ejecutando pruebas...'
    dotnet test "$raiz\tests\Switch2Presence.Tests" -c Release -nologo -v q
    if ($LASTEXITCODE) { throw 'Hay pruebas con error: no se crea el instalador.' }
}
if (-not $SinAndroid) {
    Write-Host 'Compilando la aplicación de Android...'
    $android = "$raiz\android"
    $firma = "$env:USERPROFILE\.switch2presence\firma.properties"
    if (-not (Test-Path $firma)) { throw "Falta la clave de firma ($firma). Sin ella el móvil no acepta la actualización. Recupera tu copia o usa -SinAndroid." }
    if (-not (Test-Path "$android\app\libs\discord_partner_sdk.aar")) { Write-Warning 'Falta el SDK de Discord en android\app\libs: el APK solo mostrará el juego a través del PC.' }
    $tareas = @(':app:assembleRelease'); if (-not $SinPruebas) { $tareas = @(':app:testDebugUnitTest') + $tareas }
    & "$android\gradlew.bat" -p $android @tareas "-PappVersion=$Version" --console=plain -q
    if ($LASTEXITCODE) { throw 'Falló la aplicación de Android.' }
    $apk = "$dist\LinkPulse-Android-$Version.apk"
    New-Item $dist -ItemType Directory -Force | Out-Null
    Copy-Item "$android\app\build\outputs\apk\release\app-release.apk" $apk -Force
}
Write-Host "Compilando la versión $Version..."
if (Test-Path $app) { Remove-Item $app -Recurse -Force }
$comunes = '-c', 'Release', '-r', 'win-x64', '--self-contained', "-p:Version=$Version", '-p:PublishReadyToRun=true', '-p:DebugType=none', '-nologo', '-v', 'q'
dotnet publish "$raiz\src\Switch2Presence.App" @comunes -o $app
if ($LASTEXITCODE) { throw 'Falló la compilación de la aplicación.' }
# El diagnóstico comparte los archivos de .NET de la aplicación.
dotnet publish "$raiz\src\Switch2Presence.Diagnostics" @comunes -o "$dist\diagnostico"
if ($LASTEXITCODE) { throw 'Falló la compilación del diagnóstico.' }
Copy-Item "$dist\diagnostico\Diagnostico.*" $app
Remove-Item "$dist\diagnostico" -Recurse -Force
Copy-Item "$raiz\docs\GUIA.md", "$raiz\THIRD-PARTY.md", "$raiz\android\app\src\main\assets\avisos-discord-sdk.txt" $app

Write-Host 'Creando el instalador...'
& $iscc /Qp "/DVersion=$Version" "/DOrigen=$app" "$raiz\installer\LinkPulse.iss"
if ($LASTEXITCODE) { throw 'Falló la creación del instalador.' }
# La versión solo se guarda si todo salió bien.
[IO.File]::WriteAllText($props, ($texto -replace '<Version>.+?</Version>', "<Version>$Version</Version>"))
$setup = Get-Item "$dist\LinkPulse-Setup-$Version.exe"
Write-Host ('Listo: {0} ({1:0.0} MB)' -f $setup.FullName, ($setup.Length / 1MB))
# En dist solo queda la última versión.
Get-ChildItem $dist -File | Where-Object { $_.Name -match '^(LinkPulse|Switch2DiscordPresence|Switch2Presence)-(Setup|Android)-\d+\.\d+\.\d+\.(exe|apk)$' -and $_.Name -notlike "*-$Version.*" -and ($_.Extension -eq '.exe' -or $apk) } | ForEach-Object { Write-Host "Borrada la versión anterior: $($_.Name)"; Remove-Item $_.FullName }
if ($apk) { Write-Host ('Android: {0} ({1:0.0} MB)' -f $apk, ((Get-Item $apk).Length / 1MB)) }
if ($Instalar) {
    Write-Host 'Actualizando la copia instalada...'
    # Sin -Wait: esperaría también a la aplicación que el instalador vuelve a abrir.
    $p = Start-Process $setup.FullName '/SILENT' -PassThru; $null = $p.Handle; $p.WaitForExit()
    if ($p.ExitCode) { throw "El instalador terminó con el código $($p.ExitCode)." }
    Write-Host "Versión $Version instalada."
}
