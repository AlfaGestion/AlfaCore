# Publicación del servidor MCP en el IIS de ALFACENTRAL (etapa 5b)

> **Estado (27/11/2026): publicado y funcionando.** claude.ai y Claude Code se conectan por `https://ia.alfanet.com.ar/mcp` con login OAuth + segundo factor (TOTP).
> Desde el 14/12/2026 la dirección es `https://ia.alfanet.com.ar/mcp` (antes `alfacore-mcp.ddns.net`, que ya no sirve). El certificado
> de Certify incluye los dos nombres. Para cambiar solo el nombre alcanza con la variable `Mcp__Auth__Issuer` del pool y reciclarlo:
> el instalador no hace falta (pide otra vez las claves SQL). La versión gratuita de Certify no dejó agregar un cuarto certificado.
> Por ahora apunta a la base de **pruebas**. ChatGPT: pendiente de probar (ver paso 6).

## Decisión de diseño: sitio IIS propio, con nombre propio, en 443
| Dato | Valor |
|---|---|
| Sitio / *app pool* | `AlfaCoreMcp` (pool propio, sin código administrado, `ApplicationPoolIdentity`) |
| Carpeta publicada | `C:\inetpub\AlfaCoreMcp` |
| Carpeta de secretos y claves | `C:\ProgramData\AlfaCoreMcp` (solo administradores, SYSTEM y la identidad del pool) |
| Nombre público | `ia.alfanet.com.ar` (CNAME a `alfacentral.ddns.net`, en la zona DNS de DonWeb) |
| URL del MCP | `https://ia.alfanet.com.ar/mcp` |
| `Mcp__Auth__Issuer` | `https://ia.alfanet.com.ar` (sin barra final, sin puerto) |
| Binding | `https` puerto **443**, host `ia.alfanet.com.ar`, **SNI** (`sslFlags=1`) |
| Certificado | Let's Encrypt propio del nombre, pedido y renovado por **Certify The Web** |

Por qué así:
- **Sitio propio, no sub-aplicación:** no se toca nada del sitio de AlfaCore (ni su `web.config` ni su *app pool*; ya hubo un incidente de producción con ese archivo).
  Los metadatos OAuth (`/.well-known/...`) quedan en la raíz del sitio, sin reglas de reescritura. Si algo falla, se detiene este sitio y producción sigue igual.
- **443 con nombre propio, no un puerto aparte:** primero se publicó en `alfacentral.ddns.net:8443`. Desde afuera respondía, pero **el backend de claude.ai nunca llegó al 8443**
  (el log de IIS no mostraba ningún pedido suyo). Con SNI, el 443 se comparte con AlfaCore sin tocarlo: IIS elige el sitio por el nombre.

## 0. Antes de empezar
1. **SQL**: el esquema `dir` (vistas, auditoría y claves `IA_MCP_*`) lo crea **AlfaCore** con su actualización
   `2026-11-27-040__ia_mcp_esquema_dir.sql`. A mano: `dir-mcp/005` (login `mcp_dir_ro`) en la base de datos; en `ALFA_CENTRAL`,
   `2026-11-27-041__alfa_central_mcp_oauth.sql`, `-042__alfa_central_mcp_multibase.sql` y `dir-mcp/011` (login `mcp_auth_rw`).
2. **DNS:** registro **CNAME** `ia` → `alfacentral.ddns.net` en la zona de `alfanet.com.ar` (en el panel, el nombre va completo).
3. **Red:** el 443 ya está abierto hacia `10.8.0.53` por AlfaCore. No hace falta abrir nada más.
4. **Hosting Bundle:** AlfaCore ya corre sobre .NET 8 ahí. Verificar con `dotnet --list-runtimes` (debe aparecer `Microsoft.AspNetCore.App 8.x`). **No reiniciar IIS.**
5. **Carga sobre SQL:** el MCP lee con `READ UNCOMMITTED` y baja prioridad ante deadlocks (`IA_MCP_LECTURA_SIN_BLOQUEOS`, por defecto `SI`). La primera semana, mirar `DuracionMs` en `IA_LOG_CONSULTAS`.

## 1. Publicar
En la PC de desarrollo:
```
dotnet publish src/AlfaCore.Mcp -c Release -o C:\temp\AlfaCoreMcp
copy tools\mcp\instalar_mcp_iis.ps1 C:\temp\AlfaCoreMcp\
copy tools\mcp\usuarios_mcp.ps1 C:\temp\AlfaCoreMcp\
```
Copiar el contenido de `C:\temp\AlfaCoreMcp` a `C:\inetpub\AlfaCoreMcp` en el servidor. Verificar que estén `AlfaCore.Mcp.dll`, `web.config` y los dos `.ps1`.

