param(
    [Parameter(Mandatory = $true)][string]$Converter,
    [Parameter(Mandatory = $true)][string]$LayoutFolder
)

$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path -LiteralPath $Converter).Path
[void][Reflection.Assembly]::LoadFrom((Join-Path (Split-Path -Parent $exe) 'DevExpress.Data.v25.2.dll'))
$layouts = @(Get-ChildItem -LiteralPath $LayoutFolder -Filter '*.repx' -Recurse)
if ($layouts.Count -eq 0) { throw 'No converted layouts found.' }
$checked = 0
foreach ($layout in $layouts) {
    [xml]$doc = Get-Content -LiteralPath $layout.FullName -Raw
    if ($doc.DocumentElement.LocalName -ne 'XtraReportsLayoutSerializer') { throw "Invalid layout: $($layout.Name)" }
    foreach ($field in $doc.SelectNodes('//*[@Expression and @FieldType]')) {
        $name = $field.GetAttribute('Name')
        $anonymousName = $name -like 'calculatedField*' -and $field.Expression -match 'cVoorletters\]'
        if ($name -notin @('KlantNaam', 'KlantTAV', 'Bestuurdernaam', 'PostcodeWoonplaats', 'Bijtelling', 'TekstHSB') -and -not $anonymousName) { continue }
        if ($field.Expression -match 'cNaamSamengesteld\]') { continue }
        if ($name -eq 'TekstHSB' -and $field.Expression -notmatch 'Today\(\)') { continue }
        if ($field.Expression -match '#NOT_SUPPORTED#') { throw "$($layout.Name): $name was not converted." }
        $checked++
        $table = New-Object System.Data.DataTable
        $names = @([regex]::Matches($field.Expression, '\[([^\[\]]+)\]') | ForEach-Object { $_.Groups[1].Value } | Select-Object -Unique)
        foreach ($column in $names) {
            $type = if ($name -eq 'Bijtelling') { [int] } else { [string] }
            [void]$table.Columns.Add($column, $type)
        }
        $row = $table.NewRow()
        $table.Rows.Add($row)
        $properties = ([System.ComponentModel.ITypedList]$table.DefaultView).GetItemProperties($null)
        $evaluator = [DevExpress.Data.Filtering.Helpers.ExpressionEvaluator]::new($properties, $field.Expression)
        function Assert-Result($expected) {
            $actual = $evaluator.Evaluate($table.DefaultView[0])
            if ($actual -cne $expected) { throw "$($layout.Name): $name expected [$expected], got [$actual]." }
        }
        if ($name -eq 'Bijtelling') {
            foreach ($case in @(@(3, 140, '0%'), @(1, 0, '25%'), @(1, 50, '0%'), @(1, 51, '14%'),
                @(1, 95, '14%'), @(1, 96, '20%'), @(1, 116, '20%'), @(1, 117, '25%'),
                @(2, 110, '14%'), @(2, 111, '20%'), @(2, 140, '20%'), @(2, 141, '25%'))) {
                $row['brandstofSoort'] = $case[0]
                $row['nCo2'] = $case[1]
                Assert-Result $case[2]
            }
        } elseif ($name -eq 'PostcodeWoonplaats') {
            $row['cBezoekPostcode'] = ' 1234 AB  '
            $row['cBezoekPlaats'] = ' Amsterdam  '
            Assert-Result ' 1234 AB  Amsterdam'
            $row['cBezoekPostcode'] = ''
            $row['cBezoekPlaats'] = ''
            Assert-Result ' '
            $row['cBezoekPostcode'] = [DBNull]::Value
            $row['cBezoekPlaats'] = [DBNull]::Value
            Assert-Result ' '
        } elseif ($name -eq 'TekstHSB') {
            $row['hsb'] = 'Nee*'
            Assert-Result ''
            $row['hsb'] = 'Ja'
            Assert-Result ''
        } else {
            Assert-Result ''
            foreach ($column in $names) {
                $row[$column] = switch -Regex ($column) {
                    '(^|_)cAanspreking$' { ' Dhr.  '; break }
                    '(^|_)cVoorletters$' { ' J. '; break }
                    '(^|_)cVoorvoegsel$' { 'van '; break }
                    '(^|_)naam$' { ' Dijk  '; break }
                    default { throw "Unexpected name-formula column: $column" }
                }
            }
            Assert-Result 'Dhr.  J. van  Dijk'
            foreach ($column in $names) { $row[$column] = '' }
            Assert-Result ''
            foreach ($column in $names) { $row[$column] = '  ' }
            Assert-Result ''
        }
    }
}
if ($checked -eq 0) { throw 'No target formulas were evaluated.' }
$log = Get-Content -LiteralPath (Join-Path $LayoutFolder 'conversion.log') -Raw
foreach ($line in ($log -split '\r?\n' | Where-Object { $_ -match 'DXperience.Reporting (Error|Warning):' })) {
    if ($line -notmatch '\[Report: .+?\] DXperience.Reporting') { throw "Diagnostic has no active report context: $line" }
}
if (-not $log.Contains('> opties]') -or -not $log.Contains("'KostenRijKlaarMaken' calculated field") -or
    -not $log.Contains("text-object line clipping") -or -not $log.Contains("PrintDate")) {
    throw 'Subreport, original formula name or specific embedded-field diagnostics were lost.'
}
Write-Host "Verified $($layouts.Count) layouts and evaluated $checked target formulas."
