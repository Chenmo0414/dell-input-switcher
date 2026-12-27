private enum Fixture {
    static let dir = URL(fileURLWithPath: FileManager.default.currentDirectoryPath)
    static let listing = "[1] Dell U2720QM (11111111-1111-1111-1111-111111111111)"
    static func write(_ file: String, _ data: String) {
        try! data.write(to: dir.appendingPathComponent(file), atomically: true, encoding: .utf8)
    }
    static func read(_ file: String) -> String {
        (try? String(contentsOf: dir.appendingPathComponent(file), encoding: .utf8))?
            .trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
    }
    static func reset(_ input: String = "27") {
        write("input", input)
        write("trace", "")
        write("listing", listing)
        for name in ["fail", "hid", "offline", "deny", "missing", "writeFail", "attempts"] {
            try? FileManager.default.removeItem(at: dir.appendingPathComponent(name))
        }
    }
}

private struct FakeHost {
    let model: LogitechDevice
    func readState() throws -> (channelCount: Int, currentChannel: Int) { (3, 3) }
    func checkPairing(channel: Int) throws {
        if Fixture.read("offline") == model.name { throw SwitchError("offline") }
    }
    func switchTo(channel: Int) throws {
        Fixture.write("attempts", Fixture.read("attempts") + "[\(model.name)]")
        if Fixture.read("writeFail").contains(model.name) { throw SwitchError("mock transport failed") }
        Fixture.write("hid", Fixture.read("hid") + "[\(model.name):\(channel)@\(Fixture.read("input"))]")
    }
}

extension EasySwitch {
    static var hasInputMonitoring: Bool { Fixture.read("deny").isEmpty }
    static func events(models: [LogitechDevice]) -> AsyncStream<EasySwitchEvent> { AsyncStream { _ in } }
    private static func withConnectedDevices<T>(_ models: [LogitechDevice], _ action: ([FakeHost]) throws -> T) throws -> T {
        if models.contains(where: { $0.name == Fixture.read("missing") }) { throw SwitchError("mock missing interface") }
        return try action(models.map(FakeHost.init))
    }
}

extension BluetoothDisconnect {
    static func wasInitiatedByKeyboard(address: String, observedAt: Date) -> Bool { address == "719" }
}

@main
private enum Tests {
    @MainActor static func main() async throws {
        try await DisplaySwitchApp.test()
    }
}

extension DisplaySwitchApp {
    private func idle() async throws {
        let deadline = ContinuousClock.now + .seconds(3)
        while busy {
            guard ContinuousClock.now < deadline else { throw SwitchError("busy timeout") }
            try await Task.sleep(for: .milliseconds(5))
        }
    }
    private func send(_ event: EasySwitchEvent) async throws {
        followEasySwitch(event)
        await pendingKeyboardDeparture?.value
        try await idle()
    }

