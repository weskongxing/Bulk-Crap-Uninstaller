using BulkCrapUninstaller.Application.Abstractions;
using BulkCrapUninstaller.Application.Configuration;
using BulkCrapUninstaller.Application.Localization;
using BulkCrapUninstaller.Application.Services;
using BulkCrapUninstaller.Application.ViewModels;
using BulkCrapUninstaller.WinUI.Helpers;
using BulkCrapUninstaller.WinUI.Views.Dialogs;
using BulkCrapUninstaller.WinUI.Views.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using UninstallTools;
using UninstallTools.Junk.Containers;
using UninstallTools.Startup;
using UninstallTools.Uninstaller;

namespace BulkCrapUninstaller.WinUI.Services;

/// <summary>
/// Manages opening all secondary Fluent WinUI 3 windows and dialogs,
/// registering every opened window with WindowRegistry so live theme/accent/backdrop
/// updates propagate seamlessly across the entire application.
/// Enforces single-instance behavior for SettingsWindow, StartupManagerWindow, and DebugWindow.
/// </summary>
public sealed class WinUIWindowService : IWindowService
{
    private readonly IServiceProvider _services;
    private readonly WindowRegistry _windowRegistry;

    private SettingsWindow? _openSettingsWindow;
    private StartupManagerWindow? _openStartupManagerWindow;
    private DebugWindow? _openDebugWindow;
    private readonly Dictionary<string, PropertiesWindow> _openPropertiesWindows = new(StringComparer.OrdinalIgnoreCase);

    public WinUIWindowService(IServiceProvider services, WindowRegistry windowRegistry)
    {
        _services = services;
        _windowRegistry = windowRegistry;
    }

    public void SetMainWindowVisible(bool visible)
    {
        RunOnUiThread(() =>
        {
            var main = _windowRegistry.GetMainWindow();
            if (main == null) return;
            var appWindow = Win32Interop.GetAppWindow(main);
            if (visible)
            {
                Win32Interop.SetWindowCloaked(main, false);
                appWindow.Show();
            }
            else
            {
                appWindow.Hide();
            }
        });
    }

    public void ActivateMainWindow()
    {
        RunOnUiThread(() =>
        {
            var main = _windowRegistry.GetMainWindow();
            if (main == null) return;
            Win32Interop.BringToFront(Win32Interop.GetHwnd(main));
            main.Activate();
        });
    }

    public void CloseMainWindow()
    {
        RunOnUiThread(() =>
        {
            _windowRegistry.GetMainWindow()?.Close();
        });
    }

    public Task<IReadOnlyList<BulkUninstallEntry>?> ShowUninstallWizardAsync(
        IReadOnlyList<ApplicationUninstallerEntry> selectedApps,
        IReadOnlyList<ApplicationUninstallerEntry> allApps,
        bool quiet)
    {
        return ShowWindowAndWaitAsync<IReadOnlyList<BulkUninstallEntry>?>(
            () =>
            {
                var vm = _services.GetRequiredService<UninstallWizardViewModel>();
                var loc = _services.GetRequiredService<ILocalizationService>();
                var win = new UninstallWizardWindow(vm, loc);
                _ = vm.InitializeAsync(selectedApps, allApps, quiet);
                return win;
            },
            w => w.ViewModel.IsCompleted ? w.ViewModel.ConfirmedResults : null);
    }

    public Task ShowUninstallProgressAsync(
        BulkUninstallTask task,
        Func<IEnumerable<ApplicationUninstallerEntry>, Task<bool>> manualUninstallCallback)
    {
        return ShowWindowAndWaitAsync<bool>(
            () =>
            {
                var vm = _services.GetRequiredService<UninstallProgressViewModel>();
                vm.AttachTask(task, manualUninstallCallback);
                return new UninstallProgressWindow(vm);
            },
            _ => true);
    }

    public Task<IReadOnlyList<IJunkResult>?> ShowJunkRemoveAsync(IReadOnlyList<IJunkResult> junkItems)
    {
        return ShowWindowAndWaitAsync<IReadOnlyList<IJunkResult>?>(
            () =>
            {
                var vm = _services.GetRequiredService<JunkRemoveViewModel>();
                vm.LoadJunk(junkItems);
                return new JunkRemoveWindow(vm);
            },
            w => w.ViewModel.ConfirmedJunk);
    }

