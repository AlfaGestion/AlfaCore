@echo off
setlocal EnableExtensions EnableDelayedExpansion

rem OJO: "shift" mas abajo (parseo de argumentos) corrompe %~dp0 una vez que se
rem consumen todos los argumentos (bug conocido de cmd.exe) - por eso se guarda
rem ANTES de tocar shift, y de aca en mas se usa SCRIPT_DIR en vez de %~dp0.
set "SCRIPT_DIR=%~dp0"
cd /d "%SCRIPT_DIR%.."

set "SOURCE_DIR=.\publish\AlfaCoreLAN"
set "DEFAULT_DEST_2=\\10.8.0.53\c\inetpub\wwwroot\AlfaCore"
set "DEFAULT_DEST_3=\\10.8.0.32\c\inetpub\wwwroot\AlfaCore"
for %%I in ("%SOURCE_DIR%") do set "SOURCE_DIR_FULL=%%~fI"
set "ROOT_COPY_EXIT=0"
set "UPDATES_COPY_EXIT=0"
set "SKIP_PUBLISH=0"
set "DEST_ARG="

if /i "%~1"=="/?" goto :show_help
if /i "%~1"=="-h" goto :show_help
if /i "%~1"=="--help" goto :show_help

rem -- separa el flag /nopublish del argumento de destino, en cualquier orden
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
echo AlfaCore - actualizar_instalacion.bat
echo ===============================================
echo.
echo Uso:
echo   scripts\actualizar_instalacion.bat ["C:\Ruta\De\Instalacion"] [/nopublish]
echo.
echo Si no informas destino, el script lo pide por pantalla.
echo Destinos sugeridos:
echo   1^) %DEFAULT_DEST_2% ^(SERVER-ALFACENTRAL, produccion^)
echo   2^) %DEFAULT_DEST_3% ^(SERVER-ALFAWEB, pruebas / bases especiales^)
echo   3^) Otra ruta
echo.
echo Este script hace TODO el ciclo de despliegue de punta a punta:
echo   1^) publica el release ^(dotnet publish, via publicar_release.bat^)
echo      - se puede saltear este paso con /nopublish si ya publicaste antes
echo   2^) si el destino es una ruta de red ^(\\servidor\...^), te pide que
echo      detengas vos el sitio/servicio en el servidor antes de continuar
echo      ^(los binarios quedan bloqueados si el proceso sigue corriendo^)
echo   3^) copia los binarios actualizados ^(preservando config y datos locales^)
echo   4^) te avisa para que vuelvas a iniciar el sitio/servicio en el servidor
echo.
echo Preserva en el servidor:
echo   - appsettings.json ^(actual^), appsettings.Production.json ^(legacy^), .env, web.config
echo   - App_Data local ^(uploads, sesiones, historicos, diagnosticos, etc.^) y wwwroot\uploads
echo.
echo Tambien actualiza los lectores PDF ^(App_Data\extractos y App_Data\tarjetas^), sin borrar otros archivos.
echo.
echo Recomendacion: hacer backup de carpeta y base de datos antes de actualizar.
echo.
exit /b 0

:main

echo.
echo ===============================================
echo AlfaCore - Publicar y actualizar instalacion ^(todo en uno^)
echo ===============================================

if "%SKIP_PUBLISH%"=="1" (
  echo.
  echo Paso 1/4: publicacion salteada ^(/nopublish^).
) else (
  echo.
  echo Paso 1/4: publicando release...
  call "%SCRIPT_DIR%publicar_release.bat"
  if errorlevel 1 (
    echo.
    echo ===============================================
    echo La publicacion fallo. Se aborta la actualizacion.
    echo ===============================================
    pause
    exit /b 1
  )
)

if not exist "%SOURCE_DIR_FULL%" (
  echo.
  echo ===============================================
  echo No existe la carpeta de publicacion:
  echo %SOURCE_DIR_FULL%
  echo Ejecuta primero scripts\publicar_release.bat ^(o no uses /nopublish^)
  echo ===============================================
  pause
  exit /b 1
)

