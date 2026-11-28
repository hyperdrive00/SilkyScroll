import SwiftUI
import ServiceManagement

/// The settings window. Edits go to `model.settings` (a draft) and wait for Apply; while this window is in front
/// they are already used, so the change can be tried right here.
struct SettingsView: View {
    @ObservedObject var model: AppModel

    var body: some View {
        VStack(spacing: 0) {
            if !model.tapActive { AccessBanner(model: model) }
            TabView(selection: $model.tab) {
                DeviceTab(model: model, knob: false)
                    .tabItem { Text(L.t("Mouse")) }
                    .tag(0)
                if model.settings.knobProfile {
                    DeviceTab(model: model, knob: true)
                        .tabItem { Text(L.t("Knob")) }
                        .tag(1)
                }
                ProfilesTab(model: model)
                    .tabItem { Text(L.t("Profiles")) }
                    .tag(2)
                GeneralTab(model: model)
                    .tabItem { Text(L.t("General")) }
                    .tag(3)
            }
            .padding([.horizontal, .top], 12)
            ApplyBar(model: model)
        }
        .frame(minWidth: 600, idealWidth: 660, minHeight: 560, idealHeight: 760)
    }
}

/// Not applied / Discard Changes / Apply. Messages from profile actions show here too.
struct ApplyBar: View {
    @ObservedObject var model: AppModel

    var body: some View {
        HStack(spacing: 10) {
            if model.pending {
                Text("● " + L.t("Not applied"))
                    .bold()
                    .foregroundStyle(.orange)
                    .help(L.t("Not applied yet: try your changes here, then click Apply to use them everywhere."))
            } else if !model.message.isEmpty {
                Text(model.message)
                    .font(.caption)
                    .foregroundStyle(.secondary)
                    .lineLimit(2)
            }
            Spacer()
            Button(L.t("Discard Changes")) { model.discardChanges() }
                .disabled(!model.pending)
            Button(L.t("Apply")) { model.applyChanges() }
                .keyboardShortcut(.defaultAction)
                .disabled(!model.pending)
        }
        .padding(12)
    }
}

/// A small (i) that explains something when you hover over it.
struct InfoTip: View {
    let text: String
    init(_ text: String) { self.text = text }

    var body: some View {
        Image(systemName: "info.circle")
            .foregroundStyle(.secondary)
            .help(text)
            .accessibilityLabel(Text(text))
    }
}

/// A label followed by an (i).
struct InfoLabel: View {
    let title: String
    let tip: String
    init(_ title: String, _ tip: String) {
        self.title = title
        self.tip = tip
    }

    var body: some View {
        HStack(spacing: 4) {
            Text(title)
            InfoTip(tip)
        }
    }
}

/// Shown until the event tap runs. Asks nothing by itself: macOS is only asked when the button is clicked.
struct AccessBanner: View {
    @ObservedObject var model: AppModel

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack(spacing: 6) {
                Text(model.trusted
                     ? L.t("Accessibility is allowed, but scrolling is not handled yet.")
                     : L.t("SilkyScroll needs the Accessibility permission"))
                    .font(.headline)
                InfoTip(L.t("To smooth the mouse wheel, macOS has to let SilkyScroll read and replace scroll-wheel events. SilkyScroll only looks at scroll-wheel events: it does not read your keyboard, makes no network connections and sends nothing anywhere."))
            }
            HStack {
                Button(L.t("Open Accessibility settings…")) { model.requestAccessibility() }
                Button(L.t("Check again")) { model.poll() }
            }
            Text(L.t("Then turn on SilkyScroll in the list."))
                .font(.caption)
                .foregroundStyle(.secondary)
                .help(L.t("In the list, turn on SilkyScroll. It starts working a few seconds later. If you replaced or moved the app, remove SilkyScroll from the list (minus button) and add it again."))
        }
        .padding(12)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(Color.orange.opacity(0.15))
    }
}

