import AppKit
import ApplicationServices
import ServiceManagement

/// The app's state: settings, profiles, permissions and login item.
/// `applied` is in use everywhere and saved. `settings` is the draft the settings window edits: it waits for Apply,
/// and until then it is only used while the SilkyScroll window is in front (so you can try it there).
final class AppModel: NSObject, ObservableObject {
    static let changed = Notification.Name("SilkyScrollChanged")

    @Published private(set) var applied: AppSettings
    @Published var settings: AppSettings {
        didSet { draftChanged(from: oldValue) }
    }
    @Published private(set) var loginDraft: Bool?               // Start at login changed in the window, not applied yet
    @Published var windowKey = false {                          // the settings window is in front
        didSet { if windowKey != oldValue { pushCurrent() } }
    }
    @Published private(set) var pauseReason = ""                // why SilkyScroll steps aside right now ("" = it doesn't)
    private var previewOverride: AppSettings?                   // calibration's "Try" choice, while it is shown
    private var gameTimer: Timer?

    /// Set by the app delegate: opens the calibration window for the mouse (false) or the knob (true).
    var onOpenCalibration: ((Bool) -> Void)?
    @Published private(set) var profileNames: [String] = []
    @Published private(set) var activeSaved: ProfilePair?     // the active profile as saved on disk
    @Published private(set) var trusted = false
    @Published private(set) var tapActive = false
    @Published private(set) var loginEnabled = false
    @Published private(set) var loginNeedsApproval = false
    @Published var message = ""
    @Published var tab = 0                                       // 0 Mouse, 1 Knob, 2 Profiles, 3 General

    let engine: ScrollEngine
    let input: InputController
    let firstRun: Bool
    private var pollTimer: Timer?
    private var saveWork: DispatchWorkItem?

    override init() {
        let e = ScrollEngine()
        engine = e
        input = InputController(engine: e)
        let loaded = Store.loadSettings()
        firstRun = loaded == nil
        let s = loaded ?? AppSettings()
        applied = s
        settings = s
        super.init()
    }

    func start() {
        L.use(applied.language)
        input.start()
        push(applied)
        refreshProfiles()
        refreshLogin()
        poll()
        startGameWatch()
        if firstRun { saveNow() }
    }

    private func draftChanged(from old: AppSettings) {
        guard settings != old else { return }
        var s = settings
        s.sanitize()
        if s != settings { settings = s }
        if !settings.knobProfile && tab == 1 { tab = 0 }
        pushCurrent()
    }

    /// Changes made in the window that are not applied yet.
    var pending: Bool { settings != applied || loginDraft != nil }

    /// The draft is used only while the window is in front; everywhere else the applied settings stay in use.
    /// Calibration can show other settings for a while (`preview`).
    private func pushCurrent() { push(previewOverride ?? (windowKey && settings != applied ? settings : applied)) }

    private func push(_ s: AppSettings) {
        var e = s
        if !pauseReason.isEmpty { e.enabled = false }   // paused for a game: the event tap steps aside completely
        engine.update(e)
        input.update(e)
        NotificationCenter.default.post(name: Self.changed, object: nil)
    }

    /// Calibration's "Try: Suggested / Current": use these settings everywhere for now; nil goes back to normal.
    func preview(_ s: AppSettings?) {
        previewOverride = s
        pushCurrent()
    }

    func openCalibration(knob: Bool) {
        guard resolvePending(L.t("Apply your changes first?")) else { return }
        onOpenCalibration?(knob)
    }

    // MARK: pause while gaming

    /// A cheap look at the app in front, once a second.
    private func startGameWatch() {
        gameTimer?.invalidate()
        gameTimer = Timer.scheduledTimer(withTimeInterval: 1, repeats: true) { [weak self] _ in self?.checkGame() }
        checkGame()
    }

    func checkGame() {
        let reason = GameWatch.reason(applied)
        if reason != pauseReason {
            pauseReason = reason
            pushCurrent()
        }
    }

    func applyChanges() {
        if let d = loginDraft {
            loginDraft = nil
            setLogin(d)
        }
        guard settings != applied else { return }
        let languageChanged = settings.language != applied.language
        applied = settings
        if languageChanged { L.use(applied.language) }
        push(applied)
        saveNow()
        message = ""
    }

