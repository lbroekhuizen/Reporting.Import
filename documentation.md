# ReportsImport: conversion behavior and limitations

## Purpose and scope

ReportsImport is a Windows console application that reads external report
definitions and creates DevExpress XtraReports layout files (`.repx`). Its
primary use in this project is converting SAP Crystal Reports (`.rpt`). The
current Release build also dispatches SSRS `.rdl` and `.rdlc` files to the
Reporting Services converter. Access (`.mdb`/`.mde`) and ActiveReports (`.rpx`)
code is conditional; those providers are not enabled in the current Release
configuration.

The converter is a best-effort translator, not a runtime emulator for Crystal
Reports. A saved REPX can contain warnings, errors, placeholders, or formulas
whose behavior differs from the original. Always review converter diagnostics
and render representative reports before relying on the output.

## Conversion flow and outputs

For a Crystal report, the application uses the Crystal APIs to read report
metadata, data sources, parameters, formula fields, sections, groups, and
objects, then creates a DevExpress report layout. The converter handles common
report bands, fields, text, parameters, summaries, grouping, page settings,
images, and subreport controls when the required source metadata can be
resolved.

Subreports are converted to separate REPX files and linked from the main
report. Their actual Crystal link metadata is used for parameter bindings and
record selection; links are not inferred just because two parameters have
similar names. Where a subreport filter or link cannot be preserved, its
output is suppressed rather than showing potentially unrelated rows.

Every saved report receives a hidden object parameter named `MenuInfo` and a
script reference to `CarWise.DevCommon.dll`. The consuming application must
provide the parameter and make the assembly available. Some recognized
integer-date formulas also generate report scripts that call
`CarWise.DevCommon.Functions.GetDateTimeFromInteger`; the application must
enable report scripts for those reports. Only enable scripts for trusted report
files.

The batch script processes `.rpt` files recursively. It applies the
project-root `report-name-map.json` to mapped report basenames, preserves
suffixes after the mapped basename, mirrors the input directory structure, and
skips existing REPX files. A Release build or publish copies the script and
name map into `Deploy`, replaces `Deploy\bin` with the build output, and creates
`Deploy\Reports\Input` if necessary. Existing files in `Reports\Input` are
preserved.

## Crystal formula conversion

### Expression parsing

The formula parser translates a supported subset of Crystal expressions into
DevExpress calculated-field expressions. It recognizes literals, columns,
parameters, formula references, arithmetic and comparison operators, Boolean
operators, `IF/THEN/ELSE`, `SELECT/CASE`, and several common Crystal function
names. Explicit mappings include examples such as `IsNull`, `LowerCase`,
`UpperCase`, `Trim`, `LTrim`, `RTrim`, `Mid`, `Date`, `DateAdd`, `ToText`,
`CStr`, `Sum`, `Count`, `InStr`, `Left`, `Right`, `Replace`, and `Round`.
This is not a complete function compatibility list; a function mapping does
not guarantee identical Crystal and DevExpress semantics for every input.

By default, unrecognized functions are reported and represented by a
`#NOT_SUPPORTED#` expression. For example, the generated expression can
contain a constant `#NOT_SUPPORTED#` result and retain the original formula
text as a diagnostic fallback. The command-line option
`/crystal:UnrecognizedFunctionBehavior=Ignore` leaves an unrecognized function
in the expression instead. This does not implement that function; the target
application may need a compatible DevExpress custom function.

### Formula-local variables

Crystal `StringVar` and `NumberVar` statements can be rewritten as a
single calculated expression when their state is local to one formula and the
converter can prove that the variable is initialized on every required path.
Supported statement patterns include declarations and assignments, nested
parenthesized blocks, conditional assignments, and a final expression that
uses the variable. A conditional update without an `Else` can retain the
previous value when the variable was already initialized. Both branches must
be compatible where declarations are involved, and all referenced expressions
must parse.

The rewriter deliberately rejects unsupported statements, uninitialized
variables, ambiguous declaration types, excessive nesting/expansion, and
expressions containing unsupported functions. It does not simulate Crystal's
shared, persistent state.

The converter scans formula fields for repeated non-`Local` `NumberVar` names.
If the same name occurs in more than one formula, it warns that Crystal can
share the state and leaves affected formulas unsupported. A `Local NumberVar`
remains formula-scoped. `Global` and `Shared` variables are not rewritten.
This is conservative: converting those statements independently could change
their value or evaluation order.

### Formula-specific adjustments

- **Nulls and trimming:** `Trim` removes both ends of a string; `LTrim`/
  `TrimLeft` and `RTrim`/`TrimRight` preserve the opposite side, including
  spaces. Explicit null checks are retained. Rewritten string-variable
  formulas can produce a warning when the Crystal implicit-null options are
  unavailable or differ from the expected defaults.
- **Date expressions:** `CurrentDate` is recognized without regard to
  capitalization. A narrowly recognized Crystal integer-date formula is
  translated to a calculated field script using the application's
  `GetDateTimeFromInteger` helper; arbitrary integer-to-date formulas are not
  rewritten by this special case.
- **Membership:** Numeric `in [a, b]` lists and supported numeric ranges are
  handled, including after local variable expansion. General string
  membership is not assumed to be case-sensitive or case-insensitive. One
  known drive-recognition formula that searches for `' aut'` in
  `LeaseOfferteAuto.cAutoOmschrijving` is explicitly case-insensitive; its
  leading space is significant.
