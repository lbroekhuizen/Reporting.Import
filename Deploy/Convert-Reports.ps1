param(
    [Parameter(Position = 0)]
    [string]$InputFolder,

    [Parameter(Position = 1)]
    [string]$OutputFolder,

    [string]$Converter,

    [string]$NameMap
)

$ErrorActionPreference = 'Stop'

if (-not $PSBoundParameters.ContainsKey('InputFolder')) {
    $InputFolder = Join-Path $PSScriptRoot 'Reports\Input'
}
if (-not $PSBoundParameters.ContainsKey('OutputFolder')) {
    $OutputFolder = Join-Path $PSScriptRoot 'Reports\Output'
}
if (-not $PSBoundParameters.ContainsKey('Converter')) {
    $Converter = Join-Path $PSScriptRoot 'bin\Release\ReportsImport.exe'
    if (-not (Test-Path -LiteralPath $Converter -PathType Leaf)) {
        $Converter = Join-Path $PSScriptRoot 'bin\ReportsImport.exe'
    }
}
if (-not $PSBoundParameters.ContainsKey('NameMap')) {
    $NameMap = Join-Path $PSScriptRoot 'report-name-map.json'
    if (-not (Test-Path -LiteralPath $NameMap -PathType Leaf)) {
        $NameMap = Join-Path $PSScriptRoot 'Deploy\report-name-map.json'
    }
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

function Assert-PlainReportFileName([string]$FileName, [string]$Extension) {
    if ([string]::IsNullOrWhiteSpace($FileName)) {
        throw "Invalid report filename in name map or input: $Extension."
    }
    $deviceName = $FileName.Split([char[]]@('.'))[0].TrimEnd([char[]]@(' ', '.'))
    if ([IO.Path]::GetFileName($FileName) -cne $FileName -or
        [IO.Path]::GetExtension($FileName) -ine $Extension -or
        $FileName.IndexOfAny([IO.Path]::GetInvalidFileNameChars()) -ge 0 -or
        $FileName.EndsWith('.') -or $FileName.EndsWith(' ') -or $FileName.Length -gt 255 -or
        $deviceName -match '^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|COM[1-9]|LPT[1-9])$') {
        throw "Invalid report filename in name map or input: $Extension."
    }
}

function Get-ReportNameMappings([string]$Path) {
    $mapFile = Get-Item -LiteralPath $Path
    if ($mapFile.PSIsContainer -or $mapFile.Extension -ine '.json' -or
        ($mapFile.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'NameMap must refer to a regular JSON file.'
    }
    Assert-NoReparsePoints $mapFile.FullName
    $document = Get-Content -LiteralPath $mapFile.FullName -Raw | ConvertFrom-Json
    if ($null -eq $document -or $null -eq $document.mappings) {
        throw 'NameMap must contain a mappings array.'
    }

    $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $mappings = New-Object 'System.Collections.Generic.List[object]'
    foreach ($entry in @($document.mappings)) {
        $rpt = [string]$entry.rpt
        $repx = [string]$entry.repx
        Assert-PlainReportFileName $rpt '.rpt'
        Assert-PlainReportFileName $repx '.repx'
        $rptStem = [IO.Path]::GetFileNameWithoutExtension($rpt)
        if (-not $seen.Add($rptStem)) {
            throw 'NameMap contains duplicate RPT names.'
        }
        $mappings.Add([pscustomobject]@{
            RptStem = $rptStem
            RepxStem = [IO.Path]::GetFileNameWithoutExtension($repx)
        })
    }
    if ($mappings.Count -eq 0) {
        throw 'NameMap contains no report mappings.'
    }
    return $mappings | Sort-Object { $_.RptStem.Length } -Descending
}

function Get-ReportOutputName([string]$InputFileName, [object[]]$Mappings) {
    Assert-PlainReportFileName $InputFileName '.rpt'
    $inputStem = [IO.Path]::GetFileNameWithoutExtension($InputFileName)
    $prefix = ''
    $matchStem = $inputStem
    if ($matchStem.StartsWith('(', [StringComparison]::Ordinal)) {
        $prefix = '('
        $matchStem = $matchStem.Substring(1)
    }

    foreach ($mapping in $Mappings) {
        if (-not $matchStem.StartsWith($mapping.RptStem, [StringComparison]::OrdinalIgnoreCase)) {
            continue
        }
        $suffix = $matchStem.Substring($mapping.RptStem.Length)
        if ($suffix.Length -gt 0 -and [char]::IsLetterOrDigit($suffix[0])) {
            continue
        }
        $outputName = $prefix + $mapping.RepxStem + $suffix + '.repx'
        Assert-PlainReportFileName $outputName '.repx'
        return $outputName
    }
    return [IO.Path]::ChangeExtension($InputFileName, '.repx')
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
    $reportNameMappings = @(Get-ReportNameMappings $NameMap)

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
        $destinationFull = [IO.Path]::GetFullPath($destination)
        $outputRootFull = [IO.Path]::GetFullPath($outputPath)
        $outputRootPrefix = $outputRootFull.TrimEnd('\') + '\'
        if (-not [string]::Equals($destinationFull.TrimEnd('\'), $outputRootFull.TrimEnd('\'), $comparison) -and
            -not $destinationFull.StartsWith($outputRootPrefix, $comparison)) {
            throw 'Output directory escaped OutputFolder.'
        }

        if (-not (Test-Path -LiteralPath $destinationFull)) {
            New-Item -ItemType Directory -Path $destinationFull | Out-Null
        }
        $destinationDirectory = Get-Item -LiteralPath $destinationFull
        if (-not $destinationDirectory.PSIsContainer -or ($destinationDirectory.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Output directory is not a regular directory: $destinationFull"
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

            $outputName = Get-ReportOutputName $item.Name $reportNameMappings
            $outputFile = [IO.Path]::GetFullPath((Join-Path $destinationFull $outputName))
            if (-not [string]::Equals([IO.Path]::GetDirectoryName($outputFile), $destinationFull, $comparison)) {
                throw 'Output filename escaped its destination directory.'
            }
            $reportName = $item.FullName.Substring($inputPath.Length).TrimStart('\')
            $reportDirectory = [IO.Path]::GetDirectoryName($reportName)
            $outputReportName = if ($reportDirectory) { Join-Path $reportDirectory $outputName } else { $outputName }
            $reportContext = "RPT: $reportName | REPX: $outputReportName"
            try {
                if (Test-Path -LiteralPath $outputFile) {
                    Write-ReportMessage $logWriter "Skipping existing file: $outputFile" $reportContext
                    $skipped++
                    continue
                }

                Write-ReportMessage $logWriter "Converting: $($item.FullName)" $reportContext
                Push-Location -LiteralPath $converterFile.DirectoryName
                $previousErrorActionPreference = $ErrorActionPreference
                try {
                    $ErrorActionPreference = 'Continue'
                    $PSNativeCommandUseErrorActionPreference = $false
                    & $converterFile.FullName "/in:$($item.FullName)" "/out:$outputFile" '/skipExisting:true' 2>&1 |
                        ForEach-Object { Write-ReportMessage $logWriter $_.ToString() $reportContext }
                    $exitCode = $LASTEXITCODE
                } finally {
                    $ErrorActionPreference = $previousErrorActionPreference
                    Pop-Location
                }
                $hasIssues = $exitCode -eq 2 -and $capabilities -contains 'conversion-status-v1'
                if (($exitCode -ne 0 -and -not $hasIssues) -or -not (Test-Path -LiteralPath $outputFile -PathType Leaf)) {
                    Write-ReportMessage $logWriter "Conversion failed: $($item.FullName) (exit code: $exitCode)" $reportContext
                    $failed++
                    continue
                }
                if ($hasIssues) {
                    Write-ReportMessage $logWriter "Converted with issues (layout written; review required): $outputFile" $reportContext
                    $withIssues++
                } else {
                    Write-ReportMessage $logWriter "Converted without reported issues: $outputFile" $reportContext
                }
                $converted++
            } catch {
                $message = "Conversion or logging failed: $($item.FullName): $($_.Exception.Message)"
                Write-ReportMessage $logWriter $message $reportContext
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
