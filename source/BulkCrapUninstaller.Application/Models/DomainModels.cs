using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using Klocman.Localising;
using UninstallTools;
using UninstallTools.Junk.Confidence;
using UninstallTools.Junk.Containers;
using UninstallTools.Startup;
using UninstallTools.Startup.Browser;
using UninstallTools.Startup.Normal;
using UninstallTools.Startup.Service;
using UninstallTools.Startup.Task;
using UninstallTools.Uninstaller;

namespace BulkCrapUninstaller.Application.Models
{
    public enum PropertyCategory
    {
        Overview,
        FileInfo,
        Registry,
        Certificate
    }

    public sealed record PropertyItem(string Name, string Value);

    public partial class JunkItemModel : ObservableObject
    {
        public JunkItemModel(IJunkResult junk)
        {
            Junk = junk;
            ConfidenceLevel = junk.Confidence?.GetConfidence() ?? ConfidenceLevel.Unknown;
            RawConfidence = junk.Confidence?.GetRawConfidence() ?? 0;
            SafetyText = ConfidenceLevel.GetLocalisedName();
            DisplayPath = junk.GetDisplayName() ?? string.Empty;
            CategoryName = junk.Source?.CategoryName ?? Klocman.Resources.CommonStrings.Unknown;
            ApplicationName = !string.IsNullOrEmpty(junk.Application?.DisplayName)
                ? junk.Application.DisplayName
                : (!string.IsNullOrEmpty(junk.Source?.CategoryName)
                    ? junk.Source.CategoryName
                    : Resources.Localisable.NotAvailable);
            LongDescription = junk.ToLongString() ?? DisplayPath;
        }

        public IJunkResult Junk { get; }
        public ConfidenceLevel ConfidenceLevel { get; }
        public int RawConfidence { get; }
        public string SafetyText { get; }
        public string DisplayPath { get; }
        public string CategoryName { get; }
        public string ApplicationName { get; }
        public string LongDescription { get; }
        public bool IsLowConfidence => RawConfidence < 0;
        public bool IsFileSystem => Junk is FileSystemJunk;

        [ObservableProperty] private bool _isSelected;
    }

    public enum StartupFilterCategory
    {
        All = 0,
        NormalStartup = 1,
        ScheduledTasks = 2,
        BrowserHelpers = 3,
        Services = 4
    }

    public partial class StartupItemModel : ObservableObject
    {
        public StartupItemModel(StartupEntryBase entry)
        {
            Entry = entry;
            Category = entry switch
            {
                StartupEntry => StartupFilterCategory.NormalStartup,
                TaskEntry => StartupFilterCategory.ScheduledTasks,
                BrowserHelperEntry => StartupFilterCategory.BrowserHelpers,
                ServiceEntry => StartupFilterCategory.Services,
                _ => StartupFilterCategory.All
            };
            Refresh();
        }

        public StartupEntryBase Entry { get; }
        public StartupFilterCategory Category { get; }
        public bool IsNormalStartup => Entry is StartupEntry;
        public bool CanMoveToRegistry => Entry is StartupEntry se && !se.IsRegKey;

        [ObservableProperty] private string _programName = string.Empty;
        [ObservableProperty] private string _command = string.Empty;
        [ObservableProperty] private string _commandFilePath = string.Empty;
        [ObservableProperty] private string _fullLongName = string.Empty;
        [ObservableProperty] private bool _disabled;
        [ObservableProperty] private bool _isEnabled;
        [ObservableProperty] private bool _allUsers;
        [ObservableProperty] private string _statusText = string.Empty;
        [ObservableProperty] private string _categoryDisplayName = string.Empty;

