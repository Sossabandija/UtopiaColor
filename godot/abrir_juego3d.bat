@echo off
rem Compila y abre el juego. Sin opciones: el menu de inicio (Inicio.tscn), con la vista 3D elegida: ahi se elige la
rem modalidad (libre o jornada), la vista y el modo avanzado. Con opciones, abre el juego en 3D directo (Juego3D.tscn) con ellas:
rem abrir_juego3d.bat --config juego_sin_horario.json (ver README.md).
rem Si tu Godot 4.6 .NET esta en otra carpeta, define la variable GODOT con la ruta al .exe.
if not defined GODOT set "GODOT=%USERPROFILE%\Documents\Godot_v4.6.3-stable_mono_win64\Godot_v4.6.3-stable_mono_win64\Godot_v4.6.3-stable_mono_win64.exe"
if not exist "%GODOT%" (
  echo No encontre Godot en "%GODOT%".
  echo Define la variable GODOT con la ruta a Godot 4.6 .NET ^(la version mono^).
  pause
  exit /b 1
)
echo Compilando...
dotnet build "%~dp0UtopiaViewer.csproj" -nologo -v q
if errorlevel 1 (
  echo La compilacion fallo. Revisa los errores de arriba.
  pause
  exit /b 1
)
if "%~1"=="" (
  start "" "%GODOT%" --path "%~dp0." res://Inicio.tscn -- --view 3d
) else (
  start "" "%GODOT%" --path "%~dp0." res://Juego3D.tscn -- %*
)
