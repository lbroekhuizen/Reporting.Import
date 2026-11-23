# Overview

This repository contains a console application project designed to convert third-party reports into DevExpress Report Definition (.REPX) files. You can use these .REPX files to [load report layouts](https://docs.devexpress.com/XtraReports/2666/detailed-guide-to-devexpress-reporting/store-and-distribute-reports/store-report-layouts-and-documents/load-report-layouts) within the DevExpress Visual Studio Report Designer, DevExpress End-User Report Designer, or display the report at runtime.

# How to Compile and Run the Project

> _This report conversion tool is limited in scope (due to differences between DevExpress Reports and other reporting tools). Review the [requirements and limitations](https://docs.devexpress.com/XtraReports/1468/get-started-with-devexpress-reporting/add-a-report-to-your-.net-application/convert-third-party-reports-to-devexpress-reports#requirements) related to this product before you convert reports._
> 
> _This project intentionally does not contain third-party libraries. To compile the application, add references to required assemblies._

## Prerequisites

1. This project references the [Crystal Reports](https://www.sap.com/products/technology-platform/crystal-reports.html) and [Active Reports](https://developer.mescius.com/activereports) libraries. You must install the libraries yourself. Please note that third-party libraries must be installed and used in accordance with the relevant license agreement.

## Configuration

1. Specify library vendors in the **Build** Tab’s **Conditional compilation symbols** field. Initially it has the list of all supported third-party suppliers (all are enabled by default). Delete unnecessary names from the list.

    ![Conditional compilation symbols](images/conditional-compilation-symbols.png)

 1. Open the **Debug** tab and specify the input and output file names (the **in** and **out** parameters) in the  **Command line arguments**:


    ![](images/command-line-arguments.png)

# Examples of use

You can launch the application from Visual Studio or from the command line and specify the **in** and **out** parameters.
Converted reports and subreports include a hidden `MenuInfo` object parameter
and a script reference to `CarWise.DevCommon.dll`. The application that uses
the reports must provide the parameter value and make the assembly available.
Recognized Crystal integer-date formulas use a calculated-field report script
that calls `CarWise.DevCommon.Functions.GetDateTimeFromInteger`. Report scripts
must be enabled by the application and should only be used with trusted reports.
Crystal formulas with local `StringVar` declarations, assignments, and
conditional assignments can be rewritten as DevExpress calculated expressions
when all referenced columns and expressions are supported, including matching
declarations in both branches of a conditional assignment. Supported statement
forms include parenthesized blocks, declarations between assignments,
conditional updates without an `Else` (the previous value is retained), and a
final assignment as the result. Variables must be initialized on every path.
Initialized `NumberVar` statements in a single formula are rewritten like
`StringVar`, including numeric `in [a, b]` membership after expansion. Crystal
columns that the formula names but that are absent from the table schema are
treated as null rather than blocking the rewrite. The same numeric variable used in more than one formula is left
unsupported, because Crystal can share that state. `Local NumberVar` stays
formula-scoped. Global/shared variables, running totals, and uncertain final conditionals without an `Else` remain unsupported and should be
checked after conversion.
`TrimLeft`/`LTrim` and `TrimRight`/`RTrim` preserve the opposite side of the
string, including spaces, while `Trim` removes both sides. Explicit null checks
are preserved; null is not silently treated as an empty string by these trim
functions. Different or unavailable Crystal implicit-null options produce a review warning
for rewritten string-variable formulas rather than silently changing defaults.
`CurrentDate` is recognized regardless of capitalization.
Embedded fields are converted to mail-merge fields or calculated text expressions
when their source and formatting can be resolved. Supported forms include
explicit numeric formatting, culture-resolved dates, multiple paragraphs, and
supported mixed-font markup. Expressions use built-in DevExpress functions and
escape literal markup. System-default numeric formats, line clipping, unsupported
text structures and unresolved references retain their Crystal references with
a review warning. For floating-point rounding whose Crystal semantics have not
been established, only values already exact at the requested precision are
formatted; other values retain their original reference. Source culture is used
only when explicitly available, not guessed from the converter's Windows locale.

Crystal `NumberField` columns use `Double`, not unsigned integers, so negative and
fractional values are retained. Daily date groups use a calculated date-only key;
the group label uses that same key, with a warning to review its displayed format.
Other date grouping intervals still require manual conversion.
Direct page-number fields use `XRPageInfo`; page numbers inside Crystal formulas
remain unsupported because calculated fields do not have page-event context.

Subreport links use the actual Crystal link metadata, including formula and
parameter sources. Full supported subreport record selections are preserved,
including numeric `in [lower to upper]` ranges. Unsupported selections or
unresolved links suppress the subreport output rather than displaying unrelated
rows. Missing parameters are not inferred from similarly named parent parameters.
Application-supplied `Afleverpakket` and `Brandstof` references in formulas receive
hidden `Double` parameters with those exact names when the RPT lacks definitions.
Existing definitions are preserved. The application must supply their amounts
excluding VAT on the report/subreport that uses them; no parent link is inferred.
The known drive-recognition formula that searches for `' aut'` in
`LeaseOfferteAuto.cAutoOmschrijving` ignores case as confirmed for these reports.
The leading space is preserved; other string membership comparisons remain
unsupported unless their comparison semantics are established.
Crystal subreports whose names differ only by case, or whose names sanitize to
the same Windows filename, receive distinct output filenames.

Image extraction validates native handles, byte lengths and decoded image data;
missing image bytes or unsupported cropping produce explicit warnings. Crystal
cross-tab dimensions and summaries are not exposed by the installed API: their
unbound pivot placeholders still require manual reconstruction. Do not treat
these warnings as successful visual conversion.
Use the following command to convert multiple reports at a time:

```
FOR /R Reports %R IN (*.rpt) DO ReportsImport "/in:%R" "/out:%R.repx"
```

The following command converts an individual report: 

```
ReportsImport /in:c:\0\crystal\file.rpt /out:c:\0\converted\testreport.repx
```

To convert Crystal Reports in a directory tree on Windows, first rebuild the
project from this version, then run:

```powershell
.\Convert-Reports.ps1
```

By default, the script reads `Reports\Input` and writes to `Reports\Output`
relative to the script directory. Use `-InputFolder` and `-OutputFolder` to
choose different directories.

The script preserves the directory structure, converts `.rpt` files to
`.repx`, and skips output files that already exist. For each report it shows
the messages on screen and appends them to one `conversion.log` in the output
directory. Every line includes a timestamp and the report's relative input path;
run-wide messages use `[batch]`. Each run records the converter path, assembly
version, executable modification time and SHA-256 hash. Existing logs (including
old per-report logs) are preserved. Logs may contain report formulas and other diagnostic information.
Converter diagnostics also identify the active main report/subreport on every
line, retain original Crystal formula names, and explain why an embedded field
could not be converted. The report summary distinguishes a saved layout from
one saved with errors or warnings. Exit codes are `0` for no reported issues,
`2` for a layout saved with issues, and `1` for failure; batch failure takes
precedence over issue status. Existing files are still skipped, not revalidated.
No reported issues does not guarantee visual or runtime equivalence; review
the rendered reports. Older converter builds are rejected by the batch script.
Input and output
directories must not overlap. Symbolic links and junctions in the input are
skipped, and neither directory path may contain them. Existing subreports are
reused. By default, the script uses
`bin\Debug\ReportsImport.exe`; use
`-Converter "C:\path\to\ReportsImport.exe"` for a different build.

# Crystal Reports Processing Order and Formula State

Crystal Reports has separate **report layout/print order** and **formula
evaluation order**. A typical report lays out the Report Header, repeating
Page Header, Group Header(s), Details, Group Footer(s), Report Footer, and
repeating Page Footer. Groups can nest and repeat; sections can be suppressed,
repeated, or moved to another page, and pagination affects when page-related
values are available. This describes where content appears, not a guaranteed
order for evaluating every formula.

Formula evaluation can occur at different times: `BeforeReadingRecords`,
`WhileReadingRecords`, or `WhilePrintingRecords`. These evaluation-time
functions select when a formula is evaluated; record selection, grouping,
sorting, summaries, subreports, and pagination all affect the surrounding
processing. Formula fields in the same section must not be assumed to run
top-to-bottom based on their visual placement. Use Crystal's `EvaluateAfter`
when one formula explicitly depends on another, and confirm the dependency is
valid for their evaluation times.

Variable scope and reset point matter as much as formula timing: `Local` state
belongs to one formula, `Global` state is shared within a report, and `Shared`
state can cross a main-report/subreport boundary. Stateful formulas may run
once per record or group, or again during printing. Their initialization must
occur in the right scope and phase; moving them into independent calculated
expressions can change the result even if the formula text appears equivalent.

This is why the converter only rewrites initialized variable blocks when they
can be reduced safely within one formula. It conservatively leaves a numeric
variable used by multiple formulas unsupported, because that can represent
shared state; see [`FormulaVariables`](Import/CrystalFormula/FormulaVariables.cs),
[`CrystalConverter`](Import/CrystalConverter.cs), and the
[variable tests](Tests/FormulaVariables.Tests.ps1). The converter currently
creates a DevExpress calculated field for every Crystal formula definition,
without filtering on Crystal's `UseCount`, so an unsupported formula can still
produce a diagnostic even if its direct-use count is zero. `UseCount` alone
does not prove a formula is unused; inspect formula-to-formula references and
object placement before interpreting such a diagnostic as a visible runtime
failure.

For the processing-pass model and evaluation-time terminology, see SAP's
[KBA 2594391, "How is a report processed in Crystal Reports?"](https://userapps.support.sap.com/sap/support/knowledge/en/2594391)
(the full article requires SAP for Me access) and the
[SAP Crystal Reports documentation](https://help.sap.com/docs/SAP_CRYSTAL_REPORTS).
Treat the section sequence above as a layout guide, not a substitute for
checking the source report's formula timing, dependencies, and rendered output.

# RDL/RDLC and Crystal Reports Conversion Specifics

If an RDL/RDLC or Crystal Reports function cannot be converted, it is replaced with the **"NOT_SUPPORTED"** message, as in the following [expression](https://docs.devexpress.com/XtraReports/120091/detailed-guide-to-devexpress-reporting/use-expressions) example:

| RDL/RDLC | Crystal | DevExpress |
| --- | --- | --- |
| =IsDate(Fields!Column.Value) | IsDate({report.Column}) | Iif(True, '#NOT_SUPPORTED#', 'IsDate([Column])') |

Set the **UnrecognizedFunctionBehavior** option to **Ignore** to leave unrecognized functions in expressions.

RDL/RDLC Reports:
```
ReportsImport /in:c:\0\rdlc\file.rdlc /out:c:\0\converted\testreport.repx /ssrs:UnrecognizedFunctionBehavior=Ignore
```

Crystal Reports:
```
ReportsImport /in:c:\0\crystal\file.rpt /out:c:\0\converted\testreport.repx /crystal:UnrecognizedFunctionBehavior=Ignore
```

The command listed above produces a .REPX file with the unrecognized *IsDate* function:

| RDL/RDLC | Crystal | DevExpress |
| --- | --- | --- |
| =IsDate(Fields!Column.Value) | IsDate({report.Column}) | IsDate([Column]) | 

You can implement [custom functions](https://docs.devexpress.com/XtraReports/DevExpress.XtraReports.Expressions.CustomFunctions) to support unrecognized functions in DevExpress reports (the *IsDate* custom function in the sample above).

