# Android Alpha UI architecture

| Owner | Alpha A responsibility | Later integration |
|---|---|---|
| Android application and Activity | Initialize the selected backend before any controls, own process-level preferences and report actual host lifecycle | Host system capabilities and callbacks; invoke typed app commands |
| AlphaForm | One Form, responsive navigation and one active ContentPage through PageHost | Keep execution target explicit and consume the same future Local and Remote projections |
| Views | Code-first ModernFormsNext Home, download setup, Downloads, History, Settings and Diagnostics; attach only visible page controls | Bind queue and History to the local repository through UI-neutral projections |
| AlphaState | Version 1 private preferences for selected tab, theme and language | Add versioned portable values only when the corresponding UI has durable semantics |
| ModernTubeDownloader.Core | Shared HTTP(S) source validation used by Android Home and the Windows Expert route | Use existing option intent, format selection, metadata and runtime ownership contracts |
| Platform services | User-triggered Android clipboard read and a consented framework document picker for a fixed diagnostics projection | Add verified runtime adapter in Alpha B, then Android workspace/publication and scheduling adapters |

Home validates an address and shows the host in the download setup preview. Query values and fragments remain in the process draft. This preview performs no network request and creates no job. The runtime-dependent analysis, formats and start action become available after Alpha B. Downloads uses an empty CollectionView. History can load explicitly marked synthetic rows in memory and discard the collection on navigation. Its search filters the active synthetic dataset and never writes an application History record.

Labels, edit fields, list containers, buttons, theme, progress and asynchronous dialogs use the canonical ModernFormsNext control tree. The clipboard adapter reads only a text item after an explicit Paste tap. The document picker writes the fixed, user-reviewed report to its selected provider stream and releases the item. The report exports versions, ABI, page size, display and renderer geometry and lifecycle/dispatcher facts. It excludes device identifiers, media URLs, paths, credentials and diagnostic logs.

Preferences contain no URLs or control serialization. A surviving process retains the Form and draft across Activity replacement. A new process restores only known version-1 fields; unknown versions use defaults. Theme application uses ThemeManager and application palette roles. Later runtime work retains its own process and cancellation owner outside both the Activity and the views. [Shared Core](SHARED-CORE-ARCHITECTURE.md) · [Platform contracts](PLATFORM-ADAPTER-CONTRACTS.md)
