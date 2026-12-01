# update.ps1 - the clankforth in this folder brought to the latest release (a release's zip has this script, and
# update.cmd to run it, at its top):
#
#   update.cmd              the latest release
#   update.cmd -Check       whether there is a newer one - nothing changed
#   update.cmd v0.10.7      that release (an older one too)
#
# The zip is checked against the release's SHA256SUMS, then its files put in place. Only the release's files are
# touched - those its MANIFEST lists; one the last release had and this one hasn't is deleted - so a project kept in
# this folder stays. What changed since the version that was here is written to UPDATE-NOTES.md (CHANGELOG.md's
# sections): read it, or have your tools read it, for what a project built on clankforth must change. clankforth.exe
# can't be replaced while it runs: stop it first. $env:CLANKFORTH_REPO names another repository (owner/name);
# $env:GITHUB_TOKEN, if set, is sent to GitHub's API.
param([Parameter(Position = 0)][string]$Version = "", [switch]$Check)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"   # (Windows PowerShell's progress bar makes a download many times slower)
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

$here = $PSScriptRoot
$repo = if ($env:CLANKFORTH_REPO) { $env:CLANKFORTH_REPO } else { "ArnautDaniel/ClankForth" }
$platform = "windows-x86_64"
$exe = Join-Path $here "clankforth.exe"
$updaters = @("update.sh", "update.ps1", "update.cmd")   # (never deleted: going back to a release before them)

function Fail([string]$why) {
    Write-Host "update: $why" -ForegroundColor Red
    exit 1
}

# CHANGELOG.md's sections after version $old: its newest first
function NotesSince([string]$path, [string]$old) {
    $on = $false
    foreach ($line in Get-Content $path) {
        if ($line -match '^## (\S+)') {
            if ($Matches[1] -eq $old) { break }
            $on = $Matches[1] -ne "Unreleased"
            if (-not $on) { continue }
        }
        if ($on) { $line }
    }
}

function MinorOf([string]$v) { ($v -split '\.')[0..1] -join '.' }