    func discardChanges() {
        loginDraft = nil
        settings = applied
        pushCurrent()
    }

    /// For actions that take effect at once (menu items, profiles): changes the applied settings and the draft alike,
    /// so edits that are still pending stay pending.
    func changeApplied(_ change: (inout AppSettings) -> Void) {
        change(&applied)
        applied.sanitize()
        var d = settings
        change(&d)
        settings = d
        pushCurrent()
        scheduleSave()
    }

    /// Before something that would lose unapplied edits (closing, quitting, profile actions): apply, discard or go back.
    /// Returns false for "Keep Editing".
    func resolvePending(_ question: String) -> Bool {
        guard pending else { return true }
        let alert = NSAlert()
        alert.messageText = question
        alert.informativeText = L.t("Your changes are only previewed in the SilkyScroll window until you apply them.")
        alert.addButton(withTitle: L.t("Apply"))
        alert.addButton(withTitle: L.t("Discard Changes"))
        alert.addButton(withTitle: L.t("Keep Editing"))
        NSApp.activate(ignoringOtherApps: true)
        switch alert.runModal() {
        case .alertFirstButtonReturn:
            applyChanges()
            return true
        case .alertSecondButtonReturn:
            discardChanges()
            return true
        default:
            return false
        }
    }

    private func scheduleSave() {
        saveWork?.cancel()
        let work = DispatchWorkItem { [weak self] in self?.saveNow() }
        saveWork = work
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.6, execute: work)
    }

    func saveNow() {
        saveWork?.cancel()
        saveWork = nil
        do { try Store.saveSettings(applied) } catch { message = L.f("Could not save settings: {0}", error.localizedDescription) }
    }

    // MARK: status

    var activeModified: Bool {
        guard let saved = activeSaved else { return false }
        return saved != applied.pair
    }

    func statusLine() -> String {
        let s = applied
        if !tapActive { return L.t("Waiting for the Accessibility permission") }
        if !s.enabled { return L.t("Off: the mouse wheel works as usual") }
        if !pauseReason.isEmpty { return L.f("Paused: {0}", pauseReason) }
        if !s.catchWheel { return L.t("On, but no device is handled (see the Mouse tab)") }
        if s.knobProfile && !s.mouse.enabled { return L.t("On: smoothing the knob only") }
        if s.knobProfile && s.knob.enabled { return L.t("On: smoothing the mouse wheel and the knob") }
        return L.t("On: smoothing the mouse wheel")
    }

    func profileLine() -> String? {
        let name = applied.activeProfile
        if name.isEmpty { return nil }
        return activeModified ? L.f("Profile: {0} (changed)", name) : L.f("Profile: {0}", name)
    }

    func profileSummary() -> String {
        let name = applied.activeProfile
        if name.isEmpty { return L.t("No profile active") }
        return activeModified ? L.f("Active: {0} (changed)", name) : L.f("Active: {0}", name)
    }

    /// The live line under the device switch: knob detection and the last scroll.
    func liveText(knob: Bool) -> String {
        let s = engine.snapshot()
        let now = nowMs()
        var out: [String] = []
        if knob {
            let err = input.hidError
            if !settings.enabled {
                out.append(L.t("Knob detection is off while SilkyScroll is off."))
            } else if err != 0 {
                out.append(L.f("macOS did not let SilkyScroll read the keypad (error {0}). If SilkyScroll is listed in System Settings > Privacy & Security > Input Monitoring, turn it on, then turn the knob profile off and on again.",
                               String(format: "0x%08X", UInt32(bitPattern: err))))
            } else if now - s.knobSeenMs < 1e8 {
                out.append(L.f("✓ Knob recognized — last seen {0}.", ago(now - s.knobSeenMs)))
            } else {
                out.append(L.t("Knob not seen yet. Turn it once while this window is open."))
            }
        }
        let st = knob ? s.knob : s.mouse
        if !settings.profile(knob).enabled {
            out.append(L.t(knob ? "SilkyScroll leaves the knob alone: it scrolls as usual."
                                : "SilkyScroll leaves the mouse wheel alone: it scrolls as usual."))
        } else if now - st.atMs < 6000 {
            var line = L.f("Last scroll: {0} clicks/s → boost ×{1} → {2} lines per click.",
                           fmt(st.speed, 0), fmt(st.multiplier, 1), fmt(st.lines, 1, trim: true))
            if st.classic { line += " " + L.f("(whole notches for {0})", st.target) }
            if st.braked { line += " " + L.t("Glide stopped.") }
            else if st.glideAtMs >= st.atMs { line += " " + L.f("Glided {0} s.", fmt(st.glideMs / 1000, 1)) }
            out.append(line)
        } else {
            out.append(L.t(knob ? "Turn the knob to see your speed here." : "Scroll with the mouse wheel to see your speed here."))
        }
        return out.joined(separator: "\n")
    }

    // MARK: Accessibility (asked for only when the user clicks)

    /// Checks the permission and starts the event tap once it is granted. Polls every 2 s only while
    /// something is missing; no prompts.
    @objc func poll() {
        let ok = AXIsProcessTrusted()
        if ok && !trusted && input.tapActive { input.removeTap() }   // permission came back: start a fresh tap
        if ok && !input.tapActive { input.installTap() }
        let active = input.tapActive
        if trusted != ok { trusted = ok }
        if tapActive != active { tapActive = active }
        if ok && active {
            pollTimer?.invalidate()
            pollTimer = nil
        } else if pollTimer == nil {
            pollTimer = Timer.scheduledTimer(timeInterval: 2, target: self, selector: #selector(poll), userInfo: nil, repeats: true)
        }
        NotificationCenter.default.post(name: Self.changed, object: nil)
    }

    func requestAccessibility() {
        // Shows macOS's own dialog once and adds SilkyScroll to the Accessibility list.
        _ = AXIsProcessTrustedWithOptions(["AXTrustedCheckOptionPrompt": true] as CFDictionary)
        openURL("x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility")
        poll()
    }

    func openInputMonitoring() {
        openURL("x-apple.systempreferences:com.apple.preference.security?Privacy_ListenEvent")
    }

    private func openURL(_ s: String) {
        if let url = URL(string: s) { NSWorkspace.shared.open(url) }
    }

    // MARK: start at login (off unless the user turns it on)

    func refreshLogin() {
        let status = SMAppService.mainApp.status
        loginEnabled = status == .enabled || status == .requiresApproval
        loginNeedsApproval = status == .requiresApproval
    }

    /// What the window shows for Start at login: a change there waits for Apply.
    var loginShown: Bool { loginDraft ?? loginEnabled }

    func setLoginDraft(_ on: Bool) {
        loginDraft = on == loginEnabled ? nil : on
        NotificationCenter.default.post(name: Self.changed, object: nil)
    }

    func setLogin(_ on: Bool) {
        loginDraft = nil
        do {
            if on { try SMAppService.mainApp.register() } else { try SMAppService.mainApp.unregister() }
            message = ""
        } catch {
            message = L.f("Could not change the login item: {0}", error.localizedDescription)
        }
        refreshLogin()
        NotificationCenter.default.post(name: Self.changed, object: nil)
    }

    // MARK: profiles

    func refreshProfiles() {
        profileNames = Store.profileNames()
        let name = applied.activeProfile
        if !name.isEmpty, let real = profileNames.first(where: { $0.caseInsensitiveCompare(name) == .orderedSame }) {
            activeSaved = Store.loadProfile(Store.profileURL(real))
            if real != name { changeApplied { $0.activeProfile = real } }
        } else {
            activeSaved = nil
            if !name.isEmpty { changeApplied { $0.activeProfile = "" } }   // its file is gone
        }
    }

    private func exists(_ name: String) -> Bool {
        profileNames.contains { $0.caseInsensitiveCompare(name) == .orderedSame }
    }

    private func askCleanName(_ title: String, button: String, initial: String) -> String? {
        guard let raw = Dialogs.askName(title, button: button, initial: initial) else { return nil }
        guard let name = Store.cleanName(raw) else {
            message = L.t("That name cannot be used. Avoid the characters / \\ : * ? \" < > | and a dot at the start.")
            return nil
        }
        return name
    }

    func loadProfile(_ name: String) {
        guard resolvePending(L.t("Apply your changes first?")) else { return }
        guard let pair = Store.loadProfile(Store.profileURL(name)) else {
            message = L.f("Could not read “{0}”.", name)
            refreshProfiles()
            return
        }
        let active = applied.activeProfile
        if pair != applied.pair {
            if !active.isEmpty && activeModified {
                guard Dialogs.confirm(L.f("Your changes to “{0}” are not saved. Load “{1}” anyway?", active, name), button: L.t("Load")) else { return }
            } else if active.isEmpty && applied.pair != AppSettings().pair {
                guard Dialogs.confirm(L.f("The current settings are not saved in a profile. Load “{0}” anyway?", name), button: L.t("Load")) else { return }
            }
        }
        activeSaved = pair
        changeApplied {
            $0.pair = pair
            $0.activeProfile = name
        }
        message = L.f("Loaded “{0}”.", name)
    }

    /// Returns the new profile's name.
    func saveCurrentAs() -> String? {
        guard resolvePending(L.t("Apply your changes first?")) else { return nil }
        guard let name = askCleanName(L.t("Save the current settings as a profile"), button: L.t("Save"),
                                      initial: applied.activeProfile) else { return nil }
        if exists(name) && !Dialogs.confirm(L.f("A profile named “{0}” already exists. Replace it?", name), button: L.t("Replace")) { return nil }
        do { try Store.saveProfile(applied.pair, to: Store.profileURL(name)) } catch {
            message = L.f("Could not save: {0}", error.localizedDescription)
            return nil
        }
        changeApplied { $0.activeProfile = name }
        refreshProfiles()
        message = L.f("Saved “{0}”.", applied.activeProfile)
        return applied.activeProfile
    }

    /// Saves the current settings into the active profile.
    func updateActiveProfile() {
        guard resolvePending(L.t("Apply your changes first?")) else { return }
        let name = applied.activeProfile
        guard !name.isEmpty else { return }
        do { try Store.saveProfile(applied.pair, to: Store.profileURL(name)) } catch {
            message = L.f("Could not save: {0}", error.localizedDescription)
            return
        }
        activeSaved = applied.pair
        message = L.f("Saved “{0}”.", name)
        NotificationCenter.default.post(name: Self.changed, object: nil)
    }

    /// Returns the new name, or nil if nothing changed.
    func renameProfile(_ old: String) -> String? {
        guard let name = askCleanName(L.f("Rename the profile “{0}”", old), button: L.t("Rename"), initial: old),
              name != old else { return nil }
        let caseOnly = name.caseInsensitiveCompare(old) == .orderedSame
        if !caseOnly && exists(name) {
            guard Dialogs.confirm(L.f("A profile named “{0}” already exists. Replace it?", name), button: L.t("Replace")) else { return nil }
            try? FileManager.default.trashItem(at: Store.profileURL(name), resultingItemURL: nil)
        }
        do {
            let fm = FileManager.default
            if caseOnly {   // the disk usually ignores case: go through a temporary name
                let tmp = Store.profilesDir.appendingPathComponent(UUID().uuidString + ".tmp")
                try fm.moveItem(at: Store.profileURL(old), to: tmp)
                try fm.moveItem(at: tmp, to: Store.profileURL(name))
            } else {
                try fm.moveItem(at: Store.profileURL(old), to: Store.profileURL(name))
            }
        } catch {
            message = L.f("Could not rename: {0}", error.localizedDescription)
            refreshProfiles()
            return nil
        }
        message = ""
        if applied.activeProfile == old { changeApplied { $0.activeProfile = name } }
        refreshProfiles()
        return name
    }

    /// Moves the profile file to the Trash (it can be put back from there). Returns whether it did.
    func deleteProfile(_ name: String) -> Bool {
        guard Dialogs.confirm(L.f("Move the profile “{0}” to the Trash?", name), button: L.t("Move to Trash")) else { return false }
        do { try FileManager.default.trashItem(at: Store.profileURL(name), resultingItemURL: nil) } catch {
            message = L.f("Could not move to the Trash: {0}", error.localizedDescription)
            return false
        }
        if applied.activeProfile == name { changeApplied { $0.activeProfile = "" } }
        refreshProfiles()
        return true
    }

    func importProfiles() {
        let panel = NSOpenPanel()
        panel.allowsMultipleSelection = true
        panel.canChooseDirectories = false
        guard panel.runModal() == .OK else { return }
        var done: [String] = []
        var problems: [String] = []
        for url in panel.urls {
            guard let pair = Store.loadProfile(url) else {
                problems.append(L.f("{0} is not a SilkyScroll profile (no Mouse.* or Knob.* lines).", url.lastPathComponent))
                continue
            }
            let name = Store.cleanName(url.deletingPathExtension().lastPathComponent) ?? "Imported"
            if exists(name) && !Dialogs.confirm(L.f("A profile named “{0}” already exists. Replace it?", name), button: L.t("Replace")) { continue }
            do {
                try Store.saveProfile(pair, to: Store.profileURL(name))
                done.append(name)
            } catch {
                problems.append(L.f("Could not save: {0}", error.localizedDescription))
            }
            refreshProfiles()
        }
        var parts = problems
        if !done.isEmpty { parts.insert(L.f("Imported: {0}", done.joined(separator: ", ")), at: 0) }
        message = parts.joined(separator: " ")
    }

    /// Exports the given profile, or the current settings when none is selected.
    func exportProfile(_ name: String?) {
        let pair: ProfilePair
        if let name = name {
            guard let p = Store.loadProfile(Store.profileURL(name)) else { message = L.f("Could not read “{0}”.", name); return }
            pair = p
        } else {
            pair = applied.pair
        }
        let panel = NSSavePanel()
        panel.nameFieldStringValue = (name ?? "SilkyScroll") + ".ini"
        panel.canCreateDirectories = true
        guard panel.runModal() == .OK, let url = panel.url else { return }
        do {
            try Store.saveProfile(pair, to: url)
            message = L.f("Exported to {0}.", url.path)
        } catch {
            message = L.f("Could not save: {0}", error.localizedDescription)
        }
    }

    func resetDevice(knob: Bool) {
        let tabName = L.t(knob ? "Knob" : "Mouse")
        guard Dialogs.confirm(L.f("Reset the {0} tab to its defaults?", tabName), button: L.t("Reset")) else { return }
        // A reset is an edit like any other: it waits for Apply.
        if knob { settings.knob = Profile.knobDefaults } else { settings.mouse = Profile.mouseDefaults }
    }

    // MARK: Finder

    func reveal(_ url: URL) {
        if url == Store.settingsFile { saveNow() }
        if url == Store.profilesDir { try? FileManager.default.createDirectory(at: url, withIntermediateDirectories: true) }
        NSWorkspace.shared.activateFileViewerSelecting([url])
    }

    func revealProfile(_ name: String?) {
        if let name = name { reveal(Store.profileURL(name)) } else { reveal(Store.profilesDir) }
    }
}

/// Small modal dialogs.
enum Dialogs {
    static func askName(_ title: String, button: String, initial: String) -> String? {
        let alert = NSAlert()
        alert.messageText = title
        alert.informativeText = L.t("Profile name")
        let field = NSTextField(frame: NSRect(x: 0, y: 0, width: 280, height: 24))
        field.stringValue = initial
        alert.accessoryView = field
        alert.addButton(withTitle: button)
        alert.addButton(withTitle: L.t("Cancel"))
        alert.window.initialFirstResponder = field
        NSApp.activate(ignoringOtherApps: true)
        return alert.runModal() == .alertFirstButtonReturn ? field.stringValue : nil
    }

    static func confirm(_ text: String, button: String) -> Bool {
        let alert = NSAlert()
        alert.messageText = text
        alert.addButton(withTitle: button)
        alert.addButton(withTitle: L.t("Cancel"))
        NSApp.activate(ignoringOtherApps: true)
        return alert.runModal() == .alertFirstButtonReturn
    }
}
