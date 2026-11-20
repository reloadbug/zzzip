using System.IO;
using System.Windows;
using zzzip.App.Views;
using zzzip.Core;

namespace zzzip.App.Services;

/// <summary>
/// 「缺密码 / 密码错 → 弹密码框 → 用新密码重试」的唯一入口。
///
/// 为什么要集中一处：打开压缩包、一键解压、测完整性、右键「解压到…/当前文件夹」五条路径
/// 都要面对加密包。如果每条各写一套，迟早出现「这里能输密码、那里只报错」的不一致 ——
/// 上一版就正是这样：右键解压遇到加密包，用户只看到一句「密码错误，或该压缩包已加密」。
///
/// 密码的走向：只在本次进程内缓存（<see cref="Remember"/>），不落盘；
/// 用户勾了「记住此密码」才写进 <see cref="PasswordVault"/>（密码本）。
/// </summary>
public static class PasswordPrompt
{
    private static readonly Dictionary<string, string> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>本次进程里这个包已经试过的密码（没有则 null）。</summary>
    public static string? Cached(string archivePath) =>
        Cache.TryGetValue(Key(archivePath), out var pw) ? pw : null;

    /// <summary>记下这个包的口令（空值等于忘掉）。</summary>
    public static void Remember(string archivePath, string? password)
    {
        var key = Key(archivePath);
        if (string.IsNullOrEmpty(password)) Cache.Remove(key);
        else Cache[key] = password;
    }

    /// <summary>忘掉某个包的口令（例如用户重新解压选了别的密码）。</summary>
    public static void Forget(string archivePath) => Cache.Remove(Key(archivePath));

    /// <summary>清空全部缓存（主窗口重新打开别的东西时用得上）。</summary>
    public static void ForgetAll() => Cache.Clear();

    /// <summary>
    /// 执行一个可能需要密码的操作。<see cref="PasswordRequiredException"/> 一出现就弹密码框，
    /// 用户输了新密码就用它重跑；用户点取消时抛 <see cref="ExtractCancelledException"/>，
    /// 调用方按「用户主动中止」处理，不弹报错框。
    /// </summary>
    /// <param name="seed">用户在这之前已经填好的密码（例如解压对话框里手输的），先拿它试一次。</param>
    public static T Run<T>(string archivePath, Func<string?, T> work, Window? owner = null, string? seed = null)
    {
        if (!string.IsNullOrEmpty(seed)) Remember(archivePath, seed);

        var password = Cached(archivePath);
        string? error = null;

        while (true)
        {
            try
            {
                var result = work(password);
                Remember(archivePath, password);
                return result;
            }
            catch (PasswordRequiredException ex)
            {
                error = ex.WrongPassword
                    ? "上一次输入的密码不正确。"
                    : "这个压缩包需要密码。";

                var answer = Ask(owner, archivePath, error);
                if (answer is null) throw new ExtractCancelledException();

                password = answer.Password;
                if (answer.Remember) PasswordVault.Shared.Add(password);
            }
        }
    }

    private sealed record Answer(string Password, bool Remember);

    /// <summary>
    /// 弹密码框。调用方可能跑在后台线程（解压是 Task.Run 里的），
    /// 所以这里统一挪到 UI 线程执行 —— 否则 WPF 会直接抛「调用线程无法访问此对象」。
    /// </summary>
    private static Answer? Ask(Window? owner, string archivePath, string? error)
    {
        var app = Application.Current;
        if (app is not null && !app.Dispatcher.CheckAccess())
            return app.Dispatcher.Invoke(() => AskCore(owner, archivePath, error));

        return AskCore(owner, archivePath, error);
    }

    private static Answer? AskCore(Window? owner, string archivePath, string? error)
    {
        var dialog = PasswordDialog.Ask(owner, archivePath, error);
        if (dialog is null) return null;
        return new Answer(dialog.Password, dialog.Remember);
    }

    private static string Key(string archivePath)
    {
        try { return Path.GetFullPath(archivePath); }
        catch { return archivePath; }
    }
}
