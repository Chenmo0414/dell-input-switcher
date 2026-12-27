<p align="center"><img src="assets/AppIcon.png" width="116" alt="Mac icon with two arrows, keyboard and mouse"> &nbsp; <img src="assets/Windows.png" width="102" alt="Windows icon with a standalone display, keyboard and mouse"></p>

# Input Tandem

**One display. Two computers. One set of paired peripherals.** Choose a destination in the Windows tray or Mac menu bar to move the picture, keyboard and mouse together. On supported firmware, pressing Easy-Switch on the keyboard can do the same.

[简体中文](README.zh-CN.md) · [Compatibility and testing](docs/acceptance.md) · [Configuration](shared-config/README.md) · [Design and attribution](docs/research.md)

**2.0.0 preview 13** · Native Swift and WinForms clients with Chinese menus. This branch continues Dell Input Switcher. The earlier [Windows releases](https://github.com/Chenmo0414/dell-input-switcher/releases) have a different feature set. Hardware testing is still required for the preview.

## Default desk

| Destination | Windows | macOS | Monitor selector | Mouse / keyboard |
|---|---|---|---|---|
| 1 · Windows / DP | Ctrl+Alt+1 | ⌃⌥1 | 15 | 1 / 1 |
| 2 · HDMI | Ctrl+Alt+2 | ⌃⌥2 | 17 | Display only |
| 3 · Mac / USB-C | Ctrl+Alt+3 | ⌃⌥3 | 27 | 3 / 3 |

Each computer controls the monitor locally via DDC/CI. The departing host sends Logitech HID++ commands to the devices it still owns. The receiving host can select its video input without sending peripherals back. No account, server, SSH, clipboard sharing or keystroke forwarding. No service has to be stopped.

1. Turn on DDC/CI in the monitor menu. Use working video cables on both computers. Keep the panel buttons accessible.
2. Pair the Pebble K390 and MX Anywhere 2S with both hosts. The numbers above are examples. For another DDC/CI display, set its **exact local name** and confirmed decimal input codes on each computer. Never assume USB-C has the same code on every panel.
3. Check settings and run preflight. Start with **仅切换屏幕** (screen only). For a linked transfer, choose the other computer on the host that currently owns both devices. A missing required device blocks a manual linked transfer.
4. Optional physical-key follow is off for new profiles. Enable it on both hosts after testing the menu. Some keyboards silently disconnect. The Mac has an additional opt-in two-host fallback for that case. See [limitations](docs/acceptance.md) before using it.

## Get started

Use a reviewed build from this branch or build locally. If available, the [Actions page](https://github.com/Chenmo0414/dell-input-switcher/actions) holds preview artifacts. Extract the inner platform ZIP and check its SHA-256 against the accompanying file. Preview binaries may be unsigned or ad hoc signed. Follow your OS security policy. Both clients use a normal user account.

**Windows 10/11** · Extract the portable folder to a writable location and run `DellInputSwitcher.exe`. Open **设置与设备检查** for channels, DDC codes, the exact display name, automatic follow and optional per-user login startup. The legacy executable name, single-instance identity and profile location are preserved. Exit the old tray app first.

**Apple silicon, macOS 26+** · Move `Input Tandem.app` to a stable location such as `~/Applications`. Quit any older menu-bar copy first. Open **版本与权限自检（只读）** to see the current permission state. Input Monitoring is needed for HID++ features. Screen-only switching uses the bundled m1ddc helper. Accessibility permission is not required. **显示配置文件** reveals the editable local profile. Reopen the app after manual edits.

## Build and validate

Use a clean checkout. These commands run only offline validation, without switching any devices.

```powershell
# Windows PowerShell or pwsh with the .NET Framework 4.x compiler
.\windows\build.ps1
$p = Start-Process .\windows\dist\DellInputSwitcher.exe -ArgumentList '--self-test' -Wait -PassThru
if ($p.ExitCode) { throw "Self-test failed" }
# With Python 3, package and test the extracted ZIP
.\ci\package-windows.ps1
```

```sh
# Apple silicon, Xcode 26 toolchain, Homebrew and Python 3
brew install m1ddc
bash mac/build.sh --preview
bash mac/Tests/run.sh
bash ci/package-mac.sh
```

See [maintenance and releases](docs/maintenance.md) for the optional Windows installer, signing continuity, CI and offline validation. Use the same [example profile](shared-config/profiles.xml) on each host, with local monitor names as needed.

## Recovery, upgrade and removal

If the screen goes dark, use the physical input selector and manually choose the matching slots on both devices. A successful send does not verify where each device landed. Read [the hardware checklist](docs/acceptance.md) before relying on automatic switching.

Back up local settings and keep the previous binary before upgrading. New Mac ad hoc builds can require fresh authorization. Check for obsolete login items pointing at an earlier filename. To uninstall, disable login startup if enabled, quit, then remove the portable folder or Mac app. For a Windows installer build use Installed Apps. Preferences remain per user until explicitly removed. See [paths and privacy](shared-config/README.md).

[MIT](LICENSE) · [Third-party notices](THIRD_PARTY.md) · Independent community project.
