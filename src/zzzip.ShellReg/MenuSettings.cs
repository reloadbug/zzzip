using Microsoft.Win32;

namespace zzzip.ShellReg;

/// <summary>菜单项在右键菜单里的落位。</summary>
public enum MenuPlacement
{
    /// <summary>跟其它软件的菜单项一起按常规位置排列（默认）。</summary>
    Inner = 0,

    /// <summary>排到整个右键菜单的最上方（注册表 <c>Position=Top</c>）。</summary>
    Top = 1,

    /// <summary>排到整个右键菜单的最下方（注册表 <c>Position=Bottom</c>）。</summary>
    Bottom = 2,
}

/// <summary>
/// 一个可配置的右键菜单项。
///
/// 【顺序是怎么实现的】Windows 对静态 verb **按子键名的字典序**排列菜单项（实测：改菜单文字不影响
/// 顺序，子键名 zzzip.01/02/03 严格按号排；子菜单内部同样如此），注册表里没有任何"序号"值可用。
/// 所以「自定义顺序」= 把用户排好的顺序折算成键名里的两位序号，见
/// <see cref="ContextMenuRegistrar.KeyNameFor"/>。
/// </summary>
public sealed class MenuItemOption
{
    /// <summary>命令行动作，与 <see cref="ContextMenuRegistrar.Verbs"/> 对应；空串表示这是级联子菜单入口。</summary>
    public required string Verb { get; init; }

    /// <summary>键名里的稳定片段（不随顺序变化），也是选项持久化用的名字。</summary>
    public required string KeyPart { get; init; }

    /// <summary>出厂菜单文字。</summary>
    public required string DefaultLabel { get; init; }

    /// <summary>用户自定义的菜单文字；null / 空白表示用出厂文字。</summary>
    public string? CustomLabel { get; set; }

    /// <summary>是否显示。关掉后该项完全不写注册表。</summary>
    public bool Visible { get; set; } = true;

    /// <summary>落位：常规 / 置顶 / 置底。</summary>
    public MenuPlacement Placement { get; set; } = MenuPlacement.Inner;

    /// <summary>排序用序号，越小越靠前（保存时按列表下标重排成 10/20/30……）。</summary>
    public int Order { get; set; }

    /// <summary>最终显示的文字。</summary>
    public string Label => string.IsNullOrWhiteSpace(CustomLabel) ? DefaultLabel : CustomLabel!;

    public MenuItemOption Clone() => new()
    {
        Verb = Verb,
        KeyPart = KeyPart,
        DefaultLabel = DefaultLabel,
        CustomLabel = CustomLabel,
        Visible = Visible,
        Placement = Placement,
        Order = Order,
    };
}

/// <summary>一组菜单项（文件 / 其他压缩命令子菜单 / 压缩包）。</summary>
public sealed class MenuSectionSettings
{
    /// <summary>持久化用的段标识（也是注册表子键名）。</summary>
    public required string Id { get; init; }

    /// <summary>界面上显示的段标题。</summary>
    public required string Title { get; init; }

    /// <summary>是否允许「收进单独的子菜单」。项本身就在子菜单里的段（其他压缩命令）不允许。</summary>
    public bool CanSubmenu { get; init; } = true;

    /// <summary>是否把本段项目收进一个单独的子菜单（= 「显示在单独的分组里」）。</summary>
    public bool Submenu { get; set; }

    public List<MenuItemOption> Items { get; init; } = [];

    /// <summary>按界面顺序（列表顺序）排列的可见项。</summary>
    public IEnumerable<MenuItemOption> VisibleItems => Items.Where(i => i.Visible);

    public MenuSectionSettings Clone() => new()
    {
        Id = Id,
        Title = Title,
        CanSubmenu = CanSubmenu,
        Submenu = Submenu,
        Items = Items.Select(i => i.Clone()).ToList(),
    };
}

/// <summary>
/// 右键菜单项设置：显隐、顺序、置顶/置底、单独分组（子菜单）、自定义文字。
///
/// 持久化在 <c>HKCU\Software\zzzip\Menu</c>（<c>--unregister</c> 时随 OptionsKey 一起删除），
/// 缺项一律回落到出厂默认，因此升级版本后新增的菜单项会自动出现，旧设置不会失效。
/// </summary>
public sealed class MenuSettings
{
    private const string MenuKey = @"Software\zzzip\Menu";
    private const string ItemsKeyName = "Items";

    /// <summary>层叠模式（360 的「层叠右键关联菜单」）：各段只保留第一个可见项。</summary>
    public bool Cascade { get; set; }

    public required MenuSectionSettings File { get; init; }
    public required MenuSectionSettings More { get; init; }
    public required MenuSectionSettings Archive { get; init; }

    public IEnumerable<MenuSectionSettings> Sections => [File, More, Archive];

