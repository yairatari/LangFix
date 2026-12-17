using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

static class Native
{
    public delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] public struct KBD { public uint vk, scan, flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int l, t, r, b; }
    [StructLayout(LayoutKind.Sequential)] public struct GUI { public int size, flags; public IntPtr active, focus, capture, menu, move, caret; public RECT rc; }
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    public struct INPUT
    {
        [FieldOffset(0)] public uint type; [FieldOffset(8)] public ushort vk; [FieldOffset(10)] public ushort scan;
        [FieldOffset(12)] public uint flags; [FieldOffset(16)] public uint time; [FieldOffset(24)] public IntPtr extra;
    }
    [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr SetWindowsHookEx(int id, HookProc p, IntPtr mod, uint thread);
    [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandle(string n);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] public static extern short GetKeyState(int vk);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern bool GetGUIThreadInfo(uint thread, ref GUI g);
    [DllImport("user32.dll")] public static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32.dll")] static extern int GetKeyboardLayoutList(int n, [Out] IntPtr[] list);
    [DllImport("user32.dll")] static extern uint MapVirtualKeyEx(uint code, uint type, IntPtr hkl);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ToUnicodeEx(uint vk, uint sc, byte[] state, [Out] StringBuilder sb, int n, uint flags, IntPtr hkl);
    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, INPUT[] i, int size);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern uint GetClipboardSequenceNumber();

    [DllImport("winmm.dll")] public static extern uint timeBeginPeriod(uint ms);
    [DllImport("winmm.dll")] public static extern uint timeEndPeriod(uint ms);

    public static readonly IntPtr Mark = new IntPtr(0x4C46); // tags our own input so the hook skips it

    public static bool Down(int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }

    public static IntPtr Focus()
    {
        var g = new GUI(); g.size = Marshal.SizeOf(typeof(GUI));
        IntPtr fg = GetForegroundWindow();
        return GetGUIThreadInfo(0, ref g) && g.focus != IntPtr.Zero ? g.focus : fg;
    }
    public static IntPtr LayoutOf(IntPtr hwnd) { uint pid; return GetKeyboardLayout(GetWindowThreadProcessId(hwnd, out pid)); }
    public static bool IsHebrewLayout(IntPtr hkl) { return ((long)hkl & 0x3FF) == 0x0D; }

    public static IntPtr FindLayout(int primaryLang)
    {
        var list = new IntPtr[64]; int n = GetKeyboardLayoutList(64, list);
        for (int i = 0; i < n; i++) if (((long)list[i] & 0x3FF) == primaryLang) return list[i];
        return IntPtr.Zero;
    }

    // '\0' when the key gives no single printable character. Flag 4 leaves the keyboard state untouched.
    public static char CharOf(uint vk, uint scan, bool shift, bool caps, bool altGr, IntPtr hkl)
    {
        var st = new byte[256]; var sb = new StringBuilder(8);
        if (shift) st[0x10] = 0x80;
        if (caps) st[0x14] = 1;
        if (altGr) { st[0x11] = 0x80; st[0x12] = 0x80; }
        int n = ToUnicodeEx(vk, scan, st, sb, 8, 4, hkl);
        return n == 1 && !char.IsControl(sb[0]) ? sb[0] : '\0';
    }

    static string Row(IntPtr hkl, bool shift)
    {
        var sb = new StringBuilder();
        for (uint sc = 2; sc <= 0x35; sc++)
        {
            uint vk = MapVirtualKeyEx(sc, 3, hkl);
            sb.Append(vk == 0 ? '\0' : CharOf(vk, sc, shift, false, false, hkl));
        }
        return sb.ToString();
    }

    // Reads the key table from the user's own installed layouts; null if one is missing.
    public static Converter BuildConverter()
    {
        IntPtr en = FindLayout(0x09), he = FindLayout(0x0D);
        if (en == IntPtr.Zero || he == IntPtr.Zero) return null;
        return new Converter(Row(en, false), Row(he, false), Row(en, true), Row(he, true));
    }

    public static void Key(List<INPUT> q, ushort vk, ushort scan, uint flags)
    {
        q.Add(new INPUT { type = 1, vk = vk, scan = scan, flags = flags, extra = Mark });
    }
    public static void Send(List<INPUT> q) { SendInput((uint)q.Count, q.ToArray(), 40); }
}
