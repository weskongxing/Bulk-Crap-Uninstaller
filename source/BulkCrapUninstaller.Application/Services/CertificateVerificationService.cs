using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using BulkCrapUninstaller.Application.Configuration;
using UninstallTools;

namespace BulkCrapUninstaller.Application.Services
{
    public sealed record CertificateVerificationBatchEventArgs(
        IReadOnlyList<ApplicationUninstallerEntry> UpdatedEntries,
        int RemainingCount);

    /// <summary>
    /// Background Channel&lt;T&gt;-based certificate verification queue replacing legacy UninstallerListPostProcesser.
    /// Shares a mutex/lock object with UninstallWorkflowService so certificate verification never races with active uninstallers.
    /// </summary>
    public sealed class CertificateVerificationService : IDisposable
    {
        private readonly AppSettings _settings;
        private readonly CertificateCache _cache;
        private readonly object _queueLock = new();
        private readonly HashSet<ApplicationUninstallerEntry> _queuedSet = new();
        private Channel<ApplicationUninstallerEntry>? _channel;
        private CancellationTokenSource? _workerCts;
        private Task? _workerTask;
        private long _generation;
        private int _remainingCount;
        private bool _disposed;

        public CertificateVerificationService(AppSettings settings, CertificateCache cache)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _cache = cache ?? throw new ArgumentNullException(nameof(cache));
        }

        /// <summary>
        /// Shared external lock coordinating with UninstallWorkflowService.
        /// </summary>
        public object UninstallerFileLock { get; set; } = new();

        /// <summary>
        /// Optional async-safe predicate returning true while an uninstall workflow is actively running,
        /// allowing background certificate verification to pause without holding a thread-affined Monitor across awaits.
        /// </summary>
        public Func<bool>? IsUninstallRunningCheck { get; set; }

        public int RemainingCount => Volatile.Read(ref _remainingCount);

        public event EventHandler<CertificateVerificationBatchEventArgs>? BatchUpdated;
        public event EventHandler<int>? ProgressChanged;

        public void LoadCacheIfEnabled()
        {
            if (_settings.CacheCertificates)
                _cache.LoadCertificateCache();
        }

        public void SaveOrClearCache()
        {
            if (_settings.CacheCertificates)
                _cache.SaveCertificateCache();
            else
                _cache.ClearCache();
        }

        public void ClearCache() => _cache.ClearCache();

        /// <summary>
        /// Synchronously applies any in-memory cached certificates to freshly discovered entries
        /// so initial presentation (including row highlight colors after uninstall refresh) is immediately accurate.
        /// </summary>
        public void PrePopulateFromCache(IEnumerable<ApplicationUninstallerEntry> entries)
        {
            if (_disposed || !_settings.AdvancedTestCertificates || entries == null)
                return;

            foreach (var entry in entries)
            {
                if (entry == null)
                    continue;
                var id = entry.GetCacheId();
                if (_cache.TryGetCachedItem(id, out var cached) && cached != null)
                {
                    entry.SetCertificate(cached.Cert, cached.Valid);
                }
            }
        }

        public void EnqueueRange(IEnumerable<ApplicationUninstallerEntry> entries)
        {
            if (_disposed || !_settings.AdvancedTestCertificates)
                return;

            lock (_queueLock)
            {
                if (_channel == null || _workerCts == null || _workerCts.IsCancellationRequested)
                {
                    _workerCts?.Dispose();
                    _workerCts = new CancellationTokenSource();
                    var gen = Interlocked.Increment(ref _generation);
                    Interlocked.Exchange(ref _remainingCount, 0);
                    _channel = Channel.CreateUnbounded<ApplicationUninstallerEntry>(new UnboundedChannelOptions
                    {
                        SingleReader = true,
                        SingleWriter = false
                    });
                    _workerTask = Task.Run(() => WorkerLoopAsync(_channel.Reader, gen, _workerCts.Token));
                }

                foreach (var entry in entries)
                {
                    if (entry != null && _queuedSet.Add(entry))
                    {
                        Interlocked.Increment(ref _remainingCount);
                        _channel.Writer.TryWrite(entry);
                    }
                }
            }
        }

        public void Stop()
        {
            lock (_queueLock)
            {
                Interlocked.Increment(ref _generation);
                _workerCts?.Cancel();
                _channel?.Writer.TryComplete();
                _channel = null;
                _queuedSet.Clear();
                Interlocked.Exchange(ref _remainingCount, 0);
            }
            ProgressChanged?.Invoke(this, 0);
        }

        private async Task WorkerLoopAsync(ChannelReader<ApplicationUninstallerEntry> reader, long generation, CancellationToken ct)
        {
            var batch = new List<ApplicationUninstallerEntry>(35);

            try
            {
                while (await reader.WaitToReadAsync(ct).ConfigureAwait(false))
                {
                    while (reader.TryRead(out var entry))
                    {
                        ct.ThrowIfCancellationRequested();
                        if (Volatile.Read(ref _generation) != generation)
                            return;

                        lock (_queueLock)
                        {
                            _queuedSet.Remove(entry);
                        }

                        var updated = false;
                        if (_settings.AdvancedTestCertificates)
                        {
                            while (IsUninstallRunningCheck?.Invoke() == true)
                            {
                                await Task.Delay(150, ct).ConfigureAwait(false);
                                if (Volatile.Read(ref _generation) != generation)
                                    return;
                            }

                            lock (UninstallerFileLock)
                            {
                                var cert = GetOrVerifyCertificate(entry);
                                updated = cert != null;
                            }
                        }

                        if (Volatile.Read(ref _generation) != generation)
                            return;

                        var remaining = Math.Max(0, Interlocked.Decrement(ref _remainingCount));
                        if (updated)
                            batch.Add(entry);

                        if (remaining == 0 || batch.Count >= 35)
                        {
                            var snapshot = batch.ToList();
                            batch.Clear();
                            BatchUpdated?.Invoke(this, new CertificateVerificationBatchEventArgs(snapshot, remaining));
                            ProgressChanged?.Invoke(this, remaining);
                        }
                        else if (remaining % 15 == 0)
                        {
                            ProgressChanged?.Invoke(this, remaining);
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Expected on Stop() or Dispose()
            }
            catch (Exception ex)
            {
                Console.WriteLine("Certificate verification worker error: " + ex);
            }
            finally
            {
                if (Volatile.Read(ref _generation) == generation)
                {
                    if (batch.Count > 0)
                    {
                        var snapshot = batch.ToList();
                        batch.Clear();
                        BatchUpdated?.Invoke(this, new CertificateVerificationBatchEventArgs(snapshot, 0));
                    }
                    ProgressChanged?.Invoke(this, 0);
                }
            }
        }

        private X509Certificate2? GetOrVerifyCertificate(ApplicationUninstallerEntry entry)
        {
            var id = entry.GetCacheId();
            if (_cache.TryGetCachedItem(id, out var cached) && cached != null)
            {
                entry.SetCertificate(cached.Cert, cached.Valid);
                return cached.Cert;
            }

            var cert = entry.GetCertificate();
            _cache.SetItem(id, cert, entry.IsCertificateValid(true) == true);
            return cert;
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            Stop();
            _workerCts?.Dispose();
        }
    }
}
