[CmdletBinding()]
param(
    [string] $Setup,
    [ValidateSet('Fresh', 'Upgrade', 'Both')]
    [string] $Mode = 'Both',
    [string] $Previous,
    [int] $TimeoutMinutes = 25,
    [switch] $KeepOpen
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$sandbox = Join-Path $env:SystemRoot 'System32\WindowsSandbox.exe'
if (-not (Test-Path $sandbox)) {
    throw 'Windows Sandbox is not enabled. Turn on "Windows Sandbox" in Windows Features (optionalfeatures.exe), restart, then run this again.'
}
if (Get-Process WindowsSandbox, WindowsSandboxClient, WindowsSandboxRemoteSession -ErrorAction SilentlyContinue) {
    throw 'Windows Sandbox is already running. Close it first: only one sandbox can run at a time.'
}

if (-not $Setup) {
    $Setup = Get-ChildItem (Join-Path $root 'artifacts') -Filter 'StellariaSetup-*.exe' -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1 -ExpandProperty FullName
}
if (-not $Setup -or -not (Test-Path $Setup)) { throw 'No setup found. Build one with scripts\build-release.ps1 or pass -Setup.' }
$Setup = (Resolve-Path $Setup).Path
$version = (Get-Item $Setup).VersionInfo.ProductVersion
if (-not $version) { $version = [regex]::Match((Split-Path -Leaf $Setup), '\d+\.\d+\.\d+(-[\w.]+)?').Value }

function Get-PreviousSetup([string] $folder) {
    if ($Previous) { return (Resolve-Path $Previous).Path }
    $tags = gh release list --repo SMIDR76/stellaria-windows --exclude-pre-releases --exclude-drafts --limit 10 --json tagName --jq '.[].tagName'
    $tag = $tags | Where-Object { $_.TrimStart('v') -ne $version } | Select-Object -First 1
    if (-not $tag) { throw 'No previous release found on GitHub. Pass -Previous with an older setup.' }
    gh release download $tag --repo SMIDR76/stellaria-windows --pattern 'StellariaSetup-*.exe' --dir $folder --clobber | Out-Null
    return (Get-ChildItem $folder -Filter "StellariaSetup-$($tag.TrimStart('v')).exe" | Select-Object -First 1).FullName
}

function Invoke-Run([string] $kind) {
    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $work = Join-Path $root "artifacts\sandbox\$stamp-$($kind.ToLower())"
    New-Item -ItemType Directory -Force $work | Out-Null
    Copy-Item $Setup (Join-Path $work 'current.exe')
    Copy-Item (Join-Path $PSScriptRoot 'sandbox\inside.ps1') $work
    $plan = [ordered]@{ setup = 'current.exe'; version = $version; previous = $null; previousVersion = $null; close = -not $KeepOpen }
    if ($kind -eq 'Upgrade') {
        $old = Get-PreviousSetup (Join-Path $root 'artifacts\sandbox\previous')
        Copy-Item $old (Join-Path $work 'previous.exe')
        $plan.previous = 'previous.exe'
        $plan.previousVersion = (Get-Item $old).VersionInfo.ProductVersion
        if (-not $plan.previousVersion) { $plan.previousVersion = [regex]::Match((Split-Path -Leaf $old), '\d+\.\d+\.\d+').Value }
    }
    $plan | ConvertTo-Json | Set-Content (Join-Path $work 'plan.json') -Encoding utf8

    $inside = 'C:\Users\WDAGUtilityAccount\Desktop\stellaria-test'
    $config = @"
<Configuration>
  <Networking>Enable</Networking>
  <MemoryInMB>6144</MemoryInMB>
  <MappedFolders>
    <MappedFolder>
      <HostFolder>$work</HostFolder>
      <SandboxFolder>$inside</SandboxFolder>
      <ReadOnly>false</ReadOnly>
    </MappedFolder>
  </MappedFolders>
  <LogonCommand>
    <Command>powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$inside\inside.ps1"</Command>
  </LogonCommand>
</Configuration>
"@
    $wsb = Join-Path $work 'stellaria.wsb'
    Set-Content $wsb $config -Encoding utf8
    Write-Host "[$kind] $version$(if ($plan.previousVersion) { " over $($plan.previousVersion)" }) in $work"
    Start-Process $sandbox -ArgumentList "`"$wsb`""

    $result = Join-Path $work 'result.json'
    $deadline = (Get-Date).AddMinutes($TimeoutMinutes)
    while (-not (Test-Path $result) -and (Get-Date) -lt $deadline) { Start-Sleep -Seconds 5 }
    if (-not (Test-Path $result)) {
        Write-Host "[$kind] no result after $TimeoutMinutes minutes, see $work\inside.log" -ForegroundColor Red
        return $false
    }
    Start-Sleep -Seconds 2
    $report = Get-Content $result -Raw | ConvertFrom-Json
    foreach ($check in $report.checks) {
        $color = if ($check.passed) { 'Green' } else { 'Red' }
        Write-Host ("  {0} {1} {2}" -f $(if ($check.passed) { 'PASS' } else { 'FAIL' }), $check.name, $check.detail) -ForegroundColor $color
    }
    if (-not $KeepOpen) {
        $closeBy = (Get-Date).AddMinutes(2)
        while ((Get-Process WindowsSandboxRemoteSession, WindowsSandboxClient -ErrorAction SilentlyContinue) -and (Get-Date) -lt $closeBy) { Start-Sleep -Seconds 3 }
    }
    return [bool] $report.passed
}

$runs = switch ($Mode) { 'Both' { 'Fresh', 'Upgrade' } default { $Mode } }
if ($KeepOpen -and $runs.Count -gt 1) { throw '-KeepOpen needs a single -Mode: only one sandbox can run at a time.' }
$failed = 0
foreach ($run in $runs) {
    if (-not (Invoke-Run $run)) { $failed++ }
}
if ($failed) {
    Write-Host "$failed run(s) failed. Screenshots, window lists and setup logs are in artifacts\sandbox." -ForegroundColor Red
    exit 1
}
Write-Host 'Every sandbox check passed.' -ForegroundColor Green
