import AppKit
import Carbon
import OSLog
import Darwin

enum InputSource: Int32, CaseIterable, Sendable {
    case displayPort = 15
    case hdmi = 17
    case usbC = 27

    var name: String {
        switch self {
        case .usbC: "USB-C"
        case .hdmi: "HDMI"
        case .displayPort: "DisplayPort"
        }
    }

    var menuTitle: String {
        switch self {
        case .displayPort: "1 Windows / DP"
        case .hdmi: "2 HDMI"
        case .usbC: "3 Mac / USB-C"
        }
    }

    var key: (code: UInt32, display: String) {
        switch self {
        case .usbC: (UInt32(kVK_ANSI_3), "3")
        case .hdmi: (UInt32(kVK_ANSI_2), "2")
        case .displayPort: (UInt32(kVK_ANSI_1), "1")
        }
    }
}

// DDC completed (or DP was already selected). Never retry a successful HID write.
struct PartialHandoff: LocalizedError {
    let devices: [LogitechDevice]
    let detail: String
    var names: String { devices.map(\.name).joined(separator: "、") }
    var errorDescription: String? { "请将未跟随的设备手动切到配置的 DP 档。恢复 Mac 时选 USB-C 和对应的 Mac 档。\n" + detail }
}

struct SwitchError: Error, LocalizedError, Sendable {
    let message: String
    var errorDescription: String? { message }

    init(_ message: String) {
        self.message = message
    }
}

enum BoundedProcess {
    static func run(_ executable: URL, arguments: [String], timeout: TimeInterval = 5) throws -> (data: Data, status: Int32) {
        // Unlink *before* launching helpers. Even a crash can't leave Bluetooth logs at a named path.
        var path = FileManager.default.temporaryDirectory.appendingPathComponent("dell-input-switch-XXXXXX").path.utf8CString
        let fd = path.withUnsafeMutableBufferPointer { mkstemp($0.baseAddress!) }
        guard fd >= 0 else { throw SwitchError("无法创建命令输出文件") }
        let handle = FileHandle(fileDescriptor: fd, closeOnDealloc: true)
        defer { try? handle.close() }
        guard path.withUnsafeBufferPointer({ unlink($0.baseAddress!) }) == 0 else {
            throw SwitchError("无法保护命令输出，操作已取消")
        }
        let process = Process()
        let finished = DispatchSemaphore(value: 0)
        process.executableURL = executable
        process.arguments = arguments
        process.standardInput = FileHandle.nullDevice
        process.standardOutput = handle
        process.standardError = handle
        process.terminationHandler = { _ in finished.signal() }
        try process.run()
        guard finished.wait(timeout: .now() + timeout) == .success else {
            if process.isRunning { process.terminate() }
            if finished.wait(timeout: .now() + 0.5) == .timedOut, process.isRunning {
                _ = Darwin.kill(process.processIdentifier, SIGKILL)
            }
            throw SwitchError("命令响应超时（\(Int(timeout)) 秒），请检查显示器连接或 DDC/CI。")
        }
        try handle.seek(toOffset: 0)
        let data = try handle.read(upToCount: 1_048_577) ?? Data()
        guard data.count <= 1_048_576 else { throw SwitchError("命令输出超过大小限制") }
        return (data, process.terminationStatus)
    }
}

private struct DellDisplay: Sendable {
    let helper: URL
    var profiles = Profiles.defaults
    struct WriteFailure: LocalizedError {
        let detail: String
        var errorDescription: String? { detail }
    }

    private func readCode(_ id: String) throws -> Int32 {
        let value = try run(["display", id, "get", "input"])
        guard let code = Int32(value), code > 0 else {
            throw SwitchError("显示器未返回有效的输入源。请检查 DDC/CI 开关和线缆。")
        }
        return code
    }

    func readInput() throws -> String {
        let code = try readCode(displayUUID())
        return profiles.codes.first { $0.value == code }?.key.name ?? "输入源代码 \(code)"
    }

    // Resolve once, then preflight the same UUID we will write. Never seize HDMI
    // or an unrecognised input on a Bluetooth reconnect.
    func switchInput(to source: InputSource, automatic: Bool = false) throws {
        do {
            let id = try displayUUID()
            let current = try readCode(id)
            guard let code = profiles.codes[source] else { throw SwitchError("输入源未配置。") }
            guard current != code else { return }
            if automatic, current != profiles.codes[.displayPort], current != profiles.codes[.usbC] {
                throw SwitchError("当前输入不是 DP 或 USB-C，已跳过自动切换。")
            }
            _ = try run(["display", id, "set", "input", String(code)])
        } catch {
            throw WriteFailure(detail: error.localizedDescription)
        }
    }