rem Los lectores PDF son codigo del release, no datos locales. Validar antes de copiar binarios.
for %%F in (extractos tarjetas) do (
  for %%A in ("%SOURCE_DIR_FULL%\App_Data\%%F\leer_pdf.py") do set "PDF_ATTRIBUTES=%%~aA"
  if "!PDF_ATTRIBUTES:~0,1!"=="d" (
    echo El lector App_Data\%%F\leer_pdf.py debe ser un archivo, no una carpeta.
    pause
    exit /b 1
  )
  if not exist "%SOURCE_DIR_FULL%\App_Data\%%F\leer_pdf.py" (
    echo.
    echo Falta App_Data\%%F\leer_pdf.py en la publicacion.
    echo Ejecuta scripts\publicar_release.bat nuevamente antes de actualizar.
    pause
    exit /b 1
  )
)

echo.
echo Origen : %SOURCE_DIR_FULL%
echo.
echo Preserva en el servidor:
echo   - appsettings.json
echo   - appsettings.Production.json ^(legacy^)
echo   - .env
echo   - web.config ^(bindings/puerto propios de esta instalacion^)
echo   - App_Data local ^(uploads, sesiones, historicos, diagnosticos, etc.^)
echo   - wwwroot\uploads
echo.

set "DEST_DIR_FULL=%DEST_ARG%"
if defined DEST_DIR_FULL goto :got_destination

echo Destinos sugeridos:
echo   1^) %DEFAULT_DEST_2% ^(SERVER-ALFACENTRAL, produccion^)
echo   2^) %DEFAULT_DEST_3% ^(SERVER-ALFAWEB, pruebas / bases especiales^)
echo   3^) Otra ruta
echo.
set /p "DEST_OPTION=Elige destino [1/2/3]: "
rem OJO: %VAR:"=% con VAR vacia/indefinida corrompe la variable (deja basura
rem tipo "= en vez de vacio) -- por eso el "if defined" guarda en cada uso.
if defined DEST_OPTION set "DEST_OPTION=%DEST_OPTION:"=%"

if /i "%DEST_OPTION%"=="1" (
  set "DEST_DIR_FULL=%DEFAULT_DEST_2%"
) else if /i "%DEST_OPTION%"=="2" (
  set "DEST_DIR_FULL=%DEFAULT_DEST_3%"
) else (
  set /p "DEST_DIR_FULL=Destino de instalacion: "
  if defined DEST_DIR_FULL set "DEST_DIR_FULL=%DEST_DIR_FULL:"=%"
)

:got_destination
if defined DEST_DIR_FULL set "DEST_DIR_FULL=%DEST_DIR_FULL:"=%"

rem quita la barra final (si la hay) para evitar que "%DEST_DIR_FULL%" escape la comilla de cierre en robocopy
if "%DEST_DIR_FULL:~-1%"=="\" if not "%DEST_DIR_FULL:~-2,1%"==":" set "DEST_DIR_FULL=%DEST_DIR_FULL:~0,-1%"

if not defined DEST_DIR_FULL (
  echo.
  echo No se ingreso un destino.
  pause
  exit /b 1
)

if /i "%DEST_DIR_FULL%"=="%SOURCE_DIR_FULL%" (
  echo.
  echo El destino no puede ser la misma carpeta de publicacion.
  pause
  exit /b 1
)

if not exist "%DEST_DIR_FULL%" (
  echo Creando carpeta destino...
  mkdir "%DEST_DIR_FULL%" >nul 2>&1
)

set "REMOTE_HOST="
if "%DEST_DIR_FULL:~0,2%"=="\\" (
  for /f "tokens=1 delims=\" %%C in ("%DEST_DIR_FULL:~2%") do set "REMOTE_HOST=%%C"
)

set "CONFIRM="
set /p "CONFIRM=Confirma la actualizacion de [%DEST_DIR_FULL%]? [S/N]: "
if /i not "%CONFIRM%"=="S" if /i not "%CONFIRM%"=="SI" (
  echo.
  echo Actualizacion cancelada por el usuario.
  pause
  exit /b 0
)

