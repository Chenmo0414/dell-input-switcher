#!/bin/bash
# Exercise the production event handlers without linking the HID or UI entry points.
set -euo pipefail
cd "$(dirname "$0")/.."
work="$(mktemp -d "${TMPDIR:-/tmp}/tandem-test.XXXXXXXX")"
trap 'rm -rf -- "$work"' EXIT
cp DisplaySwitch.swift EasySwitch.swift Profile.swift Tests/*.swift "$work/"
cp Tests/mock-ddc.sh "$work/ddc"
chmod 700 "$work/ddc"
cd "$work"
{
    sed -n '1,/^private func receiveHotKey(/{ /^private func receiveHotKey(/!p; }' DisplaySwitch.swift
    cat Profile.swift
    sed -n '1,/^enum EasySwitch {/{ /^enum EasySwitch {/!p; }' EasySwitch.swift
    echo 'enum EasySwitch {'
    sed -n '/^    static func handoff(/,/^    static func events(/{ /^    static func events(/!p; }' EasySwitch.swift
    echo '}'
    sed -n '/^enum BluetoothDisconnect {/,/^    static func wasInitiated/{ /^    static func wasInitiated/!p; }' EasySwitch.swift
    sed -n '/^    static func isRecentRemoteDisconnect/,$p' EasySwitch.swift
    echo '@MainActor private final class DisplaySwitchApp: NSObject {'
    sed -n '/^    private var busy =/,/^    private var profiles =/p' DisplaySwitch.swift
    sed -n '/^    @objc private func resetAfterWake()/,/^    }/p
            /^    @objc private func prepareForSleep()/,/^    }/p
            /^    fileprivate func requestSwitch(/,/^    }/p
            /^    private func startEasySwitchWatcher()/,/^    }/p
            /^    private func followEasySwitch(/,/^    }/p
            /^    private func run($/,/^    }/p' DisplaySwitch.swift | sed '/logger\./d'
    echo 'var display = DellDisplay(helper: Fixture.dir.appendingPathComponent("ddc"))
    var observations: [String] = []
    func record(_ event: String) { observations.append(event) }
    var followsEasySwitch = true, keyboardDepartureEnabled = true
    var status = (title: "", toolTip: nil as String?)
    func showMessage(_ title: String, detail: String) { status.title = title }
    func wake() { resetAfterWake() }
    }'
    cat TwoHost.swift Faults.swift Profiles.swift Offline.swift
} > Isolated.swift
if grep -En 'IOHID|UserDefaults|/usr/bin/log|m1ddc|NSApplication|NSWorkspace|NSStatusBar' Isolated.swift; then
    echo 'Refusing to compile non-isolated test' >&2
    exit 1
fi
xcrun swiftc -parse-as-library -swift-version 6 Isolated.swift -o isolated
./isolated
