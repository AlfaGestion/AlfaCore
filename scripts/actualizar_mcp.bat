@echo off
setlocal EnableExtensions EnableDelayedExpansion

rem Publica AlfaCore.Mcp (consultas con IA) y lo copia al sitio IIS "AlfaCoreMcp" del servidor.
rem No hace falta detener nada a mano: usa app_offline.htm, que apaga SOLO la app del MCP mientras se copian
rem los binarios (no toca IIS, ni el sitio de AlfaCore, ni el pool). La config del MCP vive en las variables del
rem pool y en C:\ProgramData\AlfaCoreMcp, que esto no toca.

rem OJO: "shift" corrompe %~dp0 (bug de cmd.exe): se guarda antes.
set "SCRIPT_DIR=%~dp0"
cd /d "%SCRIPT_DIR%.."

set "PROJECT=src\AlfaCore.Mcp\AlfaCore.Mcp.csproj"
set "SOURCE_DIR=.\publish\AlfaCoreMcp"
set "DEFAULT_DEST=\\10.8.0.53\c\inetpub\AlfaCoreMcp"
set "HEALTH_URL=https://alfacore-mcp.ddns.net/.well-known/oauth-authorization-server"
for %%I in ("%SOURCE_DIR%") do set "SOURCE_DIR_FULL=%%~fI"
set "SKIP_PUBLISH=0"
set "DEST_ARG="

if /i "%~1"=="/?" goto :show_help
if /i "%~1"=="-h" goto :show_help
if /i "%~1"=="--help" goto :show_help

:parse_args
if "%~1"=="" goto :main
if /i "%~1"=="/nopublish" (
  set "SKIP_PUBLISH=1"
  shift
  goto :parse_args
)
set "DEST_ARG=%~1"
shift
goto :parse_args

:show_help
echo.
echo ===============================================
echo AlfaCore MCP - actualizar_mcp.bat
echo ===============================================
echo.
echo Uso:
echo   scripts\actualizar_mcp.bat ["\\servidor\c\inetpub\AlfaCoreMcp"] [/nopublish]
echo.
echo Por defecto actualiza %DEFAULT_DEST% ^(SERVER-ALFACENTRAL^).
echo.
echo   1^) publica el MCP en publish\AlfaCoreMcp ^(se saltea con /nopublish^)
echo   2^) deja app_offline.htm en el destino: se apaga SOLO el MCP y libera los binarios
echo   3^) copia los binarios ^(preserva web.config y appsettings*.json del servidor^)
echo   4^) borra app_offline.htm: el MCP arranca con la version nueva
echo   5^) prueba que responda
echo.
echo No toca IIS, el sitio de AlfaCore, el pool, sus variables ni C:\ProgramData\AlfaCoreMcp.
echo Las vistas nuevas del esquema dir NO van aca: las crea el deploy de AlfaCore ^(App_Data\updates^).
echo.
exit /b 0

:main
echo.
echo ===============================================
echo AlfaCore MCP - Publicar y actualizar
echo ===============================================

if "%SKIP_PUBLISH%"=="1" (
  echo.
  echo Paso 1/5: publicacion salteada ^(/nopublish^).
) else (
  echo.
  echo Paso 1/5: publicando el MCP...
  if exist "%SOURCE_DIR_FULL%" rmdir /s /q "%SOURCE_DIR_FULL%"
  dotnet publish "%PROJECT%" -c Release -o "%SOURCE_DIR_FULL%" -v q -nologo
  if errorlevel 1 (
    echo.
    echo La publicacion fallo. Se aborta. El MCP del servidor no se toco.
    pause
    exit /b 1
  )
  rem Scripts de administracion del MCP (para tenerlos a mano en el servidor).
  copy /y "tools\mcp\*.ps1" "%SOURCE_DIR_FULL%\" >nul
)

if not exist "%SOURCE_DIR_FULL%\AlfaCore.Mcp.dll" (
  echo.
  echo No existe %SOURCE_DIR_FULL%\AlfaCore.Mcp.dll. Publica primero ^(sin /nopublish^).
  pause
  exit /b 1
)

set "DEST_DIR_FULL=%DEST_ARG%"
if not defined DEST_DIR_FULL set "DEST_DIR_FULL=%DEFAULT_DEST%"
set "DEST_DIR_FULL=%DEST_DIR_FULL:"=%"
if "%DEST_DIR_FULL:~-1%"=="\" set "DEST_DIR_FULL=%DEST_DIR_FULL:~0,-1%"

