using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using BulkCrapUninstaller.Application.Resources;

namespace BulkCrapUninstaller.Application.Services
{
    public sealed record UpdateCheckResult(
        bool Succeeded,
        bool IsUpdateAvailable,
        Version? LatestVersion,
        string? ErrorMessage = null,
        string? ReleaseUrl = null);

    public interface IUpdateCheckService
    {
        Task<UpdateCheckResult> CheckForUpdatesAsync(Version? currentVersion = null, CancellationToken cancellationToken = default);
    }

    public sealed class UpdateCheckService : IUpdateCheckService
    {
        private readonly HttpMessageHandler? _httpMessageHandler;
        private readonly string _latestReleaseUrl;

        public UpdateCheckService(HttpMessageHandler? httpMessageHandler = null, string? latestReleaseUrl = null)
        {
            _httpMessageHandler = httpMessageHandler;
            _latestReleaseUrl = string.IsNullOrWhiteSpace(latestReleaseUrl)
                ? AppLinks.GithubLatestReleaseApiUrl
                : latestReleaseUrl;
        }

        public async Task<UpdateCheckResult> CheckForUpdatesAsync(Version? currentVersion = null, CancellationToken cancellationToken = default)
        {
            var current = NormalizeVersion(currentVersion ?? AppEnvironment.AssemblyVersion);
            try
            {
                using var client = _httpMessageHandler != null
                    ? new HttpClient(_httpMessageHandler, disposeHandler: false)
                    : new HttpClient(new HttpClientHandler { AllowAutoRedirect = true });
                client.Timeout = TimeSpan.FromSeconds(10);

                var ver = AppEnvironment.AssemblyVersion;
                var uaVersion = $"{ver.Major}.{ver.Minor}.{(ver.Build >= 0 ? ver.Build : 0)}";

                using var request = new HttpRequestMessage(HttpMethod.Get, _latestReleaseUrl);
                request.Headers.TryAddWithoutValidation("User-Agent", $"FluentUninstaller/{uaVersion}");
                request.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");

                using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
                var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

                if (TryParseGithubReleaseJson(body, out var latestFromJson, out var htmlUrl) && latestFromJson != null)
                {
                    var normalizedLatest = NormalizeVersion(latestFromJson);
                    return new UpdateCheckResult(
                        true,
                        normalizedLatest > current,
                        latestFromJson,
                        ReleaseUrl: string.IsNullOrWhiteSpace(htmlUrl) ? AppLinks.GithubLatestReleaseUrl : htmlUrl);
                }

                // Fallback for redirect-based release URLs (e.g. /releases/latest -> /releases/tag/vX.Y.Z)
                var finalUrl = response.RequestMessage?.RequestUri?.ToString()
                               ?? response.Headers.Location?.ToString();
                var latestFromUrl = ParseVersionFromReleaseUrl(finalUrl);
                if (latestFromUrl != null)
                {
                    var normalizedLatest = NormalizeVersion(latestFromUrl);
                    return new UpdateCheckResult(
                        true,
                        normalizedLatest > current,
                        latestFromUrl,
                        ReleaseUrl: finalUrl ?? AppLinks.GithubLatestReleaseUrl);
                }

                if (!response.IsSuccessStatusCode)
                    return new UpdateCheckResult(false, false, null, $"HTTP {(int)response.StatusCode} ({response.ReasonPhrase})");

                return new UpdateCheckResult(false, false, null, "Failed to parse version from release response.");
            }
            catch (Exception ex)
            {
                return new UpdateCheckResult(false, false, null, ex.Message);
            }
        }

        public static bool TryParseGithubReleaseJson(string? json, out Version? version, out string? htmlUrl)
        {
            version = null;
            htmlUrl = null;
            if (string.IsNullOrWhiteSpace(json))
                return false;

            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                    return false;

                if (doc.RootElement.TryGetProperty("html_url", out var htmlProp) && htmlProp.ValueKind == JsonValueKind.String)
                    htmlUrl = htmlProp.GetString();

                if (doc.RootElement.TryGetProperty("tag_name", out var tagProp) && tagProp.ValueKind == JsonValueKind.String)
                {
                    version = ParseVersionTag(tagProp.GetString());
                    return version != null;
                }
            }
            catch (JsonException)
            {
                return false;
            }

            return false;
        }

        public static Version? ParseVersionFromReleaseUrl(string? url)
        {
            if (string.IsNullOrWhiteSpace(url))
                return null;

            var lastSlash = url.LastIndexOf('/');
            if (lastSlash < 0 || lastSlash + 1 >= url.Length)
                return null;

            return ParseVersionTag(url.Substring(lastSlash + 1));
        }

        public static Version? ParseVersionTag(string? rawTag)
        {
            if (string.IsNullOrWhiteSpace(rawTag))
                return null;

            var tag = rawTag.Trim().TrimStart('v', 'V');
            var dashIndex = tag.IndexOf('-');
            if (dashIndex > 0)
                tag = tag.Substring(0, dashIndex);

            return Version.TryParse(tag, out var ver) ? ver : null;
        }

        private static Version NormalizeVersion(Version v)
        {
            return new Version(
                Math.Max(0, v.Major),
                Math.Max(0, v.Minor),
                Math.Max(0, v.Build),
                Math.Max(0, v.Revision));
        }
    }
}
