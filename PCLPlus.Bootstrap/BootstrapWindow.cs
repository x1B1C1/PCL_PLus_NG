using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PCLPlus.Bootstrap;

/// <summary>PCL_Plus 启动器启动画面：logo、进度与错误提示。</summary>
internal sealed class BootstrapWindow : Window
{
    private static readonly Brush BackgroundBrush = Brush("#16181C");
    private static readonly Brush TextBrush = Brush("#F2F3F5");
    private static readonly Brush MutedBrush = Brush("#8E9299");
    private static readonly Brush AccentBrush = Brush("#3B82F6");

    private readonly TextBlock _status = new();
    private readonly TextBlock _detail = new();
    private readonly TextBlock _percent = new();
    private readonly ProgressBar _progress = new();
    private readonly StackPanel _actions = new();
    private readonly TextBlock _error = new();

    public BootstrapWindow()
    {
        Title = "PCL_Plus NG Dev";
        Width = 560;
        Height = 360;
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
            BorderThickness = new Thickness(1)
        };

        Grid root = new();

        Button close = new()
        {
            Content = "\uE8BB",
            Width = 38,
            Height = 32,
            FontSize = 12,
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            Background = Brushes.Transparent,
            Foreground = Brush("#9AA0A8"),
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 8, 8, 0)
        };
        close.Click += (_, _) => Application.Current.Shutdown();
        root.Children.Add(close);

        StackPanel body = new()
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(36, 18, 36, 24)
        };

        Image logo = new()
        {
            Width = 96,
            Height = 96,
            Stretch = Stretch.UniformToFill,
            Source = LoadLogo(),
            Margin = new Thickness(0, 0, 0, 18)
        };
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
        body.Children.Add(logo);

        body.Children.Add(new TextBlock
        {
            Text = "PCL_Plus",
            FontSize = 26,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextBrush,
            HorizontalAlignment = HorizontalAlignment.Center
        });

        _status.Text = "正在进入主界面";
        _status.FontSize = 13;
        _status.Foreground = MutedBrush;
        _status.HorizontalAlignment = HorizontalAlignment.Center;
        _status.Margin = new Thickness(0, 8, 0, 0);
        body.Children.Add(_status);

        _progress.Width = 360;
        _progress.Height = 6;
        _progress.Minimum = 0;
        _progress.Maximum = 100;
        _progress.Value = 0;
        _progress.Foreground = AccentBrush;
        _progress.Background = Brush("#2C2F35");
        _progress.BorderThickness = new Thickness(0);
        _progress.Margin = new Thickness(0, 26, 0, 8);
        body.Children.Add(_progress);

        _percent.Text = "0%";
        _percent.FontSize = 11;
        _percent.Foreground = MutedBrush;
        _percent.HorizontalAlignment = HorizontalAlignment.Right;
        _percent.Width = 360;
        _percent.Margin = new Thickness(0, 0, 0, 6);
        body.Children.Add(_percent);

        _detail.Text = "正在读取内置组件清单…";
        _detail.FontSize = 10.5;
        _detail.Width = 360;
        _detail.TextWrapping = TextWrapping.Wrap;
        _detail.TextAlignment = TextAlignment.Center;
        _detail.Foreground = Brush("#6F747C");
        _detail.Margin = new Thickness(0, 4, 0, 0);
        body.Children.Add(_detail);

        _error.FontSize = 12;
        _error.Width = 400;
        _error.TextWrapping = TextWrapping.Wrap;
        _error.TextAlignment = TextAlignment.Center;
        _error.Foreground = Brush("#F87171");
        _error.Margin = new Thickness(0, 16, 0, 0);
        _error.Visibility = Visibility.Collapsed;
        body.Children.Add(_error);

        Button quit = new()
        {
            Content = "退出",
            Width = 92,
            Height = 32,
            Margin = new Thickness(0, 16, 0, 0),
            Background = Brush("#2C2F35"),
            Foreground = TextBrush,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            Visibility = Visibility.Collapsed
        };
        quit.Click += (_, _) => Application.Current.Shutdown();
        _actions.Children.Add(quit);
        body.Children.Add(_actions);

        root.Children.Add(body);
        shell.Child = root;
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

    public void SetProgress(double value)
    {
        double percent = Math.Clamp(value, 0, 100);
        _progress.Value = percent;
        _percent.Text = Math.Round(percent) + "%";
    }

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
