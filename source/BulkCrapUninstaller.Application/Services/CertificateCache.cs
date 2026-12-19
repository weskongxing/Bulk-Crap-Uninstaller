using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using System.Xml.Serialization;
using Klocman.Tools;

namespace BulkCrapUninstaller.Application.Services
{
    public sealed class CertCacheEntry
    {
        public bool Valid { get; set; }

        [XmlIgnore]
        public X509Certificate2? Cert { get; set; }

        public byte[]? CertData
        {
            get => Cert?.RawData;
            set => Cert = value == null ? null : new X509Certificate2(value);
        }
    }

    public sealed class CertificateCache
    {
        private readonly object _cacheLock = new();
        private IDictionary<string, CertCacheEntry>? _dictionaryCache;

        public CertificateCache(string cacheFilename)
        {
            CacheFilename = cacheFilename ?? throw new ArgumentNullException(nameof(cacheFilename));
        }

        public string CacheFilename { get; }

        public void LoadCertificateCache()
        {
            lock (_cacheLock)
            {
                _dictionaryCache = null;
                try
                {
                    if (File.Exists(CacheFilename))
                    {
                        _dictionaryCache = SerializationTools.DeserializeDictionary<string, CertCacheEntry>(CacheFilename);
                        if (_dictionaryCache != null)
                        {
                            foreach (var pair in _dictionaryCache.Where(x => x.Value == null).ToList())
                                _dictionaryCache.Remove(pair.Key);
                        }
                    }
                }
                catch (SystemException e)
                {
                    Console.WriteLine(e);
                    ClearCache();
                }
            }
        }

        public void SaveCertificateCache()
        {
            lock (_cacheLock)
            {
                if (_dictionaryCache == null || _dictionaryCache.Count == 0)
                {
                    ClearCache();
                    return;
                }

                try
                {
                    SerializationTools.SerializeDictionary(_dictionaryCache, CacheFilename);
                }
                catch (SystemException e)
                {
                    Console.WriteLine(e);
                    ClearCache();
                }
            }
        }

        public void ClearCache()
        {
            lock (_cacheLock)
            {
                _dictionaryCache = null;
                try
                {
                    if (File.Exists(CacheFilename))
                        File.Delete(CacheFilename);
                }
                catch
                {
                    try
                    {
                        System.Threading.Thread.Sleep(50);
                        if (File.Exists(CacheFilename))
                            File.Delete(CacheFilename);
                    }
                    catch
                    {
                        // Best effort
                    }
                }
            }
        }

        public void SetItem(string? id, X509Certificate2? cert, bool verified)
        {
            lock (_cacheLock)
            {
                if (string.IsNullOrEmpty(id))
                    return;

                _dictionaryCache ??= new Dictionary<string, CertCacheEntry>();
                _dictionaryCache[id] = new CertCacheEntry { Cert = cert, Valid = verified };
            }
        }

        public bool TryGetCachedItem(string? id, out CertCacheEntry? entry)
        {
            lock (_cacheLock)
            {
                if (_dictionaryCache == null || string.IsNullOrEmpty(id))
                {
                    entry = null;
                    return false;
                }

                return _dictionaryCache.TryGetValue(id, out entry);
            }
        }
    }
}
