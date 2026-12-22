; Instalador de LinkPulse. Se compila con tools\publicar.ps1, que pasa Version y Origen.
#ifndef Version
  #error Compila con tools\publicar.ps1
#endif
#define Nombre "LinkPulse"
; Nombre hasta la 1.3.0: solo sirve para retirar sus accesos directos.
#define NombreAntiguo "Switch 2 Discord Presence"
; El ejecutable, ValorRun y la carpeta de datos conservan el nombre antiguo para poder actualizar.
#define Exe "Switch2DiscordPresence.exe"
#define ClaveRun "Software\Microsoft\Windows\CurrentVersion\Run"
#define ValorRun "Switch2DiscordPresence"

[Setup]
; No cambies AppId: es lo que permite que una versión nueva actualice la anterior.
AppId={{6E0C7B52-3A5D-4C0F-9B7E-2D51A8F4C9E3}
AppName={#Nombre}
AppVersion={#Version}
AppVerName={#Nombre} {#Version}
AppPublisher=RyLayn
VersionInfoVersion={#Version}
DefaultDirName={localappdata}\Programs\{#Nombre}
PrivilegesRequired=lowest
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
DisableWelcomePage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
WizardStyle=modern dynamic
SetupIconFile=..\src\Switch2Presence.App\Assets\app.ico
WizardSmallImageFile=icono.png
WizardSmallImageFileDynamicDark=icono.png
UninstallDisplayIcon={app}\{#Exe}
UninstallDisplayName={#Nombre}
OutputDir=..\dist
OutputBaseFilename=LinkPulse-Setup-{#Version}
Compression=lzma2/max
SolidCompression=yes
LZMAUseSeparateProcess=yes
SetupMutex=Switch2DiscordPresence.Setup
SetupLogging=yes

[Languages]
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"

[Messages]
es.WizardSelectTasks=Opciones
es.SelectTasksDesc=Podrás cambiar el inicio con Windows más adelante, en Configuración.
es.SelectTasksLabel2=Elige lo que quieras y pulsa Siguiente para instalar.
es.WizardReady=Actualizar a la versión {#Version}
es.ReadyLabel1=Se actualizará {#Nombre}. Tus juegos, historial y ajustes se conservan.
es.ReadyLabel2b=Si la aplicación está abierta, se cerrará guardando la sesión. Pulsa Instalar para continuar.

[CustomMessages]
es.Cerrando=Cerrando la versión abierta y guardando la sesión...
es.BorrarDatos=¿Quieres borrar también tu biblioteca, historial, ajustes y portadas?%n%nSi eliges No, los conservarás por si vuelves a instalar la aplicación.

[Tasks]
; Solo en la primera instalación. Al actualizar se respeta lo que tengas en Configuración.
Name: "inicio"; Description: "Iniciar con Windows, minimizada en la bandeja"; Check: EsPrimeraVez
Name: "escritorio"; Description: "Crear un acceso directo en el escritorio"; Flags: unchecked; Check: EsPrimeraVez

[InstallDelete]
; Restos de versiones anteriores, para no mezclar bibliotecas.
Type: files; Name: "{app}\*.dll"
Type: files; Name: "{app}\desinstalar.ps1"
Type: files; Name: "{autoprograms}\{#NombreAntiguo}.lnk"
Type: files; Name: "{autodesktop}\{#NombreAntiguo}.lnk"

[Files]
Source: "{#Origen}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#Nombre}"; Filename: "{app}\{#Exe}"
Name: "{autodesktop}\{#Nombre}"; Filename: "{app}\{#Exe}"; Tasks: escritorio
Name: "{autodesktop}\{#Nombre}"; Filename: "{app}\{#Exe}"; Check: TeniaEscritorio

[Registry]
Root: HKCU; Subkey: "{#ClaveRun}"; ValueType: string; ValueName: "{#ValorRun}"; ValueData: """{app}\{#Exe}"" --minimized"; Tasks: inicio
; Entrada del antiguo Instalar.cmd, para que no aparezca dos veces en Aplicaciones.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Uninstall\Switch2DiscordPresence"; Flags: dontcreatekey deletekey

[Run]
Filename: "{app}\{#Exe}"; Description: "Abrir {#Nombre}"; Flags: nowait postinstall skipifsilent
; En una actualización silenciosa, vuelve a la bandeja si estaba abierta.
Filename: "{app}\{#Exe}"; Parameters: "--minimized"; Flags: nowait; Check: ReabrirEnSilencio

[Code]
var
  PrimeraVez, PrimeraVezSabida, EstabaAbierta, EscritorioAntiguo: Boolean;

function EsPrimeraVez: Boolean;
begin
  if not PrimeraVezSabida then
  begin
    PrimeraVez := not FileExists(ExpandConstant('{app}\{#Exe}'));
    PrimeraVezSabida := True;
  end;
  Result := PrimeraVez;
end;

{ Quien tenía el acceso antiguo en el escritorio recibe el nuevo. }
function TeniaEscritorio: Boolean;
begin
  Result := EscritorioAntiguo;
end;

function ReabrirEnSilencio: Boolean;
begin
  Result := WizardSilent and EstabaAbierta;
end;

{ Pide a la aplicación que se cierre guardando la sesión. La primera versión no entendía esa orden: se cierra a la fuerza. }
procedure CerrarAplicacion;
var
  Codigo: Integer;
begin
  if not FileExists(ExpandConstant('{app}\{#Exe}')) then Exit;
  if not Exec(ExpandConstant('{app}\{#Exe}'), '--exit', '', SW_HIDE, ewWaitUntilTerminated, Codigo) then Codigo := 9;
  Log('Cierre de la aplicación: código ' + IntToStr(Codigo));
  EstabaAbierta := Codigo = 7;
  if (Codigo <> 7) and (Codigo <> 8) then
  begin
    Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#Exe}', '', SW_HIDE, ewWaitUntilTerminated, Codigo);
    EstabaAbierta := Codigo = 0;
    Sleep(1000);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  EsPrimeraVez;
  EscritorioAntiguo := FileExists(ExpandConstant('{autodesktop}\{#NombreAntiguo}.lnk'));
  WizardForm.PreparingLabel.Caption := CustomMessage('Cerrando');
  CerrarAplicacion;
  Result := '';
end;

procedure CurUninstallStepChanged(Paso: TUninstallStep);
var
  Valor, Datos: String;
begin
  if Paso = usUninstall then
  begin
    CerrarAplicacion;
    if RegQueryStringValue(HKCU, '{#ClaveRun}', '{#ValorRun}', Valor) and (Pos(Lowercase(ExpandConstant('{app}\')), Lowercase(Valor)) > 0) then
      RegDeleteValue(HKCU, '{#ClaveRun}', '{#ValorRun}');
  end
  else if Paso = usPostUninstall then
  begin
    Datos := ExpandConstant('{localappdata}\Switch2DiscordPresence');
    if DirExists(Datos) and (SuppressibleMsgBox(CustomMessage('BorrarDatos'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES) then
      DelTree(Datos, True, True, True);
  end;
end;
