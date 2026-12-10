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

The original project screenshot and additional UI notes are retained in [the previous README](docs/README_legacy.md). More screenshots and a demonstration video would be welcome.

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

## Requirements and building

- Windows and **Visual Studio 2022** with the **.NET desktop development** workload.
- **.NET 8** Windows desktop targeting support.
- Access to the required **DevExpress WPF 24.1.5** packages and a valid license where applicable. DevExpress is a third-party commercial dependency; source availability does not grant its license.
- NuGet package restore for EF Core SQLite, ScottPlot, OpenCvSharp, ImageSharp, WebView2, MathNet.Numerics, and other dependencies declared in the project files.

Open `WpfApp3.sln` in Visual Studio and restore packages, then build/run `DXApplication2.Main`. Despite its name, the solution currently contains the `DXApplication2.Main`, `DXApplication2.Common`, and `DXApplication2.Modules` projects. The test project is present separately.

**Build verification:** The repository was inspected statically; a clean Windows build has not been verified as part of this documentation update. If package restore fails, check DevExpress package-feed access and licensing first.

## Preparing measurement data

The importer uses laboratory-specific folder and CSV conventions. A typical layout is:

```text
[YYYYMMDD]_[Material]/
  [MeasurementMethodsSeparatedByUnderscores]/
    [TimeStamp1].asc
    [TimeStamp2].asc
    ...
    database.csv
```

The date/material folder must precede the measurement-method folder. Method tags are separated with underscores; additional subfolders may be used according to the importer conventions. `database.csv` associates the measurement records with their experimental parameters. The software derives groups, records, dates, materials, and experiment tags from these inputs.

**Before importing your own data:** inspect the importer in `DXApplication2.Main/Services/ImportServices.cs` and the [original detailed data-model notes](docs/README_legacy.md). Naming and CSV conventions may require adaptation to a different laboratory.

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
