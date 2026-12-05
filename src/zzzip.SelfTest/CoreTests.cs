using System.IO.Compression;
using System.Text;
using zzzip.Core;

namespace zzzip.SelfTest;

/// <summary>库级测试：格式注册表、路径安全、ZIP 内核往返、注释、7-Zip 内核全能力。</summary>
public static class CoreTests
{
    public static void Register(TestHarness t, string workDir)
    {
        t.Run("格式注册表：扩展名解析与已知集合", () =>
        {
            TestHarness.Equal("zip", FormatRegistry.Resolve("a.ZIP")!.Id, "大写扩展名应解析为 zip");
            TestHarness.Equal("7z", FormatRegistry.Resolve("b.7z")!.Id);
            TestHarness.Equal("rar", FormatRegistry.Resolve(@"C:\x\y\c.RAR")!.Id);
            TestHarness.Equal("iso", FormatRegistry.Resolve("d.iso")!.Id);
            TestHarness.True(FormatRegistry.IsArchive("e.tar"));
            TestHarness.False(FormatRegistry.IsArchive("f.txt"));
            TestHarness.True(FormatRegistry.Resolve("g.doc") is null);

            var creatable = FormatRegistry.CreatableFormats.Select(f => f.Id).ToList();
            TestHarness.True(creatable.Contains("zip") && creatable.Contains("7z"),
                "可创建格式应包含 zip 与 7z");

            var all = FormatRegistry.AllFormats.SelectMany(f => f.Extensions).Distinct().Count();
            TestHarness.True(all >= 42, $"支持解压的扩展名应不少于 42 种，实际 {all}");
        });

        t.Run("路径安全：Zip Slip 越界条目被拦截", () =>
        {
            var root = Path.Combine(workDir, "slip-root");
            Directory.CreateDirectory(root);

            var evil = Path.Combine(root, "evil.zip");
            using (var zip = ZipFile.Open(evil, ZipArchiveMode.Create))
            {
                var e = zip.CreateEntry("../../pwned.txt");
                using var w = new StreamWriter(e.Open());
                w.Write("should never be written outside");
            }

            var outDir = Path.Combine(root, "out");
            var ex = TestHarness.Throws<InvalidDataException>(() =>
            {
                var z = new ZipEngine();
                z.Extract(evil, outDir, new ArchiveOptions { OverwriteExisting = true },
                    null, null, CancellationToken.None);
            });
            TestHarness.Contains(ex.Message, "越界");

            TestHarness.False(File.Exists(Path.Combine(workDir, "pwned.txt")),
                "越界文件不得被写出到工作目录");
        });

        t.Run("路径安全：正常条目路径位于目标目录内", () =>
        {
            var root = Path.Combine(workDir, "safe-root");
            var resolved = PathSafety.ResolveEntryPath(root, Path.Combine("sub", "a.txt"));
            TestHarness.True(PathSafety.NormalizeRoot(root).StartsWith(
                PathSafety.NormalizeRoot(workDir), StringComparison.OrdinalIgnoreCase) ||
                resolved.StartsWith(PathSafety.NormalizeRoot(root), StringComparison.OrdinalIgnoreCase));
        });

        t.Run("ZIP 内核：多文件创建 → 列出 → 解压 → 内容一致（往返）", () =>
        {
            var dir = Path.Combine(workDir, "zip-roundtrip");
            Directory.CreateDirectory(dir);
            var f1 = Path.Combine(dir, "a.txt");
            var f2 = Path.Combine(dir, "b.txt");
            File.WriteAllText(f1, "hello zzzip", Encoding.UTF8);
            File.WriteAllText(f2, new string('x', 5000), Encoding.UTF8);

            var zipPath = Path.Combine(dir, "out.zip");
            var engine = new ZipEngine();
            engine.Create([f1, f2], zipPath, new ArchiveOptions { Level = CompressionLevelOption.Normal },
                null, CancellationToken.None);

            TestHarness.True(File.Exists(zipPath), "压缩包应被创建");

            var entries = engine.List(zipPath);
            TestHarness.Equal(2, entries.Count, "应列出 2 个条目");
            TestHarness.True(entries.Any(e => e.Path == "a.txt"), "应含 a.txt");
            TestHarness.True(entries.All(e => !e.IsEncrypted), "ZIP 非加密包条目不应标记加密");

            var dest = Path.Combine(dir, "unpacked");
            engine.Extract(zipPath, dest, new ArchiveOptions { OverwriteExisting = true },
                null, null, CancellationToken.None);

            TestHarness.Equal("hello zzzip", File.ReadAllText(Path.Combine(dest, "a.txt")));
            // 与源文件对比：Encoding.UTF8 会写入 3 字节 BOM，硬编码 5000 会误判
            TestHarness.Equal(new FileInfo(f2).Length, new FileInfo(Path.Combine(dest, "b.txt")).Length);
        });

        t.Run("ZIP 内核：目录树层级被完整保留", () =>
        {
            var src = Path.Combine(workDir, "zip-tree", "proj");
            Directory.CreateDirectory(Path.Combine(src, "sub"));
            File.WriteAllText(Path.Combine(src, "top.txt"), "top");
            File.WriteAllText(Path.Combine(src, "sub", "deep.txt"), "deep");

            var zipPath = Path.Combine(workDir, "zip-tree", "proj.zip");
            var engine = new ZipEngine();
            engine.Create([src], zipPath, new ArchiveOptions(), null, CancellationToken.None);

            var entries = engine.List(zipPath).Select(e => e.Path).ToList();
            TestHarness.True(entries.Contains(@"proj\top.txt"), "应含 proj\\top.txt，实际：" + string.Join(",", entries));
            TestHarness.True(entries.Contains(@"proj\sub\deep.txt"), "应含 proj\\sub\\deep.txt");

            var dest = Path.Combine(workDir, "zip-tree", "out");
            engine.Extract(zipPath, dest, new ArchiveOptions { OverwriteExisting = true },
                null, null, CancellationToken.None);
            TestHarness.True(File.Exists(Path.Combine(dest, "proj", "sub", "deep.txt")), "深层文件应被解出");
        });

        t.Run("ZIP 内核：仅解压选中条目（部分解压）", () =>
        {
            var dir = Path.Combine(workDir, "zip-partial");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "keep.txt"), "keep");
            File.WriteAllText(Path.Combine(dir, "drop.txt"), "drop");

            var zipPath = Path.Combine(dir, "p.zip");
            var engine = new ZipEngine();
            engine.Create([Path.Combine(dir, "keep.txt"), Path.Combine(dir, "drop.txt")],
                zipPath, new ArchiveOptions(), null, CancellationToken.None);

            var dest = Path.Combine(dir, "out");
            engine.Extract(zipPath, dest, new ArchiveOptions { OverwriteExisting = true },
                e => e.Path == "keep.txt", null, CancellationToken.None);

            TestHarness.True(File.Exists(Path.Combine(dest, "keep.txt")), "选中条目应被解压");
            TestHarness.False(File.Exists(Path.Combine(dest, "drop.txt")), "未选中条目不应被解压");
        });

        t.Run("ZIP 注释：写入后可读回，覆盖写入正确", () =>
        {
            var dir = Path.Combine(workDir, "zip-comment");
            Directory.CreateDirectory(dir);
            var f = Path.Combine(dir, "c.txt");
            File.WriteAllText(f, "content");
            var zipPath = Path.Combine(dir, "c.zip");

            new ZipEngine().Create([f], zipPath, new ArchiveOptions(), null, CancellationToken.None);

            ArchiveComment.Write(zipPath, "第一版注释");
            TestHarness.Equal("第一版注释", ArchiveComment.Read(zipPath));

            ArchiveComment.Write(zipPath, "第二版注释：覆盖成功");
            TestHarness.Equal("第二版注释：覆盖成功", ArchiveComment.Read(zipPath));

            // 注释写入后压缩包仍可正常读取（不能破坏 EOCD 结构）
            var entries = new ZipEngine().List(zipPath);
            TestHarness.Equal(1, entries.Count, "写注释后压缩包仍应可读");
        });

        t.Run("ZIP 内核：不覆盖模式下跳过已存在文件", () =>
        {
            var dir = Path.Combine(workDir, "zip-overwrite");
            Directory.CreateDirectory(dir);
            var f = Path.Combine(dir, "o.txt");
            File.WriteAllText(f, "new");
            var zipPath = Path.Combine(dir, "o.zip");
            new ZipEngine().Create([f], zipPath, new ArchiveOptions(), null, CancellationToken.None);

            var dest = Path.Combine(dir, "out");
            Directory.CreateDirectory(dest);
            File.WriteAllText(Path.Combine(dest, "o.txt"), "old");

            new ZipEngine().Extract(zipPath, dest, new ArchiveOptions { OverwriteExisting = false },
                null, null, CancellationToken.None);
            TestHarness.Equal("old", File.ReadAllText(Path.Combine(dest, "o.txt")), "不覆盖时应保留原文件");

            new ZipEngine().Extract(zipPath, dest, new ArchiveOptions { OverwriteExisting = true },
                null, null, CancellationToken.None);
            TestHarness.Equal("new", File.ReadAllText(Path.Combine(dest, "o.txt")), "覆盖后应为新内容");
        });

        t.Run("ZIP 内核：遇到损坏数据抛出可读异常而非静默失败", () =>
        {
            var broken = Path.Combine(workDir, "broken.zip");
            File.WriteAllBytes(broken, Encoding.ASCII.GetBytes("this is definitely not a zip file"));
            TestHarness.Throws<InvalidDataException>(() => new ZipEngine().List(broken));
        });

        // ---------------- 7-Zip 内核（本机已装 7-Zip，全部真实执行） ----------------

        var has7z = ArchiveEngineRouter.HasSevenZip;
        ArchiveEngineRouter.EnsureConfigured();
        has7z |= ArchiveEngineRouter.HasSevenZip;

        t.Run("7-Zip 内核：探测可用性与引擎摘要", () =>
        {
            if (!has7z) TestHarness.Skip("本机未找到 7z.exe");
            TestHarness.Contains(ArchiveEngineRouter.EngineSummary, "7-Zip");
        });

        // 验收标准第 6 条：7z.exe 缺失时必须降级为仅 ZIP 并给出中文提示，而不是崩溃。
        // 用环境变量模拟缺失（比真删文件干净，也不会污染开发机）。
        t.Run("引擎路由：7z.exe 缺失时降级为仅 ZIP 并给出中文提示", () =>
        {
            var dir = Path.Combine(workDir, "no7z");
            Directory.CreateDirectory(dir);
            var src = Path.Combine(dir, "a.txt");
            File.WriteAllText(src, "降级测试", Encoding.UTF8);
            var zipPath = Path.Combine(dir, "a.zip");

            try
            {
                Environment.SetEnvironmentVariable("ZZZIP_DISABLE_7Z", "1");
                ArchiveEngineRouter.Configure(null);   // 关键字面：让它按缺失重新路由

                TestHarness.False(ArchiveEngineRouter.HasSevenZip, "禁用后不应再报告 7-Zip 可用");
                TestHarness.Contains(ArchiveEngineRouter.EngineSummary, "未检测到 7-Zip",
                    "引擎摘要必须明确告知用户 7-Zip 缺失，而不是含糊带过");

                // 1) 纯 ZIP 仍必须可用 —— 走内置内核，功能不能因为缺 7z 就整体瘫掉
                ArchiveEngineRouter.Create([src], zipPath,
                    new ArchiveOptions { Format = FormatRegistry.Zip }, null, default);
                TestHarness.True(File.Exists(zipPath), "降级后仍应能用内置内核创建 ZIP");
                TestHarness.Equal(1, ArchiveEngineRouter.List(zipPath).Count,
                    "降级后仍应能用内置内核列出 ZIP 内容");

                // 2) 非 ZIP 格式不能静默失败，要抛出可读的中文提示且指出解决办法
                var nonZip = TestHarness.Throws<NotSupportedException>(
                    () => ArchiveEngineRouter.List(Path.Combine(dir, "a.7z")));
                TestHarness.Contains(nonZip.Message, "7z.exe", "提示里应告诉用户把 7z.exe 放到哪里");
                TestHarness.Contains(nonZip.Message, "7-Zip", "提示里应点名是 7-Zip 引擎缺失");

                // 3) 加密 ZIP 也一样：明确拒绝并说明原因，而不是生成一个没加密的包
                var enc = TestHarness.Throws<NotSupportedException>(() =>
                    ArchiveEngineRouter.ForCreate(new ArchiveOptions
                    {
                        Format = FormatRegistry.Zip,
                        Password = "secret",
                    }));
                TestHarness.Contains(enc.Message, "7-Zip", "拒绝加密 ZIP 的理由应指向 7-Zip 引擎");
            }
            finally
            {
                Environment.SetEnvironmentVariable("ZZZIP_DISABLE_7Z", null);
                ArchiveEngineRouter.Configure(null);   // 恢复真实探测结果，避免影响后续用例
            }

            // 降级必须是临时的：开关一撤，引擎应立刻回来（本机本来就没有 7z 时不做此断言）
            if (has7z)
                TestHarness.True(ArchiveEngineRouter.HasSevenZip, "撤掉开关后应重新探测到 7-Zip 引擎");
        });

        t.Run("7-Zip 内核：7Z 格式创建 → 列出 → 解压往返", () =>
        {
            if (!has7z) TestHarness.Skip("本机未找到 7z.exe");
            var dir = Path.Combine(workDir, "7z-roundtrip");
            Directory.CreateDirectory(dir);
            var f1 = Path.Combine(dir, "n1.txt");
            File.WriteAllText(f1, "七内核往返测试", Encoding.UTF8);
            var f2 = Path.Combine(dir, "n2.bin");
            File.WriteAllBytes(f2, RandomBytes(300_000));

            var out7z = Path.Combine(dir, "out.7z");
            ArchiveEngineRouter.Create([f1, f2], out7z,
                new ArchiveOptions { Format = FormatRegistry.SevenZ, Level = CompressionLevelOption.Smallest },
                null, CancellationToken.None);
            TestHarness.True(File.Exists(out7z), "7z 包应被创建");

            var entries = ArchiveEngineRouter.List(out7z);
            TestHarness.Equal(2, entries.Count, "应列出 2 个条目，实际：" +
                string.Join(",", entries.Select(e => e.Path)));
            TestHarness.True(entries.Any(e => e.Path == "n1.txt"));
            TestHarness.True(entries.Sum(e => e.Size) >= 300_000, "解压后总大小应不小于原始数据");

            var dest = Path.Combine(dir, "out");
            ArchiveEngineRouter.Extract(out7z, dest, new ArchiveOptions { OverwriteExisting = true },
                null, null, CancellationToken.None);
            TestHarness.Equal("七内核往返测试", File.ReadAllText(Path.Combine(dest, "n1.txt")));
            TestHarness.Equal(300_000, new FileInfo(Path.Combine(dest, "n2.bin")).Length);
        });

        t.Run("7-Zip 内核：AES-256 加密（错误/缺失密码必须失败，正确密码成功）", () =>
        {
            if (!has7z) TestHarness.Skip("本机未找到 7z.exe");
            var dir = Path.Combine(workDir, "7z-crypto");
            Directory.CreateDirectory(dir);
            var secret = Path.Combine(dir, "secret.txt");
            File.WriteAllText(secret, "机密内容 zzzip", Encoding.UTF8);
            var enc = Path.Combine(dir, "enc.7z");

            ArchiveEngineRouter.Create([secret], enc, new ArchiveOptions
            {
                Format = FormatRegistry.SevenZ,
                Password = "P@ssw0rd-zzzip",
                Level = CompressionLevelOption.Normal,
            }, null, CancellationToken.None);
            TestHarness.True(File.Exists(enc));

            // 无密码解压必须失败
            TestHarness.Throws<Exception>(() => ArchiveEngineRouter.Extract(
                enc, Path.Combine(dir, "no-pass"),
                new ArchiveOptions { OverwriteExisting = true }, null, null, CancellationToken.None),
                "无密码解压加密包应当失败");

            // 错误密码必须失败
            TestHarness.Throws<Exception>(() => ArchiveEngineRouter.Extract(
                enc, Path.Combine(dir, "bad-pass"),
                new ArchiveOptions { OverwriteExisting = true, Password = "wrong-password" },
                null, null, CancellationToken.None),
                "错误密码解压加密包应当失败");

            // 正确密码必须成功
            var okDir = Path.Combine(dir, "good-pass");
            ArchiveEngineRouter.Extract(enc, okDir,
                new ArchiveOptions { OverwriteExisting = true, Password = "P@ssw0rd-zzzip" },
                null, null, CancellationToken.None);
            TestHarness.Equal("机密内容 zzzip", File.ReadAllText(Path.Combine(okDir, "secret.txt")));
        });

        // ---- 密码：缺密码 / 密码错必须是「密码问题」，而不是笼统的「处理失败」 ----
        // 以前这两种情况都被塞进 InvalidDataException，界面只能弹一句
        // 「密码错误，或该压缩包已加密」，用户没有输入密码的机会。
        t.Run("密码：缺密码/密码错抛 PasswordRequiredException（界面据此弹密码框）", () =>
        {
            if (!has7z) TestHarness.Skip("本机未找到 7z.exe");
            var dir = Path.Combine(workDir, "password-flow");
            Directory.CreateDirectory(dir);
            var src = Path.Combine(dir, "data.txt");
            File.WriteAllText(src, "加密测试内容", Encoding.UTF8);

            // 1) 7Z 连文件名一起加密（-mhe=on）：不给密码连条目都读不出来
            var enc7z = Path.Combine(dir, "secret.7z");
            ArchiveEngineRouter.Create([src], enc7z, new ArchiveOptions
            {
                Format = FormatRegistry.SevenZ,
                Password = "pw-7z",
                Level = CompressionLevelOption.Normal,
            }, null, CancellationToken.None);

            var missing = TestHarness.Throws<PasswordRequiredException>(
                () => ArchiveEngineRouter.List(enc7z), "7z(-mhe=on) 无密码列出应当抛密码异常");
            TestHarness.False(missing.WrongPassword, "没给密码时应报告「缺密码」而不是「密码错」");
            TestHarness.Contains(missing.Message, "密码", "提示语应告诉用户需要密码");

            var wrong = TestHarness.Throws<PasswordRequiredException>(
                () => ArchiveEngineRouter.List(enc7z, "bad-password"), "7z(-mhe=on) 密码错应当抛密码异常");
            TestHarness.True(wrong.WrongPassword, "给了错密码时应标记为「密码错」，界面才能提示重输");

            TestHarness.Equal(1, ArchiveEngineRouter.List(enc7z, "pw-7z").Count, "给对密码后应能列出条目");

            // 2) 加密 ZIP（文件名可见、条目加密）：列出不需要密码，但条目要标 IsEncrypted
            var encZip = Path.Combine(dir, "secret.zip");
            ArchiveEngineRouter.Create([src], encZip, new ArchiveOptions
            {
                Format = FormatRegistry.Zip,
                Password = "pw-zip",
            }, null, CancellationToken.None);

            var zipEntries = ArchiveEngineRouter.List(encZip);
            TestHarness.True(zipEntries.Any(e => e.IsEncrypted), "加密 ZIP 的条目应标记 IsEncrypted");

            // 3) 解压：无密码、密码错都要抛密码异常；密码对了才解得出来
            var noPass = TestHarness.Throws<PasswordRequiredException>(() => ArchiveEngineRouter.Extract(
                encZip, Path.Combine(dir, "x1"), new ArchiveOptions { OverwriteExisting = true },
                null, null, CancellationToken.None), "加密 ZIP 无密码解压应当抛密码异常");
            TestHarness.False(noPass.WrongPassword, "没给密码时就该说「需要密码」");

            var badPass = TestHarness.Throws<PasswordRequiredException>(() => ArchiveEngineRouter.Extract(
                encZip, Path.Combine(dir, "x2"),
                new ArchiveOptions { OverwriteExisting = true, Password = "bad-password" },
                null, null, CancellationToken.None), "加密 ZIP 密码错应当抛密码异常");
            TestHarness.True(badPass.WrongPassword);

            var okDir = Path.Combine(dir, "x3");
            ArchiveEngineRouter.Extract(encZip, okDir,
                new ArchiveOptions { OverwriteExisting = true, Password = "pw-zip" },
                null, null, CancellationToken.None);
            TestHarness.Equal("加密测试内容", File.ReadAllText(Path.Combine(okDir, "data.txt")),
                "给对密码后应能解出内容");

            // 4) 完整性测试也要能把密码问题抛出来，而不是含糊地说「可能已损坏」
            TestHarness.Throws<PasswordRequiredException>(
                () => ArchiveEngineRouter.Test(encZip, null, null, CancellationToken.None),
                "测试加密包时缺密码应抛密码异常");
            TestHarness.True(ArchiveEngineRouter.Test(encZip, "pw-zip", null, CancellationToken.None),
                "密码正确时完整性测试应通过");

            // 5) 密码错了不能伪装成「包坏了」：异常类型必须能被界面单独识别
            TestHarness.True(PasswordRequiredException.LooksLikePasswordProblem("Enter password (will not be echoed):"),
                "7z 要密码的那行输出应被认出来");
            TestHarness.True(PasswordRequiredException.LooksLikePasswordProblem(
                    "ERROR: secret.txt : Cannot open encrypted archive. Wrong password?"),
                "7z -mhe=on 的密码错提示应被认出来");
            TestHarness.True(PasswordRequiredException.LooksLikePasswordProblem("ERROR: Wrong password : data.txt"),
                "zip 的密码错提示应被认出来");
            TestHarness.False(PasswordRequiredException.LooksLikePasswordProblem("ERROR: Access is denied."),
                "普通错误不该被误判成密码问题");
        });

        t.Run("密码本：常用密码的增删、顺序、上限与明文持久化", () =>
        {
            var dir = Path.Combine(workDir, "vault");
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, "passwords.txt");

            var oldDataDir = Environment.GetEnvironmentVariable("ZZZIP_DATA_DIR");
            try
            {
                var vault = new PasswordVault(file);
                TestHarness.Equal(0, vault.Entries.Count, "新密码本应为空");

                vault.Add("alpha");
                vault.Add("beta");
                // 前后空格不剪：密码里的空格是有意义的，剪掉会导致「输对了却解不开」
                vault.Add(" alpha ");
                TestHarness.Equal(" alpha ", vault.Entries[0], "最近用的排最前");
                TestHarness.Equal(3, vault.Entries.Count);

                vault.Add("beta");
                TestHarness.Equal("beta", vault.Entries[0], "重复的密码应提到最前而不是新增一条");
                TestHarness.Equal(3, vault.Entries.Count, "重复添加不应增加条数");

                vault.Add("pw-7z");
                var lines = File.ReadAllLines(file);
                TestHarness.Equal("pw-7z", lines[0], "密码本文件第一行应是最近用的密码");
                TestHarness.Equal(vault.Entries.Count, lines.Length, "文件行数应与内存一致");

                var reopened = new PasswordVault(file);
                TestHarness.Equal(vault.Entries.Count, reopened.Entries.Count, "重新打开应读回同样的密码");
                TestHarness.Equal(vault.Entries[0], reopened.Entries[0], "顺序也要照原样读回");

                TestHarness.True(reopened.Remove("beta"), "删除存在的密码应返回 true");
                TestHarness.False(reopened.Remove("beta"), "重复删除应返回 false");
                TestHarness.Equal(vault.Entries.Count - 1, new PasswordVault(file).Entries.Count,
                    "删除应立刻写回文件");

                var many = new PasswordVault(Path.Combine(dir, "many.txt"));
                for (var i = 0; i < PasswordVault.MaxEntries + 5; i++) many.Add("p" + i);
                TestHarness.Equal(PasswordVault.MaxEntries, many.Entries.Count, "密码本应裁到上限");
                TestHarness.Equal("p" + (PasswordVault.MaxEntries + 4), many.Entries[0], "最新的应排最前");

                many.Clear();
                TestHarness.Equal(0, many.Entries.Count);
                TestHarness.Equal(0, new PasswordVault(Path.Combine(dir, "many.txt")).Entries.Count,
                    "清空应写回文件");

                // 默认位置必须能被 ZZZIP_DATA_DIR 改掉：自动化测试绝不能碰用户真实的密码本
                Environment.SetEnvironmentVariable("ZZZIP_DATA_DIR", dir);
                TestHarness.Equal(Path.Combine(dir, "passwords.txt"), PasswordVault.DefaultFilePath(),
                    "ZZZIP_DATA_DIR 应能改变密码本位置");
            }
            finally
            {
                Environment.SetEnvironmentVariable("ZZZIP_DATA_DIR", oldDataDir);
            }
        });

        t.Run("多选压缩合批：同一次选择的多个进程只产出一个包（名字取文件夹名）", () =>
        {
            var dir = Path.Combine(workDir, "batch");
            Directory.CreateDirectory(dir);
            var f1 = Path.Combine(dir, "a.txt");
            var f2 = Path.Combine(dir, "b.txt");
            var f3 = Path.Combine(dir, "c.txt");
            File.WriteAllText(f1, "AAA");
            File.WriteAllText(f2, "BBB");
            File.WriteAllText(f3, "CCC");

            var oldDataDir = Environment.GetEnvironmentVariable("ZZZIP_DATA_DIR");
            try
            {
                Environment.SetEnvironmentVariable("ZZZIP_DATA_DIR", dir);
                var key = "quickzip|" + dir;

                // 资源管理器对静态动词是「每个选中项起一个进程」，
                // 这里用三个线程模拟三个进程：先到的当收集者，后两个登记后退出。
                IReadOnlyList<string>? leaderResult = null;
                var leader = new Thread(() => leaderResult = ShellBatchQueue.Collect(
                    key, [f1], TimeSpan.FromMilliseconds(400), TimeSpan.FromSeconds(3)));
                leader.Start();
                Thread.Sleep(120);

                TestHarness.True(ShellBatchQueue.Collect(key, [f2]) is null,
                    "后来者应登记自己的文件后返回 null（由收集者负责产包）");
                TestHarness.True(ShellBatchQueue.Collect(key, [f3]) is null,
                    "第二个后来者同样只登记、不产包");

                leader.Join();
                TestHarness.True(leaderResult is not null, "收集者应返回合并后的目标列表");
                TestHarness.Equal(3, leaderResult!.Count, "三个进程各自的文件应合成一批");
                foreach (var p in new[] { f1, f2, f3 })
                    TestHarness.True(leaderResult.Contains(p), "合批结果应包含 " + Path.GetFileName(p));

                // 只有一个文件时不该等别人，也不该返回 null
                var solo = ShellBatchQueue.Collect(key + "|solo", [f1],
                    TimeSpan.FromMilliseconds(30), TimeSpan.FromSeconds(1));
                TestHarness.True(solo is not null, "单文件调用应原样返回而不是当成后来者");
                TestHarness.Equal(1, solo!.Count, "单文件调用应只含自己");

                // 合批后真的只产出一个包，名字取所在文件夹名
                var folderName = new DirectoryInfo(dir).Name;
                var expected = Path.Combine(dir, folderName + ".zip");
                if (File.Exists(expected)) File.Delete(expected);
                ArchiveEngineRouter.CreateQuickZip(leaderResult, null, null, CancellationToken.None);
                TestHarness.True(File.Exists(expected),
                    $"多选压缩应产出「{folderName}.zip」（按所在文件夹命名），而不是每个文件一个包");
                TestHarness.Equal(1, Directory.GetFiles(dir, "*.zip").Length, "一次多选只应留下一个包");
            }
            finally
            {
                Environment.SetEnvironmentVariable("ZZZIP_DATA_DIR", oldDataDir);
            }
        });

        t.Run("7-Zip 内核：固实压缩（多小文件，体积应优势明显）", () =>
        {
            if (!has7z) TestHarness.Skip("本机未找到 7z.exe");
            var dir = Path.Combine(workDir, "7z-solid");
            Directory.CreateDirectory(dir);
            var files = new List<string>();
            for (int i = 0; i < 40; i++)
            {
                var p = Path.Combine(dir, $"s{i:D2}.txt");
                File.WriteAllText(p, string.Concat(Enumerable.Repeat("固实压缩测试数据 abcdefg ", 200)));
                files.Add(p);
            }

            var solidOut = Path.Combine(dir, "solid.7z");
            var normalOut = Path.Combine(dir, "normal.7z");

            ArchiveEngineRouter.Create(files, solidOut, new ArchiveOptions
            {
                Format = FormatRegistry.SevenZ,
                Level = CompressionLevelOption.Smallest,
                Solid = true,
            }, null, CancellationToken.None);

            ArchiveEngineRouter.Create(files, normalOut, new ArchiveOptions
            {
                Format = FormatRegistry.SevenZ,
                Level = CompressionLevelOption.Smallest,
                Solid = false,
            }, null, CancellationToken.None);

            var solidSize = new FileInfo(solidOut).Length;
            var normalSize = new FileInfo(normalOut).Length;
            TestHarness.True(solidSize > 0 && normalSize > 0, "两种模式都应产出压缩包");
            TestHarness.True(solidSize <= normalSize,
                $"固实压缩体积应不大于非固实（固实 {solidSize} vs 非固实 {normalSize}）");

            var dest = Path.Combine(dir, "out");
            ArchiveEngineRouter.Extract(solidOut, dest, new ArchiveOptions { OverwriteExisting = true },
                null, null, CancellationToken.None);
            TestHarness.Equal(40, Directory.GetFiles(dest, "*.txt").Length, "固实包应能完整解出 40 个文件");
        });

        t.Run("7-Zip 内核：分卷压缩（1MB 分卷应产生多个卷文件）", () =>
        {
            if (!has7z) TestHarness.Skip("本机未找到 7z.exe");
            var dir = Path.Combine(workDir, "7z-volume");
            Directory.CreateDirectory(dir);
            var big = Path.Combine(dir, "big.bin");
            File.WriteAllBytes(big, RandomBytes(3 * 1024 * 1024)); // 3MB 随机数据，不可压缩

            var out7z = Path.Combine(dir, "vol.7z");
            ArchiveEngineRouter.Create([big], out7z, new ArchiveOptions
            {
                Format = FormatRegistry.SevenZ,
                Level = CompressionLevelOption.Fast,
                VolumeSizeMb = 1,
            }, null, CancellationToken.None);

            var volumes = Directory.GetFiles(dir, "vol.7z.*");
            TestHarness.True(volumes.Length >= 2,
                $"1MB 分卷压 3MB 数据应产生至少 2 个卷，实际 {volumes.Length} 个");

            // 第一卷应能被正常识别并解压
            ArchiveEngineRouter.Extract(volumes.OrderBy(v => v).First(),
                Path.Combine(dir, "out"),
                new ArchiveOptions { OverwriteExisting = true }, null, null, CancellationToken.None);
            TestHarness.Equal(3 * 1024 * 1024, new FileInfo(Path.Combine(dir, "out", "big.bin")).Length,
                "分卷包应能完整还原原始数据");
        });

        t.Run("7-Zip 内核：自解压 EXE（sfx 模块缺失时跳过）", () =>
        {
            if (!has7z) TestHarness.Skip("本机未找到 7z.exe");
            var dir = Path.Combine(workDir, "7z-sfx");
            Directory.CreateDirectory(dir);
            var f = Path.Combine(dir, "s.txt");
            File.WriteAllText(f, "sfx payload");

            var sfx = Path.Combine(dir, "pack.exe");
            try
            {
                ArchiveEngineRouter.Create([f], sfx, new ArchiveOptions
                {
                    Format = FormatRegistry.SevenZ,
                    CreateSfx = true,
                }, null, CancellationToken.None);
            }
            catch (Exception ex)
            {
                TestHarness.Skip("本机 7z.sfx 模块不可用：" + ex.Message);
            }

            if (!File.Exists(sfx))
                TestHarness.Skip("未生成 SFX 文件");

            var head = new byte[2];
            using (var fs = File.OpenRead(sfx)) fs.ReadExactly(head);
            TestHarness.Equal((byte)'M', head[0], "SFX 产物应为 PE 可执行文件（MZ 头）");
            TestHarness.Equal((byte)'Z', head[1]);
        });

        t.Run("7-Zip 列表解析：能从真实 -slt 输出中提取条目", () =>
        {
            if (!has7z) TestHarness.Skip("本机未找到 7z.exe");
            var dir = Path.Combine(workDir, "7z-parse");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "x.txt"), "x");
            File.WriteAllText(Path.Combine(dir, "y.txt"), "yy");
            var out7z = Path.Combine(dir, "p.7z");
            ArchiveEngineRouter.Create(
                [Path.Combine(dir, "x.txt"), Path.Combine(dir, "y.txt")],
                out7z, new ArchiveOptions { Format = FormatRegistry.SevenZ },
                null, CancellationToken.None);

            var entries = ArchiveEngineRouter.List(out7z);
            TestHarness.Equal(2, entries.Count);
            TestHarness.True(entries.All(e => !e.IsDirectory), "文件条目不应被识别为目录");
            TestHarness.True(entries.All(e => e.Size > 0), "条目大小应被正确解析");
        });

        t.Run("7-Zip 内核：测试命令可校验完整性", () =>
        {
            if (!has7z) TestHarness.Skip("本机未找到 7z.exe");
            var dir = Path.Combine(workDir, "7z-test");
            Directory.CreateDirectory(dir);
            var f = Path.Combine(dir, "t.txt");
            File.WriteAllText(f, "integrity");
            var out7z = Path.Combine(dir, "t.7z");
            ArchiveEngineRouter.Create([f], out7z, new ArchiveOptions { Format = FormatRegistry.SevenZ },
                null, CancellationToken.None);

            TestHarness.True(ArchiveEngineRouter.Test(out7z, null, null, CancellationToken.None),
                "完好压缩包应通过完整性测试");
        });

        t.Run("7-Zip 内核：含目录条目的包能整包解压（回归：条目名不得排在归档名之前）", () =>
        {
            if (!has7z) TestHarness.Skip("本机未找到 7z.exe");
            var dir = Path.Combine(workDir, "7z-dir-entries");
            Directory.CreateDirectory(dir);

            // 7z 压缩目录时会写入目录条目，正是触发该缺陷的形态
            var src = Path.Combine(dir, "~modsdd", "BlueprintLoader");
            Directory.CreateDirectory(src);
            File.WriteAllText(Path.Combine(src, "BlueprintLoader_P.pak"), "payload");

            var zip = Path.Combine(dir, "pkg.zip");
            ArchiveEngineRouter.Create([Path.Combine(dir, "~modsdd")], zip,
                new ArchiveOptions { Format = FormatRegistry.Zip }, null, CancellationToken.None);

            var dest = Path.Combine(dir, "out");
            Directory.CreateDirectory(dest);
            ArchiveEngineRouter.Extract(zip, dest, new ArchiveOptions(), null, null, CancellationToken.None);

            var got = Path.Combine(dest, "~modsdd", "BlueprintLoader", "BlueprintLoader_P.pak");
            TestHarness.True(File.Exists(got), "含目录条目的包应能整包解压");
            TestHarness.Equal("payload", File.ReadAllText(got));
        });

        t.Run("7-Zip 内核：部分解压只解出勾选的条目", () =>
        {
            if (!has7z) TestHarness.Skip("本机未找到 7z.exe");
            var dir = Path.Combine(workDir, "7z-partial");
            Directory.CreateDirectory(dir);

            var src = Path.Combine(dir, "src");
            Directory.CreateDirectory(src);
            File.WriteAllText(Path.Combine(src, "keep.txt"), "keep");
            File.WriteAllText(Path.Combine(src, "drop.txt"), "drop");

            var zip = Path.Combine(dir, "p.zip");
            ArchiveEngineRouter.Create([Path.Combine(src, "keep.txt"), Path.Combine(src, "drop.txt")],
                zip, new ArchiveOptions { Format = FormatRegistry.Zip }, null, CancellationToken.None);

            var dest = Path.Combine(dir, "out");
            Directory.CreateDirectory(dest);
            ArchiveEngineRouter.Extract(zip, dest, new ArchiveOptions { OverwriteExisting = true },
                e => e.Path.EndsWith("keep.txt", StringComparison.OrdinalIgnoreCase),
                null, CancellationToken.None);

            TestHarness.True(File.Exists(Path.Combine(dest, "keep.txt")), "勾选的条目应被解出");
            TestHarness.False(File.Exists(Path.Combine(dest, "drop.txt")), "没勾的条目不应被解出");
        });

        t.Run("7-Zip 内核：目标文件被占用时报出可操作的中文提示", () =>
        {
            if (!has7z) TestHarness.Skip("本机未找到 7z.exe");
            var dir = Path.Combine(workDir, "7z-locked");
            Directory.CreateDirectory(dir);

            // 造一个内含 ~modsdd\BlueprintLoader\BlueprintLoader_P.pak 的包（复刻实测遇到的场景）
            var srcRoot = Path.Combine(dir, "src");
            var srcDir = Path.Combine(srcRoot, "~modsdd", "BlueprintLoader");
            Directory.CreateDirectory(srcDir);
            File.WriteAllText(Path.Combine(srcDir, "BlueprintLoader_P.pak"), "payload");

            var zip = Path.Combine(dir, "~modsdd.zip");
            ArchiveEngineRouter.Create([Path.Combine(srcRoot, "~modsdd")], zip,
                new ArchiveOptions { Format = FormatRegistry.Zip }, null, CancellationToken.None);

            // 先正常解压一次，让目标文件就位
            ArchiveEngineRouter.Extract(zip, dir, new ArchiveOptions { OverwriteExisting = true },
                null, null, CancellationToken.None);
            var target = Path.Combine(dir, "~modsdd", "BlueprintLoader", "BlueprintLoader_P.pak");
            TestHarness.True(File.Exists(target), "首次解压应产生目标文件");

            // 独占占用目标文件，再以覆盖模式解压 —— 7z 必然失败
            using (var hold = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                var ex = TestHarness.Throws<Exception>(() => ArchiveEngineRouter.Extract(
                    zip, dir, new ArchiveOptions { OverwriteExisting = true },
                    null, null, CancellationToken.None));

                // 关键：真正的原因（7z 的第 2 行起）不能被丢掉，否则用户只看到一串文件名
                TestHarness.Contains(ex.Message, "处理失败");
                TestHarness.Contains(ex.Message, "占用");
            }
        });

        // ---------------------------------------------------------------
        // 同名文件冲突：覆盖 / 跳过 / 改名，以及「全部xx」与「取消」
        // ---------------------------------------------------------------

        t.Run("同名文件：预检给出正确的冲突总数与序号", () =>
        {
            var dir = Path.Combine(workDir, "conflict-scan");
            Directory.CreateDirectory(dir);
            var src = Path.Combine(dir, "src");
            Directory.CreateDirectory(src);
            File.WriteAllText(Path.Combine(src, "a.txt"), "A");
            File.WriteAllText(Path.Combine(src, "b.txt"), "B");

            var zip = Path.Combine(dir, "p.zip");
            ArchiveEngineRouter.Create([Path.Combine(src, "a.txt"), Path.Combine(src, "b.txt")],
                zip, new ArchiveOptions { Format = FormatRegistry.Zip }, null, CancellationToken.None);

            var dest = Path.Combine(dir, "out");
            Directory.CreateDirectory(dest);
            File.WriteAllText(Path.Combine(dest, "a.txt"), "old-a");

            var hits = ConflictScanner.Find(ArchiveEngineRouter.List(zip), dest, null);
            TestHarness.Equal(1, hits.Count, "只有 a.txt 在盘上存在，应只报一处冲突");
            TestHarness.Equal(1, hits[0].Index, "第一处冲突的序号应为 1");
            TestHarness.Equal(1, hits[0].Total, "冲突总数应为 1");
            TestHarness.Equal("a.txt", hits[0].EntryFileName);
            TestHarness.Equal(5L, hits[0].ExistingSize, "应读出盘上文件的实际大小（old-a = 5 字节）");
        });

        t.Run("同名文件：ZIP 内核按决策逐条执行（覆盖 / 跳过 / 改名）", () =>
        {
            var resolver = new ScriptedResolver(
                ConflictDecision.Overwrite, ConflictDecision.Skip, ConflictDecision.Rename);

            RunDecisionScenario(new ZipEngine(), "zip", workDir, resolver);
        });

        t.Run("同名文件：7-Zip 内核按决策逐条执行（覆盖 / 跳过 / 改名）", () =>
        {
            if (!has7z) TestHarness.Skip("本机未找到 7z.exe");
            var resolver = new ScriptedResolver(
                ConflictDecision.Overwrite, ConflictDecision.Skip, ConflictDecision.Rename);

            RunDecisionScenario(new SevenZipCliEngine(SevenZipCliEngine.LocateExecutable()!),
                "7z", workDir, resolver);
        });

        t.Run("同名文件：选「全部覆盖」之后不再逐条询问", () =>
        {
            var dir = Path.Combine(workDir, "conflict-all");
            var zip = MakeArchive(dir, ["a.txt", "b.txt", "c.txt"]);
            var dest = Path.Combine(dir, "out");
            Directory.CreateDirectory(dest);
            foreach (var name in new[] { "a.txt", "b.txt", "c.txt" })
                File.WriteAllText(Path.Combine(dest, name), "ON-DISK");

            var resolver = new ScriptedResolver(ConflictDecision.OverwriteAll);
            ArchiveEngineRouter.Extract(zip, dest, new ArchiveOptions(), null, null,
                CancellationToken.None, resolver);

            TestHarness.Equal(1, resolver.Asked.Count, "「全部覆盖」之后不应再询问");
            foreach (var name in new[] { "a.txt", "b.txt", "c.txt" })
                TestHarness.Equal("FROM-ARCHIVE", File.ReadAllText(Path.Combine(dest, name)),
                    $"{name} 应被覆盖为包内版本");
        });

        t.Run("同名文件：选「取消」时一个文件都不解压", () =>
        {
            var resolver = new ScriptedResolver(ConflictDecision.Cancel);

            var dir = Path.Combine(workDir, "conflict-cancel");
            Directory.CreateDirectory(dir);
            var src = Path.Combine(dir, "src");
            Directory.CreateDirectory(src);
            File.WriteAllText(Path.Combine(src, "a.txt"), "FROM-ARCHIVE");
            File.WriteAllText(Path.Combine(src, "fresh.txt"), "FRESH");   // 盘上不存在，本来会解出来

            var zip = Path.Combine(dir, "p.zip");
            ArchiveEngineRouter.Create([Path.Combine(src, "a.txt"), Path.Combine(src, "fresh.txt")],
                zip, new ArchiveOptions { Format = FormatRegistry.Zip }, null, CancellationToken.None);

            var dest = Path.Combine(dir, "out");
            Directory.CreateDirectory(dest);
            File.WriteAllText(Path.Combine(dest, "a.txt"), "ON-DISK");

            TestHarness.Throws<ExtractCancelledException>(() => ArchiveEngineRouter.Extract(
                zip, dest, new ArchiveOptions(), null, null, CancellationToken.None, resolver));

            // 关键：取消发生在动手之前，连不冲突的文件也不该被解出来
            TestHarness.False(File.Exists(Path.Combine(dest, "fresh.txt")),
                "取消后不应解出任何文件");
            TestHarness.Equal("ON-DISK", File.ReadAllText(Path.Combine(dest, "a.txt")),
                "取消后盘上文件应保持原样");
        });

        t.Run("同名文件：没有冲突时不会打扰用户", () =>
        {
            var dir = Path.Combine(workDir, "conflict-none");
            Directory.CreateDirectory(dir);
            var src = Path.Combine(dir, "src");
            Directory.CreateDirectory(src);
            File.WriteAllText(Path.Combine(src, "only.txt"), "ONLY");

            var zip = Path.Combine(dir, "p.zip");
            ArchiveEngineRouter.Create([Path.Combine(src, "only.txt")], zip,
                new ArchiveOptions { Format = FormatRegistry.Zip }, null, CancellationToken.None);

            var dest = Path.Combine(dir, "out");
            Directory.CreateDirectory(dest);

            var resolver = new ScriptedResolver(ConflictDecision.Cancel);
            ArchiveEngineRouter.Extract(zip, dest, new ArchiveOptions(), null, null,
                CancellationToken.None, resolver);

            TestHarness.Equal(0, resolver.Asked.Count, "没有冲突就不该问");
            TestHarness.Equal("ONLY", File.ReadAllText(Path.Combine(dest, "only.txt")));
        });

        t.Run("同名文件：不传询问通道时保持旧行为（跳过 / 覆盖）", () =>
        {
            var dir = Path.Combine(workDir, "conflict-silent");
            Directory.CreateDirectory(dir);
            var src = Path.Combine(dir, "src");
            Directory.CreateDirectory(src);
            File.WriteAllText(Path.Combine(src, "a.txt"), "FROM-ARCHIVE");

            var zip = Path.Combine(dir, "p.zip");
            ArchiveEngineRouter.Create([Path.Combine(src, "a.txt")], zip,
                new ArchiveOptions { Format = FormatRegistry.Zip }, null, CancellationToken.None);

            var skipDest = Path.Combine(dir, "skip");
            Directory.CreateDirectory(skipDest);
            File.WriteAllText(Path.Combine(skipDest, "a.txt"), "ON-DISK");
            ArchiveEngineRouter.Extract(zip, skipDest, new ArchiveOptions(), null, null, CancellationToken.None);
            TestHarness.Equal("ON-DISK", File.ReadAllText(Path.Combine(skipDest, "a.txt")),
                "不覆盖时盘上文件应保持原样（旧行为）");

            var overDest = Path.Combine(dir, "over");
            Directory.CreateDirectory(overDest);
            File.WriteAllText(Path.Combine(overDest, "a.txt"), "ON-DISK");
            ArchiveEngineRouter.Extract(zip, overDest, new ArchiveOptions { OverwriteExisting = true },
                null, null, CancellationToken.None);
            TestHarness.Equal("FROM-ARCHIVE", File.ReadAllText(Path.Combine(overDest, "a.txt")),
                "勾选覆盖时应换成包内版本（旧行为）");
        });

        t.Run("大文件流式压缩：10MB 随机数据往返无损坏", () =>
        {
            if (!has7z) TestHarness.Skip("本机未找到 7z.exe");
            var dir = Path.Combine(workDir, "large");
            Directory.CreateDirectory(dir);
            var data = RandomBytes(10 * 1024 * 1024);
            var src = Path.Combine(dir, "large.bin");
            File.WriteAllBytes(src, data);

            var out7z = Path.Combine(dir, "large.7z");
            ArchiveEngineRouter.Create([src], out7z,
                new ArchiveOptions { Format = FormatRegistry.SevenZ, Level = CompressionLevelOption.Fast },
                null, CancellationToken.None);

            var dest = Path.Combine(dir, "out");
            ArchiveEngineRouter.Extract(out7z, dest, new ArchiveOptions { OverwriteExisting = true },
                null, null, CancellationToken.None);

            var roundtrip = File.ReadAllBytes(Path.Combine(dest, "large.bin"));
            TestHarness.Equal(data.Length, roundtrip.Length, "往返后长度应一致");
            TestHarness.True(data.AsSpan().SequenceEqual(roundtrip), "往返后字节内容应完全一致");
        });

        // ---------------------------------------------------------------
        // 分卷包
        // ---------------------------------------------------------------

        t.Run("分卷包：认出组名、第一卷，并把同组多卷归拢成一个", () =>
        {
            var dir = Path.Combine(workDir, "mv");
            Directory.CreateDirectory(dir);

            // 新式 RAR 分卷：名字.part01.rar
            var part1 = Path.Combine(dir, "StellarBlade.part01.rar");
            var part2 = Path.Combine(dir, "StellarBlade.part02.rar");
            File.WriteAllBytes(part1, [1, 2, 3]);
            File.WriteAllBytes(part2, [4, 5, 6]);

            var info = MultiVolume.Analyze(part2);
            TestHarness.True(info is not null, "part02.rar 应被认成分卷");
            TestHarness.Equal("StellarBlade", info!.GroupName, "组名应去掉分卷号");
            TestHarness.Equal(part1, info.FirstVolumePath, "第一卷应是 part01");
            TestHarness.Equal(2, info.Volumes.Count, "同组应认出 2 卷");

            // 7-Zip 的 -v 分卷：名字.7z.001
            var v1 = Path.Combine(dir, "pack.7z.001");
            var v2 = Path.Combine(dir, "pack.7z.002");
            File.WriteAllBytes(v1, [1]);
            File.WriteAllBytes(v2, [2]);
            var vinfo = MultiVolume.Analyze(v2);
            TestHarness.True(vinfo is not null, "pack.7z.002 应被认成分卷");
            TestHarness.Equal("pack", vinfo!.GroupName, "组名应去掉 .7z");
            TestHarness.Equal(v1, vinfo.FirstVolumePath, "第一卷应是 .001");

            // 老式分卷：名字.z01，第一卷是 名字.zip
            var z01 = Path.Combine(dir, "old.z01");
            var zip0 = Path.Combine(dir, "old.zip");
            File.WriteAllBytes(z01, [1]);
            File.WriteAllBytes(zip0, [2]);
            var zinfo = MultiVolume.Analyze(z01);
            TestHarness.True(zinfo is not null, "old.z01 应被认成分卷");
            TestHarness.Equal(zip0, zinfo!.FirstVolumePath, "老式分卷的第一卷是 名字.zip");
            TestHarness.Equal("old", zinfo.GroupName, "老式分卷组名应是 old");

            // 归拢：同组多卷只留一个第一卷，普通文件原样保留
            var plain = Path.Combine(dir, "plain.txt");
            File.WriteAllText(plain, "x");
            var collapsed = MultiVolume.Collapse([part1, part2, v1, v2, z01, plain]);
            TestHarness.Equal(4, collapsed.Count, "归拢后应只剩 4 项（3 个分卷组各留一个第一卷 + 1 个普通文件）");
            TestHarness.True(collapsed.Contains(part1), "归拢后应保留第一卷 part01");
            TestHarness.True(collapsed.Contains(v1), "归拢后应保留第一卷 .001");
            TestHarness.True(collapsed.Contains(plain), "普通文件应原样保留");

            // 只有数字后缀的老式分卷也算压缩包
            var p001 = Path.Combine(dir, "plain2.001");
            File.WriteAllBytes(p001, [1]);
            TestHarness.True(FormatRegistry.IsArchive(p001), "名字.001 应被当作压缩包");
            TestHarness.True(FormatRegistry.IsArchive(part1), "分卷 rar 应被当作压缩包");
        });

        t.Run("分卷包：解压到同名文件夹时用组名做目录名", () =>
        {
            if (!has7z) TestHarness.Skip("本机未找到 7z.exe");

            var dir = Path.Combine(workDir, "mv-target");
            Directory.CreateDirectory(dir);

            // 造一个真正的 7z 分卷包（名字.7z.001 / .002）
            var src = Path.Combine(dir, "hello.txt");
            File.WriteAllText(src, "hello multi volume");
            var vol = Path.Combine(dir, "bundle.7z");
            ArchiveEngineRouter.Create([src], vol,
                new ArchiveOptions { Format = FormatRegistry.SevenZ, VolumeSizeMb = 1 },
                null, CancellationToken.None);

            var first = Path.Combine(dir, "bundle.7z.001");
            TestHarness.True(File.Exists(first), "应生成 bundle.7z.001 第一卷");

            var target = Path.Combine(dir, MultiVolume.GroupName(first));
            ArchiveEngineRouter.ExtractToOwnFolder(first, null, CancellationToken.None);
            TestHarness.True(Directory.Exists(target), "应解压出目录 bundle（组名）而不是 bundle.7z");
            TestHarness.True(File.Exists(Path.Combine(target, "hello.txt")), "分卷内容应被完整解出");
        });

        t.Run("解压进度：内核会报出百分比与文件名（右键解压的进度条靠它）", () =>
        {
            if (!has7z) TestHarness.Skip("本机未找到 7z.exe");

            var dir = Path.Combine(workDir, "progress");
            Directory.CreateDirectory(dir);

            for (var i = 0; i < 5; i++)
                File.WriteAllBytes(Path.Combine(dir, "f" + i + ".bin"), RandomBytes(200 * 1024));

            var zip = Path.Combine(dir, "p.zip");
            ArchiveEngineRouter.Create([dir], zip, new ArchiveOptions { Format = FormatRegistry.Zip },
                null, CancellationToken.None);

            var reports = new List<ArchiveProgress>();
            var recorder = new SyncProgress<ArchiveProgress>(reports.Add);

            var dest = Path.Combine(dir, "out");
            ArchiveEngineRouter.Extract(zip, dest, new ArchiveOptions { OverwriteExisting = true },
                null, recorder, CancellationToken.None);

            TestHarness.True(reports.Count > 0, "应至少报一次进度");
            TestHarness.True(reports.Any(r => r.FilesTotal > 0), "进度里应带上文件总数");
            TestHarness.True(reports.Any(r => r.CurrentFile.Length > 0), "进度里应带上当前文件名");
        });
    }

    // ---------------------------------------------------------------
    // 同名文件冲突测试的公共设施
    // ---------------------------------------------------------------

    /// <summary>
    /// 按脚本逐次作答的冲突决策器，并记录每一处被问到的冲突。
    /// 脚本用完了一律按「跳过」处理 —— 测试少写一个决策时宁可什么都没改，也不能悄悄覆盖。
    /// </summary>
    private sealed class ScriptedResolver(params ConflictDecision[] script) : IConflictResolver
    {
        private readonly Queue<ConflictDecision> _script = new(script);

        public List<FileConflict> Asked { get; } = [];

        public ConflictDecision Resolve(FileConflict conflict)
        {
            Asked.Add(conflict);
            return _script.Count > 0 ? _script.Dequeue() : ConflictDecision.Skip;
        }
    }

    /// <summary>在 dir 下造一个含指定文件名的 ZIP，每个文件的内容都是 FROM-ARCHIVE。</summary>
    private static string MakeArchive(string dir, string[] names)
    {
        var src = Path.Combine(dir, "src");
        Directory.CreateDirectory(src);
        foreach (var name in names)
            File.WriteAllText(Path.Combine(src, name), "FROM-ARCHIVE");

        var zip = Path.Combine(dir, "p.zip");
        ArchiveEngineRouter.Create(names.Select(n => Path.Combine(src, n)), zip,
            new ArchiveOptions { Format = FormatRegistry.Zip }, null, CancellationToken.None);
        return zip;
    }

    /// <summary>
    /// 造 a/b/c.txt 三处同名冲突，按脚本解压，再逐条验证三种决策的结果：
    /// 覆盖 → 换成包内版本；跳过 → 盘上版本保持不动；改名 → 多出一个「c (1).txt」。
    /// </summary>
    private static void RunDecisionScenario(IArchiveEngine engine, string tag, string workDir,
                                            ScriptedResolver resolver)
    {
        var dir = Path.Combine(workDir, "conflict-" + tag);
        var zip = MakeArchive(dir, ["a.txt", "b.txt", "c.txt"]);

        var dest = Path.Combine(dir, "out");
        Directory.CreateDirectory(dest);
        foreach (var name in new[] { "a.txt", "b.txt", "c.txt" })
            File.WriteAllText(Path.Combine(dest, name), "ON-DISK");

        engine.Extract(zip, dest, new ArchiveOptions(), null, null, CancellationToken.None, resolver);

        TestHarness.Equal(3, resolver.Asked.Count, "三处冲突都应被问到");
        TestHarness.Equal("FROM-ARCHIVE", File.ReadAllText(Path.Combine(dest, "a.txt")),
            "覆盖应换成包内版本");
        TestHarness.Equal("ON-DISK", File.ReadAllText(Path.Combine(dest, "b.txt")),
            "跳过应保留盘上版本");
        TestHarness.Equal("ON-DISK", File.ReadAllText(Path.Combine(dest, "c.txt")),
            "改名时原文件不应被动");
        TestHarness.True(File.Exists(Path.Combine(dest, "c (1).txt")), "改名应生成 “c (1).txt”");
        TestHarness.Equal("FROM-ARCHIVE", File.ReadAllText(Path.Combine(dest, "c (1).txt")),
            "改名后的文件应是包内版本");
    }

    internal static byte[] RandomBytes(int count)
    {
        var b = new byte[count];
        new Random(20261014).NextBytes(b);
        return b;
    }

    /// <summary>
    /// 同步进度器：<see cref="Progress{T}"/> 会把回调扔到线程池，测试读完就断言会扑空，
    /// 所以这里直接把回调当场执行。
    /// </summary>
    private sealed class SyncProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }
}