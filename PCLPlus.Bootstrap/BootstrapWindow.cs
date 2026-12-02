using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PCLPlus.Bootstrap;

/// <summary>PCL_Plus 风格的自修复启动窗口，替代原先的黑框控制台。</summary>
internal sealed class BootstrapWindow : Window
{
    private readonly TextBlock _status = new();
    private readonly TextBlock _detail = new();
    private readonly ProgressBar _progress = new();
    private readonly StackPanel _actions = new();
    private readonly TextBlock _error = new();

    public BootstrapWindow()
    {
        Title = "PCL_Plus 启动器";
        Width = 560;
        Height = 330;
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
            Background = new SolidColorBrush(Color.FromRgb(24, 26, 30)),
            CornerRadius = new CornerRadius(14),
            BorderBrush = new SolidColorBrush(Color.FromArgb(38, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(26, 22, 26, 22)
        };

        Grid grid = new();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        Grid header = new() { Margin = new Thickness(0, 0, 0, 18) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        Image logo = new()
        {
            Width = 56,
            Height = 56,
            Stretch = Stretch.UniformToFill,
            Source = LoadLogo()
        };
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);

        StackPanel titles = new() { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock
        {
            Text = "PCL_Plus",
            FontSize = 24,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(242, 243, 245))
        });
        titles.Children.Add(new TextBlock
        {
            Text = "自修复启动桩 · NG Dev",
            FontSize = 11,
            Margin = new Thickness(0, 4, 0, 0),
            Foreground = new SolidColorBrush(Color.FromRgb(142, 146, 153))
        });

        Button close = new()
        {
            Content = "×",
            Width = 30,
            Height = 30,
            FontSize = 18,
            Background = Brushes.Transparent,
            Foreground = new SolidColorBrush(Color.FromRgb(180, 184, 190)),
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top
        };
        close.Click += (_, _) => Application.Current.Shutdown();

        Grid.SetColumn(logo, 0);
        Grid.SetColumn(titles, 1);
        Grid.SetColumn(close, 2);
        header.Children.Add(logo);
        header.Children.Add(titles);
        header.Children.Add(close);

        _status.Text = "正在校验启动器组件…";
        _status.FontSize = 14;
        _status.Foreground = new SolidColorBrush(Color.FromRgb(224, 226, 230));
        _status.Margin = new Thickness(0, 0, 0, 10);

        _progress.Height = 6;
        _progress.Minimum = 0;
        _progress.Maximum = 100;
        _progress.Value = 0;
        _progress.Foreground = new SolidColorBrush(Color.FromRgb(59, 130, 246));
        _progress.Background = new SolidColorBrush(Color.FromRgb(44, 47, 53));
        _progress.BorderThickness = new Thickness(0);
        _progress.Margin = new Thickness(0, 0, 0, 10);

        _detail.Text = "正在读取内置组件清单…";
        _detail.FontSize = 11;
        _detail.TextWrapping = TextWrapping.Wrap;
        _detail.Foreground = new SolidColorBrush(Color.FromRgb(142, 146, 153));

        _error.FontSize = 13;
        _error.Foreground = new SolidColorBrush(Color.FromRgb(248, 113, 113));
        _error.TextWrapping = TextWrapping.Wrap;
        _error.Margin = new Thickness(0, 14, 0, 0);
        _error.Visibility = Visibility.Collapsed;

        Button quit = new()
        {
            Content = "退出",
            Width = 92,
            Height = 34,
            Margin = new Thickness(0, 16, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
            Background = new SolidColorBrush(Color.FromRgb(44, 47, 53)),
            Foreground = new SolidColorBrush(Color.FromRgb(242, 243, 245)),
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            Visibility = Visibility.Collapsed
        };
        quit.Click += (_, _) => Application.Current.Shutdown();
        _actions.Children.Add(quit);

        Grid.SetRow(header, 0);
        Grid.SetRow(_status, 1);
        Grid.SetRow(_progress, 2);
        Grid.SetRow(_detail, 3);
        grid.Children.Add(header);
        grid.Children.Add(_status);
        grid.Children.Add(_progress);
        grid.Children.Add(_detail);

        StackPanel body = new();
        body.Children.Add(grid);
        body.Children.Add(_error);
        body.Children.Add(_actions);
        shell.Child = body;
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

    public void SetStatus(string text) => _status.Text = text;

    public void SetDetail(string text) => _detail.Text = text;

    public void SetProgress(double value) => _progress.Value = Math.Clamp(value, 0, 100);

    public void ShowError(string message)
    {
        _error.Text = message;
        _error.Visibility = Visibility.Visible;
        Button? quit = _actions.Children.Count > 0 ? _actions.Children[0] as Button : null;
        if (quit != null)
        {
            quit.Visibility = Visibility.Visible;
        }
    }
}
