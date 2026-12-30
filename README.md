# AICountsManager

Gestor de cuentas y consumo de herramientas de IA para la bandeja de Windows: Codex, Claude, Antigravity y Cursor. Muestra las cuotas y los tokens usados, y permite alternar entre varias cuentas de Codex y de Claude.

[Instalar](#instalar-en-un-ordenador-nuevo) · [Primer uso](#primer-uso) · [Si algo falla](#si-algo-falla) · [Desarrollo](#desarrollo)

## Instalar en un ordenador nuevo

Instalar es ejecutar el archivo `Setup.exe`. No hace falta abrir una terminal, ni tener .NET, ni descargar el código.

**Necesitas** Windows 10 2004 (19041) o posterior, o Windows 11. No funciona en macOS ni en Linux. Para ver cuentas, las aplicaciones de esos proveedores deben estar instaladas y con la sesión iniciada.

### 1. Consigue el instalador

El nombre indica la versión y el tipo de procesador (se ve en Configuración → Sistema → Información → Tipo de sistema):

| Tu equipo | Archivo |
|---|---|
| Intel o AMD (x64) | `AICountsManager-<versión>-win-x64-Setup.exe` |
| Windows en ARM | `AICountsManager-<versión>-win-arm64-Setup.exe` |

Este repositorio **no publica instaladores para descargar**: el botón «Code → Download ZIP» de GitHub baja el código fuente, no la aplicación. Pide el `Setup.exe` a quien distribuya la aplicación o, si no lo tienes, [genéralo tú](#generar-el-instalador-desde-el-código).

### 2. Instálalo

1. Haz doble clic en el `Setup.exe`. Se instala solo para tu usuario, sin permisos de administrador.
2. El instalador no está firmado, así que Windows SmartScreen o el antivirus pueden avisar o retenerlo mientras lo analizan. Continúa solo si conoces el origen del archivo; en un equipo de empresa, espera al análisis o consulta con informática.
3. En el asistente puedes marcar «Iniciar AICountsManager con Windows» y el acceso directo del escritorio.
4. Al terminar se abre el panel. Después lo tienes en el menú Inicio y en el icono de la bandeja, junto al reloj (puede estar dentro de la flecha de iconos ocultos).

Para actualizar, cierra la aplicación desde el icono de la bandeja → Salir y ejecuta el instalador nuevo. Tus cuentas y ajustes se conservan.

También existe la versión `Portable.zip`: descomprime **todo** el ZIP y ejecuta `AICountsManager.exe`. No copies solo el EXE.

## Primer uso

- **Codex:** aparece activado. Si ya tienes la sesión iniciada, verás tu cuenta sin añadir nada.
- **Claude:** actívalo en Ajustes → Proveedores. Sirve la sesión de Claude Desktop o de Claude Code.
- **Antigravity y Cursor:** actívalos en Ajustes. Muestran la sesión que tengan abierta.
- **Otra cuenta de Codex o Claude:** solo si quieres alternar entre varias. Cierra esa aplicación, pulsa «+ → Añadir cuenta», ponle nombre y después inicia sesión en ella con la cuenta nueva. La que tenías se guarda como «Codex anterior» o «Claude anterior».

## Si algo falla

| Lo que ves | Qué hacer |
|---|---|
| Se abre una ventana negra de terminal | Se está ejecutando desde el código fuente, no instalada. Ciérrala e [instala con el `Setup.exe`](#instalar-en-un-ordenador-nuevo). |
| «Codex no encontrado» | Instala Codex o desactívalo en Ajustes. Si está en una ruta poco habitual, define la variable de entorno `CODEX_BINARY` con la ruta completa de `codex.exe`. |
| Codex pide iniciar sesión y ya la tienes | Usa Ajustes → «Guardar sesiones en archivo» y reinicia Codex. |
| Claude pide iniciar sesión | Abre Claude Desktop o Claude Code, inicia sesión y pulsa Actualizar (F5). |
| No aparece el icono | Búscalo en la flecha de iconos ocultos de la barra de tareas, o abre AICountsManager desde el menú Inicio. |

## Panel y cuentas

- **Hoy** muestra el total de tokens y su reparto. Pulsa un proveedor para abrir su desglose por modelo.
- **Semana** permite elegir un día y **Cuotas** reparte los tokens de esa semana por proveedor. Las tarjetas muestran los límites de cada cuenta.
- **Calendario** muestra la actividad diaria. Pulsa una fecha para ver su desglose o el mes para abrir el selector de meses y años.
- Debajo del resumen se muestran las tarjetas de todos los perfiles de los proveedores habilitados. Las tarjetas conservan el color y la transparencia del panel. El pie indica cuántas cuentas están al día, el total y el próximo reinicio.
- **F5** actualiza las cuotas y los resets de las cuentas guardadas, incluidas las de Claude con una sesión válida.

## Uso diario

- Clic izquierdo en el icono: abre o cierra el widget.
- El clic derecho permite abrir el panel, actualizar las cuotas y salir.
- El botón Activar cambia al perfil guardado, con confirmación previa.
- Actualizar (o F5) consulta las cuotas de todas las cuentas guardadas y actualiza el histórico local de tokens. Escape oculta el panel.
- El cambio requiere que el cliente correspondiente esté cerrado. No abre ni cierra aplicaciones automáticamente y no depende de los otros proveedores.
- Al activar otra cuenta guardada, la organización local de la cuenta saliente se añade a la suya, sin borrar nada: proyectos y chats locales de Codex, e índices de sesiones de Code en Claude Desktop. No copia carpetas ni transcripciones. [Alcance, respaldo y recuperación](docs/LOCAL-ORGANIZATION.md).
- Si Codex esta cerrado, el cambio preserva la sesión sin abrir la aplicación; el modo estricto puede usar un app-server temporal.
- Un watcher de `auth.json` guarda inmediatamente las renovaciones de tokens en el perfil que coincide por identidad.
- Cada cinco minutos el gestor consulta las cuotas de las sesiones activas de los proveedores habilitados. Puedes actualizar todas las cuentas a mano.
- Las cuentas no activas muestran su última consulta conjunta; los fallos conservan la lectura previa y su antigüedad.
- El texto de la bandeja resume el saldo principal de cada cuenta activa en el orden de los proveedores en Ajustes.

## Gestión de perfiles

- `+ → Añadir cuenta de Codex` pide un nombre nuevo, conserva primero la sesión actual (aunque todavía no estuviera guardada) y deja preparado Codex sin sesión para que lo abras y completes un nuevo inicio de sesión. No duplica las credenciales anteriores bajo el nombre nuevo ni genera tokens ficticios.
- El alta pendiente se captura por eventos de `auth.json` y sobrevive a un reinicio del gestor. `Cancelar alta` restaura la cuenta anterior; si el nuevo inicio de sesión ya terminó, conserva esa nueva cuenta. Las cuentas existentes no se borran ni se revocan.
- Ajustes → Proveedores permite desactivar también Codex: oculta sus cuentas e histórico, detiene su watcher y evita consultas y exploraciones del historial. Los perfiles y su orden se conservan y se recuperan al activarlo. Completa o cancela un alta antes de desactivar su proveedor.
- El menú `…` de cada cuenta permite renombrar o eliminar un perfil.
- «Verificar al cambiar de cuenta en Codex» activa la verificación estricta mediante un servidor temporal. Puede tardar unos segundos.
- «Carpeta de datos» y «Registros» abren las carpetas correspondientes desde Ajustes. Si el gestor detecta un archivo de configuración o un alta de Codex ilegibles, muestra el nombre del archivo y deja Codex en pausa hasta que se repare el archivo y se reinicie el gestor.
- La app puede crear un acceso directo de inicio en Windows para arrancar con la sesion del usuario.
- Si `CODEX_HOME` no esta definido, se usa `%USERPROFILE%\\.codex`.

## Proveedores y recursos

Claude y Cursor están desactivados por defecto. Se activan individualmente en Ajustes, igual que Antigravity. Codex y Claude gestionan varias cuentas; Antigravity y Cursor consultan la sesión actual. [Alta, cambio y recuperación de cuentas](docs/CLAUDE-ACCOUNTS.md). [Contratos, fuentes y límites de la integración](docs/PROVIDERS.md).

Sin servicios, procesos auxiliares permanentes, bibliotecas de gráficos, telemetría ni nuevos temporizadores. Las cuotas reutilizan el ciclo de cinco minutos. Los históricos solo se leen al abrir/actualizar el panel; desactivar un proveedor evita sus lecturas y peticiones. WPF continúa creándose al primer uso.

Para Codex se requiere su instalación y autenticación en archivo (`cli_auth_credentials_store = "file"`). Claude necesita un inicio de sesión de Claude Code o Claude Desktop en Windows; Cursor, el de su aplicación. Las sesiones externas caducadas se renuevan desde sus clientes. AICountsManager solo sustituye la sesión de Claude durante una acción explícita de alta, activación o cancelación.

## Datos y privacidad

Los datos permanecen fuera del paquete, en `%APPDATA%/AICountsManager`; la desinstalación los conserva. Los paquetes no incluyen cuentas ni credenciales del desarrollador.

### Almacenamiento local

- Perfiles: `%APPDATA%\\AICountsManager\\accounts\\`
- Backups: `%APPDATA%\\AICountsManager\\backups\\`
- Histórico numérico: `%APPDATA%\\AICountsManager\\cache\\token_history.json`
- Cache: `%APPDATA%\\AICountsManager\\cache\\usage_cache.json`
- Config app: `%APPDATA%\\AICountsManager\\config\\app_config.json`
- Logs: `%APPDATA%\\AICountsManager\\logs\\app.log`
- Diario transaccional sin secretos: `%APPDATA%\\AICountsManager\\transactions\\current.json`
- Config Codex: `%USERPROFILE%\\.codex\\config.toml`, o `CODEX_HOME\\config.toml` si `CODEX_HOME` esta definido.
- Auth activo: `%USERPROFILE%\\.codex\\auth.json`, o `CODEX_HOME\\auth.json` si `CODEX_HOME` esta definido.

### Seguridad

- No guarda contrasenas.
- No muestra el contenido de `auth.json`.
- No registra tokens en los logs. El diario de Codex usa huellas; la recuperación de Claude guarda una copia cifrada con DPAPI.
- No implementa un inicio de sesión OAuth propio. Antigravity puede renovar en memoria su acceso existente para consultar cuotas con el cliente cerrado.
- Nunca ejecuta `logout`, porque esa operacion puede revocar credenciales.
- No rota cuentas automaticamente.
- No cambia de cuenta al llegar a un limite.
- Los perfiles y copias permanecen en este equipo. Las consultas de consumo y verificación se comunican con los servicios de Codex usando la sesión existente.
- Las escrituras de credenciales son atomicas: temporal en el mismo directorio, `Flush(true)`, permisos restringidos, `File.Replace` y lectura de verificacion.
- Un semáforo con nombre serializa las operaciones de credenciales entre instancias de la misma sesión de Windows. Una generacion con `last_refresh` anterior nunca sustituye a otra mas nueva.
- Los backups nuevos solo se crean al eliminar explicitamente un perfil y se deduplican por huella. No se crean backups al observar una renovacion ni al consultar porcentajes.

### Identidad y recuperación

La asociacion entre el `auth.json` activo y un perfil se realiza con los identificadores presentes en los tokens (`chatgpt_user_id`/`sub`, `account_id` y workspace). `ActiveProfile` solo se usa para resolver duplicados que ya coinciden en identidad; nunca basta por si mismo para sobrescribir credenciales.

Si una verificacion estricta devuelve `refresh_token_invalidated`, la aplicacion restaura la cuenta saliente y ofrece preparar la cuenta de destino para reautenticacion. Tras un login correcto, el watcher captura el nuevo `auth.json` sin esperar al temporizador de consumo.

El diario transaccional de Codex no contiene tokens y permite reconciliar un cambio interrumpido. Si la identidad activa no pertenece a ningun perfil guardado, AICountsManager no la sobrescribe: exige guardarla primero.

### Migración desde una versión anterior

Cierra la aplicación anterior. Conserva la ruta de datos indicada en Ajustes → Almacenamiento y ejecuta `./scripts/migrate_data.ps1 -Source "<ruta actual>"`. El script traslada la carpeta completa a `%APPDATA%/AICountsManager`, comprueba sus huellas y se niega a mezclar o sobrescribir un destino existente. Recrea el acceso de inicio desde el instalador o desde Ajustes. No copies cuentas dentro del paquete de distribución.

## Más información

- [Notas técnicas y cambios por versión](docs/TECHNICAL-NOTES.md)
- [Cuentas de Claude](docs/CLAUDE-ACCOUNTS.md) · [Organización local al cambiar de cuenta](docs/LOCAL-ORGANIZATION.md)
- [Proveedores](docs/PROVIDERS.md) · [Arquitectura](docs/ARCHITECTURE.md)

### Detección y consulta de consumo

- La deteccion busca, por este orden: `codex.exe` en `PATH`, el paquete de Microsoft Store `OpenAI.Codex`, `%LOCALAPPDATA%\\OpenAI\\Codex\\bin` y la instalacion global de npm.
- La cuenta que Codex tiene abierta se muestra sin necesidad de guardarla; solo se guarda al anadir otra cuenta, igual que en Claude.
- La sesion de Claude Desktop se localiza tanto en `%APPDATA%\\Claude` como en las carpetas de la instalacion directa y de Microsoft Store (`%LOCALAPPDATA%\\Claude-Data`).
- Todas las consultas de uso utilizan HTTP sin lanzar procesos auxiliares: `https://chatgpt.com/backend-api/wham/usage` o la base definida en `config.toml`.
- Las ventanas se clasifican por `windowDurationMins`: 300 minutos para la sesion de cinco horas y 10.080 minutos para la semanal.
- Un 401/403 al consultar consumo solo indica que el `access_token` no fue aceptado; no se interpreta como prueba de que el `refresh_token` haya sido revocado.

## Desarrollo

Esta sección es para modificar la aplicación. **No sirve para instalarla**: estos comandos la ejecutan desde el código, con una terminal abierta.

```cmd
scripts\run_dev.cmd
```

Tambien puedes ejecutar directamente:

```powershell
dotnet run --project src\AICountsManager.App\AICountsManager.App.csproj
```

`run.py` sigue disponible como wrapper minimo, pero no es necesario.

Tambien puedes usar:

```cmd
python run.py
```

Pruebas de regresion (usan exclusivamente credenciales ficticias y directorios temporales):

```powershell
dotnet run --project src\AICountsManager.Tests\AICountsManager.Tests.csproj
```

Para ejecutar el grupo de regresiones de cuentas, cuotas e interfaz, añade `-- --review-tests` al comando de pruebas.

### Estructura del repositorio

- `src/AICountsManager.App/`: lógica de sesiones, bandeja WinForms e interfaz WPF.
- `src/AICountsManager.Tests/` contiene las pruebas de regresión y los renderizados WPF.
- `assets/`: iconos y recursos estaticos usados por la app.
- `scripts/`: scripts de build y publicacion.
- `run.py`: wrapper minimo para ejecutar `dotnet run`.

`dist/`, `artifacts/`, `bin/` y `obj/` son salidas generadas y no deben versionarse.

### Generar el instalador desde el código

Solo hace falta si nadie te ha pasado el `Setup.exe`. Se hace una vez, en un equipo con conexión a internet, y el instalador resultante sirve para otros equipos del mismo tipo.

1. Instala el [SDK de .NET 10](https://dotnet.microsoft.com/download/dotnet/10.0) (10.0.402 o un parche posterior de la serie 10.0.4xx, según `global.json`), [PowerShell 7](https://learn.microsoft.com/powershell/scripting/install/installing-powershell-on-windows) e [Inno Setup 6](https://jrsoftware.org/isdl.php).
2. Descarga el código (`git clone https://github.com/jmartinlapena/AICountsManager.git`, o «Code → Download ZIP» y descomprímelo).
3. En la carpeta del proyecto, ejecuta:

```powershell
pwsh ./scripts/build_release.ps1 -Runtime win-x64
```

En un equipo ARM usa `-Runtime win-arm64`. Sin `-Runtime` se generan los dos. El instalador queda en `artifacts/releases/<versión>/`.

Si Inno Setup está en otra carpeta, añade `-Iscc` con la ruta de `ISCC.exe`; si `dotnet` no está en `PATH`, añade `-Dotnet` con la suya.

El script lee la versión del proyecto y genera los instaladores, ZIP portables, manifiestos y sumas SHA-256 en `artifacts/releases/<versión>/`. Comprueba la arquitectura y las dependencias de ambos paquetes. En la arquitectura nativa, `--self-test` carga WPF, el icono y SQLite sin abrir perfiles ni iniciar la bandeja.

`-SigningThumbprint` y `-SignTool` permiten firmar aplicación e instalador con un certificado de publicación. Sin ellos, el manifiesto registra `Signed: false`. El proceso ya no depende del hash de un EXE aceptado en un ordenador concreto.

El workflow `.github/workflows/release.yml` ejecuta el mismo flujo en Windows y adjunta los paquetes como artefactos al lanzarlo manualmente o crear una etiqueta `v*`. No publica automáticamente una release ni instala una instancia adicional. ARM64 se compila y valida estructuralmente desde x64; la prueba de ejecución requiere un equipo ARM64.

### Comprobación visual aislada

Para generar PNG de los temas, ajustes y estado vacío con cuentas ficticias, sin abrir Codex:

```powershell
dotnet run --project src/AICountsManager.Tests/AICountsManager.Tests.csproj -- --render-ui artifacts/ui-preview
```

Estas capturas verifican el contenido WPF con fondo sólido; el desenfoque de DWM depende del compositor y de la configuración de Windows. Para abrir una vista previa durante dos minutos con cuentas ficticias y el material nativo:

```powershell
dotnet run --project src/AICountsManager.Tests/AICountsManager.Tests.csproj -- --preview-ui
```

La validación de arranque del paquete es obligatoria por defecto. `-SkipLaunchTest` solo permite producir artefactos sin ejecutarlos cuando el equipo de compilación lo bloquea; el manifiesto registra `LaunchValidated: false`. No equivale a una distribución validada.
