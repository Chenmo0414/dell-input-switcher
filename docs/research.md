# Design comparison · 设计参考

Input Tandem coordinates two local operations. The monitor accepts an input selector over DDC/CI. A paired peripheral accepts a host selector over HID++. A device can leave the sending computer before it replies. The two computers share a [profile format](../shared-config/profiles.xml) and need no network connection to each other.

显示器的输入代码和键鼠的配对档位相互独立。例如，示例中的 DP 对应显示器代码 15，键盘和鼠标各选 1 档。两台电脑各自读取本地配置。设备离开后可能来不及回包，因此应分别核对画面、键盘和鼠标的实际落点。

## What we compared

The links below document the upstream designs and their licensing at review time. They are design references only. For shipped components see [third-party notices](../THIRD_PARTY.md).

| Project | Upstream approach | Decision for Input Tandem |
| --- | --- | --- |
| [monitor-switch](https://github.com/chikacya/monitor-switch) · [MIT](https://github.com/chikacya/monitor-switch/blob/main/LICENSE) | Native DDC/CI on Windows and macOS, named inputs, manual switching and rediscovery after wake. | Give each input a stable menu slot. Keep a display-only path for users whose peripherals are asleep. A supported input code alone says nothing about an active video signal. |
| [InputSwitch](https://github.com/helsky-labs/InputSwitch) · [MIT](https://github.com/helsky-labs/InputSwitch/blob/main/LICENSE) | Local HID++, certificate-based Mac signing and optional DDC routing to the computer with a usable cable path over SSH. | Keep DDC local. If a dock blocks it, show the user how to recover at the panel. Treat signing continuity as a release check. |
| [mac-screen-switcher](https://github.com/freeyy/mac-screen-switcher) · No license found in the repository root or README | A Bluetooth connection notification can select the Mac input without polling. | Distinguish a fresh arrival from initial discovery. Receiving a device should never instruct it to switch away again. |
| [screen-transit](https://github.com/airiclenz/screen-transit) · [MIT](https://github.com/airiclenz/screen-transit/blob/main/LICENSE.md) | Combines IOBluetooth connection notifications with periodic disconnection checks. | Treat disappearance as ambiguous. A two-host fallback needs a debounce window, supporting evidence and a known starting input. |
| [LogiSwitch](https://github.com/pedroivobraga/LogiSwitch) · No license found in the repository root or README | A local cursor-edge trigger issues a HID++ Change Host command. The author reports conflicts with other software accessing HID reports. | Use explicit actions or device events. Leave other services running. Offer a manual route when a device is busy. |
| [Moniswitch](https://github.com/galactrex/Moniswitch) · [GPL v3](https://github.com/galactrex/Moniswitch/blob/main/LICENSE) on the reviewed branch | Separates monitor routing from software keyboard and mouse sharing across machines. | Move compatible peripherals between their own paired hosts. No input forwarding, remote-control listener or clipboard transport. |

## Why these choices matter · 故障边界

- **Before a linked menu action**, check that the requested device channels are usable. A physical keyboard event has different timing. The keyboard may already have left, so an unreachable mouse should not block the screen switch.
- **After a partial handoff**, a successful write only confirms local dispatch. Check the display and both peripherals independently before retrying. See the [mxswitch protocol notes](https://github.com/marcocosta97/mxswitch) and [m1ddc display selection notes](https://github.com/waydabber/m1ddc).
- **During upgrades**, a consistent bundle identifier is only one part of the app’s identity. [Apple TN3127](https://developer.apple.com/documentation/technotes/tn3127-inside-code-signing-requirements) explains why ad hoc signatures can lead to repeated privacy prompts.

托盘联动先预检。实体键切档时键盘可能已离开，鼠标暂时不可用也应允许切屏。若视频链路断开，先用显示器实体菜单选回原输入，再把键鼠分别切回原档位。升级后先检查权限状态，避免把权限异常误判为配对丢失。
