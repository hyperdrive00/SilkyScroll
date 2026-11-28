import Foundation

// Settings and profiles. Same key names, defaults, limits and plain key=value text format as
// windows/src/Settings.cs, so profile files move between Windows and macOS unchanged.

/// Scrolling behaviour for one device (the mouse wheel or the keypad knob).
struct Profile: Equatable {
    var enabled = true              // smooth this device at all; off = its clicks pass through unchanged
    var linesPerClick = 3.0         // lines scrolled by one slow click
    var smooth = true               // spread each click over smoothMs; off = each click lands at once
    var smoothMs = 120
    var reverse = false
    var accelStart = 8.0            // clicks per second where the speed boost begins
    var accelFull = 100.0           // clicks per second where the top boost is reached
    var accelMax = 6.0              // top boost (1 = off)
    var accelStrength = 50          // no longer used; kept so files round-trip
    var glideEnabled = true
    var glideStart = 60.0           // clicks per second a flick needs to glide
    var glideMinClicks = 4
    var glideMaxMs = 150            // a burst longer than this is continuous scrolling, not a flick
    var glideMs = 600               // glide time for a flick just over the bar (shortest glide)
    var glideLongMs = 1800          // glide time for the fastest flicks (longest glide)
    var glideFastSpeed = 200.0      // clicks per second where the longest glide is reached
    var glideStrength = 100         // % of the on-screen speed the glide starts with

    static let mouseDefaults = Profile()

    /// The knob tops out near 60 clicks/s, and a quick turn takes longer than a wheel flick.
    static var knobDefaults: Profile {
        var p = Profile()
        p.accelFull = 45
        p.glideStart = 25
        p.glideMinClicks = 5
        p.glideMaxMs = 300
        p.glideFastSpeed = 60
        return p
    }

    /// 1x up to accelStart, then a straight line up to accelMax at accelFull, then flat.
    func boost(_ clicksPerSec: Double) -> Double {
        if accelMax <= 1 || clicksPerSec <= accelStart { return 1 }
        let x = min(1, (clicksPerSec - accelStart) / max(1, accelFull - accelStart))
        return 1 + (accelMax - 1) * x
    }

    /// Faster flick, longer glide: a straight line from glideMs at the bar to glideLongMs at glideFastSpeed.
    func glideTime(_ clicksPerSec: Double) -> Double {
        let x = min(1, max(0, (clicksPerSec - glideStart) / max(1, glideFastSpeed - glideStart)))
        return Double(glideMs) + Double(glideLongMs - glideMs) * x
    }

    mutating func sanitize() {
        linesPerClick = clamp(linesPerClick, 0.25, 50)
        smoothMs = clampInt(smoothMs, 10, 1000)
        accelStrength = clampInt(accelStrength, 0, 100)
        accelStart = clamp(accelStart, 1, 300)
        accelFull = clamp(accelFull, accelStart + 1, 500)
        accelMax = clamp(accelMax, 1, 50)
        glideMaxMs = clampInt(glideMaxMs, 20, 3000)
        glideStart = clamp(glideStart, 3, 500)
        glideMinClicks = clampInt(glideMinClicks, 2, 50)
        glideMs = clampInt(glideMs, 100, 5000)
        glideLongMs = clampInt(glideLongMs, glideMs, 8000)
        glideFastSpeed = clamp(glideFastSpeed, glideStart + 1, 1000)
        glideStrength = clampInt(glideStrength, 5, 150)
    }

