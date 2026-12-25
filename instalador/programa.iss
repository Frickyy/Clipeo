; Instala un solo programa, sin preguntar nada. Lo corre instalador.iss, que es el que se ve; también pone el desinstalador.
; ISCC /DApp=Clipeo /DBin=carpeta con el programa ya compilado. Con /DPRUEBA no toca la instalación de verdad.
#if App == "Clipeo"
  #define Guid "6E0B7B0C-6B0E-4C57-9E1D-2B7A6C1F0C11"
  #define Que "Guarda los últimos segundos de tu partida"
  #define Ini "clipeo.ini"
  #define Ajustes "tus ajustes y tu voz guardada"
#elif App == "Vistazo"
  #define Guid "A3D4F6A2-1C58-4B1B-8F0E-7D3E5B9A2C22"
  #define Que "Reproductor de video y audio y visor de fotos"
  #define Ini "vistazo.ini"
  #define Ajustes "tus ajustes"
#else
  #define Guid "D91C2E57-5F3A-4E0C-B6A4-4C8F1E7D3B33"
  #define Que "Editor simple para clips de juegos"
  #define Ini "cortazo.ini"
  #define Ajustes "tus ajustes"
#endif
#ifdef PRUEBA
  #define Nombre App + " (prueba)"
  #define Clave App + "Prueba.exe"
  #define Id App + "-prueba"
  #define Viejo App + "-viejo-prueba"
#else
  #define Nombre App
  #define Clave App + ".exe"
  #define Id "{{" + Guid + "}"
  #define Viejo App
#endif
#define Exe App + ".exe"
#define Largo GetVersionNumbersString(Bin + "\" + Exe)
#define Version Copy(Largo, 1, Len(Largo) - 4)

