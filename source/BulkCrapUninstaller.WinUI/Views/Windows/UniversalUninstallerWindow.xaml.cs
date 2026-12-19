using System.Collections.ObjectModel;
using System.Diagnostics;
using BulkCrapUninstaller.Application.Models;
using BulkCrapUninstaller.WinUI.Helpers;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace BulkCrapUninstaller.WinUI.Views.Windows;

/// <summary>
/// Fluent TreeView host window for `FluentUninstaller.exe --universal-uninstaller "&lt;dir&gt;"`.
/// Returns exit codes matching legacy UniversalUninstaller: 0 (ok), 1 (cancelled), 11 (invalid args), 161 (failed).
/// </summary>
public sealed partial class UniversalUninstallerWindow : Window
{
    private readonly string _directoryPath;
    private readonly ObservableCollection<DirectoryTreeNode> _roots = new();

    public int ExitCode { get; private set; } = 1; // Default cancelled if closed via X button

    public UniversalUninstallerWindow(string directoryPath)
    {
        _directoryPath = directoryPath;
        InitializeComponent();

        Win32Interop.ApplyAppIcon(this);
        TitleBarHelper.Configure(this, AppTitleBar, tall: false);

        var appWindow = Win32Interop.GetAppWindow(this);
        appWindow.Resize(new SizeInt32(680, 580));

        TargetDirectoryText.Text = directoryPath;
        FilesTreeView.ItemsSource = _roots;

        LoadDirectoryTree();
    }

    private void LoadDirectoryTree()
    {
        _roots.Clear();
        if (string.IsNullOrWhiteSpace(_directoryPath) || !Directory.Exists(_directoryPath))
        {
            ExitCode = 11;
            StatusBanner.Severity = Microsoft.UI.Xaml.Controls.InfoBarSeverity.Error;
            StatusBanner.Message = "Target directory does not exist or path is invalid.";
            DeleteButton.IsEnabled = false;
            return;
        }

        try
        {
            var rootInfo = new DirectoryInfo(_directoryPath);
            var rootNode = BuildTreeNode(rootInfo, depth: 0);
            _roots.Add(rootNode);
        }
        catch (Exception ex)
        {
            StatusBanner.Severity = Microsoft.UI.Xaml.Controls.InfoBarSeverity.Error;
            StatusBanner.Message = $"Failed to enumerate directory: {ex.Message}";
            ExitCode = 161;
        }
    }

    private static DirectoryTreeNode BuildTreeNode(DirectoryInfo dir, int depth)
    {
        var node = new DirectoryTreeNode(dir.FullName, dir.Name, isDirectory: true);
        if (depth > 16) return node;

        try
        {
            foreach (var sub in dir.GetDirectories().OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase))
            {
                node.Children.Add(BuildTreeNode(sub, depth + 1));
            }

            foreach (var file in dir.GetFiles().OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
            {
                node.Children.Add(new DirectoryTreeNode(file.FullName, file.Name, isDirectory: false, file.Length));
            }
        }
        catch
        {
            // Skip inaccessible subdirectories.
        }

        return node;
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var root in _roots)
            root.IsSelected = true;
    }

    private void SelectNone_Click(object sender, RoutedEventArgs e)
    {
        foreach (var root in _roots)
            root.IsSelected = false;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        ExitCode = 1;
        Close();
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        DeleteButton.IsEnabled = false;
        BusyRing.Visibility = Visibility.Visible;
        BusyRing.IsActive = true;

        var failed = false;
        try
        {
            await Task.Run(() =>
            {
                foreach (var root in _roots)
                {
                    if (!DeleteCheckedRecursive(root))
                        failed = true;
                }
            });

            ExitCode = failed ? 161 : 0;
            Close();
        }
        catch (Exception ex)
        {
            StatusBanner.Severity = Microsoft.UI.Xaml.Controls.InfoBarSeverity.Error;
            StatusBanner.Message = $"Delete failed: {ex.Message}";
            ExitCode = 161;
            DeleteButton.IsEnabled = true;
            BusyRing.IsActive = false;
            BusyRing.Visibility = Visibility.Collapsed;
        }
    }

    private static bool DeleteCheckedRecursive(DirectoryTreeNode node)
    {
        var ok = true;

        if (node.IsDirectory)
        {
            foreach (var child in node.Children)
            {
                if (!DeleteCheckedRecursive(child))
                    ok = false;
            }

            if (node.IsSelected && Directory.Exists(node.FullPath))
            {
                try
                {
                    var di = new DirectoryInfo(node.FullPath);
                    if (!di.GetFileSystemInfos().Any())
                    {
                        di.Attributes &= ~FileAttributes.ReadOnly;
                        di.Delete(false);
                    }
                    else if (node.Children.All(c => c.IsSelected))
                    {
                        di.Attributes &= ~FileAttributes.ReadOnly;
                        var sw = Stopwatch.StartNew();
                        while (di.Exists && di.GetFileSystemInfos().Any() && sw.Elapsed < TimeSpan.FromSeconds(5))
                            Thread.Sleep(50);
                        if (di.Exists)
                            di.Delete(true);
                    }
                }
                catch
                {
                    ok = false;
                }
            }
        }
        else if (node.IsSelected && File.Exists(node.FullPath))
        {
            try
            {
                var fi = new FileInfo(node.FullPath);
                fi.Attributes &= ~FileAttributes.ReadOnly;
                fi.Delete();
            }
            catch
            {
                ok = false;
            }
        }

        return ok;
    }
}
