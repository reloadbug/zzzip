using System.Text.RegularExpressions;

namespace zzzip.Core;

/// <summary>
/// 一个分卷压缩包组的识别结果。
/// </summary>
/// <param name="GroupName">组名（不含分卷后缀）。例如 <c>StellarBlade.part01.rar</c> 的组名是 <c>StellarBlade</c>。</param>
/// <param name="ArchiveExtension">真实压缩包扩展名（含点）。<c>.partNN.rar</c> 是 <c>.rar</c>，
/// <c>.7z.001</c> 是 <c>.7z</c>；老式分卷 <c>.z01</c>/<c>.r00</c> 是 <c>.zip</c>/<c>.rar</c>；
/// 认不出来时是空串（交给 7-Zip 自己判断）。</param>
/// <param name="Index">本卷在组内的序号（从 1 开始）。</param>
/// <param name="FirstVolumePath">第一卷的路径（解压必须从它开始，后续卷 7-Zip 会自动找）。</param>
/// <param name="Volumes">同组所有分卷的路径，按序号排序。</param>
public sealed record MultiVolumeInfo(
    string GroupName,
    string ArchiveExtension,
    int Index,
    string FirstVolumePath,
    IReadOnlyList<string> Volumes);

/// <summary>
/// 分卷压缩包识别。
///
/// 支持的命名（都是实测量过、真机存在的）：
///   · <c>名字.part01.rar</c>、<c>名字.part1.rar</c>（RAR 新式分卷）
///   · <c>名字.7z.001</c>、<c>名字.zip.001</c>、<c>名字.rar.001</c>（7-Zip 的 <c>-v</c> 分卷）
///   · <c>名字.z01</c>（老式 ZIP 分卷，第一卷是 <c>名字.zip</c>）
///   · <c>名字.r00</c>（老式 RAR 分卷，第一卷是 <c>名字.rar</c>）
///   · <c>名字.001</c>（只有数字后缀的老式分卷，真实类型交给 7-Zip 判断）
///
/// 【为什么要自己认】资源管理器对每个文件独立给一个动词调用，多选 58 个分卷会被
/// 调用 58 次；而 7-Zip 只接受**第一卷**，喂给它 part02 会报 Headers Error。
/// 所以要先按组归拢：一组只解一次、只喂第一卷、目标目录用组名。
/// </summary>
public static class MultiVolume
{
    /// <summary>名字.part01.rar / 名字.part1.rar</summary>
    private static readonly Regex PartRx = new(
        @"^(?<base>.+)\.part(?<n>\d{1,3})(?<ext>\.[A-Za-z0-9]{1,6})$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>名字.7z.001 / 名字.zip.001（内层扩展名已知）</summary>
    /// <remarks>
    /// 基名与扩展名之间有歧义：「名字.7z.001」里 <c>7z</c> 才是扩展名，
    /// 「名字.tar.gz.001」里 <c>gz</c> 才是。所以两种切法都试，取能对上已知压缩格式的那种。
    /// </remarks>
    private static readonly Regex NumberedRxGreedy = new(
        @"^(?<base>.+)\.(?<ext>[A-Za-z0-9]{1,6})\.(?<n>\d{3,4})$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex NumberedRxLazy = new(
        @"^(?<base>.+?)\.(?<ext>[A-Za-z0-9]{1,6})\.(?<n>\d{3,4})$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>名字.z01（老式 ZIP 分卷）</summary>
    private static readonly Regex SplitZipRx = new(
        @"^(?<base>.+)\.z(?<n>\d{2})$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>名字.r00（老式 RAR 分卷）</summary>
    private static readonly Regex OldRarRx = new(
        @"^(?<base>.+)\.r(?<n>\d{2,3})$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>名字.001（只有数字后缀的老式分卷）</summary>
    private static readonly Regex PlainNumberRx = new(
        @"^(?<base>.+)\.(?<n>\d{3,4})$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private enum Kind { Part, Numbered, SplitZip, OldRar, Plain }

    private readonly record struct Parsed(string BaseName, string Extension, int Index, Kind Kind);

    /// <summary>这个文件是不是分卷的一卷。</summary>
    public static bool IsVolumeFile(string path) => Analyze(path) is not null;

    /// <summary>
    /// 只看文件名、不扫目录，猜这个分卷文件真实属于哪种压缩格式。
    /// 返回带点的扩展名（如 <c>.rar</c>）；认不出来返回 null。
    /// </summary>
    public static string? PeekExtension(string path)
    {
        if (!TryParse(path, out var parsed)) return null;
        return parsed.Extension.Length > 0 ? parsed.Extension : null;
    }

    /// <summary>
    /// 分析一个分卷文件；不是分卷则返回 null。
    /// </summary>
    public static MultiVolumeInfo? Analyze(string path)
    {
        if (!TryParse(path, out var self)) return null;

        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (string.IsNullOrEmpty(dir)) dir = ".";

        var volumes = new List<(int Index, string Path)>();
        try
        {
            foreach (var file in Directory.EnumerateFiles(dir))
            {
                if (!TryParse(file, out var other)) continue;
                if (!string.Equals(other.BaseName, self.BaseName, StringComparison.OrdinalIgnoreCase)) continue;
                if (other.Kind != self.Kind) continue;
                if (!string.Equals(other.Extension, self.Extension, StringComparison.OrdinalIgnoreCase)) continue;
                volumes.Add((other.Index, file));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 目录读不到就只看自己这一个卷
        }

        if (volumes.Count == 0) volumes.Add((self.Index, path));
        volumes.Sort((a, b) => a.Index.CompareTo(b.Index));

        var first = volumes[0].Path;
        var groupName = self.BaseName;

        // 名字.7z.001 这种：basename 里还带着真正的扩展名，组名要去掉它（name 而不是 name.7z）
        if (self.Kind is Kind.Numbered && groupName.EndsWith(self.Extension, StringComparison.OrdinalIgnoreCase))
            groupName = groupName[..^self.Extension.Length];

        // 老式分卷（.z01 / .r00）的第一卷是「没有数字后缀」的那个
        if (self.Kind is Kind.SplitZip or Kind.OldRar)
        {
            var stem = Path.Combine(dir, self.BaseName + (self.Kind == Kind.SplitZip ? ".zip" : ".rar"));
            if (File.Exists(stem)) first = stem;
        }

        return new MultiVolumeInfo(
            groupName,
            self.Extension,
            self.Index,
            first,
            volumes.Select(v => v.Path).ToList());
    }

    /// <summary>组名：分卷用组名，普通文件用去掉扩展名的文件名。</summary>
    public static string GroupName(string path) =>
        Analyze(path)?.GroupName ?? Path.GetFileNameWithoutExtension(path);

    /// <summary>解压应该喂给 7-Zip 的路径：分卷给第一卷，普通文件给原路径。</summary>
    public static string FirstVolume(string path) => Analyze(path)?.FirstVolumePath ?? path;

    /// <summary>
    /// 把一批选中的路径归拢成「每组一个第一卷」。普通文件原样保留。
    /// 用于：右键多选 58 个分卷时只解一次。
    /// </summary>
    public static IReadOnlyList<string> Collapse(IEnumerable<string> paths)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var p in paths)
        {
            var info = Analyze(p);
            if (info is null)
            {
                if (seen.Add(Path.GetFullPath(p))) result.Add(p);
                continue;
            }

            if (seen.Add(info.FirstVolumePath)) result.Add(info.FirstVolumePath);
        }

        return result;
    }

    /// <summary>
    /// 分卷文件的「最后一个扩展名」集合（不含点）。资源管理器按扩展名挂动词，
    /// 而分卷文件 <c>名字.7z.001</c> 的扩展名是 <c>.001</c>、<c>名字.z01</c> 是 <c>.z01</c> ——
    /// 都不在格式列表里，所以要单独给它们也注册上菜单，否则用户在分卷文件上右键看不到解压项。
    /// </summary>
    public static string[] VolumeExtensionNames()
    {
        var list = new List<string>();
        for (var i = 1; i <= 9; i++) list.Add($"00{i}");   // .001 ~ .009
        for (var i = 1; i <= 9; i++) list.Add($"z{i:00}");  // .z01 ~ .z09
        for (var i = 0; i <= 9; i++) list.Add($"r{i:00}");  // .r00 ~ .r09
        return list.ToArray();
    }

    private static bool TryParse(string path, out Parsed parsed)
    {
        parsed = default;
        if (string.IsNullOrWhiteSpace(path)) return false;

        var name = Path.GetFileName(path);

        var m = PartRx.Match(name);
        if (m.Success && int.TryParse(m.Groups["n"].Value, out var n1))
        {
            parsed = new Parsed(m.Groups["base"].Value, m.Groups["ext"].Value.ToLowerInvariant(), n1, Kind.Part);
            return true;
        }

        m = NumberedRxGreedy.Match(name);
        if (m.Success && int.TryParse(m.Groups["n"].Value, out var n2))
        {
            var g = m.Groups["base"].Value;
            var e = m.Groups["ext"].Value.ToLowerInvariant();
            var idx = n2;
            var kind = Kind.Numbered;

            // 「名字.7z.001」这种：基名与扩展名的切分有歧义（贪婪切出 pack.7 / 7z，
            // 懒惰切出 pack / 7z）。谁切出来的扩展名是已知压缩格式，就用谁的切法。
            var lazy = NumberedRxLazy.Match(name);
            if (lazy.Success && int.TryParse(lazy.Groups["n"].Value, out var n2b))
            {
                var lg = lazy.Groups["base"].Value;
                var le = lazy.Groups["ext"].Value.ToLowerInvariant();
                if (!FormatRegistry.KnownExtensions.Contains("." + e) &&
                    FormatRegistry.KnownExtensions.Contains("." + le))
                {
                    g = lg; e = le; idx = n2b;
                }
            }

            parsed = new Parsed(g, "." + e, idx, kind);
            return true;
        }

        m = SplitZipRx.Match(name);
        if (m.Success && int.TryParse(m.Groups["n"].Value, out var n3))
        {
            parsed = new Parsed(m.Groups["base"].Value, ".zip", n3, Kind.SplitZip);
            return true;
        }

        m = OldRarRx.Match(name);
        if (m.Success && int.TryParse(m.Groups["n"].Value, out var n4))
        {
            parsed = new Parsed(m.Groups["base"].Value, ".rar", n4, Kind.OldRar);
            return true;
        }

        m = PlainNumberRx.Match(name);
        if (m.Success && int.TryParse(m.Groups["n"].Value, out var n5))
        {
            parsed = new Parsed(m.Groups["base"].Value, "", n5, Kind.Plain);
            return true;
        }

        return false;
    }
}
