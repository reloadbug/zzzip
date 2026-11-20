using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using zzzip.App.Ui;
using zzzip.Core;

namespace zzzip.App.Views;

/// <summary>
/// 密码输入控件（解压、加密、开启加密包三处共用）。三件事合成一个整体：
///  1. 密码框默认遮成圆点，但勾「显示密码」就能看明文 —— 用户要求「密码可以查看，不是只能显示星号」，
///     输错密码时最常见的痛苦就是看不见自己输的是什么；
///  2. 「常用密码」下拉：从密码本里一键选，不用每次回忆；
///  3. 「记住此密码」勾选框：决定这次输入的密码要不要进密码本。
///
/// 实现上用一个 <see cref="PasswordBox"/> 与一个 <see cref="TextBox"/> 叠在同一格里、
/// 按需切换可见性：PasswordBox 负责遮，TextBox 负责露。两者的内容靠 <c>_syncing</c>
/// 标志互相同步，避免互相触发形成死循环。
/// </summary>
public sealed class PasswordField : StackPanel
{
    private readonly TextBox _plain = new() { Margin = new Thickness(0, 2, 0, 2), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly PasswordBox _masked = new() { Margin = new Thickness(0, 2, 0, 2), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly ComboBox _history = new() { Margin = new Thickness(0, 2, 6, 0), MinWidth = 140 };
    private readonly CheckBox _show = new() { Content = "显示密码", Margin = new Thickness(10, 2, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly CheckBox _remember = new() { Content = "记住此密码", Margin = new Thickness(10, 2, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _manage = new() { Content = "管理…", Width = 60, Margin = new Thickness(0, 2, 0, 0) };

    private bool _syncing;

    public PasswordField(bool showRemember = true)
    {
        Orientation = Orientation.Vertical;

        _history.ItemsSource = Array.Empty<string>();
        _history.SelectionChanged += (_, _) => OnHistoryPicked();

        _plain.TextChanged += (_, _) =>
        {
            if (_syncing) return;
            _syncing = true;
            _masked.Password = _plain.Text;
            _syncing = false;
        };
        _masked.PasswordChanged += (_, _) =>
        {
            if (_syncing) return;
            _syncing = true;
            _plain.Text = _masked.Password;
            _syncing = false;
        };

        _show.Checked += (_, _) => SwitchToPlain();
        _show.Unchecked += (_, _) => SwitchToMasked();
        _manage.Click += (_, _) => ManageHistory();

        _remember.IsChecked = showRemember;
        _remember.Visibility = showRemember ? Visibility.Visible : Visibility.Collapsed;

        // 第一行：常用密码下拉 + 管理按钮
        var historyRow = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
        var manageHost = _manage;
        DockPanel.SetDock(manageHost, Dock.Right);
        historyRow.Children.Add(manageHost);
        historyRow.Children.Add(_history);
        Children.Add(historyRow);

        // 第二行：密码框 + 两个勾选框
        var boxHost = new Grid();
        boxHost.Children.Add(_masked);
        boxHost.Children.Add(_plain);
        _plain.Visibility = Visibility.Collapsed;

        var checks = new StackPanel { Orientation = Orientation.Horizontal };
        checks.Children.Add(_show);
        checks.Children.Add(_remember);

        var inputRow = new DockPanel();
        DockPanel.SetDock(checks, Dock.Right);
        inputRow.Children.Add(checks);
        inputRow.Children.Add(boxHost);
        Children.Add(inputRow);

        RefreshHistory();
    }

    /// <summary>当前输入的密码（明文就一个来源，两个控件始终同步）。</summary>
    public string Password
    {
        get => _plain.Text;
        set
        {
            _syncing = true;
            _plain.Text = value ?? string.Empty;
            _masked.Password = value ?? string.Empty;
            _syncing = false;
        }
    }

    /// <summary>用户是否勾了「记住此密码」。</summary>
    public bool Remember
    {
        get => _remember.IsChecked == true;
        set
        {
            _remember.IsChecked = value;
            _remember.Visibility = Visibility.Visible;
        }
    }

    /// <summary>默认是否勾「记住此密码」（解压对话框里默认勾上，符合「常用密码」的预期）。</summary>
    public bool ShowRememberOption
    {
        get => _remember.Visibility == Visibility.Visible;
        set => _remember.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>重新从密码本读一遍（管理对话框关掉之后要刷新，否则下拉里还是旧的）。</summary>
    public void RefreshHistory()
    {
        var entries = PasswordVault.Shared.Entries.ToList();
        _history.ItemsSource = entries;
        _history.Visibility = entries.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        var hasHistory = entries.Count > 0;
        _manage.Visibility = hasHistory ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>把焦点放进密码框（对话框打开时用）。</summary>
    public void FocusInput()
    {
        if (_show.IsChecked == true) _plain.Focus(); else _masked.Focus();
        Keyboard.Focus(_show.IsChecked == true ? _plain : (UIElement)_masked);
    }

    private void SwitchToPlain()
    {
        _plain.Text = _masked.Password;
        _plain.Visibility = Visibility.Visible;
        _masked.Visibility = Visibility.Collapsed;
        _plain.CaretIndex = _plain.Text.Length;
        _plain.Focus();
    }

    private void SwitchToMasked()
    {
        _masked.Password = _plain.Text;
        _masked.Visibility = Visibility.Visible;
        _plain.Visibility = Visibility.Collapsed;
        _masked.Focus();
    }

    private void OnHistoryPicked()
    {
        if (_history.SelectedItem is not string picked) return;
        Password = picked;
        // 选完就还原成「未选择」：否则再点一次同一个密码不会触发 SelectionChanged
        _history.SelectedIndex = -1;
    }

    private void ManageHistory()
    {
        var dialog = new PasswordHistoryDialog();
        Window? owner = Window.GetWindow(this);
        if (owner is not null) dialog.Owner = owner;
        dialog.WindowStartupLocation = owner is not null
            ? WindowStartupLocation.CenterOwner
            : WindowStartupLocation.CenterScreen;
        dialog.ShowDialog();
        RefreshHistory();
    }
}
