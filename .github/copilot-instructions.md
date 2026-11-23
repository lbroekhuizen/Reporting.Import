# Repository guide

This project primarily converts Crystal Reports (`.rpt`) into DevExpress Reports (`.repx`) layouts. Keep Crystal conversion behavior and its diagnostics central when making changes; the codebase also contains converters for other source formats.

## Build and tests

This is a non-SDK-style C# project targeting .NET Framework 4.8, using C# 6. Build it on Windows with Visual Studio/MSBuild:

```powershell
msbuild .\DevExpress.XtraReports.Import.sln /p:Configuration=Debug
```

The default `Debug` and `Release` configurations enable Crystal conversion. The project references DevExpress assemblies from `..\..\trunk\DevExpress DLLs`; Crystal conversion also requires the SAP Crystal Reports assemblies installed at the paths referenced by the project. `Debug_Access`, `Debug_Active`, and `Debug_SSRS` are other solution configurations; optional third-party converters depend on their corresponding compilation symbols and installed vendor libraries.

Tests are standalone PowerShell scripts in `Tests\` (not a Pester suite). Build first, then run an individual script; for example:

```powershell
powershell -NoProfile -File .\Tests\ConversionDiagnostics.Tests.ps1 -Converter .\bin\Debug\ReportsImport.exe
```

Other scripts declare their required parameters at the top of each file, commonly including `-InputReport`, `-OutputFolder`, or `-LayoutFolder`. Several expect the output directory not to exist. There is no repository-defined lint command.

## Architecture

`Program.cs` is the command-line entry point: it parses `/in:` and `/out:`, chooses a converter by input extension and compile-time symbol, saves the DevExpress `.repx` layout, and reports conversion diagnostics through the trace listener. Crystal conversion also saves generated subreports separately. The converter CLI's exit codes distinguish success (`0`), saved layout with warnings/errors (`2`), and failure (`1`).

The converters share `ExternalConverterBase`, which provides common report/control creation, safe DevExpress component naming, and data-binding helpers. The primary `CrystalConverter` handles Crystal `.rpt` reports and delegates formula and embedded-text conversion to `Import\CrystalFormula\` and `CrystalEmbeddedText.cs`. Additional converters handle RDL/RDLC through the `ReportingServices\` expression, data-source, and tablix models/converters, plus Access and ActiveReports in their correspondingly named files.

`Convert-Reports.ps1` is the recursive Crystal batch runner. It invokes the built executable, preserves existing output, and records timestamped per-report diagnostics and run metadata in `conversion.log`. A saved layout or a zero exit code does not establish visual/runtime equivalence; review converter warnings and render converted reports.

## Repository conventions

- The project explicitly lists compiled C# sources in the `.csproj`; add new source files to its `<Compile>` items or they will not be built.
- Preserve the project's C# 6 compatibility and existing style: four-space indentation, UTF-8 BOM for C# files, and opening braces on the same line. See `.editorconfig`.
- Crystal formula and SSRS expression parsing are implemented as lexer/parser code under `Import\CrystalFormula\` and `Import\ReportingServices\Expressions\`; the adjacent `.y` files describe their grammars. Keep parser changes consistent with their grammar and converter behavior.
- Unsupported or uncertain source-report behavior should remain explicit in conversion diagnostics rather than silently becoming a success-shaped conversion. The conversion tests check both generated layout content and warnings/exit behavior.
- For Crystal formula changes, distinguish section print order from formula evaluation order and check evaluation time, variable scope, reset point, and dependencies. See the Crystal processing-order notes in `README.md`; do not assume visual placement guarantees execution order.
- Tests are parameterized PowerShell scripts that exercise converter internals or invoke the compiled executable against report fixtures; retain their standalone invocation style.