    static let fields: [(String, Field<Profile>)] = [
        ("Enabled", .bool(\Profile.enabled)),
        ("LinesPerClick", .double(\Profile.linesPerClick)),
        ("Smooth", .bool(\Profile.smooth)),
        ("SmoothMs", .int(\Profile.smoothMs)),
        ("Reverse", .bool(\Profile.reverse)),
        ("AccelStart", .double(\Profile.accelStart)),
        ("AccelFull", .double(\Profile.accelFull)),
        ("AccelMax", .double(\Profile.accelMax)),
        ("AccelStrength", .int(\Profile.accelStrength)),
        ("GlideEnabled", .bool(\Profile.glideEnabled)),
        ("GlideStart", .double(\Profile.glideStart)),
        ("GlideMinClicks", .int(\Profile.glideMinClicks)),
        ("GlideMaxMs", .int(\Profile.glideMaxMs)),
        ("GlideMs", .int(\Profile.glideMs)),
        ("GlideLongMs", .int(\Profile.glideLongMs)),
        ("GlideFastSpeed", .double(\Profile.glideFastSpeed)),
        ("GlideStrength", .int(\Profile.glideStrength)),
    ]
}

/// What a profile file holds: the Mouse.* and Knob.* settings.
struct ProfilePair: Equatable {
    var mouse: Profile
    var knob: Profile
}

/// All settings, saved to ~/Library/Application Support/SilkyScroll/settings.ini.
struct AppSettings: Equatable {
    var enabled = true
    var language = "auto"           // "auto" (follow macOS), "en" or "zh"
    var knobProfile = false         // use a separate profile for the keypad knob
    var activeProfile = ""          // name of the profile last loaded or saved ("" = none)
    var resetGapMs = 250            // a pause longer than this starts a new run (speed estimate resets)
    var pixelsPerLine = 20.0        // macOS only: how many pixels one "line" scrolls
    var shiftHorizontal = false     // hold Shift to scroll sideways (on the Mac, macOS already does this)
    var classicApps = ""            // apps that get whole notches instead of smooth steps (comma separated)
    var pauseInFullscreen = true    // step aside while a full-screen app (most games) is in front
    var pauseApps = ""              // also step aside while one of these apps is in front (comma separated)
    var mouse = Profile.mouseDefaults
    var knob = Profile.knobDefaults
    var extra: [String] = []        // keys this version does not use (for example Windows-only ones), kept as they were

    func profile(_ forKnob: Bool) -> Profile { forKnob ? knob : mouse }

    /// Wheel events are caught when a device that can send them is smoothed.
    var catchWheel: Bool { knobProfile ? (mouse.enabled || knob.enabled) : mouse.enabled }

    /// "Microsoft Word, notepad.exe; mmc" -> lowercased names without ".exe"/".app" (the same lists work on both
    /// systems). Names may contain spaces; commas, semicolons and line breaks separate them.
    static func nameSet(_ list: String) -> Set<String> {
        var out = Set<String>()
        for part in list.split(whereSeparator: { $0 == "," || $0 == ";" || $0.isNewline }) {
            var p = part.trimmingCharacters(in: .whitespaces).lowercased()
            for ext in [".exe", ".app"] where p.hasSuffix(ext) { p = String(p.dropLast(ext.count)) }
            if !p.isEmpty { out.insert(p) }
        }
        return out
    }
    var classicAppSet: Set<String> { Self.nameSet(classicApps) }
    var pauseAppSet: Set<String> { Self.nameSet(pauseApps) }

    var pair: ProfilePair {
        get { ProfilePair(mouse: mouse, knob: knob) }
        set { mouse = newValue.mouse; knob = newValue.knob }
    }

    mutating func sanitize() {
        mouse.sanitize()
        knob.sanitize()
        resetGapMs = clampInt(resetGapMs, 50, 2000)
        pixelsPerLine = clamp(pixelsPerLine, 2, 200)
        if language != "en" && language != "zh" { language = "auto" }
        if !activeProfile.isEmpty && Store.cleanName(activeProfile) != activeProfile { activeProfile = "" }
    }

    static let fields: [(String, Field<AppSettings>)] = [
        ("Enabled", .bool(\AppSettings.enabled)),
        ("Language", .string(\AppSettings.language)),
        ("KnobProfile", .bool(\AppSettings.knobProfile)),
        ("ActiveProfile", .string(\AppSettings.activeProfile)),
        ("ResetGapMs", .int(\AppSettings.resetGapMs)),
        ("PixelsPerLine", .double(\AppSettings.pixelsPerLine)),
        ("ShiftHorizontal", .bool(\AppSettings.shiftHorizontal)),
        ("ClassicApps", .string(\AppSettings.classicApps)),
        ("PauseInFullscreen", .bool(\AppSettings.pauseInFullscreen)),
        ("PauseApps", .string(\AppSettings.pauseApps)),
    ]
}

