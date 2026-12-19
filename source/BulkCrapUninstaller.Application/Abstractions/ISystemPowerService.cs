namespace BulkCrapUninstaller.Application.Abstractions
{
    public interface ISystemPowerService
    {
        void PreventSleepOrShutdown(string reason);
        void AllowSleepOrShutdown();
        void PutToSleep();
        void FlashMainWindow();
        void PlayCompletionSound();
    }
}
