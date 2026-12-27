// Test both sides of the DDC write boundary. Inject faults before opening HID and after DDC separately.
extension DisplaySwitchApp {
    static func testFaults(_ check: (String, Bool) -> Void) async throws {
        let read = Fixture.read
        let dp = EasySwitchEvent.changed(.keyboard,from:3,to:1)
        let mac = EasySwitchEvent.connected(.keyboard,channel:3,initial:false)
        let mouseBack = EasySwitchEvent.connected(.mouse,channel:3,initial:false)
        let lost = EasySwitchEvent.keyboardDisconnected(address:"719",channel:3,observedAt:Date())
        let mouse = LogitechDevice.mouse.name, keyboard = LogitechDevice.keyboard.name
        func writes() -> [String] {
            read("trace").split(separator:"\n").filter { $0.contains(" set input ") }
                .compactMap { $0.split(separator:" ").last.map(String.init) }
        }
        print("BEGIN fault injection")
        Fixture.reset()
        let fast = DisplaySwitchApp()
        // All three signals arrive before the first asynchronous operation completes.
        fast.followEasySwitch(dp)
        fast.followEasySwitch(mac)
        fast.followEasySwitch(dp)
        try await fast.idle()
        check("3-1-3-1 final DP invalidates queued return", writes() == ["15"] && read("attempts") == "[\(mouse)]")

        Fixture.reset("15")
        let rapid = DisplaySwitchApp()
        try await rapid.send(mac)
        try await rapid.send(lost)
        check("confirmed K390 departure right after USB return", writes() == ["27","15"] && read("hid") == "[\(mouse):1@15]")

        Fixture.reset()
        let reordered = DisplaySwitchApp()
        reordered.followEasySwitch(lost)
        try await reordered.send(mouseBack)
        check("mouse reconnect cannot cancel pending K390 departure", writes() == ["15"] && read("attempts") == "[\(mouse)]")
        try await reordered.send(mouseBack)
        try await reordered.send(lost)
        check("companion echo plus duplicate loss cannot loop", writes() == ["15"] && read("attempts") == "[\(mouse)]")

        Fixture.reset("15")
        let unrelated = DisplaySwitchApp()
        unrelated.followEasySwitch(.keyboardDisconnected(address:"708",channel:3,observedAt:Date()))
        try await unrelated.send(mouseBack)
        check("unconfirmed loss preserves genuine mouse return", writes() == ["27"] && read("attempts").isEmpty)

        Fixture.reset()
        let busy = DisplaySwitchApp()
        busy.run(status:"test read",showError:false) { try $0.readInput() }
        try await busy.send(lost)
        check("K390 departure during status refresh retained", writes() == ["15"])

        Fixture.reset()
        let mixed = DisplaySwitchApp()
        mixed.followEasySwitch(lost)
        try await mixed.send(dp)
        try await mixed.send(lost)
        check("explicit HID supersedes log fallback once", writes() == ["15"] && read("attempts") == "[\(mouse)]")

        Fixture.reset("invalid")
        let unknown = DisplaySwitchApp()
        try await unknown.send(lost)
        check("unknown source rejected with diagnostic",writes().isEmpty && read("attempts").isEmpty
              && unknown.observations.contains("k390.input_unreadable"))

        Fixture.reset()
        Fixture.write("missing",mouse)
        let absent = DisplaySwitchApp()
        absent.requestSwitch(to:.displayPort)
        try await absent.idle()
        check("unopenable mouse blocks tray before DDC; no stale suppression",
              writes().isEmpty && read("attempts").isEmpty && absent.manualSuppressUntil == nil
              && absent.observations.contains("dp.preflight_failed"))
        try await absent.send(dp)
        check("physical event after failed tray still moves display",
              writes() == ["15"] && read("attempts").isEmpty && absent.observations.contains("dp.partial: " + mouse))

        Fixture.reset()
        Fixture.write("deny","mock only")
        let denied = DisplaySwitchApp()
        denied.requestSwitch(to:.displayPort)
        try await denied.idle()
        check("missing permission blocks linked action", writes().isEmpty && read("attempts").isEmpty
              && denied.observations.contains("dp.permission_required") && denied.status.title.contains("输入监控"))
        denied.requestSwitch(to:.displayPort, screenOnly:true)
        try await denied.idle()
        check("explicit display-only works without HID permission", writes() == ["15"]
              && read("attempts").isEmpty && denied.observations.contains("dp.display_only"))

        for failed in [[mouse],[keyboard],[mouse,keyboard]] {
            Fixture.reset()
            Fixture.write("writeFail",failed.joined(separator:","))
            let tray = DisplaySwitchApp()
            tray.requestSwitch(to:.displayPort)
            try await tray.idle()
            let names = failed.joined(separator:"、")
            let successful = [mouse,keyboard].filter { !failed.contains($0) }.map { "[\($0):1@15]" }.joined()
            check("tray partial \(names) preserves successful writes", writes() == ["15"]
                  && read("attempts") == "[\(mouse)][\(keyboard)]" && read("hid") == successful && !tray.busy)
            check("tray partial \(names) identifies manual fallback", tray.observations.contains("dp.partial: " + names)
                  && tray.status.title.contains(names) && tray.status.title.contains("手动"))
            try await tray.send(mac)
            try await tray.send(mouseBack)
            check("tray partial \(names) avoids reciprocal sends", writes() == ["15"] && read("attempts") == "[\(mouse)][\(keyboard)]")
            tray.requestSwitch(to:.usbC)
            try await tray.idle()
            check("manual recovery \(names) visible and screen only", writes() == ["15","27"]
                  && tray.observations.last == "manual.sent: USB-C" && tray.status.toolTip == nil && read("hid") == successful)
        }
        Fixture.reset()
        Fixture.write("writeFail",mouse)
        let peer = DisplaySwitchApp()
        try await peer.send(dp)
        for event in [dp,mouseBack,dp,mouseBack] { try await peer.send(event) }
        check("physical partial visible, peer echoes bounded",peer.observations.contains("dp.partial: " + mouse)
              && peer.status.title.contains("手动") && writes() == ["15"] && read("attempts") == "[\(mouse)]")
        try await peer.send(mac)
        try await peer.send(mouseBack)
        check("origin return after partial resolves once",writes() == ["15","27"] && read("attempts") == "[\(mouse)]"
              && peer.observations.contains("follow.usb_processed") && peer.status.toolTip == nil)
        try FileManager.default.removeItem(at:Fixture.dir.appendingPathComponent("writeFail"))
        try await peer.send(dp)
        check("new DP cycle after HID recovery",writes() == ["15","27","15"] && read("hid") == "[\(mouse):1@15]"
              && peer.observations.contains("follow.dp_sent"))

        Fixture.reset()
        Fixture.write("fail","DDC")
        let failedDDC = DisplaySwitchApp()
        failedDDC.requestSwitch(to:.displayPort)
        try await failedDDC.idle()
        check("tray DDC fails before HID, reports retry",writes() == ["15"] && read("input") == "27"
              && read("attempts").isEmpty && failedDDC.observations.contains("manual.failed: DisplayPort")
              && failedDDC.observations.contains("ddc.write_failed") && !failedDDC.observations.contains("dp.preflight_failed"))
        try FileManager.default.removeItem(at:Fixture.dir.appendingPathComponent("fail"))
        try await failedDDC.send(lost)
        check("fresh K390 departure after tray DDC failure",writes() == ["15","15"] && read("attempts") == "[\(mouse)]")
    }
}
