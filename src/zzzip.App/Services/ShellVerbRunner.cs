using System.Diagnostics;
using System.IO;
using zzzip.App.Views;
using zzzip.Core;
using zzzip.ShellReg;

namespace zzzip.App.Services;

/// <summary>把资源管理器右键菜单的 verb 翻译成核心层动作。每一项对应 360 的同名菜单项。</summary>
public static class ShellVerbRunner
{
    public static void Run(CommandLine cmd)
    {
        var targets = cmd.Targets;
        var files = targets.Where(File.Exists).ToList();
        var archives = targets.Where(FormatRegistry.IsArchive).ToList();

        // --silent 是给自动化与计划任务用的，承诺「绝不弹窗阻塞」。
        // 同名文件询问是新增的阻塞点，所以静默模式下干脆不给询问通道 ——
        // 否则会挂一个对话框在那里，等一个永远不会来的点击。
        // 每个压缩包单独一份询问状态：前一个包选的「全部」不顺延到下一个包。
        IConflictResolver? Prompts() => cmd.Silent ? null : new WpfConflictResolver();

        switch (cmd.Verb)
        {
            case ContextMenuRegistrar.Verbs.AddToArchive:
            {
                // 打开【您将创建一个压缩文件】设置对话框，与 360 行为一致
                var merged = MergeSelection(ContextMenuRegistrar.Verbs.AddToArchive, targets, cmd.Silent);
                if (merged is null) break;
                new CompressDialog(merged.Where(File.Exists).ToList()).ShowDialog();
                break;
            }

            case ContextMenuRegistrar.Verbs.QuickZip:
            {
                var merged = MergeSelection(ContextMenuRegistrar.Verbs.QuickZip, targets, cmd.Silent);
                if (merged is null) break;
                ArchiveEngineRouter.CreateQuickZip(merged, cmd.PresetName, null, CancellationToken.None);
                break;
            }

            case ContextMenuRegistrar.Verbs.HighRatio7z:
            {
                var merged = MergeSelection(ContextMenuRegistrar.Verbs.HighRatio7z, targets, cmd.Silent);
                if (merged is null) break;
                ArchiveEngineRouter.CreateHighRatio7z(merged, cmd.PresetName, null, CancellationToken.None);
                break;
            }

            case ContextMenuRegistrar.Verbs.EachSeparately:
                ArchiveEngineRouter.CreateEachSeparately(
                    files, p => Path.GetDirectoryName(p) ?? string.Empty, null, CancellationToken.None);
                break;

            case ContextMenuRegistrar.Verbs.ZipAndMail:
            {
                var merged = MergeSelection(ContextMenuRegistrar.Verbs.ZipAndMail, targets, cmd.Silent);
                if (merged is null) break;
                ArchiveEngineRouter.CreateQuickZip(merged, cmd.PresetName, null, CancellationToken.None);
                Process.Start(new ProcessStartInfo("mailto:") { UseShellExecute = true });
                break;
            }

            // 右键菜单触发的解压同样要问同名文件：以前这里是静默跳过的，
            // 用户既不知道跳过了什么，也没机会选覆盖。
            // 加密包也不再直接报错：缺密码/密码错就弹密码框重试（--silent 下不弹，照旧报错）。
            case ContextMenuRegistrar.Verbs.ExtractToOwn:
                foreach (var a in archives)
                    RunExtract(a, cmd.Silent,
                        password => ArchiveEngineRouter.ExtractToOwnFolder(a, null, CancellationToken.None, Prompts(), password));
                break;

            case ContextMenuRegistrar.Verbs.ExtractHere:
                foreach (var a in archives)
                    RunExtract(a, cmd.Silent,
                        password => ArchiveEngineRouter.ExtractToHere(a, null, CancellationToken.None, Prompts(), password));
                break;

            case ContextMenuRegistrar.Verbs.ExtractTo:
                new ExtractDialog(archives, cmd.ExtractTo).ShowDialog();
                break;

            default:
                // 静默模式同样不弹窗（与上面同一份「绝不阻塞」的承诺）
                if (cmd.Silent) Console.Error.WriteLine("zzzip: 无法识别的右键菜单命令。");
                else System.Windows.MessageBox.Show("无法识别的右键菜单命令。", "zzzip");
                break;
        }
    }

    /// <summary>
    /// 多选压缩的合批。
    ///
    /// 资源管理器对注册表静态动词是**每个选中项各起一个进程**、每个进程只带一个 %1，
    /// 所以「选中 3 个文件 → 添加到 ZIP 压缩包」会变成 3 个包。这里让同一次选择的多个
    /// 进程互相汇合（见 <see cref="ShellBatchQueue"/>）：先到的收集全部文件再压，
    /// 于是只产出一个包，名字取所在文件夹名。
    ///
    /// 只在「恰好一个目标」且非 --silent 时合批：脚本化调用是一个进程压一批，不该等；
    /// 已经拿到多个目标说明已经合过了，也不该等。
    /// </summary>
    /// <returns>null 表示这批由别的进程负责，本进程应安静退出。</returns>
    private static IReadOnlyList<string>? MergeSelection(string verb, IReadOnlyList<string> targets, bool silent)
    {
        if (silent || targets.Count != 1) return targets;

        string folder;
        try { folder = Path.GetDirectoryName(Path.GetFullPath(targets[0])) ?? string.Empty; }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return targets;
        }

        return ShellBatchQueue.Collect(verb + "|" + folder, targets);
    }

    /// <summary>
    /// 跑一次右键解压。加密包缺密码或密码错会弹密码框重试；
    /// --silent（自动化 / 计划任务）下不弹任何东西，让异常照旧走到 Program 的 stderr + 退出码。
    /// </summary>
    private static void RunExtract(string archivePath, bool silent, Action<string?> extract)
    {
        if (silent)
        {
            extract(null);
            return;
        }

        PasswordPrompt.Run(archivePath, password => { extract(password); return true; });
    }
}