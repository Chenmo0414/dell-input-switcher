# Compatibility and hardware checks · 兼容性与实机验收

Hardware support depends on the device firmware, video cable and active port. **No end-to-end hardware certification for this preview.** The clients use local DDC/CI and paired Logitech devices. They do not transport input between computers.

| Capability | Windows 10/11 | macOS 26+ on Apple silicon |
|---|---|---|
| Monitor | System monitor API, VCP 0x60. Special read normalization only for U2720Q/QM | Bundled m1ddc, unique display name and UUID resolution |
| Other DDC/CI displays | Configure a unique exact descriptor and selector values | Configure the name shown by m1ddc and the panel's selector values |
| Linked menu and shortcut | DP host to USB-C | USB-C host to DP |
| Device scope | Pebble K390 and MX Anywhere 2S Bluetooth HID++. Mouse can also be discovered via a compatible Unifying receiver | The same two Bluetooth device IDs, vendor HID++ collection. No receiver discovery |
| Physical key departure | K390 Change Host notification, or firmware already reporting the relevant 1B04 control. Passive only | A matching 1814 change notification on either supported device. Optional K390 departure inference |
| Return | Same-session keyboard handoff, previously present keyboard, two missing scans, matching DP reconnection outside a four-second guard | Non-initial matching arrival. Duplicates and early companion echoes are filtered. No reciprocal HID send |
| HDMI | Manual screen only | Manual screen only |

**Important limits.** A keyboard that silently leaves Windows may not emit a usable event. This build does not remap buttons or enable persistent reporting. On Mac, the additional K390 option waits about 650 ms and checks a recent device-initiated Bluetooth disconnect and USB-C input. A disconnect cannot prove a target channel. Use it only with exactly two active hosts. A manual selection, sleep, reconnection or explicit unlinked target can cancel it. If system log data is unavailable, do not rely on it.

A port hidden after switching, a dock that drops DDC, or a monitor reporting the same name twice can prevent a return. DDC codes are panel-specific. Unknown and HDMI inputs are protected from automatic changes. If HID++ is unsupported, busy, asleep or pairing information incomplete, use screen-only and switch the peripherals manually. A write may succeed before the device leaves, with no confirmation of arrival.

## Hands-on protocol · 实机记录顺序

Keep a spare local input method and the monitor controls within reach. Do this only with both computers attended. Record OS, model, connection, application build and observed states. Omit addresses, serials, computer names and private logs.

1. Start with one instance per host, working video on both ports and known pairings. Disable automatic follow. Check Mac permission status and preflight DP, then check Windows settings and preflight USB-C on its local peripherals. No preflight should change a device.
2. Use screen-only controls in both directions. Verify that both devices stay on their original host. Confirm the physical input menu can recover if DDC becomes unavailable.
3. With both devices on the Mac channel, select Windows / DP. Observe picture, keyboard and mouse separately. Wait five seconds. From Windows choose Mac / USB-C. Repeat with the matching shortcuts. Check each tray for partial failures and verify the device slots independently.
4. Enable follow on both hosts. Try the keyboard's physical 1 and 3 buttons. Record missing notifications, any manual companion switch and any rebound after five seconds. If the firmware is silent, document that limitation. Try the Mac K390 fallback separately only when the other slot is unused.
5. Repeat after a normal sleep/wake cycle. No launch or initial device discovery should steal the display. If available, test HDMI with working video, then a second, non-Dell monitor with its own codes. An unconfigured target or ambiguous monitor must not be selected.
6. If the picture vanishes, select the source with the monitor buttons and choose the matching Easy-Switch channel on each device. If only one transfer failed, move that device manually. Quit before restoring a previous build and its backed-up profile.

实测时分别记录画面、键盘、鼠标和两端菜单状态。先试仅切屏，再试菜单、快捷键、实体键和休眠恢复。若键盘没有发出明确档位，Windows 端不会强制改写上报设置。Mac 的额外断开推断只适用于双机，存在误判风险。任何一步需要手动补切，都应记为部分成功。无信号时用显示器按键恢复，再手动选回键鼠档位。

| Trigger / 操作 | Picture / 画面 | Keyboard / 键盘 | Mouse / 鼠标 | Menus, five-second rebound, recovery / 菜单、回弹及恢复 |
|---|---|---|---|---|
| Mac → Windows | | | | |
| Windows → Mac | | | | |
| Physical 1 ↔ 3 | | | | |
| Resume / HDMI | | | | |
