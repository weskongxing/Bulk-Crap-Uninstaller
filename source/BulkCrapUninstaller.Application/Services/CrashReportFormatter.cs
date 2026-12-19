using System;
using System.Runtime.InteropServices;
using System.Text;

namespace BulkCrapUninstaller.Application.Services
{
    public static class CrashReportFormatter
    {
        public static string Format(Exception exception)
        {
            if (exception == null) throw new ArgumentNullException(nameof(exception));

            var sb = new StringBuilder();
            sb.AppendLine($"{AppEnvironment.ProductName} v{AppEnvironment.DisplayVersion} (WinUI 3)");
            sb.AppendLine($"OS: {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})");
            sb.AppendLine($".NET: {RuntimeInformation.FrameworkDescription}");
            sb.AppendLine($"Timestamp (UTC): {DateTime.UtcNow:O}");
            sb.AppendLine(new string('-', 64));
            sb.AppendLine(exception.ToString());
            return sb.ToString();
        }
    }
}
