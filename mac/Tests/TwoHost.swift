// One shared fake DDC register. The simulated DP peer only sees arrivals and
// responds to an explicit user return. No network, Windows executable or HID.
private struct MockPeer {
    var channels: [LogitechDevice:Int] = [.keyboard:3, .mouse:3]
    var ddcWrites = 0
    var hidWrites = 0

    mutating func arrive(_ device: LogitechDevice) {
        channels[device] = 1
        if Fixture.read("input") != "15" {
            ddcWrites += 1
            Fixture.write("input","15")
        }
    }

    mutating func returnBoth(using origin: LogitechDevice) -> [EasySwitchEvent] {
        let other: LogitechDevice = origin == .mouse ? .keyboard : .mouse
        guard channels[origin] == 1, channels[other] == 1 else { return [] }
        channels[origin] = 3
        channels[other] = 3
        hidWrites += 1
        ddcWrites += 1
        Fixture.write("input","27")
        return [origin, other].map { .connected($0,channel:3,initial:false) }
    }
}

extension DisplaySwitchApp {
    static func testPeer(_ check: (String, Bool) -> Void) async throws {
        let read = Fixture.read
        func writes() -> [String] {
            read("trace").split(separator:"\n").filter { $0.contains(" set input ") }
                .compactMap { $0.split(separator:" ").last.map(String.init) }
        }
        for origin in LogitechDevice.allCases {
            let other: LogitechDevice = origin == .keyboard ? .mouse : .keyboard
            let app = DisplaySwitchApp()
            var peer = MockPeer()
            Fixture.reset()
            let change = EasySwitchEvent.changed(origin, from:3, to:1)
            let echo = EasySwitchEvent.connected(other, channel:3, initial:false)
            app.followEasySwitch(change)
            app.followEasySwitch(change)
            app.followEasySwitch(echo)
            try await app.idle()
            peer.arrive(origin)
            let command = "[\(other.name):1@15]"
            if read("hid") == command { peer.arrive(other) }
            check("\(origin) 3->1 busy duplicates + peer arrivals", peer.channels.values.allSatisfy { $0 == 1 }
                  && writes() == ["15"] && peer.ddcWrites == 0 && peer.hidWrites == 0)
            let returning = peer.returnBoth(using:origin)
            for event in returning + returning.reversed() { try await app.send(event) }
            check("\(origin) 1->3 peer first, no Mac echo", read("input") == "27"
                  && writes() == ["15"] && read("hid") == command && peer.hidWrites == 1 && peer.ddcWrites == 1)
            print("TRACE mock \(origin) Mac DDC=\(writes()) HID=\(read("hid")) peer DDC=\(peer.ddcWrites) HID=\(peer.hidWrites) input=\(read("input"))")
            Fixture.reset()
            var earlyPeer = MockPeer()
            earlyPeer.arrive(origin)
            try await DisplaySwitchApp().send(change)
            check("\(origin) peer wins DP race, only companion sent", writes().isEmpty
                  && earlyPeer.ddcWrites == 1 && read("hid") == command)
        }

        Fixture.reset("15")
        let retry = DisplaySwitchApp()
        let back = EasySwitchEvent.connected(.keyboard, channel:3, initial:false)
        let mouseBack = EasySwitchEvent.connected(.mouse, channel:3, initial:false)
        Fixture.write("fail","1")
        try await retry.send(back)
        check("USB-C failure frees routing state", retry.recentFollow == nil && retry.dpOrigin == nil
              && retry.status.toolTip?.contains("simulated DDC failure") == true && read("input") == "15")
        try FileManager.default.removeItem(at:Fixture.dir.appendingPathComponent("fail"))
        try await retry.send(mouseBack)
        try await retry.send(back)
        check("fresh BT reconnect retries USB-C once", writes() == ["27","27"] && read("input") == "27"
              && read("hid").isEmpty && retry.status.toolTip == nil)

        Fixture.reset()
        let pending = DisplaySwitchApp()
        pending.followEasySwitch(.keyboardDisconnected(address:"719", channel:3, observedAt:Date()))
        pending.requestSwitch(to:.hdmi)
        await pending.pendingKeyboardDeparture?.value
        try await pending.idle()
        check("manual HDMI cancels pending K390 departure",writes() == ["17"] && read("hid").isEmpty)

        Fixture.reset("15")
        let sleeper = DisplaySwitchApp()
        sleeper.startEasySwitchWatcher()
        let original = sleeper.easySwitchWatcher
        sleeper.queuedInput = .hdmi
        sleeper.queuedFollowEvent = back
        sleeper.prepareForSleep()
        sleeper.startEasySwitchWatcher() // simulate recovery timer
        check("sleep stops watcher and recovery timer cannot reopen it",
              original?.isCancelled == true && sleeper.easySwitchWatcher == nil)
        try await sleeper.send(mouseBack)
        check("sleep discards BT traffic and pending manual switch", sleeper.queuedInput == nil
              && read("trace").isEmpty && read("input") == "15")
        sleeper.wake()
        let first = sleeper.easySwitchWatcher
        sleeper.wake()
        check("second wake replaces watcher, clears stale switch", first?.isCancelled == true
              && sleeper.easySwitchWatcher != nil && sleeper.queuedInput == nil)
        Fixture.reset("15")
        for model in LogitechDevice.allCases {
            try await sleeper.send(.connected(model,channel:3,initial:true))
        }
        check("both wake baseline devices stay passive", read("trace").isEmpty)
        try await sleeper.send(back)
        try await sleeper.send(mouseBack)
        check("fresh reconnect after wake returns exactly once", writes() == ["27"] && read("hid").isEmpty)
        sleeper.easySwitchWatcher?.cancel()
        Fixture.reset()
        let disabled = DisplaySwitchApp()
        disabled.followsEasySwitch = false
        disabled.wake()
        try await disabled.send(back)
        check("disabled follow stays disabled on wake",disabled.easySwitchWatcher == nil && read("trace").isEmpty)
    }
}
