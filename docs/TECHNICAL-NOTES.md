# Notas técnicas

Detalle del comportamiento de la aplicación y de los cambios de cada versión. Para instalarla y usarla, consulta el [README](../README.md).

## Mantenimiento interno (3.2.1)

La gestión de cuentas utiliza un contrato común y capacidades explícitas, con autenticación específica de cada proveedor. El arranque es asíncrono, el almacenamiento cifrado es compartido y los grupos de pruebas se seleccionan por identidad. La interfaz, las rutas y los formatos de datos se conservan; no hay migración ni nuevos temporizadores. [Diseño de los componentes](ARCHITECTURE.md) · [Validación](VALIDATION-3.2.1.md).

## Resets disponibles y avisos (3.4.0)

- Las cuentas de Codex y Claude muestran sus resets acumulados entre la identidad y las cuotas. La fila se oculta si no hay ninguno; al desplegarla aparecen el tipo, los límites afectados y la caducidad en la zona horaria actual de Windows.
- Si el próximo reset conocido caduca dentro de siete días o menos, la fila plegada muestra «Caduca pronto» y el tiempo restante en amarillo. Las caducidades posteriores no generan ese aviso.
- Actualizar/F5 consulta también los resets de todas las cuentas guardadas, conservando los límites de concurrencia y las pausas del proveedor. No activa cuentas ni abre clientes.
- Para un perfil guardado de Claude se prefiere la sesión válida de Code y, si falta o ha caducado, se usa Desktop cuando está disponible. Si Claude omite el inventario, se muestra la última lectura confirmada de esa cuenta, con su antigüedad. Sin datos previos se oculta la fila. Una confirmación de cero retira los resets anteriores.
- Los avisos de una sola línea diferencian conexión, autenticación, servicio y tiempo de espera. Un fallo conserva la última lectura de cuotas y resets, también en una sesión de Claude todavía no registrada.
- Se reutilizan las cachés, el ciclo de consulta y el reloj visible existentes. No se añaden temporizadores, sondeos de conectividad ni procesos auxiliares. [Implementación](available-resets.md) · [Validación y distribución](VALIDATION-3.4.0.md).

## Correcciones de fiabilidad (3.4.1)

- Las cuotas de Codex solo envían credenciales por HTTPS a `chatgpt.com` y `chat.openai.com`, en el puerto estándar. Si `chatgpt_base_url` indica otro destino, la tarjeta avisa y conserva la última lectura. Una respuesta sin una cuota válida también conserva esa lectura.
- La pausa indicada por Codex se aplica tanto a F5 como a su actualización automática. Los demás proveedores siguen su propia pauta. En Claude cada perfil conserva únicamente sus cuotas y resets, y un índice ilegible se indica en su tarjeta.
- El histórico de Claude sigue leyendo las novedades de archivos conocidos al alcanzar el límite del índice, y libera las entradas que quedan fuera del periodo de retención.
- Con el panel oculto se actualiza el texto de la bandeja. En planes sin límite de cinco horas muestra la cuota semanal. Abrir desde Inicio muestra el panel de la instancia existente. El inicio automático permanece en la bandeja.

## Actividad y cuotas (2.2)

