using System.Windows;
using System.Windows.Threading;
using zzzip.Core;

namespace zzzip.App.Services;

/// <summary>
/// 把内核的进度回调搬到 UI 线程。解压跑在后台线程，窗口在主线程，
/// 所以这里统一用 Dispatcher.BeginInvoke 更新，不阻塞后台线程。
/// </summary>
public sealed class UiProgress : IProgress<ArchiveProgress>
{
    private readonly Action<ArchiveProgress> _apply;

    public UiProgress(Action<ArchiveProgress> apply) => _apply = apply;

    public void Report(ArchiveProgress value)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            _apply(value);
            return;
        }

        dispatcher.BeginInvoke(new Action(() => _apply(value)), DispatcherPriority.Background);
    }
}
