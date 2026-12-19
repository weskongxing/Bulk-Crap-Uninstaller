using BulkCrapUninstaller.Application.Abstractions;
using BulkCrapUninstaller.WinUI.Helpers;
using Klocman.Tools;

namespace BulkCrapUninstaller.WinUI.Services;

public sealed class WinUISystemPowerService : ISystemPowerService
{
    private readonly WindowRegistry _windowRegistry;

    public WinUISystemPowerService(WindowRegistry windowRegistry)
    {
        _windowRegistry = windowRegistry;
    }

    public void PreventSleepOrShutdown(string reason)
    {
        try
        {
            var hwnd = _windowRegistry.GetActiveHwnd();
            SleepControls.PreventSleepOrShutdown(hwnd, reason);
        }
        catch
        {
            // Best-effort power request.
        }
    }

    public void AllowSleepOrShutdown()
    {
        try
        {
            var hwnd = _windowRegistry.GetActiveHwnd();
            SleepControls.AllowSleepOrShutdown(hwnd);
        }
        catch
        {
            // Best-effort power release.
        }
    }

    public void PutToSleep()
    {
        try
        {
            SleepControls.PutToSleep();
        }
        catch
        {
            // Ignore if system refuses suspend.
        }
    }

    public void FlashMainWindow()
    {
        var window = _windowRegistry.GetMainWindow() ?? _windowRegistry.GetActiveWindow();
        if (window != null)
        {
            Win32Interop.FlashTaskbarIfBackground(window);
        }
    }

    public void PlayCompletionSound()
    {
        Win32Interop.MessageBeep(Win32Interop.MB_ICONINFORMATION);
    }
}