// MARK: - Mouse / Knob tab

struct DeviceTab: View {
    @ObservedObject var model: AppModel
    let knob: Bool

    private var p: Binding<Profile> { knob ? $model.settings.knob : $model.settings.mouse }

    var body: some View {
        Form {
            Section {
                HStack {
                    Toggle(L.t(knob ? "SilkyScroll handles the knob" : "SilkyScroll handles the mouse wheel"), isOn: p.enabled)
                    Spacer()
                    Button(L.t("Calibrate…")) { model.openCalibration(knob: knob) }
                        .help(L.t("Measures how you scroll and suggests settings that fit you."))
                }
                TimelineView(.periodic(from: .now, by: 0.5)) { _ in live }
            }
            scrolling.disabled(!p.wrappedValue.enabled)
            boost.disabled(!p.wrappedValue.enabled)
            glide.disabled(!p.wrappedValue.enabled)
            Section {
                Button(L.t("Reset this tab")) { model.resetDevice(knob: knob) }
                    .help(L.t("Puts this tab back to its defaults. Like any change, it waits for Apply."))
            }
        }
        .formStyle(.grouped)
    }

    private var live: some View {
        VStack(alignment: .leading, spacing: 6) {
            Text(model.liveText(knob: knob))
                .font(.callout)
                .foregroundStyle(.secondary)
                .fixedSize(horizontal: false, vertical: true)
            if knob && model.input.hidError != 0 {
                Button(L.t("Open Input Monitoring settings…")) { model.openInputMonitoring() }
            }
        }
    }

    private var scrolling: some View {
        let v = p.wrappedValue
        return Section {
            SliderRow(L.t("Lines per click"), stepped(p.linesPerClick, 0.5), 0.5...20,
                      L.f("{0} lines", fmt(v.linesPerClick, 2, trim: true)),
                      tip: L.t("How far one slow click scrolls."))
            Toggle(isOn: p.smooth) {
                InfoLabel(L.t("Smooth each click"),
                          L.t("Off: each click lands at once. Speed boost and glide still work, and a glide is always smooth."))
            }
            SliderRow(L.t("Smoothness"), stepped(p.smoothMs, 10), 10...400, L.f("{0} ms", String(v.smoothMs)),
                      tip: L.t("How long each click takes to scroll its distance. Longer feels softer, shorter feels snappier."))
                .disabled(!v.smooth)
            Toggle(L.t("Reverse direction"), isOn: p.reverse)
        } header: {
            Text(L.t("Scrolling"))
        }
    }

    private var boost: some View {
        let v = p.wrappedValue
        let startMax: Double = knob ? 60 : 150
        let fullRange: ClosedRange<Double> = knob ? 5...80 : 10...300
        let fullStep: Double = knob ? 1 : 5
        let top = v.accelMax <= 1 ? L.t("off") : "×" + fmt(v.accelMax, 1, trim: true)
        return Section {
            SliderRow(L.t("Starts at"), stepped(p.accelStart, 1), 1...startMax, cps(v.accelStart),
                      tip: L.t("Below this speed every click scrolls the normal distance. Above it, the faster you scroll, the farther each click goes."))
                .disabled(v.accelMax <= 1)
            SliderRow(L.t("Full boost at"), stepped(p.accelFull, fullStep), fullRange, cps(v.accelFull),
                      tip: L.t("At this speed and above, each click gets the top boost."))
                .disabled(v.accelMax <= 1)
            SliderRow(L.t("Top boost"), stepped(p.accelMax, 0.5), 1...10, top,
                      tip: L.t("The most a fast click is multiplied by. ×1 turns the boost off."))
        } header: {
            Text(L.t("Speed boost"))
        }
    }

