param(
    [Parameter(Mandatory = $true)][string]$Converter,
    [Parameter(Mandatory = $true)][string]$InputReport,
    [Parameter(Mandatory = $true)][string]$OutputFolder
)

$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path -LiteralPath $Converter).Path
$inputFile = (Resolve-Path -LiteralPath $InputReport).Path
$assembly = [Reflection.Assembly]::LoadFrom($exe)
$lexerType = $assembly.GetType('DevExpress.XtraReports.Design.Import.CrystalFormula.FormulaLexer', $true)
$lexerConstructor = $lexerType.GetConstructor([type[]]@([System.IO.TextReader], [bool]))
$parserType = $assembly.GetType('DevExpress.XtraReports.Design.Import.CrystalFormula.FormulaParser', $true)
$parse = $parserType.GetMethod('Parse', [Reflection.BindingFlags]'Static,NonPublic')

function Parse-Formula([string]$formula) {
    $lexer = $lexerConstructor.Invoke([object[]]@([System.IO.StringReader]::new($formula), $false))
    return $parse.Invoke($null, @($lexer, $false, $null)).Statement
}

foreach ($formula in @(
    "ToText(1234, 2, '', '')",
    "ToText(1234, 0, ',', '')",
    "ToText(1234, 0, '', '.')",
    "ToText(1234, {T.precision}, '', '')"
)) {
    try {
        $null = Parse-Formula $formula
    } catch {
        if ($_.Exception.ToString() -notmatch 'syntax error') { throw }
        continue
    }
    throw "Unsupported format was accepted: $formula"
}

if (Test-Path -LiteralPath $OutputFolder) { throw 'OutputFolder must not exist.' }
New-Item -ItemType Directory -Path $OutputFolder | Out-Null
$output = Join-Path (Resolve-Path -LiteralPath $OutputFolder).Path 'report.repx'
Push-Location -LiteralPath (Split-Path -Parent $exe)
try {
    & $exe "/in:$inputFile" "/out:$output" 2>&1 | Out-Null
    if ($LASTEXITCODE -notin @(0, 2) -or -not (Test-Path -LiteralPath $output)) { throw 'Report conversion failed.' }
} finally {
    Pop-Location
}

[xml]$layout = Get-Content -LiteralPath $output -Raw
$field = $layout.XtraReportsLayoutSerializer.CalculatedFields.ChildNodes |
    Where-Object { $_.Name -eq 'DebiteurNummer' }
if (-not $field -or $field.Expression -match '#NOT_SUPPORTED#') {
    throw 'The debtor number was not converted.'
}

$table = New-Object System.Data.DataTable
[void]$table.Columns.Add('debiteurcode', [string])
[void]$table.Columns.Add('DEBITEUR_volgnummer', [int])
$row = $table.NewRow()
$table.Rows.Add($row)
$view = $table.DefaultView
$properties = ([System.ComponentModel.ITypedList]$view).GetItemProperties($null)
$reportAssembly = [Reflection.Assembly]::LoadFrom((Join-Path (Split-Path -Parent $exe) 'DevExpress.XtraReports.v25.2.dll'))
$functionsType = $reportAssembly.GetType('DevExpress.XtraReports.Expressions.CustomFunctions', $true)
$functions = $functionsType.GetMethod('Get', [Reflection.BindingFlags]'Static,NonPublic').Invoke($null, $null)
$evaluator = [DevExpress.Data.Filtering.Helpers.ExpressionEvaluator]::new($properties, $field.Expression, $functions)

$oldCulture = [System.Threading.Thread]::CurrentThread.CurrentCulture
try {
    foreach ($culture in @('nl-NL', 'en-US')) {
        [System.Threading.Thread]::CurrentThread.CurrentCulture = [System.Globalization.CultureInfo]::GetCultureInfo($culture)
        foreach ($number in @(0, 42, 1234567, -1234567)) {
            $row['debiteurcode'] = [DBNull]::Value
            $row['DEBITEUR_volgnummer'] = $number
            $actual = $evaluator.Evaluate($view[0])
            if ($actual -cne $number.ToString([System.Globalization.CultureInfo]::InvariantCulture)) {
                throw "Unexpected debtor number '$actual' for $number in $culture."
            }
        }
        $row['debiteurcode'] = ''
        $row['DEBITEUR_volgnummer'] = 1234567
        if ($evaluator.Evaluate($view[0]) -cne '1234567') { throw 'Empty code did not use the sequence number.' }
        $row['debiteurcode'] = 'KL-001'
        if ($evaluator.Evaluate($view[0]) -cne 'KL-001') { throw 'The original debtor code was not preserved.' }
    }
} finally {
    [System.Threading.Thread]::CurrentThread.CurrentCulture = $oldCulture
}

Write-Host 'ToText formula tests passed.'