func clamp(_ v: Double, _ lo: Double, _ hi: Double) -> Double { v.isNaN ? lo : min(max(v, lo), hi) }
func clampInt(_ v: Int, _ lo: Int, _ hi: Int) -> Int { min(max(v, lo), hi) }

// MARK: - key=value fields

enum Field<T> {
    case bool(WritableKeyPath<T, Bool>)
    case int(WritableKeyPath<T, Int>)
    case double(WritableKeyPath<T, Double>)
    case string(WritableKeyPath<T, String>)
}

/// Writes values the way the Windows version does: True/False, plain integers, invariant decimals.
func fieldText<T>(_ o: T, _ f: Field<T>) -> String {
    switch f {
    case .bool(let k): return o[keyPath: k] ? "True" : "False"
    case .int(let k): return String(o[keyPath: k])
    case .double(let k):
        let v = o[keyPath: k]
        return v == v.rounded() && abs(v) < 1e15 ? String(Int64(v)) : String(v)
    case .string(let k): return o[keyPath: k]
    }
}

/// Reads a value; a bad value keeps what was there.
func setField<T>(_ o: inout T, _ f: Field<T>, _ v: String) {
    switch f {
    case .bool(let k): o[keyPath: k] = v == "1" || v.lowercased() == "true"
    case .int(let k):
        if let d = Double(v), d.isFinite { o[keyPath: k] = Int(clamp(d, -1e9, 1e9).rounded(.toNearestOrEven)) }
    case .double(let k):
        if let d = Double(v) { o[keyPath: k] = d }
    case .string(let k): o[keyPath: k] = v
    }
}

// MARK: - files

enum Store {
    static let folder = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
        .appendingPathComponent("SilkyScroll", isDirectory: true)
    static let settingsFile = folder.appendingPathComponent("settings.ini")
    static let profilesDir = folder.appendingPathComponent("profiles", isDirectory: true)

    static func profileURL(_ name: String) -> URL { profilesDir.appendingPathComponent(name + ".ini") }

    /// A usable profile name, or nil. The rules also keep the name valid as a Windows file name.
    static func cleanName(_ raw: String) -> String? {
        var s = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        if s.lowercased().hasSuffix(".ini") { s = String(s.dropLast(4)).trimmingCharacters(in: .whitespaces) }
        while s.hasSuffix(".") { s.removeLast() }
        let bad = CharacterSet(charactersIn: "/\\:*?\"<>|").union(.controlCharacters)
        guard !s.isEmpty, s.count <= 80, !s.hasPrefix("."), s.rangeOfCharacter(from: bad) == nil else { return nil }
        return s
    }

    static func profileNames() -> [String] {
        let items = (try? FileManager.default.contentsOfDirectory(at: profilesDir, includingPropertiesForKeys: nil)) ?? []
        return items.filter { $0.pathExtension.lowercased() == "ini" }
            .map { $0.deletingPathExtension().lastPathComponent }
            .sorted { $0.localizedStandardCompare($1) == .orderedAscending }
    }

    /// key=value lines; blank lines and lines starting with # or ; are skipped. Handles a UTF-8 BOM and CRLF.
    static func readPairs(_ url: URL) -> [(String, String)]? {
        guard let data = try? Data(contentsOf: url) else { return nil }
        let body = data.starts(with: [0xEF, 0xBB, 0xBF]) ? data.dropFirst(3) : data
        guard let text = String(data: Data(body), encoding: .utf8) ?? String(data: Data(body), encoding: .isoLatin1) else { return nil }
        var out: [(String, String)] = []
        for raw in text.components(separatedBy: .newlines) {
            let line = raw.trimmingCharacters(in: .whitespaces)
            if line.isEmpty || line.hasPrefix("#") || line.hasPrefix(";") { continue }
            guard let eq = line.firstIndex(of: "="), eq != line.startIndex else { continue }
            let key = line[..<eq].trimmingCharacters(in: .whitespaces)
            let value = line[line.index(after: eq)...].trimmingCharacters(in: .whitespaces)
            out.append((key, value))
        }
        return out
    }