    private var glide: some View {
        let v = p.wrappedValue
        let needRange: ClosedRange<Double> = knob ? 5...80 : 10...300
        let lengthRange: ClosedRange<Double> = knob ? 50...1500 : 20...1000
        let fastRange: ClosedRange<Double> = knob ? 10...120 : 20...400
        let step: Double = knob ? 1 : 5
        let rule = knob
            ? "Only a short, quick spin glides; spinning fast for longer than \"Max spin length\" is continuous scrolling: boost only, and it stops when you stop. The faster the spin, the longer the glide: from \"Shortest glide\" just over the bar to \"Longest glide\" at \"Longest glide at\". Turn one click the other way to stop a glide."
            : "Only a short, quick flick glides; scrolling fast for longer than \"Max flick length\" is continuous scrolling: boost only, and it stops when you stop. The faster the flick, the longer the glide: from \"Shortest glide\" just over the bar to \"Longest glide\" at \"Longest glide at\". Scroll one click the other way to stop a glide."
        return Section {
            Toggle(isOn: p.glideEnabled) {
                InfoLabel(L.t(knob ? "Keep scrolling briefly after a fast spin" : "Keep scrolling briefly after a fast flick"), L.t(rule))
            }
            Group {
                SliderRow(L.t(knob ? "Spin needed" : "Flick needed"), stepped(p.glideStart, step), needRange, cps(v.glideStart),
                          tip: L.t("How fast a flick (or spin) must be to glide."))
                SliderRow(L.t("Clicks needed"), stepped(p.glideMinClicks, 1), 2...12, L.f("{0} clicks", String(v.glideMinClicks)),
                          tip: L.t("How many quick clicks in a row a flick needs to glide."))
                SliderRow(L.t(knob ? "Max spin length" : "Max flick length"), stepped(p.glideMaxMs, 10), lengthRange,
                          L.f("{0} ms", String(v.glideMaxMs)),
                          tip: L.t("Fast scrolling that lasts longer than this is continuous scrolling: boost only, no glide."))
                SliderRow(L.t("Shortest glide"), stepped(p.glideMs, 0.05, scale: 1000), 0.1...3, secs(v.glideMs),
                          tip: L.t("Glide time for a flick that is just fast enough to glide."))
                SliderRow(L.t("Longest glide"), stepped(p.glideLongMs, 0.05, scale: 1000), 0.1...6, secs(v.glideLongMs),
                          tip: L.t("Glide time for your fastest flicks."))
                SliderRow(L.t("Longest glide at"), stepped(p.glideFastSpeed, step), fastRange, cps(v.glideFastSpeed),
                          tip: L.t("Flick speed that gets the longest glide. Slower flicks glide for less time."))
                    .disabled(v.glideLongMs <= v.glideMs)
                SliderRow(L.t("Glide speed"), stepped(p.glideStrength, 5), 10...150, String(v.glideStrength) + "%",
                          tip: L.t("How fast a glide starts, compared with how fast the page was moving when you let go."))
            }
            .disabled(!v.glideEnabled)
        } header: {
            Text(L.t("Glide"))
        }
    }

    private func cps(_ v: Double) -> String { L.f("{0} clicks/s", fmt(v, 0)) }
    private func secs(_ ms: Int) -> String { L.f("{0} s", fmt(Double(ms) / 1000, 2)) }
}

/// A slider with its name on the left and its value on the right; hovering the row explains the setting.
struct SliderRow: View {
    let title: String
    let value: Binding<Double>
    let range: ClosedRange<Double>
    let text: String
    let tip: String

    init(_ title: String, _ value: Binding<Double>, _ range: ClosedRange<Double>, _ text: String, tip: String) {
        self.title = title
        self.value = value
        self.range = range
        self.text = text
        self.tip = tip
    }

    var body: some View {
        HStack(spacing: 10) {
            Text(title).frame(width: 150, alignment: .leading)
            Slider(value: value, in: range)
            Text(text).monospacedDigit().frame(width: 96, alignment: .trailing)
        }
        .help(tip)
    }
}