    private func displayUUID() throws -> String {
        let listing = try run(["display", "list"])
        let matches = listing.split(whereSeparator: \.isNewline).compactMap { line -> UUID? in
            guard line.hasPrefix("["), let prefixEnd = line.range(of: "] "),
                  let nameEnd = line.range(of: " (", options: .backwards),
                  prefixEnd.upperBound <= nameEnd.lowerBound, line.hasSuffix(")") else { return nil }
            let name = String(line[prefixEnd.upperBound..<nameEnd.lowerBound])
            guard profiles.matchesMonitor(name) else { return nil }
            return UUID(uuidString: String(line[nameEnd.upperBound..<line.index(before: line.endIndex)]))
        }

        guard let uuid = matches.first else {
            throw SwitchError("未找到目标显示器。请核对 profiles.xml 中的 monitor 名称和连接。")
        }
        guard matches.count == 1 else {
            throw SwitchError("目标显示器不唯一，请只保留一台同名显示器。")
        }
        return uuid.uuidString
    }

    private func run(_ arguments: [String]) throws -> String {
        let result = try BoundedProcess.run(helper, arguments: arguments)
        let message = String(decoding: result.data, as: UTF8.self).trimmingCharacters(in: .whitespacesAndNewlines)
        guard result.status == 0 else {
            let detail = message.isEmpty ? "退出码 \(result.status)" : message
            throw SwitchError("DDC/CI 通信失败。请在显示器菜单的「其他」中开启 DDC/CI，并确认线缆支持 DDC/CI。\n\(detail)")
        }
        return message
    }
}

private let hotKeyModifiers: UInt32 = UInt32(controlKey | optionKey)
private let menuHotKeyModifiers: NSEvent.ModifierFlags = [.control, .option]
private let hotKeySignature: OSType = 0x44535743 // DSWC

private func receiveHotKey(
    _ handler: EventHandlerCallRef?, _ event: EventRef?, _ context: UnsafeMutableRawPointer?
) -> OSStatus {
    guard let event, let context else { return OSStatus(eventNotHandledErr) }
    var key = EventHotKeyID()
    let result = GetEventParameter(
        event, EventParamName(kEventParamDirectObject), EventParamType(typeEventHotKeyID),
        nil, MemoryLayout<EventHotKeyID>.size, nil, &key
    )
    guard result == noErr, key.signature == hotKeySignature,
          let source = InputSource(rawValue: Int32(bitPattern: key.id)) else {
        return OSStatus(eventNotHandledErr)
    }
    let delegate = Unmanaged<DisplaySwitchApp>.fromOpaque(context).takeUnretainedValue()
    DispatchQueue.main.async {
        delegate.requestSwitch(to: source)
    }
    return noErr
}

@main
@MainActor
private final class DisplaySwitchApp: NSObject, NSApplicationDelegate {
    private let logger = Logger(subsystem: "local.dell-input-switch", category: "DisplaySwitch")
    private let statusItem = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
    private let status = NSMenuItem(title: "正在读取输入源…", action: nil, keyEquivalent: "")
    private let followPreferencesKey = "followPhysicalEasySwitch"
    private let keyboardDisconnectPreference = "switchOnKeyboardDeparture"
    private var inputItems = [InputSource: NSMenuItem]()
    private var hotKeys = [EventHotKeyRef]()
    private var eventHandler: EventHandlerRef?
    private var busy = false
    private var sleeping = false
    private var presentingDialog = false
    private var queuedInput: InputSource?
    private var queuedScreenOnly = false
    private var queuedFollowEvent: EasySwitchEvent?
    private var watcherRecoveryTimer: Timer?
    private var easySwitchWatcher: Task<Void, Never>?
    private var pendingKeyboardDeparture: Task<Void, Never>?
    private var unlinkedSelectionUntil: ContinuousClock.Instant?
    private var delayedMouseReturn = false
    private var recentFollow: (source: InputSource, time: ContinuousClock.Instant)?
    private var dpOrigin: LogitechDevice?
    private var manualSuppressUntil: ContinuousClock.Instant?
    private var easySwitchChannels: EasySwitchChannels { profiles.dp }
    private var profiles = Profiles.defaults
    private var usesLocalProfile = false

    private var display = DellDisplay(
        helper: Bundle.main.bundleURL.appending(path: "Contents/Helpers/m1ddc")
    )

