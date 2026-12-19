using System.Globalization;
using System.Resources;

namespace BulkCrapUninstaller.Application.Resources
{
    /// <summary>
    /// Accessor for extracted 22-language UI strings from legacy Forms and Controls.
    /// Keys follow the pattern "FormName.ControlName.Text" or "FormName.Title".
    /// </summary>
    public static class UiStrings
    {
        private static ResourceManager? _resourceManager;

        public static ResourceManager ResourceManager =>
            _resourceManager ??= new ResourceManager("BulkCrapUninstaller.Application.Resources.UiStrings", typeof(UiStrings).Assembly);

        public static CultureInfo? Culture { get; set; }

        public static string GetString(string key, string? fallback = null, CultureInfo? culture = null)
        {
            var value = ResourceManager.GetString(key, culture ?? Culture);
            if (!string.IsNullOrEmpty(value))
                return value;

            if (culture != null)
            {
                value = ResourceManager.GetString(key, CultureInfo.InvariantCulture);
                if (!string.IsNullOrEmpty(value))
                    return value;
            }

            return fallback ?? key;
        }
    }
}
