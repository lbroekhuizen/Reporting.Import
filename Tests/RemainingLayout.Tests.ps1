param(
    [Parameter(Mandatory = $true)][string]$Converter,
    [Parameter(Mandatory = $true)][string]$LayoutFolder
)

$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path -LiteralPath $Converter).Path
$bin = Split-Path -Parent $exe
[void][Reflection.Assembly]::LoadFrom($exe)
[void][Reflection.Assembly]::LoadFrom((Join-Path $bin 'DevExpress.Data.v25.2.dll'))
$reportAssembly = [Reflection.Assembly]::LoadFrom((Join-Path $bin 'DevExpress.XtraReports.v25.2.dll'))
$functions = $reportAssembly.GetType('DevExpress.XtraReports.Expressions.CustomFunctions', $true).
    GetMethod('Get', [Reflection.BindingFlags]'Static,NonPublic').Invoke($null, $null)
$dailyCount = 0
$linkCount = 0
$layoutCount = 0
foreach ($file in Get-ChildItem -LiteralPath $LayoutFolder -Filter '*.repx' -Recurse) {
    [xml]$doc = Get-Content -LiteralPath $file.FullName -Raw
    $layoutCount++
    foreach ($field in $doc.SelectNodes('//*[@FieldType="DateTime" and contains(@Name,"_Daily")]')) {
        $column = [regex]::Match($field.Expression, '\[([^\]]+)\]').Groups[1].Value
        $table = New-Object Data.DataTable
        [void]$table.Columns.Add($column, [DateTime])
        $row = $table.NewRow()
        $table.Rows.Add($row)
        $properties = ([ComponentModel.ITypedList]$table.DefaultView).GetItemProperties($null)
        $evaluator = [DevExpress.Data.Filtering.Helpers.ExpressionEvaluator]::new($properties, $field.Expression)
        foreach ($time in @('2026-11-10T00:00:00', '2026-11-10T23:59:59', '2026-11-11T00:00:00')) {
            $row[$column] = [DateTime]::Parse($time, [Globalization.CultureInfo]::InvariantCulture)
            if ($evaluator.Evaluate($table.DefaultView[0]) -ne $row[$column].Date) { throw 'Daily grouping did not remove the time component.' }
        }
        $row[$column] = [DBNull]::Value
        if ($null -ne $evaluator.Evaluate($table.DefaultView[0])) { throw 'Daily grouping did not preserve null.' }
        $name = $field.GetAttribute('Name')
        if (-not $doc.SelectSingleNode("//*[@FieldName='$name']") -or
            (-not $doc.SelectSingleNode("//*[contains(@DataMember,'.$name')]") -and
             -not $doc.SelectSingleNode("//ExpressionBindings/*[@PropertyName='Text' and @Expression='[$name]']"))) {
            throw 'Daily grouping and its displayed group label do not use the same calculated field.'
        }
        $dailyCount++
    }
    foreach ($sub in $doc.SelectNodes('//*[@ControlType="XRSubreport"]')) {
        $bindings = @($sub.SelectNodes('ParameterBindings/*'))
        if ($bindings.Count -eq 0) { throw "$($file.Name): subreport $($sub.GetAttribute('Name')) has no parameter links." }
        [xml]$child = Get-Content -LiteralPath $sub.ReportSourceUrl -Raw
        foreach ($binding in $bindings) {
            if (-not $child.SelectSingleNode("//Parameters/*[@Name='$($binding.ParameterName)']")) { throw 'A link references a missing subreport parameter.' }
            if ([string]::IsNullOrWhiteSpace($binding.DataMember) -and -not $binding.ParameterSource) { throw 'A link has no parent source.' }
            $linkCount++
        }
        if ([string]::IsNullOrWhiteSpace($child.DocumentElement.GetAttribute('FilterString'))) {
            throw "$($file.Name): linked subreport has no preserved record selection."
        }
    }
}
if ($dailyCount -lt 2 -or $linkCount -eq 0) { throw 'Daily groups or subreport links were not exercised.' }
$delivery = Get-ChildItem -LiteralPath $LayoutFolder -Filter 'Wlebauto-ingebruikname.0SuperLease.repx' -Recurse | Select-Object -First 1
[xml]$doc = Get-Content -LiteralPath $delivery.FullName -Raw
$optionPaths = @($doc.SelectNodes('//*[@ControlType="XRSubreport"]') | ForEach-Object { $_.ReportSourceUrl })
if (@($optionPaths | Sort-Object -Unique).Count -ne $optionPaths.Count) { throw 'Distinct subreports share a case-insensitive output filename.' }