    static func main() {
        let args = CommandLine.arguments
        if args.contains("--validate-config") {
            guard args.count == 3, args[1] == "--validate-config" else { exit(2) }
            do {
                _ = try Profiles.load(URL(fileURLWithPath: args[2]))
                print("PASS: profiles.xml")
                exit(EXIT_SUCCESS)
            } catch {
                FileHandle.standardError.write(Data("FAIL: \(error.localizedDescription)\n".utf8))
                exit(EXIT_FAILURE)
            }
        }
        if args.contains("--self-test") {
            do {
                let result = try BoundedProcess.run(URL(fileURLWithPath: "/bin/echo"), arguments: ["OK"], timeout: 2)
                guard result.status == 0, String(decoding: result.data, as: UTF8.self).trimmingCharacters(in: .whitespacesAndNewlines) == "OK" else {
                    throw SwitchError("subprocess output test failed")
                }
                let start = ContinuousClock.now
                do {
                    _ = try BoundedProcess.run(URL(fileURLWithPath: "/bin/sleep"), arguments: ["3"], timeout: 0.2)
                    throw SwitchError("subprocess timeout test failed")
                } catch let error as SwitchError {
                    guard error.message.contains("响应超时") else { throw error }
                }
                guard start.duration(to: .now) < .seconds(2),
                      InputSource.usbC.rawValue == 27, InputSource.hdmi.rawValue == 17, InputSource.displayPort.rawValue == 15,
                      InputSource.allCases.map(\.key.display) == ["1", "2", "3"],
                      hotKeyModifiers == UInt32(controlKey | optionKey),
                      menuHotKeyModifiers == [.control, .option],
                      InputSource.allCases.map(\.menuTitle) == ["1 Windows / DP", "2 HDMI", "3 Mac / USB-C"],
                      Profiles.defaults.followTarget(for: .changed(.mouse, from: 3, to: 1)) == .displayPort,
                      Profiles.defaults.followTarget(for: .changed(.keyboard, from: 3, to: 2)) == nil,
                      Profiles.defaults.followTarget(for: .connected(.keyboard, channel: 3, initial: true)) == nil,
                      Profiles.defaults.followTarget(for: .connected(.keyboard, channel: 3, initial: false)) == .usbC,
                      Profiles.defaults.followTarget(for: .connected(.mouse, channel: 2, initial: false)) == nil,
                      let event = EasySwitchNotification.channels(in: [0x11, 0xFF, 0x09, 0, 2, 0], featureIndex: 0x09),
                      event.from == 3, event.to == 1,
                      EasySwitchNotification.channels(in: [0x11, 0xFF, 0x09, 0, 2, 2], featureIndex: 0x09) == nil else {
                    throw SwitchError("switch/notification compatibility test failed")
                }
                print("PASS: subprocess timeout/output, shared menu/hotkeys, startup/reconnect routing, DDC codes, HID++ notifications")
                if Bundle.main.bundleURL.pathExtension == "app" {
                    let example = try Profiles.load(Profiles.bundledURL)
                    guard example.hotkeys, !example.easySwitch, example.codes == Profiles.defaults.codes,
                          example.dp.mouse == 1, example.mac.keyboard == 3 else {
                        throw SwitchError("bundled profile mismatch")
                    }
                    let custom = """
                    <profiles monitor="Office Panel">
                      <input name="USB-C" code="18" mouse="1" keyboard="2"/>
                      <input name="DP" code="16" mouse="0" keyboard="3"/>
                      <input name="HDMI" mouse="0" keyboard="0"/>
                    </profiles>
                    """
                    let test = try Profiles.parse(Data(custom.utf8))
                    guard test.codes[.displayPort] == 16, test.matchesMonitor("office panel"),
                          !test.matchesMonitor("Office Panel 2"),
                          test.followTarget(for: .changed(.keyboard, from: 2, to: 3)) == .displayPort,
                          test.followTarget(for: .changed(.keyboard, from: 3, to: 1)) == nil,
                          test.followTarget(for: .changed(.mouse, from: 1, to: 3)) == nil,
                          test.followTarget(for: .connected(.keyboard, channel: 2, initial: false)) == .usbC,
                          (try? Profiles.parse(Data(custom.replacingOccurrences(of: "16", with: "18").utf8))) == nil
                    else { throw SwitchError("custom profile routing failed") }
                    print("PASS: shared profile, custom DDC codes, mapped/disabled devices, duplicate rejection")
                    let icon = menuIcon()
                    guard let file = Bundle.main.object(forInfoDictionaryKey: "CFBundleIconFile") as? String,
                          let url = Bundle.main.resourceURL?.appendingPathComponent(file),
                          let image = NSImage(contentsOf: url), image.isValid,
                          icon.isTemplate, icon.size == NSSize(width: 20, height: 18),
                          InputSource.allCases.map(\.key.code) == [kVK_ANSI_1,kVK_ANSI_2,kVK_ANSI_3].map(UInt32.init)
                    else { throw SwitchError("bundle icon or menu contract failed") }
                    print("PASS: packaged icon, menu template, physical key codes 1/2/3")
                }
                exit(EXIT_SUCCESS)
            } catch {
                FileHandle.standardError.write(Data("FAIL: \(error.localizedDescription)\n".utf8))
                exit(EXIT_FAILURE)
            }
        }
        let app = NSApplication.shared
        let delegate = DisplaySwitchApp()
        app.delegate = delegate
        app.setActivationPolicy(.accessory)
        withExtendedLifetime(delegate) { app.run() }
    }

