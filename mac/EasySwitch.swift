import Foundation
import IOKit.hid
import IOKit.hidsystem
import os

enum LogitechDevice: Int, CaseIterable, Sendable {
    case mouse = 0xB01A
    case keyboard = 0xB377

    var name: String {
        switch self {
        case .mouse: "MX Anywhere 2S"
        case .keyboard: "Pebble K390"
        }
    }
}

struct EasySwitchChannels: Sendable {
    let mouse: Int
    let keyboard: Int

    var active: [LogitechDevice] { LogitechDevice.allCases.filter { self[$0] != 0 } }
    var isLinked: Bool { mouse != 0 || keyboard != 0 }
    var description: String {
        let k = keyboard == 0 ? "–" : String(keyboard)
        let m = mouse == 0 ? "–" : String(mouse)
        return "键 \(k) 鼠 \(m)"
    }

    subscript(device: LogitechDevice) -> Int {
        device == .mouse ? mouse : keyboard
    }
}

enum EasySwitchEvent: Sendable {
    case connected(LogitechDevice, channel: Int, initial: Bool)
    case changed(LogitechDevice, from: Int, to: Int)
    case keyboardDisconnected(address: String, channel: Int, observedAt: Date)
}

enum MonitoringState {
    case granted, denied, unknown

    func summary(follow: Bool, departure: Bool, watching: Bool) -> String {
        let permission = switch self {
        case .granted: "输入监控已允许"
        case .denied: "输入监控未允许"
        case .unknown: "暂时无法确认输入监控状态"
        }
        let state: String
        if !follow {
            state = "已按原设置关闭自动跟随。"
        } else if self != .granted {
            state = "自动跟随不可用。请先核对应用版本和系统中的输入监控状态。"
        } else {
            state = watching ? "监听任务已启动，设备连接需另行检查。" : "监听任务尚未启动，稍后再检查。"
        }
        let manual = self == .granted ? "" : "\n键鼠联动不可用。如只需要视频，请选择「仅切换屏幕」。"
        return permission + "。\n" + state + manual
            + "\nK390 离开选项" + (departure ? "已开启" : "已关闭")
            + "。本检查不切换设备，也不申请权限。"
    }
}

enum EasySwitch {
    static var monitoringState: MonitoringState {
        switch IOHIDCheckAccess(kIOHIDRequestTypeListenEvent) {
        case kIOHIDAccessTypeGranted: .granted
        case kIOHIDAccessTypeDenied: .denied
        default: .unknown
        }
    }

    static var hasInputMonitoring: Bool {
        monitoringState == .granted
    }

    static func requestInputMonitoring() {
        _ = IOHIDRequestAccess(kIOHIDRequestTypeListenEvent)
    }

    static func handoff(to channels: EasySwitchChannels, local: EasySwitchChannels, checkOnly: Bool = false,
                        switchDisplay: () throws -> Void) throws -> String {
        guard channels.isLinked else {
            if !checkOnly { try switchDisplay() }
            return "仅切换屏幕，DP 未配置联动设备。"
        }
        return try withConnectedDevices(channels.active) { devices in
            for host in devices {
                let state = try host.readState()
                let target = channels[host.model]
                guard local[host.model] == 0 || local[host.model] == state.currentChannel else {
                    throw SwitchError("\(host.model.name) 当前档位与 USB-C 配置不符，未发送切换命令。")
                }
                guard (1...state.channelCount).contains(target) else {
                    throw SwitchError("\(host.model.name) 没有 \(target) 号档位。")
                }
                guard target != state.currentChannel else {
                    throw SwitchError("\(host.model.name) 的 \(target) 号档位当前连着这台 Mac。请检查 profiles.xml 中的 DP 目标档位。")
                }
                try host.checkPairing(channel: target)
            }

            if checkOnly { return "DP 目标：\(channels.description)" }
            try switchDisplay()
            var failures: [LogitechDevice] = []
            var details: [String] = []
            for host in devices {
                do {
                    try host.switchTo(channel: channels[host.model])
                } catch {
                    failures.append(host.model)
                    details.append("\(host.model.name)\n\(error.localizedDescription)")
                }
            }
            guard failures.isEmpty else {
                throw PartialHandoff(devices: failures, detail: details.joined(separator: "\n"))
            }
            return "已处理 DisplayPort 和已配置设备的切换指令"
        }
    }

