using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography.X509Certificates;
using BulkCrapUninstaller.Application.Models;
using BulkCrapUninstaller.Application.Resources;
using Klocman.Extensions;
using Klocman.IO;
using Klocman.Localising;
using UninstallTools;

namespace BulkCrapUninstaller.Application.Services
{
    public sealed class LocalizedX509Certificate2
    {
        public LocalizedX509Certificate2(X509Certificate2 baseCert)
        {
            BaseCert = baseCert ?? throw new ArgumentNullException(nameof(baseCert));
        }

        private X509Certificate2 BaseCert { get; }

        [LocalisedName(typeof(Localisable), nameof(Localisable.LocalizedX509Certificate2_Archived))]
        public bool Archived => BaseCert.Archived;

        [LocalisedName(typeof(Localisable), nameof(Localisable.LocalizedX509Certificate2_Extensions))]
        public string Extensions =>
            string.Join(", ", BaseCert.Extensions.Cast<X509Extension>().Where(x => x.Oid != null).Select(x => x.Oid!.FriendlyName).ToArray());

        [LocalisedName(typeof(Localisable), nameof(Localisable.LocalizedX509Certificate2_FriendlyName))]
        public string FriendlyName => BaseCert.FriendlyName;

        [LocalisedName(typeof(Localisable), nameof(Localisable.LocalizedX509Certificate2_HasPrivateKey))]
        public bool HasPrivateKey => BaseCert.HasPrivateKey;

        [LocalisedName(typeof(Localisable), nameof(Localisable.LocalizedX509Certificate2_Issuer))]
        public string Issuer => BaseCert.Issuer;

        [LocalisedName(typeof(Localisable), nameof(Localisable.LocalizedX509Certificate2_IssuerName))]
        public string IssuerName => BaseCert.IssuerName.Format(false);

        [LocalisedName(typeof(Localisable), nameof(Localisable.LocalizedX509Certificate2_NotAfter))]
        public DateTime NotAfter => BaseCert.NotAfter;

        [LocalisedName(typeof(Localisable), nameof(Localisable.LocalizedX509Certificate2_NotBefore))]
        public DateTime NotBefore => BaseCert.NotBefore;

        [LocalisedName(typeof(Localisable), nameof(Localisable.LocalizedX509Certificate2_PublicKey))]
        public string PublicKey => BaseCert.PublicKey.Oid?.FriendlyName ?? BaseCert.PublicKey.Oid?.Value ?? string.Empty;

        [LocalisedName(typeof(Localisable), nameof(Localisable.LocalizedX509Certificate2_RawData))]
        public string RawData => BaseCert.RawData.ToHexString();

        [LocalisedName(typeof(Localisable), nameof(Localisable.LocalizedX509Certificate2_SerialNumber))]
        public string SerialNumber => BaseCert.SerialNumber;

        [LocalisedName(typeof(Localisable), nameof(Localisable.LocalizedX509Certificate2_SignatureAlgorithm))]
        public string SignatureAlgorithm => BaseCert.SignatureAlgorithm.FriendlyName ?? string.Empty;

        [LocalisedName(typeof(Localisable), nameof(Localisable.LocalizedX509Certificate2_Subject))]
        public string Subject => BaseCert.Subject;

        [LocalisedName(typeof(Localisable), nameof(Localisable.LocalizedX509Certificate2_SubjectName))]
        public string SubjectName => BaseCert.SubjectName.Format(false);

        [LocalisedName(typeof(Localisable), nameof(Localisable.LocalizedX509Certificate2_Thumbprint))]
        public string Thumbprint => BaseCert.Thumbprint;

        [LocalisedName(typeof(Localisable), nameof(Localisable.LocalizedX509Certificate2_Version))]
        public int Version => BaseCert.Version;
    }

    public interface IAppPropertiesService
    {
        IReadOnlyList<PropertyItem> GetProperties(ApplicationUninstallerEntry entry, PropertyCategory category);
        string FormatPropertiesAsText(ApplicationUninstallerEntry entry, PropertyCategory category);
    }

    public sealed class AppPropertiesService : IAppPropertiesService
    {
        public IReadOnlyList<PropertyItem> GetProperties(ApplicationUninstallerEntry entry, PropertyCategory category)
        {
            if (entry == null) throw new ArgumentNullException(nameof(entry));

            try
            {
                return category switch
                {
                    PropertyCategory.Overview => ExtractOverview(entry),
                    PropertyCategory.FileInfo => ExtractFileInfo(entry),
                    PropertyCategory.Registry => ExtractRegistryInfo(entry),
                    PropertyCategory.Certificate => ExtractCertificateInfo(entry),
                    _ => throw new InvalidOperationException("Selected category is invalid or not supported.")
                };
            }
            catch (Exception ex)
            {
                return new[] { new PropertyItem(Localisable.PropertiesWindow_Table_Error, ex.Message) };
            }
        }

        public string FormatPropertiesAsText(ApplicationUninstallerEntry entry, PropertyCategory category)
        {
            var items = GetProperties(entry, category);
            return string.Join(Environment.NewLine, items.Select(i => $"{i.Name}: {i.Value}"));
        }

