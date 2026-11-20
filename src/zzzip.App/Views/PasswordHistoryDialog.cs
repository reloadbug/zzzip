using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using zzzip.App.Ui;
using zzzip.Core;

namespace zzzip.App.Views;

/// <summary>
/// 【常用压缩包密码】管理窗口：看得到每个密码的明文（需求就是「密码可以查看」）、
/// 可以删掉某一个或全部清空。密码本文件位置也写在下面，方便用户自己备份。
/// </summary>
public sealed class PasswordHistoryDialog : Window
{
    private readonly PasswordVault _vault = PasswordVault.Shared;
    private readonly ListBox _list = new() { Height = 200, Margin = new Thickness(0, 0, 0, 8) };
    private readonly TextBlock _empty = new()
    {
        Text = "还没有记住任何密码。解压加密包时勾选「记住此密码」就会出现在这里。",
        Foreground = Theme.TextSecondaryBrush,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 0, 0, 8),
        Visibility = Visibility.Collapsed,
    };
    private readonly TextBlock _path = new()
    {
        Foreground = Theme.TextSecondaryBrush,
        TextWrapping = TextWrapping.Wrap,
        FontSize = 11,
        Margin = new Thickness(0, 8, 0, 0),
    };

    public PasswordHistoryDialog()
    {
        Title = "常用密码";
        Width = 420;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Brushes.White;
        FontFamily = Theme.UiFont;
        FontSize = 12;
        Content = BuildLayout();
        Refresh();
    }

    private UIElement BuildLayout()
    {
        var root = new StackPanel { Margin = new Thickness(16) };

        root.Children.Add(new TextBlock
        {
            Text = "解压加密压缩包时可以直接从「常用密码」里选，不用每次手输。",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10),
        });

        root.Children.Add(_empty);
        root.Children.Add(_list);

        var remove = new Button { Content = "删除选中", Width = 88, Height = 28, Margin = new Thickness(0, 0, 8, 0) };
        remove.Click += (_, _) => RemoveSelected();
        var clear = new Button { Content = "清空全部", Width = 88, Height = 28, Margin = new Thickness(0, 0, 8, 0) };
        clear.Click += (_, _) => ClearAll();
        var close = new Button { Content = "关闭", Width = 76, Height = 28, IsCancel = true, IsDefault = true };
        close.Click += (_, _) => Close();

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(remove);
        buttons.Children.Add(clear);
        buttons.Children.Add(close);
        root.Children.Add(buttons);

        root.Children.Add(_path);
        return root;
    }

    private void Refresh()
    {
        var entries = _vault.Entries.ToList();
        _list.ItemsSource = entries;
        _list.Visibility = entries.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _empty.Visibility = entries.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        _path.Text = "密码本文件：" + SafePath();
    }

    private string SafePath()
    {
        try { return _vault.FilePath; }
        catch { return "（不可用）"; }
    }

    private void RemoveSelected()
    {
        if (_list.SelectedItem is not string picked) return;
        _vault.Remove(picked);
        Refresh();
    }

    private void ClearAll()
    {
        if (_vault.Entries.Count == 0) return;
        var answer = MessageBox.Show(this, "确定清空全部常用密码吗？此操作不可撤销。", "zzzip",
            MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer != MessageBoxResult.OK) return;

        _vault.Clear();
        Refresh();
    }
}