- **Unresolved formula columns:** A dotted Crystal column reference absent
  from the generated query-column map is translated to `null` during formula
  rewriting. Check the source database/query schema when such a formula
  unexpectedly returns an empty value.
- **Application parameters:** If formulas reference `Afleverpakket` or
  `Brandstof` and those parameters are not defined by the RPT, the converter
  adds hidden `Double` parameters with those names. The application must
  supply the amounts excluding VAT on the report or subreport that uses them;
  no parent-to-subreport parameter link is inferred.
- **Numeric fields:** Crystal `NumberField` columns are represented as
  `Double`, preserving negative and fractional values instead of coercing them
  to unsigned integers.

Crystal calculation timing is not equivalent to visual section order.
`BeforeReadingRecords`, `WhileReadingRecords`, `WhilePrintingRecords`,
`EvaluateAfter`, grouping, pagination, and shared formula state can affect
Crystal results. The converter creates DevExpress calculated fields; do not
assume those fields execute in Crystal's order or share Crystal's state. In
particular, page-number references inside formulas are unsupported because a
calculated field does not have the page-event context. Direct page-number,
page-of-total, print-date, and print-time fields are handled as DevExpress
page-info controls.

The converter creates a calculated field for each Crystal formula definition
without using Crystal's `UseCount` as a filter. A diagnostic for a formula
whose direct-use count is zero does not by itself prove a visible runtime
failure; check formula-to-formula references and report-object placement.

## Other conversions and known limits

### Grouping, summaries, and report objects

- Daily date grouping uses a calculated date-only key for both grouping and
  its label. The displayed group label's format still receives a review
  warning. Other date grouping intervals require manual conversion.
- Common summary operations are mapped, including average, count, distinct
  count, maximum, median, minimum, standard deviation, variance, and sum.
  Unsupported Crystal summary operations are reported.
- Direct Crystal running-total field objects are mapped to DevExpress summary
  controls only for supported summary operations. Crystal running-total
  references inside formulas are unsupported.
- Crystal charts are not reconstructed. A placeholder chart control can be
  created with a warning.
- The installed Crystal API exposes cross-tab styling but not the row/column
  definitions or summary fields needed to rebuild a cross-tab. The output is
  an unbound pivot-grid placeholder, not a converted cross-tab.
- Unsupported report-object kinds and special fields are reported; a
  placeholder or untranslated control may remain in the output.
- SQL Expression Fields are unsupported as data bindings.

### Embedded text and formatting

Embedded fields can be converted to mail-merge fields or calculated text
expressions when their source, value type, formatting, and paragraph metadata
are resolvable. Supported cases include basic strings, selected numeric and
date formats, multiple paragraphs, and supported mixed-font markup.

The converter falls back to the original text and references, with a warning,
when it encounters unresolved fields, conditional formatting, unsupported
paragraph structure, line clipping, unsupported reading direction, tabs or
spacing, duplicate/blank-line suppression, or unsupported markup. Numeric
system-default formatting, currency and other unsupported formats are not
guessed. For floating-point rounding whose Crystal equivalence has not been
established, values that are not already exact at the requested precision
retain their original reference. Source culture is used only when it is
explicitly available; the converter does not guess it from the machine's
locale.

### Data sources, images, and subreports

- Some OLE DB providers, ODBC DSNs, and database DLLs are not supported. The
  converter reports when it cannot create a corresponding data source.
- Reports with several connections or multiple stored procedures receive
  limitation warnings. A missing table/parameter lookup can also prevent
  fields or data sources from being resolved.
- Subreport selection is preserved only when its full expression can be
  converted. An unsupported selection or unresolved linked parameter causes
  the subreport output to be suppressed, rather than applying a partial or
  unrelated filter.
- Image extraction depends on the Crystal API exposing valid image bytes.
  Missing or undecodable image data is reported; unsupported cropping needs
  manual review.

## Diagnostics and review

The converter writes warnings and errors to the console. The batch script also
appends them to `conversion.log`; per-report lines include both the relative
Crystal RPT input name and the target REPX name. Errors or warnings do not
necessarily prevent a layout from being saved. A batch exit code of `2` means
at least one layout was saved with issues; `1` means a report or batch
operation failed.

Search the output and log for `#NOT_SUPPORTED#`, untranslated placeholders,
unresolved bindings, suppressed subreports, and warnings about formatting,
groups, data sources, images, or formula state. Compare rendered pages against
the Crystal source using representative data. A successful save or a zero exit
code is not proof of visual or runtime equivalence.

## Source and regression tests

Relevant implementation and tests include:

- [`Import/CrystalConverter.cs`](Import/CrystalConverter.cs)
- [`Import/CrystalFormula/FormulaVariables.cs`](Import/CrystalFormula/FormulaVariables.cs)
- [`Import/CrystalFormula/FormulaParser.cs`](Import/CrystalFormula/FormulaParser.cs)
- [`Import/CrystalEmbeddedText.cs`](Import/CrystalEmbeddedText.cs)
- [`Tests/FormulaVariables.Tests.ps1`](Tests/FormulaVariables.Tests.ps1)
- [`Tests/FormulaStrings.Tests.ps1`](Tests/FormulaStrings.Tests.ps1)
- [`Tests/EmbeddedFormatting.Tests.ps1`](Tests/EmbeddedFormatting.Tests.ps1)
- [`Tests/RemainingLayout.Tests.ps1`](Tests/RemainingLayout.Tests.ps1)
