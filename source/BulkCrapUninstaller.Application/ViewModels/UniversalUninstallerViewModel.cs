using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BulkCrapUninstaller.Application.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BulkCrapUninstaller.Application.ViewModels
{
    /// <summary>
    /// ViewModel for FluentUninstaller.exe --universal-uninstaller "&lt;dir&gt;" mode.
    /// Returns exit codes matching legacy UniversalUninstaller: 0 = OK, 1 = Aborted by user, 11 = Invalid args, 161 = Delete failed.
    /// </summary>
    public partial class UniversalUninstallerViewModel : ObservableObject
    {
        public const int ExitCodeOk = 0;
        public const int ExitCodeCancelled = 1;
        public const int ExitCodeInvalidArgs = 11;
        public const int ExitCodeDeleteFailed = 161;

        public ObservableCollection<DirectoryTreeNode> RootNodes { get; } = new();

        [ObservableProperty] private string _targetDirectory = string.Empty;
        [ObservableProperty] private bool _isScanning;
        [ObservableProperty] private bool _isDeleting;
        [ObservableProperty] private string _statusMessage = string.Empty;
        [ObservableProperty] private int _exitCode = ExitCodeCancelled;

        public event EventHandler<int>? Completed;

        public async Task LoadDirectoryAsync(string directoryPath, CancellationToken cancellationToken = default)
        {
            TargetDirectory = directoryPath;
            RootNodes.Clear();

            if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
            {
                StatusMessage = $"Directory does not exist: {directoryPath}";
                ExitCode = ExitCodeInvalidArgs;
                return;
            }

            IsScanning = true;
            try
            {
                var rootNode = await Task.Run(() => BuildTree(new DirectoryInfo(directoryPath), cancellationToken), cancellationToken).ConfigureAwait(false);
                RootNodes.Add(rootNode);
                StatusMessage = $"Ready to uninstall directory: {directoryPath}";
            }
            catch (Exception ex)
            {
                StatusMessage = ex.Message;
            }
            finally
            {
                IsScanning = false;
            }
        }

        [RelayCommand]
        public async Task DeleteSelectedAsync()
        {
            if (IsDeleting) return;
            IsDeleting = true;
            StatusMessage = "Deleting selected items...";

            try
            {
                var targets = CollectSelectedPaths(RootNodes).ToList();
                await Task.Run(() =>
                {
                    foreach (var node in targets)
                    {
                        if (node.IsDirectory)
                        {
                            var di = new DirectoryInfo(node.FullPath);
                            if (di.Exists)
                                RecursiveDelete(di);
                        }
                        else
                        {
                            var fi = new FileInfo(node.FullPath);
                            if (fi.Exists)
                            {
                                fi.Attributes &= ~FileAttributes.ReadOnly;
                                fi.Delete();
                            }
                        }
                    }
                }).ConfigureAwait(false);

                ExitCode = ExitCodeOk;
                StatusMessage = "Deletion completed.";
                Completed?.Invoke(this, ExitCodeOk);
            }
            catch (Exception ex)
            {
                ExitCode = ExitCodeDeleteFailed;
                StatusMessage = $"Deletion failed: {ex.Message}";
                Completed?.Invoke(this, ExitCodeDeleteFailed);
            }
            finally
            {
                IsDeleting = false;
            }
        }

        [RelayCommand]
        public void Cancel()
        {
            ExitCode = ExitCodeCancelled;
            Completed?.Invoke(this, ExitCodeCancelled);
        }

        private static DirectoryTreeNode BuildTree(DirectoryInfo dir, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var node = new DirectoryTreeNode(dir.FullName, dir.Name, isDirectory: true);

            try
            {
                foreach (var subDir in dir.GetDirectories())
                    node.Children.Add(BuildTree(subDir, ct));

                foreach (var file in dir.GetFiles())
                    node.Children.Add(new DirectoryTreeNode(file.FullName, file.Name, isDirectory: false, file.Length));
            }
            catch
            {
                // Skip inaccessible subdirectories
            }

            return node;
        }

        private static IEnumerable<DirectoryTreeNode> CollectSelectedPaths(IEnumerable<DirectoryTreeNode> nodes)
        {
            foreach (var node in nodes)
            {
                if (node.IsSelected && (!node.IsDirectory || AllChildrenSelected(node)))
                {
                    yield return node;
                }
                else if (node.IsDirectory)
                {
                    foreach (var child in CollectSelectedPaths(node.Children))
                        yield return child;
                }
            }
        }

        private static bool AllChildrenSelected(DirectoryTreeNode node)
        {
            return node.Children.All(c => c.IsSelected && (!c.IsDirectory || AllChildrenSelected(c)));
        }

        private static void RecursiveDelete(DirectoryInfo baseDir)
        {
            if (!baseDir.Exists) return;

            foreach (var info in baseDir.GetFileSystemInfos())
            {
                info.Attributes &= ~FileAttributes.ReadOnly;
                if (info is DirectoryInfo sub)
                    RecursiveDelete(sub);
                else
                    info.Delete();
            }

            baseDir.Attributes &= ~FileAttributes.ReadOnly;
            baseDir.Delete();
        }
    }
}
