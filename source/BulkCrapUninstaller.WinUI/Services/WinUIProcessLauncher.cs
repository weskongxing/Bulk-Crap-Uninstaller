using System.Diagnostics;
using System.Net.NetworkInformation;
using BulkCrapUninstaller.Application.Abstractions;
using Klocman.Tools;

namespace BulkCrapUninstaller.WinUI.Services;

public sealed class WinUIProcessLauncher : IProcessLauncher
{
    public bool StartProcess(string fileName, string? arguments = null, bool useShellExecute = true, string? workingDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            return false;

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments ?? string.Empty,
                UseShellExecute = useShellExecute
            };
            if (!string.IsNullOrWhiteSpace(workingDirectory) && Directory.Exists(workingDirectory))
            {
                psi.WorkingDirectory = workingDirectory;
            }

            Process.Start(psi);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public async Task<int> StartAndWaitAsync(
        string fileName,
        string? arguments = null,
        string? workingDirectory = null,
        CancellationToken cancellationToken = default)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments ?? string.Empty,
            UseShellExecute = true
        };
        if (!string.IsNullOrWhiteSpace(workingDirectory) && Directory.Exists(workingDirectory))
        {
            psi.WorkingDirectory = workingDirectory;
        }

        using var process = Process.Start(psi);
        if (process == null)
            return -1;

        await process.WaitForExitAsync(cancellationToken);
        return process.ExitCode;
    }

    public bool OpenUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return false;

        return StartProcess(url, useShellExecute: true);
    }

    public bool OpenFolder(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;

        var target = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
        if (string.IsNullOrWhiteSpace(target) || !Directory.Exists(target))
            return false;

        return StartProcess("explorer.exe", $"\"{target}\"", useShellExecute: true);
    }

    public bool OpenExplorerFocusedOn(string fileOrFolderPath)
    {
        if (string.IsNullOrWhiteSpace(fileOrFolderPath))
            return false;

        if (File.Exists(fileOrFolderPath) || Directory.Exists(fileOrFolderPath))
        {
            return StartProcess("explorer.exe", $"/select,\"{fileOrFolderPath}\"", useShellExecute: true);
        }

        return OpenFolder(fileOrFolderPath);
    }

    public bool OpenRegeditAt(string registryPath)
    {
        if (string.IsNullOrWhiteSpace(registryPath))
            return false;

        try
        {
            RegistryTools.OpenRegKeyInRegedit(registryPath);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public bool OpenControlPanelApplet(string canonicalName)
    {
        if (string.IsNullOrWhiteSpace(canonicalName))
            return false;

        var normalized = canonicalName.Contains('.', StringComparison.Ordinal)
            ? canonicalName
            : $"Microsoft.{canonicalName}";

        if (StartProcess("control.exe", $"/name {normalized}", useShellExecute: true))
            return true;

        if (normalized.Equals("Microsoft.ProgramsAndFeatures", StringComparison.OrdinalIgnoreCase))
            return StartProcess("appwiz.cpl", useShellExecute: true);

        return false;
    }

    public bool TakeOwnershipOfDirectory(string directoryPath)
    {
        if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
            return false;

        try
        {
            var args = $"/c takeown /f \"{directoryPath}\" /r /d y && icacls \"{directoryPath}\" /grant administrators:F /t";
            return StartProcess("cmd.exe", args, useShellExecute: true);
        }
        catch
        {
            return false;
        }
    }

    public bool IsNetworkAvailable()
    {
        try
        {
            return NetworkInterface.GetIsNetworkAvailable();
        }
        catch
        {
            return false;
        }
    }
}
