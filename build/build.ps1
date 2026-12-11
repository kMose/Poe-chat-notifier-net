#requires -version 4.0
<#
.SYNOPSIS
  Builds and tests PoE Chat Notifier.

.DESCRIPTION
  Compiles with the in-box .NET Framework C# compiler. No .NET SDK, no NuGet, no restore:
  that is the whole point of the chosen stack. The output is a single .exe that runs on any
  Windows 10/11 machine with nothing installed.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File build\build.ps1
  powershell -ExecutionPolicy Bypass -File build\build.ps1 -Test
#>
param(
    [switch]$Test,
    [switch]$Release,
    [switch]$SkipAssets,
    [switch]$NoRun
)

$ErrorActionPreference = 'Stop'

$repoRoot = (Get-Item -LiteralPath $PSScriptRoot).Parent.FullName
$outDir = Join-Path $repoRoot 'bin'
if (-not (Test-Path $outDir)) { New-Item -ItemType Directory -Path $outDir | Out-Null }

$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = 'C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (-not (Test-Path $csc)) { throw 'csc.exe (.NET Framework compiler) not found; this build needs Windows.' }

$references = @(
    '/r:System.dll'
    '/r:System.Core.dll'
    '/r:System.Drawing.dll'
    '/r:System.Windows.Forms.dll'
)

$common = @('/nologo', '/langversion:5', '/platform:x64', '/warn:4', '/utf8output')
if ($Release) {
    $common += @('/optimize+', '/debug-')
} else {
    $common += @('/optimize-', '/debug:pdbonly')
}

function Invoke-Csc {
    param([string[]]$Sources, [string]$OutFile, [string[]]$Extra)

    $argv = @()
    $argv += $common
    $argv += '/out:' + $OutFile
    $argv += $references
    if ($Extra) { $argv += $Extra }
    $argv += $Sources

    # csc writes warnings to stderr; under PowerShell that alone makes a native call look
    # failed. Judge success by the exit code only.
    $prev = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        & $csc @argv 2>&1 | ForEach-Object { Write-Host $_ }
        return $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $prev
    }
}

# ---------------------------------------------------------------- tests
if ($Test) {
    # The suite asserts a bundled sound ships beside the exe, so make sure it is there.
    # Copy the source asset rather than regenerating it, so a custom sound is preserved and the
    # suite validates the sound that actually ships.
    if (-not $SkipAssets) {
        $soundAsset = Join-Path $repoRoot 'assets\default_sound.wav'
        if (Test-Path $soundAsset) {
            Copy-Item -LiteralPath $soundAsset -Destination (Join-Path $outDir 'default_sound.wav') -Force
        }
        else {
            & (Join-Path $repoRoot 'tools\make-default-sound.ps1') -OutDir $outDir | Out-Null
        }
    }

    $sources = New-Object System.Collections.ArrayList
    foreach ($f in Get-ChildItem (Join-Path $repoRoot 'src') -Filter '*.cs') {
        if ($f.Name -eq 'Program.cs') { continue }   # Program owns Main; tests bring their own
        [void]$sources.Add($f.FullName)
    }
    $testFile = Join-Path $repoRoot 'tests\Tests.cs'
    if (-not (Test-Path $testFile)) { throw "Test file not found: $testFile" }
    [void]$sources.Add($testFile)

    $exe = Join-Path $outDir 'poe-chat-notifier.tests.exe'
    Write-Host "Compiling tests -> bin\$(Split-Path -Leaf $exe)"
    $code = Invoke-Csc -Sources $sources.ToArray() -OutFile $exe -Extra @('/target:exe', '/main:PoeChatNotifier.Tests.TestMain')
    if ($code -ne 0) { throw "test compile failed ($code)" }

    if (-not $NoRun) {
        & $exe
        exit $LASTEXITCODE
    }
    exit 0
}

# ---------------------------------------------------------------- app
$sources = @(Get-ChildItem (Join-Path $repoRoot 'src') -Filter '*.cs' | Sort-Object Name | ForEach-Object { $_.FullName })

$exe = Join-Path $outDir 'poe-chat-notifier.exe'
Write-Host "Compiling -> bin\$(Split-Path -Leaf $exe)"

# Copy or generate assets.
#
# The default sound is a source asset (assets\default_sound.wav) and is COPIED, never
# overwritten: regenerating the built-in chime here would silently discard a custom sound.
# The generator is only a fallback for when the asset is missing.
if (-not $SkipAssets) {
    $icon = Join-Path $repoRoot 'src\app.ico'
    if (-not (Test-Path $icon)) { & (Join-Path $repoRoot 'tools\make-icon.ps1') }

    $soundAsset = Join-Path $repoRoot 'assets\default_sound.wav'
    $soundOut = Join-Path $outDir 'default_sound.wav'
    if (Test-Path $soundAsset) {
        Copy-Item -LiteralPath $soundAsset -Destination $soundOut -Force
        Write-Host ("default_sound.wav: copied from assets\ ({0:N0} bytes)" -f (Get-Item $soundOut).Length)
    }
    else {
        Write-Warning "assets\default_sound.wav not found; regenerating the built-in chime."
        & (Join-Path $repoRoot 'tools\make-default-sound.ps1') -OutDir $outDir | Out-Null
    }
}

$extra = @('/target:winexe', '/main:PoeChatNotifier.Program')
$icon = Join-Path $repoRoot 'src\app.ico'
if (Test-Path $icon) { $extra += '/win32icon:' + $icon }
$extra += '/win32manifest:' + (Join-Path $repoRoot 'src\app.manifest')

$code = Invoke-Csc -Sources $sources -OutFile $exe -Extra $extra
if ($code -ne 0) { throw "compile failed ($code)" }

$size = (Get-Item $exe).Length
Write-Host ("Built bin\poe-chat-notifier.exe ({0:N0} KB)" -f ($size / 1KB))
