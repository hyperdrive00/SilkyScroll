import AppKit
import CoreGraphics

/// Decides whether SilkyScroll should step aside because a game (or another listed app) is in front.
/// Window sizes and owners are readable without the Screen Recording permission; window titles are not used.
enum GameWatch {
    /// Why SilkyScroll should pause right now ("" = it should not).
    static func reason(_ s: AppSettings) -> String {
        guard s.pauseInFullscreen || !s.pauseApps.isEmpty,
              let app = NSWorkspace.shared.frontmostApplication,
              app.processIdentifier != ProcessInfo.processInfo.processIdentifier else { return "" }
        let name = app.localizedName ?? ""
        let exe = app.executableURL?.lastPathComponent ?? ""
        let list = s.pauseAppSet
        if !list.isEmpty && (list.contains(name.lowercased()) || list.contains(exe.lowercased())) { return name }
        if s.pauseInFullscreen && coversScreen(pid: app.processIdentifier) { return L.f("{0} is full screen", name) }
        return ""
    }

    /// Does this app have a normal window that covers a whole screen (a full-screen game or video)?
    static func coversScreen(pid: pid_t) -> Bool {
        guard let windows = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements], kCGNullWindowID)
                as? [[String: Any]] else { return false }
        let screens = NSScreen.screens.map { $0.frame.size }
        for w in windows {
            guard (w[kCGWindowOwnerPID as String] as? NSNumber)?.int32Value == pid,
                  (w[kCGWindowLayer as String] as? NSNumber)?.intValue == 0,
                  let bounds = w[kCGWindowBounds as String] as? [String: Any],
                  let rect = CGRect(dictionaryRepresentation: bounds as CFDictionary) else { continue }
            if screens.contains(where: { abs($0.width - rect.width) < 2 && abs($0.height - rect.height) < 2 }) { return true }
        }
        return false
    }
}
