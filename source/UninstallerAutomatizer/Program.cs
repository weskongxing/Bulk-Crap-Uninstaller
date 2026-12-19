/*
    Copyright (c) 2017 Marcin Szeniak (https://github.com/Klocman/)
    Apache License Version 2.0
*/

using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Klocman;
using Microsoft.Win32.Interop;

namespace UninstallerAutomatizer
{
    /// <summary>
    /// UninstallerAutomatizer.exe UninstallerType [/K] UninstallCommand
    /// Headless UIA3 automation engine with optional NamedPipe UI bridge to FluentUninstaller.exe --automatizer-ui &lt;pipe&gt;.
    /// </summary>
    internal static class Program
    {
        public static readonly string AutomatizerProcessName = Process.GetCurrentProcess().ProcessName;

        public static ResultWin32 ReturnValue { get; set; } = ResultWin32.ERROR_SUCCESS;

        [STAThread]
        private static int Main()
        {
            Klocman.Tools.SatelliteAssemblyResolver.Install();

            using (LogWriter.StartLogging())
            {
                var startTime = Process.GetCurrentProcess().StartTime.ToUniversalTime();
                var handler = new UninstallHandler();
                using var completionEvent = new ManualResetEventSlim(false);
                var finalKind = UninstallHandlerUpdateKind.Succeeded;

                using var uiBridge = AutomatizerUiPipeBridge.TryStart(handler);

                handler.StatusUpdate += (_, args) =>
                {
                    var elapsedSec = (int)Math.Round((DateTime.UtcNow - startTime).TotalSeconds);
                    if (!string.IsNullOrEmpty(args.Message))
                    {
                        Console.WriteLine($"[{elapsedSec}s] {args.Message}");
                    }

                    uiBridge?.SendLog(elapsedSec, args.UpdateKind, args.Message ?? string.Empty);

                    if (args.UpdateKind is UninstallHandlerUpdateKind.Succeeded or UninstallHandlerUpdateKind.Failed)
                    {
                        finalKind = args.UpdateKind;
                        completionEvent.Set();
                    }
                };

                handler.Start();
                uiBridge?.SendInit(handler.IsDaemon, handler.UninstallTarget ?? string.Empty, AutomatedUninstallManager.HideAutomatizedWindows);

                completionEvent.Wait();

                uiBridge?.SendDone((int)ReturnValue, finalKind);
                return (int)ReturnValue;
            }
        }

        /// <summary>
        /// Optional bidirectional NamedPipe bridge connecting to FluentUninstaller.exe --automatizer-ui &lt;pipeName&gt;.
        /// Protocol (UTF-8 newline-delimited):
        ///   Server -> UI:
        ///     INIT|&lt;isDaemon&gt;|&lt;target&gt;|&lt;hideWindows&gt;
        ///     LOG|&lt;elapsedSeconds&gt;|&lt;Normal|Succeeded|Failed&gt;|&lt;escapedMessage&gt;
        ///     DONE|&lt;exitCode&gt;|&lt;Succeeded|Failed&gt;
        ///   UI -> Server:
        ///     ABORT
        ///     PAUSE
        ///     RESUME
        ///     SHOW_WINDOWS
        ///     HIDE_WINDOWS
        /// </summary>
        private sealed class AutomatizerUiPipeBridge : IDisposable
        {
            private readonly NamedPipeServerStream _pipeServer;
            private readonly CancellationTokenSource _cts = new();
            private readonly object _writeLock = new();
            private readonly System.Collections.Generic.Queue<string> _pendingLines = new();
            private StreamWriter _writer;
            private volatile bool _connected;
            private Process _uiProcess;

            private AutomatizerUiPipeBridge(NamedPipeServerStream pipeServer, Process uiProcess)
            {
                _pipeServer = pipeServer;
                _uiProcess = uiProcess;
                _ = Task.Run(AcceptAndReadLoopAsync);
            }

