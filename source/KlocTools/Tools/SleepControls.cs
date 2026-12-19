using System;
using System.Runtime.InteropServices;

namespace Klocman.Tools
{
    public static class SleepControls
    {
        public static bool PreventSleepOrShutdown(IntPtr windowHandle, string blockReason)
        {
            try
            {
                SetThreadExecutionState(ExecutionState.EsContinuous | ExecutionState.EsSystemRequired);
                return ShutdownBlockReasonCreate(windowHandle, blockReason);
            }
            catch (SystemException ex)
            {
                Console.WriteLine(ex);
                return false;
            }
        }

        public static bool AllowSleepOrShutdown(IntPtr windowHandle)
        {
            try
            {
                SetThreadExecutionState(ExecutionState.EsContinuous);
                return ShutdownBlockReasonDestroy(windowHandle);
            }
            catch (SystemException ex)
            {
                Console.WriteLine(ex);
                return false;
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern ExecutionState SetThreadExecutionState(ExecutionState esFlags);

        [Flags]
        private enum ExecutionState : uint
        {
            EsAwaymodeRequired = 0x00000040,
            EsContinuous = 0x80000000,
            EsDisplayRequired = 0x00000002,
            EsSystemRequired = 0x00000001
        }

        [DllImport("user32.dll")]
        private static extern bool ShutdownBlockReasonCreate(IntPtr hWnd, [MarshalAs(UnmanagedType.LPWStr)] string pwszReason);

        [DllImport("user32.dll")]
        private static extern bool ShutdownBlockReasonDestroy(IntPtr hWnd);

        [DllImport("powrprof.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool SetSuspendState(
            [MarshalAs(UnmanagedType.U1)] bool hibernate,
            [MarshalAs(UnmanagedType.U1)] bool forceCritical,
            [MarshalAs(UnmanagedType.U1)] bool disableWakeEvent);

        public static bool PutToSleep()
        {
            try
            {
                return SetSuspendState(false, true, true) ||
                       SetSuspendState(true, true, true);
            }
            catch (SystemException ex)
            {
                Console.WriteLine(ex);
                return false;
            }
        }
    }
}
