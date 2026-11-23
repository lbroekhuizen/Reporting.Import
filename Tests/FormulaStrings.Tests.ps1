param(
    [Parameter(Mandatory = $true)][string]$Converter
)

$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path -LiteralPath $Converter).Path
$assembly = [Reflection.Assembly]::LoadFrom($exe)
[void][Reflection.Assembly]::LoadFrom((Join-Path (Split-Path -Parent $exe) 'DevExpress.Data.v25.2.dll'))
$lexerType = $assembly.GetType('DevExpress.XtraReports.Design.Import.CrystalFormula.FormulaLexer', $true)
$constructor = $lexerType.GetConstructor([type[]]@([System.IO.TextReader], [bool]))
$parserType = $assembly.GetType('DevExpress.XtraReports.Design.Import.CrystalFormula.FormulaParser', $true)
$parse = $parserType.GetMethod('Parse', [Reflection.BindingFlags]'Static,NonPublic')
$parseWithComparison = $parserType.GetMethod('ParseWithStringMembershipComparison', [Reflection.BindingFlags]'Static,NonPublic')
$comparisonType = $assembly.GetType('DevExpress.XtraReports.Design.Import.CrystalFormula.StringMembershipComparison', $true)
$variablesType = $assembly.GetType('DevExpress.XtraReports.Design.Import.CrystalFormula.FormulaVariables', $true)
$rewrite = $variablesType.GetMethod('Rewrite', [Reflection.BindingFlags]'Static,NonPublic')
$table = New-Object System.Data.DataTable
foreach ($name in @('value', 'title', 'initials', 'prefix', 'surname')) {
    [void]$table.Columns.Add($name, [string])
}
[void]$table.Columns.Add('number', [int])
[void]$table.Columns.Add('rangeStart', [int])
[void]$table.Columns.Add('rangeEnd', [int])
$row = $table.NewRow()
$table.Rows.Add($row)
$properties = ([System.ComponentModel.ITypedList]$table.DefaultView).GetItemProperties($null)
$row['number'] = 3
$row['rangeStart'] = 2
$row['rangeEnd'] = 4

function Parse-Formula([string]$formula, [string]$comparison = 'Unknown') {
    $lexer = $constructor.Invoke([object[]]@([System.IO.StringReader]::new($formula), $false))
    if ($comparison -ne 'Unknown') {
        $mode = [Enum]::Parse($comparisonType, $comparison)
        return $parseWithComparison.Invoke($null, @($lexer, $mode, $false, $null))
    }
    return $parse.Invoke($null, @($lexer, $false, $null))
}

function Assert-Expression([string]$formula, $expected, [bool]$statements = $false, [string]$comparison = 'Unknown') {
    if ($statements) {
        $formula = $rewrite.Invoke($null, @($formula))
        if ($null -eq $formula) { throw 'Statement formula could not be rewritten.' }
    }
    $parsed = Parse-Formula $formula $comparison
    $evaluator = [DevExpress.Data.Filtering.Helpers.ExpressionEvaluator]::new($properties, $parsed.Statement)
    $actual = $evaluator.Evaluate($table.DefaultView[0])
    if (($null -eq $expected) -ne ($null -eq $actual) -or $actual -cne $expected) {
        throw "Expected [$expected], got [$actual] for $formula"
    }
}

$row['number'] = 3
Assert-Expression '{number} in [0,3]' $true
Assert-Expression '{number} in [0,2]' $false
Assert-Expression '{number} in [-4,3,9]' $true
Assert-Expression '{number} in [{rangeStart} to {rangeEnd}]' $true
$row['number'] = 5
Assert-Expression '{number} in [{rangeStart} to {rangeEnd}]' $false

try {
    Assert-Expression "' aut' in {value}" $false
    throw 'Unqualified string membership should remain unsupported.'
} catch {
    if ($_.Exception.ToString() -notmatch 'syntax error') { throw }
}
try {
    $null = Parse-Formula '{#RunningTotal}'
    throw 'Running-total references should remain unsupported.'
} catch {
    if ($_.Exception.ToString() -notmatch 'running-total') { throw }
}
$row['value'] = 'Automatic'
Assert-Expression "UpperCase('aut') in UpperCase({value})" $true
Assert-Expression "'aut' in {value}" $true $false 'CaseInsensitive'
Assert-Expression "'Auto' in {value}" $true $false 'CaseSensitive'
Assert-Expression "'auto' in {value}" $false $false 'CaseSensitive'
$row['value'] = 'Manual'
Assert-Expression "UpperCase('aut') in UpperCase({value})" $false

$oldCulture = [System.Threading.Thread]::CurrentThread.CurrentCulture
try {
    foreach ($culture in @('nl-NL', 'tr-TR')) {
        [System.Threading.Thread]::CurrentThread.CurrentCulture = [System.Globalization.CultureInfo]::GetCultureInfo($culture)
        foreach ($sample in @('  x  ', '', '   ', " `tvalue`t ")) {
            $row['value'] = $sample
            foreach ($function in @('trimright', 'righttrim', 'rtrim', 'TRIMRIGHT')) {
                Assert-Expression "$function({value})" $sample.TrimEnd()
            }
            foreach ($function in @('trimleft', 'lefttrim', 'ltrim', 'TRIMLEFT')) {
                Assert-Expression "$function({value})" $sample.TrimStart()
            }
            Assert-Expression 'trim({value})' $sample.Trim()
        }
        $row['value'] = [DBNull]::Value
        foreach ($function in @('trim', 'trimleft', 'trimright')) {
            Assert-Expression "$function({value})" $null
            Assert-Expression "if IsNull({value}) then 'missing' else $function({value})" 'missing'
        }
        foreach ($name in @('CurrentDate', 'currentdate', 'CURRENTDATE', 'cUrReNtDaTe')) {
            Assert-Expression $name ([DateTime]::Today)
        }
    }
} finally {
    [System.Threading.Thread]::CurrentThread.CurrentCulture = $oldCulture
}

$nameFormula = @'
// Keep the conditional appends and the untouched side of each trim.
StringVar name := "";
(if not IsNull({title}) then name := name + trimright({title}) + " ";
 if not IsNull({initials}) then name := name + trimright({initials}) + " ";
 if not IsNull({prefix}) then name := name + trimright({prefix}) + " ";
 if not IsNull({surname}) then name := name + trimright({surname}));
trimleft(name)
'@
Assert-Expression $nameFormula '' $true
$row['title'] = ' Dhr.  '
$row['initials'] = ' J. '
$row['prefix'] = 'van '
$row['surname'] = ' Dijk  '
Assert-Expression $nameFormula 'Dhr.  J. van  Dijk' $true
$row['title'] = [DBNull]::Value
$row['initials'] = ''
$row['prefix'] = [DBNull]::Value
$row['surname'] = '  Dijk  '
Assert-Expression $nameFormula 'Dijk' $true
$row['surname'] = ''
Assert-Expression $nameFormula '' $true
$row['surname'] = '  '
Assert-Expression $nameFormula '' $true

Write-Host 'String function and null-handling tests passed.'