set "APP_OFFLINE=0"
set "SERVICE_WAS_RUNNING=0"
set "AUTO_STOP=0"
if defined REMOTE_HOST (
  echo.
  echo Paso 2/4: destino remoto en %REMOTE_HOST%: apagando AlfaCore sin entrar al servidor...
  call :apagar_remoto
  if "!AUTO_STOP!"=="0" (
    echo.
    echo No se pudo apagar automaticamente. DETENE vos en el servidor:
    echo   - El sitio / Application Pool de IIS que sirve AlfaCore
    echo   - El servicio "AlfaCore" si existe
    echo Si el proceso sigue corriendo, los binarios quedan bloqueados y falla la copia.
    echo.
    pause
  )
) else (
  echo.
  echo Paso 2/4: destino local, no hace falta detener nada.
)

echo.
echo Paso 3/4: copiando archivos actualizados...
echo - Se preservan appsettings.json ^(actual^), appsettings.Production.json ^(legacy^), .env y web.config
echo - Se preservan App_Data y wwwroot\uploads del servidor
echo - Se actualizan los binarios y JSON del runtime
echo - Se actualizan los lectores PDF de App_Data\extractos y App_Data\tarjetas
echo - Se actualiza App_Data\scripts\arca ^(script de descarga de ARCA^)
echo - Se actualiza App_Data\updates
echo - Se actualiza App_Data\novedades-sistema ^(notas de version^)
echo.
echo Destino detectado: %DEST_DIR_FULL%
echo.

echo.
echo Copiando binarios y archivos de la aplicacion...
echo ^(se listan solo los archivos que cambian; por red puede tardar, no esta colgado^)
rem Reintentos: con app_offline.htm IIS tarda a veces mas de lo esperado en liberar AlfaCore.dll/.exe/.pdb
rem (30/12/2026 fallo con codigo 11 y el sitio quedo apagado). Cada intento copia solo lo que falta.
set "COPY_TRY=0"
set "COPY_MAX_TRIES=5"
set "COPY_RETRY_WAIT=20"

:copia_principal
set /a COPY_TRY+=1
echo [%TIME%] inicio de la copia principal ^(intento %COPY_TRY% de %COPY_MAX_TRIES%^)
robocopy "%SOURCE_DIR_FULL%" "%DEST_DIR_FULL%" /E /COPY:DAT /DCOPY:DAT /R:2 /W:1 /NDL /NJH /NP /XD "%SOURCE_DIR_FULL%\App_Data" "%SOURCE_DIR_FULL%\wwwroot\uploads" /XF "appsettings.json" "appsettings.Production.json" ".env" "web.config" "*.log"
set "ROOT_COPY_EXIT=%ERRORLEVEL%"
echo [%TIME%] fin de la copia principal ^(codigo %ROOT_COPY_EXIT%; 0-7 es correcto^)

if %ROOT_COPY_EXIT% LSS 8 goto :copia_principal_ok
if %COPY_TRY% GEQ %COPY_MAX_TRIES% goto :copia_principal_fallo

echo.
echo Quedaron archivos sin copiar ^(codigo %ROOT_COPY_EXIT%^). Lo habitual es que IIS o el servicio
echo todavia no hayan liberado las DLL. Reintento en %COPY_RETRY_WAIT% segundos ^(solo lo que falta^)...
set /a COPY_PING=COPY_RETRY_WAIT+1
"%SystemRoot%\System32\ping.exe" -n %COPY_PING% 127.0.0.1 >nul
goto :copia_principal

