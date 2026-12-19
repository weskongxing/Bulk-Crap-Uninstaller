using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using BulkCrapUninstaller.Application.Configuration;

namespace BulkCrapUninstaller.Application.Services
{
    public interface IUsageTrackingService
    {
        bool IsEnabled { get; }
        void RecordEvent(string eventName);
        Task FlushAsync(CancellationToken cancellationToken = default);
        void ClearStoredData();
    }

    /// <summary>
    /// Opt-in anonymous usage statistics service (disabled by default via AppSettings.MiscSendStatistics).
    /// </summary>
    public sealed class UsageTrackingService : IUsageTrackingService
    {
        private readonly AppSettings _settings;
        private readonly HttpMessageHandler? _httpMessageHandler;
        private readonly ConcurrentDictionary<string, int> _eventCounts = new(StringComparer.Ordinal);

        public UsageTrackingService(AppSettings settings, HttpMessageHandler? httpMessageHandler = null)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _httpMessageHandler = httpMessageHandler;
        }

        public bool IsEnabled => _settings.MiscSendStatistics;

        public void RecordEvent(string eventName)
        {
            if (!_settings.MiscSendStatistics || string.IsNullOrWhiteSpace(eventName))
                return;

            _eventCounts.AddOrUpdate(eventName, 1, (_, count) => count + 1);
        }

        public async Task FlushAsync(CancellationToken cancellationToken = default)
        {
            if (!_settings.MiscSendStatistics)
            {
                ClearStoredData();
                return;
            }

            if (_eventCounts.IsEmpty || AppEnvironment.IsDebugEnabled(_settings.Debug) || AppEnvironment.HomeServerUri == null)
                return;

            try
            {
                using var client = _httpMessageHandler != null
                    ? new HttpClient(_httpMessageHandler, disposeHandler: false)
                    : new HttpClient();
                client.BaseAddress = AppEnvironment.HomeServerUri;
                client.Timeout = TimeSpan.FromSeconds(10);

                var payload = JsonSerializer.Serialize(new Dictionary<string, object>
                {
                    ["userId"] = _settings.MiscUserId,
                    ["version"] = AppEnvironment.AssemblyVersion.ToString(),
                    ["events"] = _eventCounts
                });

                using var content = new StringContent(payload, Encoding.UTF8, "application/json");
                await client.PostAsync(new Uri("SubmitStats", UriKind.Relative), content, cancellationToken).ConfigureAwait(false);
                _eventCounts.Clear();
            }
            catch
            {
                // Ignore non-critical telemetry errors
            }
        }

        public void ClearStoredData()
        {
            _eventCounts.Clear();
        }
    }
}
