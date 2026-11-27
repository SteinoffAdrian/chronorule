<div align="center">

# ⏱️ ChronoRule

**Temporal Automation Engine, Activity Telemetry & Focus Analytics for Windows**

[![Platform](https://img.shields.io/badge/Platform-Windows%2010%20%2F%2011%20(x64)-0078D6?style=for-the-badge&logo=windows&logoColor=white)](https://github.com/SteinoffAdrian/chronorule/releases)
[![Framework](https://img.shields.io/badge/.NET-8.0%20WPF-512BD4?style=for-the-badge&logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![Database](https://img.shields.io/badge/Persistence-SQLite-003B57?style=for-the-badge&logo=sqlite&logoColor=white)](https://www.sqlite.org/)
[![Architecture](https://img.shields.io/badge/Architecture-Local--First%20%7C%20MVVM-2EA44F?style=for-the-badge)](#architecture)

[Features](#-key-features) •
[Architecture](#-architecture) •
[Installation](#-installation--deployment) •
[CLI & Local API](#-programmatic-control-cli--local-api) •
[Testing](#-test-suite)

</div>

---

## 📋 Overview

**ChronoRule** is a native Windows desktop automation and telemetry platform built on **.NET 8 and WPF**. It combines low-latency Win32 activity tracking with a deterministic, event-driven rule engine, a visual node-based flow designer, and focus analytics.

Engineered around a strict **Local-First** architecture, ChronoRule empowers power users and developers to orchestrate operating system workflows, enforce digital focus habits, and automate repetitive desktop tasks without cloud dependencies or external telemetry.

---

## ✨ Key Features

### ⚙️ Event-Driven Rule Engine (`AutomationEngine`)
* **Multi-Source Triggers:** Reactive execution driven by active window switches (`Win32WindowEventSource`), user idle thresholds (`Win32IdleDetector`), cron-like schedules (`ScheduleHelper`), OS system events (`Win32SystemEventSource`), and global keyboard shortcuts (`GlobalHotkeyService`).
* **Deep Contextual Conditions:** Rule evaluator capable of inspecting running processes, window titles, browser tab identities (`TabIdentityService`), persistent user variables (`VariableService`), and active context profiles.
* **System, File & Network Action Handlers:** Native execution of file system operations (`FileAndCommsActionHandlers`), process lifecycle management, custom toast notifications (`ToastNotificationWindow`), HTTP/Webhook requests (`SystemAndNetworkActionHandlers`), and OS state controls (`Win32SystemControlService`).
* **Execution Guardrails & Undo:** Built-in loop prevention and safety validation (`SecurityGuard`), rule health diagnostics (`RuleDiagnosticsService`), and transactional undo history (`UndoService`).

### 🎨 Visual Flow Designer & Natural Language Authoring
* **Visual Flow Canvas:** Interactive node-based designer (`VisualFlowCanvas`) to wire triggers, conditional branches, and multi-step actions visually.
* **Natural Language Rule Parser:** Author structured automation rules directly from plain-text sentences (`NaturalLanguageRuleParser`), paired with human-readable rule summaries (`RuleNarrativeBuilder`).
* **Isolated Rule Simulator:** Dry-run and test rule logic against simulated system states (`RuleSimulatorService`) before deploying them live, backed by full execution audit logs (`ExecutionHistoryView`).
* **Templates & Portable Rule Packages:** Built-in template gallery (`RuleTemplateFactory`) and shareable `.json`/package bundles (`RulePackageService`) with dependency preview prior to import.

### 📊 Activity Telemetry & Focus Analytics
* **Native Win32 Window & Idle Tracking:** Real-time foreground window detection (`Win32WindowDetector`) and idle time measurement backed by transactional **SQLite** storage.
* **Focus Analytics & Visual Reporting:** Weekly activity heatmaps (`WeeklyHeatmapControl`), vector trend charts (`VectorBarTrendControl`), smart break reminders (`BreakReminderService`), and exportable usage reports (`UsageReportService`).
* **Context Profiles:** Dynamic switching of active rules, tracking categories, and workspace behavior tailored to distinct modes such as Deep Work, Development, Study, or Gaming (`ContextProfileService`).
* **Data Portability & Automated Backups:** Full import/export pipelines (`DataPortabilityService`), scheduled database snapshots (`BackupService`), and internal application health monitoring (`AppHealthService`).

### 🔌 Extensibility & Adaptive Desktop UX
* **Command Palette:** Keyboard-first quick launcher (`CommandPaletteWindow`) for instant navigation across views, rules, and system commands.
* **CLI & Local HTTP API:** External automation support via command-line interface (`CliCommandProcessor`) and a local HTTP server (`LocalApiServerService`) for Stream Deck or script integration.
* **Plugin Architecture:** Extensible runtime support for custom modules (`PluginService`).
* **Adaptive Interface & Localization:** Multi-language localization engine (`LocalizationManager`), dynamic theme engine (`ThemeService`), automatic WCAG contrast calculation (`AdaptiveContrast`), system tray integration (`TrayIconService`), and Windows startup management (`RegistryStartupService`).

---

## 🏗️ Architecture

ChronoRule enforces a clean separation of concerns, decoupling the core Win32 interoperability, persistence, and automation engine from the **WPF MVVM** presentation layer:

```text
ChronoRule/
├── ChronoRule.sln
├── src/
│   ├── ChronoRule.Core/                 # Domain, automation engine & Win32 infrastructure
│   │   ├── Automation/                  # AutomationEngine, condition evaluators & action handlers
│   │   ├── Infrastructure/              # Win32 P/Invoke, structured logging, DPAPI & Registry
│   │   ├── Interfaces/                  # Repository, service & OS abstraction contracts
│   │   ├── Localization/                # Multi-language localization engine
│   │   ├── Models/                      # Rules, flows, telemetry, variables & profile entities
│   │   ├── Persistence/                 # SQLite connection factory, migrations & repositories
│   │   └── Services/                    # NLP Parser, Simulator, Analytics, Backup, API & CLI
│   │
│   └── ChronoRule.App/                  # WPF desktop client (MVVM Pattern)
│       ├── Controls/                    # Visual flow canvas, weekly heatmap & vector charts
│       ├── Infrastructure/              # Global hotkeys, system tray, themes & adaptive contrast
│       ├── Resources/                   # XAML styles, control templates & vector icons
│       ├── ViewModels/                  # Presentation logic (Dashboard, Rule Editor, Simulator)
│       └── Views/                       # Main shell, modals, onboarding wizard & toast windows
│
└── tests/
    └── ChronoRule.Tests/                # Unit & integration test suite (v1 through v4.0)
```

---

## 🚀 Installation & Deployment

### Option 1: Standalone Release (Recommended)

Designed for **Windows 10 / 11 (x64)** users with zero external runtime dependencies:

1. Navigate to the [**Releases**](https://github.com/SteinoffAdrian/chronorule/releases) page.
2. Download the latest **`ChronoRule-Windows10-V4.0.zip`** archive.
3. Extract the contents to a local folder and launch **`ChronoRule.exe`**.

### Option 2: Build from Source

#### Prerequisites
* **OS:** Windows 10 (1809+) or Windows 11 (x64)
* **SDK:** [.NET 8.0 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) with the Windows Desktop (WPF) workload

#### Build & Run Commands

```bash
# Clone the repository
git clone https://github.com/SteinoffAdrian/chronorule.git
cd chronorule/ChronoRule

# Restore dependencies and build in Release configuration
dotnet restore ChronoRule.sln
dotnet build ChronoRule.sln -c Release

# Launch the desktop application
dotnet run --project src/ChronoRule.App/ChronoRule.App.csproj -c Release
```

---

## 💻 Programmatic Control (CLI & Local API)

ChronoRule exposes interfaces for external scripts, Windows Task Scheduler, or hardware controllers:

* **Command-Line Interface (`CliCommandProcessor`):** Query engine status, trigger rules manually, toggle context profiles, and run backups directly from PowerShell or CMD.
* **Local API Server (`LocalApiServerService`):** Lightweight local HTTP endpoint enabling seamless integration with Stream Deck, AutoHotkey, or custom local dashboards.

---

## 🧪 Test Suite

Core engine reliability, security guards, scheduling logic, and all six evolutionary phases of **v4.0** (`V4Part1Tests` – `V4Part6Tests`) are verified by an automated test suite:

```bash
cd ChronoRule
dotnet test tests/ChronoRule.Tests/ChronoRule.Tests.csproj --configuration Release
```

---

## 🔒 Security & Privacy Guarantees

| Principle | Technical Implementation |
| :--- | :--- |
| **100% Local-First** | All activity logs, rules, and execution histories are stored exclusively in a local **SQLite** database. |
| **Zero Cloud Telemetry** | No usage analytics or tracking data are ever transmitted to external servers. |
| **DPAPI Secret Encryption** | Sensitive tokens, credentials, and webhook keys are encrypted per-user via **Windows DPAPI** (`DpapiSecretProtector`). |
| **Granular Privacy Filters** | Configurable exclusion rules (`PrivacyFilterService`) prevent sensitive apps or window titles from being recorded. |

---

## 🤝 Contributing

Contributions, bug reports, and feature proposals are welcome:

1. **Fork** the repository (`https://github.com/SteinoffAdrian/chronorule/fork`).
2. Create a feature branch (`git checkout -b feature/your-feature`).
3. Ensure all unit and integration tests pass (`dotnet test`).
4. Open a **Pull Request** describing your changes.

---

<div align="center">

Engineered by [**Adrián Daniel Steinoff**](https://github.com/SteinoffAdrian)

</div>