    static func followToDisplayPort(
        from device: LogitechDevice, channels: EasySwitchChannels, local: EasySwitchChannels,
        switchDisplay: () throws -> Void
    ) throws -> String {
        try switchDisplay()
        let companion: LogitechDevice = device == .keyboard ? .mouse : .keyboard
        guard channels[companion] != 0 else { return "已处理 DisplayPort 切换，另一台设备未配置。" }
        do {
            try withConnectedDevices([companion]) { devices in
                let host = devices[0]
                let state = try host.readState()
                let target = channels[companion]
                guard local[companion] == 0 || local[companion] == state.currentChannel else {
                    throw SwitchError("\(companion.name) 当前档位与 USB-C 配置不符。")
                }
                guard (1...state.channelCount).contains(target), target != state.currentChannel else {
                    throw SwitchError("\(companion.name) 的 DP 档位无法用于切换。")
                }
                try host.checkPairing(channel: target)
                try host.switchTo(channel: target)
            }
        } catch {
            throw PartialHandoff(devices: [companion], detail: error.localizedDescription)
        }
        return "已发送 DisplayPort 和 \(companion.name) 切换指令"
    }

    static func events(models: [LogitechDevice]) -> AsyncStream<EasySwitchEvent> {
        AsyncStream(bufferingPolicy: .bufferingNewest(16)) { continuation in
            let stopped = OSAllocatedUnfairLock(initialState: false)
            continuation.onTermination = { _ in stopped.withLock { $0 = true } }
            DispatchQueue.global(qos: .utility).async {
                watchDevices(models: models, while: { !stopped.withLock { $0 } }) { _ = continuation.yield($0) }
                continuation.finish()
            }
        }
    }

    private static func watchDevices(models: [LogitechDevice], while active: () -> Bool, send event: @escaping @Sendable (EasySwitchEvent) -> Void) {
        let manager = makeManager(for: models)
        let runLoop = CFRunLoopGetCurrent()!
        IOHIDManagerScheduleWithRunLoop(manager, runLoop, CFRunLoopMode.defaultMode.rawValue)
        defer { IOHIDManagerUnscheduleFromRunLoop(manager, runLoop, CFRunLoopMode.defaultMode.rawValue) }
        let clock = ContinuousClock()
        // Establish an initial baseline without changing screens on login/permission recovery.
        let initialDeadline = clock.now + .seconds(3)
        var initialDevices: Set<LogitechDevice> = []
        var attached: [LogitechDevice: LogitechHIDDevice] = [:]
        var retryAfter: [LogitechDevice: ContinuousClock.Instant] = [:]
        let logger = Logger(subsystem: "local.dell-input-switch", category: "EasySwitch")

        while active() {
            let devices = IOHIDManagerCopyDevices(manager) as? Set<IOHIDDevice> ?? []
            for model in models {
                let matches = matchingDevices(model, in: devices)
                guard matches.count == 1, let device = matches.first else {
                    if matches.isEmpty, model == .keyboard, let host = attached[model],
                       let address = host.bluetoothAddress, let channel = host.currentChannel {
                        event(.keyboardDisconnected(address: address, channel: channel, observedAt: Date()))
                    }
                    attached[model] = nil
                    initialDevices.remove(model)
                    retryAfter[model] = nil
                    continue
                }
                if clock.now < initialDeadline { initialDevices.insert(model) }
                if attached[model]?.matches(device) == true { continue }
                if let deadline = retryAfter[model], clock.now < deadline { continue }
                attached[model] = nil

                do {
                    let host = try LogitechHIDDevice(model: model, device: device, observing: true)
                    let state = try host.readState()
                    host.onHostChange = { from, to in
                        guard from == state.currentChannel, to <= state.channelCount else { return }
                        logger.notice("\(model.name, privacy: .public) Easy-Switch \(from) → \(to)")
                        event(.changed(model, from: from, to: to))
                    }
                    attached[model] = host
                    retryAfter[model] = nil
                    logger.notice("Watching \(model.name, privacy: .public) on channel \(state.currentChannel)")
                    let initial = initialDevices.remove(model) != nil || clock.now < initialDeadline
                    event(.connected(model, channel: state.currentChannel, initial: initial))
                } catch {
                    if retryAfter[model] == nil {
                        logger.error("Watcher unavailable for \(model.name, privacy: .public)")
                    }
                    retryAfter[model] = clock.now + .seconds(4)
                }
            }
            if CFRunLoopRunInMode(.defaultMode, 0.4, false) == .finished {
                Thread.sleep(forTimeInterval: 0.4)
            }
        }
    }