    public Task<IReadOnlyList<StartupEntryBase>?> ShowStartupManagerAsync()
    {
        var tcs = new TaskCompletionSource<IReadOnlyList<StartupEntryBase>?>();
        PostToUiThread(() =>
        {
            try
            {
                if (_openStartupManagerWindow != null && _windowRegistry.IsWindowOpen(_openStartupManagerWindow))
                {
                    BringWindowToFront(_openStartupManagerWindow);
                    tcs.TrySetResult(_openStartupManagerWindow.ViewModel.AllRawEntries);
                    return;
                }

                var vm = _services.GetRequiredService<StartupManagerViewModel>();
                var window = new StartupManagerWindow(vm);
                _openStartupManagerWindow = window;
                _windowRegistry.Register(window);
                WindowPositionHelper.CenterOverParent(window, _windowRegistry.GetMainWindow());
                window.Closed += (_, _) =>
                {
                    if (ReferenceEquals(_openStartupManagerWindow, window))
                        _openStartupManagerWindow = null;
                    try
                    {
                        tcs.TrySetResult(window.ViewModel.AllRawEntries);
                    }
                    catch (Exception ex)
                    {
                        tcs.TrySetException(ex);
                    }
                };
                Win32Interop.ActivateSmoothly(window);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("[WinUIWindowService.ShowWindowAndWaitAsync] " + ex);
                tcs.TrySetException(ex);
            }
        });
        return tcs.Task;
    }

    public Task ShowPropertiesAsync(IReadOnlyList<ApplicationUninstallerEntry> entries)
    {
        var key = BuildPropertiesKey(entries);
        var tcs = new TaskCompletionSource<bool>();

        PostToUiThread(() =>
        {
            try
            {
                if (_openPropertiesWindows.TryGetValue(key, out var existing) &&
                    _windowRegistry.IsWindowOpen(existing))
                {
                    BringWindowToFront(existing);
                    tcs.TrySetResult(true);
                    return;
                }

                var window = new PropertiesWindow(
                    entries,
                    _services.GetRequiredService<IAppPropertiesService>(),
                    _services.GetRequiredService<IClipboardService>(),
                    _services.GetRequiredService<IFilePickerService>(),
                    _services.GetRequiredService<IDialogService>());

                _openPropertiesWindows[key] = window;
                _windowRegistry.Register(window);
                WindowPositionHelper.CenterOverParent(window, _windowRegistry.GetMainWindow());
                window.Closed += (_, _) =>
                {
                    if (_openPropertiesWindows.TryGetValue(key, out var current) && ReferenceEquals(current, window))
                        _openPropertiesWindows.Remove(key);
                    tcs.TrySetResult(true);
                };
                Win32Interop.ActivateSmoothly(window);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("[WinUIWindowService.ShowPropertiesAsync] " + ex);
                tcs.TrySetException(ex);
            }
        });

        return tcs.Task;
    }