# the version in this folder: its VERSION file's (CHANGELOG.md's newest section, for a release before it had one)
$have = ""
$versionFile = Join-Path $here "VERSION"
$changelog = Join-Path $here "CHANGELOG.md"
if (Test-Path $versionFile) {
    $have = (Get-Content $versionFile | Select-Object -First 1).Trim()
}
elseif (Test-Path $changelog) {
    $top = Get-Content $changelog | Where-Object { $_ -match '^## (\d[\d.]*) ' } | Select-Object -First 1
    if ($top -match '^## (\d[\d.]*) ') { $have = $Matches[1] }
}
$want = $Version
if (-not $want) {
    $headers = @{}   # (GitHub's API: 60 asks an hour from an address without a token)
    if ($env:GITHUB_TOKEN) { $headers["Authorization"] = "Bearer $env:GITHUB_TOKEN" }
    $want = (Invoke-RestMethod -UseBasicParsing -Headers $headers "https://api.github.com/repos/$repo/releases/latest").tag_name
    if (-not $want) { Fail "no latest release found at github.com/$repo" }
}
if ($want -notmatch '^v\d') { Fail "what is `"$want`"? (-Check, or a release's tag: v0.10.7)" }
$new = $want.Substring(1)
$was = if ($have) { $have } else { "(none here)" }
if ($new -eq $have) { Write-Host "clankforth ${have}: up to date"; exit 0 }
if (-not $Version -and $have -and [version]$new -lt [version]$have) {   # (a build newer than any release)
    Write-Host "clankforth ${have}: newer than the latest release ($new)"; exit 0
}
if ($Check) { Write-Host "clankforth $was -> ${new}: run update.cmd to update"; exit 0 }

if (Test-Path $exe) {   # (in use: nothing changed rather than half of it)
    try { [IO.File]::Open($exe, 'Open', 'ReadWrite', 'None').Close() }
    catch { Fail "clankforth.exe is running - stop it, then update" }
}

$tmp = Join-Path $here (".update." + [IO.Path]::GetRandomFileName())
New-Item -ItemType Directory $tmp | Out-Null
try {
    $name = "clankforth-$new-$platform"
    $base = "https://github.com/$repo/releases/download/$want"
    Write-Host "clankforth $was -> ${new}: downloading $name.zip"
    $zip = Join-Path $tmp "$name.zip"
    $sums = Join-Path $tmp "SHA256SUMS"
    try { Invoke-WebRequest -UseBasicParsing "$base/$name.zip" -OutFile $zip } catch { Fail "no $name.zip in release $want" }
    try { Invoke-WebRequest -UseBasicParsing "$base/SHA256SUMS" -OutFile $sums } catch { Fail "no SHA256SUMS in release $want" }
    $line = Get-Content $sums | Where-Object { $_ -match "^([0-9a-f]{64})  $([regex]::Escape("$name.zip"))$" } | Select-Object -First 1
    if (-not $line) { Fail "SHA256SUMS doesn't name $name.zip" }
    $sum = $line.Substring(0, 64)
    # (.NET's own SHA-256 and unzip: no module of PowerShell's needed for either)
    $stream = [IO.File]::OpenRead($zip)
    try { $hash = -join ([Security.Cryptography.SHA256]::Create().ComputeHash($stream) | ForEach-Object { $_.ToString("x2") }) }
    finally { $stream.Close() }
    if ($hash -ne $sum) { Fail "$name.zip isn't the release's (its SHA-256 differs)" }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory($zip, (Join-Path $tmp "x"))
    $src = Join-Path $tmp "x\$name"
    if (-not (Test-Path (Join-Path $src "clankforth.exe"))) { Fail "$name.zip has no $name\clankforth.exe" }

    $newList = Join-Path $src "MANIFEST"
    if (-not (Test-Path $newList)) {   # (a release before MANIFEST: its files, whatever they are)
        $files = Get-ChildItem -Recurse -File $src | ForEach-Object { $_.FullName.Substring($src.Length + 1) -replace '\\', '/' }
        @($files) + "MANIFEST" | Set-Content $newList
    }
    $newFiles = @(Get-Content $newList)
    $oldList = Join-Path $here "MANIFEST"
    if (Test-Path $oldList) {
        foreach ($gone in Get-Content $oldList) {
            if ($newFiles -notcontains $gone -and $updaters -notcontains $gone) {
                Remove-Item -Force -ErrorAction SilentlyContinue (Join-Path $here $gone)
            }
        }
    }
    foreach ($f in $newFiles) {
        $to = Join-Path $here $f
        New-Item -ItemType Directory -Force (Split-Path $to) | Out-Null
        Copy-Item -Force (Join-Path $src $f) $to
    }
}
finally {
    Remove-Item -Recurse -Force -ErrorAction SilentlyContinue $tmp
}

if (-not $have) {
    Write-Host "clankforth $new installed"
}
elseif ([version]$new -lt [version]$have) {
    Write-Host "clankforth $have -> ${new}: back to an older release (no notes written)"
}
else {
    $minorMoved = (MinorOf $have) -ne (MinorOf $new)
    $head = @("# clankforth $have -> $new", "")
    if ($minorMoved) {
        $head += "**The minor version moved ($(MinorOf $have) -> $(MinorOf $new)): a program built on clankforth may need"
        $head += "changes.** Each entry below says what; docs/hosts.md says how, for a program that embeds it."
    }
    else {
        $head += "A patch release: nothing a program built on clankforth must change."
    }
    $head += @("", "What changed since $have (CHANGELOG.md's sections):", "")
    @($head) + @(NotesSince (Join-Path $here "CHANGELOG.md") $have) | Set-Content (Join-Path $here "UPDATE-NOTES.md")
    Write-Host "clankforth $have -> ${new}: done - what changed is in UPDATE-NOTES.md"
    if ($minorMoved) { Write-Host "the minor version moved: read UPDATE-NOTES.md before running a program on it" }
}
