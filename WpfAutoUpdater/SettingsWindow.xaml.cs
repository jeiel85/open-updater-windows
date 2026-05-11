using System;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using AutoUpdate.Shared;

namespace WpfAutoUpdater;

public partial class SettingsWindow : Window
{
    private readonly string _configPath;
    private string _existingPassword = string.Empty;

    public SettingsWindow(string configPath)
    {
        InitializeComponent();
        _configPath = configPath;
        LoadSettings();
    }

    private void LoadSettings()
    {
        txtFtpServer.Text = IniFile.Read("업데이트정보", "FTP서버", _configPath, "");
        txtFtpPort.Text = IniFile.Read("업데이트정보", "FTP포트", _configPath, "21");
        txtFtpUser.Text = IniFile.Read("업데이트정보", "FTP사용자", _configPath, "");

        // 보안상 PasswordBox에는 채우지 않고, 기존 값은 별도 보관
        _existingPassword = IniFile.Read("업데이트정보", "FTP암호", _configPath, "");
        txtFtpPass.Password = string.Empty;
        UpdatePasswordStatus();

        txtProgramPath.Text = IniFile.Read("업데이트정보", "업데이트경로", _configPath, "POPs_Renewal");
        txtExeName.Text = IniFile.Read("업데이트정보", "실행파일명", _configPath, "POPs_Renewal.exe");
    }

    private void UpdatePasswordStatus()
    {
        bool typing = !string.IsNullOrEmpty(txtFtpPass.Password);
        bool storedExists = !string.IsNullOrEmpty(_existingPassword);

        if (typing)
        {
            txtFtpPassStatus.Text = "● 새 암호 입력 중 — 저장 시 갱신됩니다.";
            txtFtpPassStatus.Foreground = new SolidColorBrush(Color.FromRgb(0x16, 0xA3, 0x4A));
        }
        else if (storedExists)
        {
            txtFtpPassStatus.Text = $"● 저장된 암호 있음 ({_existingPassword.Length}자) — 비워 두면 그대로 유지됩니다.";
            txtFtpPassStatus.Foreground = new SolidColorBrush(Color.FromRgb(0x1A, 0x5D, 0xAE));
        }
        else
        {
            txtFtpPassStatus.Text = "● 저장된 암호 없음 — 새 암호를 입력하세요.";
            txtFtpPassStatus.Foreground = new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF));
        }
    }

    private void txtFtpPass_PasswordChanged(object sender, RoutedEventArgs e)
    {
        UpdatePasswordStatus();
    }

    private void btnSave_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            IniFile.Write("업데이트정보", "FTP서버", txtFtpServer.Text, _configPath);
            IniFile.Write("업데이트정보", "FTP포트", txtFtpPort.Text, _configPath);
            IniFile.Write("업데이트정보", "FTP사용자", txtFtpUser.Text, _configPath);

            // 입력이 비어 있으면 기존 암호 보존, 입력이 있을 때만 갱신
            var passwordToSave = string.IsNullOrEmpty(txtFtpPass.Password)
                ? _existingPassword
                : txtFtpPass.Password;
            IniFile.Write("업데이트정보", "FTP암호", passwordToSave, _configPath);

            IniFile.Write("업데이트정보", "업데이트경로", txtProgramPath.Text, _configPath);
            IniFile.Write("업데이트정보", "실행파일명", txtExeName.Text, _configPath);

            Logger.WriteLog("AUTOUPDATE", "SETTINGS", "Save", "설정저장", "성공");
            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            Logger.Error("SettingsSave", ex);
            MessageBox.Show($"설정 저장 실패: {ex.Message}", "오류", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void btnCancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }
}