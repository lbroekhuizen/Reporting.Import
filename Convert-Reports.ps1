param(
    [Parameter(Position = 0)]
    [string]$InputFolder,

    [Parameter(Position = 1)]
    [string]$OutputFolder,

    [string]$Converter
)

$ErrorActionPreference = 'Stop'

if (-not $PSBoundParameters.ContainsKey('InputFolder')) {
    $InputFolder = Join-Path $PSScriptRoot 'Reports\Input'
}
if (-not $PSBoundParameters.ContainsKey('OutputFolder')) {
    $OutputFolder = Join-Path $PSScriptRoot 'Reports\Output'
}
if (-not $PSBoundParameters.ContainsKey('Converter')) {
    $Converter = Join-Path $PSScriptRoot 'bin\Debug\ReportsImport.exe'
}

function Assert-NoReparsePoints([string]$Path) {
    $current = $Path
    while ($current) {
        if (Test-Path -LiteralPath $current) {
            $item = Get-Item -LiteralPath $current -Force
            if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
                throw "Path contains a symbolic link or junction: $current"
            }
        }
        $parent = [IO.Directory]::GetParent($current)
        $current = if ($parent) { $parent.FullName } else { $null }
    }
}

function Write-ReportMessage([IO.StreamWriter]$Log, [string]$Message, [string]$Report = 'batch') {
    $ErrorActionPreference = 'Stop'
    $context = $Report.Replace('[', '\[').Replace(']', '\]').
        Replace("`r", '\r').Replace("`n", '\n').Replace([string][char]0x2028, '\u2028').Replace([string][char]0x2029, '\u2029')
    $context = [regex]::Replace($context, '[\x00-\x1f\x7f-\x9f]', { param($match) '\u{0:x4}' -f [int][char]$match.Value })
    foreach ($line in [regex]::Split($Message, '\r\n|[\r\n\u0085\u2028\u2029]')) {
        $entry = '[{0}] [{1}] {2}' -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss.fff'), $context, $line
        Write-Host $entry
        $Log.WriteLine($entry)
    }
    $Log.Flush()
}