- La ventana WPF se crea al primer clic en la bandeja, no al arrancar ni por eventos de actualización. El reloj del panel permanece detenido mientras está oculto.
- El panel adapta sus 382 DIP al monitor. Los colores identifican a cada proveedor y el fondo sigue la barra de tareas. Windows controla la transparencia y el alto contraste.
- El historial conserva hasta 365 días. Las semanas van de lunes a domingo según la hora local y son independientes del reinicio de cada cuota. Los desgloses usan los datos ya cargados.
- El histórico de Codex se obtiene de `CODEX_HOME/sessions` y `archived_sessions`. No es un total de facturación ni incluye otros equipos, nube o registros eliminados antes de indexarlos. «Sin modelo» conserva consumo sin modelo identificable. La caché guarda contadores y posiciones, nunca conversaciones ni credenciales.
- Los contadores acumulados se convierten en incrementos para evitar duplicados; cambiar de cuenta no reinicia el histórico. Archivar un archivo no lo cuenta dos veces. Las fronteras de historial heredado en forks/subagentes se excluyen cuando están presentes. Si falta historial, se muestran los tokens observados. Una fecha sin datos confirmados se distingue de un día con cero tokens.
- Primera indexación por bloques de hasta 16 MiB / aproximadamente 1,5 s (el bloque de E/S en curso y la escritura del índice pueden finalizar después). Continúa cada 10 s mientras el panel esté visible. Se cancela al ocultarlo y se reanuda al abrirlo. Un índice completo solo se actualiza al abrir o pulsar Actualizar: no hay vigilancia continua de conversaciones en segundo plano. La caché se limita a 24 MiB y 20.000 fuentes.
- Actualización conjunta de Codex: máximo dos consultas HTTP simultáneas, 12 s por cuenta y 60 s por lote. No cambia la cuenta activa, no abre/cierra Codex y no renueva tokens. Una sesión rechazada requiere reautenticación mediante el flujo existente. Los errores por cuenta no impiden actualizar las demás. Un 429 detiene las cuentas pendientes y respeta Retry-After (mínimo 60 s); otros lotes tienen una pausa de 15 s.
- Las barras muestran **porcentaje restante**. La marca vertical indica el restante esperado con reparto uniforme a lo largo de la ventana. Para la cuota semanal equivale a 100/7 ≈ 14,3 puntos porcentuales por día.
- «≈X% al reset» estima el saldo semanal que quedará al final del periodo si se mantiene el ritmo observado. «Límite en …» avisa de un posible agotamiento anticipado. La previsión se oculta cuando faltan datos recientes. «Reinicio en …» indica el tiempo restante hasta la próxima renovación.
- Inspiración visual: [OpenUsage](https://github.com/robinebers/openusage). Implementación propia en los controles WPF existentes, sin descargar ni ejecutar esa herramienta y sin bibliotecas de gráficos nuevas.

## Ajustes de interfaz (2.2.1)

- Encabezado «AICountsManager» con el símbolo vectorial de la aplicación, blanco en tema oscuro y oscuro en tema claro. Añadir cuenta es el botón «+» junto a Actualizar.
- Ajustes permite ordenar los perfiles de Codex y Claude junto a las sesiones actuales. `AccountOrder` conserva sus posiciones y `ProfileOrder` mantiene la compatibilidad con los perfiles de Codex.
- El pie resume las cuentas visibles, la antigüedad de su última lectura y el reinicio más próximo.
- Menú contextual con estilos propios, sin el margen blanco de iconos/marcas del menú clásico. Conserva navegación por teclado y estados deshabilitados.
- Las notificaciones de tema no vuelven a aplicar el material DWM cuando el tema no ha cambiado.

## Planes de cuenta (2.2.2)

- La cabecera de cada tarjeta muestra el plan devuelto por la consulta habitual de cuotas: Plus, Pro 100, Pro 200, Pro 500, etc. No se deducen multiplicadores a partir del consumo. Una cuenta todavía no consultada no inventa un plan; los identificadores nuevos se muestran como «Otro plan».
- La sección completa de 5 h se oculta en planes Pro y Business Premium únicamente cuando una respuesta válida contiene una sola ventana semanal y ninguna de sesión. Un error, una respuesta vacía o una ventana desconocida no se interpretan como ausencia de límite. Las lecturas previas se conservan al fallar una actualización.
- El plan y la configuración de ventanas se guardan junto a las cuotas. No hay consultas, temporizadores ni procesos nuevos. Un cambio de plan o de límites se refleja en la siguiente actualización.
- Referencias: [tipos del protocolo Codex](https://github.com/openai/codex/blob/main/codex-rs/protocol/src/auth.rs), [planes Pro](https://help.openai.com/en/articles/9793128-about-chatgpt-pro-tiers) y [límites de cinco horas](https://help.openai.com/en/articles/20001516-managing-usage-with-gpt-6-astra-in-work-and-codex).

## Interacción compacta (2.2.3)

- Retirada la franja de mensajes de actualización: el resultado permanece en las tarjetas y en el pie. Se conserva el bloqueo de consultas repetidas y Retry-After. Los errores que impiden completar una acción se muestran en un diálogo; los errores de cuotas siguen junto a cada cuenta y los del histórico en su panel.
- Sin anotaciones al pasar el ratón por el panel, sus botones, tarjetas o ajustes. Los controles conservan nombres accesibles y navegación por teclado.
- Pulsar una barra o su día muestra el total exacto de tokens observado ese día, su fecha y su reparto por modelo. Pulsarlo otra vez recupera el resumen. La semana del gráfico no se mueve al seleccionar un día; las flechas y Hoy/Semana reinician la selección. Los días futuros no se pueden seleccionar. Se reutilizan los datos ya cargados.
- `self_serve_business_prolite` se identifica como «Business Premium». Sus observaciones semanales ya guardadas también compactan la tarjeta sin una consulta extra. Los identificadores Business genéricos no se presentan como Premium ni pierden su barra de sesión.
- Premium cuesta 100 USD/mes con facturación anual o 125 USD/mes con facturación mensual; la consulta de cuotas no distingue la modalidad de facturación, por lo que la etiqueta muestra el nivel y no un precio supuesto. [Referencia oficial](https://help.openai.com/en/articles/8542115-chatgpt-business-general-faq).

## Consulta común por proveedor (2.3.5)

- Todos los porcentajes de cuotas y previsiones se muestran como enteros, igual que Codex. Los cálculos internos conservan su precisión; por ejemplo, 99,9934 % se presenta como 100 %.
- `QuotaDisplay` es la implementación común para porcentajes, anchura de barras, posición de la referencia semanal, resets y previsión. Las tarjetas de Codex y de proveedores externos consumen el mismo resultado; las ventanas de cinco horas no muestran ritmo semanal.
- `IQuotaProvider` adapta únicamente la consulta y normalización de cada plataforma. `QuotaQuery` comparte plazo/cancelación y valida el tipo de solicitud. El registro de proveedores comparte caché, errores, actualización y ajustes; cualquier adaptador registrado aparece automáticamente en el menú de conexión, los ajustes y el orden conjunto.
- Codex y Claude admiten perfiles guardados. El registro de consultas de sesiones actuales permanece separado de los gestores de cuentas. Antigravity y Cursor siguen siendo de solo consulta.
- Sin procesos auxiliares, temporizadores ni sondeos adicionales. Los históricos siguen aislados por origen.

## Orden conjunto y ritmo semanal (2.3.1)

- Ajustes → Orden de las cuentas incluye Codex y los proveedores conectados, con sus logos. Sus tarjetas comparten una única lista y pueden intercalarse. El orden existente de Codex se conserva al migrar; renombrar, actualizar o cambiar de sesión no altera las posiciones. Los proveedores temporalmente desactivados conservan su posición al volver a conectarse.
- `AccountOrder` utiliza claves distintas para Codex, los perfiles guardados de Claude y las sesiones de los demás proveedores. Al cambiar el orden se mantienen las posiciones de los proveedores desactivados.
- La referencia recomendada y la previsión se calculan exclusivamente para ventanas semanales de 10.080 minutos. OpenAI, Antigravity y los futuros adaptadores usan la misma fórmula y presentación. Las ventanas de cinco horas solo muestran consumo y reset.
- La raya semanal se muestra desde el comienzo de una ventana válida; la previsión mantiene la protección contra datos prematuros (primer 3 % de la semana). Datos desconocidos, vencidos o antiguos no producen marcas ni previsiones.
- No se añaden consultas, tareas en segundo plano ni temporizadores.

## Proveedores y resumen (2.3.0)

- Codex conserva los perfiles, orden, cambio de cuenta, verificación, actualización conjunta y recuperación de errores. Sus credenciales y cachés mantienen el formato existente.
- `IQuotaProvider`, `QuotaRequest`, `ProviderUsage` y `ProviderQuota` separan la consulta y el resultado común de los protocolos de cada proveedor. `QuotaQuery` aplica una cancelación/plazo común de 12 s; `CurrentProviderRegistry` registra consultas de sesiones actuales, aísla fallos y limita su concurrencia a dos. El lote manual mantiene un presupuesto global de 60 s. Un adaptador conserva el cliente y la semántica de cuotas de Codex.
- Antigravity consulta el catálogo de cuotas de Hub. Las cuentas personales priorizan `daily-cloudcode-pa.googleapis.com` y las empresariales (`business`, `enterprise`, `gcp`, `oauth-business`) priorizan `cloudcode-pa.googleapis.com`. Una respuesta con cuotas válidas conserva los porcentajes y reinicios de ese servidor. El segundo servidor sirve de respaldo cuando el primero falla o carece de cuotas utilizables. Argon solo aparece cuando la cuenta tiene una cuota independiente.
- «NEW», junto a 5 h o Semanal, identifica una lectura reciente con consumo exactamente cero y una ventana completa desde la fecha de consulta (tolerancia de un minuto). Un 100 % redondeado no basta. «RESET» indica que venció la fecha guardada y falta actualizar; no se inventa el nuevo saldo. Los avisos se recalculan con el reloj del panel, que se detiene al ocultarlo, sin consultas, animaciones ni temporizadores nuevos.
- Antigravity consulta directamente Google Cloud Code con la sesión `gemini:antigravity` del Administrador de credenciales de Windows. No necesita que la aplicación esté abierta. Si el acceso ha caducado o Google lo rechaza, se renueva mediante OAuth; los tokens derivados se conservan solo en memoria y se invalidan al cambiar/desaparecer la credencial original. Se admiten las credenciales con `id_token` y el formato actual con `id_token_email`, también con envoltura `go-keyring-base64`. No se modifica la credencial de Antigravity. Los fallos de red y 429 no provocan renovaciones. Las conexiones remotas validan TLS y rechazan redirecciones.
- El servidor local es un respaldo si no hay credencial compatible y un complemento de hasta 2 segundos para cuotas adicionales no expuestas por Google, solo cuando coincide la identidad. El descubrimiento WMI y la tabla TCP se leen solo al actualizar, fuera del hilo de interfaz. Las solicitudes se limitan a puertos de ese proceso en `127.0.0.1`, sin proxy ni redirecciones. La excepción de certificado autofirmado se limita a HTTPS de loopback. La identidad se comprueba antes y después de leer las cuotas; sesiones diferentes no se mezclan.
- La tarjeta reproduce Gemini semanal/5 h, Claude-GPT semanal/5 h y Gemini 4 Argon semanal cuando está disponible. Cada ventana conserva su reset y porcentaje restante. No se infiere acceso a Argon a partir del plan ni se interpreta un dato ausente como 0 o 100 %.
- Es necesario haber iniciado sesión en Antigravity al menos una vez. No se inicia, cierra ni cambia su cuenta desde AICountsManager. Si la consulta falla, se identifica la última lectura como antigua; una cuenta distinta reemplaza la lectura anterior completa. `+` permite añadir Codex o Claude, o conectar otros proveedores actuales. Ajustes permite activar y desactivar todos los proveedores.
- La barra superior `Hoy / Semana / Cuotas` reúne los tokens diarios, los tokens semanales y el resumen por proveedor en un mismo recuadro. La vista inicial es `Hoy`; el histórico conserva sus flechas de navegación, selección de días y desglose por modelos. La rosquilla reparte los tokens registrados de la semana natural actual (lunes a hoy) entre proveedores: un segmento por proveedor, incluyendo todos los modelos de Antigravity. No usa ni suma porcentajes de cuota; las cuotas siguen en las tarjetas de las cuentas. Los colores identifican al proveedor. Los proveedores sin uso no generan segmentos y el historial incompleto se indica como parcial.
- Las barras diarias de tokens apilan los modelos de cada proveedor; la suma sigue siendo diaria y transversal a las cuentas. Se conservan Hoy/Semana, navegación, selección del día y modelos. Los modelos se identifican por proveedor y nombre, también en «otros modelos»: nunca se atribuyen tokens de Codex a Antigravity ni se deducen tokens de un porcentaje de cuota. El estado conserva `sin historial local` cuando falta la fuente; el desglose de modelos omite proveedores desconocidos y filas sin tokens en el periodo seleccionado.
- Antigravity lee `~/.gemini/antigravity*/conversations/*.db`, solo `gen_metadata.data` y la fecha en `steps.metadata`, con SQLite incluido en Windows (`winsqlite3.dll`). Se extraen los campos de contabilidad protobuf, nunca se conservan mensajes. Se suman entrada, prompt de sistema, salida y caché leída. Los registros sin fecha válida no se asignan a un día ficticio. El último tramo se relee para capturar generaciones que se completan, reemplazándolas por índice en vez de sumarlas de nuevo.
- El índice de Antigravity usa la misma retención de 365 días, caché persistente de hasta 8 MiB, hasta 1.024 fuentes/100.000 generaciones, blobs de hasta 1 MiB y bloques de lectura de 8 MiB/aproximadamente 750 ms. Las bases sin cambios no se vuelven a consultar. Cancelación y recuperación aprovechan el flujo existente del histórico; no hay vigilancia continua ni temporizadores nuevos. El tiempo de una operación SQLite/E/S en curso y la agregación/escritura pueden exceder el presupuesto suave del bloque.
- Nuevos archivos locales: `cache/provider-antigravity.json`, `config/provider-antigravity.json`, `cache/antigravity_history.json`. No contienen CSRF ni OAuth; las cuotas incluyen únicamente métricas y metadatos de identificación visibles.
- Claude y Cursor tienen adaptadores propios. Claude dentro de Antigravity continúa siendo un grupo de cuota de Antigravity, separado de la cuenta directa de Claude.
- Verificación de protocolo y fuente del histórico: [documentación de Antigravity en OpenUsage](https://github.com/robinebers/openusage/blob/main/docs/providers/antigravity.md). Se ha consultado su código y el servidor local instalado, sin instalar ni ejecutar OpenUsage. Logos vectoriales con fondo transparente procedentes de sus recursos MIT: atribución/licencia en `../assets/provider-icons-LICENSE.txt`. La interfaz y el código de integración Windows son propios.
- Los endpoints y el formato de Antigravity no son una API pública estable. Si cambian, se informa de la ausencia de datos y se conserva Codex operativo.

## Interfaz nativa

- Tema claro u oscuro según la barra de tareas (`SystemUsesLightTheme`), aunque las aplicaciones usen otro tema. Cuando Windows aplica un color de acento a la barra, el panel usa su misma mezcla: 80 % de `SystemAccentColorDark2` sobre el escritorio desenfocado. Alto contraste respeta los colores del sistema.
- Acrylic nativo de DWM en Windows 11 22H2 o posterior cuando los efectos de transparencia están activos. El fondo y las filas WPF dejan pasar el material del compositor; texto y barras permanecen nítidos. Con el ahorro de energía activado, o en otros casos, se usa un fondo sólido legible.
- Todas las tarjetas usan el mismo control de cuota. El saldo restante está debajo de la barra a la izquierda, el tiempo de reinicio a la derecha y la previsión semanal encima. Si el proveedor confirma que el plan solo tiene límite semanal, se oculta la sesión de cinco horas.
- El panel se abre en el monitor del cursor y ajusta su tamaño al área de trabajo.
- Las filas se reutilizan al actualizar; al retirar perfiles se liberan sus controles y menús.
- El consumo muestra porcentajes restantes, fechas de reinicio, errores y antigüedad del dato. Un reinicio vencido muestra «Sin datos» hasta una nueva consulta, nunca un 100 % supuesto.
- Añadir, renombrar y eliminar son operaciones asíncronas y se serializan con los cambios de cuenta. Salir se bloquea mientras hay una operación de credenciales en curso.
- Los nombres admiten letras Unicode, números, espacios, guiones, guiones bajos y puntos interiores; se rechazan rutas, dispositivos reservados y puntos finales. Los directorios inválidos heredados se ignoran sin borrarlos.
- Un fallo de verificación restaura la sesión anterior, incluida la ausencia de auth.json.
