using System.Diagnostics;
using Stellaria.Helper.Hosting;
using Stellaria.Helper.Interop;
using Stellaria.Helper.Setup;

namespace Stellaria.Helper.Desktop;

internal sealed class ZebarSentinel(Log log)
{
    public static readonly TimeSpan RestartDelay = TimeSpan.FromSeconds(4);
    public static readonly TimeSpan OwnRestartWindow = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan BurstWindow = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan FirstStartLimit = TimeSpan.FromSeconds(60);
    public const int BurstLimit = 3;

    private readonly Lock _gate = new();
    private readonly List<DateTimeOffset> _restarts = [];
    private Process? _watched;
    private string? _imagePath;
    private bool _seen;
    private bool _givenUp;

    public static bool ShouldRestart(int exitCode, DateTimeOffset exitedAt, DateTimeOffset lastWatchdogRestart, IReadOnlyList<DateTimeOffset> restarts) =>
        exitCode != 0
        && exitedAt - lastWatchdogRestart >= OwnRestartWindow
        && restarts.Count(at => exitedAt - at < BurstWindow) < BurstLimit;

    public static bool ShouldStartFirst(bool seen, DateTimeOffset now, DateTimeOffset helperStartedAt) =>
        !seen && now - helperStartedAt >= FirstStartLimit;

    public void Check(DateTimeOffset now, DateTimeOffset helperStartedAt)
    {
        lock (_gate)
        {
            if (_watched is not null || _givenUp)
            {
                return;
            }

            var zebar = Process.GetProcessesByName("zebar");
            if (zebar.Length == 0)
            {
                if (ShouldStartFirst(_seen, now, helperStartedAt))
                {
                    _seen = true;
                    log.Warning("sentinel", "Zebar has not started since logon, starting it.");
                    Start();
                }

                return;
            }

            foreach (var other in zebar.Skip(1))
            {
                other.Dispose();
            }

            Watch(zebar[0]);
        }
    }

    private void Watch(Process process)
    {
        try
        {
            _imagePath = process.MainModule?.FileName ?? _imagePath;
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            _imagePath ??= ZebarLocator.Find();
        }

        try
        {
            process.EnableRaisingEvents = true;
            process.Exited += (_, _) => OnExited(process);
            _watched = process;
            _seen = true;
            if (process.HasExited)
            {
                OnExited(process);
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            process.Dispose();
        }
    }

    private void OnExited(Process process)
    {
        int exitCode;
        lock (_gate)
        {
            if (!ReferenceEquals(_watched, process))
            {
                return;
            }

            _watched = null;
            try
            {
                exitCode = process.ExitCode;
            }
            catch (InvalidOperationException)
            {
                exitCode = -1;
            }
            finally
            {
                process.Dispose();
            }
        }

        var now = DateTimeOffset.UtcNow;
        if (exitCode == 0)
        {
            log.Info("sentinel", "Zebar was closed normally; it is not restarted.");
            return;
        }

        lock (_gate)
        {
            if (!ShouldRestart(exitCode, now, ZebarWatchdog.LastRestart, _restarts))
            {
                if (now - ZebarWatchdog.LastRestart >= OwnRestartWindow)
                {
                    _givenUp = true;
                    log.Error("sentinel", $"Zebar stopped with code 0x{exitCode:X8} and has crashed {BurstLimit} times in {BurstWindow.TotalMinutes:F0} minutes; it is no longer restarted. Use Unblock the display in the app.");
                }

                return;
            }

            _restarts.Add(now);
            _restarts.RemoveAll(at => now - at >= BurstWindow);
        }

        log.Warning("sentinel", $"Zebar stopped unexpectedly with code 0x{exitCode:X8}, restarting it.");
        Thread.Sleep(RestartDelay);
        lock (_gate)
        {
            if (Process.GetProcessesByName("zebar") is { Length: > 0 } running)
            {
                foreach (var item in running)
                {
                    item.Dispose();
                }

                log.Info("sentinel", "Zebar is already running again.");
                return;
            }

            ZebarWatchdog.ReleaseWorkAreas();
            Start();
        }
    }

    private void Start()
    {
        try
        {
            if (ScheduledTasks.Exists(ScheduledTasks.ZebarTask))
            {
                ScheduledTasks.Start(ScheduledTasks.ZebarTask);
                return;
            }
        }
        catch (InvalidOperationException exception)
        {
            log.Warning("sentinel", exception.Message);
        }

        if ((_imagePath ?? ZebarLocator.Find()) is not { } path || !ShellExecute.Open(path))
        {
            log.Error("sentinel", "Zebar could not be started again.");
        }
    }
}