:copia_principal_fallo
echo.
echo La copia principal fallo con codigo %ROOT_COPY_EXIT% despues de %COPY_TRY% intentos.
echo Revisa permisos, archivos bloqueados o la ruta destino.
echo Importante: la instalacion puede haber quedado con archivos mezclados.
echo No inicies el sitio/servicio hasta repetir la actualizacion completa.
if "%APP_OFFLINE%"=="1" (
  echo.
  echo OJO: el sitio de IIS SIGUE APAGADO ^(app_offline.htm en %DEST_DIR_FULL%^).
  echo Repeti la actualizacion con /nopublish; si no queres actualizar, borra app_offline.htm para encenderlo.
)
pause
exit /b %ROOT_COPY_EXIT%

:copia_principal_ok

rem Copiar solo codigo Python; nunca purgar carpetas ni copiar datos locales de App_Data.
for %%F in (extractos tarjetas) do (
  robocopy "%SOURCE_DIR_FULL%\App_Data\%%F" "%DEST_DIR_FULL%\App_Data\%%F" *.py /COPY:DAT /DCOPY:DAT /R:2 /W:1 /NFL /NDL /NJH /NJS /NP
  set "PDF_COPY_EXIT=!ERRORLEVEL!"
  if !PDF_COPY_EXIT! GEQ 8 (
    echo.
    echo La copia del lector PDF de %%F fallo con codigo !PDF_COPY_EXIT!.
    echo No inicies el sitio/servicio hasta repetir la actualizacion completa.
    pause
    exit /b !PDF_COPY_EXIT!
  )
  rem Comprobar atributos: IF EXIST archivo\ puede dar verdadero para archivos en rutas UNC.
  for %%A in ("%DEST_DIR_FULL%\App_Data\%%F\leer_pdf.py") do set "PDF_ATTRIBUTES=%%~aA"
  if "!PDF_ATTRIBUTES:~0,1!"=="d" (
    echo El destino del lector PDF de %%F es una carpeta, no un archivo.
    echo No inicies el sitio/servicio hasta corregir el destino y repetir la actualizacion.
    pause
    exit /b 1
  )
  if not exist "%DEST_DIR_FULL%\App_Data\%%F\leer_pdf.py" (
    echo.
    echo No se encontro el lector PDF de %%F en el destino tras la copia.
    echo No inicies el sitio/servicio hasta repetir la actualizacion completa.
    pause
    exit /b 1
  )
)

if exist "%SOURCE_DIR_FULL%\App_Data\updates" (
  robocopy "%SOURCE_DIR_FULL%\App_Data\updates" "%DEST_DIR_FULL%\App_Data\updates" /E /PURGE /COPY:DAT /DCOPY:DAT /R:2 /W:1 /NFL /NDL /NJH /NJS /NP
  set "UPDATES_COPY_EXIT=!ERRORLEVEL!"
)

if %UPDATES_COPY_EXIT% GEQ 8 (
  echo.
  echo La copia de App_Data\updates fallo con codigo %UPDATES_COPY_EXIT%.
  echo Revisa permisos, archivos bloqueados o la ruta destino.
  echo No inicies el sitio/servicio hasta repetir la actualizacion completa.
  pause
  exit /b %UPDATES_COPY_EXIT%
)

rem Novedades de AlfaCore (notas de version): viajan con cada release, igual que App_Data\updates.
set "NOVEDADES_COPY_EXIT=0"
if exist "%SOURCE_DIR_FULL%\App_Data\novedades-sistema" (
  robocopy "%SOURCE_DIR_FULL%\App_Data\novedades-sistema" "%DEST_DIR_FULL%\App_Data\novedades-sistema" /E /PURGE /COPY:DAT /DCOPY:DAT /R:2 /W:1 /NFL /NDL /NJH /NJS /NP
  set "NOVEDADES_COPY_EXIT=!ERRORLEVEL!"
)

if %NOVEDADES_COPY_EXIT% GEQ 8 (
  echo.
  echo La copia de App_Data\novedades-sistema fallo con codigo %NOVEDADES_COPY_EXIT%.
  echo Revisa permisos o la ruta destino. Las notas de version no se van a ver hasta copiarla.
  pause
  exit /b %NOVEDADES_COPY_EXIT%
)

