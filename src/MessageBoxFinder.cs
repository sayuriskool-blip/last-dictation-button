// Finds T3 Code's message box through Windows' accessibility interface and tells whether it is empty.
// It only looks. Anything unexpected counts as "not empty", so the caller copies instead of pasting.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using UIA;

class MessageBoxFinder
{
    const int EditType = 50004, ButtonType = 50000, ImageType = 50006;
    const int ControlTypeProp = 30003, IsReadOnlyProp = 30046, ValueProp = 30045;

    readonly IUIAutomation uia = (IUIAutomation)Activator.CreateInstance(
        Type.GetTypeFromCLSID(new Guid("ff48dba4-60ef-4201-aa87-54103eef594e")));
    IUIAutomationElement box;
    public int Count { get; private set; }

    /// True only if there is one clear message box and it is completely empty.
    public bool FindEmpty(IntPtr window)
    {
        // An Electron app builds its accessibility tree on first request, so wait a little for it.
        var clock = Stopwatch.StartNew();
        do
        {
            try
            {
                List<IUIAutomationElement> boxes = Boxes(window);
                Count = boxes.Count;
                if (boxes.Count == 1) box = boxes[0];
                else if (boxes.Count > 1) box = boxes.Find(b => b.CurrentHasKeyboardFocus != 0); // e.g. a side chat is open
                if (box != null) return IsEmpty();
            }
            catch (Exception) { box = null; } // the page changed while we looked
            Thread.Sleep(80);
        } while (clock.ElapsedMilliseconds < 2000);
        return false;
    }

    /// Puts the cursor in the box and checks that it really is there.
    public bool Focus()
    {
        try
        {
            if (box.CurrentHasKeyboardFocus == 0) box.SetFocus();
            for (int i = 0; i < 15; i++)
            {
                if (box.CurrentHasKeyboardFocus != 0) return IsEmpty();
                Thread.Sleep(30);
            }
        }
        catch (Exception) { }
        return false;
    }

    /// Waits until text shows up in the box.
    public bool WaitForText()
    {
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < 2500)
        {
            try { if (Value(box).Trim().Length > 0) return true; }
            catch (Exception) { }
            Thread.Sleep(40);
        }
        return false;
    }

    List<IUIAutomationElement> Boxes(IntPtr window)
    {
        var found = new List<IUIAutomationElement>();
        IUIAutomationElementArray all = uia.ElementFromHandle(window).FindAll(
            TreeScope.TreeScope_Descendants, uia.CreatePropertyCondition(ControlTypeProp, EditType));
        for (int i = 0; i < all.Length; i++)
        {
            IUIAutomationElement e = all.GetElement(i);
            tagRECT r = e.CurrentBoundingRectangle;
            if (HasClass(e, "composer-tiptap") && e.CurrentIsOffscreen == 0 && r.right > r.left && r.bottom > r.top
                && Form(e) != null)
                found.Add(e);
        }
        return found;
    }

    static string Value(IUIAutomationElement e) { return e.GetCurrentPropertyValue(ValueProp) as string ?? ""; }

    static bool HasClass(IUIAutomationElement e, string name)
    {
        return (" " + e.CurrentClassName + " ").Contains(" " + name + " ");
    }

    IUIAutomationElement Form(IUIAutomationElement e)
    {
        for (int i = 0; i < 8 && e != null; i++)
        {
            e = uia.RawViewWalker.GetParentElement(e);
            if (e != null && e.CurrentAriaRole == "form") return e;
        }
        return null;
    }

    bool IsEmpty()
    {
        if (box.CurrentIsEnabled == 0 || !false.Equals(box.GetCurrentPropertyValue(IsReadOnlyProp))) return false;
        string value = Value(box);
        if (value != "" && value != "\n") return false;

        // T3 Code shows its gray hint only when the box is truly empty. The hint is a separate element
        // right after the box, with the same words as the box's help text.
        string hint = box.CurrentHelpText;
        IUIAutomationElement next = uia.RawViewWalker.GetNextSiblingElement(box);
        if (string.IsNullOrEmpty(hint) || next == null || !HasClass(next, "text-placeholder")
            || next.FindFirst(TreeScope.TreeScope_Subtree, uia.CreatePropertyCondition(30005, hint)) == null)
            return false;
        return !HasAttachment(Form(box), box.CurrentBoundingRectangle);
    }

    /// Pictures and files sit in the same form, just above the box; pasted keys just below it.
    bool HasAttachment(IUIAutomationElement form, tagRECT boxRect)
    {
        if (form == null) return true;
        IUIAutomationCondition any = uia.CreateOrCondition(
            uia.CreatePropertyCondition(ControlTypeProp, ButtonType),
            uia.CreatePropertyCondition(ControlTypeProp, ImageType));
        IUIAutomationElementArray all = form.FindAll(TreeScope.TreeScope_Descendants, any);
        for (int i = 0; i < all.Length; i++)
        {
            IUIAutomationElement e = all.GetElement(i);
            string name = e.CurrentName ?? "";
            foreach (string start in new[] { "Remove ", "Preview ", "Play ", "Retry upload", "Secure key", "Secure all" })
                if (name.StartsWith(start, StringComparison.Ordinal)) return true;
        }
        for (IUIAutomationElement e = uia.RawViewWalker.GetPreviousSiblingElement(box); e != null;
             e = uia.RawViewWalker.GetPreviousSiblingElement(e))
            if (HasClass(e, "mb-3")) return true;
        for (IUIAutomationElement e = uia.RawViewWalker.GetNextSiblingElement(box); e != null;
             e = uia.RawViewWalker.GetNextSiblingElement(e))
            if (e.CurrentClassName == "flex flex-wrap gap-1.5") return true;
        return false;
    }
}
