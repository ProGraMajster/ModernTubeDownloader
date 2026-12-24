# Windows 3W · Expert presentation

From **Ctrl+K → yt-dlp Expert CLI**, search for `--console-title`, `--bidi-workaround`, the current label or the Polish label. Enter focuses the corresponding control without inserting text. Both Classic and Modern Dashboard use the same dialog. The settings apply to that window only. Output and error stay separate.

- **Show activity in title** defaults off. Checking it adds the localized running status to the Expert window during a utility operation. Uncheck to return to the ordinary title. Closing the window cancels work and detaches the language listener. Cancellation, version change, error and completion clear the activity indicator. The title never includes extractor output or other input.
- **Text direction** defaults to Auto. LTR and RTL change the paragraph direction for both console panes. Search uses ordinal case-insensitive logical offsets. Invisible terminal and direction controls are shown as literal Unicode escapes. Selection and copying operate on visible text. Explicit export uses the original captured strings, including controls, so treat exported data as untrusted. Changing direction never runs a tool.

## What runs

Both settings are managed partial equivalents. They add no arguments. The ordinary local utility retains the 45 second deadline, 524,288 character limit per stream, tool identity check, lease, argument list and restricted config policy. Neither setting grants download, shell, credential, Remote, archive or queue authority. Diagnostic subwindows have their own operation lifetimes.

The 1.4.1 raw argument path historically forwarded both switches. Initial characterization reproduced this before the new guard. The Windows POSIX workaround failed before extraction on both reviewed executables. The independent console option cannot control the redirected Expert window. The legacy review now refuses these options and their recognized abbreviations before execution and retains existing data for manual correction. Option-looking values belonging to a safe argument are preserved.

## Layout

[ModernFormsNext #864](https://github.com/ProGraMajster/ModernFormsNext/issues/864) documents the nested numeric run defect in an independent TextBox example. The local renderer changes BaseDirection on the document block shared with hit testing. When system ICU is present it reads embedding levels from a pinned, unchanged UTF-16 paragraph. It maps scalar indices to UTF-16 offsets, applies UAX #9 rule L2 to complete homogeneous runs, and repositions glyphs and hit boxes together. It leaves shaping to RichTextKit. The original layout remains when ICU is missing, a run has mixed levels or the layout and source disagree. No helper program or framework change.

Tests cover the supplied unwrapped maps and selected multi-line clusters. They do not establish conformance for all Unicode input, wrapping, fonts, platform clipboards or physical displays. [Qualification](STAGE-3W-QUALIFICATION.md)
