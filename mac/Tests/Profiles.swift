extension DisplaySwitchApp {
    static func testProfiles(_ check: (String, Bool) -> Void) async throws {
        let xml = """
        <profiles version="1" easySwitch="true" monitor="Studio Panel">
          <input name="USB-C" code="18" keyboard="3" mouse="3" />
          <input name="HDMI" code="17" keyboard="0" mouse="0" />
          <input name="DP" code="16" keyboard="2" mouse="1" />
        </profiles>
        """
        func make(_ input: String) throws -> DisplaySwitchApp {
            Fixture.reset(input)
            Fixture.write("listing", Fixture.listing.replacingOccurrences(of: "Dell U2720QM", with: "STUDIO PANEL"))
            let app = DisplaySwitchApp()
            app.profiles = try Profiles.parse(Data(xml.utf8))
            app.display.profiles = app.profiles
            return app
        }
        let read = Fixture.read
        let mapped = try make("18")
        try await mapped.send(.changed(.keyboard,from:3,to:1))
        check("unmapped physical key ignored",read("trace").isEmpty)
        try await mapped.send(.changed(.keyboard,from:3,to:2))
        check("custom display and independent channels",read("input") == "16" && read("hid") == "[MX Anywhere 2S:1@16]")
        try await mapped.send(.connected(.keyboard,channel:3,initial:false))
        check("custom return is display-only", read("input") == "18" && read("hid") == "[MX Anywhere 2S:1@16]")
        let manual = try make("18")
        manual.requestSwitch(to:.displayPort)
        try await manual.idle()
        check("menu uses two different destination channels",read("hid") == "[MX Anywhere 2S:1@16][Pebble K390:2@16]")
        let video = try make("18")
        video.profiles.dp = EasySwitchChannels(mouse:0,keyboard:0)
        video.requestSwitch(to:.displayPort)
        try await video.idle()
        check("two zero channels need no HID",read("input") == "16" && read("attempts").isEmpty)
        for value in ["17","88","bad"] {
            let protected = try make(value)
            try await protected.send(.connected(.keyboard,channel:3,initial:false))
            try await protected.send(.changed(.keyboard,from:3,to:2))
            check("automatic change protects source " + value,
                  read("input") == value && read("attempts").isEmpty && !read("trace").contains("set input"))
        }
        let wrong = try make("18")
        wrong.profiles.mac = EasySwitchChannels(mouse: 2, keyboard: 3)
        wrong.requestSwitch(to:.displayPort)
        try await wrong.idle()
        check("unexpected local pairing fails before DDC",read("input") == "18" && read("attempts").isEmpty)
        let loss = EasySwitchEvent.keyboardDisconnected(address:"719",channel:3,observedAt:Date())
        let unlinked = EasySwitchEvent.changed(.keyboard,from:3,to:1)
        for order in [[loss, unlinked], [unlinked, loss]] {
            let guarded = try make("18")
            for event in order { guarded.followEasySwitch(event) }
            await guarded.pendingKeyboardDeparture?.value
            try await guarded.idle()
            check("explicit unlinked key overrides two-host fallback",
                  guarded.observations.contains("k390.unlinked_target") && read("trace").isEmpty)
        }
        let path = Fixture.dir.appendingPathComponent("profile-test.xml")
        try Data(xml.utf8).write(to: path)
        try Profiles.saveFollow(false, to: path)
        let saved = try Profiles.load(path)
        check("edit preserves mappings", !saved.easySwitch && saved.monitor == "Studio Panel"
              && saved.dp.keyboard == 2 && saved.codes[.usbC] == 18)
    }
}