    private static func withConnectedDevices<T>(
        _ models: [LogitechDevice], _ action: ([LogitechHIDDevice]) throws -> T
    ) throws -> T {
        guard hasInputMonitoring else {
            throw SwitchError("请在系统设置的「隐私与安全性 → 输入监控」中允许Input Tandem，然后重新打开应用。")
        }
        let manager = makeManager(for: models)
        let devices = IOHIDManagerCopyDevices(manager) as? Set<IOHIDDevice> ?? []

        return try withExtendedLifetime(manager) {
            let hosts = try models.map { model in
                let matches = matchingDevices(model, in: devices)
                guard let device = matches.first else {
                    throw SwitchError("找不到 \(model.name) 的 Easy-Switch 接口。请唤醒设备并确认它通过蓝牙连接到了这台 Mac。")
                }
                guard matches.count == 1 else {
                    throw SwitchError("检测到多个 \(model.name) 的 Easy-Switch 接口。请只连接要切换的设备。")
                }
                return try LogitechHIDDevice(model: model, device: device)
            }
            return try action(hosts)
        }
    }

    private static func makeManager(for models: [LogitechDevice]) -> IOHIDManager {
        let manager = IOHIDManagerCreate(kCFAllocatorDefault, 0)
        let matching = models.map { model in
            [
                kIOHIDVendorIDKey: 0x046D,
                kIOHIDProductIDKey: model.rawValue,
                kIOHIDDeviceUsagePageKey: 0xFF43,
                kIOHIDDeviceUsageKey: 0x0202
            ]
        }
        IOHIDManagerSetDeviceMatchingMultiple(manager, matching as CFArray)
        return manager
    }

    private static func matchingDevices(_ model: LogitechDevice, in devices: Set<IOHIDDevice>) -> Set<IOHIDDevice> {
        devices.filter { IOHIDDeviceGetProperty($0, kIOHIDProductIDKey as CFString) as? Int == model.rawValue }
    }
}

private final class LogitechHIDDevice {
    private enum Report: UInt8, CaseIterable {
        case long = 0x11
        case short = 0x10

        var length: Int { self == .long ? 20 : 7 }
    }

    let model: LogitechDevice
    private let device: IOHIDDevice
    private let inputBuffer: UnsafeMutablePointer<UInt8>
    private let inputSize: Int
    private let runLoop: CFRunLoop
    private let softwareIDs: ClosedRange<UInt8>
    private var received: [UInt8]?
    private var softwareID: UInt8
    private var report = Report.long
    private var changeHostIndex: UInt8 = 0
    let bluetoothAddress: String?
    private(set) var currentChannel: Int?
    var onHostChange: ((Int, Int) -> Void)?

