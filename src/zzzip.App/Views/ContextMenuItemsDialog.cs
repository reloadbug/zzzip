using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using zzzip.ShellReg;

namespace zzzip.App.Views;

/// <summary>
/// 【右键菜单项设置】对话框：逐项设置显隐、文字、顺序、置顶/置底，以及是否把整段收进
/// 一个单独的子菜单（用户说的「显示在单独的分组里」）。
///
/// 【为什么顺序要用上下按钮而不是拖拽】Windows 对静态 verb 只认子键名的字典序，
/// 自定义顺序 = 把列表顺序折算成键名里的两位序号（zzzip.01.add / zzzip.02.add…）。
/// 按钮式排序让「第几项」这件事在界面上是明确的，不需要用户理解注册表。
/// </summary>
public sealed class ContextMenuItemsDialog : Window
{
    private readonly MenuSettings _settings;

    private readonly StackPanel _body = new() { Margin = new Thickness(16, 8, 16, 8) };
    private readonly TextBlock _hint = new()
    {
        Foreground = Brushes.Gray,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(16, 0, 16, 8),
    };

    public ContextMenuItemsDialog(MenuSettings settings)
    {
        _settings = settings.Clone();

        Title = "右键菜单项设置";
        Width = 660;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Brushes.White;
        FontFamily = Ui.Theme.UiFont;
        FontSize = 12;
        Content = BuildLayout();
        Rebuild();
    }

    /// <summary>用户确认后的设置（点「确定」才有效）。</summary>
    public MenuSettings Settings => _settings;

    // ---------------------------------------------------------------- 布局

    private UIElement BuildLayout()
    {
        var root = new StackPanel();

        root.Children.Add(new TextBlock
        {
            Text = "右键菜单项",
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(16, 12, 16, 4),
        });
        root.Children.Add(_hint);

        root.Children.Add(new Border
        {
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xE3, 0xE6, 0xE9)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Background = Brushes.White,
            Margin = new Thickness(16, 0, 16, 8),
            Child = new ScrollViewer
            {
                MaxHeight = 460,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = _body,
            },
        });

