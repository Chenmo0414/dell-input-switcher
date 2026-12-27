<p align="center"><img src="assets/AppIcon.png" width="116" alt="Mac 版双向箭头与键鼠图标"> &nbsp; <img src="assets/Windows.png" width="102" alt="Windows 版显示器与键鼠图标"></p>

# Input Tandem · 屏幕联动

从 Windows 托盘或 Mac 菜单栏选一次目标电脑，让显示器、键盘、鼠标一起切换。键盘固件支持时，也能直接按 Easy-Switch，让画面和鼠标跟过去。

[English](README.md) · [兼容性与实机验收](docs/acceptance.md) · [配置说明](shared-config/README.md) · [设计调研](docs/research.md)

**2.0.0 预览版 13**沿用 Dell Input Switcher 仓库。旧版 [Windows 发行包](https://github.com/Chenmo0414/dell-input-switcher/releases) 不包含本分支的双端功能。两端菜单为中文。自动化验证不能替代实机验收。

## 默认映射

| 目标 | Windows | macOS | DDC 十进制代码 | 鼠标 / 键盘 |
|---|---|---|---|---|
| 1 · Windows / DP | Ctrl+Alt+1 | ⌃⌥1 | 15 | 1 / 1 |
| 2 · HDMI | Ctrl+Alt+2 | ⌃⌥2 | 17 | 仅切屏 |
| 3 · Mac / USB-C | Ctrl+Alt+3 | ⌃⌥3 | 27 | 3 / 3 |

两台电脑各自通过本机线缆控制显示器。离开的一端向仍连接的设备发 HID++ 指令，接收端回连只处理画面，防止刚到的设备被发回去。无需联网、账号、后台控制端口或停止其他软件。不记录打字内容，不转发键鼠输入或剪贴板。

1. 打开显示器 DDC/CI，确认两根视频线都有信号，先熟悉显示器实体按键。
2. 将 Pebble K390 和 MX Anywhere 2S 分别配对到两台电脑。使用其他显示器时，在两端填写各自系统显示的精确名称，并核对对应的输入代码。USB-C 代码因型号而异。
3. 先检查设备和权限，再试「仅切换屏幕」。正常联动请从当前持有键鼠的一端选择另一台电脑。菜单联动会先做检查，所需设备不可用时不发送切屏指令。
4. 新配置默认关闭实体键跟随。菜单联动正常后，可在两端开启。部分键盘只断开、不报告目标，Mac 提供单独的双机回退选项。请先阅读[使用限制](docs/acceptance.md)。

## 安装和设置

可自行构建，或在 [Actions](https://github.com/Chenmo0414/dell-input-switcher/actions) 查看有无通过检查的预览产物。解包后核对内部 ZIP 的 SHA-256。预览版可能未签名或使用临时签名，遇到系统阻止请停止。日常运行不需要管理员权限。请先退出旧程序，避免两个客户端抢占快捷键。

- **Windows 10/11** — 解压便携包，在普通用户目录运行 `DellInputSwitcher.exe`，打开「设置与设备检查」。可设置显示器名称、输入代码、键鼠档位、实体键跟随和登录启动。保留原程序文件名及旧版设置目录。
- **Apple 芯片 macOS 26 及以上** — 将 `Input Tandem.app` 放在固定位置，例如 `~/Applications`。打开「版本与权限自检（只读）」。键鼠联动需要输入监控权限，单独切屏使用内置 m1ddc，无需辅助功能权限。点「显示配置文件」可找到本地 XML，手工修改后重新打开应用。

## 构建和离线测试

Windows 使用 .NET Framework 4.x 自带编译器与 PowerShell。打包验证需要 Python 3。

```powershell
.\windows\build.ps1
.\ci\package-windows.ps1
```

Mac 使用 Xcode 26 工具链、Homebrew 和 Python 3。

```sh
brew install m1ddc
bash mac/build.sh --preview
bash mac/Tests/run.sh
bash ci/package-mac.sh
```

构建和打包检查只调用离线入口。详见[发布与维护](docs/maintenance.md)及[共用配置范例](shared-config/profiles.xml)。

## 恢复、升级和卸载

若屏幕无信号，先用实体菜单选回原输入，再分别将键鼠切回本机档位。指令已发出不代表三台设备均已到达目标。部分失败时只补切遗漏设备。

升级前保留旧程序和配置。Mac 临时签名变化可能需要重新确认授权，旧登录项也可能仍指向原文件名。卸载时先取消已启用的登录启动，正常退出应用，再移除便携目录或 Mac 应用。安装版使用 Windows 的「已安装的应用」卸载。个人配置默认保留，可根据[路径说明](shared-config/README.md)单独清理。

[MIT 许可](LICENSE) · [第三方声明](THIRD_PARTY.md) · 独立社区项目
