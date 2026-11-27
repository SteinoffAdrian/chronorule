# ChronoRule v.2 — Monitor de Actividad y Motor de Automatización para Windows

Aplicación de escritorio nativa para Windows (.NET 8 + WPF + MVVM + SQLite) orientada al seguimiento automático de uso de aplicaciones y a la ejecución local de reglas de automatización (`CUANDO + SI -> ENTONCES`), operando 100 % en local y sin dependencias en la nube.

---

## Novedades de la Versión v.2

- **Idioma Español (Argentina) predeterminado + Selector en vivo:** Toda la interfaz, tooltips, alertas, menú de bandeja y validaciones utilizan voseo natural por defecto, con cambio instantáneo entre **Español (Argentina)**, **Español (Neutro)**, **English** y **Português**.
- **Perfiles de Estilo Visual seleccionables:**
  - **Moderno / Vibrante:** Bordes redondeados suaves, acentos índigo y tipografía moderna.
  - **Minimalista:** Blanco/negro de alto contraste, líneas limpias y radios discretos.
  - **Sobrio / Editorial:** Paleta cálida marfil/carbón con acento verde petróleo y títulos editoriales.
- **Modo Claro y Modo Oscuro (Blanco / Grafito):** Interruptor rápido en la barra lateral (`Ctrl+T`) y en Configuración, respetando el perfil de estilo activo con contraste validado en todos los controles (`DataGrid`, `ComboBox`, `DatePicker`, `TabControl`, modales y notificaciones).
- **Utilidades cotidianas integradas:**
  - Barra de **meta diaria de actividad** configurable en el panel principal y botón para **copiar el resumen del día o reporte estadístico** al portapapeles.
  - **Recordatorio automático de pausas activas** tras minutos de trabajo continuo.
  - **Plantillas rápidas de automatización** en un clic (*Pausa visual 50m*, *Modo estudio*, *Aviso al volver*, *Cierre nocturno*) y acción **Duplicar regla**.
  - **Barra lateral compacta**, confirmación opcional antes de salir, **restablecimiento a valores predeterminados** y **atajos de teclado** (`Ctrl+1..6`, `Ctrl+T`, `Ctrl+M`, `Ctrl+R`, `F5`).

---

## Arquitectura del Repositorio

```text
ChronoRule/
├── ChronoRule.sln
├── README.md
├── src/
│   ├── ChronoRule.Core/              # Lógica de negocio, persistencia, motor, i18n y Win32 P/Invoke
│   │   ├── Automation/               # Motor de reglas, scheduler, evaluador de condiciones y ejecutor
│   │   ├── Infrastructure/           # Win32 (ventana activa, inactividad, registro HKCU), logger
│   │   ├── Interfaces/               # Contratos desacoplados para testabilidad e inyección
│   │   ├── Localization/             # LocalizationManager multi-idioma (es-AR por defecto)
│   │   ├── Models/                   # Entidades de dominio, configuración, estadísticas y DTOs JSON
│   │   ├── Persistence/              # SQLite WAL, migraciones v1 y repositorios
│   │   └── Services/                 # Monitor de actividad, pausas activas, plantillas, seguridad, ajustes y JSON/CSV
│   └── ChronoRule.App/               # Interfaz WPF (MVVM), temas dinámicos, bandeja del sistema y notificaciones
│       ├── Infrastructure/           # ThemeService, Loc, Converters, TrayIconService, Toasts
│       ├── Resources/                # Diccionario global Styles.xaml con DynamicResource
│       ├── ViewModels/               # Main, Dashboard, Activity, Statistics, Automations, RuleEditor, History, Settings
│       └── Views/                    # Vistas XAML, MainWindow, RuleEditorWindow y ToastNotificationWindow
└── tests/
    └── ChronoRule.Tests/             # Pruebas unitarias xUnit (seguridad, horarios, condiciones, monitor y v.2)
```

---

## Capacidades Principales

### 1. Monitor de Actividad y Detección de Inactividad
- **Ventana activa y proceso:** Detección vía `GetForegroundWindow`, `GetWindowThreadProcessId` y `QueryFullProcessImageNameW`, con caché de nombres visibles (`FileVersionInfo`).
- **Precisión de sesiones:** Garantiza una única sesión activa a la vez, separa el tiempo inactivo (retrocediendo el fin de sesión al instante real del último input vía `GetLastInputInfo`) y realiza checkpoints cada 15 s para recuperar sesiones interrumpidas tras cierres inesperados (`RecoverInterruptedSessionsAsync`).
- **Privacidad por defecto:** La captura de títulos de ventana (`CaptureWindowTitles`) viene desactivada por defecto.

### 2. Estadísticas y Categorización
- **Vista Diaria y Semanal:** Tiempo total activo/inactivo, número de sesiones, aplicaciones más usadas, distribución por categorías, comparación diaria (gráfico de barras) y tendencia porcentual frente a la semana anterior.
- **Categorías personalizables:** 8 categorías iniciales (*Estudio, Trabajo, Productividad, Navegación, Entretenimiento, Gaming, Comunicación, Otros*) más creación/eliminación y asignación/exclusión por aplicación.
- **Filtros y exportación:** Por rango de fechas, categoría, proceso/aplicación e inclusión/exclusión de inactividad, más copiado rápido de reportes al portapapeles.

### 3. Motor de Automatización (`CUANDO + SI -> ENTONCES`)
- **Disparadores (`TriggerType`):** Horario (único, diario o semanal), aplicación iniciada, aplicación cerrada, aplicación en primer plano, inactividad alcanzada, regreso tras inactividad, inicio de Windows y actividad continua alcanzada.
- **Condiciones (`ConditionType`, con negación `NO`):** Franja horaria (incluye rangos nocturnos que cruzan medianoche), días de la semana, aplicación en ejecución, aplicación en primer plano, estado de inactividad, regla habilitada y minutos mínimos de actividad continua.
- **Acciones (`ActionType`):** Abrir aplicación, cerrar aplicación (cierre ordenado `CloseMainWindow`/`WM_CLOSE` antes de cierre forzado opcional), abrir carpeta, abrir URL (`http`/`https`), mostrar notificación toast, esperar retardo y comando personalizado.
- **Seguridad y estabilidad:** Protección contra bucles recursivos, bloqueo de ejecuciones simultáneas, cooldown por regla, lista de procesos críticos protegidos, comandos personalizados deshabilitados por defecto y confirmación interactiva para acciones destructivas.

### 4. Segundo Plano, Almacenamiento Local y Portabilidad
- **Segundo plano:** Instancia única (`Mutex`), ícono en bandeja del sistema (`NotifyIcon`), minimizar al cerrar y arranque opcional con Windows (`HKCU\...\Run --minimized`) sin requerir privilegios de administrador.
- **Almacenamiento local (`%LocalAppData%\ChronoRule\`):**
  - `chronorule.db` (SQLite en modo WAL con `foreign_keys = ON`)
  - `settings.json`
  - `Logs\chronorule-YYYYMMDD.log`
- **Exportación/Importación:** Respaldo y restauración en JSON (`ExportBundle`) y exportación de actividad a CSV con protección contra inyección de fórmulas.
