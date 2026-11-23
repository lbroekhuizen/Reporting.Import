param(
    [Parameter(Mandatory = $true)][string]$Converter,
    [Parameter(Mandatory = $true)][string]$InputReport,
    [Parameter(Mandatory = $true)][string]$OutputFolder
)

$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path -LiteralPath $Converter).Path
$inputFile = (Resolve-Path -LiteralPath $InputReport).Path
$assembly = [Reflection.Assembly]::LoadFrom($exe)
$type = $assembly.GetType('DevExpress.XtraReports.Design.Import.CrystalFormula.FormulaVariables', $true)
$rewrite = @($type.GetMethods([Reflection.BindingFlags]'Static,NonPublic') |
    Where-Object { $_.Name -eq 'Rewrite' -and $_.GetParameters().Count -eq 1 })[0]

function Assert-Rewrite([string]$formula, [bool]$expected) {
    $result = $rewrite.Invoke($null, @($formula))
    if (($null -ne $result) -ne $expected) {
        throw "Unexpected rewrite result for: $formula"
    }
}

Assert-Rewrite "StringVar x := 'a'; x" $true
Assert-Rewrite "Local StringVar x := 'a'; x" $true
Assert-Rewrite "StringVar x := 'x'; if {T.flag} then x := 'yes' else x := 'no'; x + 'x'" $true
Assert-Rewrite "StringVar x := 'a'; StringVar y := x; x := y + 'b'; x" $true
Assert-Rewrite "if true then StringVar x := 'yes' else Local StringVar x := 'no'; x" $true
Assert-Rewrite "if true then StringVar x := 'yes' else StringVar y := 'no'; x" $false
Assert-Rewrite "if true then StringVar x := x else StringVar x := 'no'; x" $false
Assert-Rewrite "if true then StringVar x := 'yes' else x := 'no'; x" $false
Assert-Rewrite "if true then 'yes' else 'no'" $false
Assert-Rewrite "StringVar x := 'a'; if {T.flag} then x := 'a'; x" $true
Assert-Rewrite "// comment before declarations`nLocal StringVar x := 'a'; (if true then x := 'b'; x := x + 'c'); x" $true
Assert-Rewrite "StringVar x := 'a'; x := 'b'" $true
Assert-Rewrite "StringVar x := 'a'; if true then (x := 'b'; x := x + 'c') else x := 'd'" $true
Assert-Rewrite "StringVar x := 'a'; (if false then x := 'b'); x" $true
Assert-Rewrite "StringVar x := 'a'; if true then x := 'b'" $false
Assert-Rewrite "if true then StringVar x := 'a'; x" $false
Assert-Rewrite "StringVar x := y; StringVar y := 'a'; x" $false
Assert-Rewrite "StringVar x := 'a'; if true then (x; x := 'b') else x := 'c'; x" $false
Assert-Rewrite "StringVar x := 'a'; (x := 'b'; dangerous()); x" $false
Assert-Rewrite "StringVar x := 'a'; StringVar unused := dangerous(); x" $false
Assert-Rewrite "StringVar x := 'a'; if dangerous() then x := 'b' else x := 'b'; x" $false
Assert-Rewrite "StringVar x := 'a'; if dangerous() then x := 'b'; 'constant result'" $false
Assert-Rewrite ("StringVar x := 'a'; " + ('(' * 70) + 'x' + (')' * 70)) $false
Assert-Rewrite ("StringVar x := 'a'; " + ("x := x + x; " * 20) + 'x') $false
Assert-Rewrite ("StringVar x := 'a'; " + ("x := 'b'; " * 1100) + 'x') $false
Assert-Rewrite "StringVar x := 'a'; x := 'b'; other := 'c'; x" $false
Assert-Rewrite "StringVar x := 'a'; StringVar x := 'b'; x" $false
Assert-Rewrite "StringVar x := 'a'; x := 'b'; x; dangerous()" $false
Assert-Rewrite "NumberVar x := 1; x" $true
Assert-Rewrite "Local NumberVar x := 1; x" $true
Assert-Rewrite "Local NumberVar x := 1; x + 2" $true
Assert-Rewrite "Local NumberVar x := 1; if true then x := x + 2 else x := 0; x" $true
Assert-Rewrite "NumberVar x; x" $false
Assert-Rewrite "NumberVar x := 1; NumberVar x := 2; x" $false
Assert-Rewrite "NumberVar x := 0; x" $true
Assert-Rewrite "If {T.g} then NumberVar c := 0 else NumberVar c := {T.n}; c" $true
Assert-Rewrite "If {T.g} then If {T.x} in [0,3] then NumberVar c := 0 else NumberVar c := {T.n} else If {T.y} in [0,3] then NumberVar c := 0 else NumberVar c := {T.n}; c" $true
$rewriteShared = @($type.GetMethods([Reflection.BindingFlags]'Static,NonPublic') |
    Where-Object { $_.Name -eq 'Rewrite' -and $_.GetParameters().Count -eq 2 })[0]