        root.Children.Add(BuildButtons());
        return root;
    }

    private UIElement BuildButtons()
    {
        var reset = new Button { Content = "恢复默认", Width = 88, Height = 30, Margin = new Thickness(0, 12, 8, 0), HorizontalAlignment = HorizontalAlignment.Left };
        var ok = new Button { Content = "确定", Width = 88, Height = 30, IsDefault = true, Margin = new Thickness(0, 12, 8, 0) };
        var cancel = new Button { Content = "取消", Width = 76, Height = 30, IsCancel = true, Margin = new Thickness(0, 12, 0, 0) };

        reset.Click += (_, _) => ResetToFactory();
        ok.Click += (_, _) => { DialogResult = true; Close(); };

        var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        right.Children.Add(ok);
        right.Children.Add(cancel);

        var grid = new Grid { Margin = new Thickness(16, 0, 16, 16) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(reset, 0);
        Grid.SetColumn(right, 1);
        grid.Children.Add(reset);
        grid.Children.Add(right);
        return grid;
    }

    // ---------------------------------------------------------------- 内容

    private void Rebuild()
    {
        _body.Children.Clear();
        _hint.Text = _settings.Cascade
            ? "当前是「层叠模式」：每段只保留第一项作为入口，其余项会收进层叠子菜单；这里排的顺序依然有效。"
            : "取消勾选即不显示该项；顺序由上下箭头调整；「置顶 / 置底」会排到整个右键菜单的最上 / 最下方。";

        AddSection(_settings.File, "文件与文件夹（右键普通文件、文件夹、驱动器）", submenuHint: "把这些项收进一个单独的子菜单");
        AddSection(_settings.More, "「其他压缩命令」子菜单内容", submenuHint: null);
        AddSection(_settings.Archive, "压缩包（右键 .zip / .7z 等）", submenuHint: "把这些项收进一个单独的子菜单");
    }

    private void AddSection(MenuSectionSettings section, string title, string? submenuHint)
    {
        // 层叠模式下「其他压缩命令」不展开，置灰提示但仍然可编辑
        _body.Children.Add(new TextBlock
        {
            Text = title,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(10, 12, 0, 4),
            Foreground = Brushes.Black,
        });

        if (submenuHint is not null)
        {
            var box = new CheckBox
            {
                Content = submenuHint + "（一级菜单只留一个入口）",
                IsChecked = section.Submenu,
                Margin = new Thickness(10, 0, 0, 6),
                IsEnabled = section.CanSubmenu,
            };
            box.Checked += (_, _) => { section.Submenu = true; };
            box.Unchecked += (_, _) => { section.Submenu = false; };
            _body.Children.Add(box);
        }
        else
        {
            _body.Children.Add(new TextBlock
            {
                Text = "这些项固定显示在「其他压缩命令 ▸」子菜单里。",
                Foreground = Brushes.Gray,
                Margin = new Thickness(10, 0, 0, 6),
            });
        }

        foreach (var item in section.Items.ToList())
            _body.Children.Add(BuildRow(section, item));

        _body.Children.Add(new Border
        {
            Height = 1,
            Background = new SolidColorBrush(Color.FromRgb(0xEE, 0xF0, 0xF2)),
            Margin = new Thickness(10, 8, 10, 4),
        });
    }

    private UIElement BuildRow(MenuSectionSettings section, MenuItemOption item)
    {
        var grid = new Grid { Margin = new Thickness(10, 2, 0, 2) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });

        var visible = new CheckBox
        {
            IsChecked = item.Visible,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "取消勾选后该项不会出现在右键菜单里",
        };
        visible.Checked += (_, _) => item.Visible = true;
        visible.Unchecked += (_, _) => { item.Visible = false; };
        Grid.SetColumn(visible, 0);

        var label = new TextBox
        {
            Text = item.Label,
            Padding = new Thickness(4, 3, 4, 3),
            VerticalContentAlignment = VerticalAlignment.Center,
            ToolTip = "菜单上显示的文字；留空或改回「" + item.DefaultLabel + "」都等于用默认文字",
        };
        label.TextChanged += (_, _) =>
        {
            var text = label.Text.Trim();
            item.CustomLabel = text.Length == 0 || text == item.DefaultLabel ? null : text;
        };
        Grid.SetColumn(label, 1);

        var placement = new ComboBox { Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        placement.Items.Add("常规位置");
        placement.Items.Add("置顶");
        placement.Items.Add("置底");
        placement.SelectedIndex = item.Placement switch
        {
            MenuPlacement.Top => 1,
            MenuPlacement.Bottom => 2,
            _ => 0,
        };
        placement.SelectionChanged += (_, _) =>
            item.Placement = placement.SelectedIndex switch
            {
                1 => MenuPlacement.Top,
                2 => MenuPlacement.Bottom,
                _ => MenuPlacement.Inner,
            };
        Grid.SetColumn(placement, 2);

        var up = new Button { Content = "▲", Width = 28, Height = 24, Margin = new Thickness(4, 0, 0, 0), ToolTip = "上移" };
        var down = new Button { Content = "▼", Width = 28, Height = 24, Margin = new Thickness(4, 0, 0, 0), ToolTip = "下移" };
        up.Click += (_, _) => Move(section, item, -1);
        down.Click += (_, _) => Move(section, item, +1);
        Grid.SetColumn(up, 3);
        Grid.SetColumn(down, 4);

        grid.Children.Add(visible);
        grid.Children.Add(label);
        grid.Children.Add(placement);
        grid.Children.Add(up);
        grid.Children.Add(down);
        return grid;
    }

    private void Move(MenuSectionSettings section, MenuItemOption item, int delta)
    {
        var index = section.Items.IndexOf(item);
        var target = index + delta;
        if (index < 0 || target < 0 || target >= section.Items.Count) return;

        section.Items.RemoveAt(index);
        section.Items.Insert(target, item);
        _settings.Reindex();
        Rebuild();
    }

    private void ResetToFactory()
    {
        var defaults = MenuSettings.CreateDefault();
        foreach (var section in _settings.Sections)
        {
            var source = defaults.Sections.FirstOrDefault(s => s.Id == section.Id);
            if (source is null) continue;

            section.Submenu = false;
            // 出厂顺序就是默认顺序；用户自加的项（理论上没有）保留在末尾
            section.Items.Clear();
            section.Items.AddRange(source.Items.Select(i => i.Clone()));
        }

        _settings.Normalize();
        Rebuild();
    }
}
