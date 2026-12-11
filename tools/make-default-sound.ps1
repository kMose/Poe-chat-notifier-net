# Generates the FALLBACK default notification sound: default_sound.wav.
#
# The shipped default sound is the source asset assets\default_sound.wav, which build.ps1 copies
# into bin\. This script only runs when that asset is missing, so that the app never ships without
# a default sound. It produces a short two-note rising chime (E6 -> B6), 44.1 kHz mono, peak
# normalised to -4.6 dB.
param(
    [string]$OutDir
)

$ErrorActionPreference = 'Stop'

$repoRoot = (Get-Item -LiteralPath $PSScriptRoot).Parent.FullName
if (-not $OutDir) { $OutDir = Join-Path $repoRoot 'bin' }

$rate = 44100
$note1 = 1318.51    # E6
$note2 = 1975.53    # B6
$dur1 = 0.17
$dur2 = 0.20
$fade = 0.012       # short ramps to avoid clicks
$peakDb = -4.6

$n1 = [int]($rate * $dur1)
$n2 = [int]($rate * $dur2)
$total = $n1 + $n2
$samples = New-Object 'double[]' $total
$twoPi = 2.0 * [Math]::PI
$fadeN = [int]($fade * $rate)

function Add-Note {
    param($Buf, [int]$Offset, [int]$Count, [double]$Freq, [double]$Gain)

    $phase = 0.0
    $seconds = $Count / $rate
    for ($i = 0; $i -lt $Count; $i++) {
        $t = $i / $rate
        # Exponential decay: a chime, not a beep.
        $env = [Math]::Exp(-5.0 * $t / $seconds)
        if ($i -lt $fadeN) { $env = $env * ($i / $fadeN) }
        $remain = $Count - $i
        if ($remain -lt $fadeN) { $env = $env * ($remain / $fadeN) }

        $phase += $twoPi * $Freq / $rate
        # Fundamental plus a quiet octave gives the "bell" character.
        $v = ([Math]::Sin($phase) * 0.8) + ([Math]::Sin(2.0 * $phase) * 0.2)
        $Buf[$Offset + $i] = $Buf[$Offset + $i] + ($v * $env * $Gain)
    }
}

Add-Note -Buf $samples -Offset 0 -Count $n1 -Freq $note1 -Gain 1.0
Add-Note -Buf $samples -Offset $n1 -Count $n2 -Freq $note2 -Gain 0.85

# Normalise to the requested peak.
$max = 0.0
foreach ($s in $samples) {
    $a = [Math]::Abs($s)
    if ($a -gt $max) { $max = $a }
}
$target = [Math]::Pow(10.0, $peakDb / 20.0)
$scale = 1.0
if ($max -gt 0) { $scale = $target / $max }

$pcm = New-Object 'byte[]' ($total * 2)
for ($i = 0; $i -lt $total; $i++) {
    $v = [int][Math]::Round($samples[$i] * $scale * 32767.0)
    if ($v -gt 32767) { $v = 32767 }
    if ($v -lt -32768) { $v = -32768 }
    if ($v -lt 0) { $v = $v + 65536 }
    $pcm[$i * 2] = [byte]($v -band 0xFF)
    $pcm[$i * 2 + 1] = [byte](($v -shr 8) -band 0xFF)
}

if (-not (Test-Path $OutDir)) { New-Item -ItemType Directory -Path $OutDir | Out-Null }
$path = Join-Path $OutDir 'default_sound.wav'

$fs = [System.IO.File]::Create($path)
$bw = New-Object System.IO.BinaryWriter -ArgumentList $fs
try {
    $dataLen = $pcm.Length
    $bw.Write([char[]]'RIFF')
    $bw.Write([int](36 + $dataLen))
    $bw.Write([char[]]'WAVE')
    $bw.Write([char[]]'fmt ')
    $bw.Write([int]16)
    $bw.Write([int16]1)              # PCM
    $bw.Write([int16]1)              # mono
    $bw.Write([int]$rate)
    $bw.Write([int]($rate * 2))
    $bw.Write([int16]2)              # block align
    $bw.Write([int16]16)             # bits
    $bw.Write([char[]]'data')
    $bw.Write([int]$dataLen)
    $bw.Write($pcm)
}
finally {
    $bw.Dispose()
    $fs.Dispose()
}

Write-Host ("default_sound.wav: {0:N0} bytes, {1:N2}s, peak {2} dB" -f (Get-Item $path).Length, ($total / $rate), $peakDb)