/// Slider bindings that snap to a step (and, for Int fields, convert units such as ms <-> s).
func stepped(_ b: Binding<Double>, _ step: Double) -> Binding<Double> {
    Binding(get: { b.wrappedValue }, set: { b.wrappedValue = ($0 / step).rounded() * step })
}

func stepped(_ b: Binding<Int>, _ step: Double, scale: Double = 1) -> Binding<Double> {
    Binding(get: { Double(b.wrappedValue) / scale },
            set: { b.wrappedValue = Int((($0 / step).rounded() * step * scale).rounded()) })
}

// MARK: - Profiles tab

struct ProfilesTab: View {
    @ObservedObject var model: AppModel
    @State private var selected: String?

    var body: some View {
        let active = model.applied.activeProfile
        VStack(alignment: .leading, spacing: 10) {
            HStack(spacing: 6) {
                Text(model.profileSummary()).bold()
                InfoTip(L.t("A profile saves your mouse (and knob) settings under a name, so you can switch between them, for example \"Work\" and \"Gaming\". Switch here or from the menu-bar menu. Language, start at login and the other General options are not part of a profile. Profiles are optional: your applied settings are always kept."))
            }
            List(model.profileNames, id: \.self, selection: $selected) { name in
                HStack {
                    Text(name)
                    if name == active { Text(L.t("(active)")).foregroundStyle(.secondary) }
                }
            }
            .frame(minHeight: 180)
            .overlay {
                if model.profileNames.isEmpty { Text(L.t("No saved profiles yet.")).foregroundStyle(.secondary) }
            }
            HStack {
                Button(L.t("Load")) { if let n = selected { model.loadProfile(n) } }
                    .disabled(selected == nil)
                Button(L.t("Rename…")) { if let n = selected, let renamed = model.renameProfile(n) { selected = renamed } }
                    .disabled(selected == nil)
                Button(L.t("Delete")) { if let n = selected, model.deleteProfile(n) { selected = nil } }
                    .disabled(selected == nil)
                    .help(L.t("Moves the profile to the Trash."))
                Spacer()
                Button(L.t("Export…")) { model.exportProfile(selected) }
            }
            HStack {
                Button(L.t("Save current as…")) { if let n = model.saveCurrentAs() { selected = n } }
                Button(active.isEmpty ? L.t("Update") : L.f("Update “{0}”", active)) { model.updateActiveProfile() }
                    .disabled(active.isEmpty || !model.activeModified)
                    .help(L.t("Replace the active profile with your current settings."))
                Spacer()
                Button(L.t("Import…")) { model.importProfiles() }
                    .help(L.t("Add a profile file, for example one exported on another computer or in SilkyScroll for Windows."))
                Button(L.t("Show in Finder")) { model.revealProfile(selected) }
                    .help(L.t("A profile holds the Mouse and Knob settings. Profile files are plain text (key=value) and work in SilkyScroll on both Windows and macOS."))
            }
        }
        .padding(16)
        .onAppear {
            model.refreshProfiles()
            let name = model.applied.activeProfile
            if !name.isEmpty { selected = name }
        }
    }
}

// MARK: - General tab

struct GeneralTab: View {
    @ObservedObject var model: AppModel
    @State private var showUninstall = false

    private var version: String {
        Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "dev"
    }

