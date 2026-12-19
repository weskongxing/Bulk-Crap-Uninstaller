using System;
using System.Collections.Generic;
using BulkCrapUninstaller.Application.Configuration;
using BulkCrapUninstaller.Application.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using UninstallTools;

namespace BulkCrapUninstaller.Application.Models
{
    /// <summary>
    /// Observable presentation wrapper for ApplicationUninstallerEntry exposing all 20 columns,
    /// semantic highlighting, grouping keys, and selection state.
    /// </summary>
    public partial class ApplicationListItem : ObservableObject
    {
        public ApplicationListItem(ApplicationUninstallerEntry entry, ApplicationPresentationMapper mapper)
        {
            Entry = entry ?? throw new ArgumentNullException(nameof(entry));
            _mapper = mapper ?? throw new ArgumentNullException(nameof(mapper));
            RefreshPresentation();
        }

        private readonly ApplicationPresentationMapper _mapper;

        public ApplicationUninstallerEntry Entry { get; }

        [ObservableProperty] private bool _isChecked;
        [ObservableProperty] private bool _isSelected;

        // 20 columns
        [ObservableProperty] private string _displayName = string.Empty;
        [ObservableProperty] private string _publisher = string.Empty;
        [ObservableProperty] private string _certificateText = string.Empty;
        [ObservableProperty] private string _displayVersion = string.Empty;
        [ObservableProperty] private DateTime _installDate;
        [ObservableProperty] private string _installDateText = string.Empty;
        [ObservableProperty] private long _sizeKb;
        [ObservableProperty] private string _sizeText = string.Empty;
        [ObservableProperty] private string _startupText = string.Empty;
        [ObservableProperty] private string _is64Text = string.Empty;
        [ObservableProperty] private string _uninstallString = string.Empty;
        [ObservableProperty] private string _aboutUrl = string.Empty;
        [ObservableProperty] private string _installSource = string.Empty;
        [ObservableProperty] private string _installLocation = string.Empty;
        [ObservableProperty] private string _uninstallerKindText = string.Empty;
        [ObservableProperty] private string _systemComponentText = string.Empty;
        [ObservableProperty] private string _integrityText = string.Empty;
        [ObservableProperty] private string _protectedText = string.Empty;
        [ObservableProperty] private string _registryKeyName = string.Empty;
        [ObservableProperty] private string _guidText = string.Empty;
        [ObservableProperty] private string _quietUninstallString = string.Empty;
        [ObservableProperty] private string _customNote = string.Empty;

        [ObservableProperty] private ApplicationHighlightKind _highlightKind;
        [ObservableProperty] private ApplicationHighlightKind _treemapHighlightKind;
        [ObservableProperty] private RgbColor? _highlightColor;
        [ObservableProperty] private RgbColor _treemapColor = RgbColor.White;

        public void RefreshPresentation()
        {
            DisplayName = Entry.DisplayName ?? string.Empty;
            Publisher = Entry.Publisher ?? string.Empty;
            CertificateText = _mapper.GetCertificateText(Entry);
            DisplayVersion = Entry.DisplayVersion ?? string.Empty;
            InstallDate = Entry.InstallDate.Date;
            InstallDateText = _mapper.GetInstallDateText(Entry);
            SizeKb = _mapper.GetSizeKb(Entry);
            SizeText = _mapper.GetSizeText(Entry);
            StartupText = _mapper.GetStartupText(Entry);
            Is64Text = _mapper.GetIs64Text(Entry);
            UninstallString = _mapper.GetCleanedUninstallString(Entry);
            AboutUrl = Entry.AboutUrl ?? string.Empty;
            InstallSource = Entry.InstallSource ?? string.Empty;
            InstallLocation = Entry.InstallLocation ?? string.Empty;
            UninstallerKindText = _mapper.GetUninstallerKindText(Entry);
            SystemComponentText = _mapper.GetBoolYesNo(Entry.SystemComponent);
            IntegrityText = _mapper.GetIntegrityDisplayText(Entry);
            ProtectedText = _mapper.GetBoolYesNo(Entry.IsProtected);
            RegistryKeyName = Entry.RegistryKeyName ?? string.Empty;
            GuidText = _mapper.GetGuidText(Entry);
            QuietUninstallString = _mapper.GetCleanedQuietUninstallString(Entry);
            CustomNote = Entry.CustomNote ?? string.Empty;

            HighlightKind = _mapper.GetHighlightKind(Entry);
            TreemapHighlightKind = _mapper.GetTreemapHighlightKind(Entry);
            HighlightColor = _mapper.GetHighlightColor(Entry);
            TreemapColor = _mapper.GetTreemapColor(Entry);
        }

        public string GetGroupKey(ApplicationColumnId column) => _mapper.GetGroupKey(Entry, column);

        public IComparable? GetSortKey(ApplicationColumnId column) => _mapper.GetSortKey(Entry, column);
    }

    public sealed class ApplicationGroup : ObservableObject
    {
        public ApplicationGroup(string key, IReadOnlyList<ApplicationListItem> items)
        {
            Key = key;
            Items = items;
        }

        public string Key { get; }
        public IReadOnlyList<ApplicationListItem> Items { get; }
        public int Count => Items.Count;
    }
}