    private static func menuIcon() -> NSImage {
        // Keep the screen and both arrows legible at menu-bar size on either appearance.
        let image = NSImage(size: NSSize(width: 20, height: 18), flipped: false) { _ in
            NSColor.black.setStroke()
            let frame = NSBezierPath(roundedRect: NSRect(x: 1.5, y: 6.75, width: 17, height: 10.5),
                                     xRadius: 1.8, yRadius: 1.8)
            frame.lineWidth = 1.4
            frame.lineJoinStyle = .round
            frame.lineCapStyle = .round
            for (start, tip, y, delta): (CGFloat, CGFloat, CGFloat, CGFloat) in
                [(5.5, 14.5, 13.6, -1.8), (14.5, 5.5, 10.4, 1.8)] {
                frame.move(to: NSPoint(x: start, y: y))
                frame.line(to: NSPoint(x: tip, y: y))
                frame.move(to: NSPoint(x: tip + delta, y: y + 1.3))
                frame.line(to: NSPoint(x: tip, y: y))
                frame.line(to: NSPoint(x: tip + delta, y: y - 1.3))
            }
            frame.stroke()

            // Use negative space for keys and scroll wheel so tinting stays automatic.
            NSColor.black.setFill()
            let controls = NSBezierPath(roundedRect: NSRect(x: 0.5, y: 0, width: 13.5, height: 4.75),
                                        xRadius: 1, yRadius: 1)
            controls.windingRule = .evenOdd
            for x in [2.0, 5.0, 8.0, 11.0] {
                controls.appendRect(NSRect(x: x, y: 2.75, width: 1.5, height: 1))
            }
            controls.appendRect(NSRect(x: 4, y: 1, width: 6.5, height: 0.9))
            controls.appendRoundedRect(NSRect(x: 15.25, y: 0, width: 4.25, height: 5.25),
                                       xRadius: 2, yRadius: 2)
            controls.appendRect(NSRect(x: 16.875, y: 2.75, width: 1, height: 1.5))
            controls.fill()
            return true
        }
        image.isTemplate = true
        image.accessibilityDescription = "Input Tandem"
        return image
    }

