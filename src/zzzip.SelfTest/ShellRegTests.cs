using Microsoft.Win32;
using zzzip.Core;
using zzzip.ShellReg;

namespace zzzip.SelfTest;

/// <summary>
/// 右键菜单与文件关联测试。会真实写入 HKCU 注册表，因此：
///  1. 测试前记录原始安装状态；
///  2. 测试后必须完整卸载并复核无残留；
///  3. 若原本已安装，则恢复原状。
///
/// 【教训】1.0 版的这组测试断言的是 <c>shellex\ContextMenuHandlers</c> —— 那是 COM 处理器的位置，
/// 我们没有 COM 组件，写进去完全不生效。测试与实现犯了同一个错，于是功能全坏而测试全绿。
/// 现在所有断言都改到资源管理器真正识别的位置上（<c>Software\Classes\&lt;类&gt;\shell\</c>）。
/// </summary>
public static class ShellRegTests
{
    private const string ClassesRoot = @"Software\Classes";
    private const string FileHost = @"Software\Classes\*\shell";
    private const string DirHost = @"Software\Classes\Directory\shell";
    private const string DriveHost = @"Software\Classes\Drive\shell";
    private const string OptKey = @"Software\zzzip";
    private const string MoreMenuKey = @"Software\Classes\zzzip.menu.more\shell";

    /// <summary>关联测试专用扩展名，避免污染用户真实的 .zip / .7z 关联。</summary>
    private const string TestExt = "zzziptest";

    /// <summary>HKCU 根下遗留键清理测试用的真实压缩扩展名（几乎不可能被别的软件占用）。</summary>
    private const string JunkExt = "udf";

    /// <summary>压缩包菜单的第二个挂载点（与实现里的 SystemFileAssociationClass 对应）。</summary>
    private static string SfaClass(string ext) => $@"SystemFileAssociations\.{ext}";

    /// <summary>
    /// 在某个宿主的 shell 下找出「键名以 .&lt;keyPart&gt; 结尾」的 zzzip 菜单项，返回完整路径。
    /// 键名带两位序号（zzzip.01.add），顺序由用户设置决定，所以不能写死键名。
    /// </summary>
    private static string? FindVerb(string classPath, string keyPart)
    {
        foreach (var n in SubKeysOf($@"{ClassesRoot}\{classPath}\shell"))
            if (n.StartsWith("zzzip.", StringComparison.OrdinalIgnoreCase)
                && n.EndsWith("." + keyPart, StringComparison.OrdinalIgnoreCase))
                return $@"{ClassesRoot}\{classPath}\shell\{n}";
        return null;
    }

