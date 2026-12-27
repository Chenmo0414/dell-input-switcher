# Build and release notes · 发布与维护

Keep `LICENSE`, `THIRD_PARTY.md` and the helper license with distributed builds. The legacy Windows executable and macOS bundle ID keep existing configuration discoverable. Keep a backup of the settings before changing versions.

## Checks before a preview

1. Review the proposed tree for local configuration, traces, device IDs that identify a specific unit, credentials and bundled binaries. Keep only the generic [sample](../shared-config/profiles.xml) and derived branding assets.
2. Use [the workflow](../.github/workflows/build.yml) on a pull request. Both operating systems run in separate hosted jobs. The CI job token only reads repository content. There is no release upload or automatic merge.
3. Mac CI builds a Swift 6 Apple silicon preview, signs ad hoc and checks the archive. The isolated test script extracts the production handler methods, replacing device discovery, permissions, DDC, logs and application startup with test doubles. When moving those methods, adapt the extraction boundaries too. The fake two-host model tests event order, without a remote transport.
4. Windows CI builds a portable .NET Framework executable. Its built-in self-test exercises injected display and HID actions before the normal entry point. For an optional **local** per-user installer, use Inno Setup 7 and `./windows/build-installer.ps1 -CompilerPath 'path-to-ISCC.exe'`. The portable ZIP is the CI target. The installer is a separate manual test.
5. Both packaging scripts extract their archive, run the embedded self-test and exercise [the same positive and negative profile cases](../ci/config_contract.py). Keep the SHA-256 file with each platform ZIP. Publish only verified artifacts from the reviewed commit. Mark builds as prereleases until [hardware checks](acceptance.md) are complete. Preserve earlier releases and their tags.

## macOS identity

`bash mac/build.sh --preview` never installs the app. For a Developer ID build use an existing signing identity, set `SIGNING_IDENTITY` to its certificate fingerprint and `SIGNING_TEAM` to the team ID, then run `bash mac/build.sh`. Keep the previous signed output at the build path when checking upgrade continuity. The script checks Developer ID requirements and compares designated requirements in both directions when replacing an existing output. Use separate checkouts for local previews and signed releases.

An ad hoc build's identity can change on every update. The same bundle ID alone cannot guarantee that Input Monitoring permission survives. See [Apple TN3127](https://developer.apple.com/documentation/technotes/tn3127-inside-code-signing-requirements). This workflow does not provision certificates, reset TCC, notarize or change login items. Handle signing, notarization and clean-machine launch checks separately before distribution.

## Assets and privacy

The project-owned keyboard/mouse artwork in `assets/AppIcon.png` is the source for macOS ICNS and the Windows application icon. Run `bash ci/icons.sh` on macOS to regenerate both Windows icon resources after changes. It also renders the Mac menu glyph with contrast edging for the Windows tray. Only the generated ICOs are needed to build on Windows.

Diagnostics should describe actions and stages. Never attach a local XML file or a raw device log to a public report. Sanitize model-specific details. For Windows, `DellInputSwitcher.exe --check USB-C output.txt` performs a read-only target preflight, and `--diagnose output.txt` checks connected devices. These two commands query real devices. Keep them out of automation. Use a fresh destination file.

发布前核对提交、许可、两端编译及解包自测。Windows 便携包和可选安装器分别验收。Mac 本地预览使用临时签名，升级可能需要用户重新确认权限。正式发布还需要固定签名、独立公证及在场设备验收。不要上传个人配置或日志。