    func applicationDidFinishLaunching(_ notification: Notification) {
        statusItem.button?.image = Self.menuIcon()
        statusItem.button?.toolTip = "Input Tandem"

        let menu = NSMenu(title: "Input Tandem")
        menu.addItem(status)
        let settings = NSMenuItem(title: "显示配置文件…", action: #selector(revealProfile), keyEquivalent: ",")
        settings.target = self
        do {
            usesLocalProfile = FileManager.default.fileExists(atPath: Profiles.localURL.path)
            profiles = try Profiles.load(usesLocalProfile ? Profiles.localURL : Profiles.bundledURL)
            display.profiles = profiles
        } catch {
            // No watcher, hotkeys, or DDC queries until the user's profile is fixed.
            status.title = "配置不可用，切换已暂停"
            status.toolTip = error.localizedDescription
            menu.addItem(NSMenuItem(title: error.localizedDescription, action: nil, keyEquivalent: ""))
            menu.addItem(settings)
            menu.addItem(withTitle: "退出", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")
            statusItem.menu = menu
            return
        }
        menu.addItem(.separator())
        for source in InputSource.allCases {
            let title = source.menuTitle
            let item = NSMenuItem(title: title, action: #selector(selectInput(_:)), keyEquivalent: "")
            item.target = self
            item.tag = Int(source.rawValue)
            inputItems[source] = item
            menu.addItem(item)
        }
        let video = NSMenu(title: "仅切换屏幕")
        for source in InputSource.allCases {
            let item = video.addItem(withTitle: source.menuTitle, action: #selector(selectScreenOnly(_:)), keyEquivalent: "")
            item.tag = Int(source.rawValue)
            item.target = self
        }
        let videoItem = menu.addItem(withTitle: "仅切换屏幕", action: nil, keyEquivalent: "")
        videoItem.submenu = video
        if profiles.hotkeys, !registerHotKeys() {
            menu.addItem(NSMenuItem(title: "部分全局快捷键不可用", action: nil, keyEquivalent: ""))
        }
        menu.addItem(.separator())
        let follow = menu.addItem(withTitle: "屏幕跟随 Easy-Switch",
                                  action: #selector(toggleEasySwitchFollow(_:)), keyEquivalent: "")
        follow.target = self
        follow.state = followsEasySwitch ? .on : .off
        let departure = menu.addItem(withTitle: "K390 主动离开时切到 DP",
                                     action: #selector(toggleKeyboardDeparture(_:)), keyEquivalent: "")
        departure.target = self
        departure.state = keyboardDepartureEnabled ? .on : .off
        let mapping = NSMenuItem(title: "DP \(profiles.dp.description)  ·  USB-C \(profiles.mac.description)", action: nil, keyEquivalent: "")
        menu.addItem(mapping)
        menu.addItem(settings)
        let health = menu.addItem(withTitle: "版本与权限自检（只读）…",
                                  action: #selector(showHealth), keyEquivalent: "")
        health.target = self
        let check = menu.addItem(withTitle: "预检 DP 联动…",
                                 action: #selector(checkEasySwitch), keyEquivalent: "")
        check.target = self
        let refresh = menu.addItem(withTitle: "读取当前输入", action: #selector(refreshInput), keyEquivalent: "r")
        refresh.target = self
        menu.addItem(withTitle: "退出", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")
        statusItem.menu = menu
        logger.notice("Menu ready with \(self.hotKeys.count) global Ctrl+Option shortcuts: 1 Windows / DP, 2 HDMI, 3 Mac / USB-C")
        logger.notice("Easy-Switch input monitoring granted: \(EasySwitch.hasInputMonitoring)")
        NSWorkspace.shared.notificationCenter.addObserver(
            self, selector: #selector(prepareForSleep), name: NSWorkspace.willSleepNotification, object: nil
        )
        NSWorkspace.shared.notificationCenter.addObserver(
            self, selector: #selector(resetAfterWake), name: NSWorkspace.didWakeNotification, object: nil
        )
        startEasySwitchWatcher()
        // Login can precede Bluetooth availability or the existing input-monitoring grant becoming available.
        watcherRecoveryTimer = Timer.scheduledTimer(withTimeInterval: 10, repeats: true) { [weak self] _ in
            Task { @MainActor in self?.startEasySwitchWatcher() }
        }
        refreshInput()
    }

    @objc private func prepareForSleep() {
        sleeping = true
        unlinkedSelectionUntil = nil
        pendingKeyboardDeparture?.cancel()
        queuedInput = nil
        queuedFollowEvent = nil
        manualSuppressUntil = nil
        recentFollow = nil
        dpOrigin = nil
        easySwitchWatcher?.cancel()
        easySwitchWatcher = nil
    }

    @objc private func resetAfterWake() {
        // Wake may be delivered without a matching sleep notification.
        prepareForSleep()
        sleeping = false
        startEasySwitchWatcher()
    }

    func applicationWillTerminate(_ notification: Notification) {
        watcherRecoveryTimer?.invalidate()
        easySwitchWatcher?.cancel()
        pendingKeyboardDeparture?.cancel()
        for key in hotKeys { UnregisterEventHotKey(key) }
        if let eventHandler { RemoveEventHandler(eventHandler) }
    }

    @objc private func selectInput(_ item: NSMenuItem) {
        guard let source = InputSource(rawValue: Int32(item.tag)) else { return }
        requestSwitch(to: source)
    }

    @objc private func selectScreenOnly(_ item: NSMenuItem) {
        guard let source = InputSource(rawValue: Int32(item.tag)) else { return }
        requestSwitch(to: source, screenOnly: true)
    }

    @objc private func revealProfile() {
        let url = Profiles.localURL
        do {
            if !FileManager.default.fileExists(atPath: url.path) {
                try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
                try FileManager.default.copyItem(at: Profiles.bundledURL, to: url)
                if followsEasySwitch != profiles.easySwitch {
                    try Profiles.saveFollow(followsEasySwitch, to: url)
                }
            }
            NSWorkspace.shared.activateFileViewerSelecting([url])
            showMessage("配置文件", detail: "编辑 profiles.xml 后退出并重新打开 Input Tandem 以应用新设置。")
        } catch {
            showMessage("无法显示配置文件", detail: error.localizedDescription)
        }
    }

    @objc private func refreshInput() {
        guard !busy, !presentingDialog else { return }
        run(status: "正在读取输入源…", showError: false) { display in
            "当前输入为 \(try display.readInput())"
        }
    }

    fileprivate func requestSwitch(to source: InputSource, screenOnly: Bool = false) {
        guard !sleeping, !presentingDialog else { return }
        pendingKeyboardDeparture?.cancel()
        queuedFollowEvent = nil
        if busy {
            queuedInput = source
            queuedScreenOnly = screenOnly
            return
        }
        manualSuppressUntil = .now + .seconds(4)
        record("manual.start: " + source.name)
        if source == .displayPort, !screenOnly, easySwitchChannels.isLinked {
            let channels = easySwitchChannels
            let local = profiles.mac
            guard EasySwitch.hasInputMonitoring else {
                manualSuppressUntil = nil
                record("dp.permission_required")
                status.title = "未切换。键鼠联动需要输入监控，可选「仅切换屏幕」。"
                showMessage("未切换：输入监控不可用", detail: "请检查权限。如只需切换视频，请从菜单选择「仅切换屏幕」。")
                return
            }
            run(status: "正在准备切换到 Windows / DP…", showError: true, manual: source) { display in
                try EasySwitch.handoff(to: channels, local: local) { try display.switchInput(to: .displayPort) }
            }
            return
        }
        run(status: "正在切换到 \(source.name)…", showError: true, manual: source, displayOnly: source == .displayPort) { display in
            try display.switchInput(to: source)
            return "已发送切换到 \(source.name) 的指令"
        }
    }

    private var followsEasySwitch: Bool {
        if usesLocalProfile { return profiles.easySwitch }
        return UserDefaults.standard.object(forKey: followPreferencesKey) as? Bool ?? profiles.easySwitch
    }

    private var keyboardDepartureEnabled: Bool {
        profiles.canFollowKeyboard && UserDefaults.standard.bool(forKey: keyboardDisconnectPreference)
    }

    @objc private func toggleKeyboardDeparture(_ item: NSMenuItem) {
        guard profiles.canFollowKeyboard else {
            showMessage("无法启用", detail: "请先配置 DP 和 USB-C 两个不同的键盘档位。")
            return
        }
        let enable = !keyboardDepartureEnabled
        if enable {
            let alert = NSAlert()
            alert.messageText = "只在 Mac 和 DP 电脑之间使用 K390"
            alert.informativeText = "键盘离开 Mac 时，应用会把显示器和鼠标切到 DP 电脑。请只使用 Mac 和 DP 电脑对应的两个档位，因为离开时键盘没有报告目标档位。"
            alert.addButton(withTitle: "开启")
            alert.addButton(withTitle: "取消")
            guard show(alert) == .alertFirstButtonReturn else { return }
        } else {
            pendingKeyboardDeparture?.cancel()
        }
        UserDefaults.standard.set(enable, forKey: keyboardDisconnectPreference)
        item.state = enable ? .on : .off
    }

    @objc private func toggleEasySwitchFollow(_ item: NSMenuItem) {
        let enable = !followsEasySwitch
        if enable, !checkInputMonitoring() { return }
        if FileManager.default.fileExists(atPath: Profiles.localURL.path) {
            do {
                try Profiles.saveFollow(enable, to: Profiles.localURL)
                profiles.easySwitch = enable
                usesLocalProfile = true
            } catch {
                showMessage("无法保存跟随设置", detail: error.localizedDescription)
                return
            }
        } else {
            usesLocalProfile = false
            UserDefaults.standard.set(enable, forKey: followPreferencesKey)
        }
        item.state = enable ? .on : .off
        if enable {
            startEasySwitchWatcher()
        } else {
            easySwitchWatcher?.cancel()
            easySwitchWatcher = nil
            pendingKeyboardDeparture?.cancel()
            queuedFollowEvent = nil
            recentFollow = nil
            dpOrigin = nil
        }
    }

    private func startEasySwitchWatcher() {
        guard !sleeping, followsEasySwitch, !profiles.watchedDevices.isEmpty else { return }
        guard EasySwitch.hasInputMonitoring else {
            if easySwitchWatcher != nil { record("monitor.unavailable") }
            easySwitchWatcher?.cancel()
            easySwitchWatcher = nil
            pendingKeyboardDeparture?.cancel()
            pendingKeyboardDeparture = nil
            delayedMouseReturn = false
            queuedFollowEvent = nil
            recentFollow = nil
            dpOrigin = nil
            return
        }
        guard easySwitchWatcher == nil else { return }
        record("monitor.start")
        let models = profiles.watchedDevices
        easySwitchWatcher = Task { [weak self] in
            for await event in EasySwitch.events(models: models) {
                guard !Task.isCancelled else { return }
                self?.followEasySwitch(event)
            }
            if !Task.isCancelled { self?.easySwitchWatcher = nil }
        }
    }

    @objc private func showHealth() {
        let info = Bundle.main.infoDictionary
        let version = info?["CFBundleShortVersionString"] as? String ?? "?"
        let build = info?["CFBundleVersion"] as? String ?? "?"
        let detail = EasySwitch.monitoringState.summary(follow: followsEasySwitch,
            departure: keyboardDepartureEnabled, watching: easySwitchWatcher != nil)
        showMessage("Input Tandem \(version)（\(build)）", detail: detail)
    }

    // Only fixed stage names, known models and input names are public.
    private func record(_ event: String) {
        logger.notice("Switch \(event, privacy: .public)")
    }

    private func followEasySwitch(_ event: EasySwitchEvent) {
        guard !sleeping else { return }
        if case .connected(.keyboard, _, _) = event {
            unlinkedSelectionUntil = nil
            if pendingKeyboardDeparture?.isCancelled == false { record("k390.reconnected") }
            pendingKeyboardDeparture?.cancel()
            pendingKeyboardDeparture = nil
        } else if case .connected(.mouse, let channel, false) = event, channel == profiles.mac.mouse,
                  pendingKeyboardDeparture?.isCancelled == false {
            delayedMouseReturn = true
            record("k390.mouse_deferred")
            return
        }
        guard followsEasySwitch, !presentingDialog, EasySwitch.hasInputMonitoring else { return }
        // An explicit target takes precedence over the ambiguous two-host fallback,
        // even when the HID disappearance and the target report arrive out of order.
        if case .changed(.keyboard, let from, let to) = event, from == profiles.mac.keyboard {
            if to != profiles.dp.keyboard {
                pendingKeyboardDeparture?.cancel()
                pendingKeyboardDeparture = nil
                unlinkedSelectionUntil = .now + .seconds(4)
                record("k390.unlinked_target")
                return
            }
            unlinkedSelectionUntil = nil
        }
        if let until = manualSuppressUntil, ContinuousClock.now < until {
            record("manual.echo_guard")
            return
        }
        if case .keyboardDisconnected(let address, let channel, let observedAt) = event {
            if let until = unlinkedSelectionUntil, ContinuousClock.now < until { return }
            guard keyboardDepartureEnabled, profiles.canFollowKeyboard, channel == profiles.mac.keyboard, queuedInput == nil else {
                record("k390.ineligible")
                return
            }
            if let last = recentFollow, last.source == .displayPort, ContinuousClock.now - last.time < .seconds(4) {
                record("k390.dp_echo")
                return
            }
            if pendingKeyboardDeparture?.isCancelled != false { delayedMouseReturn = false }
            pendingKeyboardDeparture?.cancel()
            record("k390.pending")
            let display = display
            pendingKeyboardDeparture = Task { [weak self] in
                defer {
                    if !Task.isCancelled, let owner = self {
                        owner.pendingKeyboardDeparture = nil
                        if owner.delayedMouseReturn {
                            owner.delayedMouseReturn = false
                            owner.followEasySwitch(.connected(.mouse, channel: owner.profiles.mac.mouse, initial: false))
                        }
                    }
                }
                // Allow another 400 ms HID poll to cancel a transient disconnect.
                do { try await Task.sleep(for: .milliseconds(650)) } catch { return }
                let confirmed = await Task.detached(priority: .userInitiated) {
                    BluetoothDisconnect.wasInitiatedByKeyboard(address: address, observedAt: observedAt)
                }.value
                guard !Task.isCancelled, let self else { return }
                guard confirmed else { self.record("k390.unconfirmed"); return }
                // A status refresh can overlap physical departure. Do not race its DDC read.
                let deadline = ContinuousClock.now + .seconds(2)
                while self.busy {
                    guard ContinuousClock.now < deadline else { self.record("k390.busy_timeout"); return }
                    do { try await Task.sleep(for: .milliseconds(40)) } catch { return }
                }
                let input = await Task.detached(priority: .userInitiated) { try? display.readInput() }.value
                guard !Task.isCancelled else { return }
                guard input == InputSource.usbC.name else {
                    self.record(input == nil ? "k390.input_unreadable" : "k390.not_usb")
                    return
                }
                self.record("k390.confirmed")
                self.delayedMouseReturn = false
                self.pendingKeyboardDeparture = nil
                self.followEasySwitch(.changed(.keyboard, from: self.profiles.mac.keyboard, to: self.profiles.dp.keyboard))
            }
            return
        }
        guard let source = profiles.followTarget(for: event) else { return }
        if let last = recentFollow, ContinuousClock.now - last.time < .seconds(4) {
            if last.source == source {
                // The last explicit change from the same device supersedes its queued return.
                if busy, case .changed(let origin, _, _) = event,
                   case .connected(let returning, _, _)? = queuedFollowEvent, returning == origin {
                    queuedFollowEvent = nil
                    record("follow.cancel_queued_return")
                }
                return
            }
            // A companion still trying to connect to the Mac can echo the handoff.
            // Always allow the initiating device to switch back immediately.
            if last.source == .displayPort, case .connected(let device, _, _) = event,
               let dpOrigin, device != dpOrigin { record("follow.companion_echo"); return }
        }
        if busy {
            // Keep latest valid event; a manually queued action always wins.
            if queuedInput == nil { queuedFollowEvent = event }
            return
        }
        pendingKeyboardDeparture?.cancel()
        recentFollow = (source, .now)
        switch event {
        case .changed(let device, _, _):
            dpOrigin = device
            let channels = easySwitchChannels
            let local = profiles.mac
            // Physical departure must switch the screen even if the other device is disconnected.
            run(status: "Easy-Switch 正在切换到 Windows / DP…", showError: false, failureTitle: "Easy-Switch 联动失败") { display in
                try EasySwitch.followToDisplayPort(from: device, channels: channels, local: local) {
                    try display.switchInput(to: .displayPort, automatic: true)
                }
            }
        case .connected(_, _, _):
            dpOrigin = nil
            // An incoming Mac channel only changes the screen; do not send a reciprocal HID command.
            run(status: "Easy-Switch 正在切换到 Mac / USB-C…", showError: false, failureTitle: "Easy-Switch 回切失败") { display in
                try display.switchInput(to: .usbC, automatic: true)
                return "已处理 Mac / USB-C 回切"
            }
        case .keyboardDisconnected: break
        }
    }

    @objc private func checkEasySwitch() {
        guard !busy, !presentingDialog else { return }
        let channels = easySwitchChannels
        let local = profiles.mac
        run(status: "正在预检 DP 联动…", showError: true, successTitle: "预检通过，未发送切换命令") { display in
            let current = try display.readInput()
            let availability = try EasySwitch.handoff(to: channels, local: local, checkOnly: true) {
                throw SwitchError("预检不能发送切换命令。")
            }
            return "当前输入：\(current)\n\(availability)"
        }
    }

    private func checkInputMonitoring() -> Bool {
        guard !EasySwitch.hasInputMonitoring else { return true }
        let alert = NSAlert()
        alert.messageText = "Easy-Switch 需要输入监控权限"
        alert.informativeText = "macOS 需要这项权限才能读取两台罗技设备的 Easy-Switch 响应。请在「隐私与安全性 → 输入监控」中允许Input Tandem，然后重新打开应用。"
        alert.addButton(withTitle: "打开输入监控设置")
        alert.addButton(withTitle: "取消")
        if show(alert) == .alertFirstButtonReturn {
            EasySwitch.requestInputMonitoring()
            if let settings = URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_ListenEvent") {
                NSWorkspace.shared.open(settings)
            }
        }
        return false
    }

    @discardableResult
    private func show(_ alert: NSAlert) -> NSApplication.ModalResponse {
        presentingDialog = true
        defer { presentingDialog = false }
        NSApp.activate()
        return alert.runModal()
    }

    private func showMessage(_ title: String, detail: String) {
        let alert = NSAlert()
        alert.messageText = title
        alert.informativeText = detail
        show(alert)
    }

    private func run(
        status title: String, showError: Bool, successTitle: String? = nil,
        failureTitle: String? = nil, onSuccess: (() -> Void)? = nil,
        manual: InputSource? = nil, displayOnly: Bool = false,
        operation: @escaping @Sendable (DellDisplay) throws -> String
    ) {
        busy = true
        status.title = title
        status.toolTip = nil
        let display = self.display
        let followOrigin = dpOrigin
        Task {
            let result = await Task.detached(priority: .userInitiated) {
                Result { try operation(display) }
            }.value
            busy = false

            switch result {
            case .success(let message):
                if let manual {
                    record(displayOnly ? "dp.display_only" : "manual.sent: " + manual.name)
                } else if failureTitle != nil {
                    record(followOrigin == nil ? "follow.usb_processed" : "follow.dp_sent")
                }
                status.title = successTitle ?? message
                logger.notice("Operation completed")
                onSuccess?()
            case .failure(let partial as PartialHandoff):
                // Keep echo protection when the screen may have already left the Mac.
                status.title = "DP 联动不完整，请手动切档：" + partial.names + "（" + profiles.dp.description + "）"
                status.toolTip = partial.localizedDescription
                record("dp.partial: " + partial.names)
            case .failure(let error):
                if error is DellDisplay.WriteFailure {
                    record("ddc.write_failed")
                } else if manual == .displayPort {
                    record("dp.preflight_failed")
                }
                if let manual {
                    manualSuppressUntil = nil
                    record("manual.failed: " + manual.name)
                }
                if failureTitle != nil {
                    record("follow.failed")
                    recentFollow = nil
                    dpOrigin = nil
                }
                status.title = failureTitle ?? (showError ? "操作失败" : "无法读取当前输入")
                status.toolTip = error.localizedDescription
                logger.error("Operation failed; see local menu for details")
            }
            if let source = queuedInput {
                queuedInput = nil
                requestSwitch(to: source, screenOnly: queuedScreenOnly)
            } else if let event = queuedFollowEvent {
                queuedFollowEvent = nil
                followEasySwitch(event)
            } else {
                switch result {
                case .success(let message):
                    if let successTitle { showMessage(successTitle, detail: message) }
                case .failure(let error):
                    if showError && !(error is PartialHandoff) { showMessage("操作失败", detail: error.localizedDescription) }
                }
            }
        }
    }

    private func registerHotKeys() -> Bool {
        var event = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
        let context = Unmanaged.passUnretained(self).toOpaque()
        let target = GetApplicationEventTarget()
        guard InstallEventHandler(target, receiveHotKey, 1, &event, context, &eventHandler) == noErr else {
            return false
        }

        for source in InputSource.allCases {
            let id = EventHotKeyID(signature: hotKeySignature, id: UInt32(source.rawValue))
            var ref: EventHotKeyRef?
            let result = RegisterEventHotKey(source.key.code, hotKeyModifiers, id, target, 0, &ref)
            if result == noErr, let ref {
                hotKeys.append(ref)
                inputItems[source]?.keyEquivalent = source.key.display
                inputItems[source]?.keyEquivalentModifierMask = menuHotKeyModifiers
            }
        }
        return hotKeys.count == InputSource.allCases.count
    }
}