    public static void Register(TestHarness t, string workDir)
    {
        var exe = Path.Combine(workDir, "zzzip-fake.exe");
        File.WriteAllText(exe, "stub");
        var registrar = new ContextMenuRegistrar(exe);

        t.Run("右键菜单：verb 写在资源管理器真正识别的 *\\shell / Directory\\shell / Drive\\shell", () =>
        {
            registrar.Register(cascade: false);
            try
            {
                foreach (var host in new[] { "*", "Directory", "Drive" })
                {
                    var key = FindVerb(host, "add");
                    TestHarness.True(key is not null, $@"{host} 未写入「添加到压缩文件…」");
                    TestHarness.True(ValueOf($@"{key}\command") is { Length: > 0 },
                        $@"{host} 的「添加到压缩文件…」缺少 command 子键");
                }

                TestHarness.True(FindVerb("*", "quickzip") is not null, "缺少「添加到 ZIP 压缩包」");
                TestHarness.True(FindVerb("*", "more") is not null, "缺少「其他压缩命令」级联入口");
            }
            finally { ContextMenuRegistrar.Unregister(); }
        });

        t.Run("右键菜单：命令行为 --verb=xxx \"%1\"，且带图标", () =>
        {
            registrar.Register(cascade: false);
            try
            {
                var key = FindVerb("*", "add");
                TestHarness.True(key is not null, "前置条件：应已写入「添加到压缩文件…」");
                if (key is null) return;

                var cmd = ValueOf($@"{key}\command");
                TestHarness.True(cmd is not null && cmd.Contains("--verb=add"), "命令缺少 --verb=add：" + cmd);
                TestHarness.True(cmd is not null && cmd.Contains("\"%1\""), "命令缺少 %1 占位符：" + cmd);
                TestHarness.True(cmd is not null && cmd.Contains("zzzip-fake.exe"), "命令未指向本程序：" + cmd);

                var icon = ValueOf(key, "Icon");
                TestHarness.True(icon is not null && icon.Contains("zzzip-fake.exe"), "菜单项缺少 Icon：" + icon);
            }
            finally { ContextMenuRegistrar.Unregister(); }
        });

        t.Run("右键菜单：键名带两位序号（顺序只能靠子键名字典序，实测无序号值可用）", () =>
        {
            registrar.Register(cascade: false);
            try
            {
                TestHarness.True(FindVerb("*", "add")?.EndsWith(@"\zzzip.01.add") == true, "第一项应是 zzzip.01.add");
                TestHarness.True(FindVerb("*", "quickzip")?.EndsWith(@"\zzzip.02.quickzip") == true,
                    "第二项应是 zzzip.02.quickzip");
                TestHarness.True(FindVerb("*", "more")?.EndsWith(@"\zzzip.03.more") == true, "第三项应是 zzzip.03.more");
                TestHarness.True(FindVerb(".zip", "own")?.EndsWith(@"\zzzip.01.own") == true, ".zip 的第一项应是 zzzip.01.own");
            }
            finally { ContextMenuRegistrar.Unregister(); }
        });

        t.Run("右键菜单：不再写 shellex\\ContextMenuHandlers（我们没有 COM 组件）", () =>
        {
            registrar.Register(cascade: true);
            try
            {
                var bogus = new List<string>();
                foreach (var host in new[] { "*", "Directory", "Drive" })
                    if (KeyExists($@"{ClassesRoot}\{host}\shellex\ContextMenuHandlers\zzzip")) bogus.Add(host);
                foreach (var ext in FormatRegistry.AllExtNames())
                {
                    if (KeyExists($@"{ClassesRoot}\.{ext}\shellex\ContextMenuHandlers\zzzip")) bogus.Add(ext);
                    if (KeyExists($@"{ClassesRoot}\{SfaClass(ext)}\shellex\ContextMenuHandlers\zzzip")) bogus.Add(ext + ":sfa");
                }

                TestHarness.True(bogus.Count == 0,
                    "又写入了无效的 COM 路径（会去加载不存在的处理器）：" + string.Join(", ", bogus));
            }
            finally { ContextMenuRegistrar.Unregister(); }
        });

        t.Run("右键菜单：全部压缩扩展名均在两处登记解压 verb（.ext\\shell + SystemFileAssociations）", () =>
        {
            registrar.Register(cascade: false);
            try
            {
                var missing = new List<string>();
                foreach (var ext in FormatRegistry.AllExtNames())
                {
                    if (FindVerb("." + ext, "own") is null) missing.Add(ext + ":shell");
                    if (FindVerb(SfaClass(ext), "own") is null) missing.Add(ext + ":sfa");
                }

                TestHarness.True(missing.Count == 0, "以下扩展名缺少解压菜单：" + string.Join(", ", missing));

                var extCount = FormatRegistry.AllExtNames().Length;
                TestHarness.True(extCount >= 42, $"应登记不少于 42 个扩展名，实际 {extCount}");
            }
            finally { ContextMenuRegistrar.Unregister(); }
        });

        // 实测结论（本轮修复的核心）：一旦用户把 zzzip 设成某压缩格式的默认程序，
        // Windows 会在 FileExts\.<ext> 下写 UserChoiceLatest，此后资源管理器**只按
        // UserChoice 里的 ProgID 组菜单，完全忽略 .<ext>\shell 的扩展名级 verb**，
        // 解压项整体消失。SystemFileAssociations\.<ext>\shell 与"谁是默认程序"无关，
        // 两种情况下都显示；两处用同名子键，实测不会重复显示。
        t.Run("右键菜单：解压项同时挂在 SystemFileAssociations（绕过 UserChoice 屏蔽）", () =>
        {
            registrar.Register(cascade: false);
            try
            {
                foreach (var ext in new[] { "zip", "7z", "rar" })
                {
                    TestHarness.True(FindVerb(SfaClass(ext), "here") is not null,
                        $"{ext}：SystemFileAssociations 下缺少「解压到当前文件夹」，设为默认程序后菜单会消失");
                    TestHarness.True(FindVerb(SfaClass(ext), "own") is not null,
                        $"{ext}：SystemFileAssociations 下缺少「解压到同名文件夹」");
                }

                // 两处必须是同名子键，否则资源管理器会当成两个不同的项重复显示
                var a = FindVerb(".zip", "here");
                var b = FindVerb(SfaClass("zip"), "here");
                TestHarness.True(a is not null && b is not null && Path.GetFileName(a) == Path.GetFileName(b),
                    "两处挂载必须使用同名子键，否则右键菜单会出现两条一样的「解压到当前文件夹」");
            }
            finally { ContextMenuRegistrar.Unregister(); }
        });

        t.Run("右键菜单：「其他压缩命令」用 SubCommands + ExtendedSubCommandsKey 实现级联", () =>
        {
            registrar.Register(cascade: false);
            try
            {
                var entry = FindVerb("*", "more");
                TestHarness.True(entry is not null, "缺少「其他压缩命令」级联入口");
                if (entry is null) return;

                // 单写一个 SubMenu 值（1.0 版的写法）是无效的，必须成对出现这两个值
                TestHarness.True(ValueOf(entry, "MUIVerb") is { Length: > 0 }, "级联入口缺少 MUIVerb，菜单会显示成空文字");
                TestHarness.True(ValueOf(entry, "SubCommands") is not null, "缺少 SubCommands 值，级联不会展开");
                TestHarness.Equal("zzzip.menu.more", ValueOf(entry, "ExtendedSubCommandsKey"),
                    "ExtendedSubCommandsKey 应指向承载键");

                foreach (var item in ContextMenuRegistrar.MoreFileMenuItems())
                {
                    var path = FindVerb("zzzip.menu.more", item.KeyPart);
                    TestHarness.True(path is not null, $"级联子项 {item.Label} 未写入");
                    TestHarness.True(path is not null && ValueOf($@"{path}\command") is { Length: > 0 },
                        $"级联子项 {item.Label} 缺少 command");
                }
            }
            finally { ContextMenuRegistrar.Unregister(); }
        });

        t.Run("右键菜单：菜单文案与 360 对齐", () =>
        {
            var files = ContextMenuRegistrar.FileMenuItems(cascade: false).Select(f => f.Label).ToList();
            TestHarness.True(files.Any(l => l.Contains("添加到压缩文件")), "缺少「添加到压缩文件…」");
            TestHarness.True(files.Any(l => l.Contains("添加到 ZIP 压缩包")), "缺少「添加到 ZIP 压缩包」");
            TestHarness.True(files.Any(l => l.Contains("其他压缩命令")), "缺少「其他压缩命令」级联");

            var more = ContextMenuRegistrar.MoreFileMenuItems().Select(f => f.Label).ToList();
            TestHarness.True(more.Any(l => l.Contains("高压缩比")), "缺少「添加到高压缩比」");
            TestHarness.True(more.Any(l => l.Contains("单独的压缩包")), "缺少「压缩每个文件到单独的压缩包中」");
            TestHarness.True(more.Any(l => l.Contains("并邮件")), "缺少「添加到 ZIP 压缩包并邮件」");

            var archives = ContextMenuRegistrar.ArchiveMenuItems(cascade: false);
            var aLabels = archives.Select(a => a.Label).ToList();
            TestHarness.True(aLabels.Any(l => l.Contains("同名文件夹")), "缺少「解压到同名文件夹」");
            TestHarness.True(aLabels.Any(l => l.Contains("当前文件夹")), "缺少「解压到当前文件夹」");
            TestHarness.True(aLabels.Any(l => l.Contains("指定文件夹")), "缺少「解压到指定文件夹…」");

            TestHarness.Equal(ContextMenuRegistrar.Verbs.ExtractToOwn, archives[0].Verb,
                "压缩包菜单第一项应为「解压到同名文件夹」");
        });

        t.Run("右键菜单：层叠模式折叠为单项并撤下多余 verb", () =>
        {
            TestHarness.Equal(1, ContextMenuRegistrar.FileMenuItems(cascade: true).Count, "层叠下文件菜单应只剩 1 项");
            TestHarness.Equal(1, ContextMenuRegistrar.ArchiveMenuItems(cascade: true).Count, "层叠下压缩包菜单应只剩 1 项");

            registrar.Register(cascade: true);
            try
            {
                TestHarness.True(FindVerb("*", "add") is not null, "层叠下主入口应存在");
                TestHarness.True(FindVerb("*", "quickzip") is null, "层叠下不应保留「添加到 ZIP 压缩包」");
                TestHarness.True(FindVerb(".zip", "here") is null, "层叠下不应保留「解压到当前文件夹」");
                TestHarness.True(FindVerb(SfaClass("zip"), "here") is null,
                    "层叠下 SystemFileAssociations 里也不应保留「解压到当前文件夹」");
            }
            finally { ContextMenuRegistrar.Unregister(); }
        });

        // ------------------------------------------------------------ 可配置的菜单项

        t.Run("菜单设置：隐藏的项不写注册表，自定义文字生效", () =>
        {
            var settings = MenuSettings.Load();
            settings.File.Items.First(i => i.KeyPart == "quickzip").Visible = false;
            settings.File.Items.First(i => i.KeyPart == "add").CustomLabel = "打包成压缩包";

            try
            {
                registrar.Register(settings);

                var add = FindVerb("*", "add");
                TestHarness.True(add is not null, "显示中的项应被写入");
                TestHarness.Equal("打包成压缩包", ValueOf(add!), "自定义菜单文字未生效");
                TestHarness.True(FindVerb("*", "quickzip") is null, "已隐藏的项不应写进注册表");
            }
            finally
            {
                ContextMenuRegistrar.Unregister();
                MenuSettings.ResetToDefault();
            }
        });

        t.Run("菜单设置：调整顺序后键名序号随之改变", () =>
        {
            var settings = MenuSettings.Load();
            var file = settings.File.Items;
            var quick = file.First(i => i.KeyPart == "quickzip");
            file.Remove(quick);
            file.Insert(0, quick);          // 把「添加到 ZIP 压缩包」拖到第一

            try
            {
                registrar.Register(settings);
                TestHarness.True(FindVerb("*", "quickzip")?.EndsWith(@"\zzzip.01.quickzip") == true,
                    "顺序调整后「添加到 ZIP 压缩包」应变成 zzzip.01.quickzip");
                TestHarness.True(FindVerb("*", "add")?.EndsWith(@"\zzzip.02.add") == true,
                    "顺序调整后「添加到压缩文件…」应变成 zzzip.02.add");
            }
            finally
            {
                ContextMenuRegistrar.Unregister();
                MenuSettings.ResetToDefault();
            }
        });

        t.Run("菜单设置：置顶/置底写 Position=Top/Bottom", () =>
        {
            var settings = MenuSettings.Load();
            settings.Archive.Items.First(i => i.KeyPart == "to").Placement = MenuPlacement.Bottom;
            settings.File.Items.First(i => i.KeyPart == "add").Placement = MenuPlacement.Top;

            try
            {
                registrar.Register(settings);

                TestHarness.Equal("Bottom", ValueOf(FindVerb(".zip", "to")!, "Position"), "置底应写 Position=Bottom");
                TestHarness.Equal("Top", ValueOf(FindVerb("*", "add")!, "Position"), "置顶应写 Position=Top");
                TestHarness.True(ValueOf(FindVerb("*", "quickzip")!, "Position") is null,
                    "常规落位不应残留 Position 值");
            }
            finally
            {
                ContextMenuRegistrar.Unregister();
                MenuSettings.ResetToDefault();
            }
        });

        t.Run("菜单设置：单独分组把整段收进一个子菜单", () =>
        {
            var settings = MenuSettings.Load();
            settings.Archive.Submenu = true;

            try
            {
                registrar.Register(settings);

                var entry = FindVerb(".zip", "group");
                TestHarness.True(entry is not null, ".zip 上应只有一个分组入口");
                TestHarness.Equal("zzzip.menu.archive", ValueOf(entry!, "ExtendedSubCommandsKey"),
                    "分组入口应指向 zzzip.menu.archive");
                TestHarness.True(FindVerb(".zip", "here") is null, "分组后解压项不应再平铺在扩展名菜单上");
                TestHarness.True(FindVerb("zzzip.menu.archive", "here") is not null, "解压项应写进分组子菜单");
                TestHarness.True(FindVerb(SfaClass("zip"), "group") is not null,
                    "分组入口同样要挂到 SystemFileAssociations 上");
            }
            finally
            {
                ContextMenuRegistrar.Unregister();
                MenuSettings.ResetToDefault();
            }
        });

        t.Run("菜单设置：设置可持久化，重启后仍生效（含恢复默认）", () =>
        {
            try
            {
                var settings = MenuSettings.Load();
                settings.Archive.Submenu = true;
                settings.File.Items.First(i => i.KeyPart == "add").CustomLabel = "打包";
                settings.File.Items.First(i => i.KeyPart == "quickzip").Visible = false;
                settings.Archive.Items.First(i => i.KeyPart == "to").Placement = MenuPlacement.Top;
                registrar.Register(settings);

                var reloaded = MenuSettings.Load();
                TestHarness.True(reloaded.Archive.Submenu, "分组开关未持久化");
                TestHarness.Equal("打包", reloaded.File.Items.First(i => i.KeyPart == "add").CustomLabel, "自定义文字未持久化");
                TestHarness.False(reloaded.File.Items.First(i => i.KeyPart == "quickzip").Visible, "显隐未持久化");
                TestHarness.Equal(MenuPlacement.Top, reloaded.Archive.Items.First(i => i.KeyPart == "to").Placement,
                    "落位未持久化");
                TestHarness.True(reloaded.Archive.Items.Select((i, idx) => (i, idx))
                        .First(x => x.i.KeyPart == "here").idx == 1,
                    "顺序未持久化");

                MenuSettings.ResetToDefault();
                var reset = MenuSettings.Load();
                TestHarness.False(reset.Archive.Submenu, "恢复默认后不应仍处于分组状态");
                TestHarness.True(reset.File.Items.First(i => i.KeyPart == "quickzip").Visible, "恢复默认后隐藏项应恢复显示");
                TestHarness.True(reset.File.Items.First(i => i.KeyPart == "add").CustomLabel is null, "恢复默认后自定义文字应清掉");
            }
            finally
            {
                ContextMenuRegistrar.Unregister();
                MenuSettings.ResetToDefault();
            }
        });

        t.Run("右键菜单：卸载后无任何残留（含 1.0 版遗留的错误位置）", () =>
        {
            registrar.Register(cascade: false);
            TestHarness.True(ContextMenuRegistrar.IsInstalled, "注册后应处于已安装状态");

            ContextMenuRegistrar.Unregister();

            TestHarness.False(ContextMenuRegistrar.IsInstalled, "卸载后不应仍为已安装状态");
            TestHarness.True(KeyExists(OptKey) is false, "选项键未清理");
            TestHarness.True(FindVerb("*", "add") is null, "文件菜单键未清理");
            TestHarness.True(KeyExists($@"{ClassesRoot}\zzzip.menu.more") is false, "级联承载键未清理");
            TestHarness.True(KeyExists($@"{ClassesRoot}\zzzip.menu.file") is false, "分组承载键未清理");

            var leftovers = new List<string>();
            foreach (var host in new[] { "*", "Directory", "Drive" })
                foreach (var n in SubKeysOf($@"{ClassesRoot}\{host}\shell"))
                    if (n.StartsWith("zzzip.", StringComparison.OrdinalIgnoreCase)) leftovers.Add($"{host}:{n}");

            foreach (var ext in FormatRegistry.AllExtNames())
            {
                foreach (var n in SubKeysOf($@"{ClassesRoot}\.{ext}\shell"))
                    if (n.StartsWith("zzzip.", StringComparison.OrdinalIgnoreCase)) leftovers.Add($"shell:{ext}:{n}");
                foreach (var n in SubKeysOf($@"{ClassesRoot}\{SfaClass(ext)}\shell"))
                    if (n.StartsWith("zzzip.", StringComparison.OrdinalIgnoreCase)) leftovers.Add($"sfa:{ext}:{n}");
                if (KeyExists($@"{ClassesRoot}\zzzip.assoc.{ext}")) leftovers.Add("assoc:" + ext);
            }

            TestHarness.True(leftovers.Count == 0, "存在残留项：" + string.Join(", ", leftovers));
        });

        t.Run("右键菜单：卸载能清掉 1.0 版写错位置的键", () =>
        {
            // 复刻 1.0 版的两处错误写法
            using (Registry.CurrentUser.CreateSubKey(@"Software\Classes\*\shellex\ContextMenuHandlers\zzzip")) { }
            using (Registry.CurrentUser.CreateSubKey(@"Software\Classes\.zip\shellex\ContextMenuHandlers\zzzip")) { }
            using (var k = Registry.CurrentUser.CreateSubKey(@".zzzip.deadbeef\shell\add")) k.SetValue(null, "旧版误建");
            using (var k = Registry.CurrentUser.CreateSubKey($@".{JunkExt}")) { }

            ContextMenuRegistrar.Unregister();

            TestHarness.True(KeyExists(@"Software\Classes\*\shellex\ContextMenuHandlers\zzzip") is false,
                "旧版 shellex 残留未清除");
            TestHarness.True(KeyExists(@"Software\Classes\.zip\shellex\ContextMenuHandlers\zzzip") is false,
                "旧版扩展名 shellex 残留未清除");
            TestHarness.True(KeyExists(@".zzzip.deadbeef") is false, "HKCU 根下的 .zzzip.* 垃圾键未清除");
            TestHarness.True(KeyExists($@".{JunkExt}") is false, "HKCU 根下的 .ext 垃圾键未清除");
        });

        t.Run("右键菜单：选项可持久化并读回（层叠开关）", () =>
        {
            try
            {
                var r1 = new ContextMenuRegistrar(exe);
                r1.Register(cascade: true);
                TestHarness.True(r1.IsCascade, "层叠模式应被持久化");

                var r2 = new ContextMenuRegistrar(exe);
                TestHarness.True(r2.LoadOptions(), "新建实例应能读回层叠模式");
            }
            finally { ContextMenuRegistrar.Unregister(); }
        });

        RegisterAssociationTests(t);
    }