    init(model: LogitechDevice, device: IOHIDDevice, observing: Bool = false) throws {
        let result = IOHIDDeviceOpen(device, 0)
        guard result == kIOReturnSuccess else {
            throw SwitchError("无法打开 \(model.name) 的 Easy-Switch 接口（\(result)）。")
        }
        self.model = model
        self.device = device
        bluetoothAddress = IOHIDDeviceGetProperty(device, "DeviceAddress" as CFString) as? String
        runLoop = CFRunLoopGetCurrent()
        softwareIDs = observing ? 0x04...0x07 : 0x08...0x0F
        softwareID = softwareIDs.upperBound
        let maxInputSize = IOHIDDeviceGetProperty(device, kIOHIDMaxInputReportSizeKey as CFString) as? Int ?? 0
        inputSize = max(64, maxInputSize)
        inputBuffer = .allocate(capacity: inputSize)

        IOHIDDeviceRegisterInputReportCallback(device, inputBuffer, inputSize, { context, result, _, _, id, bytes, count in
            guard let context, result == kIOReturnSuccess, count > 0,
                  let report = Report(rawValue: id == 0 ? bytes[0] : UInt8(truncatingIfNeeded: id)) else { return }
            let includesID = count == report.length && bytes[0] == report.rawValue
            guard includesID || (id != 0 && count == report.length - 1) else { return }
            let host = Unmanaged<LogitechHIDDevice>.fromOpaque(context).takeUnretainedValue()
            let data = Array(UnsafeBufferPointer(start: bytes, count: count))
            host.receive(includesID ? data : [report.rawValue] + data)
        }, Unmanaged.passUnretained(self).toOpaque())
        IOHIDDeviceScheduleWithRunLoop(device, runLoop, CFRunLoopMode.defaultMode.rawValue)
    }

    func matches(_ candidate: IOHIDDevice) -> Bool {
        CFEqual(device, candidate)
    }

    private func receive(_ packet: [UInt8]) {
        if let channels = EasySwitchNotification.channels(in: packet, featureIndex: changeHostIndex) {
            onHostChange?(channels.from, channels.to)
        } else if packet[3] & 0x0F != 0 {
            received = packet
        }
    }

    deinit {
        IOHIDDeviceUnscheduleFromRunLoop(device, runLoop, CFRunLoopMode.defaultMode.rawValue)
        IOHIDDeviceRegisterInputReportCallback(device, inputBuffer, inputSize, nil, nil)
        IOHIDDeviceClose(device, 0)
        inputBuffer.deallocate()
    }

    func readState() throws -> (channelCount: Int, currentChannel: Int) {
        // HID++ feature indices are assigned by each device's firmware.
        for format in Report.allCases {
            report = format
            guard let index = try? featureIndex(0x1814) else { continue }
            guard index != 0 else {
                throw SwitchError("\(model.name) 没有开放 Easy-Switch 主机切换功能。")
            }
            let state = try request(feature: index, function: 0)
            guard (1...3).contains(state[0]), state[1] < state[0] else {
                throw SwitchError("\(model.name) 返回了无效的 Easy-Switch 档位。")
            }
            changeHostIndex = index
            let channel = Int(state[1]) + 1
            currentChannel = channel
            return (Int(state[0]), channel)
        }
        throw SwitchError("\(model.name) 没有响应 Easy-Switch 查询。请唤醒设备后重试。")
    }

    func checkPairing(channel: Int) throws {
        // Some firmware versions expose Change Host without host pairing details.
        guard let index = try? featureIndex(0x1815), index != 0,
              let state = try? request(feature: index, function: 0), state[0] & 1 != 0,
              let info = try? request(feature: index, function: 1, parameters: [UInt8(channel - 1)]) else {
            return
        }
        if info[1] == 0 {
            throw SwitchError("\(model.name) 的 \(channel) 号档位还未配对。请先把该档位配对到 DP 电脑。")
        }
    }

    func switchTo(channel: Int) throws {
        // The Bluetooth link can close as soon as the device receives SetCurrentHost.
        try send(feature: changeHostIndex, function: 1, parameters: [UInt8(channel - 1)])
    }

    private func featureIndex(_ featureID: UInt16) throws -> UInt8 {
        try request(feature: 0, function: 0, parameters: [
            UInt8(featureID >> 8), UInt8(truncatingIfNeeded: featureID)
        ])[0]
    }

