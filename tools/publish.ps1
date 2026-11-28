# Builds the self-contained release folder and zip for RigSight (win-x64).
# ASCII only on purpose: Windows PowerShell 5.1 reads BOM-less files as the ANSI code page.
# Usage: powershell -ExecutionPolicy Bypass -File tools\publish.ps1 [-Version 0.1.0]
param([string]$Version = "")

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

if (-not $Version) {
    $props = [IO.File]::ReadAllText((Join-Path $root "Directory.Build.props"))
    $m = [regex]::Match($props, "<Version>([^<]+)</Version>")
    if (-not $m.Success) { throw "Version was not found in Directory.Build.props" }
    $Version = $m.Groups[1].Value
}

$name = "RigSight-v$Version-win-x64"
$publish = Join-Path $root "publish"
$out = Join-Path $publish $name
$zip = Join-Path $publish "$name.zip"

if (Test-Path -LiteralPath $out) { Remove-Item -LiteralPath $out -Recurse -Force }
if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip -Force }
New-Item -ItemType Directory -Force -Path $publish | Out-Null

& dotnet publish (Join-Path $root "src\RigSight.App\RigSight.App.csproj") -c Release -r win-x64 --self-contained true -o $out
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

foreach ($file in @("LICENSE", "THIRD-PARTY-NOTICES.md", "README.md", "README.en.md", "CHANGELOG.md")) {
    Copy-Item -LiteralPath (Join-Path $root $file) -Destination $out
}
Copy-Item -LiteralPath (Join-Path $root "licenses") -Destination (Join-Path $out "licenses") -Recurse

# Debug symbols are not needed by users.
Get-ChildItem -LiteralPath $out -Filter *.pdb -Recurse | Remove-Item -Force

# Compress-Archive and ZipFile.CreateFromDirectory on Windows PowerShell 5.1 both write backslash
# separators, so add each file with an explicit forward-slash entry name and check the result.
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$base = (Get-Item -LiteralPath $out).FullName.TrimEnd('\') + '\'
$zipStream = [IO.File]::Open($zip, [IO.FileMode]::Create)
$writer = New-Object IO.Compression.ZipArchive($zipStream, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($file in Get-ChildItem -LiteralPath $out -Recurse -File) {
        $rel = $file.FullName.Substring($base.Length).Replace('\', '/')
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($writer, $file.FullName, "$name/$rel", [IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
}
finally {
    $writer.Dispose()
    $zipStream.Dispose()
}

$archive = [IO.Compression.ZipFile]::OpenRead($zip)
try {
    $bad = @($archive.Entries | Where-Object { $_.FullName.Contains("\") })
    if ($bad.Count -gt 0) { throw "zip contains backslash separators: $($bad[0].FullName)" }
    $names = @($archive.Entries | ForEach-Object { $_.FullName })
    foreach ($need in @("RigSight.exe", "LICENSE", "THIRD-PARTY-NOTICES.md", "README.md")) {
        if ($names -notcontains "$name/$need") { throw "zip is missing $need" }
    }
    if (-not ($names | Where-Object { $_.StartsWith("$name/licenses/") })) { throw "zip is missing licenses/" }
    # Native DLLs from the TraceEvent package are not MIT and must not be shipped.
    $banned = @($names | Where-Object { $_ -match '(?i)/(msdia140|KernelTraceControl)\.dll$' })
    if ($banned.Count -gt 0) { throw "zip contains a DLL that must not be shipped: $($banned[0])" }
}
finally {
    $archive.Dispose()
}

$hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText("$zip.sha256", "$hash  $name.zip`n", (New-Object Text.ASCIIEncoding))

Write-Host "folder: $out"
Write-Host "zip:    $zip"
Write-Host "sha256: $hash"
