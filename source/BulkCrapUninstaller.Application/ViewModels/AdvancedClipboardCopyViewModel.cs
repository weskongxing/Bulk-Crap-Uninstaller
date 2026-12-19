using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BulkCrapUninstaller.Application.Abstractions;
using BulkCrapUninstaller.Application.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UninstallTools;

namespace BulkCrapUninstaller.Application.ViewModels
{
    public partial class AdvancedClipboardCopyViewModel : ObservableObject
    {
        private readonly IClipboardService _clipboardService;
        private IReadOnlyList<ApplicationUninstallerEntry> _targets = Array.Empty<ApplicationUninstallerEntry>();

        public AdvancedClipboardCopyViewModel(IClipboardService clipboardService)
        {
            _clipboardService = clipboardService ?? throw new ArgumentNullException(nameof(clipboardService));
        }

        public IReadOnlyList<ClipboardCopyToken> AvailableTokens => AdvancedClipboardFormatter.Tokens;

        [ObservableProperty] private string _patternText = "{DisplayName} - {Publisher} ({DisplayVersion})";
        [ObservableProperty] private bool _unescapePattern = true;
        [ObservableProperty] private string _previewResult = string.Empty;

        public void LoadTargets(IEnumerable<ApplicationUninstallerEntry> targets)
        {
            _targets = targets.ToList();
            RefreshPreview();
        }

        partial void OnPatternTextChanged(string value) => RefreshPreview();
        partial void OnUnescapePatternChanged(bool value) => RefreshPreview();

        [RelayCommand]
        public void InsertToken(ClipboardCopyToken? token)
        {
            if (token == null) return;
            PatternText += token.Placeholder;
        }

        [RelayCommand]
        public async Task CopyResultAsync()
        {
            if (!string.IsNullOrEmpty(PreviewResult))
                await _clipboardService.SetTextAsync(PreviewResult).ConfigureAwait(false);
        }

        private void RefreshPreview()
        {
            try
            {
                PreviewResult = AdvancedClipboardFormatter.FormatEntries(PatternText, _targets, UnescapePattern);
            }
            catch (Exception ex)
            {
                PreviewResult = ex.Message;
            }
        }
    }
}