## 2. Certificado (Certify The Web) — ANTES del instalador
El instalador toma el certificado del binding `443 + ia.alfanet.com.ar`, así que ese binding tiene que existir con su certificado.

1. Si el sitio `AlfaCoreMcp` todavía no existe, crearlo vacío para que Certify pueda validar (http-01 usa el puerto 80):
   `New-Website -Name AlfaCoreMcp -PhysicalPath C:\inetpub\AlfaCoreMcp -Port 80 -HostHeader ia.alfanet.com.ar`
2. En Certify: *New Certificate* → sitio `AlfaCoreMcp` → dominio `ia.alfanet.com.ar` → validación **http-01** → *Test* → *Request certificate*.
3. **Trampa:** con *Deployment = Auto*, Certify solo **actualiza** bindings https que ya existen; **no los crea**. Si no había binding 443, el certificado queda instalado
   pero sin asociar (y el navegador da error de TLS / conexión reiniciada). Crearlo a mano una vez:
   ```powershell
   Import-Module WebAdministration
   $c = Get-ChildItem Cert:\LocalMachine\My | Where-Object { $_.Subject -eq "CN=ia.alfanet.com.ar" } | Sort-Object NotAfter -Descending | Select-Object -First 1
   New-WebBinding -Name AlfaCoreMcp -Protocol https -Port 443 -HostHeader ia.alfanet.com.ar -SslFlags 1
   New-Item "IIS:\SslBindings\!443!ia.alfanet.com.ar" -Thumbprint $c.Thumbprint -SSLFlags 1
   ```
   Desde ahí, las renovaciones de Certify actualizan ese binding solas.
4. **Verificar:** `Get-ChildItem IIS:\SslBindings | Where-Object Host -eq ia.alfanet.com.ar` muestra la huella. El binding 443 de AlfaCore sigue igual.

## 3. Instalador (pool, permisos, variables y sitio)
En el servidor, PowerShell **como administrador**, todo en la **misma** consola:
```powershell
Set-ExecutionPolicy -Scope Process Bypass -Force
C:\inetpub\AlfaCoreMcp\instalar_mcp_iis.ps1
```
`tools/mcp/instalar_mcp_iis.ps1` hace, en este orden, y no reinicia IIS ni toca otros sitios:
1. Pide servidor y base de datos (obligatorios), la clave de `mcp_dir_ro`, servidor y base del almacén (Enter = `10.8.0.31` / `ALFA_CENTRAL`) y la clave de `mcp_auth_rw`.
   Las claves se escriben ocultas.
2. **Prueba las dos conexiones** con los logins reales. Si alguna falla, se detiene sin cambiar nada y dice qué servidor, base y login falló.
3. Toma el certificado del binding del paso 2 (si no existe, se detiene y lo indica).
4. Crea el pool si falta, la carpeta de secretos con permisos por SID (el Windows está en castellano) y las **variables de entorno del pool**
   (`ASPNETCORE_ENVIRONMENT`, `ALFACORE_MCP_CONNECTION`, `ALFACORE_MCP_AUTH_CONNECTION`, `Mcp__Auth__Issuer`, `Mcp__Auth__SigningKeyPath`).
   Quedan en `applicationHost.config`, no en la carpeta publicada: **republicar no las pisa**.
5. Crea el sitio si falta, asocia el certificado al binding SNI y recicla el pool.
6. Verifica en local `/health` (200) y `/mcp` sin login (401).

Para cambiar una clave SQL o la base, volver a correr el instalador: reemplaza las variables.

## 4. Crear los usuarios (hasta 10)
PowerShell como administrador en el servidor:
```powershell
Set-ExecutionPolicy -Scope Process Bypass -Force
C:\inetpub\AlfaCoreMcp\usuarios_mcp.ps1 crear-usuario fulano "Nombre Apellido" --qr C:\ProgramData\AlfaCoreMcp\fulano.png
```
`usuarios_mcp.ps1` lee las variables del pool, así el comando usa exactamente la misma base, almacén e `Issuer` que el sitio, y **la misma `SigningKeyPath`**.
Al lado de esa ruta queda `*.totp-key`, la clave que cifra los segundos factores: con otra ruta, el sitio no los puede leer y nadie entra.
En producción el programa se niega a arrancar si `SigningKeyPath` no es una ruta absoluta.

