using System.Diagnostics;
using Stellaria.Helper.Desktop;
using Stellaria.Helper.Hosting;
using Stellaria.Helper.Interop;
using Stellaria.Helper.Modules;
using Microsoft.Win32;

namespace Stellaria.Helper.Setup;

internal sealed class SetupCommands(AppPaths paths, HelperState state, Log log)
{
    public const string SwitcherProcess = "StellariaSwitcher";
    public const string ZebarProcess = "zebar";
    public static readonly TimeSpan StopWait = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan StartWait = TimeSpan.FromSeconds(5);

    private const int StartAttempts = 3;

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public int Install(string? zebarOverride, string? switcherOverride)
    {
        var zebar = zebarOverride ?? ZebarLocator.Find();
        if (zebar is null || !File.Exists(zebar))
        {
            Console.Error.WriteLine("Zebar was not found. Install it first: winget install -e --id glzr-io.zebar");
            log.Error("setup", "Install stopped: Zebar was not found.");
            return 3;
        }

        var helper = Environment.ProcessPath ?? throw new InvalidOperationException("The helper path is unknown.");
        var switcher = switcherOverride ?? Path.Combine(paths.PackDirectory, "native", "StellariaSwitcher.exe");
        var widgets = ZebarSettings.ReadStartupList(paths.PackDirectory);
        var settings = ZebarSettings.DefaultPath();
        ZebarSettings.Write(settings, ZebarSettings.Merge(ZebarSettings.ReadText(settings), widgets));
        log.Info("setup", $"{widgets.Count} Stellaria widgets registered in Zebar's startup list.");

        RemoveLegacyRunEntries();
        ScheduledTasks.Register(new LogonTask(ScheduledTasks.HelperTask, helper, Path.GetDirectoryName(helper)!, TimeSpan.Zero));
        if (File.Exists(switcher))
        {
            ScheduledTasks.Register(new LogonTask(ScheduledTasks.SwitcherTask, switcher, Path.GetDirectoryName(switcher)!, TimeSpan.FromSeconds(1)));
        }
        else
        {
            ScheduledTasks.Delete(ScheduledTasks.SwitcherTask);
        }

        ScheduledTasks.Register(new LogonTask(ScheduledTasks.ZebarTask, zebar, Path.GetDirectoryName(zebar)!, TimeSpan.FromSeconds(3)));
        log.Info("setup", $"Logon tasks registered (Zebar: {zebar}).");
        return 0;
    }

    public int Start()
    {
        foreach (var task in ScheduledTasks.All.Where(ScheduledTasks.Exists))
        {
            ScheduledTasks.Start(task);
            Thread.Sleep(800);
        }

        return 0;
    }

    public int Unblock()
    {
        log.Info("setup", "Display unblock requested, restarting Zebar.");
        ScheduledTasks.End(ScheduledTasks.ZebarTask);
        if (Kill(ZebarProcess))
        {
            Thread.Sleep(1500);
            ZebarWatchdog.ReleaseWorkAreas();
        }

        if (Process.GetProcessesByName(ZebarProcess).Length > 0)
        {
            log.Error("setup", "Zebar could not be stopped.");
            return 4;
        }

        if (!Program.IsHelperRunning())
        {
            StartTask(ScheduledTasks.HelperTask);
        }

        if (Process.GetProcessesByName(SwitcherProcess).Length == 0)
        {
            StartTask(ScheduledTasks.SwitcherTask);
        }

        for (var attempt = 0; attempt < StartAttempts; attempt++)
        {
            StartTask(ScheduledTasks.ZebarTask);
            if (WaitForProcess(ZebarProcess, StartWait))
            {
                log.Info("setup", "Zebar started again.");
                return 0;
            }
        }

        if (ZebarLocator.Find() is { } zebar && ShellExecute.Open(zebar) && WaitForProcess(ZebarProcess, StartWait))
        {
            log.Info("setup", "Zebar started again without its logon task.");
            return 0;
        }

        log.Error("setup", "Zebar could not be started again.");
        return 5;
    }

    public int Shutdown()
    {
        foreach (var task in ScheduledTasks.All)
        {
            ScheduledTasks.End(task);
        }

        Program.StopRunningHelper();
        var zebarWasRunning = Kill(ZebarProcess);
        Kill(SwitcherProcess);
        if (zebarWasRunning)
        {
            ZebarWatchdog.ReleaseWorkAreas();
        }

        log.Info("setup", "Stellaria stopped.");
        return 0;
    }

    public int Uninstall()
    {
        Shutdown();
        ShellRecovery.RestoreOriginalTaskbar(state, log);
        WindowsColorsModule.RestoreFromBackup(paths.DataDirectory, log);
        foreach (var task in ScheduledTasks.All)
        {
            ScheduledTasks.Delete(task);
        }

        RemoveLegacyRunEntries();
        var settings = ZebarSettings.DefaultPath();
        if (File.Exists(settings))
        {
            ZebarSettings.Write(settings, ZebarSettings.Unmerge(ZebarSettings.ReadText(settings)));
        }

        log.Info("setup", "Stellaria removed from startup; the taskbar and Windows colours were restored.");
        return 0;
    }

    private static void RemoveLegacyRunEntries()
    {
        using var run = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        run?.DeleteValue("StellariaSwitcher", throwOnMissingValue: false);
        run?.DeleteValue("StellariaHelper", throwOnMissingValue: false);
    }

    private void StartTask(string name)
    {
        if (!ScheduledTasks.Exists(name))
        {
            return;
        }

        try
        {
            ScheduledTasks.Start(name);
        }
        catch (InvalidOperationException exception)
        {
            log.Warning("setup", exception.Message);
        }
    }

    private static bool WaitForProcess(string name, TimeSpan timeout)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < timeout)
        {
            if (Process.GetProcessesByName(name).Length > 0)
            {
                return true;
            }

            Thread.Sleep(250);
        }

        return false;
    }

    private static bool Kill(string name)
    {
        var found = false;
        foreach (var process in Process.GetProcessesByName(name))
        {
            using (process)
            {
                found = true;
                try
                {
                    process.Kill();
                    process.WaitForExit(StopWait);
                }
                catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    Console.Error.WriteLine($"{name} ({process.Id}) could not be stopped: {exception.Message}");
                }
            }
        }

        return found;
    }
}