    private func request(feature: UInt8, function: UInt8, parameters: [UInt8] = []) throws -> [UInt8] {
        received = nil
        try send(feature: feature, function: function, parameters: parameters)
        let header = (function << 4) | softwareID
        let clock = ContinuousClock()
        let deadline = clock.now + .milliseconds(400)
        while clock.now < deadline {
            CFRunLoopRunInMode(.defaultMode, 0.02, true)
            guard let reply = received else { continue }
            received = nil
            guard reply[1] == 0xFF || reply[1] == 0 else { continue }
            if (reply[2] == 0xFF || reply[2] == 0x8F) && reply[3] == feature && reply[4] == header {
                throw SwitchError("\(model.name) 拒绝 Easy-Switch 查询（\(reply[5])）。")
            }
            if reply[2] == feature && reply[3] == header {
                return Array(reply.dropFirst(4))
            }
        }
        throw SwitchError("\(model.name) 的 Easy-Switch 查询超时。")
    }

    private func send(feature: UInt8, function: UInt8, parameters: [UInt8]) throws {
        softwareID = softwareID == softwareIDs.upperBound ? softwareIDs.lowerBound : softwareID + 1
        var packet = [report.rawValue, 0xFF, feature, (function << 4) | softwareID] + parameters
        packet += Array(repeating: 0, count: report.length - packet.count)
        let result = packet.withUnsafeBufferPointer {
            IOHIDDeviceSetReport(device, kIOHIDReportTypeOutput, Int(report.rawValue), $0.baseAddress!, $0.count)
        }
        guard result == kIOReturnSuccess else {
            throw SwitchError("无法向 \(model.name) 发送 Easy-Switch 指令（\(result)）。")
        }
    }
}

enum BluetoothDisconnect {
    struct Entry: Decodable {
        let timestamp: String
        let eventMessage: String
    }

    static func wasInitiatedByKeyboard(address: String, observedAt: Date) -> Bool {
        let normalized = address.replacingOccurrences(of: "-", with: ":")
        guard normalized.wholeMatch(of: /[A-Fa-f0-9]{2}(:[A-Fa-f0-9]{2}){5}/) != nil else { return false }

        let match = "process == \"bluetoothd\" AND subsystem == \"com.apple.bluetooth\""
            + " AND category == \"Server.LE.Connection\" AND eventMessage BEGINSWITH \"LE Link disconnected\""
            + " AND eventMessage CONTAINS[c] \"address Random \(normalized) with reason \""
        guard let result = try? BoundedProcess.run(
            URL(fileURLWithPath: "/usr/bin/log"),
            arguments: ["show", "--last", "4s", "--style", "ndjson", "--predicate", match],
            timeout: 4
        ), result.status == 0 else { return false }

        return isRecentRemoteDisconnect(in: result.data, observedAt: observedAt)
    }

    static func isRecentRemoteDisconnect(in data: Data, observedAt: Date) -> Bool {
        let decoder = JSONDecoder()
        let formatter = DateFormatter()
        formatter.locale = Locale(identifier: "en_US_POSIX")
        formatter.dateFormat = "yyyy-MM-dd HH:mm:ss.SSSSSSZ"

        let nearbyEntries = data.split(separator: 0x0A).compactMap { line -> Entry? in
            guard let entry = try? decoder.decode(Entry.self, from: Data(line)),
                  let date = formatter.date(from: entry.timestamp),
                  abs(observedAt.timeIntervalSince(date)) <= 1.5 else { return nil }
            return entry
        }
        // macOS 26 records Bluetooth HCI reason 0x13 (remote terminated) as 719.
        return nearbyEntries.last?.eventMessage.contains(" with reason 719 ") == true
    }
}

enum EasySwitchNotification {
    static func channels(in packet: [UInt8], featureIndex: UInt8) -> (from: Int, to: Int)? {
        guard packet.count >= 6, featureIndex != 0, packet[2] == featureIndex,
              packet[0] == 0x10 || packet[0] == 0x11,
              packet[1] == 0xFF || packet[1] == 0, packet[3] == 0,
              packet[4] < 3, packet[5] < 3, packet[4] != packet[5] else { return nil }
        return (Int(packet[4]) + 1, Int(packet[5]) + 1)
    }
}
