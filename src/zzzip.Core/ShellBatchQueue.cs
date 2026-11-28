using System.Security.Cryptography;
using System.Text;

namespace zzzip.Core;

/// <summary>
/// 把「一次右键多选」拆成的多次进程启动合成一批。
///
/// 为什么需要它：资源管理器对注册表静态动词（就是本项目用的那种，不写 COM）是
/// **每个选中项各起一个进程**，每个进程只拿到一个 <c>%1</c>。于是「选中 3 个文件 →
/// 添加到 ZIP 压缩包」会起 3 个进程、产出 3 个包，名字还各取自己的文件名。
///
/// 做法：先到的进程当「收集者」，拿排他锁、把文件写进清单、等后来者一小会儿；
/// 后来者只把文件追加进清单就退出。收集者拿到全部文件后再压，于是只产出一个包，
/// 名字按 <see cref="ArchiveEngineRouter"/> 的规则取所在文件夹名。
///
/// 清单放在 <c>%LOCALAPPDATA%\zzzip\batch</c>（<c>ZZZIP_DATA_DIR</c> 可改根目录，
/// 自测靠它把清单隔离到临时目录）。
/// </summary>
public static class ShellBatchQueue
{
    /// <summary>最后一次有文件进来之后再等这么久，就认为这批到齐了。</summary>
    public static readonly TimeSpan DefaultQuiet = TimeSpan.FromMilliseconds(250);

    /// <summary>最多等这么久，避免某个后来者迟迟不到把操作拖住。</summary>
    public static readonly TimeSpan DefaultLimit = TimeSpan.FromMilliseconds(2500);

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>清单目录。</summary>
    public static string DirectoryPath => Path.Combine(PasswordVault.DefaultDataDirectory(), "batch");

    /// <summary>
    /// 合并一批启动。
    /// </summary>
    /// <param name="key">这批的标识（调用方用「动词 + 所在文件夹」拼，不同批互不干扰）。</param>
    /// <param name="initial">本进程自己拿到的目标。</param>
    /// <param name="quiet">静默窗口，null 用 <see cref="DefaultQuiet"/>。</param>
    /// <param name="limit">最长等待，null 用 <see cref="DefaultLimit"/>。</param>
    /// <returns>
    /// 收集者返回merge后的完整目标列表（至少包含 <paramref name="initial"/>）；
    /// 后来者返回 <c>null</c>，意思是「这批有别人负责，本进程安静退出」。
    /// </returns>
    public static IReadOnlyList<string>? Collect(string key, IEnumerable<string> initial,
                                                 TimeSpan? quiet = null, TimeSpan? limit = null,
                                                 CancellationToken ct = default)
    {
        var mine = Normalize(initial);
        if (mine.Count == 0) return mine;

        string lockPath, listPath;
        try
        {
            Directory.CreateDirectory(DirectoryPath);
            var stem = Stem(key);
            lockPath = Path.Combine(DirectoryPath, stem + ".lock");
            listPath = Path.Combine(DirectoryPath, stem + ".list");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 清单目录都建不了（权限、只读盘）：当作没有并发，自己压自己的，功能不残。
            return mine;
        }

        var lease = TryLead(lockPath);
        if (lease is null)
        {
            // 已经有人在收集这一批：登记一下就退出，绝不重复产包。
            Append(listPath, mine);
            return null;
        }

        IReadOnlyList<string> collected;
        using (lease)
        {
            try
            {
                WriteList(listPath, mine);
                collected = Settle(listPath, mine, quiet ?? DefaultQuiet, limit ?? DefaultLimit, ct);
            }
            finally
            {
                TryDelete(listPath);
            }
        }

        TryDeleteLock(lockPath);
        return collected;
    }

    /// <summary>顺手把没用的锁文件收掉，免得 %LOCALAPPDATA% 里越攒越多（失败无所谓）。</summary>
    private static void TryDeleteLock(string lockPath)
    {
        try { File.Delete(lockPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    // ---------- 内部实现 ----------

    private static string Stem(string key)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(key.ToUpperInvariant()));
        return Convert.ToHexString(bytes, 0, 8).ToLowerInvariant();
    }

    private static List<string> Normalize(IEnumerable<string> paths)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<string>();
        foreach (var p in paths)
        {
            if (string.IsNullOrWhiteSpace(p)) continue;
            string full;
            try { full = Path.GetFullPath(p); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                continue;
            }
            if (seen.Add(full)) list.Add(full);
        }
        return list;
    }

    /// <summary>抢「收集者」身份：能排他打开锁文件的就是收集者，打不开说明已有收集者。</summary>
    private static FileStream? TryLead(string lockPath)
    {
        // 只试一次：多个进程是同时起来的，抢不到就老实当后来者，
        // 不要去等锁 —— 等锁会让「后来者」变成第二个收集者，反而多压一个包。
        try
        {
            return new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite,
                                  FileShare.None, 1, FileOptions.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void WriteList(string listPath, IEnumerable<string> paths)
    {
        try { File.WriteAllLines(listPath, paths, Utf8); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void Append(string listPath, IReadOnlyList<string> paths)
    {
        // 用排他打开的追加流写，避免两个后来者把行交错写坏；拿不到就重试一小会儿。
        var deadline = Environment.TickCount64 + 1000;
        while (true)
        {
            try
            {
                using var stream = new FileStream(listPath, FileMode.Append, FileAccess.Write,
                                                  FileShare.None, 1, FileOptions.None);
                using var writer = new StreamWriter(stream, Utf8);
                foreach (var p in paths) writer.WriteLine(p);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (Environment.TickCount64 >= deadline) return;
                Thread.Sleep(20);
            }
        }
    }

    /// <summary>等到「一阵子没有新文件进来」为止，返回清单里的全部目标。</summary>
    private static IReadOnlyList<string> Settle(string listPath, IReadOnlyList<string> mine,
                                                TimeSpan quiet, TimeSpan limit, CancellationToken ct)
    {
        var start = Environment.TickCount64;
        var lastChange = start;
        var lastCount = -1;

        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var now = Environment.TickCount64;
            var current = ReadList(listPath);
            if (current.Count != lastCount)
            {
                lastCount = current.Count;
                lastChange = now;
            }
            if (now - start >= (long)limit.TotalMilliseconds) return Merge(mine, ReadList(listPath));
            if (lastCount > 0 && now - lastChange >= (long)quiet.TotalMilliseconds)
                return Merge(mine, ReadList(listPath));
            Thread.Sleep(25);
        }
    }

    private static List<string> ReadList(string listPath)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                if (!File.Exists(listPath)) return [];
                var lines = File.ReadAllLines(listPath, Utf8);
                var result = new List<string>(lines.Length);
                foreach (var line in lines)
                {
                    var p = line.Trim('\r', '\n');
                    if (p.Length > 0) result.Add(p);
                }
                return result;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(10);   // 后来者正在写，下一轮再读
            }
        }
        return [];
    }

    private static IReadOnlyList<string> Merge(IReadOnlyList<string> mine, IReadOnlyList<string> fromList)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<string>();
        foreach (var p in mine.Concat(fromList))
            if (seen.Add(p)) list.Add(p);
        return list;
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
