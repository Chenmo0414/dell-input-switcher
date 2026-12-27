import Foundation

// Physical input IDs and Easy-Switch slots are independent. Zero disables a device
// for that route. No machine name, serial number or Bluetooth address is needed.
struct Profiles: Sendable {
    var monitor = ""
    var hotkeys = true
    var easySwitch = false
    var dp = EasySwitchChannels(mouse: 1, keyboard: 1)
    var mac = EasySwitchChannels(mouse: 3, keyboard: 3)
    var codes = Dictionary(uniqueKeysWithValues: InputSource.allCases.map { ($0, $0.rawValue) })
    static let defaults = Profiles()

    static var localURL: URL {
        URL.applicationSupportDirectory.appending(path: "Input Tandem/profiles.xml")
    }

    static var bundledURL: URL {
        Bundle.main.bundleURL.appending(path: "Contents/Resources/profiles.xml")
    }

    var canFollowKeyboard: Bool { dp.keyboard != 0 && mac.keyboard != 0 }
    var watchedDevices: [LogitechDevice] { LogitechDevice.allCases.filter { mac[$0] != 0 } }

    func matchesMonitor(_ name: String) -> Bool {
        let trimmed = name.trimmingCharacters(in: .whitespacesAndNewlines)
        if monitor.isEmpty {
            return ["DELL U2720Q", "DELL U2720QM", "U2720Q", "U2720QM"].contains(trimmed.uppercased())
        }
        return trimmed.caseInsensitiveCompare(monitor) == .orderedSame
    }

    func followTarget(for event: EasySwitchEvent) -> InputSource? {
        switch event {
        case .changed(let device, let from, let to) where from > 0 && to > 0:
            return from == mac[device] && to == dp[device] ? .displayPort : nil
        case .connected(let device, let channel, initial: false) where channel > 0:
            return channel == mac[device] ? .usbC : nil
        default: return nil
        }
    }

    private static func readData(_ file: URL) throws -> Data {
        let handle = try FileHandle(forReadingFrom: file)
        defer { try? handle.close() }
        return try handle.read(upToCount: 65537) ?? Data()
    }

    static func load(_ file: URL) throws -> Profiles {
        try parse(readData(file))
    }

    static func parse(_ data: Data) throws -> Profiles {
        guard data.count <= 65536, let text = String(data: data, encoding: .utf8),
              !text.contains("\0"), !text.contains("<!DOCTYPE") else {
            throw SwitchError("profiles.xml 仅支持不含 DTD 的 UTF-8 文件，最大 64 KiB。")
        }
        let reader = ProfileReader()
        let parser = XMLParser(data: data)
        parser.externalEntityResolvingPolicy = .never
        parser.shouldResolveExternalEntities = false
        parser.delegate = reader
        let success = parser.parse()
        if let reason = reader.failure { throw reason }
        guard success, parser.parserError == nil, reader.seen.count == 3, reader.depth == 0 else {
            throw SwitchError("profiles.xml 必须是有效的 XML，并且各含一个 DP、HDMI、USB-C 配置。")
        }
        let profile = reader.result
        guard Set(profile.codes.values).count == 3 else {
            throw SwitchError("三个输入源的 DDC 编号必须不同。")
        }
        for device in LogitechDevice.allCases where profile.dp[device] != 0 && profile.dp[device] == profile.mac[device] {
            throw SwitchError("\(device.name) 的两个目标档位不能重复。")
        }
        return profile
    }

    /// Explicit menu action only. Never write defaults or user files during validation.
    static func saveFollow(_ enabled: Bool, to url: URL) throws {
        let data = try readData(url)
        _ = try parse(data)
        let document = try XMLDocument(data: data, options: [.nodeLoadExternalEntitiesNever])
        guard let root = document.rootElement() else { throw SwitchError("配置文件中缺少 profiles。") }
        if let attribute = root.attribute(forName: "easySwitch") {
            attribute.stringValue = String(enabled)
        } else {
            root.addAttribute(XMLNode.attribute(withName: "easySwitch", stringValue: String(enabled)) as! XMLNode)
        }
        document.characterEncoding = "UTF-8"
        let updated = document.xmlData(options: [.nodePrettyPrint])
        _ = try parse(updated)
        try updated.write(to: url, options: .atomic)
    }
}

private final class ProfileReader: NSObject, XMLParserDelegate {
    var result = Profiles()
    var seen = Set<String>()
    var depth = 0
    var failure: SwitchError?

    private func reject(_ parser: XMLParser, _ reason: String) {
        if failure == nil { failure = SwitchError("profiles.xml 第 \(parser.lineNumber) 行：\(reason)") }
        parser.abortParsing()
    }

    func parser(_ parser: XMLParser, didStartElement name: String, namespaceURI: String?,
                qualifiedName: String?, attributes attrs: [String: String]) {
        let keys = Set(attrs.keys)
        if depth == 0 {
            guard name == "profiles", keys.isSubset(of: ["version", "monitor", "hotkeys", "easySwitch"]),
                  attrs["version"] ?? "1" == "1", let hotkeys = Bool(attrs["hotkeys"] ?? "true"),
                  let easy = Bool(attrs["easySwitch"] ?? "false") else {
                return reject(parser, "请检查根元素、版本号和布尔选项。")
            }
            let monitor = (attrs["monitor"] ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
            guard monitor.utf16.count <= 128,
                  !monitor.unicodeScalars.contains(where: { $0.properties.generalCategory == .control }) else {
                return reject(parser, "显示器名称过长或包含控制字符。")
            }
            result.monitor = monitor
            result.hotkeys = hotkeys
            result.easySwitch = easy
        } else {
            func number(_ value: String?) -> Int? {
                guard let value, !value.isEmpty, value.utf8.allSatisfy({ (48...57).contains($0) }) else { return nil }
                return Int(value)
            }
            guard depth == 1, name == "input", keys.isSubset(of: ["name", "code", "mouse", "keyboard"]),
                  let key = attrs["name"], seen.insert(key).inserted,
                  let source = ["DP": InputSource.displayPort, "HDMI": .hdmi, "USB-C": .usbC][key] else {
                return reject(parser, "输入源名称、属性或层级错误。")
            }
            guard let code = number(attrs["code"] ?? String(source.rawValue)), (1...255).contains(code),
                  let mouse = number(attrs["mouse"]), (0...3).contains(mouse),
                  let keyboard = number(attrs["keyboard"]), (0...3).contains(keyboard) else {
                return reject(parser, "DDC 编号应为 1–255，设备档位应为 0–3。")
            }
            result.codes[source] = Int32(code)
            let slots = EasySwitchChannels(mouse: mouse, keyboard: keyboard)
            switch source {
            case .displayPort: result.dp = slots
            case .usbC: result.mac = slots
            case .hdmi:
                if mouse != 0 || keyboard != 0 { return reject(parser, "HDMI 只能手动切屏。") }
            }
        }
        depth += 1
    }

    func parser(_ parser: XMLParser, didEndElement name: String, namespaceURI: String?, qualifiedName: String?) {
        depth -= 1
    }

    func parser(_ parser: XMLParser, foundCharacters string: String) {
        if !string.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            reject(parser, "配置项只能包含属性。")
        }
    }

    func parser(_ parser: XMLParser, foundCDATA CDATABlock: Data) {
        reject(parser, "配置不支持 CDATA。")
    }
}
