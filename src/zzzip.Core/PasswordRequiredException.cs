namespace zzzip.Core;

/// <summary>
/// 压缩包需要密码：要么根本没给密码，要么给的密码不对。
///
/// 单独做一个异常类型，是为了让调用方能把「该弹密码框」和「包真的坏了」分开：
/// 以前两者都变成一句「处理失败：密码错误，或该压缩包已加密」，用户只能看着报错干瞪眼。
/// </summary>
public sealed class PasswordRequiredException : Exception
{
    public PasswordRequiredException(string message, string archivePath, bool wrongPassword)
        : base(message)
    {
        ArchivePath = archivePath;
        WrongPassword = wrongPassword;
    }

    /// <summary>出问题的压缩包（提示语里要显示它的文件名）。</summary>
    public string ArchivePath { get; }

    /// <summary>true = 用了一个密码但不对；false = 压根没给密码。</summary>
    public bool WrongPassword { get; }

    /// <summary>
    /// 从 7-Zip 的输出里认出「缺密码 / 密码错」。
    ///
    /// 实测 7-Zip 26.03 的三种表现（stdout 与 stderr 分流后的原文）：
    ///  · 缺密码：stdout 出现 <c>Enter password (will not be echoed):</c>，退出码 255。
    ///    我们的 Run 会立刻关闭 stdin，7z 读到 EOF 就退出，所以不会卡死等输入。
    ///    加密了文件名的 7z 包（-mhe=on）连「列出内容」都要密码，走的也是这条。
    ///  · 密码错（7z，-mhe=on）：stderr <c>Cannot open encrypted archive. Wrong password?</c>，
    ///    退出码 2；包里还会带一行 <c>Headers Error</c>。
    ///  · 密码错（zip，AES-256）：stderr <c>ERROR: Wrong password : secret.txt</c>，退出码 2。
    /// ZipCrypto 的坏密码还可能表现为 <c>Data Error in encrypted file. Wrong password?</c>，
    /// 所以「encrypted ... Wrong password」这类组合也要认。
    /// </summary>
    public static bool LooksLikePasswordProblem(string? output)
    {
        if (string.IsNullOrEmpty(output)) return false;

        bool Has(string key) => output.Contains(key, StringComparison.OrdinalIgnoreCase);

        if (Has("Enter password")) return true;              // 缺密码（7z 在要密码）
        if (Has("Wrong password")) return true;              // 密码错（zip / 7z 明文头）
        if (Has("Cannot open encrypted archive")) return true; // 密码错（7z -mhe=on）
        if (Has("Can not open encrypted")) return true;      // 老版本 7-Zip 的写法
        if (Has("密码错误")) return true;                    // 万一输出被本地化

        return false;
    }
}