        public static string GetLocalizedPropertyName(PropertyInfo property)
        {
            if (property == null) throw new ArgumentNullException(nameof(property));

            var localized = property.GetLocalisedName();
            if (string.IsNullOrEmpty(localized) || string.Equals(localized, property.Name, StringComparison.Ordinal))
            {
                var fallback = UiStrings.GetString($"UI.Prop.{property.Name}", string.Empty);
                if (!string.IsNullOrEmpty(fallback))
                    return fallback;
            }

            return string.IsNullOrEmpty(localized) ? property.Name : localized;
        }

        private static IReadOnlyList<PropertyItem> ExtractOverview(ApplicationUninstallerEntry entry)
        {
            var pairs = typeof(ApplicationUninstallerEntry)
                .GetProperties()
                .Where(p => !string.Equals(p.Name, nameof(ApplicationUninstallerEntry.RatingId), StringComparison.Ordinal))
                .Select(p =>
                {
                    object? val = null;
                    try { val = p.GetValue(entry); } catch { }
                    return new KeyValuePair<string, object?>(GetLocalizedPropertyName(p), val);
                });

            return ConvertToPropertyItems(pairs);
        }

        private static IReadOnlyList<PropertyItem> ExtractFileInfo(ApplicationUninstallerEntry entry)
        {
            if (string.IsNullOrEmpty(entry.UninstallerFullFilename))
                throw new InvalidOperationException(Localisable.PropertiesWindow_Table_ErrorMissingUninstaller);

            if (!File.Exists(entry.UninstallerFullFilename))
            {
                if (entry.UninstallerKind == UninstallerType.Msiexec)
                    throw new NotSupportedException(Localisable.PropertiesWindow_Table_ErrorMsi);
                throw new IOException(Localisable.PropertiesWindow_Table_ErrorDoesntExist);
            }

            var fi = AdvancedFileInfo.FromPath(entry.UninstallerFullFilename);
            var pairs = typeof(AdvancedFileInfo)
                .GetProperties()
                .Select(p => new KeyValuePair<string, object?>(GetLocalizedPropertyName(p), p.GetValue(fi)));

            return ConvertToPropertyItems(pairs);
        }

        private static IReadOnlyList<PropertyItem> ExtractCertificateInfo(ApplicationUninstallerEntry entry)
        {
            var cert = entry.GetCertificate();
            if (cert == null)
                return new[] { new PropertyItem(Localisable.PropertiesWindow_Table_Error, Localisable.PropertiesWindow_Table_ErrorNoCertificate) };

            var localizedCert = new LocalizedX509Certificate2(cert);
            var pairs = typeof(LocalizedX509Certificate2)
                .GetProperties()
                .Select(p => new KeyValuePair<string, object?>(GetLocalizedPropertyName(p), p.GetValue(localizedCert)));

            return ConvertToPropertyItems(pairs);
        }

        private static IReadOnlyList<PropertyItem> ExtractRegistryInfo(ApplicationUninstallerEntry entry)
        {
            if (!entry.IsRegistered)
                throw new InvalidOperationException(Localisable.PropertiesWindow_Table_ErrorMissingRegistry);

            using var targetKey = entry.OpenRegKey();
            if (targetKey == null)
                throw new InvalidOperationException(Localisable.PropertiesWindow_Table_ErrorMissingRegistry);

            var defaultValueName = UiStrings.GetString("UI.Properties.RegistryDefault", "(Default)");
            var list = new List<PropertyItem>();
            foreach (var valueName in targetKey.GetValueNames())
            {
                var val = targetKey.GetValue(valueName);
                var valText = val switch
                {
                    null => string.Empty,
                    string[] arr => string.Join(" | ", arr),
                    byte[] bytes => bytes.ToHexString(),
                    _ => val.ToString() ?? string.Empty
                };
                list.Add(new PropertyItem(string.IsNullOrEmpty(valueName) ? defaultValueName : valueName, valText));
            }
            return list;
        }

        private static IReadOnlyList<PropertyItem> ConvertToPropertyItems(IEnumerable<KeyValuePair<string, object?>> pairs)
        {
            var list = new List<PropertyItem>();
            foreach (var kvp in pairs.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                if (kvp.Value == null)
                    continue;
                if (kvp.Value is Guid guid && guid.IsEmpty())
                    continue;
                if (kvp.Value is DateTime dt && dt.IsDefault())
                    continue;
                if (kvp.Value is Version ver && ver.IsZeroOrNull())
                    continue;

                string? formatted = kvp.Value switch
                {
                    bool b => b.ToYesNo(),
                    Enum e => e.GetLocalisedName(),
                    ICollection c => string.Join(" | ", c.Cast<object?>().Select(x => x?.ToString() ?? string.Empty)),
                    _ => kvp.Value.ToString()
                };

                if (!string.IsNullOrEmpty(formatted))
                    list.Add(new PropertyItem(kvp.Key, formatted));
            }
            return list;
        }
    }
}
