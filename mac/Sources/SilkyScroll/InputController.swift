import Foundation
import CoreGraphics
import IOKit.hid

/// Owns the scroll-wheel event tap and, only when the knob profile is on, the keypad watcher.
/// Both run on a thread of their own, so a busy settings window never delays scrolling.
final class InputController {
    private struct Config {
        var on = false
        var catchWheel = false
        var knob = false
        var keepOriginal = false
    }

    // The 514C:8850 macro keypad. Its knob sends wheel reports through the keypad's mouse interface.
    private static let keypadMatch: [String: Any] = [
        "VendorID": 0x514C, "ProductID": 0x8850, "DeviceUsagePage": 1, "DeviceUsage": 2,
    ]

    private let engine: ScrollEngine
    private let lock = NSLock()
    private var config = Config()          // guarded by lock
    private var tapRunning = false         // guarded by lock
    private var hidResult: IOReturn = 0    // guarded by lock
    private var runLoop: CFRunLoop?
    private var tap: CFMachPort?           // input thread only
    private var tapSource: CFRunLoopSource?
    private var hid: IOHIDManager?

    init(engine: ScrollEngine) { self.engine = engine }

    var tapActive: Bool { lock.lock(); defer { lock.unlock() }; return tapRunning }
    /// The result of opening the keypad (0 = fine or not opened).
    var hidError: IOReturn { lock.lock(); defer { lock.unlock() }; return hidResult }

    func start() {
        let ready = DispatchSemaphore(value: 0)
        let thread = Thread { [unowned self] in
            self.runLoop = CFRunLoopGetCurrent()
            RunLoop.current.add(NSMachPort(), forMode: .default)   // keeps the run loop alive
            ready.signal()
            CFRunLoopRun()
        }
        thread.name = "SilkyScroll input"
        thread.qualityOfService = .userInteractive
        thread.start()
        ready.wait()
    }

    private func onThread(wait: Bool = false, _ block: @escaping () -> Void) {
        guard let rl = runLoop else { return }
        let done = DispatchSemaphore(value: 0)
        CFRunLoopPerformBlock(rl, CFRunLoopMode.defaultMode.rawValue) {
            block()
            done.signal()
        }
        CFRunLoopWakeUp(rl)
        if wait { _ = done.wait(timeout: .now() + 2) }
    }

    func update(_ s: AppSettings) {
        var c = Config()
        c.on = s.enabled
        c.catchWheel = s.catchWheel
        c.knob = s.knobProfile
        // With two profiles, a click of a device that is not smoothed is held until it is known, then sent on.
        c.keepOriginal = s.knobProfile && s.mouse.enabled != s.knob.enabled
        lock.lock(); config = c; lock.unlock()
        onThread {
            if let tap = self.tap { CGEvent.tapEnable(tap: tap, enable: c.on && c.catchWheel) }
            self.watchKeypad(c.on && c.knob)
        }
    }

    // MARK: event tap

    /// Creates the event tap (needs the Accessibility permission). Returns whether it runs.
    @discardableResult
    func installTap() -> Bool {
        onThread(wait: true) { self.createTap() }
        return tapActive
    }

    func removeTap() {
        onThread(wait: true) {
            guard let port = self.tap else { return }
            CGEvent.tapEnable(tap: port, enable: false)
            if let src = self.tapSource { CFRunLoopRemoveSource(CFRunLoopGetCurrent(), src, .commonModes) }
            CFMachPortInvalidate(port)
            self.tap = nil
            self.tapSource = nil
            self.lock.lock(); self.tapRunning = false; self.lock.unlock()
        }
    }

