param(
    [string]$Converter = (Join-Path $PSScriptRoot '..\bin\Release\ReportsImport.exe')
)

$ErrorActionPreference = 'Stop'
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $Converter).Path)
$converterType = $assembly.GetType('DevExpress.XtraReports.Import.CrystalConverter', $true)
$method = $converterType.GetMethod('TryMatchIntegerDateFormula', [Reflection.BindingFlags]'Static,NonPublic')
if (-not $method) {
    throw 'The converter does not support integer-date formula recognition. Rebuild the project.'
}

function Assert-Match([string]$Formula, [bool]$Expected, [string]$Description) {
    [object[]]$arguments = @($Formula, $null)
    if ($method.Invoke($null, $arguments) -ne $Expected) {
        throw "Unexpected result: $Description"
    }
}

$formula = @'
numberVar remainder := {Table.intDate};
numberVar year := Truncate(remainder / 10000);
remainder := Truncate(remainder - year * 10000);
numberVar month := Truncate(remainder / 100);
numberVar day := Truncate(remainder - (month * 100));
date(year, month, day)
'@

$guarded = $formula.Replace('date(year, month, day)', @'
if year = 0 then date(0,0,0)
else if (month > 12 or month < 1) then date(0,0,0)
else if (day < 1 or day > 31) then date(0,0,0)
else date(year, month, day)
'@)
$conditional = $formula.Replace(
    'numberVar remainder := {Table.intDate}',
    '(If {Table.selection} = 0 then numberVar remainder := {Table.firstDate} else numberVar remainder := {Table.secondDate})')

Assert-Match $formula $true 'basic integer date'
Assert-Match ("`r`n" + $formula.ToUpperInvariant() + ';') $true 'case and whitespace'
Assert-Match $guarded $true 'date with bounds checks'
Assert-Match $conditional $true 'conditional source field'
Assert-Match ($formula.Replace('/ 10000', '/ 1000')) $false 'different arithmetic'
Assert-Match ($formula.Replace('date(year, month, day)', 'date(year, day, month)')) $false 'different date order'
Assert-Match ($formula.Replace('year * 10000', 'other * 10000')) $false 'different variable'
Assert-Match ($formula.Replace('month', 'year')) $false 'duplicate variables'
Assert-Match ($formula + '; OtherFunction()') $false 'additional statement'
Assert-Match ($conditional.Replace('{Table.secondDate}', '{Table.x"}; OtherFunction(); //}')) $false 'unsafe field name'

Write-Host 'Integer-date formula tests passed.'