[Setup]
AppId={#Id}
AppName={#Nombre}
AppVersion={#Version}
AppPublisher=Frickyy
AppPublisherURL=https://github.com/Frickyy/{#App}
AppSupportURL=https://github.com/Frickyy/{#App}/issues
VersionInfoVersion={#Largo}
VersionInfoDescription=Instalador de {#App}
DefaultDirName={localappdata}\Programs\{#Nombre}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
ChangesAssociations={#App == "Clipeo" ? "no" : "yes"}
CloseApplications=yes
RestartApplications=no
OutputBaseFilename={#App}
SetupIconFile={#App}.ico
UninstallDisplayName={#Nombre}
UninstallDisplayIcon={app}\{#Exe}
WizardStyle=modern dark
WizardBackColor=#14161a
Compression=lzma2/max
SolidCompression=yes

[Languages]
Name: es; MessagesFile: "compiler:Languages\Spanish.isl"

[Tasks]
Name: escritorio; Description: "Poner un acceso directo en el escritorio"

[Files]
Source: "{#Bin}\{#Exe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Bin}\{#Exe}.config"; DestDir: "{app}"; Flags: ignoreversion
#if App == "Clipeo"
Source: "{#Bin}\voz.onnx"; DestDir: "{app}"; Flags: ignoreversion
#endif
#if App == "Vistazo"
; Antes se llamaba Reproductor.exe. Si Windows todavía abre los archivos con ese, que sea esta misma versión.
Source: "{#Bin}\{#Exe}"; DestDir: "{app}"; DestName: "Reproductor.exe"; Flags: ignoreversion onlyifdestfileexists
Source: "{#Bin}\{#Exe}.config"; DestDir: "{app}"; DestName: "Reproductor.exe.config"; Flags: ignoreversion onlyifdestfileexists
#endif

[Icons]
Name: "{autoprograms}\{#Nombre}"; Filename: "{app}\{#Exe}"; WorkingDir: "{app}"; Comment: "{#Que}"
Name: "{autodesktop}\{#Nombre}"; Filename: "{app}\{#Exe}"; WorkingDir: "{app}"; Tasks: escritorio

#if App != "Clipeo"
[Registry]
; Para que salga en «Abrir con». No cambia con qué se abren los archivos.
#define Raiz "Software\Classes\Applications\" + Clave
Root: HKCU; Subkey: "{#Raiz}"; ValueType: string; ValueName: "FriendlyAppName"; ValueData: "{#Nombre}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "{#Raiz}\DefaultIcon"; ValueType: string; ValueData: "{app}\{#Exe},0"
Root: HKCU; Subkey: "{#Raiz}\shell\open\command"; ValueType: string; ValueData: """{app}\{#Exe}"" ""%1"""
#define Tipo(str T) "Root: HKCU; Subkey: """ + Raiz + "\SupportedTypes""; ValueType: string; ValueName: ""." + T + """; ValueData: """"" + NewLine
#define Tipos(str L) Pos(" ", L) == 0 ? Tipo(L) : Tipo(Copy(L, 1, Pos(" ", L) - 1)) + Tipos(Copy(L, Pos(" ", L) + 1))
#emit Tipos("mp4 m4v mov mkv webm avi wmv mpg mpeg ts mts m2ts 3gp")
#if App == "Vistazo"
#emit Tipos("jpg jpeg jfif png gif bmp webp tif tiff heic heif avif jxl mp3 m4a aac flac wav wma ogg opus aif aiff amr")
#endif
#endif

[Code]
{ Si está abierto el de esa ruta. }
function Abierto(Ruta: String): Boolean;
var
  Buscador, Wmi, Lista: Variant;
  I: Integer;
begin
  Result := False;
  try
    Buscador := CreateOleObject('WbemScripting.SWbemLocator');
    Wmi := Buscador.ConnectServer('.', 'root\cimv2');
    Lista := Wmi.ExecQuery('SELECT ExecutablePath FROM Win32_Process WHERE Name="{#Exe}"');
    for I := 0 to Lista.Count - 1 do
      if not VarIsNull(Lista.ItemIndex(I).ExecutablePath) then
        if CompareText(Lista.ItemIndex(I).ExecutablePath, Ruta) = 0 then Result := True;
  except
    Log('No se pudo mirar si está abierto: ' + GetExceptionMessage);
  end;
end;

{ Lo que se registró a mano antes de que hubiera instalador, si es de esta misma carpeta: quedaría dos veces en la lista de Windows. }
procedure CurStepChanged(Step: TSetupStep);
var
  D: String;
begin
  if (Step = ssPostInstall) and RegQueryStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#Viejo}', 'InstallLocation', D)
    and (CompareText(RemoveBackslash(D), ExpandConstant('{app}')) = 0) then
  begin
    RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#Viejo}');
    DeleteFile(ExpandConstant('{app}\desinstalar.ps1'));
  end;
end;

#if App == "Clipeo"
{ Le pide a Clipeo que se cierre y espera a que termine de guardar. Solo si es el de esta carpeta. }
function Cerrar: Boolean;
var
  Ruta: String;
  R, I: Integer;
begin
  Ruta := ExpandConstant('{app}\{#Exe}');
  if Abierto(Ruta) then
  begin
    Exec(Ruta, '--exit', '', SW_HIDE, ewWaitUntilTerminated, R);
    for I := 1 to 40 do
    begin
      if not Abierto(Ruta) then break;
      Sleep(500);
    end;
  end;
  Result := not Abierto(Ruta);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if not Cerrar then Result := 'Clipeo sigue abierto. Elegí Salir en su ícono, junto al reloj, y volvé a intentar.';
end;

function InitializeUninstall: Boolean;
var
  T: AnsiString;
begin
  Result := True;
  if LoadStringFromFile(ExpandConstant('{app}\clipeo.ini'), T) and ((Pos('cs2_auto=1', String(T)) > 0) or (Pos('rocket_auto=1', String(T)) > 0)) then
    Result := SuppressibleMsgBox('Tenés prendidos los clips automáticos.' + #13#10#13#10
      + 'Conviene abrir Clipeo antes, apagarlos y tocar Aplicar cambios: así saca lo que puso en CS2 y en Rocket League.' + #13#10#13#10
      + '¿Desinstalar igual?', mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDYES) = IDYES;
  if Result and not Cerrar then
  begin
    SuppressibleMsgBox('Clipeo sigue abierto. Elegí Salir en su ícono, junto al reloj, y volvé a intentar.', mbError, MB_OK, IDOK);
    Result := False;
  end;
end;
#else
function InitializeUninstall: Boolean;
begin
  Result := True;
  while Result and Abierto(ExpandConstant('{app}\{#Exe}')) do
    Result := SuppressibleMsgBox('{#App} está abierto. Cerralo y tocá Reintentar.', mbError, MB_RETRYCANCEL, IDCANCEL) = IDRETRY;
end;
#endif

procedure CurUninstallStepChanged(Step: TUninstallStep);
#if App == "Clipeo"
var
  V: String;
#endif
begin
  if Step <> usPostUninstall then exit;
#if App == "Clipeo"
  if RegQueryStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'Clipeo', V) and
    (Pos(Lowercase(ExpandConstant('{app}\{#Exe}')), Lowercase(V)) > 0) then
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'Clipeo');
#endif
  if FileExists(ExpandConstant('{app}\{#Ini}')) and
    (SuppressibleMsgBox('¿Borrar también {#Ajustes}?' + #13#10#13#10 + 'Tus archivos no se tocan.', mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES) then
  begin
    DeleteFile(ExpandConstant('{app}\{#Ini}'));
#if App == "Clipeo"
    DeleteFile(ExpandConstant('{app}\huella.txt'));
#endif
  end;
  RemoveDir(ExpandConstant('{app}'));
end;
