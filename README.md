# Database Manager for Labs

A Windows desktop application for organizing, processing, visualizing, and exploring scientific measurement data, with an integrated tool-calling AI assistant and experimental-data monitoring capabilities.

**Current focus:** second-harmonic generation (SHG) measurements and related camera-based workflows. The project is designed around extensible data models and processing modules rather than a single measurement format.

> **Project status:** Active laboratory development. The source code is available for inspection and further development; some functions depend on laboratory-specific data conventions and local configuration. This README describes features present in the source, not a guarantee that every workflow has been independently validated.

## Features

| Area | Capabilities |
| --- | --- |
| Data organization | SQLite-backed groups, time-ordered records, experiment parameters, experiment-type tags, collections, and import/update workflows |
| Data processing | Source-specific raw-processing dispatch, SHG image processing, PSHG-related workflows, ROI selection, background handling, and processed-result management |
| Visualization | Line, scatter, polar, heatmap, contour, and polar-contour plotting modules using reusable rendering components |
| AI assistant | Multi-step LLM tool calling for group discovery, database queries, experiment-series profiling, analysis, plotting, raw-frame diagnostics, GIF generation, and monitor controls |
| Frame diagnostics | `.asc` camera-frame statistics, spatial binning, anomaly candidates, saturation indicators, and ROI signal estimates |
| Monitoring | Folder polling for new `.asc` frames, signal-drop and inactivity checks, optional AI-assisted alert assessment, email and WeCom notification channels |
| Desktop experience | WPF application with modular views, session history, Markdown/LaTeX chat rendering, and saved chat images |

## Screenshots

Main UI:

