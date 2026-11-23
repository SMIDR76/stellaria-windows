$ErrorActionPreference = 'Continue'
$work = Split-Path -Parent $MyInvocation.MyCommand.Path
$plan = Get-Content (Join-Path $work 'plan.json') -Raw | ConvertFrom-Json
$log = Join-Path $work 'inside.log'
$checks = [System.Collections.Generic.List[object]]::new()

function Write-Log([string] $text) {
    $line = "$(Get-Date -Format 'HH:mm:ss') $text"
    Add-Content -Path $log -Value $line -Encoding utf8
}

function Add-Check([string] $name, [bool] $passed, [string] $detail = '') {
    $checks.Add([ordered]@{ name = $name; passed = $passed; detail = $detail })
    Write-Log "$(if ($passed) { 'PASS' } else { 'FAIL' }) $name $detail"
}

Add-Type @'
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class SandboxWin32 {
    public delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc proc, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int count);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr hwnd, StringBuilder text, int count);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
}
'@
[SandboxWin32]::SetProcessDPIAware() | Out-Null
Add-Type -AssemblyName System.Windows.Forms, System.Drawing

function Get-TopWindows {
    $found = [System.Collections.Generic.List[object]]::new()
    $callback = [SandboxWin32+EnumProc] {
        param($hwnd, $lParam)
        $title = [System.Text.StringBuilder]::new(256)
        $class = [System.Text.StringBuilder]::new(256)
        [SandboxWin32]::GetWindowText($hwnd, $title, 256) | Out-Null
        [SandboxWin32]::GetClassName($hwnd, $class, 256) | Out-Null
        $rect = New-Object SandboxWin32+RECT
        [SandboxWin32]::GetWindowRect($hwnd, [ref] $rect) | Out-Null
        $found.Add([pscustomobject]@{
            Title = $title.ToString(); Class = $class.ToString(); Visible = [SandboxWin32]::IsWindowVisible($hwnd)
            Left = $rect.Left; Top = $rect.Top; Width = $rect.Right - $rect.Left; Height = $rect.Bottom - $rect.Top
        })
        $true
    }
    [SandboxWin32]::EnumWindows($callback, [IntPtr]::Zero) | Out-Null
    $found
}

function Save-Screenshot([string] $name) {
    $bounds = [System.Windows.Forms.SystemInformation]::VirtualScreen
    $bitmap = New-Object System.Drawing.Bitmap $bounds.Width, $bounds.Height
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.CopyFromScreen($bounds.Left, $bounds.Top, 0, 0, $bitmap.Size)
    $bitmap.Save((Join-Path $work $name), [System.Drawing.Imaging.ImageFormat]::Png)
    $graphics.Dispose()
    $bitmap.Dispose()
}

function Install-Setup([string] $file, [string] $label) {
    Write-Log "installing $label from $file"
    $process = Start-Process (Join-Path $work $file) -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=$(Join-Path $work "setup-$label.log")" -PassThru
    if (-not $process.WaitForExit(900000)) {
        Add-Check "setup $label finishes" $false 'still running after 15 minutes'
        return $false
    }
    Add-Check "setup $label finishes" ($process.ExitCode -eq 0) "exit code $($process.ExitCode)"
    return $process.ExitCode -eq 0
}

function Wait-Bar([int] $seconds) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) {
        $bars = Get-TopWindows | Where-Object { $_.Visible -and $_.Title -like 'Zebar - stellaria / bar*' }
        if ($bars) { return $true }
        Start-Sleep -Seconds 2
    }
    return $false
}

