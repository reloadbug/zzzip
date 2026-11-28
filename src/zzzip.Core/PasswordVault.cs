using System.Text;

namespace zzzip.Core;

/// <summary>
/// 常用压缩包密码本：解压时可以直接从下拉里选，也能查看、删除、清空。
///
/// 存在哪：<c>%LOCALAPPDATA%\zzzip\passwords.txt</c>，一行一个，最近用的排最前。
/// 设了环境变量 <c>ZZZIP_DATA_DIR</c> 就改用那个目录 —— 自动化测试靠它把密码本
/// 隔离到临时目录，绝不会碰用户真实的密码本。
///
/// 为什么是明文：需求就是「密码可以查看」，而不是只能看一串星号；压缩包密码本来就是
/// 用户自己的东西，机器上只有用户本人能读到这个文件（位于自己的 LocalAppData 下）。
/// 这条在 README 与界面提示里都写清楚了，用户随时可以一键清空。
/// </summary>
public sealed class PasswordVault
{
    /// <summary>最多记这么多个，超出按「最久没用」淘汰。</summary>
    public const int MaxEntries = 12;

    private const string DataDirEnvVar = "ZZZIP_DATA_DIR";
    private const string FileName = "passwords.txt";

    private readonly List<string> _entries = [];
    private readonly string _filePath;

    /// <summary>界面用的一份共享实例（进程内只加载一次）。</summary>
    public static PasswordVault Shared { get; } = new();

    /// <param name="filePath">密码本文件路径；null 表示用默认位置（见类注释）。</param>
    public PasswordVault(string? filePath = null)
    {
        _filePath = string.IsNullOrWhiteSpace(filePath) ? DefaultFilePath() : filePath;
        Load();
    }

    /// <summary>密码本文件位置，界面上会显示出来，方便用户自己去看/备份。</summary>
    public string FilePath => _filePath;

    /// <summary>当前记着的密码，最近的排最前（只读快照）。</summary>
    public IReadOnlyList<string> Entries => _entries;

    public static string DefaultFilePath() => Path.Combine(DefaultDataDirectory(), FileName);

    internal static string DefaultDataDirectory()
    {
        var fromEnv = Environment.GetEnvironmentVariable(DataDirEnvVar);
        if (!string.IsNullOrWhiteSpace(fromEnv)) return fromEnv;

        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(local))
        {
            // 极少数被掏空环境变量的场合（服务账号、精简系统）：退回到应用目录下的 data
            local = Path.Combine(AppContext.BaseDirectory, "data");
        }
        return Path.Combine(local, "zzzip");
    }

    /// <summary>记一个密码：已存在就提到最前面，超量淘汰最久没用的。空值直接忽略。</summary>
    /// <returns>true 表示密码本发生了变化（调用方据此提示用户）。</returns>
    public bool Add(string? password)
    {
        var value = Normalize(password);
        if (value.Length == 0) return false;

        var existing = _entries.FindIndex(e => string.Equals(e, value, StringComparison.Ordinal));
        if (existing == 0) return false;

        if (existing > 0) _entries.RemoveAt(existing);
        _entries.Insert(0, value);
        while (_entries.Count > MaxEntries) _entries.RemoveAt(_entries.Count - 1);

        Save();
        return true;
    }

    /// <summary>删掉某一个密码。</summary>
    public bool Remove(string password)
    {
        var value = Normalize(password);
        var index = _entries.FindIndex(e => string.Equals(e, value, StringComparison.Ordinal));
        if (index < 0) return false;

        _entries.RemoveAt(index);
        Save();
        return true;
    }

    /// <summary>清空全部（用户点「清空」时调用）。</summary>
    public void Clear()
    {
        if (_entries.Count == 0) return;
        _entries.Clear();
        Save();
    }

    /// <summary>重新从文件读一遍（多开窗口时用得上）。</summary>
    public void Reload()
    {
        _entries.Clear();
        Load();
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_filePath)) return;
            foreach (var raw in File.ReadAllLines(_filePath, Encoding.UTF8))
            {
                var line = Normalize(raw);
                if (line.Trim().Length == 0) continue;
                if (_entries.Any(e => string.Equals(e, line, StringComparison.Ordinal))) continue;
                _entries.Add(line);
                if (_entries.Count >= MaxEntries) break;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 读不出来就当没有：密码本是便利功能，不该让解压因此失败
        }
    }

    private void Save()
    {
        try
        {
            var dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            // 明文 + UTF-8 无 BOM + LF：用户用记事本也能直接看/改
            var text = _entries.Count == 0
                ? string.Empty
                : string.Join("\n", _entries) + "\n";
            File.WriteAllText(_filePath, text, new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 写不进去也不能让当前这次解压失败，用户下次重新输入即可
        }
    }

    /// <summary>
    /// 去掉换行符。注意**不做 Trim**：密码里的空格是有意义的，
    /// 悄悄剪掉首尾空格会让「明明输对了却解不开」这种问题极难排查。
    /// </summary>
    private static string Normalize(string? password) =>
        password is null ? string.Empty : password.Replace("\r", string.Empty).Replace("\n", string.Empty);
}