    /// <summary>
    /// 文件关联测试。用专用扩展名 <c>.zzziptest</c>，绝不动用户真实的 .zip 关联。
    /// 1.0 版的关联写到了 HKCU\.zip（漏了 Software\Classes 前缀），等于什么都没做。
    /// </summary>
    private static void RegisterAssociationTests(TestHarness t)
    {
        var exe = Path.Combine(Path.GetTempPath(), "zzzip-assoc-fake.exe");

        // 备份键摘在 Software\zzzip\AssocBackup 下，不会随 .ext 键一起被删。
        // 上一轮跑剩的记录会让「这个图标是我们写的吗」判断失真，先清干净再测。
        ClearTestBackupValues();

        t.Run("文件关联：写在 Software\\Classes\\.ext 下并指向自定义 ProgID", () =>
        {
            try
            {
                TestHarness.False(ContextMenuRegistrar.IsAssociated(TestExt), "前置条件：测试扩展名不应已关联");

                ContextMenuRegistrar.Associate(["." + TestExt], exe);

                TestHarness.True(ContextMenuRegistrar.IsAssociated(TestExt), "关联后 IsAssociated 应为真");
                TestHarness.Equal("zzzip.assoc." + TestExt,
                    ValueOf($@"{ClassesRoot}\.{TestExt}"), ".ext 默认值应指向我们的 ProgID");

                // 绝不能写到 HKCU 根下（1.0 版的 bug）
                TestHarness.True(KeyExists($".{TestExt}") is false,
                    "关联键写到了 HKCU 根下，缺少 Software\\Classes 前缀");

                // ProgID 必须完整，否则「打开方式」里没有图标、双击也起不来
                TestHarness.True(ValueOf($@"{ClassesRoot}\zzzip.assoc.{TestExt}") is { Length: > 0 },
                    "ProgID 缺少显示名");
                TestHarness.True(ValueOf($@"{ClassesRoot}\zzzip.assoc.{TestExt}\DefaultIcon") is { Length: > 0 },
                    "ProgID 缺少 DefaultIcon");
                var openCmd = ValueOf($@"{ClassesRoot}\zzzip.assoc.{TestExt}\shell\open\command");
                TestHarness.True(openCmd is not null && openCmd.Contains("\"%1\""), "ProgID 缺少 open 命令：" + openCmd);
            }
            finally { ContextMenuRegistrar.Dissociate(["." + TestExt]); }
        });

        t.Run("文件关联：解除后默认值清空且 ProgID 被删除", () =>
        {
            ContextMenuRegistrar.Associate(["." + TestExt], exe);
            ContextMenuRegistrar.Dissociate(["." + TestExt]);

            TestHarness.False(ContextMenuRegistrar.IsAssociated(TestExt), "解除后不应仍指向 zzzip");
            var after = ValueOf($@"{ClassesRoot}\.{TestExt}");
            TestHarness.True(after is null || !after.StartsWith("zzzip.assoc.", StringComparison.OrdinalIgnoreCase),
                "解除后默认值未清空：" + after);
            TestHarness.True(KeyExists($@"{ClassesRoot}\zzzip.assoc.{TestExt}") is false, "ProgID 未删除");
        });

        t.Run("文件关联：取消关联会还原用户原有的默认程序", () =>
        {
            // 模拟「用户原本把该扩展名关联到别的压缩软件」
            const string original = "ZZZipTestOther.zzziptest";
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey($@"{ClassesRoot}\.{TestExt}"))
                    k!.SetValue(null, original);

                ContextMenuRegistrar.Associate(["." + TestExt], exe);
                TestHarness.Equal("zzzip.assoc." + TestExt, ValueOf($@"{ClassesRoot}\.{TestExt}"),
                    "关联后默认值应指向 zzzip");

                ContextMenuRegistrar.Dissociate(["." + TestExt]);
                TestHarness.Equal(original, ValueOf($@"{ClassesRoot}\.{TestExt}"),
                    "取消关联后必须还原成用户原来的默认程序，而不是把默认值一删了事");
            }
            finally
            {
                TryDeleteKey($@"{ClassesRoot}\.{TestExt}");
            }
        });

        t.Run("文件关联：反复勾选再取消，仍还原成最初的原默认程序", () =>
        {
            const string original = "AnotherApp.zzziptest";
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey($@"{ClassesRoot}\.{TestExt}"))
                    k!.SetValue(null, original);

                // 勾选两次：第二次若把备份覆盖成自己的 ProgID，取消关联后会指向不存在的程序
                ContextMenuRegistrar.Associate(["." + TestExt], exe);
                ContextMenuRegistrar.Associate(["." + TestExt], exe);
                ContextMenuRegistrar.Dissociate(["." + TestExt]);

                TestHarness.Equal(original, ValueOf($@"{ClassesRoot}\.{TestExt}"),
                    "重复关联后取消，应还原成最初的原默认程序（备份不可被自我覆盖）");
            }
            finally
            {
                TryDeleteKey($@"{ClassesRoot}\.{TestExt}");
            }
        });

        t.Run("文件关联：卸载程序会重置仍指向 zzzip 的扩展名（不留下坏关联）", () =>
        {
            ContextMenuRegistrar.Associate(["." + TestExt], exe);
            TestHarness.True(ContextMenuRegistrar.IsAssociated(TestExt), "前置条件：应先完成关联");

            // 关联状态下执行卸载（选项对话框里「取消勾选集成」的场景）
            ContextMenuRegistrar.Unregister();

            TestHarness.False(ContextMenuRegistrar.IsAssociated(TestExt), "卸载后不应仍指向已删除的 ProgID");
            TestHarness.True(KeyExists($@"{ClassesRoot}\zzzip.assoc.{TestExt}") is false, "卸载后 ProgID 未清理");
        });

        // 用户实测反馈：关联之后双击压缩包会直接就地解压。根因是「默认动词」没人指定，
        // Windows 取合并列表里的第一个 verb，而 zzzip.here 按字母序排在最前。
        t.Run("文件关联：默认动词是「打开」，不是就地解压", () =>
        {
            try
            {
                ContextMenuRegistrar.Associate(["." + TestExt], exe);

                // ProgID 层：显式声明 open。不写这条，一旦该 ProgID 被系统采用，
                // 默认动作就会退化成某个解压项。
                TestHarness.Equal("open", ValueOf($@"{ClassesRoot}\zzzip.assoc.{TestExt}\shell"),
                    "ProgID 的 shell 默认值应为 open");

                // 扩展名层：真正决定双击动作的就是这一层
                TestHarness.Equal("zzzip.open", ValueOf($@"{ClassesRoot}\.{TestExt}\shell"),
                    "扩展名的默认动词应指向 zzzip 的「打开」");

                var openCmd = ValueOf($@"{ClassesRoot}\.{TestExt}\shell\zzzip.open\command");
                TestHarness.True(openCmd is not null, "缺少「打开」verb 的命令");
                TestHarness.True(openCmd!.Contains("\"%1\""), "「打开」应把文件路径交给主窗口：" + openCmd);
                TestHarness.False(openCmd.Contains("--verb="),
                    "「打开」不能带 --verb（那会变成执行某个解压动作而不是打开界面）：" + openCmd);
                TestHarness.Equal("打开", ValueOf($@"{ClassesRoot}\.{TestExt}\shell\zzzip.open"),
                    "菜单文字应为「打开」");
            }
            finally
            {
                ContextMenuRegistrar.Dissociate(["." + TestExt]);
                TryDeleteKey($@"{ClassesRoot}\.{TestExt}");
            }
        });

        t.Run("文件关联：取消关联会还原默认动词并收走「打开」", () =>
        {
            try
            {
                ContextMenuRegistrar.Associate(["." + TestExt], exe);
                TestHarness.Equal("zzzip.open", ValueOf($@"{ClassesRoot}\.{TestExt}\shell"),
                    "前置条件：应先认领默认动词");

                ContextMenuRegistrar.Dissociate(["." + TestExt]);

                TestHarness.True(ValueOf($@"{ClassesRoot}\.{TestExt}\shell") is null,
                    "取消关联后默认动词应清空，实际：" + ValueOf($@"{ClassesRoot}\.{TestExt}\shell"));
                TestHarness.False(KeyExists($@"{ClassesRoot}\.{TestExt}\shell\zzzip.open"),
                    "「打开」verb 未清理");
            }
            finally { TryDeleteKey($@"{ClassesRoot}\.{TestExt}"); }
        });

        t.Run("文件关联：抢占别的程序已指定的默认动词，取消关联时还回去", () =>
        {
            try
            {
                // 模拟 WinRAR / 7-Zip 之类已经占住了默认动词的位置
                using (var k = Registry.CurrentUser.CreateSubKey($@"{ClassesRoot}\.{TestExt}\shell"))
                    k!.SetValue(null, "SevenZip.here");

                ContextMenuRegistrar.Associate(["." + TestExt], exe);
                TestHarness.Equal("zzzip.open", ValueOf($@"{ClassesRoot}\.{TestExt}\shell"),
                    "用户勾选了「关联」，默认动词就该被 zzzip 接管");

                ContextMenuRegistrar.Dissociate(["." + TestExt]);
                TestHarness.Equal("SevenZip.here", ValueOf($@"{ClassesRoot}\.{TestExt}\shell"),
                    "取消关联后应把默认动词还给原来的程序");
            }
            finally { TryDeleteKey($@"{ClassesRoot}\.{TestExt}"); }
        });

        // 关联「看着成功、图标还是系统那张空白文档」——图标取自扩展名键这一层
        t.Run("文件关联：图标写在扩展名键上，取消关联后还原", () =>
        {
            try
            {
                ContextMenuRegistrar.Associate(["." + TestExt], exe);

                var icon = ValueOf($@"{ClassesRoot}\.{TestExt}\DefaultIcon");
                TestHarness.True(icon is not null && icon.Contains("zzzip-assoc-fake.exe"),
                    "扩展名图标应指向 zzzip：" + icon);

                ContextMenuRegistrar.Dissociate(["." + TestExt]);

                var after = ValueOf($@"{ClassesRoot}\.{TestExt}\DefaultIcon");
                TestHarness.True(after is null, "取消关联后图标应清空，实际：" + after);
            }
            finally
            {
                // Dissociate 必须调用：它负责清掉备份键里的记录，
                // 只删 .ext 会留下痕迹污染后续用例。
                ContextMenuRegistrar.Dissociate(["." + TestExt]);
                TryDeleteKey($@"{ClassesRoot}\.{TestExt}");
            }
        });

        t.Run("文件关联：抢占别的程序已设置的图标，取消关联时还回去", () =>
        {
            const string otherIcon = @"C:\Windows\System32\shell32.dll,5";
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey($@"{ClassesRoot}\.{TestExt}\DefaultIcon"))
                    k!.SetValue(null, otherIcon);

                ContextMenuRegistrar.Associate(["." + TestExt], exe);
                var icon = ValueOf($@"{ClassesRoot}\.{TestExt}\DefaultIcon");
                TestHarness.True(icon is not null && icon.Contains("zzzip-assoc-fake.exe"),
                    "接管后图标应指向 zzzip：" + icon);

                ContextMenuRegistrar.Dissociate(["." + TestExt]);
                TestHarness.Equal(otherIcon, ValueOf($@"{ClassesRoot}\.{TestExt}\DefaultIcon"),
                    "取消关联后应把图标还给原来的程序");
            }
            finally
            {
                ContextMenuRegistrar.Dissociate(["." + TestExt]);
                TryDeleteKey($@"{ClassesRoot}\.{TestExt}");
            }
        });
    }

    // ---------------------------------------------------------------- 注册表读取辅助

    private static string? ValueOf(string path, string? name = null)
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(path);
            return k?.GetValue(name) as string;
        }
        catch { return null; }
    }

    private static bool KeyExists(string path)
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(path);
            return k is not null;
        }
        catch { return false; }
    }

    /// <summary>删除测试期间临时造出来的键，避免污染用户注册表。</summary>
    private static void TryDeleteKey(string path)
    {
        try { Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false); }
        catch { /* 删不掉也不该让测试失败 */ }
    }

    /// <summary>
    /// 清掉备份键里属于测试扩展名的记录。
    /// 备份记录挂在 <c>Software\zzzip\AssocBackup</c> 下，不随 <c>.ext</c> 键一起删；
    /// 残留会让下一个用例误判「这个默认动词/图标是我们写过的」。
    /// </summary>
    private static void ClearTestBackupValues()
    {
        try
        {
            using var bk = Registry.CurrentUser.OpenSubKey(OptKey + @"\AssocBackup", writable: true);
            if (bk is null) return;
            foreach (var name in new[] { TestExt, TestExt + "|verb", TestExt + "|icon" })
                bk.DeleteValue(name, throwOnMissingValue: false);
        }
        catch { /* 备份键不存在时无需处理 */ }
    }

    private static string[] SubKeysOf(string path)
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(path);
            return k?.GetSubKeyNames() ?? [];
        }
        catch { return []; }
    }
}
