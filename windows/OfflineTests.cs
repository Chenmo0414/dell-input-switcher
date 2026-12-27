using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Xml;

namespace DellInputSwitcher
{
    // Runs from Main before WinForms, startup registration, preferences, logs or hardware.
    internal static class OfflineTests
    {
        private static void Require(bool ok, string scenario)
        {
            if (!ok) throw new InvalidOperationException(scenario);
        }

        private static void Reject(string xml)
        {
            try { Settings.Parse(xml); }
            catch (InvalidDataException) { return; }
            catch (XmlException) { return; }
            catch (ArgumentOutOfRangeException) { return; }
            throw new InvalidOperationException("Invalid configuration accepted.");
        }

        private static void CheckIcon(string name, int requested, params int[] sizes)
        {
            using (var stream = typeof(OfflineTests).Assembly.GetManifestResourceStream("DellInputSwitcher." + name + ".ico"))
            using (var reader = new BinaryReader(stream))
            {
                Require(reader.ReadUInt32() == 0x00010000 && reader.ReadUInt16() == sizes.Length, name + " ICO header");
                foreach (int size in sizes)
                {
                    int encoded = size == 256 ? 0 : size;
                    Require(reader.ReadByte() == encoded && reader.ReadByte() == encoded, name + " ICO size");
                    stream.Position += 4; // Color count, reserved byte and planes.
                    Require(reader.ReadUInt16() == 32, name + " ICO depth");
                    uint length = reader.ReadUInt32(), offset = reader.ReadUInt32();
                    Require(length > 0 && (long)offset + length <= stream.Length, name + " ICO bounds");
                }
            }
            // Use the same resource loader as the tray without constructing a UI or querying display metrics.
            using (var icon = TrayContext.LoadIcon(name, new Size(requested, requested)))
                Require(icon.Width == requested && icon.Height == requested, name + " ICO decode");
        }