    static func test() async throws {
        var passed = 0, failed = 0
        func check(_ name: String, _ ok: Bool) {
            if ok { passed += 1 } else { failed += 1 }
            print(ok ? "PASS" : "FAIL", name)
        }
        let read = Fixture.read
        let display = DisplaySwitchApp().display
        let keyboard = EasySwitchEvent.changed(.keyboard, from: 3, to: 1)
        let back = EasySwitchEvent.connected(.keyboard, channel: 3, initial: false)
        let echo = EasySwitchEvent.connected(.mouse, channel: 3, initial: false)
        let away = EasySwitchEvent.keyboardDisconnected(address: "719", channel: 3, observedAt: Date())
        let mouse = "[MX Anywhere 2S:1@15]"
        let keys = "[Pebble K390:1@15]"
        for (i, source) in InputSource.allCases.enumerated() {
            Fixture.reset()
            try display.switchInput(to: source)
            check("DDC \(source.name)", read("input") == ["15","17","27"][i] && (try? display.readInput()) == source.name)
            check("hotkey \(i+1)", source.key.code == UInt32([kVK_ANSI_1,kVK_ANSI_2,kVK_ANSI_3][i])
                && source.key.display == String(i+1) && source.menuTitle.hasPrefix("\(i+1) ")
                && hotKeyModifiers == UInt32(controlKey | optionKey) && menuHotKeyModifiers == [.control,.option])
        }
        Fixture.reset()
        for listing in ["", Fixture.listing + "\n" + Fixture.listing, "[1] DELL U2720Q (bad-id)",
                        Fixture.listing.replacingOccurrences(of:"U2720QM",with:"U2720QX")] {
            Fixture.write("listing",listing)
            check("reject absent/ambiguous/invalid display", (try? display.switchInput(to:.hdmi)) == nil && read("input") == "27")
        }
        Fixture.reset("bad")
        check("invalid DDC value", (try? display.readInput()) == nil)
        Fixture.write("listing",Fixture.listing.replacingOccurrences(of:"U2720QM",with:"U2720Q"))
        Fixture.write("input","17")
        check("U2720Q", (try? display.readInput()) == "HDMI")
        let now = Date(timeIntervalSince1970: 0)
        func log(_ reason: Int, second: Int = 0) -> String {
            "{\"timestamp\":\"1970-01-01 00:00:0\(second).000000+0000\",\"eventMessage\":\"LE Link disconnected with reason \(reason) (test)\"}\n"
        }
        for (i, pair) in [(log(719),true), ("malformed",false), (log(719,second:2),false),
                          (log(719)+log(708),false), (log(7190),false), ("",false)].enumerated() {
            check("disconnect log \(i)", BluetoothDisconnect.isRecentRemoteDisconnect(in:Data(pair.0.utf8), observedAt:now) == pair.1)
        }
        for packet: [UInt8] in [[], [17,255,9,0,2], [17,255,9,1,2,0], [17,255,8,0,2,0], [17,255,9,0,2,3]] {
            check("ignore invalid HID packet", EasySwitchNotification.channels(in:packet,featureIndex:9) == nil)
        }
        Fixture.reset()
        let manual = DisplaySwitchApp()
        manual.requestSwitch(to:.displayPort)
        try await manual.idle()
        check("manual DDC before HID",read("hid") == mouse + keys)
        try await manual.send(back)
        check("manual suppression",read("input") == "15")
        Fixture.reset()
        Fixture.write("offline",LogitechDevice.mouse.name)
        let missing = DisplaySwitchApp()
        missing.requestSwitch(to:.displayPort)
        try await missing.idle()
        check("failed preflight leaves display alone",read("trace").isEmpty && read("hid").isEmpty)
        try await DisplaySwitchApp().send(keyboard)
        check("offline mouse still allows physical DP",read("input") == "15" && read("hid").isEmpty)
        Fixture.reset()
        let routed = DisplaySwitchApp()
        try await routed.send(keyboard)
        try await routed.send(keyboard)
        check("one companion command for duplicate change", read("hid") == mouse)
        try await routed.send(echo)
        check("companion reconnect cannot immediately reclaim DP", read("input") == "15")
        try await routed.send(back)
        check("origin returns without reciprocal HID",read("input") == "27" && read("hid") == mouse)
        Fixture.reset()
        let later = DisplaySwitchApp()
        try await later.send(keyboard)
        later.recentFollow = (.displayPort, .now - .seconds(5))
        try await later.send(echo)
        check("companion can return after cooldown",read("input") == "27" && read("hid") == mouse)
        Fixture.reset()
        let queued = DisplaySwitchApp()
        queued.followEasySwitch(keyboard)
        queued.followEasySwitch(back)
        queued.requestSwitch(to:.hdmi)
        try await queued.idle()
        check("queued manual input beats auto return",read("input") == "17" && !read("trace").contains("set input 27"))
        Fixture.reset("15")
        try await DisplaySwitchApp().send(.changed(.mouse,from:3,to:1))
        check("already DP, keyboard only",read("hid") == keys && !read("trace").contains(" set "))
        Fixture.reset()
        let departure = DisplaySwitchApp()
        try await departure.send(away)
        try await departure.send(away)
        check("K390 departure sends mouse once",read("hid") == mouse)
        Fixture.reset("17")
        try await DisplaySwitchApp().send(away)
        check("HDMI protected",read("input") == "17" && read("hid").isEmpty)
        Fixture.reset()
        let disabled = DisplaySwitchApp()
        disabled.keyboardDepartureEnabled = false
        try await disabled.send(away)
        try await DisplaySwitchApp().send(.keyboardDisconnected(address:"708",channel:3,observedAt:Date()))
        try await DisplaySwitchApp().send(.keyboardDisconnected(address:"719",channel:2,observedAt:Date()))
        check("ignore disabled/other reason/channel 2",read("trace").isEmpty)
        Fixture.reset()
        let bounce = DisplaySwitchApp()
        bounce.followEasySwitch(away)
        try await Task.sleep(for:.milliseconds(150))
        try await bounce.send(back)
        check("150ms keyboard bounce never sends DP or HID",!read("trace").contains(" set ") && read("hid").isEmpty)
        Fixture.reset()
        let retry = DisplaySwitchApp()
        Fixture.write("fail","1")
        try await retry.send(keyboard)
        check("failed DDC blocks HID",read("hid").isEmpty && !retry.busy)
        Fixture.reset()
        try await retry.send(keyboard)
        check("retry after DDC failure",read("hid") == mouse)
        Fixture.reset("15")
        let sleep = DisplaySwitchApp()
        sleep.startEasySwitchWatcher()
        let old = sleep.easySwitchWatcher
        sleep.followEasySwitch(away)
        let pending = sleep.pendingKeyboardDeparture
        sleep.queuedFollowEvent = back
        sleep.recentFollow = (.usbC,.now)
        sleep.wake()
        await pending?.value
        check("wake cancels old watcher and stale events",old?.isCancelled == true && pending?.isCancelled == true
            && sleep.easySwitchWatcher != nil && sleep.queuedFollowEvent == nil && sleep.recentFollow == nil)
        Fixture.reset("15")
        try await sleep.send(.connected(.keyboard,channel:3,initial:true))
        check("wake baseline cannot steal screen",read("trace").isEmpty)
        sleep.easySwitchWatcher?.cancel()
        try await testPeer(check)
        try await testFaults(check)
        try await testProfiles(check)
        print("\(passed) passed, \(failed) failed")
        if failed > 0 { exit(1) }
    }
}
