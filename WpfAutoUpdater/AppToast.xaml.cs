using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace WpfAutoUpdater;

public enum AppToastType { Info, Success, Warning, Error }

public partial class AppToast : Window
{
    private static readonly string[] ColorKeys =
    {
        "Primary", "Surface", "BorderSoft",
        "OnSurface", "OnSurfaceVariant",
        "Tertiary", "TertiaryContainer", "Error",
    };

    private static AppToast? _current;
    private DispatcherTimer? _autoCloseTimer;

    public AppToast()
    {
        InitializeComponent();
    }

    public static void Show(Window owner, string message,
        AppToastType type = AppToastType.Info, int durationMs = 3000)
    {
        // 동시 1개만 표시 — 기존 토스트 즉시 닫음
        _current?.CloseImmediate();

        var toast = new AppToast { Owner = owner };
        toast.SyncThemeFrom(owner);
        toast.Configure(message, type);
        _current = toast;

        toast.Loaded += (_, _) =>
        {
            toast.PositionRelativeTo(owner);
            toast.PlayShowAnimation();
            toast.StartAutoClose(durationMs);
        };
        toast.Show();
    }

    private void SyncThemeFrom(Window owner)
    {
        foreach (var key in ColorKeys)
        {
            if (owner.Resources[key] is SolidColorBrush b)
                Resources[key] = new SolidColorBrush(b.Color);
        }
        if (owner.Resources["PrimaryTint"] is SolidColorBrush pt)
            Resources["InfoContainer"] = new SolidColorBrush(pt.Color);
    }

    private void Configure(string message, AppToastType type)
    {
        lblMessage.Text = message;
        switch (type)
        {
            case AppToastType.Success:
                iconGlyph.Text = "✓";
                iconBox.Background = new SolidColorBrush(Color.FromRgb(0xDC, 0xF5, 0xE5));
                iconGlyph.Foreground = new SolidColorBrush(Color.FromRgb(0x16, 0xA3, 0x4A));
                break;
            case AppToastType.Warning:
                iconGlyph.Text = "!";
                iconBox.Background = (SolidColorBrush)Resources["TertiaryContainer"];
                iconGlyph.Foreground = (SolidColorBrush)Resources["Tertiary"];
                break;
            case AppToastType.Error:
                iconGlyph.Text = "✕";
                if (Resources["Error"] is SolidColorBrush err)
                {
                    iconBox.Background = new SolidColorBrush(err.Color) { Opacity = 0.18 };
                    iconGlyph.Foreground = new SolidColorBrush(err.Color);
                }
                break;
            case AppToastType.Info:
            default:
                iconGlyph.Text = "ℹ";
                iconBox.Background = (SolidColorBrush)Resources["InfoContainer"];
                iconGlyph.Foreground = (SolidColorBrush)Resources["Primary"];
                break;
        }
    }

    private void PositionRelativeTo(Window owner)
    {
        const double margin = 24;
        Left = owner.Left + owner.ActualWidth - ActualWidth - margin;
        Top = owner.Top + owner.ActualHeight - ActualHeight - margin;
    }

    private void PlayShowAnimation()
    {
        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        BeginAnimation(OpacityProperty, fade);

        var slide = new DoubleAnimation(20, 0, TimeSpan.FromMilliseconds(280))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        slideTransform.BeginAnimation(TranslateTransform.YProperty, slide);
    }

    private void StartAutoClose(int durationMs)
    {
        _autoCloseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(durationMs) };
        _autoCloseTimer.Tick += (_, _) =>
        {
            _autoCloseTimer.Stop();
            FadeOutAndClose();
        };
        _autoCloseTimer.Start();
    }

    private void FadeOutAndClose()
    {
        var fade = new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(220))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        fade.Completed += (_, _) => CloseImmediate();
        BeginAnimation(OpacityProperty, fade);
    }

    private void CloseImmediate()
    {
        try
        {
            _autoCloseTimer?.Stop();
            _autoCloseTimer = null;
            if (ReferenceEquals(_current, this)) _current = null;
            Close();
        }
        catch { }
    }
}
