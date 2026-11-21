using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace DellInputSwitcher
{
    internal sealed class EasySwitchWatcher : IDisposable
    {
        private readonly AutoResetEvent changed = new AutoResetEvent(false);
        private readonly Dictionary<int, HashSet<ushort>> pendingRestore = new Dictionary<int, HashSet<ushort>>();
        private readonly Action<int> pressed;
        private readonly Thread worker;
        private volatile int destinations;
        private volatile bool closed;

        internal EasySwitchWatcher(Action<int> pressed)
        {
            this.pressed = pressed;
            worker = new Thread(Run) { IsBackground = true, Name = "K390 Easy-Switch" };
            worker.Start();
        }

        internal void SetDestinations(int mask)
        {
            if (destinations == mask) return;
            destinations = mask;
            changed.Set();
        }

        private void Run()
        {
            string previousError = null;
            try
            {
                while (!closed)
                {
                    int mask = destinations;
                    if (mask == 0 && pendingRestore.Count == 0)
                    {
                        changed.WaitOne();
                        continue;
                    }
                    try
                    {
                        Watch(mask);
                        previousError = null;
                    }
                    catch (Exception ex)
                    {
                        if (!closed && ex.Message != previousError)
                            Settings.Log("K390 Easy-Switch 等待键盘：" + ex.Message);
                        previousError = ex.Message;
                    }
                    if (!closed) changed.WaitOne(1600);
                }
            }
            finally { lock (changed) changed.Dispose(); }
        }

        private void Watch(int mask)
        {
            using (var keyboard = LogitechDevice.Open(Peripheral.Keyboard, HidTransport.Find(), delegate { }, false, true))
            {
                byte feature = keyboard.HostControlsFeature();
                if (feature == 0) return;
                Restore(keyboard, feature);
                if (mask == 0 || closed || destinations != mask) return;

                var controls = keyboard.ReadHostControls(feature, mask);
                if (controls.Count == 0) return;
                try
                {
                    foreach (var control in controls.Keys)
                    {
                        if (closed || destinations != mask) break;
                        if (keyboard.IsHostControlReporting(feature, control)) continue;
                        HashSet<ushort> pending;
                        if (!pendingRestore.TryGetValue(keyboard.Current, out pending))
                        {
                            pending = new HashSet<ushort>();
                            pendingRestore.Add(keyboard.Current, pending);
                        }
                        pending.Add(control);
                        keyboard.SetHostControlReporting(feature, control, true);
                    }
                    if (closed || destinations != mask) return;
                    Settings.Log("K390 Easy-Switch 已监听档位 " + string.Join("、", controls.Values.OrderBy(x => x)));
                    int target = keyboard.WaitForHostControl(feature, controls, () => !closed && destinations == mask);
                    if (target != 0 && !closed && destinations == mask) pressed(target);
                }
                finally
                {
                    // The keyboard may have left before it can receive cleanup. Retry on its return.
                    Restore(keyboard, feature);
                }
            }
        }

        private void Restore(LogitechDevice keyboard, byte feature)
        {
            HashSet<ushort> pending;
            if (!pendingRestore.TryGetValue(keyboard.Current, out pending)) return;
            foreach (ushort control in pending.ToArray())
            {
                try
                {
                    if (keyboard.IsHostControlReporting(feature, control))
                        keyboard.SetHostControlReporting(feature, control, false);
                    pending.Remove(control);
                }
                catch (Exception) { break; }
            }
            if (pending.Count == 0) pendingRestore.Remove(keyboard.Current);
        }

        public void Dispose()
        {
            if (closed) return;
            // Signal before the worker exits and disposes the event.
            lock (changed)
            {
                closed = true;
                changed.Set();
            }
            worker.Join(1800);
        }
    }
}