    /// <summary>出厂默认：文字与顺序 1:1 对齐 360。</summary>
    public static MenuSettings CreateDefault() => new()
    {
        File = new MenuSectionSettings
        {
            Id = "File",
            Title = "文件与文件夹",
            Items =
            {
                new() { Verb = "add",      KeyPart = "add",      DefaultLabel = "添加到压缩文件…",  Order = 10 },
                new() { Verb = "quickzip", KeyPart = "quickzip", DefaultLabel = "添加到 ZIP 压缩包", Order = 20 },
                new() { Verb = "",         KeyPart = "more",     DefaultLabel = "其他压缩命令",     Order = 30 },
            },
        },
        More = new MenuSectionSettings
        {
            Id = "More",
            Title = "「其他压缩命令」子菜单",
            CanSubmenu = false,
            Items =
            {
                new() { Verb = "7z",   KeyPart = "7z",   DefaultLabel = "添加到高压缩比 7Z 压缩包", Order = 10 },
                new() { Verb = "each", KeyPart = "each", DefaultLabel = "压缩每个文件到单独的压缩包中", Order = 20 },
                new() { Verb = "mail", KeyPart = "mail", DefaultLabel = "添加到 ZIP 压缩包并邮件",   Order = 30 },
            },
        },
        Archive = new MenuSectionSettings
        {
            Id = "Archive",
            Title = "压缩包",
            Items =
            {
                new() { Verb = "own",  KeyPart = "own",  DefaultLabel = "解压到同名文件夹", Order = 10 },
                new() { Verb = "here", KeyPart = "here", DefaultLabel = "解压到当前文件夹", Order = 20 },
                new() { Verb = "to",   KeyPart = "to",   DefaultLabel = "解压到指定文件夹…", Order = 30 },
            },
        },
    };

    public MenuSettings Clone() => new()
    {
        Cascade = Cascade,
        File = File.Clone(),
        More = More.Clone(),
        Archive = Archive.Clone(),
    };

    /// <summary>
    /// 统一重排序号：**列表顺序就是唯一依据**（界面拖动/上下移动直接改列表顺序即可，调用方无需自行算序号）。
    /// 从注册表读出来的旧顺序由 <see cref="Load"/> 先按 Order 排一次，所以这里不再按 Order 排序。
    /// </summary>
    public void Normalize() => Reindex();

    /// <summary>按当前列表顺序重新编号（不排序，只把 Order 折成 10/20/30……）。界面上下移之后调用。</summary>
    public void Reindex()
    {
        foreach (var section in Sections) Reindex(section);
    }

    private static void Reindex(MenuSectionSettings section)
    {
        for (var i = 0; i < section.Items.Count; i++)
            section.Items[i].Order = (i + 1) * 10;
    }

    /// <summary>读设置；任何缺失/损坏都回落到出厂默认。</summary>
    public static MenuSettings Load()
    {
        var settings = CreateDefault();
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(MenuKey);
            if (k is null) return settings;

            settings.File.Submenu = ReadFlag(k, "FileSubmenu");
            settings.Archive.Submenu = ReadFlag(k, "ArchiveSubmenu");

            foreach (var section in settings.Sections)
            {
                using var items = k.OpenSubKey($@"{ItemsKeyName}\{section.Id}");
                if (items is null) continue;

                foreach (var item in section.Items)
                {
                    using var ik = items.OpenSubKey(item.KeyPart);
                    if (ik is null) continue;

                    if (ik.GetValue("Visible") is int v) item.Visible = v != 0;
                    if (ik.GetValue("Order") is int o) item.Order = o;
                    if (ik.GetValue("Placement") is string p && Enum.TryParse<MenuPlacement>(p, ignoreCase: true, out var placement))
                        item.Placement = placement;
                    if (ik.GetValue("Label") is string label && label.Length > 0) item.CustomLabel = label;
                }
            }
        }
        catch { /* 读不到就用出厂默认 */ }

        // 读到的 Order 才有意义：先按它排好，再把列表顺序折算成 10/20/30……
        foreach (var section in settings.Sections)
        {
            var ordered = section.Items.OrderBy(i => i.Order).ToList();
            section.Items.Clear();
            section.Items.AddRange(ordered);
        }

        settings.Normalize();
        return settings;
    }

    private static bool ReadFlag(RegistryKey k, string name) =>
        k.GetValue(name) is int v && v != 0;

    /// <summary>保存设置（写失败不抛：界面不该因为注册表受限而崩掉）。</summary>
    public void Save()
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(MenuKey);
            if (k is null) return;

            k.SetValue("FileSubmenu", File.Submenu ? 1 : 0, RegistryValueKind.DWord);
            k.SetValue("ArchiveSubmenu", Archive.Submenu ? 1 : 0, RegistryValueKind.DWord);

            foreach (var section in Sections)
            {
                using var items = k.CreateSubKey($@"{ItemsKeyName}\{section.Id}");
                if (items is null) continue;

                foreach (var item in section.Items)
                {
                    using var ik = items.CreateSubKey(item.KeyPart);
                    if (ik is null) continue;

                    ik.SetValue("Visible", item.Visible ? 1 : 0, RegistryValueKind.DWord);
                    ik.SetValue("Order", item.Order, RegistryValueKind.DWord);
                    ik.SetValue("Placement", item.Placement.ToString(), RegistryValueKind.String);
                    if (string.IsNullOrWhiteSpace(item.CustomLabel))
                        ik.DeleteValue("Label", throwOnMissingValue: false);
                    else
                        ik.SetValue("Label", item.CustomLabel, RegistryValueKind.String);
                }
            }
        }
        catch { /* 权限不足时静默：菜单注册本身同样会被 TryWrite 兜住 */ }
    }

    /// <summary>丢掉所有自定义（恢复出厂默认，注册表里的设置键一并删除）。</summary>
    public static void ResetToDefault()
    {
        try { Registry.CurrentUser.DeleteSubKeyTree(MenuKey, throwOnMissingSubKey: false); }
        catch { /* 无权限/不存在 */ }
    }

    /// <summary>某段里第一个可见项（层叠模式用它作为唯一入口）。</summary>
    public MenuItemOption? FirstVisible(MenuSectionSettings section) => section.Items.FirstOrDefault(i => i.Visible);
}
