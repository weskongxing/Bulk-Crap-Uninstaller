using System.Collections.ObjectModel;
using System.Diagnostics;
using BulkCrapUninstaller.Application.Models;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BulkCrapUninstaller.WinUI.Views.Dialogs;

public sealed partial class RunningProcessesDialog : ContentDialog
{
    private readonly IReadOnlyList<int> _targetPids;
    private readonly bool _doNotKillSteam;
    private readonly ObservableCollection<RunningProcessItem> _items = new();
    private readonly DispatcherQueueTimer _pollTimer;

    public RunningProcessesDialog(IReadOnlyList<int> processIds, bool doNotKillSteam)
    {
        _targetPids = processIds;
        _doNotKillSteam = doNotKillSteam;
        InitializeComponent();
        ProcessListView.ItemsSource = _items;

        RefreshProcesses();

        _pollTimer = DispatcherQueue.CreateTimer();
        _pollTimer.Interval = TimeSpan.FromSeconds(1.5);
        _pollTimer.IsRepeating = true;
        _pollTimer.Tick += (_, _) => RefreshProcesses();
        _pollTimer.Start();

        Closed += (_, _) => _pollTimer.Stop();
    }

    private void RefreshProcesses()
    {
        _items.Clear();
        foreach (var pid in _targetPids)
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                if (p.HasExited) continue;
                if (_doNotKillSteam && p.ProcessName.Equals("steam", StringComparison.OrdinalIgnoreCase))
                    continue;

                string? exePath = null;
                try { exePath = p.MainModule?.FileName; } catch { }

                _items.Add(new RunningProcessItem(p.Id, p.ProcessName, p.MainWindowTitle, exePath));
            }
            catch
            {
                // Process already exited.
            }
        }

        if (_items.Count == 0)
        {
            StatusInfoBar.Severity = InfoBarSeverity.Success;
            StatusInfoBar.Title = Helpers.UiLocalizer.T("UI.Common.OK", "OK");
            StatusInfoBar.Message = Helpers.UiLocalizer.T("UI.Wizard.NoRunningProcesses", "No running processes are locking the selected applications. It is safe to proceed.");
        }
    }

    private void CloseOne_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: int pid })
        {
            TryCloseProcess(pid, force: false);
            RefreshProcesses();
        }
    }

    private void KillOne_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: int pid })
        {
            TryCloseProcess(pid, force: true);
            RefreshProcesses();
        }
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshProcesses();

    private void KillAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in _items.ToList())
            TryCloseProcess(item.ProcessId, force: true);
        RefreshProcesses();
    }

    private void ContentDialog_SecondaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        args.Cancel = true;
        foreach (var item in _items.ToList())
            TryCloseProcess(item.ProcessId, force: false);
        RefreshProcesses();
    }

    private static void TryCloseProcess(int pid, bool force)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            if (p.HasExited) return;
            if (force)
                p.Kill(entireProcessTree: true);
            else if (!p.CloseMainWindow())
                p.Kill();
        }
        catch
        {
            // Ignore access denied or already exited.
        }
    }
}