$logWriter = $null
try {
    $inputDirectory = Get-Item -LiteralPath $InputFolder
    if (-not $inputDirectory.PSIsContainer -or ($inputDirectory.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'InputFolder must be a directory and must not be a symbolic link or junction.'
    }

    $converterFile = Get-Item -LiteralPath $Converter
    if ($converterFile.PSIsContainer -or $converterFile.Extension -ne '.exe') {
        throw 'Converter must refer to the compiled ReportsImport.exe.'
    }
    $capabilities = @(& $converterFile.FullName '--supports-skip-existing')
    if ($LASTEXITCODE -ne 0 -or $capabilities -notcontains 'skip-existing-v1') {
        throw 'Converter does not support preserving existing reports. Rebuild the project and try again.'
    }
    if ($capabilities -notcontains 'conversion-status-v1') {
        throw 'Converter does not report conversion issues reliably. Rebuild the project and try again.'
    }

    $inputPath = $inputDirectory.FullName.TrimEnd('\')
    $outputPath = [IO.Path]::GetFullPath($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputFolder)).TrimEnd('\')
    if ($inputPath.EndsWith(':')) { $inputPath += '\' }
    if ($outputPath.EndsWith(':')) { $outputPath += '\' }
    Assert-NoReparsePoints $inputPath
    Assert-NoReparsePoints $outputPath
    $comparison = [StringComparison]::OrdinalIgnoreCase
    if ($inputPath.Equals($outputPath, $comparison) -or
        $inputPath.StartsWith($outputPath.TrimEnd('\') + '\', $comparison) -or
        $outputPath.StartsWith($inputPath.TrimEnd('\') + '\', $comparison)) {
        throw 'InputFolder and OutputFolder must not overlap.'
    }

    if (-not (Test-Path -LiteralPath $outputPath)) {
        New-Item -ItemType Directory -Path $outputPath -Force | Out-Null
    }
    $outputDirectory = Get-Item -LiteralPath $outputPath
    if (-not $outputDirectory.PSIsContainer -or ($outputDirectory.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'OutputFolder must be a directory and must not be a symbolic link or junction.'
    }

    $logFile = Join-Path $outputPath 'conversion.log'
    $existingLog = Get-Item -LiteralPath $logFile -Force -ErrorAction SilentlyContinue
    if ($existingLog -and ($existingLog.PSIsContainer -or ($existingLog.Attributes -band [IO.FileAttributes]::ReparsePoint))) {
        throw "Log path is not a regular file: $logFile"
    }
    $logWriter = [IO.StreamWriter]::new($logFile, $true, [Text.UTF8Encoding]::new($false))
    Write-ReportMessage $logWriter ("--- Run started: {0} ---" -f [Guid]::NewGuid())
    Write-ReportMessage $logWriter "Input: $inputPath"
    Write-ReportMessage $logWriter "Output: $outputPath"
    Write-ReportMessage $logWriter "Converter: $($converterFile.FullName)"
    $converterVersion = [Reflection.AssemblyName]::GetAssemblyName($converterFile.FullName).Version
    Write-ReportMessage $logWriter "Converter assembly version: $converterVersion"
    Write-ReportMessage $logWriter ("Converter last modified (UTC): {0:o}" -f $converterFile.LastWriteTimeUtc)
    Write-ReportMessage $logWriter ("Converter SHA256: {0}" -f (Get-FileHash -LiteralPath $converterFile.FullName -Algorithm SHA256).Hash)

    $pending = New-Object 'System.Collections.Generic.Stack[string]'
    $pending.Push($inputPath)
    $converted = 0
    $skipped = 0
    $failed = 0
    $withIssues = 0

    while ($pending.Count -gt 0) {
        $current = $pending.Pop()
        $relative = $current.Substring($inputPath.Length).TrimStart('\')
        $destination = if ($relative) { Join-Path $outputPath $relative } else { $outputPath }

        if (-not (Test-Path -LiteralPath $destination)) {
            New-Item -ItemType Directory -Path $destination | Out-Null
        }
        $destinationDirectory = Get-Item -LiteralPath $destination
        if (-not $destinationDirectory.PSIsContainer -or ($destinationDirectory.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Output directory is not a regular directory: $destination"
        }

        foreach ($item in Get-ChildItem -LiteralPath $current -Force) {
            if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
                Write-ReportMessage $logWriter "Skipping symbolic link or junction: $($item.FullName)"
                continue
            }
            if ($item.PSIsContainer) {
                $pending.Push($item.FullName)
                continue
            }
            if ($item.Extension -ne '.rpt') {
                continue
            }

            $outputFile = Join-Path $destination ([IO.Path]::ChangeExtension($item.Name, '.repx'))
            $reportName = $item.FullName.Substring($inputPath.Length).TrimStart('\')
            try {
                if (Test-Path -LiteralPath $outputFile) {
                    Write-ReportMessage $logWriter "Skipping existing file: $outputFile" $reportName
                    $skipped++
                    continue
                }

                Write-ReportMessage $logWriter "Converting: $($item.FullName)" $reportName
                Push-Location -LiteralPath $converterFile.DirectoryName
                $previousErrorActionPreference = $ErrorActionPreference
                try {
                    $ErrorActionPreference = 'Continue'
                    $PSNativeCommandUseErrorActionPreference = $false
                    & $converterFile.FullName "/in:$($item.FullName)" "/out:$outputFile" '/skipExisting:true' 2>&1 |
                        ForEach-Object { Write-ReportMessage $logWriter $_.ToString() $reportName }
                    $exitCode = $LASTEXITCODE
                } finally {
                    $ErrorActionPreference = $previousErrorActionPreference
                    Pop-Location
                }
                $hasIssues = $exitCode -eq 2 -and $capabilities -contains 'conversion-status-v1'
                if (($exitCode -ne 0 -and -not $hasIssues) -or -not (Test-Path -LiteralPath $outputFile -PathType Leaf)) {
                    Write-ReportMessage $logWriter "Conversion failed: $($item.FullName) (exit code: $exitCode)" $reportName
                    $failed++
                    continue
                }
                if ($hasIssues) {
                    Write-ReportMessage $logWriter "Converted with issues (layout written; review required): $outputFile" $reportName
                    $withIssues++
                } else {
                    Write-ReportMessage $logWriter "Converted without reported issues: $outputFile" $reportName
                }
                $converted++
            } catch {
                $message = "Conversion or logging failed: $($item.FullName): $($_.Exception.Message)"
                Write-ReportMessage $logWriter $message $reportName
                $failed++
            }
        }
    }

    Write-ReportMessage $logWriter "Converted: $converted; with issues: $withIssues; skipped: $skipped; failed: $failed"
    Write-ReportMessage $logWriter '--- Run finished ---'
    Write-Host "Log: $logFile"
    if ($failed -gt 0) {
        exit 1
    }
    if ($withIssues -gt 0) {
        exit 2
    }
} catch {
    $failure = $_
    if ($logWriter) {
        try {
            Write-ReportMessage $logWriter "Run failed: $($failure.Exception.Message)"
        } catch {
            Write-Warning 'Could not write the failure to the conversion log.'
        }
    }
    Write-Error $failure -ErrorAction Continue
    exit 1
} finally {
    if ($logWriter) {
        $logWriter.Dispose()
    }
}
