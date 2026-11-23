param(
    [Parameter(Mandatory = $true)][string]$Converter
)

$ErrorActionPreference = 'Stop'
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $Converter).Path)
$listenerType = $assembly.GetType('DevExpress.XtraReports.Import.Program+ConversionTraceListener', $true)
$converterType = $assembly.GetType('DevExpress.XtraReports.Import.CrystalConverter', $true)
$context = $converterType.GetField('currentReportContext', [Reflection.BindingFlags]'Static,NonPublic')
$previousContext = $context.GetValue($null)
$previousOutput = [Console]::Out
$output = New-Object IO.StringWriter
$listener = $null
try {
    [Console]::SetOut($output)
    $listener = $listenerType.GetConstructor([type[]]@([string])).Invoke(@('main.rpt'))
    $context.SetValue($null, "main.rpt > sub]`n[forged]" + [char]0x2028 + 'tail' + [char]0x1b)
    $listener.TraceEvent($null, 'DXperience.Reporting', [Diagnostics.TraceEventType]::Error, 0,
        "formula first`r`nformula second" + [char]0x2029 + 'formula third')
    $context.SetValue($null, $null)
    $listener.TraceEvent($null, 'DXperience.Reporting', [Diagnostics.TraceEventType]::Warning, 0, 'warning {0}', [object[]]@('detail'))
    $listener.TraceData($null, 'DXperience.Reporting', [Diagnostics.TraceEventType]::Information, 0, [object[]]@('one', 'two'))
    $listener.Flush()
    if ($listener.Errors -ne 1 -or $listener.Warnings -ne 1) { throw 'Incorrect diagnostic counts.' }
    $lines = $output.ToString().TrimEnd().Split([string[]]@([Environment]::NewLine), [StringSplitOptions]::None)
    if ($lines.Count -ne 5) { throw "Expected five attributed physical lines, got $($lines.Count)." }
    foreach ($line in $lines[0..2]) {
        if (-not $line.StartsWith('[Report: main.rpt > sub\]\n\[forged\]\u2028tail\u001b] ')) {
            throw "Subreport context was missing or allowed log forging: $line"
        }
    }
    if (-not $lines[3].StartsWith('[Report: main.rpt] ') -or -not $lines[3].Contains('warning detail') -or
        -not $lines[4].Contains('one, two')) { throw 'Root context, formatted event or TraceData was lost.' }
} finally {
    if ($listener) { $listener.Dispose() }
    $context.SetValue($null, $previousContext)
    [Console]::SetOut($previousOutput)
    $output.Dispose()
}
Write-Host 'Conversion diagnostics tests passed.'
