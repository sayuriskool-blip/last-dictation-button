// Lends the clipboard: remembers what was there, puts our text there, and gives the old contents back.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

class Clip
{
    [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] static extern bool CloseClipboard();
    [DllImport("user32.dll")] static extern bool EmptyClipboard();
    [DllImport("user32.dll")] static extern uint EnumClipboardFormats(uint format);
    [DllImport("user32.dll")] static extern IntPtr GetClipboardData(uint format);
    [DllImport("user32.dll")] static extern IntPtr SetClipboardData(uint format, IntPtr data);
    [DllImport("user32.dll")] static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterClipboardFormat(string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClipboardFormatName(uint format, StringBuilder name, int max);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalAlloc(uint flags, UIntPtr size);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr h);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr h);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr h);
    [DllImport("kernel32.dll")] static extern UIntPtr GlobalSize(IntPtr h);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CopyEnhMetaFile(IntPtr h, string file);
    [DllImport("gdi32.dll")] static extern bool DeleteEnhMetaFile(IntPtr h);

    const uint CfUnicodeText = 13, CfEnhMetafile = 14;

    class Item { public uint Format; public byte[] Bytes; public IntPtr Metafile; }

    readonly IntPtr owner;
    readonly uint marker;   // present on the clipboard only while it holds what we put there
    List<Item> original;    // null = nothing is on loan

    public Clip(IntPtr owner)
    {
        this.owner = owner;
        marker = RegisterClipboardFormat("LastDictation.Marker");
    }

    public bool OnLoan { get { return original != null; } }

    bool Open(int tries)
    {
        for (int i = 0; ; i++)
        {
            if (OpenClipboard(owner)) return true;
            if (i >= tries) return false;
            Thread.Sleep(30);
        }
    }

    /// Puts text on the clipboard. Remembers the old contents, unless our own text is still there.
    public bool Lend(string text)
    {
        if (!Open(20)) return false;
        try
        {
            if (original == null || !IsClipboardFormatAvailable(marker))
            {
                Forget();
                original = Save();
            }
            EmptyClipboard();
            bool ok = Put(CfUnicodeText, Encoding.Unicode.GetBytes(text + "\0"));
            Put(marker, new byte[] { 1 });
            // Keep the dictation out of Windows' clipboard history and cloud sync.
            Put(RegisterClipboardFormat("CanIncludeInClipboardHistory"), new byte[4]);
            Put(RegisterClipboardFormat("CanUploadToCloudClipboard"), new byte[4]);
            if (!ok) { PutBack(); return false; }
            return true;
        }
        finally { CloseClipboard(); }
    }

    /// Puts the old contents back if ours are still there. False = clipboard busy, try again later.
    public bool Restore()
    {
        if (original == null) return true;
        if (!Open(5)) return false;
        try
        {
            if (IsClipboardFormatAvailable(marker)) PutBack();
            else Forget(); // something newer was copied: leave it alone
            return true;
        }
        finally { CloseClipboard(); }
    }

    void PutBack()
    {
        EmptyClipboard();
        foreach (Item i in original)
        {
            if (i.Bytes != null) Put(i.Format, i.Bytes);
            else if (SetClipboardData(i.Format, i.Metafile) != IntPtr.Zero) i.Metafile = IntPtr.Zero; // now Windows' own
        }
        Forget();
    }

    void Forget()
    {
        if (original != null)
            foreach (Item i in original)
                if (i.Metafile != IntPtr.Zero) DeleteEnhMetaFile(i.Metafile);
        original = null;
    }

    static List<Item> Save()
    {
        var items = new List<Item>();
        for (uint f = EnumClipboardFormats(0); f != 0; f = EnumClipboardFormats(f))
        {
            if (Skip(f)) continue;
            IntPtr h = GetClipboardData(f);
            if (h == IntPtr.Zero) continue;
            if (f == CfEnhMetafile)
            {
                IntPtr copy = CopyEnhMetaFile(h, null);
                if (copy != IntPtr.Zero) items.Add(new Item { Format = f, Metafile = copy });
                continue;
            }
            int size = checked((int)GlobalSize(h).ToUInt64());
            IntPtr p = size == 0 ? IntPtr.Zero : GlobalLock(h);
            if (p == IntPtr.Zero) continue;
            var bytes = new byte[size];
            try { Marshal.Copy(p, bytes, 0, size); } finally { GlobalUnlock(h); }
            items.Add(new Item { Format = f, Bytes = bytes });
        }
        return items;
    }

    static bool Skip(uint f)
    {
        // Bitmap handle, metafile picture and palette: Windows makes these again from the forms we do keep.
        if (f == 2 || f == 3 || f == 9) return true;
        // Only meaningful inside the app that copied them.
        if (f >= 0x80 && f <= 0x8E) return true;
        if (f >= 0x200 && f <= 0x3FF) return true;
        if (f < 0xC000) return false;
        var sb = new StringBuilder(256);
        GetClipboardFormatName(f, sb, sb.Capacity);
        string n = sb.ToString();
        // Live links to the app that copied; stale once the clipboard changes hands.
        return n == "DataObject" || n == "Ole Private Data";
    }

    static bool Put(uint format, byte[] bytes)
    {
        IntPtr h = GlobalAlloc(2 /* moveable */, new UIntPtr((uint)bytes.Length));
        if (h == IntPtr.Zero) return false;
        Marshal.Copy(bytes, 0, GlobalLock(h), bytes.Length);
        GlobalUnlock(h);
        if (SetClipboardData(format, h) != IntPtr.Zero) return true;
        GlobalFree(h);
        return false;
    }
}
