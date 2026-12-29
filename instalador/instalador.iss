; La ventana que se ve. Lleva adentro los tres programas (hechos con programa.iss) y corre los que se elijan.
; ISCC /DPrincipal=Clipeo /DSetups=carpeta con Clipeo.exe, Vistazo.exe y Cortazo.exe. Se arma con armar.ps1.
#define Vers(str N) GetVersionNumbersString(Setups + "\" + N + ".exe")
#define Breve(str V) Copy(V, 1, Len(V) - (Copy(V, Len(V) - 3) == ".0.0" ? 4 : 2))
#ifdef PRUEBA
  #define Sufijo " (prueba)"
#else
  #define Sufijo ""
#endif

[Setup]
AppId=Clipeo-Vistazo-Cortazo
AppName={#Principal}{#Sufijo}
AppVersion={#Vers(Principal)}
AppVerName={#Principal}{#Sufijo} {#Breve(Vers(Principal))}
AppPublisher=Frickyy
AppPublisherURL=https://github.com/Frickyy/{#Principal}
VersionInfoVersion={#Vers(Principal)}
VersionInfoDescription={#Principal}
CreateAppDir=no
Uninstallable=no
DisableWelcomePage=yes
DisableReadyPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
CloseApplications=no
OutputBaseFilename={#Principal}-Instalador
SetupIconFile={#Principal}.ico
WizardStyle=modern dark hidebevels
WizardBackColor=#14161a
Compression=lzma2/max
SolidCompression=no

[Languages]
; El primero es el que queda si Windows está en otro idioma.
Name: en; MessagesFile: "compiler:Default.isl"
Name: es; MessagesFile: "compiler:Languages\Spanish.isl"

[Files]
Source: "imagenes\*.png"; Flags: dontcopy
; Ya vienen comprimidos.
Source: "{#Setups}\*.exe"; Flags: dontcopy nocompression

[Code]
const
  Fondo = $1A1614; Tarjeta = $26201D; Campo = $362E2A; Letra = $F2EEEC; Gris = $AFA39C; Naranja = $4A6BFF; Verde = $7EC94A;
  Ancho = 560; Alto = 500;
  Elegir = 0; Permiso = 1; Instalando = 2; Final = 3;

type
  TPrograma = record
    Nombre, Que, Guid, Carpeta, Tiene, Trae: String;
    Estado: Integer; { 0 no está, 1 hay que actualizar, 2 al día, 3 tiene uno más nuevo }
    Si, Bien: Boolean;
    Llave: TBitmapButton;
  end;

var
  P: array [0..2] of TPrograma;
  Hoja: array [0..3] of TPanel;
  Pantalla, Dpi, Hoja0: Integer;
  Escritorio, Ffmpeg, Autorizado, AbrirSi: Boolean;
  LlaveEscritorio, LlaveFfmpeg, LlaveAbrir, BotonInstalar: TBitmapButton;
  TextoEscritorio, TextoFfmpeg, TextoPermiso, TextoPaso, TituloFinal, TextoFinal, TextoAbrir: TLabel;
  Barra: TPanel;

function GetDpiForSystem: Integer; external 'GetDpiForSystem@user32.dll stdcall delayload';

function S(X: Integer): Integer;
begin
  Result := (X * Dpi + 48) div 96;
end;

{ Cada texto va en los dos idiomas. Con Windows en español sale el primero; en cualquier otro, el segundo. }
function L(const Es, En: String): String;
begin
  if ActiveLanguage = 'es' then Result := Es else Result := En;
end;

{ ---- Piezas ---- }

procedure Poner(const Png: TPngImage; const Nombre: String);
var
  E: Integer;
  F: String;
begin
  E := 100;
  while (E < 200) and (E * 96 < Dpi * 100) do E := E + 25;
  F := Nombre + '-' + IntToStr(E) + '.png';
  if not FileExists(ExpandConstant('{tmp}\') + F) then ExtractTemporaryFile(F);
  Png.LoadFromFile(ExpandConstant('{tmp}\') + F);
end;

function Panel(Padre: TWinControl; X, Y, W, H, Color: Integer): TPanel;
begin
  Result := TPanel.Create(WizardForm);
  Result.Parent := Padre;
  Result.StyleElements := [];
  Result.ParentBackground := False;
  Result.BevelOuter := bvNone;
  Result.Color := Color;
  Result.SetBounds(S(X), S(Y), S(W), S(H));
end;

function Texto(Padre: TWinControl; X, Y, W, Alto, Color, Atras: Integer; const Fuente, T: String): TLabel;
begin
  Result := TLabel.Create(WizardForm);
  Result.Parent := Padre;
  Result.StyleElements := [];
  Result.AutoSize := False;
  Result.WordWrap := True;
  Result.Font.Name := Fuente;
  Result.Font.Height := -S(Alto);
  Result.Font.Color := Color;
  Result.Color := Atras;
  Result.Caption := T;
  Result.SetBounds(S(X), S(Y), S(W), S(Alto * 3 div 2 + 2));
end;

function Imagen(Padre: TWinControl; X, Y, W, H: Integer; const Nombre: String): TBitmapImage;
begin
  Result := TBitmapImage.Create(WizardForm);
  Result.Parent := Padre;
  Result.Stretch := True;
  Result.SetBounds(S(X), S(Y), S(W), S(H));
  Poner(Result.PngImage, Nombre);
end;

{ El botón de Inno deja 2 píxeles alrededor para marcar el foco. }
function Boton(Padre: TWinControl; X, Y, W, H, Atras: Integer; const Nombre, Dice: String; Click: TNotifyEvent): TBitmapButton;
begin
  Result := TBitmapButton.Create(WizardForm);
  Result.Parent := Padre;
  Result.Stretch := True;
  Result.BackColor := Atras;
  Result.SetBounds(S(X) - 2, S(Y) - 2, S(W) + 4, S(H) + 4);
  Result.Caption := Dice;
  Result.Cursor := crHand;
  Result.OnClick := Click;
  Poner(Result.PngImage, Nombre);
end;

procedure Mover(B: TBitmapButton; const Nombre: String; Si: Boolean);
begin
  if Si then Poner(B.PngImage, Nombre + '1') else Poner(B.PngImage, Nombre + '0');
  B.Invalidate;
end;

{ ---- Qué hay en la PC ---- }

function Abierto(const Exe: String): String;
var
  Buscador, Wmi, Lista: Variant;
  I: Integer;
begin
  Result := '';
  try
    Buscador := CreateOleObject('WbemScripting.SWbemLocator');
    Wmi := Buscador.ConnectServer('.', 'root\cimv2');
    Lista := Wmi.ExecQuery('SELECT ExecutablePath FROM Win32_Process WHERE Name="' + Exe + '"');
    for I := 0 to Lista.Count - 1 do
      if not VarIsNull(Lista.ItemIndex(I).ExecutablePath) then Result := Lista.ItemIndex(I).ExecutablePath;
  except
    Log('No se pudo mirar qué está abierto: ' + GetExceptionMessage);
  end;
#ifdef PRUEBA
  if Pos('instprueba', Result) = 0 then Result := '';
#endif
end;

{ La carpeta de la ruta que hay entre comillas en un comando del registro. }
function DeComando(const Clave, Valor: String): String;
var
  T: String;
begin
  Result := '';
#ifndef PRUEBA
  if RegQueryStringValue(HKCU, Clave, Valor, T) and (Copy(T, 1, 1) = '"') then
  begin
    Delete(T, 1, 1);
    Result := ExtractFileDir(Copy(T, 1, Pos('"', T) - 1));
  end;
#endif
end;

function Sirve(var D: String; const N: String): Boolean;
begin
  D := RemoveBackslash(D);
  Result := (D <> '') and FileExists(D + '\' + N + '.exe');
end;

{ Instalado, registrado a mano, abierto desde la carpeta del .zip, o el que Windows usa para abrir archivos o al iniciar. }
function Donde(I: Integer): String;
var
  N, U: String;
begin
  N := P[I].Nombre;
  U := 'Software\Microsoft\Windows\CurrentVersion\Uninstall\';
#ifdef PRUEBA
  if RegQueryStringValue(HKCU, U + N + '-prueba_is1', 'InstallLocation', Result) and Sirve(Result, N) then exit;
  if RegQueryStringValue(HKCU, U + N + '-viejo-prueba', 'InstallLocation', Result) and Sirve(Result, N) then exit;
#else
  if RegQueryStringValue(HKCU, U + '{' + P[I].Guid + '}_is1', 'InstallLocation', Result) and Sirve(Result, N) then exit;
  if RegQueryStringValue(HKCU, U + N, 'InstallLocation', Result) and Sirve(Result, N) then exit;
#endif
  Result := ExtractFileDir(Abierto(N + '.exe'));
  if Sirve(Result, N) then exit;
  if N = 'Clipeo' then Result := DeComando('Software\Microsoft\Windows\CurrentVersion\Run', 'Clipeo')
  else Result := DeComando('Software\Classes\Applications\' + N + '.exe\shell\open\command', '');
  if Sirve(Result, N) then exit;
  if N = 'Vistazo' then Result := DeComando('Software\Classes\Applications\Reproductor.exe\shell\open\command', '');
  if not Sirve(Result, N) then Result := '';
end;

function Corta(const V: String): String;
begin
  Result := V;
  while (Length(Result) > 3) and (Copy(Result, Length(Result) - 1, 2) = '.0') and (Pos('.', Copy(Result, 1, Length(Result) - 2)) > 0) do
    Result := Copy(Result, 1, Length(Result) - 2);
end;

function FaltaFfmpeg: Boolean;
var
  Todo, Mas: String;
  I: Integer;
begin
  Todo := GetEnv('PATH');
  if RegQueryStringValue(HKCU, 'Environment', 'Path', Mas) then Todo := Todo + ';' + Mas;
  if RegQueryStringValue(HKLM, 'SYSTEM\CurrentControlSet\Control\Session Manager\Environment', 'Path', Mas) then Todo := Todo + ';' + Mas;
  for I := 0 to 2 do if P[I].Carpeta <> '' then Todo := Todo + ';' + P[I].Carpeta;
  Result := (FileSearch('ffmpeg.exe', Todo) = '') or (ExpandConstant('{param:SINFFMPEG|0}') = '1');
end;

procedure Mirar;
var
  I: Integer;
  A, B: Int64;
begin
  for I := 0 to 2 do
  begin
    P[I].Carpeta := Donde(I);
    P[I].Estado := 0;
    if P[I].Carpeta <> '' then
    begin
      if not GetVersionNumbersString(P[I].Carpeta + '\' + P[I].Nombre + '.exe', P[I].Tiene) then P[I].Tiene := '0.0.0.0';
      StrToVersion(P[I].Tiene, A);
      StrToVersion(P[I].Trae, B);
      if ComparePackedVersion(A, B) < 0 then P[I].Estado := 1
      else if ComparePackedVersion(A, B) = 0 then P[I].Estado := 2
      else P[I].Estado := 3;
    end;
    Log(P[I].Nombre + ': estado ' + IntToStr(P[I].Estado) + ', tiene "' + P[I].Tiene + '" en "' + P[I].Carpeta + '", trae ' + P[I].Trae);
  end;
end;

{ ---- Pantallas ---- }

procedure Mostrar(N: Integer);
var
  I: Integer;
begin
  Pantalla := N;
  for I := 0 to 3 do Hoja[I].Visible := I = N;
end;

function Algo: Boolean;
begin
  Result := P[0].Si or P[1].Si or P[2].Si;
end;

procedure Refrescar;
var
  Hace: Boolean;
begin
  Hace := (P[0].Si and (P[0].Nombre <> 'Vistazo')) or (P[1].Si and (P[1].Nombre <> 'Vistazo')) or (P[2].Si and (P[2].Nombre <> 'Vistazo'));
  if TextoFfmpeg.Visible then
    if Hace then TextoFfmpeg.Caption := L('Instalar ffmpeg, que hace falta para grabar y editar', 'Install ffmpeg, needed to record and edit')
    else TextoFfmpeg.Caption := L('Instalar ffmpeg, para abrir más formatos (opcional)', 'Install ffmpeg, to open more formats (optional)');
  BotonInstalar.Enabled := Algo;
  BotonInstalar.Visible := Algo;
end;

procedure ClickPrograma(Sender: TObject);
var
  I: Integer;
begin
  for I := 0 to 2 do
    if Sender = P[I].Llave then
    begin
      P[I].Si := not P[I].Si;
      Mover(P[I].Llave, 'llave', P[I].Si);
    end;
  Refrescar;
end;

procedure ClickOpcion(Sender: TObject);
begin
  if Sender = LlaveEscritorio then begin Escritorio := not Escritorio; Mover(LlaveEscritorio, 'opcion', Escritorio); end;
  if Sender = LlaveFfmpeg then begin Ffmpeg := not Ffmpeg; Mover(LlaveFfmpeg, 'opcion', Ffmpeg); end;
  if Sender = LlaveAbrir then begin AbrirSi := not AbrirSi; Mover(LlaveAbrir, 'opcion', AbrirSi); end;
end;

procedure ClickSiguiente(Sender: TObject);
begin
  WizardForm.NextButton.OnClick(WizardForm.NextButton);
end;

procedure ClickPermitir(Sender: TObject);
begin
  Autorizado := True;
  ClickSiguiente(Sender);
end;

{ Sin permiso no se actualiza nada. Si había otros para instalar, sigue con esos. }
procedure ClickAhoraNo(Sender: TObject);
var
  I: Integer;
begin
  for I := 0 to 2 do
    if P[I].Estado = 1 then
    begin
      P[I].Si := False;
      Mover(P[I].Llave, 'llave', False);
    end;
  Refrescar;
  Mostrar(Elegir);
  if Algo then ClickSiguiente(Sender);
end;

procedure ClickCancelar(Sender: TObject);
begin
  WizardForm.Close;
end;

procedure Enlace(const Url: String);
var
  R: Integer;
begin
  Log('Abre ' + Url);
  if ExpandConstant('{param:SINENLACES|0}') = '0' then ShellExecAsOriginalUser('open', Url, '', '', SW_SHOWNORMAL, ewNoWait, R);
end;

procedure ClickCafecito(Sender: TObject);
begin
  Enlace('https://cafecito.app/Fricky');
end;

procedure ClickKofi(Sender: TObject);
begin
  Enlace('https://ko-fi.com/Frickyy');
end;

procedure Donar(H: TPanel);
begin
  Texto(H, 28, 446, 46, 13, Gris, Fondo, 'Segoe UI', L('Donar', 'Donate'));
  Boton(H, 76, 436, 92, 38, Fondo, 'cafecito', L('Donar en Cafecito', 'Donate on Cafecito'), @ClickCafecito);
  Boton(H, 176, 436, 70, 38, Fondo, 'kofi', L('Donar en Ko-fi', 'Donate on Ko-fi'), @ClickKofi);
end;

procedure CancelButtonClick(CurPageID: Integer; var Cancel, Confirm: Boolean);
begin
  Confirm := False;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  I: Integer;
  T, A: String;
begin
  Result := True;
  if (CurPageID <> Hoja0) or WizardSilent then exit;
  if not Algo or ((Pantalla = Permiso) and not Autorizado) then
  begin
    Result := False;
    exit;
  end;
  if Autorizado then exit;
  T := '';
  A := '';
  for I := 0 to 2 do
    if P[I].Si and (P[I].Estado = 1) then
    begin
      T := T + P[I].Nombre + L(': de la ', ': from ') + Corta(P[I].Tiene) + L(' a la ', ' to ') + Corta(P[I].Trae) + #13#10;
      if Abierto(P[I].Nombre + '.exe') <> '' then A := A + #13#10 + P[I].Nombre + L(' está abierto: se va a cerrar. Guardá antes lo que estés haciendo.', ' is open: it will be closed. Save what you are doing first.');
    end;
  if T <> '' then
  begin
    TextoPermiso.Caption := T + #13#10 + L('Se reemplaza el programa. Tus ajustes y tus archivos quedan como están.', 'The program gets replaced. Your settings and files stay as they are.') + #13#10 + A;
    Mostrar(Permiso);
    Result := False;
  end;
end;

{ ---- Instalar ---- }

procedure Paso(const T: String; Va, De: Integer);
begin
  TextoPaso.Caption := T;
  Barra.Width := S(504) * Va div De;
  WizardForm.Update;
end;

procedure CurStepChanged(Step: TSetupStep);
var
  I, R, Van, Son: Integer;
  D, Args: String;
begin
  if Step <> ssInstall then exit;
  Mostrar(Instalando);
  Son := 0;
  Van := 0;
  for I := 0 to 2 do if P[I].Si then Son := Son + 2;
  if Ffmpeg then Son := Son + 2;
  if Son = 0 then exit;
  for I := 0 to 2 do
    if P[I].Si then
    begin
      if P[I].Estado = 1 then Paso(L('Actualizando ', 'Updating ') + P[I].Nombre + '...', Van + 1, Son) else Paso(L('Instalando ', 'Installing ') + P[I].Nombre + '...', Van + 1, Son);
      D := P[I].Carpeta;
      if D = '' then D := ExpandConstant('{param:BASE|{localappdata}\Programs}') + '\' + P[I].Nombre;
      Args := '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CURRENTUSER /LANG=' + ActiveLanguage + ' /DIR="' + D + '" /TASKS="';
      if Escritorio and (P[I].Estado <> 1) then Args := Args + 'escritorio';
      ExtractTemporaryFile(P[I].Nombre + '.exe');
      R := -1;
      P[I].Bien := Exec(ExpandConstant('{tmp}\') + P[I].Nombre + '.exe', Args + '"', '', SW_HIDE, ewWaitUntilTerminated, R) and (R = 0);
      Log(P[I].Nombre + ': ' + Args + '" terminó con ' + IntToStr(R));
      if P[I].Bien then P[I].Carpeta := D;
      Van := Van + 2;
      Paso(TextoPaso.Caption, Van, Son);
    end;
  if Ffmpeg then
  begin
    Paso(L('Instalando ffmpeg... Seguí los pasos de la otra ventana si pregunta algo.', 'Installing ffmpeg... Follow the steps in the other window if it asks anything.'), Van + 1, Son);
    Exec(ExpandConstant('{cmd}'), '/C title ffmpeg & winget install --id Gyan.FFmpeg -e --source winget || pause', '', SW_SHOWNORMAL, ewWaitUntilTerminated, R);
    Paso(L('Listo', 'Done'), Son, Son);
  end;
end;

procedure PrepararFinal;
var
  I: Integer;
  Mal, Bien: String;
begin
  for I := 0 to 2 do
    if P[I].Si then
      if P[I].Bien then Bien := Bien + P[I].Nombre + ' ' + Corta(P[I].Trae) + #13#10
      else Mal := Mal + P[I].Nombre + #13#10;
  if Mal = '' then
  begin
    TituloFinal.Caption := L('Todo listo', 'All done');
    TextoFinal.Caption := Bien + #13#10 + L('Ya podés abrirlo desde el menú Inicio.', 'You can open it from the Start menu.');
  end else
  begin
    TituloFinal.Caption := L('Algo no se pudo instalar', 'Something could not be installed');
    TextoFinal.Caption := L('No se pudo: ', 'Failed: ') + #13#10 + Mal + #13#10 + L('Si está abierto, cerralo y volvé a abrir este instalador.', 'If it is open, close it and run this installer again.');
    if Bien <> '' then TextoFinal.Caption := TextoFinal.Caption + #13#10#13#10 + L('Quedó instalado: ', 'Installed: ') + #13#10 + Bien;
  end;
  if Ffmpeg and FaltaFfmpeg then
    TextoFinal.Caption := TextoFinal.Caption + #13#10#13#10 + L('ffmpeg no quedó instalado. Podés hacerlo después: abrí PowerShell y escribí winget install Gyan.FFmpeg', 'ffmpeg was not installed. You can do it later: open PowerShell and type winget install Gyan.FFmpeg');
  AbrirSi := P[0].Si and P[0].Bien;
  LlaveAbrir.Visible := AbrirSi;
  TextoAbrir.Visible := AbrirSi;
end;

{ Lo abre el Explorador, que ya conoce el PATH nuevo si se acaba de instalar ffmpeg. }
procedure ClickListo(Sender: TObject);
var
  R: Integer;
begin
  if AbrirSi then Exec(ExpandConstant('{win}\explorer.exe'), '"' + P[0].Carpeta + '\' + P[0].Nombre + '.exe"', '', SW_SHOWNORMAL, ewNoWait, R);
  ClickSiguiente(Sender);
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  WizardForm.NextButton.TabStop := False;
  WizardForm.BackButton.TabStop := False;
  WizardForm.CancelButton.TabStop := False;
  if CurPageID = wpFinished then
  begin
    PrepararFinal;
    Mostrar(Final);
  end;
end;

procedure Armar;
var
  I, Y, C: Integer;
  Nada: Boolean;
  T: String;
begin
  for I := 0 to 3 do
  begin
    Hoja[I] := Panel(WizardForm, 0, 0, Ancho, Alto, Fondo);
    Hoja[I].Visible := False;
  end;

  Texto(Hoja[Elegir], 28, 22, 504, 24, Letra, Fondo, 'Segoe UI Semibold', L('Instalar {#Principal}', 'Install {#Principal}'));
  T := L('Elegí qué programas querés. Funcionan juntos o por separado.', 'Pick the programs you want. They work together or on their own.');
  Nada := (P[0].Estado >= 2) and (P[1].Estado >= 2) and (P[2].Estado >= 2);
  if Nada then T := L('Ya tenés los tres y están al día. No hay nada para instalar.', 'You have all three and they are up to date. Nothing to install.');
  Texto(Hoja[Elegir], 28, 60, 504, 13, Gris, Fondo, 'Segoe UI', T);
  Y := 94;
  for I := 0 to 2 do
  begin
    Imagen(Hoja[Elegir], 28, Y, 504, 76, 'tarjeta');
    Imagen(Hoja[Elegir], 44, Y + 16, 44, 44, P[I].Nombre);
    Texto(Hoja[Elegir], 104, Y + 9, 330, 15, Letra, Tarjeta, 'Segoe UI Semibold', P[I].Nombre);
    Texto(Hoja[Elegir], 104, Y + 31, 350, 12, Gris, Tarjeta, 'Segoe UI', P[I].Que);
    C := Gris;
    case P[I].Estado of
      0: T := L('Versión ', 'Version ') + Corta(P[I].Trae);
      1: begin T := L('Tenés la ', 'You have ') + Corta(P[I].Tiene) + L('. Se puede actualizar a la ', '. It can be updated to ') + Corta(P[I].Trae); C := Naranja; end;
      2: begin T := L('Ya tenés la ', 'You have ') + Corta(P[I].Tiene) + L(', la más nueva', ', the latest'); C := Verde; end;
    else begin T := L('Tenés la ', 'You have ') + Corta(P[I].Tiene) + L(', más nueva que esta', ', newer than this one'); C := Verde; end;
    end;
    Texto(Hoja[Elegir], 104, Y + 49, 350, 12, C, Tarjeta, 'Segoe UI', T);
    if P[I].Estado < 2 then
    begin
      P[I].Llave := Boton(Hoja[Elegir], 478, Y + 28, 38, 20, Tarjeta, 'llave0', P[I].Nombre, @ClickPrograma);
      Mover(P[I].Llave, 'llave', P[I].Si);
    end;
    Y := Y + 86;
  end;
  TextoEscritorio := Texto(Hoja[Elegir], 44, 360, 420, 13, Letra, Fondo, 'Segoe UI', L('Poner accesos directos en el escritorio', 'Add desktop shortcuts'));
  LlaveEscritorio := Boton(Hoja[Elegir], 478, 360, 38, 20, Fondo, 'opcion1', L('Accesos directos en el escritorio', 'Desktop shortcuts'), @ClickOpcion);
  TextoFfmpeg := Texto(Hoja[Elegir], 44, 390, 420, 13, Letra, Fondo, 'Segoe UI', L('Instalar ffmpeg', 'Install ffmpeg'));
  LlaveFfmpeg := Boton(Hoja[Elegir], 478, 390, 38, 20, Fondo, 'opcion1', L('Instalar ffmpeg', 'Install ffmpeg'), @ClickOpcion);
  TextoEscritorio.Visible := not Nada;
  LlaveEscritorio.Visible := not Nada;
  if Nada then Ffmpeg := False;
  TextoFfmpeg.Visible := Ffmpeg;
  LlaveFfmpeg.Visible := Ffmpeg;
  BotonInstalar := Boton(Hoja[Elegir], 402, 436, 130, 38, Fondo, L('instalar', 'instalar_en'), L('Instalar', 'Install'), @ClickSiguiente);
  if Nada then Boton(Hoja[Elegir], 402, 436, 130, 38, Fondo, L('cerrar', 'cerrar_en'), L('Cerrar', 'Close'), @ClickCancelar)
  else Boton(Hoja[Elegir], 280, 436, 110, 38, Fondo, L('cancelar', 'cancelar_en'), L('Cancelar', 'Cancel'), @ClickCancelar);

  Donar(Hoja[Elegir]);

  Texto(Hoja[Permiso], 28, 22, 504, 24, Letra, Fondo, 'Segoe UI Semibold', L('¿Actualizo lo que ya tenés?', 'Update what you already have?'));
  TextoPermiso := Texto(Hoja[Permiso], 28, 76, 504, 14, Letra, Fondo, 'Segoe UI', '');
  TextoPermiso.Height := S(320);
  Boton(Hoja[Permiso], 402, 436, 130, 38, Fondo, L('actualizar', 'actualizar_en'), L('Actualizar', 'Update'), @ClickPermitir);
  Boton(Hoja[Permiso], 280, 436, 110, 38, Fondo, L('ahorano', 'ahorano_en'), L('Ahora no', 'Not now'), @ClickAhoraNo);

  Texto(Hoja[Instalando], 28, 22, 504, 24, Letra, Fondo, 'Segoe UI Semibold', L('Un momento', 'One moment'));
  TextoPaso := Texto(Hoja[Instalando], 28, 200, 504, 14, Letra, Fondo, 'Segoe UI', '');
  TextoPaso.Height := S(40);
  Panel(Hoja[Instalando], 28, 244, 504, 6, Campo);
  Barra := Panel(Hoja[Instalando], 28, 244, 0, 6, Naranja);
  Barra.BringToFront;

  TituloFinal := Texto(Hoja[Final], 28, 22, 504, 24, Letra, Fondo, 'Segoe UI Semibold', '');
  TextoFinal := Texto(Hoja[Final], 28, 76, 504, 14, Letra, Fondo, 'Segoe UI', '');
  TextoFinal.Height := S(300);
  TextoAbrir := Texto(Hoja[Final], 28, 390, 420, 13, Letra, Fondo, 'Segoe UI', L('Abrir ', 'Open ') + P[0].Nombre);
  LlaveAbrir := Boton(Hoja[Final], 494, 390, 38, 20, Fondo, 'opcion1', L('Abrir ', 'Open ') + P[0].Nombre, @ClickOpcion);
  Boton(Hoja[Final], 402, 436, 130, 38, Fondo, L('listo', 'listo_en'), L('Listo', 'Done'), @ClickListo);
  Donar(Hoja[Final]);
end;

procedure Cargar(I: Integer; const Nombre, Guid, Que, Trae: String);
begin
  P[I].Nombre := Nombre;
  P[I].Guid := Guid;
  P[I].Que := Que;
  P[I].Trae := Trae;
end;

procedure InitializeWizard;
var
  I, J: Integer;
  X: TPrograma;
  Pide: String;
begin
  Dpi := 96;
  try
    Dpi := GetDpiForSystem;
  except
  end;
  Dpi := StrToIntDef(ExpandConstant('{param:DPI|}'), Dpi);
  Cargar(0, 'Clipeo', '6E0B7B0C-6B0E-4C57-9E1D-2B7A6C1F0C11', L('Guarda los últimos segundos de tu partida con una tecla', 'Saves the last seconds of your game with one key'), '{#Vers("Clipeo")}');
  Cargar(1, 'Vistazo', 'A3D4F6A2-1C58-4B1B-8F0E-7D3E5B9A2C22', L('Reproductor de video y audio, y visor de fotos', 'Video and audio player, and photo viewer'), '{#Vers("Vistazo")}');
  Cargar(2, 'Cortazo', 'D91C2E57-5F3A-4E0C-B6A4-4C8F1E7D3B33', L('Recorta, une y achica clips para compartirlos', 'Trims, joins and shrinks clips for sharing'), '{#Vers("Cortazo")}');
  { El de este instalador va primero. }
  for I := 1 to 2 do
    if P[I].Nombre = '{#Principal}' then
      for J := I downto 1 do begin X := P[J]; P[J] := P[J - 1]; P[J - 1] := X; end;
  Mirar;
  { Sin ventana: solo lo que se pida con /PROGRAMAS=Clipeo,Vistazo, o el principal. }
  Pide := ',' + Lowercase(ExpandConstant('{param:PROGRAMAS|{#Principal}}')) + ',';
  for I := 0 to 2 do
    if WizardSilent then P[I].Si := (P[I].Estado < 2) and (Pos(',' + Lowercase(P[I].Nombre) + ',', Pide) > 0)
    else P[I].Si := (P[I].Estado = 1) or ((I = 0) and (P[I].Estado = 0));
  Escritorio := True;
  AbrirSi := True;
  Ffmpeg := FaltaFfmpeg and not WizardSilent;

  Hoja0 := CreateCustomPage(wpWelcome, '', '').ID;
  WizardForm.ClientWidth := S(Ancho);
  WizardForm.ClientHeight := S(Alto);
  WizardForm.Position := poScreenCenter;
  Armar;
  Refrescar;
  Mostrar(Elegir);
end;

function GetCustomSetupExitCode: Integer;
var
  I: Integer;
begin
  Result := 0;
  for I := 0 to 2 do if P[I].Si and not P[I].Bien then Result := 10;
end;
