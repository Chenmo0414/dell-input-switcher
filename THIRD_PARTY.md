# Third-party notices · 第三方声明

Input Tandem builds on the original Windows project in this repository. Its own code retains the [MIT license](LICENSE), copyright © 2026 Chenmo. The project is independent of the manufacturers named in its device profiles.

本项目延续原 Windows 项目的 MIT 许可。配置中出现的厂商及型号仅用于识别兼容设备。

## Bundled helper · 随包工具

The macOS app includes [m1ddc](https://github.com/waydabber/m1ddc), copyright © 2021 waydabber, under the [MIT license](https://github.com/waydabber/m1ddc/blob/main/LICENSE). It sends local DDC/CI commands to the display. The build copies the executable to `Contents/Helpers/m1ddc` and its full copyright and permission notice to `Contents/Resources/m1ddc-LICENSE.txt`. Keep both files together when redistributing the app.

macOS 包内含 m1ddc。重新打包时须保留与该二进制版本配套的完整许可文件。Windows 版使用系统显示器 API。

## System components and build tools · 系统组件和构建工具

- Windows uses the system .NET Framework, [monitor configuration API](https://learn.microsoft.com/en-us/windows/win32/monitor/using-the-low-level-monitor-configuration-functions) and Windows HID APIs. The optional Windows installer uses [Inno Setup](https://jrsoftware.org/inno-setup) by Jordan Russell and Martijn Laan under the [Inno Setup License](https://jrsoftware.org/files/is/license.txt). Retain its embedded notices when distributing installers.
- macOS uses Apple frameworks, including AppKit and IOKit. Xcode tools build the app. [Homebrew](https://formulae.brew.sh/formula/m1ddc) can provide the helper at build time.

## References · 技术参考

The original clients reference [Logitech HID++ documentation](https://github.com/Logitech/cpg-docs/tree/master/hidpp20) and [mxswitch](https://github.com/marcocosta97/mxswitch) by Marco Costa ([MIT](https://github.com/marcocosta97/mxswitch/blob/main/LICENSE)) for the host-switching protocol. See the [design comparison](docs/research.md) in the source tree for the six projects reviewed. Their code, artwork and executables are not bundled as dependencies.

原客户端参考了 HID++ 协议资料。设计对比中的六个项目仅供调研，未引入其源码、图标或可执行文件。
