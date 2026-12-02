using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PCLPlus.Bootstrap;

/// <summary>PCL_Plus 启动器风格的自修复窗口。</summary>
internal sealed class BootstrapWindow : Window
{
    private static readonly Brush BackgroundBrush = Brush("#15171B");
    private static readonly Brush RailBrush = Brush("#1A1C20");
    private static readonly Brush CardBrush = Brush("#202226");
    private static readonly Brush TextBrush = Brush("#F2F3F5");
    private static readonly Brush MutedBrush = Brush("#8E9299");
    private static readonly Brush AccentBrush = Brush("#3B82F6");

    private readonly TextBlock _status = new();
    private readonly TextBlock _detail = new();
    private readonly ProgressBar _progress = new();
    private readonly StackPanel _actions = new();
    private readonly TextBlock _error = new();

    public BootstrapWindow()
    {
        Title = "PCL_Plus NG Dev";
        Width = 1040;
        Height = 620;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        ShowInTaskbar = true;

        try
        {
            Icon = BitmapFrame.Create(new Uri(
                "pack://application:,,,/PCL_Plus.Bootstrap;component/Assets/app.ico",
                UriKind.Absolute));
        }
        catch
        {
            // 图标失败不影响启动。
        }

        Border shell = new()
        {
            Background = BackgroundBrush,
            CornerRadius = new CornerRadius(16),
            BorderBrush = new SolidColorBrush(Color.FromArgb(36, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            ClipToBounds = true
        };

        Grid layout = new();
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(92) });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        Border rail = BuildRail();
        Grid.SetColumn(rail, 0);
        layout.Children.Add(rail);

        Grid content = BuildContent();
        Grid.SetColumn(content, 1);
        layout.Children.Add(content);

        shell.Child = layout;
        Content = shell;

        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState != MouseButtonState.Pressed)
            {
                return;
            }

