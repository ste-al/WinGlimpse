// Win32 integration check for the managed actuator. Run on a private desktop
// without switching the input desktop or interacting with the user's windows.
// Compile with Glimpse.cs and the same references as simulate.cs, /main:StackingTest.
// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Glimpse;

static class StackingTest
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, uint flags, uint access, IntPtr security);
    [DllImport("user32.dll")] static extern bool SetThreadDesktop(IntPtr desktop);
    [DllImport("user32.dll")] static extern IntPtr GetThreadDesktop(uint thread);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("user32.dll")] static extern IntPtr GetActiveWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr CreateWindowEx(uint ex, string cls, string name, uint style, int x, int y, int w, int h,
        IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr window);

    static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
        Console.WriteLine("ok - " + name);
    }

    static TrackedWindow Make(WindowRegistry reg, string title, int position)
    {
        IntPtr z = IntPtr.Zero;
        var h = CreateWindowEx(0, "STATIC", title, 0x10cf0000, 100, 100, 400, 300, z, z, z, z);
        if (h == z) throw new Exception("CreateWindowEx");
        var w = new TrackedWindow { Handle = h, Title = title, Counted = true, ZOrder = position };
        Native.GetWindowThreadProcessId(h, out w.Pid);
        reg.All.Add(h, w);
        return w;
    }

    static void Order(WindowRegistry reg, params TrackedWindow[] expected)
    {
        var seen = new List<TrackedWindow>();
        Native.EnumWindows(delegate(IntPtr h, IntPtr p) {
            if (reg.Get(h) != null) seen.Add(reg.Get(h));
            return true;
        }, IntPtr.Zero);
        if (seen.Count != expected.Length) throw new Exception("window count");
        for (int i = 0; i < seen.Count; i++)
            if (seen[i] != expected[i] || seen[i].ZOrder != i) throw new Exception("order at " + i);
    }

    static void Run(WindowRegistry reg)
    {
        var small = Make(reg, "Small", 3);
        var middle = Make(reg, "Middle", 2);
        var large = Make(reg, "Large", 1);
        var front = Make(reg, "Front", 0);
        Order(reg, front, large, middle, small);
        var act = new Actuator();
        var group = new UndoGroup();
        IntPtr active = GetActiveWindow();
        Native.RECT before, after;
        Native.GetWindowRect(small.Handle, out before);
        Check(act.Restack(reg, middle, large, front), "first inactive window raised");
        group.Raises.Add(new StackChange { Window = middle, Previous = large, After = front });
        Check(act.Restack(reg, small, large, front), "second window raised across two neighbours");
        group.Raises.Add(new StackChange { Window = small, Previous = large, After = front });
        Order(reg, front, small, middle, large);
        Native.GetWindowRect(small.Handle, out after);
        Check(Rc.From(before).Same(Rc.From(after)), "rectangle unchanged");
        Check(active == front.Handle && GetActiveWindow() == active, "active window unchanged");
        var undo = new UndoStack();
        undo.Push(group);
        Check(undo.Last == group && group.Count == 2, "stack-only group appears in Undo");
        Check(act.UndoGroup(group, reg) == 2, "both raises undone");
        Order(reg, front, large, middle, small);
        Check(GetActiveWindow() == active, "Undo preserves activation");
        Check(!act.Restack(reg, small, large, front), "stale predecessor rejected");
        middle.Excluded = true;
        Check(!act.Restack(reg, small, middle, front), "excluded neighbour protected");
        Order(reg, front, large, middle, small);
    }

    static int Main()
    {
        IntPtr original = GetThreadDesktop(GetCurrentThreadId());
        IntPtr desktop = CreateDesktop("GlimpseTest" + Guid.NewGuid().ToString("N"), IntPtr.Zero, IntPtr.Zero, 0, 0x01ff, IntPtr.Zero);
        if (desktop == IntPtr.Zero) { Console.Error.WriteLine("CreateDesktop failed " + Marshal.GetLastWin32Error()); return 1; }
        WindowRegistry reg = null;
        try
        {
            Check(SetThreadDesktop(desktop), "isolated desktop created");
            reg = new WindowRegistry();
            Run(reg);
            Console.WriteLine("PASS");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally
        {
            if (reg != null) foreach (var w in reg.All.Values) DestroyWindow(w.Handle);
            SetThreadDesktop(original);
            CloseDesktop(desktop);
        }
    }
}