$financial = Get-ChildItem -LiteralPath $LayoutFolder -Filter '*FinancialLease.repx' -Recurse | Select-Object -First 1
[xml]$doc = Get-Content -LiteralPath $financial.FullName -Raw
$control = $doc.SelectSingleNode("//*[@Name='Text27']/ExpressionBindings/*[@PropertyName='Text']")
if (-not $control) { throw 'The combined numeric embedded fields were not converted.' }
$table = New-Object Data.DataTable
foreach ($column in @([regex]::Matches($control.Expression, '\[([^\]]+)\]') | ForEach-Object { $_.Groups[1].Value } | Select-Object -Unique)) {
    [void]$table.Columns.Add($column, [int])
}
$row = $table.NewRow()
$table.Rows.Add($row)
$properties = ([ComponentModel.ITypedList]$table.DefaultView).GetItemProperties($null)
$evaluator = [DevExpress.Data.Filtering.Helpers.ExpressionEvaluator]::new($properties, $control.Expression, $functions)
foreach ($culture in @('nl-NL', 'en-US')) {
    $previous = [Threading.Thread]::CurrentThread.CurrentCulture
    try {
        [Threading.Thread]::CurrentThread.CurrentCulture = [Globalization.CultureInfo]::GetCultureInfo($culture)
        $row['LeaseOfferteAuto_offerteNummer'] = -42
        $row['regelNummer'] = 2
        if ($evaluator.Evaluate($table.DefaultView[0]) -cne '-42 - 2') { throw 'Numeric embedded fields lost a sign, binding alias or literal.' }
        $row['LeaseOfferteAuto_offerteNummer'] = [DBNull]::Value
        if ($evaluator.Evaluate($table.DefaultView[0]) -cne ' - 2') { throw 'Numeric embedded null did not remain blank.' }
    } finally { [Threading.Thread]::CurrentThread.CurrentCulture = $previous }
}
$subreport = $doc.SelectSingleNode('//*[@ControlType="XRSubreport"]')
[xml]$child = Get-Content -LiteralPath $subreport.ReportSourceUrl -Raw
$criteria = [DevExpress.Data.Filtering.CriteriaOperator]::Parse($child.DocumentElement.FilterString)
$data = New-Object Data.DataTable
[void]$data.Columns.Add('regelNummer', [int])
[void]$data.Columns.Add('offerteNummer', [int])
$row = $data.NewRow()
$data.Rows.Add($row)
foreach ($comparison in $criteria.Operands) {
    $parameter = $comparison.RightOperand
    if ($parameter -isnot [DevExpress.Data.Filtering.OperandParameter]) { throw 'Expected a parameter-bound parent comparison.' }
    $binding = $subreport.SelectSingleNode("ParameterBindings/*[@ParameterName='$($parameter.ParameterName)']")
    $parameter.Value = if ($binding.DataMember.EndsWith('.regelNummer')) { 12 } else { 22 }
}
$properties = ([ComponentModel.ITypedList]$data.DefaultView).GetItemProperties($null)
$evaluator = [DevExpress.Data.Filtering.Helpers.ExpressionEvaluator]::new($properties, $criteria)
foreach ($case in @(@(12, 22, $true), @(13, 22, $false), @(12, 23, $false))) {
    $row['regelNummer'] = $case[0]
    $row['offerteNummer'] = $case[1]
    if ($evaluator.Evaluate($data.DefaultView[0]) -ne $case[2]) { throw 'Subreport selection leaked rows from another parent.' }
}
Write-Host "Verified $layoutCount layouts, $dailyCount daily groups, $linkCount subreport links and embedded/filter values."
