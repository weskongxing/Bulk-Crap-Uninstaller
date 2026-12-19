/*
    Copyright (c) 2017 Marcin Szeniak (https://github.com/Klocman/)
    Apache License Version 2.0
*/

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using Klocman.Properties;
using Klocman.Tools;

namespace Klocman.Forms.Tools
{
    /// <summary>
    /// UI-agnostic callback bridge for backend error reporting and process launching.
    /// The UI host (e.g. WinUI 3) registers handlers at startup; CLI/headless hosts fall back to console logging.
    /// </summary>
    public static class PremadeDialogs
    {
        public static Action<Exception> ErrorHandler { get; set; }

        public static Action<string, string> ErrorMessageHandler { get; set; }

        public static Action<Exception> SendErrorAction { get; set; }

        public static Func<bool> KillRunningProcessesHandler { get; set; }

        /// <summary>
        ///     Attempt to run the specified command then catch and report any exceptions.
        ///     True is returned if there were no exceptions thrown.
        /// </summary>
        public static bool StartProcessSafely(string command)
        {
            return StartProcessSafely(command, null);
        }

        /// <summary>
        ///     Attempt to run the specified command then catch and report any exceptions.
        ///     True is returned if there were no exceptions thrown.
        /// </summary>
        public static bool StartProcessSafely(string command, string arguments)
        {
            try
            {
                var startInfo = string.IsNullOrEmpty(arguments)
                    ? new ProcessStartInfo(command) { UseShellExecute = true }
                    : new ProcessStartInfo(command, arguments) { UseShellExecute = true };
                Process.Start(startInfo);
                return true;
            }
            catch (Win32Exception)
            {
                // Thrown when user cancels the unverified file execute dialog or UAC prompt
            }
            catch (Exception ex)
            {
                GenericError(ex);
            }
            return false;
        }

        /// <summary>
        /// Exception that is not sendable to the error report system. This is used for exceptions that are expected to be thrown and don't contain useful information.
        /// </summary>
        /// <inheritdoc />
        public class NotSendableException(string message) : Exception(message);

        /// <summary>
        ///     Report a generic error with supplied exception info.
        /// </summary>
        public static void GenericError(Exception ex)
        {
            if (ex == null)
                return;

            Console.WriteLine(@"Showing error message: " + ex);

            if (ErrorHandler != null)
            {
                ErrorHandler(ex);
                return;
            }

            if (SendErrorAction != null && ex is not NotSendableException)
            {
                SendErrorAction(ex);
                return;
            }

            GenericError(ex.Message, GetExceptionDetailString(ex));
        }

        public static string GetExceptionDetailString(Exception ex)
        {
            if (ex == null) return string.Empty;

            var sb = new StringBuilder();
            do
            {
                sb.Append(ex.GetType().FullName);
                sb.AppendLine();
                sb.Append(ex.Message);
                sb.AppendLine();
                sb.Append(ex.StackTrace);

                if (ex.InnerException != null)
                {
                    sb.AppendLine();
                    sb.AppendLine();
                    sb.Append(Localisation.PremadeDialogs_GenericError_InnerExceptionTitle);
                    sb.AppendLine();

                    ex = ex.InnerException;
                }
                else
                {
                    ex = null;
                }
            } while (ex != null);

            return sb.ToString();
        }

        public static bool KillRunningProcessesQuestion()
        {
            return KillRunningProcessesHandler?.Invoke() ?? false;
        }

        /// <summary>
        ///     Report a generic error message.
        /// </summary>
        public static void GenericError(string errorType, string additionalInfo = null)
        {
            if (string.IsNullOrEmpty(errorType))
                return;

            Console.WriteLine(@"Showing error message: " + errorType);

            if (string.IsNullOrEmpty(additionalInfo))
                additionalInfo = errorType;

            var entryAsy = Assembly.GetEntryAssembly();
            if (entryAsy != null)
            {
                entryAsy.ManifestModule.GetPEKind(out var peKind, out var machine);
                var bits = ProcessTools.Is64BitProcess ? "64bit" : "32bit";
                additionalInfo = $"{entryAsy.FullName} | {peKind} | {machine} | {Environment.OSVersion} | {bits}\n{additionalInfo}";
            }

            ErrorMessageHandler?.Invoke(errorType, additionalInfo);
        }
    }
}
