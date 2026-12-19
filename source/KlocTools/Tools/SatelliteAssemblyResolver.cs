/*
    Copyright (c) 2026 Fluent Uninstaller Contributors
    Apache License Version 2.0
*/

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Threading;

namespace Klocman.Tools
{
    /// <summary>
    /// Resolves .NET satellite resource assemblies (*.resources.dll) from the dedicated
    /// <c>Languages\&lt;culture&gt;\</c> directory under the application base directory so the
    /// deployment root stays clean of 20+ language subfolders.
    /// Call <see cref="Install"/> as early as possible in <c>Main()</c>.
    /// </summary>
    public static class SatelliteAssemblyResolver
    {
        public const string LanguagesFolderName = "Languages";

        private static int _installed;

        [ModuleInitializer]
        internal static void AutoInstall()
        {
            Install();
        }

        /// <summary>
        /// Registers the satellite assembly resolver on <see cref="AssemblyLoadContext.Default"/>.
        /// Safe to call multiple times from any thread.
        /// </summary>
        public static void Install()
        {
            if (Interlocked.Exchange(ref _installed, 1) != 0)
                return;

            AssemblyLoadContext.Default.Resolving += OnResolving;
        }

        /// <summary>
        /// Returns the expected <c>Languages</c> directory path for the given (or current) base directory.
        /// </summary>
        public static string GetLanguagesDirectory(string baseDirectory = null)
        {
            var root = string.IsNullOrWhiteSpace(baseDirectory) ? AppContext.BaseDirectory : baseDirectory;
            return Path.Combine(root, LanguagesFolderName);
        }

        /// <summary>
        /// Returns ordered, deduplicated culture folder candidates to probe for a requested culture name
        /// (handling exact match, zh-CN &lt;-&gt; zh-Hans, zh-TW/HK/MO &lt;-&gt; zh-Hant, nb/no &lt;-&gt; nb-NO, and parent neutral cultures).
        /// </summary>
        public static IEnumerable<string> GetCultureFallbackCandidates(string cultureName)
        {
            if (string.IsNullOrWhiteSpace(cultureName))
                yield break;

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            IEnumerable<string> YieldRaw()
            {
                var trimmed = cultureName.Trim();
                yield return trimmed;

                var lower = trimmed.ToLowerInvariant();
                if (lower is "zh-cn" or "zh-sg" or "zh-hans" || lower.StartsWith("zh-hans-", StringComparison.Ordinal))
                {
                    yield return "zh-Hans";
                    yield return "zh-CN";
                }
                else if (lower is "zh-tw" or "zh-hk" or "zh-mo" or "zh-hant" || lower.StartsWith("zh-hant-", StringComparison.Ordinal))
                {
                    yield return "zh-Hant";
                    yield return "zh-TW";
                }
                else if (lower is "nb" or "no" or "nb-no")
                {
                    yield return "nb-NO";
                    yield return "nb";
                }

                CultureInfo ci = null;
                try
                {
                    ci = CultureInfo.GetCultureInfo(trimmed);
                }
                catch (CultureNotFoundException)
                {
                }

                if (ci != null)
                {
                    var parent = ci.Parent;
                    while (parent != null && !string.IsNullOrEmpty(parent.Name) && !Equals(parent, CultureInfo.InvariantCulture))
                    {
                        var parentName = parent.Name;
                        yield return parentName;

                        if (parentName.Equals("zh-Hans", StringComparison.OrdinalIgnoreCase))
                            yield return "zh-CN";
                        else if (parentName.Equals("zh-Hant", StringComparison.OrdinalIgnoreCase))
                            yield return "zh-TW";

                        parent = parent.Parent;
                    }
                }
            }

            foreach (var candidate in YieldRaw())
            {
                if (!string.IsNullOrWhiteSpace(candidate) && seen.Add(candidate))
                    yield return candidate;
            }
        }

        /// <summary>
        /// Probes <c>&lt;baseDir&gt;\Languages\&lt;culture&gt;\&lt;resourceAssemblyName&gt;.dll</c>
        /// (falling back to <c>&lt;baseDir&gt;\&lt;culture&gt;\&lt;resourceAssemblyName&gt;.dll</c>) and returns the first match.
        /// </summary>
        public static string ResolveSatellitePath(string resourceAssemblyName, string cultureName, string baseDirectory = null)
        {
            if (string.IsNullOrWhiteSpace(resourceAssemblyName) || string.IsNullOrWhiteSpace(cultureName))
                return null;

            var fileName = resourceAssemblyName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                ? resourceAssemblyName
                : resourceAssemblyName + ".dll";

            var baseDirs = new List<string>(3);
            void AddBaseDir(string dir)
            {
                if (string.IsNullOrWhiteSpace(dir)) return;
                var normalized = dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                foreach (var existing in baseDirs)
                {
                    if (existing.Equals(normalized, StringComparison.OrdinalIgnoreCase))
                        return;
                }
                baseDirs.Add(normalized);
            }

            if (!string.IsNullOrWhiteSpace(baseDirectory))
            {
                AddBaseDir(baseDirectory);
            }
            else
            {
                AddBaseDir(AppContext.BaseDirectory);
                var processPath = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(processPath))
                    AddBaseDir(Path.GetDirectoryName(processPath));
                var asmLoc = typeof(SatelliteAssemblyResolver).Assembly.Location;
                if (!string.IsNullOrEmpty(asmLoc))
                    AddBaseDir(Path.GetDirectoryName(asmLoc));
            }

            var candidates = new List<string>(GetCultureFallbackCandidates(cultureName));

            // 1. Prefer dedicated Languages\<culture>\ directory
            foreach (var dir in baseDirs)
            {
                var langRoot = Path.Combine(dir, LanguagesFolderName);
                if (!Directory.Exists(langRoot))
                    continue;

                foreach (var candidate in candidates)
                {
                    var probe = Path.Combine(langRoot, candidate, fileName);
                    if (File.Exists(probe))
                        return probe;
                }
            }

            // 2. Fallback to root <culture>\ directory (e.g. unit test directories)
            foreach (var dir in baseDirs)
            {
                foreach (var candidate in candidates)
                {
                    var probe = Path.Combine(dir, candidate, fileName);
                    if (File.Exists(probe))
                        return probe;
                }
            }

            return null;
        }

        private static Assembly OnResolving(AssemblyLoadContext context, AssemblyName assemblyName)
        {
            if (assemblyName == null || string.IsNullOrEmpty(assemblyName.Name))
                return null;

            if (!assemblyName.Name.EndsWith(".resources", StringComparison.OrdinalIgnoreCase))
                return null;

            var cultureName = assemblyName.CultureName;
            if (string.IsNullOrWhiteSpace(cultureName))
                return null;

            var path = ResolveSatellitePath(assemblyName.Name, cultureName);
            if (path == null)
                return null;

            try
            {
                return context.LoadFromAssemblyPath(path);
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
