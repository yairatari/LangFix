using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Media;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("LangFix")]

static class Program
{
    // Word converts the last word, Line the whole line. Without a line key of its own, Line is Shift + the word key.
    class Hotkey
    {
        public string Id, Word, Line; public uint Vk, Scan, LineScan; public bool Ctrl, Alt;
        public string Both { get { return Ltr(Word + " / " + Line); } }
    }
    static readonly Hotkey[] Hotkeys = {
        new Hotkey { Id = "AltQW", Word = "Alt + Q", Line = "Alt + W", Scan = 0x10, LineScan = 0x11, Alt = true },
        new Hotkey { Id = "F8", Word = "F8", Line = "Shift + F8", Vk = 0x77 },
        new Hotkey { Id = "F9", Word = "F9", Line = "Shift + F9", Vk = 0x78 },
        new Hotkey { Id = "Pause", Word = "Pause", Line = "Shift + Pause", Vk = 0x13 },
        new Hotkey { Id = "CtrlTilde", Word = "Ctrl + ~", Line = "Ctrl + Shift + ~", Scan = 0x29, Ctrl = true },
    };
    static string Ltr(string t) { return "\u202A" + t + "\u202C"; } // keeps "Ctrl + ~" in order inside Hebrew text
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", AppName = "LangFix";
    static readonly string SettingsFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.txt");

    static Hotkey hotkey = Hotkeys[0];
    static Converter converter;
    static readonly WordBuffer buffer = new WordBuffer(); // guarded by lock(buffer)
    static IntPtr bufferWindow;
    static IntPtr keyHook, mouseHook;
    static readonly Native.HookProc keyProc = OnKey, mouseProc = OnMouse; // kept alive for the hooks
    static uint heldKey; // scan code of the hotkey that is down now
    static readonly bool[] releasedByUs = new bool[256]; // modifiers the user still holds but we have let go
    static bool lastWasLine; // what the last conversion covered; used only by the worker
    static int busy;
    static int pending; // a hotkey press that arrived during a conversion: 0 none, 1 word, 2 line
    static NotifyIcon tray;