if not exist "%DEST_DIR_FULL%\AlfaCore.Mcp.dll" (
  echo.
  echo En %DEST_DIR_FULL% no hay un MCP instalado ^(falta AlfaCore.Mcp.dll^).
  echo La primera instalacion se hace con tools\mcp\instalar_mcp_iis.ps1 en el servidor.
  pause
  exit /b 1
)

for %%A in ("%DEST_DIR_FULL%\AlfaCore.Mcp.dll") do set "OLD_DATE=%%~tA"
for %%A in ("%SOURCE_DIR_FULL%\AlfaCore.Mcp.dll") do set "NEW_DATE=%%~tA"
echo.
echo Origen : %SOURCE_DIR_FULL%  ^(AlfaCore.Mcp.dll del %NEW_DATE%^)
echo Destino: %DEST_DIR_FULL%  ^(hoy tiene la del %OLD_DATE%^)
echo.
set "CONFIRM="
set /p "CONFIRM=Confirma la actualizacion del MCP? [S/N]: "
if /i not "%CONFIRM%"=="S" if /i not "%CONFIRM%"=="SI" (
  echo Actualizacion cancelada.
  pause
  exit /b 0
)

echo.
echo Paso 2/5: apagando solo el MCP ^(app_offline.htm^)...
> "%DEST_DIR_FULL%\app_offline.htm" (
  echo ^<!doctype html^>^<html lang="es"^>^<meta charset="utf-8"^>^<title^>Actualizando^</title^>
  echo ^<p^>Estamos actualizando las consultas con IA de AlfaCore. Volve a intentar en un minuto.^</p^>^</html^>
)
if not exist "%DEST_DIR_FULL%\app_offline.htm" (
  echo No se pudo escribir app_offline.htm en el destino ^(permisos?^). No se copio nada.
  pause
  exit /b 1
)
rem Le da tiempo al modulo de IIS a cerrar la app y liberar las DLL.
"%SystemRoot%\System32\ping.exe" -n 7 127.0.0.1 >nul

echo.
echo Paso 3/5: copiando binarios ^(se preservan web.config y appsettings*.json^)...
robocopy "%SOURCE_DIR_FULL%" "%DEST_DIR_FULL%" /E /COPY:DAT /DCOPY:DAT /R:5 /W:2 /NDL /NJH /NP /XD "%SOURCE_DIR_FULL%\logs" /XF "web.config" "appsettings.json" "appsettings.Production.json" "app_offline.htm" "*.log"
set "COPY_EXIT=%ERRORLEVEL%"
if %COPY_EXIT% GEQ 8 (
  echo.
  echo La copia fallo con codigo %COPY_EXIT%. El MCP QUEDA APAGADO ^(app_offline.htm^) para no arrancar
  echo con archivos mezclados. Volve a correr este script; si sigue fallando, revisa permisos del recurso compartido.
  pause
  exit /b %COPY_EXIT%
)

echo.
echo Paso 4/5: encendiendo el MCP...
del /q "%DEST_DIR_FULL%\app_offline.htm"
if exist "%DEST_DIR_FULL%\app_offline.htm" (
  echo No se pudo borrar app_offline.htm: borralo a mano en %DEST_DIR_FULL% para encender el MCP.
  pause
  exit /b 1
)

echo.
echo Paso 5/5: probando %HEALTH_URL% ...
set "HTTP_CODE="
for /l %%N in (1,1,6) do (
  if not "!HTTP_CODE!"=="200" (
    "%SystemRoot%\System32\ping.exe" -n 4 127.0.0.1 >nul
    for /f %%C in ('curl.exe -s -o nul -w "%%{http_code}" --max-time 20 "%HEALTH_URL%" 2^>nul') do set "HTTP_CODE=%%C"
  )
)
echo.
echo ===============================================
if "%HTTP_CODE%"=="200" (
  echo MCP actualizado y respondiendo ^(HTTP 200^).
) else (
  echo MCP actualizado, pero la prueba respondio "%HTTP_CODE%".
  echo Si no es una falla de red de esta PC, mirar el Visor de eventos del servidor ^(origen "IIS AspNetCore Module V2"^).
)
echo ===============================================
echo Recorda: las vistas nuevas las crea el deploy de AlfaCore al actualizar cada base.
echo.
pause
exit /b 0
