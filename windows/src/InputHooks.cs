using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace SilkyScroll
{
    // Input on its own thread, so a busy settings window never delays your typing or scrolling.
    // - Mouse hook: catches physical wheel notches and replaces them with smooth scrolling.
    // - Keyboard hook: only for a knob recorded as sending two keys; it takes those two keys and nothing else.
    // - Raw input: tells which device a wheel notch came from (a knob recorded as its own wheel device), and is
    //   used while recording a knob. It only runs while needed.
    internal sealed class InputHooks : IDisposable
    {
        const uint MsgReconfigure = Native.WM_APP + 1;
        const uint MsgRecord = Native.WM_APP + 2;

        readonly ScrollEngine engine;
        readonly Thread thread;
        readonly ManualResetEvent ready = new ManualResetEvent(false);
        readonly Native.LowLevelProc mouseProc, keyProc; // kept in fields so the garbage collector cannot free them
        uint threadId;
        IntPtr mouseHook = IntPtr.Zero, keyHook = IntPtr.Zero;

        // The recorded knob (copied from the settings when they change).
        volatile string knobDevice = "";      // "VID_xxxx&PID_xxxx" of a knob that sends wheel notches
        volatile int knobUpKey, knobDownKey;  // virtual-key codes of a knob that sends keys

        NativeWindow rawWindow;
        bool rawMouse, rawKeyboard;
        readonly Dictionary<IntPtr, string> deviceIds = new Dictionary<IntPtr, string>();
        static readonly uint RawHeaderSize = (uint)Marshal.SizeOf(typeof(Native.RAWINPUTHEADER));
        readonly byte[] rawBuffer = new byte[128];
        public volatile int KnobReports; // for the self-check in the settings window

        public volatile string LastError = "";
        public bool MouseHookActive { get { return mouseHook != IntPtr.Zero; } }
        public bool KeyHookActive { get { return keyHook != IntPtr.Zero; } }

        public InputHooks(ScrollEngine engine)
        {
            this.engine = engine;
            mouseProc = OnMouse;
            keyProc = OnKey;
            thread = new Thread(Run);
            thread.IsBackground = true;
            thread.Name = "SilkyScroll hooks";
            thread.Priority = ThreadPriority.Highest;
            thread.Start();
            ready.WaitOne(3000);
        }

        // Call after changing settings: installs or removes hooks to match.
        public void Reconfigure()
        {
            Native.PostThreadMessage(threadId, MsgReconfigure, IntPtr.Zero, IntPtr.Zero);
        }

        void Run()
        {
            threadId = Native.GetCurrentThreadId();
            Native.MSG msg;
            Native.PeekMessage(out msg, IntPtr.Zero, 0, 0, 0); // create this thread's message queue
            try
            {
                CreateParams cp = new CreateParams();
                cp.Parent = new IntPtr(-3); // HWND_MESSAGE: an invisible, message-only window
                rawWindow = new NativeWindow();
                rawWindow.CreateHandle(cp);
            }
            catch { rawWindow = null; }
            Apply();
            ready.Set();
            while (Native.GetMessage(out msg, IntPtr.Zero, 0, 0) > 0)
            {
                if (msg.message == MsgReconfigure) { Apply(); continue; }
                if (msg.message == MsgRecord)
                {
                    // Recording a knob: listen to every mouse and keyboard device for a moment.
                    SetRaw(msg.wParam != IntPtr.Zero, msg.wParam != IntPtr.Zero);
                    continue;
                }
                if (msg.message == Native.WM_INPUT) OnRawInput(msg.lParam);
                else if (msg.message == Native.WM_TIMER && rawMouse && recorder == null && Environment.TickCount - lastWheelTick > RawIdleMs)
                    SetRaw(false, rawKeyboard); // no wheel for a while: stop looking at mouse movement
                Native.TranslateMessage(ref msg);
                Native.DispatchMessage(ref msg);
            }
            if (mouseHook != IntPtr.Zero) Native.UnhookWindowsHookEx(mouseHook);
            if (keyHook != IntPtr.Zero) Native.UnhookWindowsHookEx(keyHook);
            mouseHook = keyHook = IntPtr.Zero;
            SetRaw(false, false);
            if (rawWindow != null) rawWindow.DestroyHandle();
        }

        void Apply()
        {
            Settings s = engine.Settings;
            IntPtr module = Native.GetModuleHandle(null);
            string error = "";

            bool active = s.Enabled && !engine.Paused;

            bool wantMouse = active && s.CatchWheel;
            if (wantMouse && mouseHook == IntPtr.Zero)
            {
                mouseHook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, mouseProc, module, 0);
                if (mouseHook == IntPtr.Zero) error += " Mouse hook failed (error " + Marshal.GetLastWin32Error() + ").";
            }
            else if (!wantMouse && mouseHook != IntPtr.Zero)
            {
                Native.UnhookWindowsHookEx(mouseHook);
                mouseHook = IntPtr.Zero;
            }

            // A knob recorded as two keys: a keyboard hook that only takes those two keys.
            bool knobKeys = active && s.KnobProfile && s.Knob.Enabled && s.KnobInput == "keys" && (s.KnobUpKey != 0 || s.KnobDownKey != 0);
            knobUpKey = s.KnobUpKey;
            knobDownKey = s.KnobDownKey;
            if (knobKeys && keyHook == IntPtr.Zero)
            {
                keyHook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, keyProc, module, 0);
                if (keyHook == IntPtr.Zero) error += " Keyboard hook failed (error " + Marshal.GetLastWin32Error() + ").";
            }
            else if (!knobKeys && keyHook != IntPtr.Zero)
            {
                Native.UnhookWindowsHookEx(keyHook);
                keyHook = IntPtr.Zero;
            }

            // A knob recorded as its own wheel device: the raw-input listener tells its notches from the mouse's.
            // It only runs while the wheel is in use: it starts on the first wheel click (see OnMouse).
            string dev = s.KnobProfile && s.KnobInput == "wheel" ? s.KnobDevice : "";
            knobDevice = dev;
            rawWanted = wantMouse && dev.Length > 0;
            if (!rawWanted && recorder == null) SetRaw(false, false);
            LastError = error.Trim();
        }

        // Raw input delivers every mouse movement, so it is only switched on while the wheel is in use and
        // switched off again RawIdleMs after the last wheel click. A once-a-second timer runs only meanwhile.
        const int RawIdleMs = 3000;
        bool rawWanted;
        int lastWheelTick;
        public bool RawInputActive { get { return rawMouse; } }

        void SetRaw(bool mouse, bool keyboard)
        {
            if (rawWindow == null) return;
            List<Native.RAWINPUTDEVICE> d = new List<Native.RAWINPUTDEVICE>();
            if (mouse != rawMouse) d.Add(Device(2, mouse));
            if (keyboard != rawKeyboard) d.Add(Device(6, keyboard));
            if (d.Count == 0) return;
            if (!Native.RegisterRawInputDevices(d.ToArray(), (uint)d.Count, (uint)Marshal.SizeOf(typeof(Native.RAWINPUTDEVICE)))) return;
            rawMouse = mouse;
            rawKeyboard = keyboard;
            if (rawMouse) Native.SetTimer(rawWindow.Handle, new UIntPtr(1), 1000, IntPtr.Zero);
            else Native.KillTimer(rawWindow.Handle, new UIntPtr(1));
        }

        Native.RAWINPUTDEVICE Device(ushort usage, bool on)
        {
            Native.RAWINPUTDEVICE r = new Native.RAWINPUTDEVICE();
            r.usUsagePage = 1; // generic desktop: 2 = mouse, 6 = keyboard
            r.usUsage = usage;
            r.dwFlags = on ? Native.RIDEV_INPUTSINK : Native.RIDEV_REMOVE;
            r.hwndTarget = on ? rawWindow.Handle : IntPtr.Zero;
            return r;
        }

        void OnRawInput(IntPtr handle)
        {
            uint size = (uint)rawBuffer.Length;
            if (Native.GetRawInputBytes(handle, Native.RID_INPUT, rawBuffer, ref size, RawHeaderSize) <= 0) return;
            uint type = BitConverter.ToUInt32(rawBuffer, 0);
            IntPtr dev = IntPtr.Size == 8 ? new IntPtr(BitConverter.ToInt64(rawBuffer, 8)) : new IntPtr(BitConverter.ToInt32(rawBuffer, 8));
            int data = (int)RawHeaderSize;
            Recorder rec = recorder;
            if (type == Native.RIM_TYPEMOUSE)
            {
                if (rec != null)
                {
                    ushort buttonFlags = BitConverter.ToUInt16(rawBuffer, data + 4);
                    short wheel = BitConverter.ToInt16(rawBuffer, data + 6);
                    if ((buttonFlags & Native.RI_MOUSE_WHEEL) != 0 && wheel != 0) rec(RecordedInput.Wheel(DeviceId(dev), Math.Sign(wheel)));
                    return;
                }
                string knob = knobDevice;
                if (knob.Length > 0 && dev != IntPtr.Zero && DeviceId(dev).Equals(knob, StringComparison.OrdinalIgnoreCase))
                {
                    engine.NoteKnobReport();
                    KnobReports++;
                }
            }
            else if (type == Native.RIM_TYPEKEYBOARD && rec != null)
            {
                ushort flags = BitConverter.ToUInt16(rawBuffer, data + 2);
                ushort vk = BitConverter.ToUInt16(rawBuffer, data + 6);
                if ((flags & Native.RI_KEY_BREAK) == 0 && vk != 0 && vk != 0xFF) rec(RecordedInput.Key(DeviceId(dev), vk));
            }
        }

        // "VID_514C&PID_8850" for a USB device; the device's own name for anything else.
        string DeviceId(IntPtr device)
        {
            if (device == IntPtr.Zero) return "";
            string id;
            if (deviceIds.TryGetValue(device, out id)) return id;
            uint len = 0;
            Native.GetRawInputDeviceInfo(device, Native.RIDI_DEVICENAME, null, ref len);
            StringBuilder sb = new StringBuilder((int)len + 1);
            if (len > 0) Native.GetRawInputDeviceInfo(device, Native.RIDI_DEVICENAME, sb, ref len);
            id = KnobInputs.IdFromDevicePath(sb.ToString());
            if (deviceIds.Count > 64) deviceIds.Clear();
            deviceIds[device] = id;
            return id;
        }

        // ---- recording a knob ----

        public delegate void Recorder(RecordedInput input);
        volatile Recorder recorder;

        // While recording, wheel notches don't scroll (the knob is being turned on purpose), and every wheel notch
        // and key press is reported with the device it came from. Called on the hook thread.
        public void StartRecording(Recorder sink)
        {
            recorder = sink;
            Native.PostThreadMessage(threadId, MsgRecord, new IntPtr(1), IntPtr.Zero);
        }

        public void StopRecording()
        {
            recorder = null;
            Native.PostThreadMessage(threadId, MsgRecord, IntPtr.Zero, IntPtr.Zero);
            Reconfigure();
        }

        static bool Sideways(Settings s)
        {
            return s.ShiftHorizontal && (Native.GetAsyncKeyState(Native.VK_SHIFT) & 0x8000) != 0;
        }

        IntPtr OnMouse(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0 && wParam.ToInt32() == Native.WM_MOUSEWHEEL)
            {
                Native.MSLLHOOKSTRUCT m = (Native.MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.MSLLHOOKSTRUCT));
                if ((m.flags & Native.LLMHF_INJECTED) == 0)
                {
                    if (recorder != null) return new IntPtr(1); // recording: the notch is only listened to
                    short delta = unchecked((short)(m.mouseData >> 16));
                    // Only whole notches. Wheels that already send fine-grained steps are left alone.
                    if (delta != 0 && delta % 120 == 0)
                    {
                        Settings s = engine.Settings;
                        if (s.Enabled && s.CatchWheel && !engine.Paused)
                        {
                            lastWheelTick = Environment.TickCount;
                            // The knob listener only runs while the wheel is in use. Switched on now, it catches
                            // the next clicks; this click's own report may already have gone by.
                            bool unsure = false;
                            if (rawWanted && !rawMouse) { SetRaw(true, rawKeyboard); unsure = true; }
                            bool side = Sideways(s);
                            int notches = Math.Abs(delta / 120);
                            for (int i = 0; i < notches; i++) engine.Click(Math.Sign(delta), side, unsure);
                            return new IntPtr(1);
                        }
                    }
                }
            }
            return Native.CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        }

        // Only the knob's two recorded keys are taken (and turned into scrolling); every other key passes untouched.
        IntPtr OnKey(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0 && recorder == null)
            {
                Native.KBDLLHOOKSTRUCT k = (Native.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.KBDLLHOOKSTRUCT));
                int vk = (int)k.vkCode;
                if ((k.flags & Native.LLKHF_INJECTED) == 0 && vk != 0 && (vk == knobUpKey || vk == knobDownKey))
                {
                    Settings s = engine.Settings;
                    if (s.Enabled && !engine.Paused)
                    {
                        int m = wParam.ToInt32();
                        if (m == Native.WM_KEYDOWN || m == Native.WM_SYSKEYDOWN)
                        {
                            engine.Click(vk == knobUpKey ? 1 : -1, Sideways(s), false, true);
                            engine.NoteKnobSeen();
                        }
                        return new IntPtr(1); // the knob's key down and key up don't reach other apps
                    }
                }
            }
            return Native.CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        }

        public void Dispose()
        {
            Native.PostThreadMessage(threadId, Native.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            thread.Join(1000);
        }
    }
}