$shared = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
[void]$shared.Add('Controle')
if ($null -ne $rewriteShared.Invoke($null, @('NumberVar Controle := 0; Controle', $shared))) {
    throw 'A NumberVar used in more than one formula was rewritten.'
}
if ($null -eq $rewrite.Invoke($null, @('NumberVar Controle := 0; Controle'))) {
    throw 'An isolated NumberVar was not rewritten.'
}
$sharedNamesMethod = @($type.GetMethods([Reflection.BindingFlags]'Static,NonPublic') |
    Where-Object { $_.Name -eq 'GetSharedNumberVarNames' })[0]
$formulas = [Collections.Generic.List[Tuple[string,string]]]::new()
$formulas.Add([Tuple]::Create('First', 'NumberVar x; x'))
$formulas.Add([Tuple]::Create('Second', 'NumberVar X; X'))
$formulas.Add([Tuple]::Create('First', 'NumberVar same; NumberVar same; same'))
$formulas.Add([Tuple]::Create('Second', 'Local NumberVar localOnly := 1; localOnly'))
$sharedNamesArguments = New-Object object[] 1
$sharedNamesArguments[0] = $formulas
$sharedNames = $sharedNamesMethod.Invoke($null, $sharedNamesArguments)
if ($sharedNames.Count -ne 1 -or $sharedNames[0] -ne 'x') {
    throw "Unexpected shared NumberVar names: $($sharedNames -join ', ')."
}
$hasSharedMethod = @($type.GetMethods([Reflection.BindingFlags]'Static,NonPublic') |
    Where-Object { $_.Name -eq 'HasSharedNumberVar' })[0]
$sharedVars = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
[void]$sharedVars.Add('Controle')
$hasSharedArguments = New-Object object[] 2
$hasSharedArguments[0] = 'NumberVar controle; controle'
$hasSharedArguments[1] = $sharedVars
if (-not $hasSharedMethod.Invoke($null, $hasSharedArguments)) {
    throw 'A repeated NumberVar reference was not identified.'
}
$hasSharedArguments[0] = 'Local NumberVar Controle := 0; Controle'
if ($hasSharedMethod.Invoke($null, $hasSharedArguments)) {
    throw 'A formula-local NumberVar was treated as shared state.'
}
Assert-Rewrite "Global NumberVar x := 1; x" $false
Assert-Rewrite "Shared NumberVar x := 1; x" $false
Assert-Rewrite "Global StringVar x := 'a'; x" $false
Assert-Rewrite "Shared StringVar x := 'a'; x" $false
Assert-Rewrite "StringVar x := 'unterminated" $false

if (Test-Path -LiteralPath $OutputFolder) {
    throw 'OutputFolder must not exist.'
}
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
    Where-Object { $_.Name -eq 'betalingcondities' }
if (-not $field -or $field.Expression -match '#NOT_SUPPORTED#') {
    throw 'The payment condition was not converted.'
}

$table = New-Object System.Data.DataTable
foreach ($column in @('cBetalingsconditie', 'cBankrekening', 'DEBITEUR_cBankRekening', 'omschrijving')) {
    [void]$table.Columns.Add($column, [string])
}
[void]$table.Columns.Add('bIncasso', [bool])
[void]$table.Columns.Add('totaalFactuurBedrag', [decimal])
$row = $table.NewRow()
$table.Rows.Add($row)
$view = $table.DefaultView
$properties = ([System.ComponentModel.ITypedList]$view).GetItemProperties($null)
$evaluator = New-Object DevExpress.Data.Filtering.Helpers.ExpressionEvaluator($properties, $field.Expression)

function Assert-ConstantFormula([string]$formula, [string]$expected) {
    $expression = $rewrite.Invoke($null, @($formula))
    $lexerType = $assembly.GetType('DevExpress.XtraReports.Design.Import.CrystalFormula.FormulaLexer', $true)
    $constructor = $lexerType.GetConstructor([type[]]@([System.IO.TextReader], [bool]))
    $lexer = $constructor.Invoke([object[]]@([System.IO.StringReader]::new($expression), $false))
    $parserType = $assembly.GetType('DevExpress.XtraReports.Design.Import.CrystalFormula.FormulaParser', $true)
    $parse = $parserType.GetMethod('Parse', [Reflection.BindingFlags]'Static,NonPublic')
    $parsed = $parse.Invoke($null, @($lexer, $false, $null))
    $testEvaluator = New-Object DevExpress.Data.Filtering.Helpers.ExpressionEvaluator($properties, $parsed.Statement)
    $actual = $testEvaluator.Evaluate($view[0])
    if ($actual -cne $expected) { throw "Expected '$expected', got '$actual'." }
}

