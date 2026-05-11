using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace WpfAutoUpdater;

public enum AppDialogIcon { Info, Warning, Error, Question, Success }
public enum AppDialogButtons { Ok, OkCancel, YesNo }
public enum AppDialogResult { Ok, Cancel, Yes, No }

public partial class AppDialog : Window
{
    private static readonly string[] ColorKeys =
    {
        "Primary", "PrimaryHover", "PrimaryPressed",
        "Surface", "SurfaceContainer", "SurfaceContainerHigh",
        "BorderSoft", "OnSurface", "OnSurfaceVariant",
        "Tertiary", "TertiaryContainer",
        "Error",
    };

    public AppDialogResult Result { get; private set; } = AppDialogResult.Cancel;

    public AppDialog()
    {
        InitializeComponent();
    }

    public static AppDialogResult Show(Window? owner, string title, string message,
        AppDialogButtons buttons = AppDialogButtons.Ok,
        AppDialogIcon icon = AppDialogIcon.Info)
    {
        var dlg = new AppDialog();
        if (owner != null)
        {
            dlg.Owner = owner;
            dlg.SyncThemeFrom(owner);
        }
        dlg.Configure(title, message, buttons, icon);
        dlg.ShowDialog();
        return dlg.Result;
    }

    private void SyncThemeFrom(Window owner)
    {
        // owner Window의 SolidColorBrush 색상값을 읽어 자기 Resources에 새 인스턴스로 등록.
        // DynamicResource 바인딩이 자동 갱신되어 라이트/다크 일관성 확보.
        foreach (var key in ColorKeys)
        {
            if (owner.Resources[key] is SolidColorBrush b)
            {
                Resources[key] = new SolidColorBrush(b.Color);
            }
        }

        // owner에 없는 InfoContainer는 PrimaryTint 값으로 매핑
        if (owner.Resources["PrimaryTint"] is SolidColorBrush pt)
        {
            Resources["InfoContainer"] = new SolidColorBrush(pt.Color);
        }
    }

    private void Configure(string title, string message, AppDialogButtons buttons, AppDialogIcon icon)
    {
        lblTitle.Text = title;
        lblMessage.Text = message;
        ApplyIcon(icon);
        ApplyButtons(buttons);
    }

    private void ApplyIcon(AppDialogIcon icon)
    {
        switch (icon)
        {
            case AppDialogIcon.Warning:
                iconGlyph.Text = "!";
                iconBox.Background = (SolidColorBrush)Resources["TertiaryContainer"];
                iconGlyph.Foreground = (SolidColorBrush)Resources["Tertiary"];
                break;
            case AppDialogIcon.Error:
                iconGlyph.Text = "✕";
                if (Resources["Error"] is SolidColorBrush err)
                {
                    iconBox.Background = new SolidColorBrush(err.Color) { Opacity = 0.18 };
                    iconGlyph.Foreground = new SolidColorBrush(err.Color);
                }
                break;
            case AppDialogIcon.Question:
                iconGlyph.Text = "?";
                iconBox.Background = (SolidColorBrush)Resources["InfoContainer"];
                iconGlyph.Foreground = (SolidColorBrush)Resources["Primary"];
                break;
            case AppDialogIcon.Success:
                iconGlyph.Text = "✓";
                iconBox.Background = new SolidColorBrush(Color.FromRgb(0xDC, 0xF5, 0xE5));
                iconGlyph.Foreground = new SolidColorBrush(Color.FromRgb(0x16, 0xA3, 0x4A));
                break;
            case AppDialogIcon.Info:
            default:
                iconGlyph.Text = "ℹ";
                iconBox.Background = (SolidColorBrush)Resources["InfoContainer"];
                iconGlyph.Foreground = (SolidColorBrush)Resources["Primary"];
                break;
        }
    }

    private void ApplyButtons(AppDialogButtons buttons)
    {
        switch (buttons)
        {
            case AppDialogButtons.OkCancel:
                btnMid.Visibility = Visibility.Visible;
                btnMid.Content = "취소";
                btnMid.Tag = AppDialogResult.Cancel;
                btnRight.Content = "확인";
                btnRight.Tag = AppDialogResult.Ok;
                break;
            case AppDialogButtons.YesNo:
                btnMid.Visibility = Visibility.Visible;
                btnMid.Content = "아니오";
                btnMid.Tag = AppDialogResult.No;
                btnRight.Content = "예";
                btnRight.Tag = AppDialogResult.Yes;
                break;
            case AppDialogButtons.Ok:
            default:
                btnMid.Visibility = Visibility.Collapsed;
                btnRight.Content = "확인";
                btnRight.Tag = AppDialogResult.Ok;
                break;
        }
    }

    private void OnLeftClick(object sender, RoutedEventArgs e) => CloseWith(btnLeft.Tag);
    private void OnMidClick(object sender, RoutedEventArgs e) => CloseWith(btnMid.Tag);
    private void OnRightClick(object sender, RoutedEventArgs e) => CloseWith(btnRight.Tag);

    private void CloseWith(object? tag)
    {
        if (tag is AppDialogResult r) Result = r;
        Close();
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }
}