            public static AutomatizerUiPipeBridge TryStart(UninstallHandler handler)
            {
                try
                {
                    var rawArgs = Environment.GetCommandLineArgs().Skip(1);
                    if (rawArgs.Any(a => a.Equals("--no-ui", StringComparison.OrdinalIgnoreCase)))
                        return null;

                    var baseDir = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
                    var hostExe = Path.Combine(baseDir, "FluentUninstaller.exe");
                    if (!File.Exists(hostExe))
                        return null;

                    var pipeName = $"FU-Automatizer-UI-{Environment.ProcessId}-{Guid.NewGuid():N}";
                    var server = new NamedPipeServerStream(
                        pipeName,
                        PipeDirection.InOut,
                        1,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous);

                    var psi = new ProcessStartInfo(hostExe) { UseShellExecute = false };
                    psi.ArgumentList.Add("--automatizer-ui");
                    psi.ArgumentList.Add(pipeName);

                    var proc = Process.Start(psi);
                    if (proc == null)
                    {
                        server.Dispose();
                        return null;
                    }

                    var bridge = new AutomatizerUiPipeBridge(server, proc) { _handler = handler };
                    return bridge;
                }
                catch (Exception ex)
                {
                    Console.WriteLine("Failed to launch Automatizer UI host (continuing headless): " + ex.Message);
                    return null;
                }
            }

            private UninstallHandler _handler;

            private async Task AcceptAndReadLoopAsync()
            {
                try
                {
                    await _pipeServer.WaitForConnectionAsync(_cts.Token).ConfigureAwait(false);
                    lock (_writeLock)
                    {
                        _writer = new StreamWriter(_pipeServer, new UTF8Encoding(false), 1024, leaveOpen: true)
                        {
                            AutoFlush = true
                        };
                        _connected = true;
                        while (_pendingLines.Count > 0)
                        {
                            _writer.WriteLine(_pendingLines.Dequeue());
                        }
                    }

                    using var reader = new StreamReader(_pipeServer, new UTF8Encoding(false), false, 1024, leaveOpen: true);
                    while (!_cts.IsCancellationRequested && _pipeServer.IsConnected)
                    {
                        var line = await reader.ReadLineAsync(_cts.Token).ConfigureAwait(false);
                        if (line == null) break;
                        HandleCommand(line.Trim());
                    }
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception ex)
                {
                    Console.WriteLine("Automatizer UI pipe disconnected: " + ex.Message);
                }
                finally
                {
                    _connected = false;
                }
            }

            private void HandleCommand(string command)
            {
                switch (command.ToUpperInvariant())
                {
                    case "ABORT":
                        _handler?.Abort();
                        break;
                    case "PAUSE":
                        try { _handler?.Pause(); } catch (NotImplementedException) { }
                        break;
                    case "RESUME":
                        try { _handler?.Resume(); } catch (NotImplementedException) { }
                        break;
                    case "SHOW_WINDOWS":
                        AutomatedUninstallManager.HideAutomatizedWindows = false;
                        break;
                    case "HIDE_WINDOWS":
                        AutomatedUninstallManager.HideAutomatizedWindows = true;
                        break;
                }
            }

            public void SendInit(bool isDaemon, string target, bool hideWindows)
            {
                WriteLineSafe($"INIT|{isDaemon}|{Escape(target)}|{hideWindows}");
            }

            public void SendLog(int elapsedSeconds, UninstallHandlerUpdateKind kind, string message)
            {
                WriteLineSafe($"LOG|{elapsedSeconds}|{kind}|{Escape(message)}");
            }

            public void SendDone(int exitCode, UninstallHandlerUpdateKind kind)
            {
                WriteLineSafe($"DONE|{exitCode}|{kind}");
                // Give the WinUI client a brief moment to read DONE before tearing down the pipe
                if (_connected)
                    Thread.Sleep(250);
            }

            private void WriteLineSafe(string line)
            {
                lock (_writeLock)
                {
                    if (!_connected)
                    {
                        if (_pendingLines.Count < 256)
                            _pendingLines.Enqueue(line);
                        return;
                    }
                    try
                    {
                        if (_pipeServer.IsConnected && _writer != null)
                            _writer.WriteLine(line);
                    }
                    catch
                    {
                        _connected = false;
                    }
                }
            }

            private static string Escape(string s)
            {
                return (s ?? string.Empty).Replace("\r\n", "\\n").Replace("\n", "\\n").Replace("\r", "\\n");
            }

            public void Dispose()
            {
                _cts.Cancel();
                lock (_writeLock)
                {
                    _connected = false;
                    try { _writer?.Dispose(); } catch { }
                    try { _pipeServer?.Dispose(); } catch { }
                }
                try { _uiProcess?.Dispose(); } catch { }
                _cts.Dispose();
            }
        }
    }
}
