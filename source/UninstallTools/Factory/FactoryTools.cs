/*
    Copyright (c) 2018 Marcin Szeniak (https://github.com/Klocman/)
    Apache License Version 2.0
*/

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Klocman.Extensions;
using Klocman.Forms.Tools;

namespace UninstallTools.Factory
{
    internal static class FactoryTools
    {
        private const int HelperProcessTimeoutMs = 45000;

        /// <summary>
        /// Warning: only use with helpers that output unicode and use 0 as success return code.
        /// </summary>
        internal static string StartHelperAndReadOutput(string filename, string args)
        {
            if (!File.Exists(filename)) return null;

            using (var process = Process.Start(new ProcessStartInfo(filename, args)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.Unicode
            }))
            {
                if (process == null) return null;

                try
                {
                    var sw = Stopwatch.StartNew();
                    var readTask = process.StandardOutput.ReadToEndAsync();
                    var exited = process.WaitForExit(HelperProcessTimeoutMs);
                    if (!exited)
                    {
                        Trace.WriteLine($"[Timeout] Helper command timed out after {HelperProcessTimeoutMs}ms: {filename} {args}");
                        try { process.Kill(true); } catch { }
                        return null;
                    }

                    // Ensure async stdout reader finishes after process exit
                    var output = readTask.Wait(5000) ? readTask.Result : null;
                    Trace.WriteLine($"[Performance] Running command {filename} {args} took {sw.ElapsedMilliseconds}ms");
                    return process.ExitCode == 0 ? output : null;
                }
                catch (Win32Exception ex)
                {
                    PremadeDialogs.GenericError(ex);
                    return null;
                }
                catch (InvalidOperationException ex)
                {
                    Trace.WriteLine($"[HelperError] {filename} {args}: {ex.Message}");
                    return null;
                }
            }
        }

        internal static IEnumerable<Dictionary<string, string>> ExtractAppDataSetsFromHelperOutput(string helperOutput)
        {
            ICollection<string> allParts = helperOutput.SplitNewlines(StringSplitOptions.None);
            while (allParts.Count > 0)
            {
                var singleAppParts = allParts.TakeWhile(x => !String.IsNullOrEmpty(x)).ToList();
                allParts = allParts.Skip(singleAppParts.Count + 1).ToList();

                if (!singleAppParts.Any())
                    continue;

                yield return singleAppParts.Where(x => x.Contains(':')).ToDictionary(
                    x => x.Substring(0, x.IndexOf(":", StringComparison.Ordinal)).Trim(),
                    x => x.Substring(x.IndexOf(":", StringComparison.Ordinal) + 1).Trim());
            }
        }

        internal static bool CheckIsValid(ApplicationUninstallerEntry target, IEnumerable<Guid> msiProducts)
        {
            if (string.IsNullOrEmpty(target.UninstallerFullFilename))
                return false;

            bool isPathRooted;
            try
            {
                isPathRooted = Path.IsPathRooted(target.UninstallerFullFilename);
            }
            catch (ArgumentException)
            {
                isPathRooted = false;
            }

            if (isPathRooted && File.Exists(target.UninstallerFullFilename))
                return true;

            if (target.UninstallerKind == UninstallerType.Msiexec)
                return msiProducts.Contains(target.BundleProviderKey);

            return !isPathRooted;
        }
    }
}