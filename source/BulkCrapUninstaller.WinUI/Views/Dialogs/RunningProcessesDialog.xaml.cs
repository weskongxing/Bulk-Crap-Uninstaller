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
        _pollTimer.Interval = TimeSpan.FromSeconds(2.0);
        _pollTimer.IsRepeating = true;
        _pollTimer.Tick += (_, _) => RefreshProcesses();
        _pollTimer.Start();

        Opened += (_, _) =>
        {
            Title = Helpers.UiLocalizer.T("UI.RunningProc.Title", "Running Processes Detected");
            PrimaryButtonText = Helpers.UiLocalizer.T("UI.RunningProc.Continue", "Continue");
            CloseButtonText = Helpers.UiLocalizer.T("UI.RunningProc.Cancel", "Cancel");
            RefreshProcessesButton.Content = Helpers.UiLocalizer.T("UI.RunningProc.Refresh", "Refresh");
            CloseAllButton.Content = Helpers.UiLocalizer.T("UI.RunningProc.CloseAll", "Close All Gracefully");
            KillAllButton.Content = Helpers.UiLocalizer.T("UI.RunningProc.KillAll", "Force Kill All");
            UpdateStatusBanner();
        };
        Closed += (_, _) => _pollTimer.Stop();
    }

    private void RefreshProcesses()
    {
        var liveByPid = new Dictionary<int, RunningProcessItem>();
        var liveOrder = new List<int>(_targetPids.Count);

        foreach (var pid in _targetPids)
        {
            if (liveByPid.ContainsKey(pid))
                continue;

            try
            {
                using var p = Process.GetProcessById(pid);
                if (p.HasExited) continue;
                if (_doNotKillSteam && p.ProcessName.Equals("steam", StringComparison.OrdinalIgnoreCase))
                    continue;

                string? exePath = null;
                try { exePath = p.MainModule?.FileName; } catch { }

                liveByPid[pid] = new RunningProcessItem(p.Id, p.ProcessName, p.MainWindowTitle, exePath);
                liveOrder.Add(pid);
            }
            catch
            {
                // Process already exited.
            }
        }

        // Diff _items IN-PLACE by PID so the ListView NEVER calls Clear()+Add() on unchanged polls
        // (eliminating scroll bounce, hover reset, and row flicker).
        for (var i = _items.Count - 1; i >= 0; i--)
        {
            if (!liveByPid.ContainsKey(_items[i].ProcessId))
            {
                _items.RemoveAt(i);
            }
        }

        var existingPids = new HashSet<int>(_items.Select(x => x.ProcessId));
        foreach (var pid in liveOrder)
        {
            if (!existingPids.Contains(pid))
            {
                _items.Add(liveByPid[pid]);
                existingPids.Add(pid);
            }
        }

        UpdateStatusBanner();
    }

    private void UpdateStatusBanner()
    {
        if (_items.Count == 0)
        {
            if (StatusInfoBar.Severity != InfoBarSeverity.Success)
                StatusInfoBar.Severity = InfoBarSeverity.Success;
            var okTitle = Helpers.UiLocalizer.T("UI.RunningProc.StatusOk", "Ready");
            var okMsg = Helpers.UiLocalizer.T("UI.Wizard.NoRunningProcesses", "No running processes are locking the selected applications. It is safe to proceed.");
            if (StatusInfoBar.Title != okTitle) StatusInfoBar.Title = okTitle;
            if (StatusInfoBar.Message != okMsg) StatusInfoBar.Message = okMsg;
        }
        else
        {
            if (StatusInfoBar.Severity != InfoBarSeverity.Warning)
                StatusInfoBar.Severity = InfoBarSeverity.Warning;
            var warnTitle = Helpers.UiLocalizer.T("UI.RunningProc.HeaderTitle", "Close running applications before proceeding");
            var warnMsg = Helpers.UiLocalizer.T("UI.RunningProc.Message", "These processes are currently using files belonging to the target application(s).");
            if (StatusInfoBar.Title != warnTitle) StatusInfoBar.Title = warnTitle;
            if (StatusInfoBar.Message != warnMsg) StatusInfoBar.Message = warnMsg;
        }
    }

    private void CloseRowButton_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn)
            btn.Content = Helpers.UiLocalizer.T("UI.RunningProc.Close", "Close");
    }

    private void KillRowButton_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn)
            btn.Content = Helpers.UiLocalizer.T("UI.RunningProc.Kill", "Kill");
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

    private void CloseAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in _items.ToList())
            TryCloseProcess(item.ProcessId, force: false);
        RefreshProcesses();
    }

    private void KillAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in _items.ToList())
            TryCloseProcess(item.ProcessId, force: true);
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
