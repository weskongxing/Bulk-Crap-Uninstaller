using System.Diagnostics;
using BulkCrapUninstaller.Application.Services;
using BulkCrapUninstaller.WinUI.Helpers;
using Klocman;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using WinRT;

namespace BulkCrapUninstaller.WinUI;

public enum HostLaunchMode
{
    Main = 0,
    StartupManager,
    UniversalUninstaller,
    AutomatizerUi
}

/// <summary>
/// Single WinUI 3 Host entry point (avoids resources.pri collisions across sibling executables).
/// Routes CLI sub-modes BEFORE acquiring Global\FU-singleinstance Mutex:
/// - --universal-uninstaller "&lt;dir&gt;" -&gt; UniversalUninstallerWindow (returns exit codes 0/1/11/161)
/// - --automatizer-ui &lt;pipeName&gt; -&gt; AutomatizerStatusWindow
/// - /startupmanager or /sm -&gt; StartupManagerWindow
/// - Normal / &lt;.bcul path&gt; -&gt; MainWindow (single-instance Mutex)
/// </summary>
public static class Program
{
    private const string SingleInstanceMutexName = @"Global\FU-singleinstance";

    [STAThread]
    public static int Main(string[] args)
    {
        Klocman.Tools.SatelliteAssemblyResolver.Install();
        ProcessLanguageHelper.ApplySavedLanguageBeforeWinUIStart();
        ComWrappersSupport.InitializeComWrappers();

        using var logSession = LogWriter.StartLogging();

        try
        {
            Directory.SetCurrentDirectory(AppEnvironment.AssemblyLocation.FullName);
        }
        catch (Exception ex)
        {
            Console.WriteLine(ex);
        }

        var (mode, target, invalidExitCode) = ParseLaunchMode(args);
        if (invalidExitCode.HasValue)
        {
            return invalidExitCode.Value;
        }

        var allowMultiInstance = args.Any(a => a.Equals("--allow-multi-instance", StringComparison.OrdinalIgnoreCase));
        Mutex? singleInstanceMutex = null;
        if (mode == HostLaunchMode.Main && !allowMultiInstance)
        {
            try
            {
                singleInstanceMutex = new Mutex(true, SingleInstanceMutexName, out var createdNew);
                if (!createdNew)
                {
                    singleInstanceMutex.Dispose();
                    ActivateExistingInstance();
                    return 0;
                }
            }
            catch (UnauthorizedAccessException)
            {
                // An elevated instance already holds the Global mutex.
                ActivateExistingInstance();
                return 0;
            }
        }

        var exitCode = 0;
        try
        {
            Microsoft.UI.Xaml.Application.Start(_ =>
            {
                var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
                SynchronizationContext.SetSynchronizationContext(context);
                var app = new App(mode, target, Environment.GetCommandLineArgs());
                app.UnhandledException += (_, _) => { };
                AppDomain.CurrentDomain.ProcessExit += (_, _) => exitCode = app.ExitCode;
                _currentApp = app;
            });

            if (_currentApp != null)
            {
                exitCode = _currentApp.ExitCode;
            }
        }
        finally
        {
            if (singleInstanceMutex != null)
            {
                try
                {
                    if (!singleInstanceMutex.SafeWaitHandle.IsClosed)
                        singleInstanceMutex.ReleaseMutex();
                }
                catch
                {
                    // Ignore mutex release errors.
                }
                singleInstanceMutex.Dispose();
            }

            if (mode == HostLaunchMode.Main && !AppEnvironment.IsInstalled && !Debugger.IsAttached)
            {
                AppEnvironment.StartLogCleaner();
            }
        }

        // Guarantee clean process exit after WinUI Application.Start returns so no lingering
        // WinRT/COM worker thread can keep FluentUninstaller.exe alive in Task Manager.
        if (mode == HostLaunchMode.Main)
        {
            Environment.Exit(exitCode);
        }

        return exitCode;
    }

    private static App? _currentApp;

    private static (HostLaunchMode Mode, string? Target, int? InvalidExitCode) ParseLaunchMode(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg.Equals("--universal-uninstaller", StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[i + 1]))
                    return (HostLaunchMode.UniversalUninstaller, null, 11);

                var dir = args[i + 1].Trim(' ', '"');
                return (HostLaunchMode.UniversalUninstaller, dir, null);
            }

            if (arg.Equals("--automatizer-ui", StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[i + 1]))
                    return (HostLaunchMode.AutomatizerUi, null, 11);

                return (HostLaunchMode.AutomatizerUi, args[i + 1].Trim(), null);
            }

            if (arg.Equals("/startupmanager", StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("/sm", StringComparison.OrdinalIgnoreCase))
            {
                return (HostLaunchMode.StartupManager, null, null);
            }
        }

        return (HostLaunchMode.Main, null, null);
    }

    private static void ActivateExistingInstance()
    {
        try
        {
            var currentPath = Environment.ProcessPath;
            var currentPid = Environment.ProcessId;
            var other = Process.GetProcesses().FirstOrDefault(p =>
            {
                if (p.Id == currentPid) return false;
                try
                {
                    return string.Equals(p.MainModule?.FileName, currentPath, StringComparison.OrdinalIgnoreCase);
                }
                catch
                {
                    return false;
                }
            });

            if (other != null && other.MainWindowHandle != 0)
            {
                Win32Interop.BringToFront(other.MainWindowHandle);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine(ex);
        }
    }
}
