// ICO container with PNG frames for Windows 10+. See icons.sh for the AppKit glyph.
extension Data {
    mutating func le(_ n: Int, _ count: Int) {
        for offset in 0..<count {
            append(UInt8(truncatingIfNeeded: n >> (offset * 8)))
        }
    }
}

func frame(_ image: NSImage, _ width: Int, status: Bool) -> Data {
    let size = CGFloat(width)
    let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: width, pixelsHigh: width,
        bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false,
        colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
    NSGraphicsContext.saveGraphicsState()
    NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
    NSGraphicsContext.current?.imageInterpolation = .high
    let canvas = NSRect(x: 0, y: 0, width: size, height: size)
    if status {
        // Fixed two-tone contrast for both light and dark Windows taskbars.
        let inset = max(0.75, size * 0.04)
        let rect = NSRect(x: inset, y: inset + size * 0.05,
                          width: size - 2*inset, height: size * 0.9 - 2*inset)
        for shift in [(-1,0), (1,0), (0,1), (0,-1)] {
            let outlined = rect.offsetBy(dx: CGFloat(shift.0)*inset, dy: CGFloat(shift.1)*inset)
            image.draw(in: outlined, from: .zero, operation: .sourceOver, fraction: 0.9)
        }
        let mask = NSImage(size: image.size, flipped: false) { bounds in
            image.draw(in: bounds)
            NSColor.white.setFill()
            bounds.fill(using: .sourceIn)
            return true
        }
        mask.draw(in: rect)
    } else {
        image.draw(in: canvas)
    }
    NSGraphicsContext.restoreGraphicsState()
    return rep.representation(using: .png, properties: [:])!
}

func writeICO(_ name: String, _ image: NSImage, status: Bool) throws {
    let sizes = [16,20,24,32,40,48,64] + (status ? [] : [128,256])
    var header = Data([0,0,1,0])
    header.le(sizes.count, 2)
    var data = Data()
    for width in sizes {
        let png = frame(image, width, status: status)
        header.le(width,1)
        header.le(width,1)
        header.le(0,2)
        header.le(1,2)
        header.le(32,2)
        header.le(png.count,4)
        header.le(6 + 16*sizes.count + data.count,4)
        data.append(png)
    }
    try (header + data).write(to: URL(fileURLWithPath: "windows/assets/" + name + ".ico"))
}
try writeICO("tray", NSImage(contentsOfFile: "assets/AppIcon.png")!, status: false)
try writeICO("status", menuIcon(), status: true)
