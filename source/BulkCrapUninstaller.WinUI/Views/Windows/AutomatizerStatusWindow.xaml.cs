using System.Collections.ObjectModel;
using System.IO.Pipes;
using System.Text;
using BulkCrapUninstaller.WinUI.Helpers;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace BulkCrapUninstaller.WinUI.Views.Windows;

/// <summary>
/// Compact Fluent status window for `FluentUninstaller.exe --automatizer-ui &lt;pipeName&gt;`.
/// Connects over bidirectional NamedPipe to UninstallerAutomatizer.exe to display live logs
/// and send Pause/Resume/Abort/ShowHide commands.
/// </summary>
public sealed partial class AutomatizerStatusWindow : Window
{
    private readonly string _pipeName;
    private readonly ObservableCollection<string> _logLines = new();
    private readonly CancellationTokenSource _cts = new();
    private NamedPipeClientStream? _pipeClient;
    private StreamWriter? _writer;
    private bool _finished;

    public AutomatizerStatusWindow(string pipeName)
    {
        _pipeName = pipeName;
        InitializeComponent();

        Win32Interop.ApplyAppIcon(this);
        TitleBarHelper.Configure(this, AppTitleBar, tall: false);

        var appWindow = Win32Interop.GetAppWindow(this);
        appWindow.Resize(new SizeInt32(480, 340));
        if (appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = true;
        }

        LogListView.ItemsSource = _logLines;
        Closed += OnWindowClosed;

        _ = Task.Run(RunPipeClientLoopAsync);
    }

    private async Task RunPipeClientLoopAsync()
    {
        try
        {
            _pipeClient = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            await _pipeClient.ConnectAsync(8000, _cts.Token);

            _writer = new StreamWriter(_pipeClient, new UTF8Encoding(false), 1024, leaveOpen: true)
            {
                AutoFlush = true
            };

            using var reader = new StreamReader(_pipeClient, new UTF8Encoding(false), false, 1024, leaveOpen: true);
            while (!_cts.IsCancellationRequested && _pipeClient.IsConnected)
            {
                var line = await reader.ReadLineAsync(_cts.Token);
                if (line == null) break;
                ProcessServerMessage(line);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            AppendLog($"[UI] Pipe disconnected: {ex.Message}");
        }
        finally
        {
            if (!_finished)
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    ActivityRing.IsActive = false;
                    StatusBadgeText.Text = Helpers.UiLocalizer.T("UI.Common.Close", "Close");
                });
            }
        }
    }

    private void ProcessServerMessage(string line)
    {
        var parts = line.Split('|', 4);
        if (parts.Length == 0) return;

        switch (parts[0])
        {
            case "INIT" when parts.Length >= 4:
                var isDaemon = bool.TryParse(parts[1], out var d) && d;
                var target = Unescape(parts[2]);
                var hideWin = bool.TryParse(parts[3], out var h) && h;
                DispatcherQueue.TryEnqueue(() =>
                {
                    TargetText.Text = string.IsNullOrWhiteSpace(target)
                        ? (isDaemon ? "Automatizer Daemon" : "Automated Uninstaller")
                        : target;
                    SubtitleText.Text = isDaemon
                        ? "Daemon mode active — monitoring automated uninstalls."
                        : "Handling interactive uninstaller dialogs automatically.";
                    HideWindowsToggleButton.IsChecked = hideWin;
                });
                break;

            case "LOG" when parts.Length >= 4:
                var elapsed = parts[1];
                var kind = parts[2];
                var msg = Unescape(parts[3]);
                AppendLog($"[{elapsed}s] [{kind}] {msg}");
                break;

            case "DONE" when parts.Length >= 3:
                _finished = true;
                var exitCode = parts[1];
                var finalKind = parts[2];
                AppendLog($"Finished ({finalKind}, exit code {exitCode}).");
                DispatcherQueue.TryEnqueue(async () =>
                {
                    ActivityRing.IsActive = false;
                    StatusBadgeText.Text = finalKind;
                    AbortButton.Content = Helpers.UiLocalizer.T("UI.Common.Close", "Close");
                    await Task.Delay(1200);
                    try { Close(); } catch { }
                });
                break;
        }
    }

    private void AppendLog(string text)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            _logLines.Add(text);
            if (_logLines.Count > 500)
                _logLines.RemoveAt(0);
            if (_logLines.Count > 0)
                LogListView.ScrollIntoView(_logLines[^1]);
        });
    }

    private void SendCommand(string command)
    {
        try
        {
            if (_pipeClient?.IsConnected == true && _writer != null)
            {
                _writer.WriteLine(command);
            }
        }
        catch
        {
            // Ignore write failures during shutdown.
        }
    }

    private void PauseToggle_Click(object sender, RoutedEventArgs e)
    {
        var paused = PauseToggleButton.IsChecked == true;
        PauseToggleButton.Content = paused
            ? Helpers.UiLocalizer.T("UI.Progress.Resume", "Resume")
            : Helpers.UiLocalizer.T("UI.Progress.Pause", "Pause");
        StatusBadgeText.Text = paused
            ? Helpers.UiLocalizer.T("UI.Progress.Paused", "Paused")
            : Helpers.UiLocalizer.T("UI.Progress.Running", "Running");
        SendCommand(paused ? "PAUSE" : "RESUME");
    }

    private void HideWindowsToggle_Click(object sender, RoutedEventArgs e)
    {
        var hide = HideWindowsToggleButton.IsChecked == true;
        SendCommand(hide ? "HIDE_WINDOWS" : "SHOW_WINDOWS");
    }

    private void Abort_Click(object sender, RoutedEventArgs e)
    {
        if (!_finished)
        {
            SendCommand("ABORT");
            StatusBadgeText.Text = Helpers.UiLocalizer.T("UI.Progress.Abort", "Abort");
        }
        else
        {
            Close();
        }
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        _cts.Cancel();
        try { _writer?.Dispose(); } catch { }
        try { _pipeClient?.Dispose(); } catch { }
    }

    private static string Unescape(string s) => (s ?? string.Empty).Replace("\\n", Environment.NewLine);
}
