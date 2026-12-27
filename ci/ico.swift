import AppKit
import CoreGraphics

// V4 small icons and Windows artwork. The independent layered Mac app icon lives in mac/AppIcon.icon.
typealias F = CGFloat
let rgb = CGColorSpace(name: CGColorSpace.sRGB)!
func ink(_ hex: Int, _ alpha: F = 1) -> CGColor {
  CGColor(
    colorSpace: rgb,
    components: [F((hex >> 16) & 255) / 255, F((hex >> 8) & 255) / 255, F(hex & 255) / 255, alpha])!
}
let mint = ink(0xadffdf)
let white = ink(0xffffff)
let black = ink(0x000000)
func rounded(_ x: F, _ y: F, _ w: F, _ h: F, _ r: F) -> CGPath {
  CGPath(
    roundedRect: CGRect(x: x, y: y, width: w, height: h), cornerWidth: r, cornerHeight: r,
    transform: nil)
}
func ramp(_ c: CGContext, _ path: CGPath, _ colors: [CGColor], _ y: F, _ h: F) {
  c.saveGState()
  c.addPath(path)
  c.clip()
  let gradient = CGGradient(colorsSpace: rgb, colors: colors as CFArray, locations: nil)!
  c.drawLinearGradient(
    gradient, start: CGPoint(x: 450, y: y), end: CGPoint(x: 551, y: y + h),
    options: [.drawsBeforeStartLocation, .drawsAfterEndLocation])
  c.restoreGState()
}
func canvas(_ w: Int, _ h: Int, paint: (CGContext) -> Void) -> CGImage {
  let c = CGContext(
    data: nil, width: w, height: h, bitsPerComponent: 8, bytesPerRow: 0, space: rgb,
    bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
  c.translateBy(x: 0, y: F(h))
  c.scaleBy(x: 1, y: -1)
  paint(c)
  return c.makeImage()!
}
func png(_ image: CGImage) -> Data {
  NSBitmapImageRep(cgImage: image).representation(using: .png, properties: [:])!
}
func save(_ data: Data, _ path: String) throws {
  try data.write(to: URL(fileURLWithPath: path), options: .atomic)
}
enum Form { case win, menu, tray }
func icon(_ kind: Form, _ px: Int) -> CGImage {
  canvas(px, px) { c in
    let template = kind == .menu
    let tray = kind == .tray
    let bar = template || tray
    let side = F(px)
    let span: F = bar || px <= 32 ? 1 : 0.922
    let dim = side * span
    let unit = dim / 1000
    let edge = (side - dim) / 2
    c.translateBy(x: edge, y: edge)
    c.scaleBy(x: unit, y: unit)
    let tiny = dim < 26
    let dense = dim < 42
    func snap(_ v: F) -> F { dense ? ((v * unit).rounded() / unit) : v }
    let panelTop: F = snap(80)
    let panelBottom: F = snap(dim < 18 ? 625 : 666)
    let inset: F = tray ? snap(32) : 0
    let screen = rounded(inset, panelTop, 1000 - 2 * inset, panelBottom - panelTop, bar ? 118 : 99)
    if template {
      c.setFillColor(black)
      c.addPath(screen)
      c.fillPath()
    } else {
      let blues = [ink(0x0096fe), ink(0x0063ee), ink(0x003adb)]
      ramp(
        c, screen, tray ? [ink(0x009afe), ink(0x005bef)] : blues, panelTop, panelBottom - panelTop)
    }

    // Keep stroke widths at least 1.2 px and reopen the gaps at small sizes.
    let sw: F = max(36, min(90, (dense ? 1.3 : 1.95) / unit))
    func arrow(_ right: Bool, _ y: F) {
      let dx: F = tiny ? 286 : 256
      let shift: F = dense ? 12 : 10
      let arm: F = tiny ? 87 : 78
      let x = 500 + dx + shift
      c.saveGState()
      if !right {
        c.translateBy(x: 1000, y: 0)
        c.scaleBy(x: -1, y: 1)
      }
      c.setLineCap(.round)
      c.setLineJoin(.round)
      c.setLineWidth(sw)
      if template { c.setBlendMode(.clear) }
      c.setStrokeColor(right ? mint : white)
      c.move(to: .init(x: 500 - dx + shift, y: y))
      c.addLine(to: .init(x: x - 1, y: y))
      c.move(to: .init(x: x - arm, y: y - arm))
      c.addLine(to: .init(x: x, y: y))
      c.addLine(to: .init(x: x - arm, y: y + arm))
      c.strokePath()
      c.restoreGState()
    }
    let center: F = (panelTop + panelBottom) / 2
    let offset: F = tiny ? 107 : 94
    arrow(true, center - offset)
    arrow(false, center + offset)

    let midY: F = 812
    let kx: F = snap((tiny ? 65 : 87))
    let kbEnd: F = snap(697)
    let newH: F = (tiny ? 188 : 172)
    let minY = snap(midY - newH / 2)
    let maxY = snap(midY + newH / 2)
    let gap = snap((tiny ? 62 : 48))
    let mx = kbEnd + gap
    let mw = 1000 - kx - mx
    let my = snap(midY - newH * 0.615)
    let mh = snap(midY + newH * 0.615) - my
    let keyboard = CGMutablePath()
    keyboard.addPath(rounded(kx, minY, kbEnd - kx, maxY - minY, min((maxY - minY) / 2, 65)))
    let mouse = CGMutablePath()
    mouse.addPath(rounded(mx, my, mw, mh, mw / 2))
    let cuts = CGMutablePath()
    let cy = (minY + maxY) / 2
    let kw = kbEnd - kx
    if !tiny {
      let k: F = 46
      let d = max(k, 1.05 / unit)
      for i in 0...2 {
        let x = kx + kw * (0.144 + F(i) * 0.149)
        cuts.addEllipse(in: CGRect(x: x - d / 2, y: cy - d / 2, width: d, height: d))
      }
      cuts.addPath(rounded(kx + kw * 0.574, cy - d * 0.43, kw * 0.323, d * 0.86, d * 0.43))
      let slit = max(mw * 0.18, 1 / unit)
      cuts.addPath(rounded(mx + mw / 2 - slit / 2, my + mh * 0.193, slit, mh * 0.30, slit / 2))
    } else if dim >= 14 {
      let d = 0.97 / unit
      cuts.addPath(rounded(kx + kw * 0.27, cy - d / 2, kw * 0.46, d, d / 2))
    }
    let shapes = CGMutablePath()
    shapes.addPath(keyboard)
    shapes.addPath(mouse)
    shapes.addPath(cuts)
    if template {
      c.setFillColor(black)
      c.addPath(shapes)
      c.fillPath(using: .evenOdd)
    } else {
      c.saveGState()
      c.addPath(shapes)
      c.clip(using: .evenOdd)
      let baseColors = tray ? [ink(0x26b3ff), ink(0x0060ed)] : [ink(0x074ff0), ink(0x0036d3)]
      ramp(c, rounded(0, 0, 1000, 1000, 0), baseColors, my, mh)
      c.restoreGState()
    }
  }
}

func ico(_ kind: Form, _ sizes: [Int]) -> Data {
  var directory = Data([0, 0, 1, 0])
  var payload = Data()
  func le(_ n: Int, _ length: Int) {
    for j in 0..<length { directory.append(UInt8(truncatingIfNeeded: n >> (8 * j))) }
  }
  le(sizes.count, 2)
  for n in sizes {
    let bitmap = png(icon(kind, n))
    le(n, 1)
    le(n, 1)
    le(0, 2)
    le(1, 2)
    le(32, 2)
    le(bitmap.count, 4)
    le(6 + 16 * sizes.count + payload.count, 4)
    payload.append(bitmap)
  }
  return directory + payload
}
let sizes = [16, 20, 24, 28, 32, 40, 48, 64]

// Keep the existing resource names. Tray is the app icon, Status is the notification area.
try save(ico(.win, sizes + [128, 256]), "windows/assets/tray.ico")
try save(ico(.tray, sizes), "windows/assets/status.ico")
try save(png(icon(.win, 256)), "assets/Windows.png")
try save(png(icon(.menu, 18)), "mac/Resources/MenuTemplate.png")
try save(png(icon(.menu, 36)), "mac/Resources/MenuTemplate@2x.png")