    /// Keys are matched without regard to case, as on Windows; a later line wins.
    private static func lowerMap(_ pairs: [(String, String)]) -> [String: String] {
        var m: [String: String] = [:]
        for (k, v) in pairs { m[k.lowercased()] = v }
        return m
    }

    private static func apply(_ p: inout Profile, _ m: [String: String], _ prefix: String) {
        for (k, f) in Profile.fields {
            if let v = m[(prefix + k).lowercased()] { setField(&p, f, v) }
        }
        // Before "Smooth" was its own switch, smoothness 0 meant "instant".
        if m[(prefix + "Smooth").lowercased()] == nil && p.smoothMs <= 0 {
            p.smooth = false
            p.smoothMs = Profile.mouseDefaults.smoothMs
        }
    }

    private static func lines(_ p: Profile, _ prefix: String) -> [String] {
        Profile.fields.map { "\(prefix)\($0.0)=\(fieldText(p, $0.1))" }
    }

    /// nil when there is no settings file yet (first start).
    static func loadSettings() -> AppSettings? {
        guard let pairs = readPairs(settingsFile) else { return nil }
        let m = lowerMap(pairs)
        var s = AppSettings()
        for (k, f) in AppSettings.fields {
            if let v = m[k.lowercased()] { setField(&s, f, v) }
        }
        apply(&s.mouse, m, "Mouse.")
        apply(&s.knob, m, "Knob.")
        var known = Set(AppSettings.fields.map { $0.0.lowercased() })
        for (k, _) in Profile.fields {
            known.insert("mouse." + k.lowercased())
            known.insert("knob." + k.lowercased())
        }
        var kept = Set<String>()
        for (k, v) in pairs.reversed() {
            let lk = k.lowercased()
            if known.contains(lk) || kept.contains(lk) { continue }
            kept.insert(lk)
            s.extra.insert("\(k)=\(v)", at: 0)
        }
        s.sanitize()
        return s
    }

    static func saveSettings(_ s: AppSettings) throws {
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        var out = ["# SilkyScroll settings. Edit in the app, or here while the app is closed."]
        for (k, f) in AppSettings.fields { out.append("\(k)=\(fieldText(s, f))") }
        out += s.extra
        out += lines(s.mouse, "Mouse.") + lines(s.knob, "Knob.")
        try (out.joined(separator: "\n") + "\n").write(to: settingsFile, atomically: true, encoding: .utf8)
    }

    /// nil when the file cannot be read or has no Mouse.* / Knob.* keys. Missing keys get their defaults.
    static func loadProfile(_ url: URL) -> ProfilePair? {
        guard let pairs = readPairs(url) else { return nil }
        let m = lowerMap(pairs)
        guard m.keys.contains(where: { $0.hasPrefix("mouse.") || $0.hasPrefix("knob.") }) else { return nil }
        var pair = ProfilePair(mouse: Profile.mouseDefaults, knob: Profile.knobDefaults)
        apply(&pair.mouse, m, "Mouse.")
        apply(&pair.knob, m, "Knob.")
        pair.mouse.sanitize()
        pair.knob.sanitize()
        return pair
    }

    static func saveProfile(_ p: ProfilePair, to url: URL) throws {
        try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        let out = ["# SilkyScroll profile (works on Windows and macOS)."] + lines(p.mouse, "Mouse.") + lines(p.knob, "Knob.")
        try (out.joined(separator: "\n") + "\n").write(to: url, atomically: true, encoding: .utf8)
    }
}
