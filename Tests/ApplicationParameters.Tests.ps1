param(
    [Parameter(Mandatory = $true)][string]$Converter,
    [Parameter(Mandatory = $true)][string]$OutputFolder
)

$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path -LiteralPath $Converter).Path
if (Test-Path -LiteralPath $OutputFolder) { throw 'OutputFolder must not exist.' }
[void](New-Item -ItemType Directory -Path $OutputFolder)
$destination = (Resolve-Path -LiteralPath $OutputFolder).Path
$inputDirectory = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\Reports\Input\SuperLease')).Path
[void][Reflection.Assembly]::LoadFrom((Join-Path (Split-Path -Parent $exe) 'DevExpress.Data.v25.2.dll'))
foreach ($name in @('Wlebauto.0SuperLease', 'Wlebauto-ingebruikname.0SuperLease')) {
    Push-Location (Split-Path -Parent $exe)
    try {
        & $exe "/in:$(Join-Path $inputDirectory ($name + '.rpt'))" "/out:$(Join-Path $destination ($name + '.repx'))" | Out-Null
        if ($LASTEXITCODE -notin @(0, 2)) { throw 'Conversion failed.' }
    } finally { Pop-Location }
}

$files = @(
    'Wlebauto.0SuperLease_Wlebauto-ingebruikname.0SuperLease.rpt.repx',
    'Wlebauto-ingebruikname.0SuperLease.repx'
)
foreach ($file in $files) {
    [xml]$doc = Get-Content -LiteralPath (Join-Path $destination $file) -Raw
    foreach ($name in @('Afleverpakket', 'Brandstof')) {
        $parameters = @($doc.SelectNodes("//Parameters/*[@Name='$name']"))
        if ($parameters.Count -ne 1 -or $parameters[0].Visible -ne 'false') { throw "Missing, duplicated or visible application parameter: $name" }
    }
    foreach ($name in @('KostenRijKlaarMaken', 'AfleverPakketBTWBedrag', 'BrandstofBTWBedrag', 'AfleverpakketIncBtw', 'BrandstofInclBTW')) {
        $field = $doc.SelectSingleNode("//CalculatedFields/*[@Name='$name']")
        if (-not $field -or $field.Expression.Contains('#NOT_SUPPORTED#')) { throw "Application parameter formula was not converted: $name" }
    }
    $cost = $doc.SelectSingleNode("//CalculatedFields/*[@Name='KostenRijKlaarMaken']").Expression
    if (-not $cost.Contains('?Afleverpakket') -or -not $cost.Contains('?Brandstof')) { throw 'Formula does not reference the application parameter names.' }
    $drive = $doc.SelectSingleNode("//CalculatedFields/*[@Name='Aandrijving']").Expression
    if ($drive.Contains('#NOT_SUPPORTED#')) { throw 'Drive recognition was not converted.' }
    $column = [regex]::Match($drive, '\[([^\]]+)\]').Groups[1].Value
    $table = New-Object Data.DataTable
    [void]$table.Columns.Add($column, [string])
    $row = $table.NewRow()
    $table.Rows.Add($row)
    $properties = ([ComponentModel.ITypedList]$table.DefaultView).GetItemProperties($null)
    $evaluator = [DevExpress.Data.Filtering.Helpers.ExpressionEvaluator]::new($properties, $drive)
    foreach ($case in @(@('Model aut', 'Automaat'), @('Model AUT', 'Automaat'), @('Model Aut', 'Automaat'),
        @('Model hand', 'Handgeschakeld'), @('automodel', 'Handgeschakeld'))) {
        $row[$column] = $case[0]
        if ($evaluator.Evaluate($table.DefaultView[0]) -cne $case[1]) { throw 'Drive recognition did not preserve the approved case-insensitive rule and leading space.' }
    }
}
Write-Host 'Application parameters and dependent formulas verified in standalone and nested reports.'
