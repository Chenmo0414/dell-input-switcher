using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace DellInputSwitcher
{
    // Passive. No SetControlReporting or remapping writes, including during shutdown.
    internal sealed class EasySwitchWatcher : IDisposable
    {
        private readonly AutoResetEvent changed = new AutoResetEvent(false);
        private readonly Action<int, bool> notify;
        private readonly Thread worker;
        private volatile int route;
        private volatile bool closed;

        internal EasySwitchWatcher(Action<int, bool> notify)
        {
            this.notify = notify;
            worker = new Thread(Run) { IsBackground = true, Name = "K390 Easy-Switch" };
            worker.Start();
        }

        internal void SetDestinations(int local, int remote)
        {
            int next = local == 0 || remote == 0 ? 0 : (local << 8) | remote;
            if (route == next) return;
            route = next;
            changed.Set();
        }

        private void Run()
        {
            var presence = new Presence();
            int previous = 0;
            bool waiting = false;
            try
            {
                while (!closed)
                {
                    int current = route;
                    if (previous != current) { presence = new Presence(); previous = current; }
                    if (current == 0) { changed.WaitOne(); continue; }
                    try
                    {
                        var interfaces = HidTransport.Find();
                        if (!interfaces.Any(x => x.Pid == 0xB377 && x.UsagePage == 0xFF43 && x.Usage == 0x0202))
                            presence.Missing();
                        else
                        {
                            using (var keyboard = LogitechDevice.Open(Peripheral.Keyboard, interfaces, true))
                            {
                                int local = current >> 8, remote = current & 255;
                                if (keyboard.Current != local) throw new InvalidOperationException("本机档位与 DP 配置不符。");
                                Func<bool> active = () => !closed && current == route;
                                if (presence.Connected() && active()) notify(local, true);
                                waiting = false;
                                byte feature = 0;
                                var controls = new Dictionary<ushort, int>();
                                try
                                {
                                    feature = keyboard.HostControlsFeature();
                                    if (feature != 0) controls = keyboard.ReadHostControls(feature, 1 << remote);
                                }
                                catch (Exception) { feature = 0; } // Optional feature. Continue listening for 0x1814.
                                Settings.Log("watcher.passive");
                                int target = keyboard.WaitForHostControl(feature, controls, active);
                                if (target == remote && active()) notify(target, false);
                            }
                        }
                    }
                    catch (Exception)
                    {
                        if (!closed && !waiting) Settings.Log("watcher.unavailable");
                        waiting = true;
                    }
                    if (!closed) changed.WaitOne(1200);
                }
            }
            finally { lock (changed) changed.Dispose(); }
        }

        public void Dispose()
        {
            lock (changed)
            {
                if (closed) return;
                closed = true;
                changed.Set();
            }
            worker.Join(1800);
        }
    }

    // A timeout by itself is not a disconnect. Require two absent enumerations.
    internal sealed class Presence
    {
        private bool seen;
        private int missing;
        internal void Missing() { if (seen && missing < 2) missing++; }
        internal bool Connected()
        {
            bool returning = seen && missing == 2;
            seen = true;
            missing = 0;
            return returning;
        }
    }
}