        internal static void Run()
        {
            CheckIcon("Tray", 64, 16, 20, 24, 28, 32, 40, 48, 64, 128, 256);
            CheckIcon("Status", 16, 16, 20, 24, 28, 32, 40, 48, 64);
            const string legacy = "<profiles><input name='DP' keyboard='1' mouse='1'/>" +
                "<input name='HDMI' keyboard='0' mouse='0'/><input name='USB-C' keyboard='3' mouse='3'/></profiles>";
            var settings = Settings.Parse(legacy);
            Require(settings.HotkeysEnabled && !settings.EasySwitchEnabled && settings.Inputs[2].Code == 27, "legacy defaults");
            Require(settings.InputForKeyboardChannel(0) == null && settings.InputForKeyboardChannel(2) == null &&
                settings.InputForKeyboardChannel(3).Key == "USB-C", "mapped channels only");
            string custom = legacy.Replace("<profiles>", "<profiles version='1' monitor='Panel A' hotkeys='false' easySwitch='true'>")
                .Replace("name='USB-C'", "name='USB-C' code='30'");
            var loaded = Settings.Parse(Settings.Parse(custom).ToXml());
            Require(loaded.Monitor == "Panel A" && loaded.Inputs[2].Code == 30 &&
                !loaded.HotkeysEnabled && loaded.EasySwitchEnabled, "custom mapping survives save");
            Require(DdcMonitor.Matches("panel a", loaded.Monitor) && !DdcMonitor.Matches("Panel AB", loaded.Monitor)
                && DdcMonitor.Matches("DELL U2720QM", "") && !DdcMonitor.Matches("U2720QX", ""), "monitor selection");
            Require(DdcMonitor.NormalizeInput(0x0F1B, settings) == 27 && DdcMonitor.NormalizeInput(0x0F0F, settings) == 15 &&
                DdcMonitor.NormalizeInput(0x071B, settings) == 0x071B, "DDC read variants");
            Reject("<!DOCTYPE profiles>" + legacy);
            Reject(legacy.Replace("<profiles>", "<profiles unknown='1'>"));
            Reject(custom.Replace("version='1'", "version='2'"));
            Reject(custom.Replace("hotkeys='false'", "hotkeys='0'"));
            Reject(custom.Replace("code='30'", "code='0'"));
            Reject(custom.Replace("code='30'", "code='256'"));
            Reject(custom.Replace("code='30'", "code='15'"));
            Reject(legacy.Replace("keyboard='3'", "keyboard='1'"));
            Reject(legacy.Replace("mouse='3'", "mouse='1'"));
            Reject(legacy.Replace("mouse='3'", "mouse='4'"));
            Reject(legacy.Replace("mouse='0'", "mouse='2'"));
            Reject(legacy.Replace("USB-C", "DP"));
            Reject(legacy.Replace("USB-C", "usb-c"));

            var controls = new Dictionary<ushort, int> { { 7, 3 }, { 8, 2 } };
            Require(LogitechDevice.DecodeHostControl(new byte[] {17,255,9,32,0,7,0}, 255, 9, controls) == 3, "1B04 host control");
            Require(LogitechDevice.DecodeHostControl(new byte[] {17,255,9,32,0,7,0,0,8,0}, 255, 9, controls) == 0, "ambiguous event");
            Require(LogitechDevice.DecodeChangeHost(new byte[] {17,255,9,0,0,2,0}, 255, 9, 1, 3) == 3, "1814 event");
            Require(LogitechDevice.DecodeChangeHost(new byte[] {17,255,9,1,0,2,0}, 255, 9, 1, 3) == 0 &&
                LogitechDevice.DecodeChangeHost(new byte[] {17,255,9,0,2,0,0}, 255, 9, 1, 3) == 0 &&
                LogitechDevice.DecodeChangeHost(new byte[] {17,255,9,0,0,9,0}, 255, 9, 1, 3) == 0, "ignore replies and wrong channels");

            var presence = new Presence();
            presence.Missing(); presence.Missing();
            Require(!presence.Connected(), "no initial capture");
            presence.Missing();
            Require(!presence.Connected(), "one missed scan");
            presence.Missing(); presence.Missing();
            Require(presence.Connected() && !presence.Connected(), "reconnect once");
            var guard = new EchoGuard();
            Require(!guard.Allow(true, 0), "unattributed arrival");
            guard.Complete("USB-C", true, 100);
            Require(!guard.Allow(true, 4099) && !guard.Allow(false, 4099) && guard.Allow(true, 4100), "handoff guard");
            guard.Complete("DP", false, 4200);
            Require(!guard.Allow(true, 9000), "no repeated return");
            guard.Complete("USB-C", false, 9100);
            Require(!guard.Allow(true, 14000), "no return after video-only command");

            var target = settings.Inputs[2];
            string trace = "";
            Action prepare = () => { trace += "P"; };
            Action write = () => { trace += "D"; };
            Action<int> mouse = n => { trace += "M" + n; };
            Action<int> keyboard = n => { trace += "K" + n; };
            Action fail = () => { throw new IOException("injected failure"); };
            Switching.Dispatch(settings, target, 15, Trigger.Preflight, prepare, write, keyboard, mouse);
            Require(trace == "P", "preflight does not dispatch");
            trace = "";
            Switching.Dispatch(settings, target, 15, Trigger.Manual, prepare, write, keyboard, mouse);
            Require(trace == "PDM3K3", "validate then DDC then HID");
            trace = "";
            Switching.Dispatch(settings, target, 15, Trigger.VideoOnly, prepare, write, keyboard, mouse);
            Require(trace == "D", "screen only");
            trace = "";
            Switching.Dispatch(settings, target, 27, Trigger.Physical, prepare, write, keyboard, mouse);
            Require(trace == "M3", "peer won DDC race");
            trace = "";
            Switching.Dispatch(settings, settings.Inputs[0], 27, Trigger.Return, prepare, write, keyboard, mouse);
            Require(trace == "D", "return never writes HID");
            foreach (uint source in new uint[] {17, 250})
            {
                trace = "";
                bool blocked = false;
                try { Switching.Dispatch(settings, target, source, Trigger.Physical, prepare, write, keyboard, mouse); }
                catch (InvalidOperationException) { blocked = true; }
                Require(blocked && trace.Length == 0, "automatic switch blocked for HDMI or unknown input");
            }
            bool failed = false;
            try { Switching.Dispatch(settings, target, 15, Trigger.Manual, fail, write, keyboard, mouse); }
            catch (IOException) { failed = true; }
            Require(failed && trace.Length == 0, "absent device aborts before DDC");
            failed = false;
            try { Switching.Dispatch(settings, target, 15, Trigger.Manual, prepare, fail, keyboard, mouse); }
            catch (IOException) { failed = true; }
            Require(failed && trace == "P", "DDC failure blocks HID");
            trace = "";
            failed = false;
            try { Switching.Dispatch(settings, target, 15, Trigger.Manual, prepare, write, keyboard, n => fail()); }
            catch (PartialHandoff ex) { failed = ex.KeyboardSent && !ex.Message.Contains("injected"); }
            Require(failed && trace == "PDK3", "manual partial handoff tries keyboard once");
            trace = "";
            failed = false;
            try { Switching.Dispatch(settings, target, 15, Trigger.Physical, prepare, write, keyboard, n => fail()); }
            catch (PartialHandoff ex) { failed = ex.KeyboardSent; }
            Require(failed && trace == "D", "physical departure persists despite mouse failure");
        }
    }
}
