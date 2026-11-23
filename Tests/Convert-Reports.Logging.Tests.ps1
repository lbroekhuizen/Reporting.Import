param(
    [Parameter(Mandatory = $true)][string]$TestFolder,
    [string]$PowerShell = 'powershell.exe'
)

$ErrorActionPreference = 'Stop'
if (Test-Path -LiteralPath $TestFolder) { throw 'TestFolder must not exist.' }
New-Item -ItemType Directory -Path $TestFolder | Out-Null
$root = (Resolve-Path -LiteralPath $TestFolder).Path
$inputFolder = Join-Path $root 'input'
$outputFolder = Join-Path $root 'output'
New-Item -ItemType Directory -Path $inputFolder, $outputFolder | Out-Null
$converter = Join-Path $root 'FakeConverter.exe'
$nameMapPath = Join-Path $root 'report-name-map.json'
$nameMap = @{
    mappings = @(
        @{
            rpt = 'Wlemoff-gesloten.rpt'
            repx = 'CarWise.LeaseWise.LeaseOfferte-gesloten.repx'
        }
    )
}
[IO.File]::WriteAllText($nameMapPath, ($nameMap | ConvertTo-Json -Depth 4))

Add-Type -OutputAssembly $converter -OutputType ConsoleApplication -TypeDefinition @'
using System;
using System.IO;

public static class FakeConverter {
    public static int Main(string[] args) {
        if(args.Length == 1 && args[0] == "--supports-skip-existing") {
            Console.WriteLine("skip-existing-v1");
            if(!File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "legacy")))
                Console.WriteLine("conversion-status-v1");
            return 0;
        }
        Console.WriteLine("converter stdout");
        Console.WriteLine("multiline first\r\nmultiline second\u2028unicode separator");
        Console.Error.WriteLine("converter stderr");
        if(Path.GetFileName(args[0].Substring(4)) == "failure.rpt")
            return 2;
        File.WriteAllText(args[1].Substring(5), "layout");
        if(Path.GetFileName(args[0].Substring(4)) == "issues.rpt")
            return 2;
        return 0;
    }
}
'@

[IO.File]::WriteAllText((Join-Path $inputFolder 'success.rpt'), 'input')
[IO.File]::WriteAllText((Join-Path $inputFolder 'failure.rpt'), 'input')
[IO.File]::WriteAllText((Join-Path $inputFolder 'issues.rpt'), 'input')
[IO.File]::WriteAllText((Join-Path $inputFolder 'Wlemoff-gesloten.rpt'), 'input')
[IO.File]::WriteAllText((Join-Path $inputFolder 'Wlemoff-gesloten.SuperLease.rpt'), 'input')
[IO.File]::WriteAllText((Join-Path $inputFolder 'Wlemoff-gesloten)SuperLease.rpt'), 'input')
[IO.File]::WriteAllText((Join-Path $inputFolder 'Wlemoff-gesloten.0SuperAutoDeals.0KoopOfferte.rpt'), 'input')
[IO.File]::WriteAllText((Join-Path $inputFolder '(Wlemoff-gesloten.)0SuperAutoDeals.0KoopOfferte.rpt'), 'input')
[IO.File]::WriteAllText((Join-Path $inputFolder 'Wlemoff-gesloten2.rpt'), 'input')
$nested = Join-Path $inputFolder 'nested'
New-Item -ItemType Directory -Path $nested | Out-Null
[IO.File]::WriteAllText((Join-Path $nested 'success.rpt'), 'input')
$logFile = Join-Path $outputFolder 'conversion.log'
$legacyLog = Join-Path $outputFolder 'success.log'
[IO.File]::WriteAllText($logFile, "existing log`r`n")
[IO.File]::WriteAllText($legacyLog, 'legacy report log')
$script = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\Convert-Reports.ps1')).Path
$stdout = Join-Path $root 'screen.txt'
$stderr = Join-Path $root 'screen-errors.txt'

