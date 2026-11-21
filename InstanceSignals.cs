using System;
using System.Threading;

namespace DellInputSwitcher
{
    internal sealed class InstanceSignals : IDisposable
    {
        internal const string MutexName = @"Local\DellInputSwitcher.Tray";
        private const string SettingsEvent = @"Local\DellInputSwitcher.ShowSettings";
        private const string ExitEvent = @"Local\DellInputSwitcher.Exit";
        private readonly EventWaitHandle settingsEvent = new EventWaitHandle(false, EventResetMode.AutoReset, SettingsEvent);
        private readonly EventWaitHandle exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ExitEvent);
        private readonly RegisteredWaitHandle settingsWait, exitWait;

        internal InstanceSignals(SynchronizationContext ui, Action settings, Action exit)
        {
            settingsWait = ThreadPool.RegisterWaitForSingleObject(settingsEvent,
                delegate { ui.Post(delegate { settings(); }, null); }, null, Timeout.Infinite, false);
            exitWait = ThreadPool.RegisterWaitForSingleObject(exitEvent,
                delegate { ui.Post(delegate { exit(); }, null); }, null, Timeout.Infinite, false);
        }

        internal static bool ShowSettings()
        {
            // The first process can still be creating its message loop.
            for (int attempt = 0; attempt < 20; attempt++)
            {
                if (Signal(SettingsEvent)) return true;
                Thread.Sleep(100);
            }
            return false;
        }

        internal static int RequestExit()
        {
            try
            {
                using (var mutex = Mutex.OpenExisting(MutexName))
                {
                    if (!Signal(ExitEvent)) return 1;
                    bool acquired;
                    try { acquired = mutex.WaitOne(10000); }
                    catch (AbandonedMutexException) { acquired = true; }
                    if (!acquired) return 1;
                    mutex.ReleaseMutex();
                }
            }
            catch (WaitHandleCannotBeOpenedException) { }
            return 0;
        }

        private static bool Signal(string name)
        {
            try
            {
                using (var signal = EventWaitHandle.OpenExisting(name)) return signal.Set();
            }
            catch (WaitHandleCannotBeOpenedException) { return false; }
        }

        public void Dispose()
        {
            settingsWait.Unregister(null);
            exitWait.Unregister(null);
            settingsEvent.Dispose();
            exitEvent.Dispose();
        }
    }
}