    private static string BuildPropertiesKey(IReadOnlyList<ApplicationUninstallerEntry> entries)
    {
        if (entries == null || entries.Count == 0)
            return "__empty__";

        return string.Join("|", entries
            .Select(e =>
                !string.IsNullOrWhiteSpace(e.RegistryPath) ? e.RegistryPath :
                !string.IsNullOrWhiteSpace(e.RegistryKeyName) ? e.RegistryKeyName :
                !string.IsNullOrWhiteSpace(e.InstallLocation) ? $"{e.DisplayName}@{e.InstallLocation}" :
                !string.IsNullOrWhiteSpace(e.DisplayName) ? e.DisplayName :
                e.GetHashCode().ToString())
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase));
    }

    public Task ShowSettingsAsync(int initialTabIndex = 0)
    {
        var tcs = new TaskCompletionSource<bool>();
        PostToUiThread(() =>
        {
            try
            {
                if (_openSettingsWindow != null && _windowRegistry.IsWindowOpen(_openSettingsWindow))
                {
                    if (initialTabIndex > 0)
                        _openSettingsWindow.SelectSection(Math.Clamp(initialTabIndex, 0, 5));
                    BringWindowToFront(_openSettingsWindow);
                    tcs.TrySetResult(true);
                    return;
                }

                var vm = _services.GetRequiredService<SettingsViewModel>();
                var window = new SettingsWindow(vm, initialTabIndex);
                _openSettingsWindow = window;
                _windowRegistry.Register(window);
                WindowPositionHelper.CenterOverParent(window, _windowRegistry.GetMainWindow());
                window.Closed += (_, _) =>
                {
                    if (ReferenceEquals(_openSettingsWindow, window))
                        _openSettingsWindow = null;
                    tcs.TrySetResult(true);
                };
                Win32Interop.ActivateSmoothly(window);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("[WinUIWindowService.ShowWindowAndWaitAsync] " + ex);
                tcs.TrySetException(ex);
            }
        });
        return tcs.Task;
    }

    public async Task ShowFirstStartWizardAsync(bool canCancel)
    {
        var openSettings = await ShowWindowAndWaitAsync<bool>(
            () =>
            {
                var vm = _services.GetRequiredService<FirstStartViewModel>();
                var loc = _services.GetRequiredService<ILocalizationService>();
                return new FirstStartWindow(vm, loc, canCancel);
            },
            w => w.OpenSettingsRequested);

        if (openSettings)
        {
            await ShowSettingsAsync(0);
        }
    }

    public Task<IReadOnlyList<string>?> ShowTargetWindowAsync()
    {
        return ShowWindowAndWaitAsync<IReadOnlyList<string>?>(
            () => new TargetWindow(
                _services.GetRequiredService<IWindowPickerService>(),
                _services.GetRequiredService<IFilePickerService>(),
                this),
            w => w.ConfirmedTargets);
    }

    public Task ShowAdvancedClipboardCopyAsync(IReadOnlyList<ApplicationUninstallerEntry> entries)
    {
        return ShowContentDialogAsync(async xamlRoot =>
        {
            var dlg = new AdvancedClipboardCopyDialog(entries, _services.GetRequiredService<IClipboardService>());
            ContentDialogHelper.Prepare(dlg, xamlRoot);
            await dlg.ShowAsync();
            return true;
        });
    }

    public Task<string?> ShowCustomNoteDialogAsync(string title, string existingNote)
    {
        return ShowContentDialogAsync<string?>(async xamlRoot =>
        {
            var dlg = new CustomNoteDialog(title, existingNote);
            ContentDialogHelper.Prepare(dlg, xamlRoot);
            var res = await dlg.ShowAsync();
            return res is ContentDialogResult.Primary or ContentDialogResult.Secondary ? dlg.NoteText : null;
        });
    }

    public Task<bool> ShowRunningProcessesWaiterAsync(IReadOnlyList<int> processIds, bool doNotKillSteam)
    {
        return ShowContentDialogAsync(async xamlRoot =>
        {
            var dlg = new RunningProcessesDialog(processIds, doNotKillSteam);
            ContentDialogHelper.Prepare(dlg, xamlRoot);
            var res = await dlg.ShowAsync();
            return res == ContentDialogResult.Primary;
        });
    }

    public Task ShowAboutDialogAsync()
    {
        return ShowContentDialogAsync(async xamlRoot =>
        {
            var dlg = new AboutDialog(_services.GetRequiredService<IProcessLauncher>());
            ContentDialogHelper.Prepare(dlg, xamlRoot);
            await dlg.ShowAsync();
            return true;
        });
    }

    public Task ShowFeedbackDialogAsync(bool isNag = false)
    {
        return ShowContentDialogAsync(async xamlRoot =>
        {
            var dlg = new FeedbackDialog(_services.GetRequiredService<IProcessLauncher>(), isNag);
            ContentDialogHelper.Prepare(dlg, xamlRoot);
            await dlg.ShowAsync();
            if (isNag && dlg.NeverShowAgain)
            {
                var settings = _services.GetRequiredService<ISettingsService>();
                settings.Settings.MiscFeedbackNagNeverShow = true;
                settings.Save();
            }
            return true;
        });
    }

    public Task ShowNewsDialogAsync()
    {
        return ShowContentDialogAsync(async xamlRoot =>
        {
            var dlg = new NewsDialog(_services.GetRequiredService<IProcessLauncher>());
            ContentDialogHelper.Prepare(dlg, xamlRoot);
            await dlg.ShowAsync();
            return true;
        });
    }

    public Task ShowDebugWindowAsync()
    {
        var tcs = new TaskCompletionSource<bool>();
        PostToUiThread(() =>
        {
            try
            {
                if (_openDebugWindow != null && _windowRegistry.IsWindowOpen(_openDebugWindow))
                {
                    BringWindowToFront(_openDebugWindow);
                    tcs.TrySetResult(true);
                    return;
                }

                var window = new DebugWindow(
                    _services.GetRequiredService<IDialogService>(),
                    _services.GetRequiredService<IProcessLauncher>(),
                    _services.GetRequiredService<ISettingsService>(),
                    _services.GetRequiredService<IAppearanceService>());
                _openDebugWindow = window;
                _windowRegistry.Register(window);
                WindowPositionHelper.CenterOverParent(window, _windowRegistry.GetMainWindow());
                window.Closed += (_, _) =>
                {
                    if (ReferenceEquals(_openDebugWindow, window))
                        _openDebugWindow = null;
                    tcs.TrySetResult(true);
                };
                Win32Interop.ActivateSmoothly(window);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("[WinUIWindowService.ShowWindowAndWaitAsync] " + ex);
                tcs.TrySetException(ex);
            }
        });
        return tcs.Task;
    }

    private static void BringWindowToFront(Window window)
    {
        try
        {
            Win32Interop.SetWindowCloaked(window, false);
            var appWindow = Win32Interop.GetAppWindow(window);
            if (appWindow.Presenter is OverlappedPresenter presenter &&
                presenter.State == OverlappedPresenterState.Minimized)
            {
                presenter.Restore();
            }

            Win32Interop.BringToFront(Win32Interop.GetHwnd(window));
            window.Activate();
        }
        catch
        {
            // Ignore window activation errors during shutdown.
        }
    }

    private Task<TResult> ShowWindowAndWaitAsync<TResult, TWindow>(
        Func<TWindow> factory,
        Func<TWindow, TResult> resultSelector) where TWindow : Window
    {
        var tcs = new TaskCompletionSource<TResult>();

        PostToUiThread(() =>
        {
            try
            {
                var window = factory();
                _windowRegistry.Register(window);
                WindowPositionHelper.CenterOverParent(window, _windowRegistry.GetMainWindow());
                window.Closed += (_, _) =>
                {
                    try
                    {
                        tcs.TrySetResult(resultSelector(window));
                    }
                    catch (Exception ex)
                    {
                        tcs.TrySetException(ex);
                    }
                };
                Win32Interop.ActivateSmoothly(window);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("[WinUIWindowService.ShowWindowAndWaitAsync] " + ex);
                tcs.TrySetException(ex);
            }
        });

        return tcs.Task;
    }

    private Task<TResult> ShowWindowAndWaitAsync<TResult>(
        Func<UninstallWizardWindow> factory,
        Func<UninstallWizardWindow, TResult> resultSelector)
        => ShowWindowAndWaitAsync<TResult, UninstallWizardWindow>(factory, resultSelector);

    private Task<TResult> ShowWindowAndWaitAsync<TResult>(
        Func<UninstallProgressWindow> factory,
        Func<UninstallProgressWindow, TResult> resultSelector)
        => ShowWindowAndWaitAsync<TResult, UninstallProgressWindow>(factory, resultSelector);

    private Task<TResult> ShowWindowAndWaitAsync<TResult>(
        Func<JunkRemoveWindow> factory,
        Func<JunkRemoveWindow, TResult> resultSelector)
        => ShowWindowAndWaitAsync<TResult, JunkRemoveWindow>(factory, resultSelector);

    private Task<TResult> ShowWindowAndWaitAsync<TResult>(
        Func<StartupManagerWindow> factory,
        Func<StartupManagerWindow, TResult> resultSelector)
        => ShowWindowAndWaitAsync<TResult, StartupManagerWindow>(factory, resultSelector);

    private Task<TResult> ShowWindowAndWaitAsync<TResult>(
        Func<PropertiesWindow> factory,
        Func<PropertiesWindow, TResult> resultSelector)
        => ShowWindowAndWaitAsync<TResult, PropertiesWindow>(factory, resultSelector);

    private Task<TResult> ShowWindowAndWaitAsync<TResult>(
        Func<SettingsWindow> factory,
        Func<SettingsWindow, TResult> resultSelector)
        => ShowWindowAndWaitAsync<TResult, SettingsWindow>(factory, resultSelector);

    private Task<TResult> ShowWindowAndWaitAsync<TResult>(
        Func<FirstStartWindow> factory,
        Func<FirstStartWindow, TResult> resultSelector)
        => ShowWindowAndWaitAsync<TResult, FirstStartWindow>(factory, resultSelector);

    private Task<TResult> ShowWindowAndWaitAsync<TResult>(
        Func<TargetWindow> factory,
        Func<TargetWindow, TResult> resultSelector)
        => ShowWindowAndWaitAsync<TResult, TargetWindow>(factory, resultSelector);

    private Task<TResult> ShowWindowAndWaitAsync<TResult>(
        Func<DebugWindow> factory,
        Func<DebugWindow, TResult> resultSelector)
        => ShowWindowAndWaitAsync<TResult, DebugWindow>(factory, resultSelector);

    private async Task<T> ShowContentDialogAsync<T>(Func<XamlRoot, Task<T>> showAsync)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        RunOnUiThread(async () =>
        {
            SemaphoreSlim? gate = null;
            var acquired = false;
            try
            {
                // Yield one tick so any invoking MenuBar/MenuFlyout finishes closing cleanly before ContentDialog opens.
                await Task.Yield();
                var hostWindow = _windowRegistry.GetActiveWindow() ?? _windowRegistry.GetMainWindow();
                ContentDialogHelper.EnsureHostWindowVisible(hostWindow);
                var root = _windowRegistry.TryGetXamlRoot(hostWindow) ?? _windowRegistry.GetActiveXamlRoot();
                if (root == null)
                {
                    tcs.TrySetResult(default!);
                    return;
                }

                gate = _windowRegistry.GetDialogGate(root);
                await gate.WaitAsync();
                acquired = true;

                root = _windowRegistry.TryGetXamlRoot(hostWindow) ?? _windowRegistry.GetActiveXamlRoot();
                if (root == null)
                {
                    tcs.TrySetResult(default!);
                    return;
                }

                var result = await showAsync(root);
                tcs.TrySetResult(result);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("[WinUIWindowService.ShowContentDialog] " + ex);
                tcs.TrySetResult(default!);
            }
            finally
            {
                if (acquired) gate?.Release();
            }
        });
        return await tcs.Task;
    }

    private void PostToUiThread(Action action)
    {
        // Always yield the current UI tick via TryEnqueue so any invoking MenuBar/MenuFlyout
        // finishes dismissing cleanly before a new WinUI Window is created and activated.
        var dq = _windowRegistry.UiDispatcher
            ?? (_windowRegistry.GetActiveWindow() ?? _windowRegistry.GetMainWindow())?.DispatcherQueue;
        if (dq == null)
        {
            action();
            return;
        }

        if (!dq.TryEnqueue(() => action()))
        {
            var mainDq = _windowRegistry.GetMainWindow()?.DispatcherQueue;
            if (mainDq == null || !mainDq.TryEnqueue(() => action()))
                action();
        }
    }

    private void RunOnUiThread(Action action)
    {
        var dq = _windowRegistry.UiDispatcher
            ?? (_windowRegistry.GetActiveWindow() ?? _windowRegistry.GetMainWindow())?.DispatcherQueue;
        if (dq == null || dq.HasThreadAccess)
        {
            action();
            return;
        }

        if (!dq.TryEnqueue(() => action()))
        {
            var mainDq = _windowRegistry.GetMainWindow()?.DispatcherQueue;
            if (mainDq == null || mainDq.HasThreadAccess)
                action();
            else
                mainDq.TryEnqueue(() => action());
        }
    }
}
