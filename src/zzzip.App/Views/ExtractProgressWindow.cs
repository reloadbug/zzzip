using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using zzzip.App.Ui;
using zzzip.Core;

namespace zzzip.App.Views;

/// <summary>
/// 解压进度窗口。右键菜单解压时用的（以前右键解压完全没有进度，
/// 用户只能对着不动的资源管理器猜它还在不在干活）。
///
/// 窗口自己管进度显示，不依赖 Application 的消息循环：调用方负责
/// PushFrame 泵消息（见 <see cref="Services.ShellVerbRunner"/>）。
/// </summary>
public sealed class ExtractProgressWindow : Window
{
    private readonly ProgressBar _bar = new()
    {
        Height = 8,
        Minimum = 0,
        Maximum = 100,
        IsIndeterminate = false,
        Margin = new Thickness(0, 6, 0, 4),
    };

    private readonly TextBlock _status = new()
    {
        Margin = new Thickness(0, 0, 0, 4),
        Foreground = Theme.TextSecondaryBrush,
        TextWrapping = TextWrapping.Wrap,
    };

    private readonly TextBlock _file = new()
    {
        Margin = new Thickness(0, 0, 0, 8),
        Foreground = Theme.TextSecondaryBrush,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    private readonly Button _cancel = new()
    {
        Content = "取消",
        Width = 76,
        Height = 28,
        IsCancel = true,
        HorizontalAlignment = HorizontalAlignment.Right,
    };

    private readonly CancellationTokenSource _cts;

    /// <param name="title">正在解压的文件名（显示在标题行）。</param>
    /// <param name="cts">取消信号来源；由调用方持有并在结束时释放。</param>
    public ExtractProgressWindow(string title, CancellationTokenSource cts)
    {
        _cts = cts;
        Title = "正在解压";
        Width = 420;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Brushes.White;
        FontFamily = Theme.UiFont;
        FontSize = 12;
        ShowInTaskbar = false;
        Content = BuildLayout(title);
    }

    /// <summary>用户点了「取消」。</summary>
    public CancellationToken Token => _cts.Token;

    public void UpdateProgress(ArchiveProgress p)
    {
        var pct = (int)Math.Round(p.FileFraction * 100);
        if (pct < 0) pct = 0;
        if (pct > 100) pct = 100;

        _bar.Value = pct;
        _status.Text = pct > 0 ? string.Format("{0}%", pct) : "正在解压...";
        if (!string.IsNullOrEmpty(p.CurrentFile))
            _file.Text = p.CurrentFile;
    }

    /// <summary>更新提示文字。解压跑在后台线程，所以这里要自己切回 UI 线程。</summary>
    public void SetMessage(string text)
    {
        var dispatcher = Dispatcher;
        if (dispatcher.CheckAccess())
            _status.Text = text;
        else
            dispatcher.BeginInvoke(new Action(() => _status.Text = text), DispatcherPriority.Background);
    }

    public void RequestCancel() => _cts.Cancel();

    private UIElement BuildLayout(string title)
    {
        var root = new StackPanel { Margin = new Thickness(16) };

        root.Children.Add(new TextBlock
        {
            Text = string.IsNullOrEmpty(title) ? "正在解压" : "正在解压：" + title,
            FontWeight = FontWeights.SemiBold,
            FontSize = 13,
            Margin = new Thickness(0, 0, 0, 6),
            TextWrapping = TextWrapping.Wrap,
        });

        root.Children.Add(_bar);
        root.Children.Add(_status);
        root.Children.Add(_file);
        root.Children.Add(_cancel);

        _cancel.Click += (_, _) => RequestCancel();

        return root;
    }
}
