using System;
using System.Collections.ObjectModel;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BulkCrapUninstaller.Application.ViewModels
{
    public sealed record AutomatizerLogEntry(int ElapsedSeconds, string Kind, string Message);

    /// <summary>
    /// ViewModel for FluentUninstaller.exe --automatizer-ui &lt;pipeName&gt; connecting via NamedPipe
    /// to UninstallerAutomatizer.exe using the exact UTF-8 newline protocol:
    /// Server -> UI: INIT|&lt;isDaemon&gt;|&lt;target&gt;|&lt;hideWindows&gt;, LOG|&lt;sec&gt;|&lt;kind&gt;|&lt;msg&gt;, DONE|&lt;exitCode&gt;|&lt;kind&gt;
    /// UI -> Server: ABORT, PAUSE, RESUME, SHOW_WINDOWS, HIDE_WINDOWS
    /// </summary>
    public partial class AutomatizerStatusViewModel : ObservableObject, IDisposable
    {
        private NamedPipeClientStream? _pipeClient;
        private StreamWriter? _writer;
        private CancellationTokenSource? _cts;
        private readonly object _writeLock = new();
        private bool _disposed;

        public ObservableCollection<AutomatizerLogEntry> LogEntries { get; } = new();

        [ObservableProperty] private bool _isConnected;
        [ObservableProperty] private bool _isDaemon;
        [ObservableProperty] private string _targetName = string.Empty;
        [ObservableProperty] private bool _hideAutomatizedWindows;
        [ObservableProperty] private bool _isPaused;
        [ObservableProperty] private bool _isFinished;
        [ObservableProperty] private int _exitCode;
        [ObservableProperty] private string _statusSummary = "Connecting to UninstallerAutomatizer...";

        public event EventHandler<int>? AutomationFinished;

        public async Task ConnectAsync(string pipeName, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(pipeName))
                throw new ArgumentException("Pipe name cannot be empty.", nameof(pipeName));

            _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _pipeClient = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);

            try
            {
                await _pipeClient.ConnectAsync(10000, _cts.Token).ConfigureAwait(false);
                lock (_writeLock)
                {
                    _writer = new StreamWriter(_pipeClient, new UTF8Encoding(false), 1024, leaveOpen: true)
                    {
                        AutoFlush = true
                    };
                }
                IsConnected = true;
                StatusSummary = "Connected. Automating uninstaller...";
                _ = Task.Run(() => ReadLoopAsync(_cts.Token), _cts.Token);
            }
            catch (Exception ex)
            {
                StatusSummary = "Failed to connect: " + ex.Message;
                IsFinished = true;
                AutomationFinished?.Invoke(this, -1);
            }
        }

        [RelayCommand]
        public void TogglePause()
        {
            if (IsPaused)
            {
                SendCommand("RESUME");
                IsPaused = false;
                StatusSummary = "Automation resumed.";
            }
            else
            {
                SendCommand("PAUSE");
                IsPaused = true;
                StatusSummary = "Automation paused.";
            }
        }

        [RelayCommand]
        public void ToggleWindowVisibility()
        {
            if (HideAutomatizedWindows)
            {
                SendCommand("SHOW_WINDOWS");
                HideAutomatizedWindows = false;
            }
            else
            {
                SendCommand("HIDE_WINDOWS");
                HideAutomatizedWindows = true;
            }
        }

        [RelayCommand]
        public void Abort()
        {
            SendCommand("ABORT");
            StatusSummary = "Abort requested...";
        }

        public void ProcessProtocolLine(string line)
        {
            if (string.IsNullOrWhiteSpace(line))
                return;

            var parts = line.Split('|', 4);
            if (parts.Length == 0) return;

            switch (parts[0].ToUpperInvariant())
            {
                case "INIT" when parts.Length >= 4:
                    IsDaemon = bool.TryParse(parts[1], out var d) && d;
                    TargetName = Unescape(parts[2]);
                    HideAutomatizedWindows = bool.TryParse(parts[3], out var h) && h;
                    StatusSummary = string.IsNullOrEmpty(TargetName)
                        ? "Automatizer active"
                        : $"Automating: {TargetName}";
                    break;

                case "LOG" when parts.Length >= 4:
                    var sec = int.TryParse(parts[1], out var s) ? s : 0;
                    var kind = parts[2];
                    var msg = Unescape(parts[3]);
                    LogEntries.Add(new AutomatizerLogEntry(sec, kind, msg));
                    StatusSummary = msg;
                    break;

                case "DONE" when parts.Length >= 3:
                    ExitCode = int.TryParse(parts[1], out var code) ? code : 0;
                    IsFinished = true;
                    StatusSummary = $"Finished ({parts[2]}, exit code {ExitCode})";
                    AutomationFinished?.Invoke(this, ExitCode);
                    break;
            }
        }

        private async Task ReadLoopAsync(CancellationToken ct)
        {
            if (_pipeClient == null) return;
            try
            {
                using var reader = new StreamReader(_pipeClient, new UTF8Encoding(false), false, 1024, leaveOpen: true);
                while (!ct.IsCancellationRequested && _pipeClient.IsConnected)
                {
                    var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                    if (line == null) break;
                    ProcessProtocolLine(line);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                StatusSummary = "Pipe closed: " + ex.Message;
            }
            finally
            {
                IsConnected = false;
                if (!IsFinished)
                {
                    IsFinished = true;
                    AutomationFinished?.Invoke(this, ExitCode);
                }
            }
        }

        private void SendCommand(string command)
        {
            lock (_writeLock)
            {
                try
                {
                    if (_pipeClient is { IsConnected: true } && _writer != null)
                        _writer.WriteLine(command);
                }
                catch
                {
                    IsConnected = false;
                }
            }
        }

        private static string Unescape(string s) => (s ?? string.Empty).Replace("\\n", Environment.NewLine);

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _cts?.Cancel();
            lock (_writeLock)
            {
                try { _writer?.Dispose(); } catch { }
                try { _pipeClient?.Dispose(); } catch { }
            }
            _cts?.Dispose();
        }
    }
}