    var body: some View {
        Form {
            Section {
                Toggle(L.t("SilkyScroll is on"), isOn: $model.settings.enabled)
                Picker(L.t("Language"), selection: $model.settings.language) {
                    Text(L.t("Same as macOS")).tag("auto")
                    Text(verbatim: "English").tag("en")
                    Text(verbatim: "中文").tag("zh")
                }
                Toggle(isOn: $model.settings.knobProfile) {
                    InfoLabel(L.t("Use a separate profile for the keypad knob"),
                              L.t("For the 514C:8850 macro keypad. When on, SilkyScroll watches that keypad's USB reports to tell its knob from the mouse wheel, and the Knob tab appears. When off, SilkyScroll does not open the keypad at all."))
                }
            }
            Section {
                Toggle(isOn: Binding(get: { model.loginShown }, set: { model.setLoginDraft($0) })) {
                    InfoLabel(L.t("Start at login"), L.t("Starts in the menu bar, without opening this window. Off unless you turn it on."))
                }
                if model.loginNeedsApproval {
                    HStack {
                        Text(L.t("macOS is waiting for your approval in System Settings > General > Login Items."))
                            .font(.caption)
                            .fixedSize(horizontal: false, vertical: true)
                        Button(L.t("Open Login Items…")) { SMAppService.openSystemSettingsLoginItems() }
                    }
                }
            } header: {
                Text(L.t("Startup"))
            }
            Section {
                Toggle(isOn: $model.settings.pauseInFullscreen) {
                    InfoLabel(L.t("Pause during full-screen games"),
                              L.t("While a game or another full-screen app is in front, SilkyScroll steps aside completely, so games get your mouse untouched. It resumes when you switch away."))
                }
                HStack {
                    TextField(L.t("Also pause for"), text: $model.settings.pauseApps, prompt: Text(L.t("e.g. Steam, Minecraft")))
                    InfoTip(L.t("App names, comma separated. While one of them is in front, SilkyScroll steps aside."))
                }
                if !model.pauseReason.isEmpty {
                    Text(L.f("Paused: {0}", model.pauseReason))
                        .font(.caption)
                        .foregroundStyle(.secondary)
                }
            } header: {
                Text(L.t("While gaming"))
            }
            Section {
                HStack {
                    TextField(L.t("Whole-notch apps"), text: $model.settings.classicApps, prompt: Text(L.t("e.g. Terminal")))
                    InfoTip(L.t("For apps that jump too far with smooth steps: they get whole lines instead. App names, comma separated."))
                }
            } header: {
                Text(L.t("Other"))
            }
            Section {
                Text(model.tapActive
                     ? L.t("Accessibility: allowed.")
                     : L.t("Accessibility: not allowed yet. SilkyScroll cannot smooth scrolling until you allow it."))
                if !model.tapActive {
                    Button(L.t("Open Accessibility settings…")) { model.requestAccessibility() }
                }
            } header: {
                Text(L.t("Permissions"))
            }
            Section {
                PathRow(model: model, title: L.t("App"), url: Bundle.main.bundleURL)
                PathRow(model: model, title: L.t("Settings file"), url: Store.settingsFile)
                PathRow(model: model, title: L.t("Profiles folder"), url: Store.profilesDir)
                DisclosureGroup(L.t("How to uninstall"), isExpanded: $showUninstall) {
                    Text(L.t("1. If you turned on “Start at login”, turn it off above.\n2. Quit SilkyScroll from its menu-bar menu.\n3. Move SilkyScroll.app to the Trash.\n4. Optional: delete the folder ~/Library/Application Support/SilkyScroll (settings and profiles).\n5. Optional: remove SilkyScroll from System Settings > Privacy & Security > Accessibility (and Input Monitoring, if it is listed there)."))
                        .fixedSize(horizontal: false, vertical: true)
                }
                Text(L.f("SilkyScroll makes no network connections, collects nothing and has no telemetry. Version {0}.", version))
                    .font(.caption)
                    .foregroundStyle(.secondary)
            } header: {
                Text(L.t("Where things are"))
            }
        }
        .formStyle(.grouped)
        .onAppear {
            model.refreshLogin()
            model.poll()
        }
    }
}

struct PathRow: View {
    let model: AppModel
    let title: String
    let url: URL

    var body: some View {
        HStack(alignment: .center) {
            VStack(alignment: .leading, spacing: 2) {
                Text(title)
                Text((url.path as NSString).abbreviatingWithTildeInPath)
                    .font(.caption)
                    .foregroundStyle(.secondary)
                    .textSelection(.enabled)
            }
            Spacer()
            Button(L.t("Show in Finder")) { model.reveal(url) }
        }
    }
}