rem Script de descarga de Mis Comprobantes (ARCA): solo codigo .py; el python/venv y las descargas del servidor no se tocan.
set "ARCA_COPY_EXIT=0"
if exist "%SOURCE_DIR_FULL%\App_Data\scripts\arca" (
  robocopy "%SOURCE_DIR_FULL%\App_Data\scripts\arca" "%DEST_DIR_FULL%\App_Data\scripts\arca" *.py /COPY:DAT /DCOPY:DAT /R:2 /W:1 /NFL /NDL /NJH /NJS /NP
  set "ARCA_COPY_EXIT=!ERRORLEVEL!"
)

if %ARCA_COPY_EXIT% GEQ 8 (
  echo.
  echo La copia de App_Data\scripts\arca fallo con codigo %ARCA_COPY_EXIT%.
  echo Revisa permisos o la ruta destino. La descarga de ARCA no va a funcionar hasta copiarla.
  pause
  exit /b %ARCA_COPY_EXIT%
)

if exist "%DEST_DIR_FULL%\iniciar_dashboard.bat" (
  del /q "%DEST_DIR_FULL%\iniciar_dashboard.bat" >nul 2>&1
)

echo.
echo Paso 4/4: archivos actualizados.
if defined REMOTE_HOST (
  if "%AUTO_STOP%"=="1" (
    call :encender_remoto
  ) else (
    rem Apagado manual: igual se borra el app_offline.htm que pudo haber quedado escrito.
    set "SERVICE_WAS_RUNNING=0"
    call :encender_remoto
    echo Ahora INICIA vos en el servidor:
    echo   - El sitio / Application Pool de IIS que sirve AlfaCore
    echo   - El servicio "AlfaCore" si existe
  )
) else (
  echo Destino local: inicia la app/servicio manualmente si corresponde.
)

echo.
echo ===============================================
echo Actualizacion completada de punta a punta.
echo ===============================================
echo.
echo Resumen:
echo   - Binarios actualizados desde publish\AlfaCoreLAN
echo   - Configuracion local preservada ^(appsettings.json actual / appsettings.Production.json legacy / .env / web.config^)
echo   - Datos locales preservados ^(App_Data y wwwroot\uploads^)
echo   - Lectores PDF actualizados en App_Data\extractos y App_Data\tarjetas
echo   - Script de ARCA actualizado en App_Data\scripts\arca
echo   - Scripts SQL publicados en App_Data\updates
echo   - Launcher actualizado a iniciar_AlfaCore.bat
if defined REMOTE_HOST (
  if "%AUTO_STOP%"=="1" (
    echo   - Sitio de IIS y servicio "AlfaCore" de %REMOTE_HOST% encendidos de nuevo por este script
  ) else (
    echo   - Recorda iniciar el sitio/servicio en %REMOTE_HOST% si todavia no lo hiciste
  )
) else (
  echo   - Destino local: inicia la app/servicio manualmente si corresponde
)
echo.
echo Si la aplicacion usa actualizaciones de base automaticas, se ejecutaran al iniciar.
echo.
pause
exit /b 0

rem ---------------------------------------------------------------------------------------------------------------
rem Apaga AlfaCore en el servidor remoto sin entrar por escritorio remoto:
rem   - sitio de IIS: app_offline.htm (igual que actualizar_mcp.bat); apaga SOLO esta app y libera las DLL.
rem   - servicio de Windows "AlfaCore" (AlfaCore.exe standalone, puerto 5055): sc \\servidor stop, solo si su
rem     ejecutable esta en la carpeta que se actualiza (no toca otras instalaciones del mismo servidor).
rem Deja AUTO_STOP=1 si todo quedo apagado; si algo falla, AUTO_STOP=0 y se vuelve al modo manual.
:apagar_remoto
set "AUTO_STOP=0"
rem Ruta local en el servidor: \\host\c\inetpub\... -> C:\inetpub\...
set "LOCAL_PATH="
for /f "tokens=1,* delims=\" %%A in ("%DEST_DIR_FULL:~2%") do set "AFTER_HOST=%%B"
for /f "tokens=1,* delims=\" %%A in ("%AFTER_HOST%") do (
  set "SHARE=%%A"
  set "REST=%%B"
)
if "%SHARE:~1%"=="" set "LOCAL_PATH=%SHARE%:\%REST%"
if "%SHARE:~1%"=="$" set "LOCAL_PATH=%SHARE:~0,1%:\%REST%"

