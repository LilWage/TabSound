# Runs the checks that start the real program, one after the other. Used on GitHub; also works by hand.
$ErrorActionPreference = 'Stop'
$src = $PSScriptRoot
$work = Join-Path ([IO.Path]::GetTempPath()) ("PartySoundboard check " + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $work | Out-Null

# a copy of the source, built as another version or for the update check
function Build($name, $version, $define) {
    $dir = Join-Path $work $name
    Copy-Item $src $dir -Recurse
    if ($version) { Set-Content (Join-Path $dir 'version.txt') $version }
    $bat = Join-Path $dir 'build.bat'
    # the version is the one given here, also when this runs for a release's tag
    $text = (Get-Content $bat) | Where-Object { $_ -notmatch 'GITHUB_REF_TYPE' }
    if ($define) { $text = $text -replace '/optimize ', "/optimize /define:$define " }
    Set-Content $bat $text
    cmd /c "`"$bat`" < nul" | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "$name wasn't built" }
    Join-Path $dir 'PartySoundboard.exe'
}

$plain = Build 'plain' $null $null
$before = Build 'before' 'v1.0' 'UPDATETEST'
$after = Build 'after' 'v9.9' 'UPDATETEST'

# the checks themselves, without running them all here
$bat = Join-Path $work 'plain\test.bat'
Set-Content $bat ((Get-Content $bat) | Where-Object { $_ -notmatch 'Tests\.exe" %\*' -and $_ -notmatch '^pause' })
cmd /c "`"$bat`" < nul" | Out-Host
$tests = Join-Path $work 'plain\Tests.exe'
if (-not (Test-Path $tests)) { throw "the checks weren't built" }

$failed = $false
function Check($name, $data, $arguments) {
    New-Item -ItemType Directory -Force $data | Out-Null
    $env:PARTYSOUNDBOARD_DATA = $data
    $report = Join-Path $work "$name.txt"
    $quoted = ($arguments + $report) | ForEach-Object { '"' + $_ + '"' }
    $p = Start-Process $tests -ArgumentList (@($name) + $quoted) -PassThru -NoNewWindow
    if (-not $p.WaitForExit(180000)) { $p.Kill(); Write-Host "$name took too long"; $script:failed = $true }
    if (Test-Path $report) { Write-Host "== $name"; Get-Content $report | Out-Host } else { Write-Host "$name left no report"; $script:failed = $true }
    if ($p.HasExited -and $p.ExitCode -ne 0) { $script:failed = $true }
}

Check 'window' (Join-Path $work 'window data') @($plain)

$dir = Join-Path $work 'rename'
New-Item -ItemType Directory $dir | Out-Null
Copy-Item $plain (Join-Path $dir 'TabSound.exe')
Check 'rename' $dir @($dir)

$dir = Join-Path $work 'update'
New-Item -ItemType Directory $dir | Out-Null
Copy-Item $before (Join-Path $dir 'PartySoundboard.exe')
$pack = Join-Path $work 'pack\PartySoundboard'
New-Item -ItemType Directory $pack | Out-Null
Copy-Item $after $pack
$zip = Join-Path $work 'new.zip'
Compress-Archive $pack $zip
Check 'update' (Join-Path $work 'update data') @((Join-Path $dir 'PartySoundboard.exe'), $zip)

if ($failed) { exit 1 }
