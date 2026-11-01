import Foundation
import CoreGraphics

// Enumerates on-screen windows for a PID (or name fragment) and prints
// lines of "<windowID> <ownerPID> <ownerName> <title> <x> <y> <w> <h>".
// Usage: swift list-windows.swift [ownerPid]
let ownerFilter = CommandLine.arguments.count > 1 ? Int(CommandLine.arguments[1]) : nil
let options: CGWindowListOption = [.optionOnScreenOnly, .excludeDesktopElements]
guard let list = CGWindowListCopyWindowInfo(options, kCGNullWindowID) as? [[String: Any]] else {
    FileHandle.standardError.write("no window list\n".data(using: .utf8)!)
    exit(1)
}
for w in list {
    let wid = (w[kCGWindowNumber as String] as? Int) ?? -1
    let pid = (w[kCGWindowOwnerPID as String] as? Int) ?? -1
    let owner = (w[kCGWindowOwnerName as String] as? String) ?? ""
    let title = (w[kCGWindowName as String] as? String) ?? ""
    let layer = (w[kCGWindowLayer as String] as? Int) ?? -1
    let bounds = w[kCGWindowBounds as String] as? [String: Any]
    let x = bounds?["X"] as? Double ?? 0
    let y = bounds?["Y"] as? Double ?? 0
    let width = bounds?["Width"] as? Double ?? 0
    let height = bounds?["Height"] as? Double ?? 0
    guard layer == 0 else { continue } // normal windows only
    if let filter = ownerFilter, pid != filter { continue }
    print("\(wid)\t\(pid)\t\(owner)\t\(title)\t\(x)\t\(y)\t\(width)\t\(height)")
}
