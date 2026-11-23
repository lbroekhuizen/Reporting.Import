param([Parameter(Mandatory = $true)][string]$Converter)

$ErrorActionPreference = 'Stop'
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $Converter).Path)
$program = $assembly.GetType('DevExpress.XtraReports.Import.Program', $true)
$method = $program.GetMethod('GetSubreportFileName', [Reflection.BindingFlags]'Static,NonPublic')
$files = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
$output = Join-Path (Get-Location).Path 'Reports\naming-test.repx'
$directory = [IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($output))
$paths = @()
foreach ($name in @('Opties', 'opties', 'a:b', 'a?b', '..\..\outside', 'C:\elsewhere\report', "new`nline")) {
    $path = $method.Invoke($null, @([string]$output, [string]$name, $files))
    if ([IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($path)) -cne $directory -or
        $paths -contains $path -or [IO.Path]::GetExtension($path) -ne '.repx') {
        throw 'Subreport names caused a path escape or a case-insensitive output collision.'
    }
    if ($method.Invoke($null, @([string]$output, [string]$name, $files)) -cne $path) { throw 'Repeated use of the same subreport name changed its output path.' }
    $paths += $path
}
Write-Host 'Subreport filename isolation and collision tests passed.'
