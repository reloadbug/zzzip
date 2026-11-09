// 诊断探针：枚举资源管理器对某个文件实际会显示出来的右键菜单项（含子菜单）。
// 用途：验证「改了注册表到底有没有出现在菜单里」，只做只读枚举，不改任何状态。
using System.Runtime.InteropServices;
using System.Text;

namespace MenuProbe;

[ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellItem
{
    [PreserveSig] int BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
    [PreserveSig] int GetParent(out IShellItem parent);
    [PreserveSig] int GetDisplayName(uint sigdn, out IntPtr name);
    [PreserveSig] int GetAttributes(uint mask, out uint attrs);
    [PreserveSig] int Compare(IShellItem other, uint hint, out int order);
}

[ComImport, Guid("000214E4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IContextMenu
{
    [PreserveSig] int QueryContextMenu(IntPtr hMenu, uint indexMenu, int idCmdFirst, int idCmdLast, uint flags);
    [PreserveSig] int InvokeCommand(IntPtr pici);
    [PreserveSig] int GetCommandString(UIntPtr idCmd, uint type, IntPtr reserved, IntPtr name, uint nameMax);
}

// IContextMenu2 只比 IContextMenu 多一个 HandleMenuMsg。Shell 的级联子菜单（SubCommands /
// ExtendedSubCommandsKey）是**惰性填充**的：只有宿主收到 WM_INITMENUPOPUP 才会把子项塞进去，
// 所以不先发这个消息，枚举到的子菜单永远是空壳（只显示一个空项）。
[ComImport, Guid("000214F4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IContextMenu2
{
    [PreserveSig] int QueryContextMenu(IntPtr hMenu, uint indexMenu, int idCmdFirst, int idCmdLast, uint flags);
    [PreserveSig] int InvokeCommand(IntPtr pici);
    [PreserveSig] int GetCommandString(UIntPtr idCmd, uint type, IntPtr reserved, IntPtr name, uint nameMax);
    [PreserveSig] int HandleMenuMsg(uint uMsg, IntPtr wParam, IntPtr lParam);
}

internal static class Native
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    internal static extern void SHCreateItemFromParsingName(
        [MarshalAs(UnmanagedType.LPWStr)] string path, IntPtr pbc,
        [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out object ppv);

    [DllImport("user32.dll")] internal static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll")] internal static extern bool DestroyMenu(IntPtr hMenu);
    [DllImport("user32.dll")] internal static extern int GetMenuItemCount(IntPtr hMenu);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    internal static extern int GetMenuStringW(IntPtr hMenu, uint item, StringBuilder text, int max, uint flags);
    [DllImport("user32.dll")] internal static extern uint GetMenuState(IntPtr hMenu, uint item, uint flags);
    [DllImport("user32.dll")] internal static extern IntPtr GetSubMenu(IntPtr hMenu, int pos);

    internal static readonly Guid IID_IShellItem = new("43826d1e-e718-42ee-bc55-a1e261c37bfe");
    internal static readonly Guid IID_IContextMenu = new("000214E4-0000-0000-C000-000000000046");
    internal static readonly Guid BHID_SFUIObject = new("3981e225-f559-11d3-8e3a-00c04f6837d5");
}

internal static class Program
{
    private const uint MF_BYPOSITION = 0x00000400;
    private const uint MF_SEPARATOR = 0x00000800;
    private const uint CMF_NORMAL = 0x00000000;

    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (args.Length == 0)
        {
            Console.Error.WriteLine("usage: MenuProbe <path> [...]");
            return 2;
        }

        foreach (var path in args)
        {
            Console.WriteLine($"=== {path}");
            try { Dump(path); }
            catch (Exception ex) { Console.WriteLine("  !! " + ex.GetType().Name + ": " + ex.Message); }
        }
        return 0;
    }

    private static void Dump(string path)
    {
        Native.SHCreateItemFromParsingName(path, IntPtr.Zero, Native.IID_IShellItem, out var itemObj);
        var item = (IShellItem)itemObj;

        var bhid = Native.BHID_SFUIObject;
        var iidCm = Native.IID_IContextMenu;
        var hr = item.BindToHandler(IntPtr.Zero, ref bhid, ref iidCm, out var cmPtr);
        if (hr != 0) { Console.WriteLine($"  BindToHandler failed 0x{hr:X8}"); return; }

        var cm = (IContextMenu)Marshal.GetObjectForIUnknown(cmPtr);
        IContextMenu2? cm2 = null;
        try { cm2 = (IContextMenu2)Marshal.GetObjectForIUnknown(cmPtr); } catch { }

        var hMenu = Native.CreatePopupMenu();
        try
        {
            hr = cm.QueryContextMenu(hMenu, 0, 1, 0x7FFF, CMF_NORMAL);
            if (hr < 0) { Console.WriteLine($"  QueryContextMenu failed 0x{hr:X8}"); return; }
            PrintMenu(hMenu, 1, cm2);
        }
        finally
        {
            Native.DestroyMenu(hMenu);
            if (cm2 is not null) Marshal.ReleaseComObject(cm2);
            Marshal.ReleaseComObject(cm);
        }
    }

    private static void PrintMenu(IntPtr hMenu, int depth, IContextMenu2? cm2)
    {
        var count = Native.GetMenuItemCount(hMenu);
        var pad = new string(' ', depth * 2);
        for (var i = 0; i < count; i++)
        {
            var state = Native.GetMenuState(hMenu, (uint)i, MF_BYPOSITION);
            var sub = Native.GetSubMenu(hMenu, i);
            if ((state & MF_SEPARATOR) != 0)
            {
                Console.WriteLine(pad + "---- separator ----");
                continue;
            }

            var sb = new StringBuilder(512);
            Native.GetMenuStringW(hMenu, (uint)i, sb, sb.Capacity, MF_BYPOSITION);
            var text = sb.ToString();
            if ((state & 0x0001) == 0) text += "   <灰显>";   // MF_GRAYED
            Console.WriteLine($"{pad}[{i}] {(text.Length == 0 ? "(空)" : text)}{(sub != IntPtr.Zero ? "   (子菜单)" : "")}");
            if (sub == IntPtr.Zero) continue;

            // 先让 Shell 把级联子菜单填充好（WM_INITMENUPOPUP = 0x0117），再枚举。
            if (cm2 is not null)
            {
                var lp = (IntPtr)(i | (0 << 16));
                cm2.HandleMenuMsg(0x0117, sub, lp);
            }
            PrintMenu(sub, depth + 1, cm2);
        }
    }
}
