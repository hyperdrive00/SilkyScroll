import AppKit
import SwiftUI

/// Menu-bar app (LSUIElement: no Dock icon). The settings window opens only from the menu,
/// on the very first start, or when the app is opened again while it runs.
@main
@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate, NSMenuDelegate, NSWindowDelegate {
    static func main() {
        let app = NSApplication.shared
        let delegate = AppDelegate()
        app.delegate = delegate
        app.setActivationPolicy(.accessory)
        withExtendedLifetime(delegate) { app.run() }
    }

    private let model = AppModel()
    private var statusItem: NSStatusItem?
    private var window: NSWindow?
    private var calibrationWindow: NSWindow?

    func applicationDidFinishLaunching(_ notification: Notification) {
        buildMainMenu()
        let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
        if let button = item.button {
            let image = NSImage(systemSymbolName: "computermouse", accessibilityDescription: "SilkyScroll")
                ?? NSImage(systemSymbolName: "scroll", accessibilityDescription: "SilkyScroll")
            image?.isTemplate = true
            button.image = image
            if image == nil { button.title = "SilkyScroll" }
            button.toolTip = "SilkyScroll"
        }
        let menu = NSMenu()
        menu.delegate = self
        item.menu = menu
        statusItem = item
        NotificationCenter.default.addObserver(self, selector: #selector(refresh), name: AppModel.changed, object: nil)
        model.onOpenCalibration = { [weak self] knob in
            Task { @MainActor in self?.showCalibration(knob: knob) }
        }
        model.start()
        refresh()
        if model.firstRun { showSettings() }
    }

    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        showSettings()
        return true
    }

    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        model.resolvePending(L.t("Apply your changes before quitting?")) ? .terminateNow : .terminateCancel
    }

    func applicationWillTerminate(_ notification: Notification) {
        model.saveNow()
    }

    @objc private func refresh() {
        statusItem?.button?.appearsDisabled = !(model.applied.enabled && model.tapActive)
        window?.title = L.t("SilkyScroll – smooth scrolling")
    }

    // MARK: menu

    func menuNeedsUpdate(_ menu: NSMenu) {
        model.refreshProfiles()
        model.refreshLogin()
        menu.removeAllItems()

        let status = NSMenuItem(title: model.statusLine(), action: nil, keyEquivalent: "")
        status.isEnabled = false
        menu.addItem(status)
        if let line = model.profileLine() {
            let p = NSMenuItem(title: line, action: nil, keyEquivalent: "")
            p.isEnabled = false
            menu.addItem(p)
        }
        menu.addItem(.separator())
        menu.addItem(item(L.t("Settings…"), #selector(openSettings), key: ","))
        let on = item(L.t("SilkyScroll on"), #selector(toggleOn))
        on.state = model.applied.enabled ? .on : .off
        menu.addItem(on)

        let profiles = NSMenu()
        for name in model.profileNames {
            let p = item(name, #selector(pickProfile(_:)))
            p.representedObject = name
            p.state = name == model.applied.activeProfile ? .on : .off
            profiles.addItem(p)
        }
        if model.profileNames.isEmpty {
            let none = NSMenuItem(title: L.t("No saved profiles"), action: nil, keyEquivalent: "")
            none.isEnabled = false
            profiles.addItem(none)
        }
        profiles.addItem(.separator())
        profiles.addItem(item(L.t("Manage profiles…"), #selector(manageProfiles)))
        let profileItem = NSMenuItem(title: L.t("Profile"), action: nil, keyEquivalent: "")
        profileItem.submenu = profiles
        menu.addItem(profileItem)

        let login = item(L.t("Start at login"), #selector(toggleLogin))
        login.state = model.loginEnabled ? .on : .off
        menu.addItem(login)
        menu.addItem(.separator())
        menu.addItem(item(L.t("Quit SilkyScroll"), #selector(quit), key: "q"))
    }

    private func item(_ title: String, _ action: Selector, key: String = "") -> NSMenuItem {
        let i = NSMenuItem(title: title, action: action, keyEquivalent: key)
        i.target = self
        return i
    }

    @objc private func openSettings() { showSettings() }
    @objc private func toggleOn() { model.changeApplied { $0.enabled.toggle() } }
    @objc private func toggleLogin() { model.setLogin(!model.loginEnabled) }
    @objc private func quit() { NSApp.terminate(nil) }

    @objc private func pickProfile(_ sender: NSMenuItem) {
        if let name = sender.representedObject as? String { model.loadProfile(name) }
    }

    @objc private func manageProfiles() {
        model.tab = 2
        showSettings()
    }

    // MARK: settings window

    private func showSettings() {
        if window == nil {
            let host = NSHostingController(rootView: SettingsView(model: model))
            let w = NSWindow(contentViewController: host)
            w.styleMask = [.titled, .closable, .miniaturizable, .resizable]
            w.isReleasedWhenClosed = false
            w.isRestorable = false
            w.setContentSize(NSSize(width: 660, height: 760))
            w.center()
            w.delegate = self
            window = w
        }
        model.poll()
        model.refreshLogin()
        model.refreshProfiles()
        refresh()
        NSApp.activate(ignoringOtherApps: true)
        window?.makeKeyAndOrderFront(nil)
    }

    /// Edits are used only while the settings window is in front (see AppModel).
    func windowDidBecomeKey(_ notification: Notification) {
        if (notification.object as? NSWindow) === window { model.windowKey = true }
    }

    func windowDidResignKey(_ notification: Notification) {
        if (notification.object as? NSWindow) === window { model.windowKey = false }
    }

    /// Unapplied edits: apply, discard, or keep the window open.
    func windowShouldClose(_ sender: NSWindow) -> Bool {
        guard sender === window else { return true }
        return model.resolvePending(L.t("Apply your changes before closing?"))
    }

    /// Windows exist only while they are open; closing one frees its views (and their live timers).
    func windowWillClose(_ notification: Notification) {
        let closing = notification.object as? NSWindow
        if closing === calibrationWindow {
            perform(#selector(dropCalibrationWindow), with: nil, afterDelay: 0)
            return
        }
        model.windowKey = false
        perform(#selector(dropWindow), with: nil, afterDelay: 0)
    }

    @objc private func dropCalibrationWindow() { calibrationWindow = nil }

    // MARK: calibration window

    private func showCalibration(knob: Bool) {
        if let w = calibrationWindow {
            NSApp.activate(ignoringOtherApps: true)
            w.makeKeyAndOrderFront(nil)
            return
        }
        let view = CalibrationView(model: model, knob: knob, onClose: { [weak self] in
            Task { @MainActor in self?.calibrationWindow?.close() }
        })
        let w = NSWindow(contentViewController: NSHostingController(rootView: view))
        w.styleMask = [.titled, .closable, .miniaturizable, .resizable]
        w.isReleasedWhenClosed = false
        w.isRestorable = false
        w.title = L.t(knob ? "Calibrate the knob" : "Calibrate the mouse wheel")
        w.setContentSize(NSSize(width: 760, height: 620))
        w.center()
        w.delegate = self
        calibrationWindow = w
        NSApp.activate(ignoringOtherApps: true)
        w.makeKeyAndOrderFront(nil)
    }

    @objc private func dropWindow() { window = nil }

    /// A hidden main menu, so Copy, Paste, Select All and Close Window work with the keyboard.
    private func buildMainMenu() {
        let main = NSMenu()
        let appItem = NSMenuItem()
        let appMenu = NSMenu()
        appMenu.addItem(withTitle: L.t("Quit SilkyScroll"), action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")
        appItem.submenu = appMenu
        main.addItem(appItem)

        let editItem = NSMenuItem()
        let edit = NSMenu(title: "Edit")
        edit.addItem(withTitle: "Undo", action: Selector(("undo:")), keyEquivalent: "z")
        edit.addItem(withTitle: "Cut", action: #selector(NSText.cut(_:)), keyEquivalent: "x")
        edit.addItem(withTitle: "Copy", action: #selector(NSText.copy(_:)), keyEquivalent: "c")
        edit.addItem(withTitle: "Paste", action: #selector(NSText.paste(_:)), keyEquivalent: "v")
        edit.addItem(withTitle: "Select All", action: #selector(NSText.selectAll(_:)), keyEquivalent: "a")
        editItem.submenu = edit
        main.addItem(editItem)

        let windowItem = NSMenuItem()
        let windowMenu = NSMenu(title: "Window")
        windowMenu.addItem(withTitle: "Close", action: #selector(NSWindow.performClose(_:)), keyEquivalent: "w")
        windowItem.submenu = windowMenu
        main.addItem(windowItem)
        NSApp.mainMenu = main
    }
}