function Test-Install([string] $version, [string] $stage) {
    $root = Join-Path $env:USERPROFILE '.stellaria'
    $bin = Join-Path $root 'bin'
    $pack = Join-Path $env:USERPROFILE '.glzr\zebar\stellaria'
    Add-Check "$stage bar appears" (Wait-Bar 180)
    Start-Sleep -Seconds 8

    foreach ($name in 'stellaria-helper', 'stellaria-launcher') {
        $file = Join-Path $bin "$name.exe"
        $actual = if (Test-Path $file) { (Get-Item $file).VersionInfo.ProductVersion } else { 'missing' }
        Add-Check "$stage $name is $version" ($actual -eq $version) $actual
    }
    $packVersion = if (Test-Path "$pack\zpack.json") { (Get-Content "$pack\zpack.json" -Raw | ConvertFrom-Json).version } else { 'missing' }
    Add-Check "$stage widget pack is $version" ($packVersion -eq $version) $packVersion

    foreach ($name in 'stellaria-helper', 'zebar', 'StellariaSwitcher') {
        $running = Get-Process $name -ErrorAction SilentlyContinue
        Add-Check "$stage $name is running" ([bool] $running)
    }

    $windows = Get-TopWindows
    $bars = @($windows | Where-Object { $_.Visible -and $_.Title -like 'Zebar - stellaria / bar*' })
    $screens = [System.Windows.Forms.Screen]::AllScreens.Count
    Add-Check "$stage one Stellaria bar per screen" ($bars.Count -eq $screens) "$($bars.Count) bar(s), $screens screen(s)"

    $foreign = @($windows | Where-Object { $_.Visible -and $_.Title -like 'Zebar - *' -and $_.Title -notlike 'Zebar - stellaria / *' })
    Add-Check "$stage no other Zebar widget" ($foreign.Count -eq 0) (($foreign | ForEach-Object Title) -join ', ')

    $taskbars = @($windows | Where-Object { $_.Class -in 'Shell_TrayWnd', 'Shell_SecondaryTrayWnd' })
    $shown = @($taskbars | Where-Object { $_.Visible -and $_.Height -gt 4 -and $_.Width -gt 4 })
    Add-Check "$stage Windows taskbar is hidden" ($shown.Count -eq 0) "$($shown.Count) of $($taskbars.Count) taskbar window(s) visible"

    $stale = @('.caelestia') | ForEach-Object { Join-Path $env:USERPROFILE $_ } | Where-Object { Test-Path $_ }
    Add-Check "$stage single install folder" ($stale.Count -eq 0) ($stale -join ', ')

    $tasks = @(Get-ScheduledTask | Where-Object TaskName -like 'Stellaria*')
    $wrong = @($tasks | Where-Object { $_.Actions.Execute -notmatch '\\\.stellaria\\|\\\.glzr\\zebar\\stellaria\\|\\Zebar\\zebar\.exe' })
    Add-Check "$stage startup tasks" ($tasks.Count -eq 3 -and $wrong.Count -eq 0) "$($tasks.Count) task(s), $($wrong.Count) pointing elsewhere"

    $settings = Join-Path $env:APPDATA 'zebar\webview-cache\stellaria\EBWebView\Default\Local Storage'
    if ($stage -eq 'upgrade') { Add-Check 'upgrade keeps the theme settings' (Test-Path $settings) }

    $windows | Where-Object Visible | Select-Object Title, Class, Left, Top, Width, Height | ConvertTo-Json -Depth 3 |
        Set-Content (Join-Path $work "windows-$stage.json") -Encoding utf8
    Save-Screenshot "screen-$stage.png"
}

Write-Log "plan: $($plan | ConvertTo-Json -Compress)"
try {
    if ($plan.previous) {
        if (Install-Setup $plan.previous 'previous') {
            Test-Install $plan.previousVersion 'previous'
            $settings = Join-Path $env:APPDATA 'zebar\webview-cache\stellaria\EBWebView\Default\Local Storage'
            Add-Check 'previous version wrote theme settings' (Test-Path $settings)
            $zebarSettings = Join-Path $env:USERPROFILE '.glzr\zebar\settings.json'
            if (Test-Path $zebarSettings) {
                $zebar = Get-Content $zebarSettings -Raw | ConvertFrom-Json
                $zebar.startupConfigs = @([pscustomobject]@{ pack = 'glzr-io.starter'; widget = 'vanilla'; preset = 'default' }) + @($zebar.startupConfigs)
                $zebar | ConvertTo-Json -Depth 6 | Set-Content $zebarSettings -Encoding utf8
                Write-Log 'added the Zebar starter bar to settings.json before the upgrade'
            }
        }
    }
    if (Install-Setup $plan.setup 'current') {
        Test-Install $plan.version $(if ($plan.previous) { 'upgrade' } else { 'fresh' })
    }
} catch {
    Add-Check 'test script ran without error' $false $_.Exception.Message
}

$result = [ordered]@{
    version = $plan.version
    previous = $plan.previousVersion
    windows = [Environment]::OSVersion.Version.ToString()
    passed = -not ($checks | Where-Object { -not $_.passed })
    checks = $checks
}
$result | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $work 'result.json') -Encoding utf8
Write-Log 'done'
if ($plan.close) { Stop-Computer -Force }