Assert-ConstantFormula "StringVar x := 'x'; if true then x := 'yes' else x := 'no'; x + 'x'" 'yesx'
Assert-ConstantFormula "StringVar x := 'a'; StringVar y := x; x := y + 'b'; y + x" 'aab'
Assert-ConstantFormula "StringVar x := 'a'; if false then x := 'b' else if true then x := 'c' else x := 'd'; x" 'c'
Assert-ConstantFormula "if true then StringVar x := 'yes' else StringVar x := 'no'; x + '!'" 'yes!'
Assert-ConstantFormula "if false then StringVar x := 'yes' else Local StringVar x := 'no'; x" 'no'
Assert-ConstantFormula "StringVar x := 'old'; if true then x := 'new'; x" 'new'
Assert-ConstantFormula "StringVar x := 'old'; if false then x := 'new'; x" 'old'
Assert-ConstantFormula "// commented StringVar x := 'ignored';`nStringVar x := 'a'; (if true then x := 'b'; x := x + 'c'); x" 'bc'
Assert-ConstantFormula "StringVar x := 'a'; StringVar y := 'old'; if true then (x := 'b'; y := x + 'c') else (x := 'd'; y := x + 'e'); x + y" 'bbc'
Assert-ConstantFormula "StringVar x := 'a'; StringVar y := 'old'; if false then (x := 'b'; y := x + 'c') else (x := 'd'; y := x + 'e'); x + y" 'dde'
Assert-ConstantFormula "StringVar x := 'a'; if true then (if false then x := 'b' else x := 'c') else x := 'd'" 'c'
Assert-ConstantFormula "StringVar x := 'a'; x := 'b'; StringVar y := 'c'; x + y" 'bc'
Assert-ConstantFormula "StringVar x := 'a'; x := 'b'" 'b'
Assert-ConstantFormula "StringVar x := 'a'; x := (x + 'b') + 'c'; x" 'abc'
Assert-ConstantFormula "Local NumberVar x := 3; if false then x := 5 else x := x + 7; x" 10
Assert-ConstantFormula "NumberVar x := 3; if false then x := 5 else x := x + 7; x" 10
Assert-ConstantFormula "Local NumberVar x := 1; Local NumberVar y := x * 4; y - x" 3
Assert-ConstantFormula "If true then If 0 in [0,3] then NumberVar c := 0 else NumberVar c := 5 else If 3 in [0,3] then NumberVar c := 0 else NumberVar c := 7; c" 0
Assert-ConstantFormula "If false then If 9 in [0,3] then NumberVar c := 0 else NumberVar c := 5 else If 3 in [0,3] then NumberVar c := 0 else NumberVar c := 7; c" 0
Assert-ConstantFormula "If false then If 9 in [0,3] then NumberVar c := 0 else NumberVar c := 5 else If 8 in [0,3] then NumberVar c := 0 else NumberVar c := 7; c" 7

function Assert-Value($condition, $incasso, $amount, $invoiceBank, $debtorBank, $description, $expected) {
    $row['cBetalingsconditie'] = if ($null -eq $condition) { [DBNull]::Value } else { $condition }
    $row['bIncasso'] = $incasso
    $row['totaalFactuurBedrag'] = $amount
    $row['cBankrekening'] = if ($null -eq $invoiceBank) { [DBNull]::Value } else { $invoiceBank }
    $row['DEBITEUR_cBankRekening'] = if ($null -eq $debtorBank) { [DBNull]::Value } else { $debtorBank }
    $row['omschrijving'] = if ($null -eq $description) { [DBNull]::Value } else { $description }
    $actual = $evaluator.Evaluate($view[0])
    if ($actual -cne $expected) { throw "Expected '$expected', got '$actual'." }
}

Assert-Value 'Eigen conditie' $true 10 'FACT' 'DEB' 'Omschrijving' 'Eigen conditie'
Assert-Value '' $true 10 'FACT' 'DEB' 'Omschrijving' 'Deze factuur wordt automatisch van uw rekening FACT afgeschreven.'
Assert-Value $null $true -1 $null 'DEB' 'Omschrijving' 'Het factuurbedrag wordt verrekend of op uw rekening DEB gestort.'
Assert-Value '' $true 0 $null $null 'Omschrijving' 'Deze factuur wordt automatisch van uw rekening  afgeschreven.'
Assert-Value '' $false 10 'FACT' 'DEB' 'Omschrijving' 'Omschrijving'
Assert-Value '' $false -1 'FACT' 'DEB' 'Omschrijving' 'Deze factuur wordt met u verrekend.'

Write-Host 'Formula variable tests passed.'
