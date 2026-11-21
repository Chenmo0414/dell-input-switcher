# Dell 输入切换

Windows 托盘工具，控制 Dell U2720Q / U2720QM 的视频输入，并用同一次操作切换 Logitech MX Anywhere 2S 鼠标和 Pebble K390 键盘的 Easy-Switch 档位。使用 MIT 许可证开源。

## 安装

从 [Releases](https://github.com/Chenmo0414/dell-input-switcher/releases) 下载 `DellInputSwitcher-Setup-1.1.0.exe`，双击安装。安装范围为当前用户，默认目录为 `%LOCALAPPDATA%\Programs\DellInputSwitcher`。

安装程序会创建 **开始菜单 → Dell 输入切换** 图标。点击图标会打开设置，同时保持一个托盘实例运行。安装时默认勾选 **登录 Windows 后自动启动**，可取消勾选，也可在软件的 **设置与设备检查** 中调整。

通过 Windows 的 **设置 → 应用 → Dell 输入切换 → 卸载** 可以移除程序、开始菜单图标和自启入口。个人档位和日志保存在 `%LOCALAPPDATA%\DellInputSwitcher`，方便重装后继续使用。

也可以下载便携版 ZIP，解压后运行 `DellInputSwitcher.exe`。启用自启后应保留其所在目录。

## 使用

1. 双击 `dist/DellInputSwitcher.exe`。点击任务栏右侧的蓝紫色双箭头图标。若图标被收起，先点击 `^`。
2. 点击 **USB-C** 卡片，将画面和鼠键切到 USB-C 和第 3 档。点击 **DisplayPort** 使用第 1 档。HDMI 默认只切画面。正在使用的输入会显示 **当前**。
3. 要改档位，打开 **设置与设备检查**。鼠标和键盘的档位可分别设置；“不联动”表示保持对应设备的当前档位。**仅切换画面** 可在鼠键关机或不在本机档位时单独更改输入源。

全局快捷键默认开启。**Ctrl+Alt+1** 对应 DisplayPort，**Ctrl+Alt+2** 对应 HDMI，**Ctrl+Alt+3** 对应 USB-C。使用键盘上方的数字键即可直接执行对应卡片的操作。已注册的快捷键会出现在卡片右侧，也可在 **设置与设备检查** 中关闭。

如需用键盘的实体切换键，在同一窗口勾选 **用 K390 的 Easy-Switch 键联动画面和鼠标** 并保存。K390 连着 Windows 时，短按目标档位，程序会按该档位对应的输入设置切换屏幕和鼠标。同一个键盘档位须只对应一个输入。该方式依赖 K390 把实体键事件发送给 Windows，适用于从 Windows 切出。

USB-C 端的电脑须已通过蓝牙与两只设备的目标档位配对。接收鼠键不需要装本工具或 Logi Options+。首次联动前，用两只设备的物理 Easy-Switch 确认目标档位能控制另一台电脑。默认配置为 DP 使用第 1 档、USB-C 使用第 3 档，实际配对不同可在设置中修改。MX Anywhere 2S 可能不向工具报告其他档位是否已配对。

如果要从另一台电脑返回 Windows，可用显示器的 **Input Source → DP**，再把鼠标和键盘切回 Windows 对应的档位。Windows 托盘工具需要能通过视频链路访问显示器，并且联动设备要在本机能接收命令。

## 排查与构建

- DDC/CI 须在显示器 **其他（Others）→ DDC/CI** 中开启。若软件发现鼠键未连接、或明确发现目标档位未配对，联动模式会在切画面前停止并提示。切换命令发出后，仍要以目标电脑能显示画面和响应鼠键为准。
- 档位和切换日志保存在 `%LOCALAPPDATA%\DellInputSwitcher`。可从托盘直接打开日志。
- 系统要求为 Windows 10 / 11 和 .NET Framework 4.8。C# 程序直接使用 Windows API。安装和使用均以当前用户身份运行。
- 已在 U2720QM 上读取并确认输入代码。其他型号、多台同型号显示器和其他罗技鼠键未纳入适配范围。K390 实体键联动属于实验功能，默认关闭，完整的实体键跨设备切换仍需按实际硬件验证。
- 发行 EXE 当前没有代码签名证书，Windows 可能显示未知发布者。

```powershell
powershell -NoProfile -File .\build.ps1
$exe = (Resolve-Path .\dist\DellInputSwitcher.exe).Path
$report = Join-Path $env:TEMP 'dell-input-check.txt'
Start-Process -FilePath $exe -ArgumentList ('--check USB-C "' + $report + '"') -Wait
Get-Content -LiteralPath $report -Encoding UTF8
```

`--check` 只做预检，不切换设备。用 `--diagnose "报告路径"` 可以另存只读诊断报告。

构建安装 EXE 需要 [Inno Setup 7](https://jrsoftware.org/inno-setup/downloads)。源码和 PowerShell 脚本统一为 UTF-8。

```powershell
powershell -NoProfile -File .\build-installer.ps1
# 如果编译器不在默认路径
powershell -NoProfile -File .\build-installer.ps1 -CompilerPath 'C:\path\to\ISCC.exe'
```

输出目录为 `dist`。GitHub Actions 会在 Windows 上构建程序和安装包。开始菜单使用 `--settings` 打开设置，升级和卸载使用 `--quit` 等待当前实例退出。

实现参考：[Dell 显示器用户手册](https://dl.dell.com/manuals/all-products/esuprt_electronics_accessories/esuprt_electronics_accessories_monitor/esuprt_monitor_ultrasharp_u_series/dell-u2720q-monitor_user%27s-guide_en-us.pdf)、[Windows DDC/CI API](https://learn.microsoft.com/windows/win32/monitor/using-the-low-level-monitor-configuration-functions)、[Logitech HID++ 2.0](https://github.com/Logitech/cpg-docs/tree/master/hidpp20)。
