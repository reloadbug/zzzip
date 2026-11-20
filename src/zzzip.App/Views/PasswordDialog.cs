using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using zzzip.App.Ui;
using zzzip.Core;

namespace zzzip.App.Views;

/// <summary>
/// 「这个压缩包需要密码」对话框。
///
/// 什么时候出现：打开加密包、一键解压、右键「解压到…」时，7-Zip 回报缺密码或密码错，
/// 由 <see cref="Services.PasswordPrompt"/> 弹它；密码错时会带一行红字提示重输。
/// 密码框支持「显示密码」与「常用密码」下拉（见 <see cref="PasswordField"/>）。
/// </summary>
public sealed class PasswordDialog : Window
{
    private readonly PasswordField _field = new();
    private readonly TextBlock _error = new()
    {
        Margin = new Thickness(0, 0, 0, 8),
        Foreground = new SolidColorBrush(Color.FromRgb(0xD0, 0x30, 0x30)),
        TextWrapping = TextWrapping.Wrap,
        Visibility = Visibility.Collapsed,
    };

    public PasswordDialog(string archivePath, string? errorText = null)
    {
        Title = "输入密码";
        Width = 430;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Brushes.White;
        FontFamily = Theme.UiFont;
        FontSize = 12;
        Content = BuildLayout(archivePath, errorText);

        Loaded += (_, _) => _field.FocusInput();
    }

    /// <summary>用户输入的密码。</summary>
    public string Password => _field.Password;

    /// <summary>是否要把这个密码记进常用密码。</summary>
    public bool Remember => _field.Remember;

    /// <summary>
    /// 弹一次密码框。<paramref name="errorText"/> 非空时按「上次输错了」来展示。
    /// 用户点取消返回 null（调用方据此中止，不算错误）。
    /// </summary>
    public static PasswordDialog? Ask(Window? owner, string archivePath, string? errorText = null)
    {
        var dialog = new PasswordDialog(archivePath, errorText);
        if (owner is not null && owner.IsLoaded)
        {
            dialog.Owner = owner;
            dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        return dialog.ShowDialog() == true ? dialog : null;
    }

    private UIElement BuildLayout(string archivePath, string? errorText)
    {
        var root = new StackPanel { Margin = new Thickness(16) };

        var name = Path.GetFileName(archivePath);
        root.Children.Add(new TextBlock
        {
            Text = string.IsNullOrEmpty(name) ? "该压缩包需要密码" : $"「{name}」需要密码",
            FontWeight = FontWeights.SemiBold,
            FontSize = 13,
            Margin = new Thickness(0, 0, 0, 6),
            TextWrapping = TextWrapping.Wrap,
        });

        root.Children.Add(new TextBlock
        {
            Text = errorText is null ? "这个压缩包已加密，请输入打开它用的密码。" : "密码不正确，请重新输入：",
            Margin = new Thickness(0, 0, 0, 8),
            Foreground = Theme.TextSecondaryBrush,
            TextWrapping = TextWrapping.Wrap,
        });

        if (errorText is not null)
        {
            _error.Text = "请输入这个压缩包的正确密码。";
            _error.Visibility = Visibility.Visible;
            root.Children.Add(_error);
        }

        // 错误行之后留一点空隙再放密码框
        _field.Margin = new Thickness(0, errorText is null ? 2 : 4, 0, 0);
        root.Children.Add(_field);

        root.Children.Add(new TextBlock
        {
            Text = $"密码只用于这次解压。勾选「记住此密码」会存进常用密码（明文保存在本机：{VaultPath()}）。",
            Margin = new Thickness(0, 10, 0, 0),
            Foreground = Theme.TextSecondaryBrush,
            TextWrapping = TextWrapping.Wrap,
        });

        root.Children.Add(BuildButtons());
        return root;
    }

    private static string VaultPath()
    {
        try { return PasswordVault.DefaultFilePath(); }
        catch { return "本机"; }
    }

    private UIElement BuildButtons()
    {
        var ok = new Button { Content = "确定", Width = 88, Height = 30, IsDefault = true, Margin = new Thickness(0, 12, 8, 0) };
        var cancel = new Button { Content = "取消", Width = 76, Height = 30, IsCancel = true, Margin = new Thickness(0, 12, 0, 0) };
        ok.Click += (_, _) =>
        {
            if (_field.Password.Length == 0)
            {
                _error.Text = "请先输入密码。";
                _error.Visibility = Visibility.Visible;
                _field.FocusInput();
                return;
            }
            DialogResult = true;
            Close();
        };

        var panel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        panel.Children.Add(ok);
        panel.Children.Add(cancel);
        return panel;
    }
}