    [STAThread]
    static void Main()
    {
        bool first;
        using (new Mutex(true, "LangFix.SingleInstance", out first))
        {
            if (!first) return;
            Application.EnableVisualStyles();
            converter = Native.BuildConverter();
            if (converter == null)
            {
                MessageBox.Show("לא נמצאו במחשב שתי פריסות מקלדת, עברית ואנגלית.", AppName, MessageBoxButtons.OK,
                    MessageBoxIcon.Warning, MessageBoxDefaultButton.Button1, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
                return;
            }
            try { string id = File.ReadAllText(SettingsFile).Trim(); hotkey = Array.Find(Hotkeys, h => h.Id == id) ?? hotkey; }
            catch (IOException) { }
            if (StartsWithWindows()) SetStartWithWindows(true); // follows the program if its folder moved
            BuildTray();
            SetEnabled(true);
            new Thread(() => InPasswordField()) { IsBackground = true }.Start(); // the first check loads a library; get it over with
            tray.ShowBalloonTip(5000, "\u200Fממיר השפה פועל", "\u200F" + Ltr(hotkey.Word) + " ממיר את המילה האחרונה.\n\u200F" + Ltr(hotkey.Line) + " ממיר את כל השורה.", ToolTipIcon.None);
            Application.Run();
            SetEnabled(false);
            tray.Visible = false;
        }
    }

    // ---- tray ----

    static void BuildTray()
    {
        var menu = new ContextMenuStrip { RightToLeft = RightToLeft.Yes };
        var on = new ToolStripMenuItem("פועל") { Checked = true };
        on.Click += delegate { on.Checked = !on.Checked; SetEnabled(on.Checked); };
        var keys = new ToolStripMenuItem("קיצור המקשים");
        foreach (Hotkey h in Hotkeys)
        {
            Hotkey hk = h;
            var item = new ToolStripMenuItem(h.Both) { Checked = h == hotkey };
            item.Click += delegate
            {
                hotkey = hk;
                foreach (ToolStripMenuItem i in keys.DropDownItems) i.Checked = i == item;
                SetTip();
                try { File.WriteAllText(SettingsFile, hk.Id); } catch (Exception) { SystemSounds.Beep.Play(); }
            };
            keys.DropDownItems.Add(item);
        }
        var start = new ToolStripMenuItem("הפעלה עם Windows") { Checked = StartsWithWindows() };
        start.Click += delegate { start.Checked = !start.Checked; SetStartWithWindows(start.Checked); };
        var quit = new ToolStripMenuItem("יציאה");
        quit.Click += delegate { Application.Exit(); };
        menu.Items.AddRange(new ToolStripItem[] { on, keys, start, new ToolStripSeparator(), quit });
        tray = new NotifyIcon { ContextMenuStrip = menu, Visible = true };
        // Windows opens the menu on right click only; do the same on left click.
        var show = typeof(NotifyIcon).GetMethod("ShowContextMenu", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        tray.MouseUp += (o, e) => { if (e.Button == MouseButtons.Left && show != null) show.Invoke(tray, null); };
    }

    static void SetTip() { tray.Text = keyHook == IntPtr.Zero ? "ממיר השפה כבוי" : "מילה: " + Ltr(hotkey.Word) + "\n\u200Fשורה: " + Ltr(hotkey.Line); }

    static Icon MakeIcon(bool on)
    {
        using (var bmp = new Bitmap(32, 32))
        using (var g = Graphics.FromImage(bmp))
        using (var font = new Font("Segoe UI", 15, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var back = new SolidBrush(on ? Color.FromArgb(25, 95, 170) : Color.Gray))
        {
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            g.FillRectangle(back, 0, 2, 32, 28);
            g.DrawString("A", font, Brushes.White, 0, 5);
            g.DrawString("א", font, Brushes.White, 14, 5);
            return Icon.FromHandle(bmp.GetHicon());
        }
    }

    static bool StartsWithWindows() { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue(AppName) != null; }
    static void SetStartWithWindows(bool on)
    {
        using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            if (on) k.SetValue(AppName, "\"" + Application.ExecutablePath + "\""); else k.DeleteValue(AppName, false);
    }

    // Off means the hooks are removed, not just ignored.
    static void SetEnabled(bool on)
    {
        if (keyHook != IntPtr.Zero) { Native.UnhookWindowsHookEx(keyHook); Native.UnhookWindowsHookEx(mouseHook); keyHook = mouseHook = IntPtr.Zero; }
        lock (buffer) buffer.Clear();
        if (on)
        {
            IntPtr mod = Native.GetModuleHandle(null);
            keyHook = Native.SetWindowsHookEx(13, keyProc, mod, 0);
            mouseHook = Native.SetWindowsHookEx(14, mouseProc, mod, 0);
        }
        tray.Icon = MakeIcon(on);
        SetTip();
    }

    // ---- input ----

    static IntPtr OnMouse(int code, IntPtr w, IntPtr l)
    {
        int m = (int)w; // any button press may move the caret
        if (code >= 0 && (m == 0x201 || m == 0x204 || m == 0x207)) lock (buffer) buffer.Clear();
        return Native.CallNextHookEx(mouseHook, code, w, l);
    }

    static IntPtr OnKey(int code, IntPtr w, IntPtr l)
    {
        if (code >= 0)
        {
            var k = (Native.KBD)Marshal.PtrToStructure(l, typeof(Native.KBD));
            if (k.extra != Native.Mark && Handle(k, (k.flags & 0x80) == 0)) return new IntPtr(1);
        }
        return Native.CallNextHookEx(keyHook, code, w, l);
    }

    // Returns true to swallow the key (only the hotkey itself).
    static bool Handle(Native.KBD k, bool down)
    {
        bool ctrl = Native.Down(0x11), alt = Native.Down(0x12), shift = Native.Down(0x10);
        bool win = Native.Down(0x5B) || Native.Down(0x5C);
        if (k.vk < 256) releasedByUs[k.vk] = false;
        if (heldKey != 0 && k.scan == heldKey) { if (!down) heldKey = 0; return true; } // auto-repeat and release
        if (!down) return false;

        int kind = HotkeyKind(k); // 0 none, 1 word, 2 line
        if (kind != 0)
        {
            heldKey = k.scan;
            // An unused key in between, or Windows would see a lone Alt (opens the menu bar) or Ctrl+Shift (flips the text direction).
            Press(0xE8, 0, 0); Press(0xE8, 0, 2);
            if (Interlocked.Exchange(ref busy, 1) == 0)
            {
                ReleaseModifiers();
                var t = new Thread(() => Work(kind)) { IsBackground = true };
                t.SetApartmentState(ApartmentState.STA); // the clipboard needs it
                t.Start();
            }
            else pending = kind;
            return true;
        }
        Track(k, ctrl, alt, shift, win);
        return false;
    }

    static int HotkeyKind(Native.KBD k)
    {
        bool shift = Held(0xA0) || Held(0xA1), ctrl = Held(0xA2) || Held(0xA3), alt = Held(0xA4) || Held(0xA5);
        if (ctrl != hotkey.Ctrl || alt != hotkey.Alt || Held(0x5B) || Held(0x5C)) return 0;
        bool plain = k.vk != 0xE7 && (k.flags & 1) == 0; // by position on the keyboard, whatever the language
        if (hotkey.LineScan != 0 && plain && !shift && k.scan == hotkey.LineScan) return 2;
        if (hotkey.Vk != 0 ? k.vk != hotkey.Vk : !plain || k.scan != hotkey.Scan) return 0;
        if (hotkey.LineScan != 0) return shift ? 0 : 1;
        return shift ? 2 : 1;
    }

    static bool Held(int vk) { return releasedByUs[vk] || Native.Down(vk); }

    static void Track(Native.KBD k, bool ctrl, bool alt, bool shift, bool win)
    {
        uint vk = k.vk;
        // Modifiers, lock keys, media keys and Win+Space (language switch) do not move the caret.
        if ((vk >= 0x10 && vk <= 0x12) || (vk >= 0xA0 && vk <= 0xA5) || vk == 0x14 || vk == 0x90 || vk == 0x5B || vk == 0x5C
            || (vk >= 0xAD && vk <= 0xB7) || (win && vk == 0x20)) return;
        IntPtr focus = Native.Focus();
        lock (buffer)
        {
            if (focus != bufferWindow) { buffer.Clear(); bufferWindow = focus; }
            bool altGr = ctrl && alt;
            if (win || (ctrl != alt)) { buffer.Clear(); return; }
            if (vk == 0x08) { buffer.Backspace(); return; }
            char c = vk == 0xE7 ? (char)k.scan
                : Native.CharOf(vk, k.scan, shift, (Native.GetKeyState(0x14) & 1) != 0, altGr, Native.LayoutOf(focus));
            if (c == '\0' || char.IsControl(c)) buffer.Clear(); else buffer.Type(c);
        }
    }

    // ---- conversion ----

    static void Work(int kind)
    {
        Native.timeBeginPeriod(1); // otherwise every short wait below takes about 16 ms
        try
        {
            pending = 0;
            DataObject saved = Snapshot();
            uint before = Native.GetClipboardSequenceNumber();
            try
            {
                for (int next = kind; next != 0; next = Interlocked.Exchange(ref pending, 0))
                {
                    ConvertNow(next == 2);
                    // The app needs time to read the clipboard before it is restored, but a new press need not wait for all of it.
                    if (Native.GetClipboardSequenceNumber() != before)
                        for (int i = 0; i < 40 && (pending == 0 || i < 12); i++) Thread.Sleep(10);
                }
            }
            finally { if (Native.GetClipboardSequenceNumber() != before) Restore(saved); }
        }
        catch (Exception) { lock (buffer) buffer.Clear(); SystemSounds.Beep.Play(); }
        finally { Native.timeEndPeriod(1); Interlocked.Exchange(ref busy, 0); }
    }

    static void ConvertNow(bool line)
    {
        IntPtr focus = Native.Focus();
        ReleaseModifiers();
        if (InPasswordField()) { lock (buffer) buffer.Clear(); SystemSounds.Beep.Play(); return; }
        ConvertNow(line, focus);
    }

    // A Shift or Ctrl still held from the hotkey would change the keys sent below ("delete word" instead of Backspace).
    static void ReleaseModifiers()
    {
        LetGo(0xA0, 0x2A, 0); LetGo(0xA1, 0x36, 0);
        LetGo(0xA2, 0x1D, 0); LetGo(0xA3, 0x1D, 1);
        LetGo(0xA4, 0x38, 0); LetGo(0xA5, 0x38, 1);
    }
    static void LetGo(ushort vk, ushort scan, uint extended)
    {
        if (!Native.Down(vk)) return;
        releasedByUs[vk] = true; // held down, it must still count for the next press of the hotkey
        Press(vk, scan, extended | 2);
    }

    static void ConvertNow(bool line, IntPtr focus)
    {
        string typed, original;
        lock (buffer)
        {
            if (focus != bufferWindow) buffer.Clear();
            if (!line && lastWasLine && buffer.Original != null) buffer.KeepLastWord(); // the word key after a line: just its last word
            typed = buffer.Text; original = buffer.Original;
        }
        // The same key again undoes. Shift+hotkey right after a single word was fixed extends that fix to the line.
        bool extend = line && original != null && !lastWasLine;
        bool undo = original != null && !extend;
        bool fromTyping = !line && typed.Trim().Length > 0;
        if (line) Chord(0x10, 0x2A, 0x24, 0x47, 1); // Shift+Home: from the start of the line to the caret
        string text = fromTyping ? typed : CopySelection();
        if (string.IsNullOrEmpty(text) || text.Trim().Length == 0 || Native.Focus() != focus) { SystemSounds.Beep.Play(); return; }

        if (text != typed) undo = false; // the line is not what we left there

        // In a line the last word decides: it is the one the user just saw come out wrong.
        bool toHebrew = extend ? !Converter.GoesToHebrew(typed, true)
            : Converter.GoesToHebrew(line ? Converter.LastWord(text) : text, Native.IsHebrewLayout(Native.LayoutOf(focus)));
        string result = undo ? original : converter.ConvertWords(text, toHebrew);

        bool multiline = result.IndexOfAny(new[] { '\r', '\n', '\t' }) >= 0;
        lock (buffer)
        {
            // Something was typed while we were getting ready: leave the text alone.
            if (buffer.Text != typed) return;
            if (multiline || (!line && result.Length > 40)) buffer.Clear(); else buffer.Replaced(text, result);
            bufferWindow = focus;
            lastWasLine = line;
        }
        // Pasted in one piece: Windows 11 Notepad loses or repeats letters that are typed at it quickly.
        Paste(result, fromTyping ? text.Length : 0);
        Native.PostMessage(focus, 0x50, IntPtr.Zero, Native.FindLayout(toHebrew ? 0x0D : 0x09)); // WM_INPUTLANGCHANGEREQUEST
    }

    static bool InPasswordField()
    {
        bool result = false;
        var t = new Thread(() =>
        {
            try { result = AutomationElement.FocusedElement.Current.IsPassword; } catch (Exception) { }
        }) { IsBackground = true };
        t.Start();
        t.Join(400); // an app that does not answer must not block the hotkey
        return result;
    }

    // ---- clipboard ----

    static string CopySelection()
    {
        uint before = Native.GetClipboardSequenceNumber();
        Chord(0x11, 0x1D, 0x2D, 0x52, 1); // Ctrl+Insert: copies like Ctrl+C but never interrupts a terminal
        for (int i = 0; Native.GetClipboardSequenceNumber() == before; i++) { if (i > 50) return null; Thread.Sleep(10); }
        Thread.Sleep(10);
        return CopiedWithoutSelection() ? null : Clipboard.GetText();
    }

    // Code editors copy the whole line when nothing is selected.
    static bool CopiedWithoutSelection()
    {
        IDataObject d = Clipboard.GetDataObject();
        if (d.GetDataPresent("VisualStudioEditorOperationsLineCutCopyClipboardTag")) return true;
        var s = d.GetData("Chromium Web Custom Data") as MemoryStream;
        return s != null && Encoding.Unicode.GetString(s.ToArray()).Contains("isFromEmptySelection\":true");
    }

    static void Paste(string text, int backspaces)
    {
        var d = new DataObject(); d.SetText(text);
        Restore(d); // first, so that a busy clipboard fails before anything is deleted
        for (int i = 0; i < backspaces; i++) { Press(0x08, 0x0E, 0); Press(0x08, 0x0E, 2); Thread.Sleep(3); }
        if (backspaces > 0) Thread.Sleep(20); // Notepad must catch up before Ctrl+V
        Chord(0x11, 0x1D, 0x56, 0x2F, 0); // Ctrl+V
    }

    static void Press(ushort vk, ushort scan, uint flags)
    {
        var q = new List<Native.INPUT>();
        Native.Key(q, vk, scan, flags);
        Native.Send(q);
    }

    // The modifier is really held for a moment: Windows 11 Notepad checks it late, and would type the V of a quick Ctrl+V.
    static void Chord(ushort mod, ushort modScan, ushort vk, ushort scan, uint flags)
    {
        Press(mod, modScan, 0); Thread.Sleep(15);
        Press(vk, scan, flags); Press(vk, scan, flags | 2); Thread.Sleep(30);
        Press(mod, modScan, 2); Thread.Sleep(15);
    }

    static DataObject Snapshot()
    {
        var copy = new DataObject();
        IDataObject d = Clipboard.GetDataObject();
        if (d != null) foreach (string f in d.GetFormats(false))
        {
            if (f == DataFormats.Bitmap && d.GetDataPresent(DataFormats.Dib, false)) continue; // Windows recreates it from the DIB
            try { object o = d.GetData(f, false); if (o != null) copy.SetData(f, false, o); } catch (Exception) { }
        }
        return copy;
    }

    static void Restore(DataObject d)
    {
        if (d.GetFormats().Length == 0) { Clipboard.Clear(); return; }
        d.SetData("ExcludeClipboardContentFromMonitorProcessing", false, new MemoryStream(new byte[4])); // keep out of Win+V history
        Clipboard.SetDataObject(d, true, 10, 30);
    }
}
