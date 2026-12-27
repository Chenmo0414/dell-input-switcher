# Profile v1 · 本地映射

The [sample](profiles.xml) describes a two-host desk. Both clients read this XML format. No settings are sent to the other machine. Copy it locally only if you want matching mappings. The display name can differ between operating systems.

| Field | Meaning · 含义 |
|---|---|
| `version` | `1`. Legacy files may omit it. 旧版可省略。 |
| `monitor` | Trimmed exact local display name, case-insensitive, up to 128 UTF-16 units. Empty selects the U2720Q/QM family. No matches or multiple matches block writes. 填写系统报告的显示器名，留空只匹配默认系列。 |
| `hotkeys` | `true` by default. Enables Ctrl+Alt or Control+Option with 1, 2, 3. 启用全局快捷键。 |
| `easySwitch` | `false` for fresh profiles. Controls automatic follow. 手动菜单仍按已配置的目标档位联动。 |
| `input.name` | One each of `DP`, `HDMI`, `USB-C`. DP is Windows, USB-C is Mac, HDMI is manual. 标签决定主机角色。 |
| `input.code` | Unique decimal VCP 0x60 value from 1–255. Defaults 15, 17, 27. 与显示器代码对应，不是快捷键编号。 |
| `input.mouse`, `input.keyboard` | Each required. Use 1–3 for a paired host, 0 to exclude a device. Nonzero slots must be unique per device. Both HDMI values must be 0. 鼠标和键盘可以使用不同档位。 |

UTF-8, up to 64 KiB, lowercase booleans, no DTD, no extra attributes. An invalid file suspends switching. Always back up the previous file. Legacy profiles with overlapping channels or linked HDMI must be corrected.

- **Windows** — `%LOCALAPPDATA%\DellInputSwitcher\profiles.xml`. The editor preserves the previous file as `profiles.xml.bak` when replacing it. The current account's startup setting is independent of this file. The local diagnostic log is `switch.log`, with one previous segment `switch.log.1` rotated around 256 KiB.
- **Mac** — `~/Library/Application Support/Input Tandem/profiles.xml`. Choose 显示配置文件 to create or reveal it. If missing, the bundled profile and an existing local follow preference apply. The optional K390 departure inference is a separate per-user preference, disabled by default. The legacy preferences domain is `local.dell-input-switch`. macOS manages log retention. Logs may include model, stage, channel and time. Review before sharing.

两端各自保存配置，不依赖网络同步。旧设置不能直接通用时，先关闭实体跟随，核对两台主机的实际配对档位和显示器名称。手动更改后重新打开程序。卸载前如需清理个人数据，可先备份，再按上述路径移除对应的用户文件。请勿提交自己的配置、设备序列号或日志。

Run the validators without opening a tray or device. Both return zero for a valid file. On Windows use `Start-Process -Wait -PassThru` and inspect `ExitCode`.

```sh
"mac/dist/Input Tandem.app/Contents/MacOS/DisplaySwitch" --validate-config shared-config/profiles.xml
```

```powershell
(Start-Process .\windows\dist\DellInputSwitcher.exe -ArgumentList '--validate-config shared-config/profiles.xml' -Wait -PassThru).ExitCode
```
