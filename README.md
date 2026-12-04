# ReportsImport

ReportsImport converts Crystal Reports (`.rpt`) into DevExpress XtraReports
layouts (`.repx`). The current Release configuration also recognizes SSRS
`.rdl` and `.rdlc` files. Conversion is best-effort: review the generated
layouts and every warning or error before using them.

See [documentation.md](documentation.md) for conversion details, formula
handling, runtime requirements, and current limitations.

## Requirements

- Windows and the .NET Framework 4.8 runtime/developer targeting pack.
- The DevExpress 25.2 assemblies referenced by the project.
- SAP Crystal Reports for .NET Framework assemblies for `.rpt` conversion.

Third-party assemblies are not bundled with this repository. Install and use
them under their respective license terms. The project references local
DevExpress and Crystal installations, so update those references if your
development environment uses different locations.

## Build and deployment package

From the project directory, build Release:

```powershell
dotnet msbuild .\DevExpress.XtraReports.Import.csproj /t:Build /p:Configuration=Release
```

The executable is written to `bin\Release\ReportsImport.exe`. A Release build
or publish also refreshes `Deploy`: it copies the launch scripts and project
`report-name-map.json`, includes the Dutch guides from `Deploy.README.md` and
`Deploy.INSTALLATIE.md` as `Deploy\README.md` and `Deploy\INSTALLATIE.md`,
replaces `Deploy\bin` with the build output, and creates
`Deploy\Reports\Input` if needed. Existing reports in that input folder are
preserved.

## Convert one report

```powershell
& .\bin\Release\ReportsImport.exe `
  '/in:C:\Reports\Sample.rpt' `
  '/out:C:\Converted\Sample.repx' `
  '/skipExisting:true'
```

`/skipExisting:true` leaves an existing output file untouched. Without this
option, the converter can replace the requested output. The converter returns
`0` when no issues are reported, `2` when it saved a layout with warnings or
errors, and `1` on failure.

## Convert a folder tree

The repository script defaults to `Reports\Input` and `Reports\Output` beside
the script:

```powershell
.\Convert-Reports.ps1
```

Specify other folders or a different converter when needed:

```powershell
.\Convert-Reports.ps1 `
  -InputFolder 'C:\Reports\Input' `
  -OutputFolder 'C:\Reports\Converted' `
  -Converter 'C:\Tools\ReportsImport.exe'
```

Use `-NameMap 'C:\Reports\report-name-map.json'` to override the default name
map.

The script processes `.rpt` files recursively, preserves the input folder
structure, and skips existing `.repx` files. The generated `Deploy` package can
be run independently:

```powershell
.\Deploy\Convert-Reports.ps1
```

That script defaults to `Deploy\Reports\Input`, `Deploy\Reports\Output`, and
`Deploy\bin\ReportsImport.exe`. Input and output directories must not overlap.
Input links and junctions are skipped; links in the input/output paths are
rejected.

Double-click `Convert-Reports.cmd` to launch the PowerShell script and keep the
window open when it finishes. The launcher also forwards command-line arguments
and preserves the conversion exit code. Its execution-policy bypass applies only
to the PowerShell process it starts.

## Output names and logs

The project-root `report-name-map.json` maps Crystal RPT names to their target
REPX names. Publishing copies it beside the deploy script. When a mapped RPT
has a suffix before `.rpt`, that suffix is kept after the mapped REPX stem. For
example:

```text
Wlemoff-gesloten.SuperLease.rpt
  -> CarWise.LeaseWise.LeaseOfferte-gesloten.SuperLease.repx
```

Unmapped report names keep their original stem. The batch script appends
timestamped output to `conversion.log` in the output folder. Each per-report
line identifies both names, for example:

```text
[RPT: Wlemoff-gesloten.SuperLease.rpt | REPX: CarWise.LeaseWise.LeaseOfferte-gesloten.SuperLease.repx]
```

Batch exit codes are `0` when all reports convert without reported issues, `2`
when at least one layout was saved with issues and none failed, and `1` if any
report or the batch run failed. A saved layout with warnings/errors still needs
review; an existing output that was skipped is not revalidated.

## Important runtime note

Converted reports include a hidden `MenuInfo` object parameter and reference
`CarWise.DevCommon.dll`. The consuming application must provide the parameter
and make the assembly available. Some conversions generate report scripts;
scripts must be enabled by the application and should only be used with trusted
reports.
