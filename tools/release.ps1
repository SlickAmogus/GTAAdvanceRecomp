# Packs a public build: build\GTAAdvance-win64.zip, with the launcher and
# WITHOUT the ROM or the BIOS (players choose their own in the launcher).
#
#   .\tools\release.ps1 -Tag v0.1.0                 pack only
#   .\tools\release.ps1 -Tag v0.1.0 -Publish        pack and create a GitHub prerelease
#   .\tools\release.ps1 -Tag v0.1.0 -EditNotes      only rewrite that release's page text
#
# Release notes: write release-notes\<tag>.md (what changed, as a list) before
# publishing. The page is "What's new" from that file followed by
# release-notes\HOW_TO_PLAY.md, which every release carries.
#
# Build the game first (.\build.ps1 -RealBios). The launcher finds updates by
# looking for the newest release with a GTAAdvance-win64.zip asset; version.txt
# in the zip names the build it holds.
param(
    [Parameter(Mandatory)][string]$Tag,
    [switch]$Publish,
    [switch]$EditNotes
)
$ErrorActionPreference = 'Stop'
$root  = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$build = Join-Path $root 'build'
$repo  = 'SlickAmogus/GTAAdvanceRecomp'

# The release page: what changed, then how to play.
function Get-NotesFile {
    $changes = Join-Path $root "release-notes\$Tag.md"
    $howTo   = Join-Path $root 'release-notes\HOW_TO_PLAY.md'
    if (-not (Test-Path -LiteralPath $changes)) { throw "write the release notes first: missing $changes" }
    $body = "## What's new in $Tag`n`n" + (Get-Content -LiteralPath $changes -Raw).Trim() + "`n`n" +
            (Get-Content -LiteralPath $howTo -Raw).Trim() + "`n"
    $out = Join-Path $build "release-notes-$Tag.md"
    [IO.File]::WriteAllText($out, $body, (New-Object Text.UTF8Encoding $false))
    return $out
}

if ($EditNotes) {
    gh release edit $Tag --repo $repo --notes-file (Get-NotesFile)
    if ($LASTEXITCODE) { throw 'gh release edit failed' }
    Write-Host "Updated the notes of $Tag"
    return
}
if ($Publish) { $notesFile = Get-NotesFile }   # before packing: no release without notes
$exe   = Join-Path $build 'GTAAdvanceRecomp.exe'
if (-not (Test-Path $exe)) { throw "build the game first: missing $exe" }
if ((Get-Item $exe).LastWriteTime -lt (Get-Item (Join-Path $root 'src\main.cpp')).LastWriteTime) {
    Write-Warning 'GTAAdvanceRecomp.exe is older than src\main.cpp: is the build current?'
}

# The launcher (.NET Framework 4.8, part of Windows 10 and 11).
$launcherOut = Join-Path $build 'launcher'
dotnet build (Join-Path $root 'launcher\GTAAdvanceLauncher.csproj') -c Release -o $launcherOut --nologo -v q
if ($LASTEXITCODE) { throw 'launcher build failed' }

$stage = Join-Path $build 'release\GTAAdvance'
if (Test-Path (Join-Path $build 'release')) { Remove-Item -Recurse -Force (Join-Path $build 'release') }
New-Item -ItemType Directory -Force $stage | Out-Null

Copy-Item -LiteralPath $exe $stage
Get-ChildItem -LiteralPath $build -Filter *.dll | Copy-Item -Destination $stage
Copy-Item -LiteralPath (Join-Path $build 'assets') $stage -Recurse
Copy-Item -LiteralPath (Join-Path $launcherOut 'GTAAdvanceLauncher.exe') $stage
Copy-Item -LiteralPath (Join-Path $launcherOut 'GTAAdvanceLauncher.exe.config') $stage

# game.toml naming the files the launcher puts beside it.
$toml = Get-Content -LiteralPath (Join-Path $root 'game.toml') -Raw
$toml = [regex]::Replace($toml, '(?m)^path\s*=\s*".*\.gba"\s*$', 'path = "GTAAdvance.gba"')
$toml = [regex]::Replace($toml, '(?m)^path\s*=\s*".*gba_bios\.bin"\s*$', 'path = "gba_bios.bin"')
if ($toml -notmatch 'path = "GTAAdvance\.gba"' -or $toml -notmatch 'path = "gba_bios\.bin"') {
    throw 'could not rewrite the ROM/BIOS paths in game.toml'
}
$utf8 = New-Object Text.UTF8Encoding $false
[IO.File]::WriteAllText((Join-Path $stage 'game.toml'), $toml, $utf8)
[IO.File]::WriteAllText((Join-Path $stage 'version.txt'), "$Tag`n", $utf8)
Copy-Item -LiteralPath (Join-Path $root 'launcher\README.txt') (Join-Path $stage 'README.txt')

# Nothing owned may go out.
$owned = Get-ChildItem -LiteralPath $stage -Recurse -File |
    Where-Object { $_.Extension -in '.gba', '.bin', '.sav', '.state' -or $_.Name -in 'rom.cfg', 'bios.cfg' }
if ($owned) { throw "refusing to pack owned files: $($owned.FullName -join ', ')" }
$bios = Join-Path $root '..\gbarecomp\bios\gba_bios.bin'
if (-not (Test-Path $bios)) { $bios = Join-Path $root '..\..\DukeAdvance\gbarecomp\bios\gba_bios.bin' }
$romFile = Join-Path $root '..\Grand Theft Auto Advance (USA).gba'
foreach ($f in Get-ChildItem -LiteralPath $stage -Recurse -File) {
    foreach ($o in $bios, $romFile) {
        if ((Test-Path -LiteralPath $o) -and $f.Length -eq (Get-Item -LiteralPath $o).Length -and
            (Get-FileHash $f.FullName).Hash -eq (Get-FileHash -LiteralPath $o).Hash) { throw "refusing to pack $($f.FullName): it is $o" }
    }
}

$zip = Join-Path $build 'GTAAdvance-win64.zip'
if (Test-Path $zip) { Remove-Item -Force $zip }
# Entries named with '/' by hand: Compress-Archive and ZipFile.CreateFromDirectory
# both write '\' under Windows PowerShell 5.1, which other unzip tools mangle.
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$base = Split-Path -Parent $stage
$archive = [IO.Compression.ZipFile]::Open($zip, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($f in Get-ChildItem -LiteralPath $stage -Recurse -File) {
        $name = $f.FullName.Substring($base.Length + 1).Replace('\', '/')
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $f.FullName, $name, [IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
} finally { $archive.Dispose() }
Write-Host ("Packed {0} ({1:N1} MB)" -f $zip, ((Get-Item $zip).Length / 1MB))

if ($Publish) {
    $ghArgs = @('release', 'create', $Tag, $zip, '--repo', $repo, '--prerelease',
              '--title', "GTA Advance Online $Tag", '--target', (git -C $root rev-parse HEAD),
              '--notes-file', $notesFile)
    gh @ghArgs
    if ($LASTEXITCODE) { throw 'gh release create failed' }
}