if exist "%DEST_DIR_FULL%\web.config" (
  > "%DEST_DIR_FULL%\app_offline.htm" (
    echo ^<!doctype html^>^<html lang="es"^>^<meta charset="utf-8"^>^<title^>Actualizando AlfaCore^</title^>
    echo ^<p^>Estamos actualizando AlfaCore. Volve a intentar en unos minutos.^</p^>^</html^>
  )
  if not exist "%DEST_DIR_FULL%\app_offline.htm" (
    echo   No se pudo escribir app_offline.htm en el destino ^(permisos?^).
    exit /b 0
  )
  set "APP_OFFLINE=1"
  echo   - Sitio de IIS: apagado con app_offline.htm
)

sc.exe \\%REMOTE_HOST% query AlfaCore >nul 2>&1
if errorlevel 1 (
  echo   - Servicio "AlfaCore": no existe en %REMOTE_HOST%, no hay nada que detener
  goto :apagar_remoto_espera
)
if not defined LOCAL_PATH (
  echo   - Servicio "AlfaCore": no se pudo deducir la ruta local de %DEST_DIR_FULL%
  exit /b 0
)
sc.exe \\%REMOTE_HOST% qc AlfaCore | find /i "%LOCAL_PATH%\AlfaCore.exe" >nul
if errorlevel 1 (
  echo   - Servicio "AlfaCore": corre desde otra carpeta, no se toca
  goto :apagar_remoto_espera
)
sc.exe \\%REMOTE_HOST% query AlfaCore | find /i "RUNNING" >nul
if errorlevel 1 (
  echo   - Servicio "AlfaCore": ya estaba detenido
  goto :apagar_remoto_espera
)
sc.exe \\%REMOTE_HOST% stop AlfaCore >nul 2>&1
set "SERVICE_WAS_RUNNING=1"
set "SVC_OK=0"
for /l %%N in (1,1,30) do (
  if "!SVC_OK!"=="0" (
    sc.exe \\%REMOTE_HOST% query AlfaCore | find /i "STOPPED" >nul
    if not errorlevel 1 (set "SVC_OK=1") else ("%SystemRoot%\System32\ping.exe" -n 3 127.0.0.1 >nul)
  )
)
if "!SVC_OK!"=="0" (
  echo   - Servicio "AlfaCore": no se detuvo en 60 segundos
  exit /b 0
)
echo   - Servicio "AlfaCore": detenido

:apagar_remoto_espera
rem Le da tiempo al modulo de IIS y al proceso del servicio a liberar las DLL.
"%SystemRoot%\System32\ping.exe" -n 8 127.0.0.1 >nul
set "AUTO_STOP=1"
exit /b 0

rem Enciende lo que apago :apagar_remoto (el servicio, solo si estaba corriendo).
:encender_remoto
if "%SERVICE_WAS_RUNNING%"=="1" (
  sc.exe \\%REMOTE_HOST% start AlfaCore >nul 2>&1
  if errorlevel 1 (
    echo   - Servicio "AlfaCore": NO se pudo iniciar. Inicialo a mano en %REMOTE_HOST%.
  ) else (
    echo   - Servicio "AlfaCore": iniciado
  )
)
if "%APP_OFFLINE%"=="1" (
  del /q "%DEST_DIR_FULL%\app_offline.htm" >nul 2>&1
  if exist "%DEST_DIR_FULL%\app_offline.htm" (
    echo   - Sitio de IIS: no se pudo borrar app_offline.htm; borralo a mano en %DEST_DIR_FULL% para encenderlo
  ) else (
    echo   - Sitio de IIS: encendido ^(se borro app_offline.htm^)
  )
)
exit /b 0