            try
            {
                DragMove();
            }
            catch (InvalidOperationException)
            {
                // 拖动期间窗口状态变化时忽略。
            }
        };
    }

    private Border BuildRail()
    {
        StackPanel stack = new()
        {
            Margin = new Thickness(0, 18, 0, 16),
            HorizontalAlignment = HorizontalAlignment.Center
        };

        Image logo = new()
        {
            Width = 40,
            Height = 40,
            Stretch = Stretch.UniformToFill,
            Source = LoadLogo(),
            Margin = new Thickness(0, 0, 0, 22)
        };
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
        stack.Children.Add(logo);

        stack.Children.Add(NavGlyph("\uE768", 16));
        stack.Children.Add(NavGlyph("\uE896", 16));
        stack.Children.Add(NavGlyph("\uEB51", 18));
        stack.Children.Add(NavGlyph("\uE71B", 16));
        stack.Children.Add(NavGlyph("\uE713", 16));
        stack.Children.Add(NavGlyph("\uE712", 18));

        Border avatar = new()
        {
            Width = 36,
            Height = 36,
            CornerRadius = new CornerRadius(8),
            Background = Brush("#26282E"),
            BorderBrush = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 0, 6),
            VerticalAlignment = VerticalAlignment.Bottom,
            Child = new TextBlock
            {
                Text = "NG",
                FontSize = 11,
                Foreground = MutedBrush,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };

        Grid railGrid = new();
        railGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        railGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        railGrid.Children.Add(stack);
        Grid.SetRow(avatar, 1);
        railGrid.Children.Add(avatar);

        return new Border
        {
            Background = RailBrush,
            CornerRadius = new CornerRadius(16, 0, 0, 16),
            Padding = new Thickness(0),
            Child = railGrid
        };
    }

    private Grid BuildContent()
    {
        Grid grid = new() { Margin = new Thickness(26, 18, 26, 20) };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        Grid header = new();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        TextBlock title = new()
        {
            Text = "启动器",
            FontSize = 28,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextBrush,
            VerticalAlignment = VerticalAlignment.Center
        };
        header.Children.Add(title);

        StackPanel controls = new()
        {
            Orientation = Orientation.Horizontal,
            Background = Brush("#1E2024"),
            VerticalAlignment = VerticalAlignment.Top
        };
        controls.Children.Add(WindowButton("\uE706", () => { }));
        controls.Children.Add(WindowButton("\uE921", () => WindowState = WindowState.Minimized));
        controls.Children.Add(WindowButton("\uE8BB", () => Application.Current.Shutdown()));
        Grid.SetColumn(controls, 1);
        header.Children.Add(controls);

        Grid.SetRow(header, 0);
        grid.Children.Add(header);

        Border card = new()
        {
            Background = CardBrush,
            CornerRadius = new CornerRadius(14),
            BorderBrush = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(22, 20, 22, 20),
            Margin = new Thickness(0, 20, 0, 0)
        };

        StackPanel body = new();
        body.Children.Add(new TextBlock
        {
            Text = "启动日志",
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextBrush,
            Margin = new Thickness(0, 0, 0, 16)
        });

        _status.Text = "正在校验启动器组件…";
        _status.FontSize = 14;
        _status.Foreground = TextBrush;
        _status.Margin = new Thickness(0, 0, 0, 10);
        body.Children.Add(_status);

        _progress.Height = 6;
        _progress.Minimum = 0;
        _progress.Maximum = 100;
        _progress.Value = 0;
        _progress.Foreground = AccentBrush;
        _progress.Background = Brush("#2C2F35");
        _progress.BorderThickness = new Thickness(0);
        _progress.Margin = new Thickness(0, 0, 0, 14);
        body.Children.Add(_progress);

        _detail.Text = "正在读取内置组件清单…";
        _detail.FontSize = 11;
        _detail.TextWrapping = TextWrapping.Wrap;
        _detail.Foreground = MutedBrush;
        _detail.Margin = new Thickness(0, 0, 0, 4);
        body.Children.Add(_detail);

        StackPanel info = new() { Margin = new Thickness(0, 18, 0, 0) };
        info.Children.Add(InfoRow("启动桩", "PCL_Plus NG Dev · 自修复"));
        info.Children.Add(InfoRow("缓存目录", ".pcl_cache（隐藏）"));
        info.Children.Add(InfoRow("校验方式", "SHA256 逐文件校验"));
        body.Children.Add(info);

        _error.FontSize = 12;
        _error.Foreground = Brush("#F87171");
        _error.TextWrapping = TextWrapping.Wrap;
        _error.Margin = new Thickness(0, 12, 0, 0);
        _error.Visibility = Visibility.Collapsed;
        body.Children.Add(_error);

        Button quit = new()
        {
            Content = "退出",
            Width = 88,
            Height = 32,
            Margin = new Thickness(0, 18, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
            Background = Brush("#2C2F35"),
            Foreground = TextBrush,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            Visibility = Visibility.Collapsed
        };
        quit.Click += (_, _) => Application.Current.Shutdown();
        _actions.Children.Add(quit);
        body.Children.Add(_actions);

        card.Child = body;
        Grid.SetRow(card, 1);
        grid.Children.Add(card);

        return grid;
    }

    private static Button WindowButton(string text, Action action)
    {
        Button button = new()
        {
            Content = text,
            Width = 42,
            Height = 34,
            FontSize = 14,
            Background = Brushes.Transparent,
            Foreground = Brush("#B4B8BE"),
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            FontFamily = new FontFamily("Segoe MDL2 Assets")
        };
        button.Click += (_, _) => action();
        return button;
    }

    private static TextBlock NavGlyph(string text, double size) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = Brush("#6F747C"),
        HorizontalAlignment = HorizontalAlignment.Center,
        Margin = new Thickness(0, 12, 0, 12),
        FontFamily = new FontFamily("Segoe MDL2 Assets")
    };

    private static Grid InfoRow(string label, string value)
    {
        Grid row = new() { Margin = new Thickness(0, 4, 0, 4) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        TextBlock name = new()
        {
            Text = label,
            FontSize = 11.5,
            Foreground = MutedBrush,
            VerticalAlignment = VerticalAlignment.Center
        };
        row.Children.Add(name);

        TextBlock text = new()
        {
            Text = value,
            FontSize = 11.5,
            Foreground = Brush("#C9CCD2"),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        return row;
    }

    private static BitmapImage? LoadLogo()
    {
        try
        {
            BitmapImage image = new(new Uri(
                "pack://application:,,,/PCL_Plus.Bootstrap;component/Assets/logo.png",
                UriKind.Absolute));
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }

    private static SolidColorBrush Brush(string hex) =>
        (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;

    public void SetStatus(string text) => _status.Text = text;

    public void SetDetail(string text) => _detail.Text = text;

    public void SetProgress(double value) => _progress.Value = Math.Clamp(value, 0, 100);

    public void ShowError(string message)
    {
        _error.Text = message;
        _error.Visibility = Visibility.Visible;
        if (_actions.Children.Count > 0 && _actions.Children[0] is Button quit)
        {
            quit.Visibility = Visibility.Visible;
        }
    }
}