        public void Refresh()
        {
            ProgramName = Entry.ProgramName ?? string.Empty;
            Command = Entry.Command ?? string.Empty;
            CommandFilePath = Entry.CommandFilePath ?? string.Empty;
            FullLongName = Entry.FullLongName ?? string.Empty;
            Disabled = Entry.Disabled;
            IsEnabled = !Entry.Disabled;
            AllUsers = Entry is StartupEntry se && se.AllUsers;
            StatusText = IsEnabled
                ? Resources.UiStrings.GetString("UI.Startup.StatusEnabled", "Enabled")
                : Resources.UiStrings.GetString("UI.Startup.StatusDisabled", "Disabled");
            CategoryDisplayName = Category switch
            {
                StartupFilterCategory.NormalStartup => Resources.UiStrings.GetString("UI.Startup.CatNormal", "Normal Startup"),
                StartupFilterCategory.ScheduledTasks => Resources.UiStrings.GetString("UI.Startup.CatTasks", "Scheduled Tasks"),
                StartupFilterCategory.BrowserHelpers => Resources.UiStrings.GetString("UI.Startup.CatBrowser", "Browser Helpers"),
                StartupFilterCategory.Services => Resources.UiStrings.GetString("UI.Startup.CatServices", "Services"),
                _ => Resources.UiStrings.GetString("UI.Startup.CatAll", "All")
            };
        }
    }

    public partial class RelatedAppItem : ObservableObject
    {
        public RelatedAppItem(ApplicationUninstallerEntry entry, IReadOnlyList<ApplicationUninstallerEntry> relatedTo)
        {
            Entry = entry;
            RelatedTo = relatedTo;
            DisplayName = entry.DisplayName ?? string.Empty;
            Publisher = entry.Publisher ?? string.Empty;
            RelatedToNames = string.Join(", ", relatedTo.Select(x => x.DisplayName));
        }

        public ApplicationUninstallerEntry Entry { get; }
        public IReadOnlyList<ApplicationUninstallerEntry> RelatedTo { get; }
        public string DisplayName { get; }
        public string Publisher { get; }
        public string RelatedToNames { get; }

        [ObservableProperty] private bool _isSelected;
    }

    public partial class BulkUninstallItemModel : ObservableObject
    {
        public BulkUninstallItemModel(BulkUninstallEntry entry)
        {
            Entry = entry;
            Refresh();
        }

        public BulkUninstallEntry Entry { get; }

        [ObservableProperty] private int _id;
        [ObservableProperty] private string _displayName = string.Empty;
        [ObservableProperty] private UninstallStatus _status;
        [ObservableProperty] private string _statusText = string.Empty;
        [ObservableProperty] private bool _isSilentPossible;
        [ObservableProperty] private string _isSilentText = string.Empty;
        [ObservableProperty] private bool _isSelected = true;
        [ObservableProperty] private string _errorMessage = string.Empty;

        public void Refresh()
        {
            Id = Entry.Id;
            DisplayName = Entry.UninstallerEntry.DisplayName ?? string.Empty;
            Status = Entry.CurrentStatus;
            StatusText = Entry.CurrentStatus.GetLocalisedName();
            IsSilentPossible = Entry.IsSilentPossible;
            IsSilentText = Klocman.Extensions.BooleanTools.ToYesNo(Entry.IsSilentPossible);
            ErrorMessage = Entry.CurrentError?.Message ?? string.Empty;
        }
    }

    public sealed record RunningProcessItem(
        int ProcessId,
        string ProcessName,
        string? MainWindowTitle,
        string? ExecutablePath);

    public partial class DirectoryTreeNode : ObservableObject
    {
        public DirectoryTreeNode(string fullPath, string name, bool isDirectory, long sizeBytes = 0)
        {
            FullPath = fullPath;
            Name = name;
            IsDirectory = isDirectory;
            SizeBytes = sizeBytes;
        }

        public string FullPath { get; }
        public string Name { get; }
        public bool IsDirectory { get; }
        public long SizeBytes { get; }
        public ObservableCollection<DirectoryTreeNode> Children { get; } = new();

        [ObservableProperty] private bool _isSelected = true;

        partial void OnIsSelectedChanged(bool value)
        {
            foreach (var child in Children)
                child.IsSelected = value;
        }
    }
}