    private func createTap() {
        guard tap == nil else { return }
        let mask = CGEventMask(1) << CGEventMask(CGEventType.scrollWheel.rawValue)
        guard let port = CGEvent.tapCreate(
            tap: .cgSessionEventTap,
            place: .headInsertEventTap,
            options: .defaultTap,
            eventsOfInterest: mask,
            callback: { _, type, event, info in
                guard let info = info else { return Unmanaged.passUnretained(event) }
                return Unmanaged<InputController>.fromOpaque(info).takeUnretainedValue().handle(type, event)
            },
            userInfo: Unmanaged.passUnretained(self).toOpaque()
        ) else { return }
        let src = CFMachPortCreateRunLoopSource(kCFAllocatorDefault, port, 0)
        CFRunLoopAddSource(CFRunLoopGetCurrent(), src, .commonModes)
        tap = port
        tapSource = src
        lock.lock()
        let c = config
        tapRunning = true
        lock.unlock()
        CGEvent.tapEnable(tap: port, enable: c.on && c.catchWheel)
    }

    /// Called for every scroll-wheel event. Returns nil to swallow it.
    private func handle(_ type: CGEventType, _ event: CGEvent) -> Unmanaged<CGEvent>? {
        let pass = Unmanaged.passUnretained(event)
        lock.lock()
        let c = config
        lock.unlock()

        if type == .tapDisabledByTimeout || type == .tapDisabledByUserInput {
            if let tap = tap, c.on && c.catchWheel { CGEvent.tapEnable(tap: tap, enable: true) }
            return pass
        }
        guard type == .scrollWheel, c.on, c.catchWheel,
              event.getIntegerValueField(.eventSourceUserData) != ScrollEngine.tag,    // one of ours
              event.getIntegerValueField(.scrollWheelEventIsContinuous) == 0,          // trackpad, Magic Mouse
              event.getIntegerValueField(.scrollWheelEventScrollPhase) == 0,
              event.getIntegerValueField(.scrollWheelEventMomentumPhase) == 0
        else { return pass }

        // Command, Option or Control + wheel (zoom and similar shortcuts) are left exactly as they are.
        let flags = event.flags
        if flags.contains(.maskCommand) || flags.contains(.maskAlternate) || flags.contains(.maskControl) { return pass }

        // macOS already turns Shift + wheel into a sideways scroll (axis 2); keep whichever axis it chose.
        var horizontal = false
        var d = event.getDoubleValueField(.scrollWheelEventFixedPtDeltaAxis1)
        if d == 0 { d = Double(event.getIntegerValueField(.scrollWheelEventDeltaAxis1)) }
        if d == 0 {
            horizontal = true
            d = event.getDoubleValueField(.scrollWheelEventFixedPtDeltaAxis2)
            if d == 0 { d = Double(event.getIntegerValueField(.scrollWheelEventDeltaAxis2)) }
        }
        if d == 0 { return pass }

        // One event is one click: macOS may already have scaled the delta for speed, and SilkyScroll
        // does its own speed boost, so only the direction is used.
        engine.click(ScrollEngine.Click(t: nowMs(), dir: d > 0 ? 1 : -1, horizontal: horizontal,
                                        shift: flags.contains(.maskShift),
                                        original: c.keepOriginal ? event.copy() : nil))
        return nil
    }

    // MARK: keypad

    /// Opens the keypad only while the knob profile is on. Its input reports tell knob clicks from mouse clicks.
    private func watchKeypad(_ on: Bool) {
        if on, hid == nil {
            let m = IOHIDManagerCreate(kCFAllocatorDefault, 0)
            IOHIDManagerSetDeviceMatching(m, Self.keypadMatch as CFDictionary)
            IOHIDManagerRegisterInputValueCallback(m, { context, _, _, _ in
                guard let context = context else { return }
                Unmanaged<InputController>.fromOpaque(context).takeUnretainedValue().engine.noteKnobReport(at: nowMs())
            }, Unmanaged.passUnretained(self).toOpaque())
            IOHIDManagerScheduleWithRunLoop(m, CFRunLoopGetCurrent(), CFRunLoopMode.defaultMode.rawValue)
            let result = IOHIDManagerOpen(m, 0)
            lock.lock(); hidResult = result; lock.unlock()
            hid = m
        } else if !on, let m = hid {
            IOHIDManagerUnscheduleFromRunLoop(m, CFRunLoopGetCurrent(), CFRunLoopMode.defaultMode.rawValue)
            _ = IOHIDManagerClose(m, 0)
            hid = nil
            lock.lock(); hidResult = 0; lock.unlock()
        }
    }
}