![Application screenshot](https://github.com/user-attachments/assets/5fced66a-2d57-4800-83eb-fa0d62715d57)

## Architecture

```text
DXApplication2.Main       WPF application, navigation, import and startup
        |
DXApplication2.Modules    Data, records, plotting, preview, collection and Agent UI
        |
DXApplication2.Common
  |-- Models / Data       EF Core / SQLite entities and relationships
  |-- Processing          Measurement-specific processing and dispatch
  |-- Plotting            Reusable plot renderers and configuration
  |-- Roi / Background    ROI selection, background and preprocessing
  |-- IO                  Raw frame readers
  `-- Agent               Tool-calling loop, domain profiling, image tools,
                          monitoring, notifications and session storage

DXApplication2.Tests      NUnit test project (not included in the main solution)
WpfApp3                   Earlier/secondary WPF project retained in the repository
```

### Agent workflow

The LLM receives structured tool descriptions and can call tools across multiple iterations. Tool outputs are returned to the model for further reasoning. Domain-specific tools are preferred for common laboratory operations; read-only SQL provides a fallback for more general questions.

Representative tool groups in `DXApplication2.Common/Agent/AgentTools.cs`:

- **Data access:** `find_groups`, `get_group_profile`, `get_series`, `run_sql`.
- **Plots and exports:** `plot_series`, `make_gif`.
- **Raw frames:** `load_frame`, `frame_stats`, `frame_binning`, `frame_anomaly`, `roi_signal`.
- **Monitoring:** `start_monitor`, `monitor_status`, `stop_monitor`.

The assistant can inspect data and suggest interpretations, but numerical results and scientific claims should be checked against source records. AI-assisted alert assessment is not a substitute for independent instrument interlocks or safety monitoring.

## Prerequisites and building

### Development environment

This is a **Windows-only WPF desktop application**, not a browser application or a cross-platform .NET program. The following requirements are based on the checked-in project files:

| Requirement | Details |
| --- | --- |
| Operating system | Windows (the main project targets `net8.0-windows10.0.17763.0`; other projects target `net8.0-windows`) |
| IDE | Visual Studio 2022 with the **.NET desktop development** workload |
| SDK | .NET 8 SDK and Windows desktop targeting pack |
| UI components | **DevExpress WPF 24.1.5** and `DevExpress.Wpf.ThemesLW` 24.1.5; package access and appropriate license required |
| Packages | NuGet restore, including EF Core SQLite 8.0.29, ScottPlot.WPF 5.0.56, OpenCvSharp4.Windows, ImageSharp, MathNet.Numerics, and WebView2 |
| AI features (optional) | A compatible LLM API endpoint and user-provided API key; core database functions do not require the Agent |
| Notifications (optional) | SMTP account or WeCom webhook, configured locally; the desktop app must remain open for monitoring |

1. Clone or download the repository and open **`WpfApp3.sln`** at the repository root. Despite the solution name, its main projects are `DXApplication2.Main`, `DXApplication2.Common`, and `DXApplication2.Modules`.
2. Restore NuGet packages. If DevExpress packages cannot be restored, configure access to the licensed DevExpress feed; public NuGet alone may not be sufficient.
3. Set **`DXApplication2.Main`** as the startup project, then build and run.
4. On first run, the application creates/updates its SQLite tables through `Bootstrapper.EnsureSchemaAsync()` using the EF Core model. No separate SQLite server or manually executed `CREATE TABLE` script is normally required.
5. In **Configs**, define experiment types before importing data. **A type with the exact name `None` is required**: the importer uses it as the fallback when no method tag matches. Use the `Source`, `Method`, `Pump`, or `None` category as appropriate. Experiment parameter fields are discovered from imported CSV headers and can subsequently be configured in the application.
6. Select a measurement root folder in the application and run the import/update workflow. Follow the file conventions below.

**Build status:** Source and project configuration were reviewed, but a clean Windows build was not independently tested during this documentation update. DevExpress is commercial software; publishing this repository does not redistribute its license.

### SQLite database initialization and location

The application uses **one SQLite database containing multiple related tables**, not one separate database per entity. `AppDbContext.OnConfiguring()` selects:

```text
%LOCALAPPDATA%\SHGManager\shg_data.db
```

For example, `%LOCALAPPDATA%` typically resolves to `C:\Users\<username>\AppData\Local`. The `SHGManager` directory is created automatically. On startup, `Bootstrapper.EnsureSchemaAsync()` generates `CREATE` statements from the current EF Core model and attempts to add missing columns to existing tables. This is a lightweight schema-update routine, **not a substitute for tested database migrations**. Back up the `.db` file before upgrading an existing installation; do not manually recreate or drop tables containing experimental records.

SQLite stores groups, records, tags, metadata, and processed-result references. **Raw `.asc` frames remain on disk**, and `DataRecords.ImageFilePath` points to their locations; moving the source directory can break those references. `DataRecords.ExptParams` stores each record's parameters as JSON text.

### Preparing measurement files

A typical supported directory arrangement is:

```text
<measurement-root>/
  20261209_CrNb3S6/
    PSHG_RA/
      120001.asc
      120002.asc
      database.csv
```

The importer searches recursively for files named **`database.csv`**. Each CSV is treated as a measurement group. The parser searches directory-name tokens (split by underscores) for an eight-digit `yyyyMMdd` date, and interprets tokens **after that date**, excluding recognized experiment-type names, as the material/group name. For this reason, place the date/material component before experiment-method components. Additional subfolders are allowed, but their underscore-separated names also participate in token matching, so avoid accidental method-name collisions.

The CSV must have a header named **`Timestamp`** (case-insensitive). Every nonempty subsequent row creates a record. The importer uses the `Timestamp` cell to find a `.asc` file in the **same directory as `database.csv`**, matching when the `.asc` filename *contains* that timestamp (case-insensitive). It stores the other columns as strings in the `ExptParams` JSON object. If no file matches, the record is still created with an empty image path.

For example, the following is a **format illustration**, not an included sample dataset:

```csv
Timestamp,Temperature,MagneticField,Angle
120001,10,0.2,0
120002,10,0.2,10
```

This would match `120001.asc` and `120002.asc` in the same folder. Keep timestamps unique enough to avoid ambiguous filename matches. The importer uses simple comma splitting, **not a full quoted-CSV parser**: commas inside quoted values are not reliably supported. It also does not validate that every row has the same number of columns. For dependable imports, use simple comma-separated fields with a `Timestamp` column and consistent row widths.

The importer records a SHA-256 hash of each `database.csv` to detect changes. Reimporting an edited CSV may replace its associated records and analysis links. Back up important processed results and the SQLite database before bulk rebuilds or reimports.

### SQL and database relationships

Tables are created from the EF Core model. The following names and relationships are useful when inspecting the SQLite database or writing **read-only** Agent queries:

| Table | Role / important fields |
| --- | --- |
| `DataFolders` | Imported root directories (`Id`, `FolderPath`, `ImportedAt`) |
| `DataGroups` | Measurement groups (`Id`, `Material`, `ExperimentDate`, `CsvPath`, `CsvHash`, `IsHidden`, `IsDeleted`) |
| `DataRecords` | Records (`Id`, `DataGroupId`, `RecordName`, `RowIndex`, `ImageFilePath`, `ExptParams`, `ResultQuantity`, `IsHidden`, `IsDeleted`) |
| `ExperimentTypes` | Configured tags (`Id`, `Name`, `Category`, `DisplayName`) |
| `GroupExperimentTypes` | Group–type join table (`DataGroupId`, `ExperimentTypeId`) |
| `ExperimentParamss` | Parameter catalog (`FieldName`, `DisplayName`, `Unit`, `ExperimentTypeId`) |
| `AnalysisParamss` | Record processing metadata (`DataRecordId`, etc.) |
| `Collections` / `CollectionMembers` | Named collections and their group memberships |

**Note:** The actual EF Core table names include `ExperimentParamss` and `AnalysisParamss` (double `s`), matching their `DbSet` names. Use these names in raw SQL unless you have explicitly changed the schema. The model classes in `DXApplication2.Common/Models/` are the source of truth for the complete column definitions.

The main relationships are:

```text
DataFolders                      (tracked imported roots)
DataGroups.Id  1 ---- * DataRecords.DataGroupId
DataGroups.Id  1 ---- * GroupExperimentTypes.DataGroupId
ExperimentTypes.Id 1 -- * GroupExperimentTypes.ExperimentTypeId
ExperimentTypes.Id 1 -- * ExperimentParamss.ExperimentTypeId
DataRecords.Id 1 ----- * AnalysisParamss.DataRecordId
Collections.Id 1 ------ * CollectionMembers.CollectionId
DataGroups.Id 1 ------- * CollectionMembers.DataGroupId
```

**Example 1 — list recent non-deleted measurement groups:**

```sql
SELECT Id, Material, ExperimentDate, CsvPath
FROM DataGroups
WHERE IsDeleted = 0
ORDER BY ExperimentDate DESC, Id DESC
LIMIT 20;
```

**Example 2 — retrieve the time-ordered records for a group:**

```sql
SELECT Id, RecordName, RowIndex, ImageFilePath, ResultQuantity,
       json_extract(ExptParams, '$.Temperature') AS Temperature
FROM DataRecords
WHERE DataGroupId = 1 AND IsDeleted = 0 AND IsHidden = 0
ORDER BY RowIndex;
```

`Temperature` is an illustrative CSV column; substitute the actual field name stored in `ExperimentParamss`. `RowIndex` is a zero-padded string generated from the CSV row order. `ResultQuantity` can be `NULL` when the result has not yet been processed.

**Example 3 — join groups with experiment-type tags:**

```sql
SELECT g.Id, g.Material, t.Name AS ExperimentType, t.Category
FROM DataGroups AS g
JOIN GroupExperimentTypes AS gt ON gt.DataGroupId = g.Id
JOIN ExperimentTypes AS t ON t.Id = gt.ExperimentTypeId
WHERE g.IsDeleted = 0
ORDER BY g.Id, t.Name;
```

The Agent's `run_sql` tool opens SQLite in read-only mode and accepts a single `SELECT` or `WITH` statement, with a default result cap of 500 rows. It is intended for data inspection and analysis, **not schema administration**. SQL examples above are optional reference queries; they are not setup scripts and should not be executed to initialize the database.

## Data model

The application uses SQLite with Entity Framework Core. Core entities include:

| Entity | Purpose |
| --- | --- |
| `DataGroup` | A measurement group associated with a source CSV and metadata |
| `DataRecord` | An individual time-ordered record with raw-file reference, experimental parameters, and optional processed result |
| `ExperimentParams` | Field catalog, display names, units, and experiment-type association |
| `ExperimentType` / `GroupExperimentType` | Experiment categories and group-to-type relationships |
| `AnalysisParams` | Processing metadata associated with records |
| `Collection` / `CollectionMember` | User-defined group collections |
| `DataFolder` | Imported or selected data locations |

Per-record experimental parameters are stored as JSON, allowing variable parameter sets across experiments. See the model classes in `DXApplication2.Common/Models/` for authoritative fields and relationships.

## AI configuration and monitoring

The AI integration is configured locally. In the current implementation, the default API settings target a DeepSeek-compatible Anthropic-style messages endpoint, and the model/endpoint can be changed in the application settings. The monitoring configuration includes polling interval, inactivity threshold, baseline length, signal-drop ratio, consecutive-low threshold, and optional email/WeCom notification settings.

**Security notice:** The current settings implementations write API credentials and monitoring notification secrets to local JSON files. Do not commit those files or real secrets. For shared deployments, replace plaintext secret storage with an OS-protected credential store, review SQL/data-access permissions, and restrict any automated tool permissions before use. Monitoring depends on the desktop application remaining open.

## Testing and limitations

An NUnit test project exists under `DXApplication2/DXApplication2.Tests`, but its presence does not establish comprehensive automated coverage. Known areas to validate before wider deployment include:

- Import/reimport behavior and consistency of hidden/deleted records.
- Data-processing reproducibility and correctness of ROI/background choices.
- Agent tool selection, database query accuracy, and response grounding.
- Monitoring false positives/negatives, rolling-baseline behavior, file-write completion, and notification delivery.
- Secure handling of API keys, notification credentials, and model-rendered HTML.

See [GitHub Issues](https://github.com/shizhuo-0825/Database-Manager-for-labs/issues) for the public maintenance record. Report bugs with reproduction steps, relevant software version, and **sanitized** example data (never private laboratory datasets or secrets).

## Contributing

Contributions, bug reports, documentation improvements, and reproducible test cases are welcome through GitHub Issues and pull requests. For significant changes, open an issue first to discuss compatibility with existing laboratory data formats and processing workflows.

## Licensing

**No top-level LICENSE file was found in the provided repository snapshot.** Publicly accessible source code is not automatically an open-source license grant. The maintainer should add an explicit project license after reviewing third-party dependencies and redistribution constraints, especially DevExpress.

## Documentation

- [Original README and database notes](docs/README_legacy.md)
- [Issues and maintenance history](https://github.com/shizhuo-0825/Database-Manager-for-labs/issues)
- [Source repository](https://github.com/shizhuo-0825/Database-Manager-for-labs)