- Pide la clave dos veces (mínimo 12 caracteres, una distinta por persona). **Anotarla en un gestor de contraseñas antes de escribirla.**
- Muestra **una sola vez** la clave del segundo factor y guarda el QR. Escanearlo con Google/Microsoft Authenticator con la persona delante y **borrar el PNG**.
- Si el usuario ya existe, avisa y no pide nada. El usuario es sensible a mayúsculas como se escribió.
- Teléfono nuevo o perdido: `usuarios_mcp.ps1 configurar-totp fulano --qr ...` (corta sus sesiones activas).
- Olvidó la clave: borrar y recrear el usuario (ver Operación).

**Verificar:** `SELECT Usuario, Activo FROM dbo.MCP_USUARIO` en `ALFA_CENTRAL`.

## 5. Verificar antes de conectar nada
```powershell
curl.exe -i https://ia.alfanet.com.ar/health                                   # 200 {"estado":"ok"}
curl.exe -i -X POST https://ia.alfanet.com.ar/mcp -H "Content-Type: application/json" -H "Accept: application/json, text/event-stream" -d "{}"
#   -> 401 con:  WWW-Authenticate: Bearer resource_metadata="https://ia.alfanet.com.ar/.well-known/oauth-protected-resource/mcp"
curl.exe https://ia.alfanet.com.ar/.well-known/oauth-protected-resource/mcp   # "resource" y "authorization_servers" con https://ia.alfanet.com.ar
curl.exe https://ia.alfanet.com.ar/.well-known/oauth-authorization-server      # authorization_endpoint, token_endpoint, registration_endpoint
```
Probar también **desde afuera** (celular con datos móviles): `https://ia.alfanet.com.ar/health`. Y confirmar que AlfaCore sigue respondiendo igual.
Si algo falla: log de IIS (`C:\inetpub\logs\LogFiles\W3SVC<id del sitio>\`) para ver si el pedido llega; `C:\inetpub\AlfaCoreMcp\logs\`
(activar `stdoutLogEnabled="true"` en el `web.config` solo mientras se diagnostica) y el Visor de eventos.

## 6. Conectar los clientes
**claude.ai** (probado): *Settings → Connectors → Add custom connector* → URL `https://ia.alfanet.com.ar/mcp`, registro de cliente automático (DCR).
Se abre el login de AlfaCore: usuario, clave y código de 6 dígitos. La *redirect URI* de claude.ai (`https://claude.ai/api/mcp/auth_callback`) ya está en la lista blanca.
En cada chat, verificar que el conector esté **activado** (menú de herramientas); si no, Claude responde de memoria. Para estar seguro, pedir
*"Usando el conector AlfaCore: ..."* y comprobar que aparece la llamada a la herramienta.

**Claude Code** (probado): `claude.cmd mcp add --scope user --transport http alfacore-dir-prod https://ia.alfanet.com.ar/mcp` → `/mcp` → *Authenticate*.

**ChatGPT** (pendiente): *Settings → Apps & Connectors* → modo desarrollador → crear conector con la URL y autenticación OAuth. **Ver la redirect URI que muestra ChatGPT**
y, si no está en `IA_MCP_OAUTH_REDIRECTS`, agregarla (se aplica en ≤30 s, sin reiniciar):
```sql
SELECT CAST(ValorAux AS nvarchar(max)) FROM dbo.TA_CONFIGURACION WHERE CLAVE = 'IA_MCP_OAUTH_REDIRECTS';
UPDATE dbo.TA_CONFIGURACION SET ValorAux = CAST(ValorAux AS nvarchar(max)) + CHAR(10) + 'https://chatgpt.com/<ruta-que-muestre>' WHERE CLAVE = 'IA_MCP_OAUTH_REDIRECTS';
```

**Después de conectar:** `SELECT TOP 20 * FROM dbo.MCP_EVENTO ORDER BY Id DESC` (logins y tokens, en `ALFA_CENTRAL`) y
`SELECT TOP 20 * FROM dbo.IA_LOG_CONSULTAS ORDER BY Id DESC` (consultas con el usuario real, en la base de datos).

## 7. Multi-base: clientes de ALFA NET con ingreso por mail
Cada cliente consulta **su** base con la misma URL. El usuario se identifica con su **mail** (el de `ALFA_CENTRAL.users`) y un
**código de 6 dígitos** que le llega a ese mail; no hay clave ni app autenticadora. La base sale de lo que le asignamos, nunca del
pedido: un cliente no puede ver datos de otro. El ingreso con usuario + clave + TOTP sigue disponible (enlace en la pantalla) para el
personal de ALFA NET.

**Una sola vez (servidor):**
1. `docs/base-datos/sql-referencia/2026-11-27-042__alfa_central_mcp_multibase.sql` en `ALFA_CENTRAL` (10.8.0.31) con
   `-v MCP_AUTH_LOGIN="mcp_auth_rw"`. **Antes** de publicar esta versión: graba `Base` y `Metodo` en `MCP_CODIGO` / `MCP_REFRESH_TOKEN`.
2. Las claves `IA_MCP_OAUTH_EMAIL_*` las agrega sola la actualización de AlfaCore (valores por defecto si faltan).
3. Publicar y copiar como siempre (incluye `configurar_email_mcp.ps1`).
4. `configurar_email_mcp.ps1` (como administrador): pide el SMTP (Enter = los mismos datos de AlfaCore), la clave oculta,
   manda una prueba y recién ahí lo guarda en el pool. Sin SMTP la pantalla sigue pidiendo usuario y clave.

**Desde AlfaCore (`/admin` → Clientes → elegir el cliente), recomendado:**
1. **Bases registradas → columna "Consultas IA" → Habilitar.** AlfaCore entra a la base con el usuario SQL registrado, crea un
   login propio de solo lectura `mcp_ro_<idbase>` con clave aleatoria (nadie la ve; queda cifrada en `MCP_BASE` con DPAPI de este
   servidor), verifica que solo lea el esquema `dir` y avisa si alguna vista no se pudo crear. Si la base no tiene el esquema,
   pide entrar antes a esa base con AlfaCore (aplica la actualización `040`). Si el usuario registrado no puede crear logins,
   queda el camino manual de abajo. **Hacerlo desde el `/admin` de producción** (la clave solo se descifra en ese servidor).
2. **Usuarios → botón "Consultas IA"** (el usuario tiene que ser un mail): marcar las bases y "Enviarle la invitación". Guarda
   `MCP_ACCESO` y manda el mail con `RegistroPublico:Email*`. Destildar una base corta sus sesiones.
3. Deshabilitar la base en la misma columna corta a todos en menos de un minuto.

**A mano (si el usuario SQL de la base no puede crear logins), por cada base de cliente** (llega por la WireGuard, como AlfaCore):
1. Su base ya tiene el esquema `dir` si AlfaCore le aplicó la actualización `2026-11-27-040` (pasa sola al entrar a esa base).
   A mano: `dir-mcp/005_login_solo_lectura.sql` (su propia clave de `mcp_dir_ro`) y el `099`; comparar un mes contra su libro de IVA
   antes de invitar a nadie.
2. `usuarios_mcp.ps1 habilitar-base <idbase>`: toma servidor y base de `ALFA_CENTRAL.bases`, pide la clave de `mcp_dir_ro`, prueba
   la conexión, **rechaza un login que pueda leer tablas** (tiene que ser el de solo lectura), avisa si en esa base quedó alguna vista
   sin crear (`IA_MCP_ESQUEMA_ERRORES`) y guarda la clave cifrada en `MCP_BASE`.

**Por cada persona:**
- El mail tiene que estar como usuario del cliente en la administración central (`/admin`, sección Usuarios).
- `usuarios_mcp.ps1 invitar <mail> <idbase>`: le da el acceso y le manda el mail con los pasos para Claude y ChatGPT.
  (`dar-acceso <mail> <idbase>` hace lo mismo sin mandar el mail.)
- `usuarios_mcp.ps1 accesos [idbase]`: quién tiene acceso, cuándo se lo invitó y su último ingreso.
- `usuarios_mcp.ps1 quitar-acceso <mail> [idbase]`: baja inmediata (corta sus sesiones; las consultas en curso, en menos de 30 s).
  Si se lo borra de `users` o se deshabilita la base, también pierde el acceso.

**Qué ve el cliente:** agrega la URL → escribe su mail → recibe el código → si tiene varias bases elige una → listo. Cada conexión
nueva le llega por mail ("si no fuiste vos, avisá"). Protecciones: código de un solo uso, vence en 10 min, 3 intentos, 3 códigos
cada 15 min por mail, el código de un mail no sirve para otro y la pantalla no revela qué mails tienen acceso.

## 8. Venderlo: módulo CONECTOR_IA
El acceso por mail exige que el cliente tenga activo (o en prueba vigente) el módulo `CONECTOR_IA`. **Mientras el módulo no
exista en `/admin/modulos` no se exige nada.** Orden:
1. `docs/base-datos/sql-referencia/2026-12-14-001__alfa_central_mcp_modulo_conector.sql` en `ALFA_CENTRAL`. Sin ese permiso
   el conector sigue dejando entrar y lo avisa en el log.
2. Publicar AlfaCore y el conector.
3. Crear el módulo con código `CONECTOR_IA` y **activarlo a quienes ya usan el conector** (incluida ALFA NET): desde ese
   momento los demás quedan afuera.
4. Cargar sus planes. La landing `/landing/conector-ia` recién aparece con un plan activo y visible en el catálogo.

El ingreso con usuario + clave + TOTP (personal de ALFA NET) no depende del módulo.

## Diagnóstico del login
`SELECT TOP 10 DATEADD(HOUR,-3,Fecha) Hora, Evento, Usuario, Detalle FROM dbo.MCP_EVENTO ORDER BY Id DESC` en `ALFA_CENTRAL`:
| Evento | Significa |
|---|---|
| `login_usuario_inexistente` | el usuario no existe (revisar mayúsculas) |
| `login_fallido` | clave incorrecta |
| `totp_fallido` | código de 6 dígitos incorrecto (hora del celular, o QR viejo en Authenticator) |
| `totp_ilegible` | el sitio no puede descifrar el segundo factor: el usuario se creó con otra `SigningKeyPath` |
| `login_rechazado` | usuario inactivo o bloqueado |
| `login_sin_totp` | clave correcta pero el usuario no tiene segundo factor: `configurar-totp` |
| `email_sin_acceso` | pidió código un mail sin acceso activo (no se le envió nada) |
| `email_codigo_enviado` / `email_codigo_fallido` / `email_limite` | código enviado / incorrecto o vencido / demasiados pedidos |
| `email_error_envio` | falló el SMTP (revisar `configurar_email_mcp.ps1`) |
| `refresh_sin_acceso` | se le quitó el acceso: la sesión no se renueva |
| `usuario_bloqueado` | 5 intentos fallidos: esperar 15 minutos (`IA_MCP_OAUTH_MAX_INTENTOS` / `_BLOQUEO_MIN`) |

## Operación
| Necesidad | Cómo |
|---|---|
| **Cortar todo ya** | `UPDATE dbo.TA_CONFIGURACION SET VALOR = 'NO' WHERE CLAVE = 'IA_MCP_HABILITADO'` (≤30 s; corta consultas, login, registro y tokens) o `Stop-Website AlfaCoreMcp` |
| Dar de baja a alguien | SQL del README del proyecto (`Activo = 0` + revocar sus refresh tokens) |
| Olvidó la clave | `DELETE dbo.MCP_REFRESH_TOKEN WHERE UsuarioId IN (SELECT Id FROM dbo.MCP_USUARIO WHERE Usuario='x'); DELETE dbo.MCP_USUARIO WHERE Usuario='x'` y volver a crearlo (paso 4) |
| Cambiar de base (pruebas → real) | Correr los scripts SQL en la base real y volver a correr `instalar_mcp_iis.ps1` con la nueva base |
| Renovar el certificado | Automático (Certify, binding del paso 2). Revisar en Certify que la renovación no falle |
| Actualizar la aplicación | Desde la PC de desarrollo: `scripts\actualizar_mcp.bat` (publica, apaga solo el MCP con `app_offline.htm`, copia a `\\10.8.0.53\c\inetpub\AlfaCoreMcp` preservando `web.config` y `appsettings*.json`, lo enciende y prueba que responda). No toca IIS, AlfaCore ni `C:\ProgramData\AlfaCoreMcp`. Las vistas `dir` nuevas llegan con el deploy de AlfaCore |
| **Respaldo** | Incluir `C:\ProgramData\AlfaCoreMcp\` (clave de firma y `*.totp-key`). Sin la clave de cifrado hay que reinscribir el segundo factor de todos |
| Rotar la clave de firma | Detener el sitio, borrar `signing-key.pem`, iniciar (se genera una nueva). Todos vuelven a iniciar sesión |
| Marcha atrás completa | `Stop-Website AlfaCoreMcp`; opcional `Remove-Website` / `Remove-WebAppPool` y borrar el CNAME `ia`. AlfaCore no se ve afectado |

## Antes de abrirlo al equipo
- El segundo factor (TOTP) ya viene exigido (`IA_MCP_OAUTH_REQUIERE_TOTP = SI`): nadie entra sin su app autenticadora.
- Claves únicas y largas por persona; no reutilizar las de otros sistemas.
- Revisar `MCP_EVENTO` la primera semana (intentos fallidos, bloqueos).
- Dar de baja a quien deje el equipo el mismo día.
- Pasar de la base de pruebas a la real cuando se haya validado con datos conocidos.