function Run-Converter(
    [string]$Destination = $outputFolder,
    [int]$ExpectedExitCode = 1,
    [string]$Map = $nameMapPath
) {
    $args = @('-NoProfile', '-File', ('"' + $script + '"'), '-InputFolder', ('"' + $inputFolder + '"'),
        '-OutputFolder', ('"' + $Destination + '"'), '-Converter', ('"' + $converter + '"'),
        '-NameMap', ('"' + $Map + '"'))
    $process = Start-Process -FilePath $PowerShell -ArgumentList $args -NoNewWindow -Wait -PassThru `
        -RedirectStandardOutput $stdout -RedirectStandardError $stderr
    if ($process.ExitCode -ne $ExpectedExitCode) { throw "Expected exit code $ExpectedExitCode, got $($process.ExitCode)." }
}

Run-Converter
$log = Get-Content -LiteralPath $logFile -Raw
$screen = Get-Content -LiteralPath $stdout -Raw
$reports = @(
    'success.rpt',
    'failure.rpt',
    'issues.rpt',
    'nested\success.rpt',
    'Wlemoff-gesloten.rpt',
    'Wlemoff-gesloten.SuperLease.rpt',
    'Wlemoff-gesloten)SuperLease.rpt',
    'Wlemoff-gesloten.0SuperAutoDeals.0KoopOfferte.rpt',
    '(Wlemoff-gesloten.)0SuperAutoDeals.0KoopOfferte.rpt',
    'Wlemoff-gesloten2.rpt'
)
$outputNames = @{
    'success.rpt' = 'success.repx'
    'failure.rpt' = 'failure.repx'
    'issues.rpt' = 'issues.repx'
    'nested\success.rpt' = 'nested\success.repx'
    'Wlemoff-gesloten.rpt' = 'CarWise.LeaseWise.LeaseOfferte-gesloten.repx'
    'Wlemoff-gesloten.SuperLease.rpt' = 'CarWise.LeaseWise.LeaseOfferte-gesloten.SuperLease.repx'
    'Wlemoff-gesloten)SuperLease.rpt' = 'CarWise.LeaseWise.LeaseOfferte-gesloten)SuperLease.repx'
    'Wlemoff-gesloten.0SuperAutoDeals.0KoopOfferte.rpt' = 'CarWise.LeaseWise.LeaseOfferte-gesloten.0SuperAutoDeals.0KoopOfferte.repx'
    '(Wlemoff-gesloten.)0SuperAutoDeals.0KoopOfferte.rpt' = '(CarWise.LeaseWise.LeaseOfferte-gesloten.)0SuperAutoDeals.0KoopOfferte.repx'
    'Wlemoff-gesloten2.rpt' = 'Wlemoff-gesloten2.repx'
}
$expectedContexts = @('batch')
foreach ($report in $reports) {
    $reportContext = "RPT: $report | REPX: $($outputNames[$report])"
    $expectedContexts += $reportContext
    foreach ($line in @('converter stdout', 'converter stderr', 'multiline first', 'multiline second', 'unicode separator')) {
        $expected = "[$reportContext] $line"
        if (-not $log.Contains($expected) -or -not $screen.Contains($expected)) {
            throw "Missing attributed converter output: $expected"
        }
    }
}
$contextPattern = ($expectedContexts | ForEach-Object { [regex]::Escape($_) }) -join '|'
$logLinePattern = '^\[\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\.\d{3}\] \[(' + $contextPattern + ')\] '
foreach ($line in (Get-Content -LiteralPath $logFile | Select-Object -Skip 1)) {
    if ($line -notmatch $logLinePattern) {
        throw "Log line has no timestamp or report context: $line"
    }
}
foreach ($metadata in @('Converter:', 'Converter assembly version:', 'Converter last modified (UTC):', 'Converter SHA256:', '--- Run started:', '--- Run finished ---')) {
    if (-not $log.Contains($metadata)) { throw "Missing run metadata: $metadata" }
}
if (-not $log.Contains('existing log') -or -not $log.Contains('Converted: 9; with issues: 1; skipped: 0; failed: 1') -or
    -not $log.Contains('[RPT: issues.rpt | REPX: issues.repx] Converted with issues (layout written; review required):')) {
    throw 'The existing log or success status was not preserved.'
}
if (-not $log.Contains('[RPT: failure.rpt | REPX: failure.repx] Conversion failed:') -or -not $log.Contains('exit code: 2')) {
    throw 'Failure and exit code were not logged.'
}
if ((Get-ChildItem -LiteralPath $outputFolder -Filter '*.log' -Recurse).Count -ne 2 -or
    (Get-Content -LiteralPath $legacyLog -Raw) -cne 'legacy report log') {
    throw 'Per-report logs were created or an existing legacy log was changed.'
}
$output = Join-Path $outputFolder 'success.repx'
if (-not (Test-Path -LiteralPath $output -PathType Leaf)) { throw 'Successful output is missing.' }
$mappedOutputs = @(
    'CarWise.LeaseWise.LeaseOfferte-gesloten.repx',
    'CarWise.LeaseWise.LeaseOfferte-gesloten.SuperLease.repx',
    'CarWise.LeaseWise.LeaseOfferte-gesloten)SuperLease.repx',
    'CarWise.LeaseWise.LeaseOfferte-gesloten.0SuperAutoDeals.0KoopOfferte.repx',
    '(CarWise.LeaseWise.LeaseOfferte-gesloten.)0SuperAutoDeals.0KoopOfferte.repx',
    'Wlemoff-gesloten2.repx'
)
foreach ($mappedOutput in $mappedOutputs) {
    if (-not (Test-Path -LiteralPath (Join-Path $outputFolder $mappedOutput) -PathType Leaf)) {
        throw "Expected mapped report output is missing: $mappedOutput"
    }
}
if (Test-Path -LiteralPath (Join-Path $outputFolder 'Wlemoff-gesloten.SuperLease.repx')) {
    throw 'The original report basename was not replaced by its mapped name.'
}
$hash = (Get-FileHash -LiteralPath $output).Hash

Run-Converter
$log = Get-Content -LiteralPath $logFile -Raw
if (-not $log.Contains('existing log') -or -not $log.Contains('converter stdout') -or
    -not $log.Contains('[RPT: success.rpt | REPX: success.repx] Skipping existing file:') -or
    -not $log.Contains('[RPT: nested\success.rpt | REPX: nested\success.repx] Skipping existing file:') -or
    -not $log.Contains('[RPT: Wlemoff-gesloten.SuperLease.rpt | REPX: CarWise.LeaseWise.LeaseOfferte-gesloten.SuperLease.repx] Skipping existing file:') -or
    (Get-FileHash -LiteralPath $output).Hash -ne $hash) {
    throw 'Existing output or log was not preserved when skipping.'
}
if (([regex]::Matches($log, '\[RPT: failure\.rpt \| REPX: failure\.repx\] converter stdout')).Count -ne 2 -or
    ([regex]::Matches($log, '--- Run started:')).Count -ne 2) {
    throw 'Repeated conversion did not append to the existing log.'
}

$blocked = Join-Path $root 'blocked-output'
New-Item -ItemType Directory -Path (Join-Path $blocked 'conversion.log') | Out-Null
Run-Converter $blocked
$screen = (Get-Content -LiteralPath $stdout -Raw) + (Get-Content -LiteralPath $stderr -Raw)
if ((Get-ChildItem -LiteralPath $blocked -Filter '*.repx' -Recurse) -or
    -not $screen.Contains('Log path is not a regular file')) {
    throw 'An invalid log path was not reported or conversion was not blocked.'
}

Move-Item -LiteralPath (Join-Path $inputFolder 'failure.rpt') -Destination (Join-Path $root 'failure.saved')
Run-Converter (Join-Path $root 'issues-output') 2
Move-Item -LiteralPath (Join-Path $inputFolder 'issues.rpt') -Destination (Join-Path $root 'issues.saved')
Run-Converter (Join-Path $root 'clean-output') 0
[IO.File]::WriteAllText((Join-Path $root 'legacy'), '')
$legacyOutput = Join-Path $root 'legacy-output'
Run-Converter $legacyOutput 1
$screen = (Get-Content -LiteralPath $stdout -Raw) + (Get-Content -LiteralPath $stderr -Raw)
if ((Test-Path -LiteralPath $legacyOutput) -or -not $screen.Contains('does not report conversion issues reliably')) {
    throw 'A converter without reliable status reporting was not rejected before conversion.'
}
Remove-Item -LiteralPath (Join-Path $root 'legacy')

$unsafeMapPath = Join-Path $root 'unsafe-name-map.json'
$unsafeMap = @{
    mappings = @(
        @{
            rpt = 'success.rpt'
            repx = '..\outside.repx'
        }
    )
}
[IO.File]::WriteAllText($unsafeMapPath, ($unsafeMap | ConvertTo-Json -Depth 4))
$unsafeOutput = Join-Path $root 'unsafe-map-output'
Run-Converter $unsafeOutput 1 $unsafeMapPath
$screen = (Get-Content -LiteralPath $stdout -Raw) + (Get-Content -LiteralPath $stderr -Raw)
if ((Test-Path -LiteralPath $unsafeOutput) -or -not $screen.Contains('Invalid report filename')) {
    throw 'An unsafe mapped output filename was not rejected before conversion.'
}

Write-Host 'Report logging tests passed.'
