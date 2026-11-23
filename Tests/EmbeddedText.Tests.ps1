param(
    [Parameter(Mandatory = $true)][string]$Converter,
    [Parameter(Mandatory = $true)][string]$InputReport,
    [Parameter(Mandatory = $true)][string]$OutputFolder
)

$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path -LiteralPath $Converter).Path
$inputFile = (Resolve-Path -LiteralPath $InputReport).Path
if (Test-Path -LiteralPath $OutputFolder) { throw 'OutputFolder must not exist.' }
New-Item -ItemType Directory -Path $OutputFolder | Out-Null
$output = Join-Path (Resolve-Path -LiteralPath $OutputFolder).Path 'report.repx'
Push-Location -LiteralPath (Split-Path -Parent $exe)
try {
    $diagnostics = (& $exe "/in:$inputFile" "/out:$output" 2>&1 | Out-String)
    if ($LASTEXITCODE -notin @(0, 2) -or -not (Test-Path -LiteralPath $output)) { throw 'Report conversion failed.' }
} finally {
    Pop-Location
}

[xml]$layout = Get-Content -LiteralPath $output -Raw
function Get-ControlText([string]$name) {
    $control = $layout.SelectSingleNode("//*[@Name='$name' and @ControlType='XRLabel']")
    if (-not $control) { throw "Control $name not found." }
    return $control.Text
}
foreach ($case in @(@('Text231', '{CRED.naam}'), @('Text232', '{CREDCPER.naam}'), @('Text233', '{@adres}'))) {
    if ((Get-ControlText $case[0]) -cne $case[1] -or
        $layout.SelectSingleNode("//*[@Name='$($case[0])']/ExpressionBindings") -or
        $diagnostics -notmatch "Control '$($case[0])'.*line clipping") {
        throw 'Clipped embedded text lost its source reference or its review diagnostic.'
    }
}
if ((Get-ControlText 'Text63') -cne 'Bij correspondentie altijd het leasecontractnummer {LeaseContract.leaseContractNr} vermelden.') {
    throw 'Original numeric text or surrounding text was changed.'
}
$numericExpression = $layout.SelectSingleNode("//*[@Name='Text63']/ExpressionBindings/*[@PropertyName='Text']")
if (-not $numericExpression) { throw 'The supported embedded numeric field was not converted.' }

$assembly = [Reflection.Assembly]::LoadFrom($exe)
[void][Reflection.Assembly]::LoadFrom((Join-Path (Split-Path -Parent $exe) 'DevExpress.Data.v25.2.dll'))
$reportAssembly = [Reflection.Assembly]::LoadFrom((Join-Path (Split-Path -Parent $exe) 'DevExpress.XtraReports.v25.2.dll'))
$functionsType = $reportAssembly.GetType('DevExpress.XtraReports.Expressions.CustomFunctions', $true)
$functions = $functionsType.GetMethod('Get', [Reflection.BindingFlags]'Static,NonPublic').Invoke($null, $null)
$table = New-Object System.Data.DataTable
[void]$table.Columns.Add('naam', [string])
[void]$table.Columns.Add('cAutoOmschrijving', [string])
[void]$table.Columns.Add('nDeuren', [int])
[void]$table.Columns.Add('nVelgMaat', [int])
[void]$table.Columns.Add('cBandenVoor', [string])
[void]$table.Columns.Add('cSnelheidBandenVoor', [string])
[void]$table.Columns.Add('leaseContractNr', [int])
$row = $table.NewRow()
$row['naam'] = 'Testwaarde'
$row['cAutoOmschrijving'] = 'Auto'
$row['cBandenVoor'] = '205'
$row['cSnelheidBandenVoor'] = 'R'
$row['leaseContractNr'] = -42
$table.Rows.Add($row)
$properties = ([System.ComponentModel.ITypedList]$table.DefaultView).GetItemProperties($null)
function Assert-Formula([string]$name, [string]$expected) {
    $field = $layout.SelectSingleNode("//*[@Name='$name' and @FieldType='String']")
    if (-not $field -or $field.Expression -match '#NOT_SUPPORTED#') { throw "Formula $name was not converted." }
    $evaluator = [DevExpress.Data.Filtering.Helpers.ExpressionEvaluator]::new($properties, $field.Expression, $functions)
    $actual = $evaluator.Evaluate($table.DefaultView[0])
    if ($actual -cne $expected) { throw "Formula $name expected '$expected', got '$actual'." }
}
$row['nDeuren'] = 0
$row['nVelgMaat'] = 0
Assert-Formula 'merk_model_type' 'Auto   '
Assert-Formula 'Bandenmaat' '205R'
$row['nDeuren'] = 4
$row['nVelgMaat'] = 16
Assert-Formula 'merk_model_type' 'Auto   4 deurs'
Assert-Formula 'Bandenmaat' '205R-16'

$report = New-Object DevExpress.XtraReports.UI.XtraReport
$report.DataSource = $table
$band = New-Object DevExpress.XtraReports.UI.DetailBand
$label = New-Object DevExpress.XtraReports.UI.XRLabel
$label.Text = Get-ControlText 'Text63'
$label.WidthF = 700
$label.ExpressionBindings.Add([DevExpress.XtraReports.UI.ExpressionBinding]::new('BeforePrint', 'Text', $numericExpression.Expression))
$band.Controls.Add($label)
$report.Bands.Add($band)
$stream = New-Object System.IO.MemoryStream
try {
    $report.CreateDocument()
    $report.ExportToText($stream)
    $text = [System.Text.Encoding]::UTF8.GetString($stream.ToArray())
    if ($text -notmatch '-42') { throw 'Embedded numeric field did not render its data value.' }
} finally {
    $stream.Dispose()
    $report.Dispose()
}
Write-Host 'Embedded text tests passed.'
