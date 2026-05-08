using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AutoUpdate.Shared;
using AutoUpdate.Shared.Services;
using Microsoft.Win32;

namespace WpfAutoUpdater;

public partial class MainWindow : Window
{
    private string _programPath = "POPs_Renewal";
    private string _targetExeName = "";
    private string _configPath;
    private string _tempPath;
    private string _backupPath;
    private bool _isStop = false;
    private bool _ftpConnected;
    private List<string> _fileList = new();
    private FtpDownloadService? _ftpService;
    private CancellationTokenSource? _downloadCts = new();
    private DispatcherTimer? _timer;
    private string? _pendingSelfUpdatePath; // 자가 업데이트 예약 경로

    // 설정값 — 실제 값은 UpdatePath.ini 또는 환경설정 화면에서 주입
    private string _ftpServer = "";
    private string _ftpUser = "";
    private string _ftpPass = "";
    private string _ftpPort = "";
    private string _existingPassword = string.Empty;

    public MainWindow()
    {
        InitializeComponent();

        _configPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "UpdatePath.ini");
        _tempPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "UpdateTemp");
        _backupPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "BACKUP");

        // 로그 폴더 설정
        Logger.LogFolder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Log");

        LoadSettings();
        Loaded += MainWindow_Load;
    }

    private void LoadSettings()
    {
        try
        {
            _programPath = IniFile.Read("업데이트정보", "업데이트경로", _configPath, "POPs_Renewal");
            _targetExeName = IniFile.Read("업데이트정보", "실행파일명", _configPath, "");
            _ftpServer = IniFile.Read("업데이트정보", "FTP서버", _configPath, _ftpServer);
            _ftpUser = IniFile.Read("업데이트정보", "FTP사용자", _configPath, _ftpUser);
            _ftpPass = IniFile.Read("업데이트정보", "FTP암호", _configPath, _ftpPass);
            _ftpPort = IniFile.Read("업데이트정보", "FTP포트", _configPath, "");

            Logger.WriteLog("AUTOUPDATE", "MAIN", "LoadSettings", "설정", $"경로={_programPath}, 서버={_ftpServer}, 실행파일={_targetExeName}");
        }
        catch (Exception ex)
        {
            Logger.Error("LoadSettings", ex);
        }
    }

    private void MainWindow_Load(object sender, RoutedEventArgs e)
    {
        // 시작 시 저장된 테마 적용
        var savedTheme = IniFile.Read("업데이트정보", "테마", _configPath, "Light");
        ApplyTheme(savedTheme);

        lblProgramName.Text = _programPath;
        lblVersion.Text = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "1.0.0.0";
        lblToday.Text = DateTime.Now.ToString("yyyy-MM-dd HH:mm");

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (s, ev) => { lblToday.Text = DateTime.Now.ToString("yyyy-MM-dd HH:mm"); };
        _timer.Start();

        UpdateAutoRunUiState();
        LoadSettingsForm();

        // 원본 호환: "프로그램.exe POPs_Renewal,1,0,0" 형식. args[1]을 콤마로 split해 [1]이 "1"이면 자동실행
        var args = Environment.GetCommandLineArgs();
        bool isAutoMode = false;
        if (args.Length > 1)
        {
            var tokens = args[1].Split(',');
            if (tokens.Length >= 2 && tokens[1] == "1")
                isAutoMode = true;
        }

        if (!isAutoMode)
        {
            Dispatcher.BeginInvoke(async () => await CheckSelfUpdateAsync());
        }

        if (isAutoMode)
        {
            Dispatcher.BeginInvoke(async () => await StartUpdateAsync());
        }
    }

    private async Task CheckSelfUpdateAsync()
    {
        try
        {
            var ghService = new GitHubDownloadService("jeiel85", "open-updater");
            var release = await ghService.GetLatestReleaseInfoAsync();

            if (release == null) return;

            var currentVersion = Assembly.GetExecutingAssembly().GetName().Version;
            if (Version.TryParse(release.TagName.Replace("v", ""), out var latestVersion))
            {
                if (latestVersion > currentVersion)
                {
                    if (AppDialog.Show(this,
                        "업데이터 업데이트",
                        $"업데이터의 새로운 버전({release.TagName})이 발견되었습니다.\n지금 다운로드하고 종료 시 자동으로 업데이트할까요?\n\n(현재 진행 중인 메인 업데이트에는 영향을 주지 않습니다.)",
                        AppDialogButtons.YesNo, AppDialogIcon.Question) == AppDialogResult.Yes)
                    {
                        var asset = release.Assets.FirstOrDefault(a => a.Name == "OpenUpdater.exe");
                        if (asset != null)
                        {
                            var tempFile = Path.Combine(Path.GetTempPath(), $"OpenUpdater_v{latestVersion}.exe");
                            var result = await ghService.DownloadFileAsync(tempFile, asset.BrowserDownloadUrl);

                            if (result.Success)
                            {
                                _pendingSelfUpdatePath = tempFile; // 예약만 함
                                AppDialog.Show(this, "업데이트 예약 완료",
                                    "업데이트가 예약되었습니다.\n프로그램 종료 시 자동으로 적용됩니다.",
                                    AppDialogButtons.Ok, AppDialogIcon.Success);
                            }
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Error("CheckSelfUpdate", ex);
        }
    }

    private void ApplySelfUpdateIfPending()
    {
        if (string.IsNullOrEmpty(_pendingSelfUpdatePath) || !File.Exists(_pendingSelfUpdatePath)) return;

        try
        {
            var currentExe = Process.GetCurrentProcess().MainModule?.FileName;
            if (string.IsNullOrEmpty(currentExe)) return;

            var pid = Process.GetCurrentProcess().Id;
            var batchPath = Path.Combine(Path.GetTempPath(), "update_swap.bat");

            // PID-wait: 프로세스가 종료될 때까지 폴링 후 swap. timeout(2초) 고정보다 견고함.
            var script = $@"@echo off
:waitloop
tasklist /FI ""PID eq {pid}"" 2>NUL | find ""{pid}"" >NUL
if not errorlevel 1 (
  timeout /t 1 /nobreak > nul
  goto waitloop
)
move /y ""{_pendingSelfUpdatePath}"" ""{currentExe}""
if errorlevel 1 (
  timeout /t 2 /nobreak > nul
  move /y ""{_pendingSelfUpdatePath}"" ""{currentExe}""
)
start """" ""{currentExe}""
del ""%~f0""
";
            File.WriteAllText(batchPath, script, Encoding.Default);

            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c \"{batchPath}\"",
                CreateNoWindow = true,
                UseShellExecute = false
            });

            Logger.WriteLog("AUTOUPDATE", "MAIN", "ApplySelfUpdate", "예약실행", $"PID-wait swap: {_pendingSelfUpdatePath} -> {currentExe} (pid={pid})");
        }
        catch (Exception ex)
        {
            Logger.Error("ApplySelfUpdate", ex);
        }
    }

    private async Task StartUpdateAsync()
    {
        SetBusy(true);
        _isStop = false;
        _downloadCts?.Dispose();
        _downloadCts = new CancellationTokenSource();

        try
        {
            // 디스크 여유 공간 사전 검증 (200MB 임계)
            const long minFreeBytes = 200L * 1024 * 1024;
            try
            {
                var rootPath = Path.GetPathRoot(Path.GetFullPath(_tempPath));
                if (!string.IsNullOrEmpty(rootPath))
                {
                    var drive = new DriveInfo(rootPath);
                    if (drive.IsReady && drive.AvailableFreeSpace < minFreeBytes)
                    {
                        var freeMb = drive.AvailableFreeSpace / 1024 / 1024;
                        lblFileName.Text = "디스크 공간 부족";
                        lblFileCheck.Text = $"드라이브 {drive.Name} 의 여유 공간이 부족합니다. (현재 {freeMb} MB)";
                        AppDialog.Show(this, "디스크 공간 부족",
                            $"업데이트를 위해 최소 200MB의 여유 공간이 필요합니다.\n드라이브: {drive.Name}\n현재 여유 공간: {freeMb} MB",
                            AppDialogButtons.Ok, AppDialogIcon.Warning);
                        Logger.WriteLog("AUTOUPDATE", "MAIN", "StartUpdate", "디스크부족", $"{drive.Name} {freeMb}MB");
                        return;
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error("StartUpdate.DiskCheck", ex);
            }

            if (!_ftpConnected || _ftpService == null)
            {
                lblFileName.Text = "FTP 서버 접속 중...";
                lblFileCheck.Text = $"{_ftpServer} 에 접속하고 있습니다.";
                _ftpService = new FtpDownloadService(_ftpServer, _ftpUser, _ftpPass,
                    int.TryParse(_ftpPort, out var p) ? p : 21);
                _ftpService.ProgressChanged += OnDownloadProgress;

                _ftpConnected = await _ftpService.TestConnectionAsync();

                if (!_ftpConnected)
                {
                    lblFileName.Text = "FTP 서버 접속 실패";
                    lblFileCheck.Text = $"서버 {_ftpServer} 에 접속할 수 없습니다. 환경설정을 확인해 주세요.";
                    AppDialog.Show(this, "접속 실패",
                        $"FTP 서버({_ftpServer})에 접속할 수 없습니다.\n네트워크 또는 환경설정을 확인해 주세요.",
                        AppDialogButtons.Ok, AppDialogIcon.Error);
                    return;
                }
            }

            lblFileName.Text = "파일 목록을 가져오는 중...";
            lblFileCheck.Text = $"원격 경로: {_programPath}";
            _fileList = await _ftpService!.GetFileListAsync(_programPath);

            if (_fileList.Count == 0)
            {
                pbAll.Maximum = 1;
                pbAll.Value = 0;
                lblCount.Text = "0/0";
                lblFileName.Text = "다운로드할 파일이 없습니다";
                lblFileCheck.Text = $"원격 경로 '{_programPath}' 에서 업데이트 파일을 찾지 못했습니다.";
                AppDialog.Show(this, "업데이트 없음",
                    $"업데이트 경로 '{_programPath}' 에서 다운로드할 파일을 찾지 못했습니다.\n환경설정에서 경로를 확인해 주세요.",
                    AppDialogButtons.Ok, AppDialogIcon.Info);
                return;
            }

            pbAll.Maximum = _fileList.Count;
            pbAll.Value = 0;
            lblCount.Text = $"0/{_fileList.Count}";

            if (Directory.Exists(_tempPath))
                Directory.Delete(_tempPath, true);
            Directory.CreateDirectory(_tempPath);

            await DownloadFilesAsync();
        }
        catch (Exception ex)
        {
            Logger.Error("StartUpdate", ex);
            lblFileCheck.Text = $"오류: {ex.Message}";
            AppDialog.Show(this, "오류",
                $"업데이트 중 오류가 발생했습니다.\n\n{ex.Message}",
                AppDialogButtons.Ok, AppDialogIcon.Error);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task DownloadFilesAsync()
    {
        int currentFile = 0;
        int succeeded = 0;
        int failed = 0;
        const int maxRetries = 3;

        foreach (var fileInfo in _fileList)
        {
            if (_isStop) break;

            currentFile++;
            pbAll.Value = currentFile;
            lblCount.Text = $"{currentFile}/{_fileList.Count}";

            var parts = fileInfo.Split('|');
            if (parts.Length < 3) { failed++; continue; }

            var remotePath = parts[0];
            var fileName = parts[2];
            var localFile = Path.Combine(_tempPath, fileName);

            lblFileName.Text = fileName;
            pbThis.Value = 0;

            bool fileSucceeded = false;
            for (int retry = 0; retry < maxRetries && !_isStop; retry++)
            {
                try
                {
                    var result = await _ftpService!.DownloadFileAsync(localFile, remotePath, _downloadCts);

                    if (result.Success)
                    {
                        lblFileCheck.Text = $"다운로드 완료: {fileName}";
                        Logger.WriteLog("AUTOUPDATE", "MAIN", "Download", "성공", remotePath);
                        fileSucceeded = true;
                        break;
                    }
                    else
                    {
                        if (_isStop || _downloadCts?.IsCancellationRequested == true) break;
                        lblFileCheck.Text = $"재시도 {retry + 1}/{maxRetries} — {result.ErrorMessage ?? "다운로드 실패"}";
                        await Task.Delay(2000);
                    }
                }
                catch (OperationCanceledException)
                {
                    _isStop = true;
                    break;
                }
                catch (Exception ex)
                {
                    Logger.Error("DownloadFiles", ex);
                    lblFileCheck.Text = $"재시도 {retry + 1}/{maxRetries} — {ex.Message}";
                    await Task.Delay(1000);
                }
            }

            if (fileSucceeded) succeeded++;
            else failed++;
        }

        if (_isStop)
        {
            lblFileCheck.Text = "사용자가 업데이트를 취소했습니다.";
            return;
        }

        if (succeeded == 0)
        {
            lblFileName.Text = "업데이트 실패";
            lblFileCheck.Text = $"{_fileList.Count}개 파일 모두 다운로드에 실패했습니다.";
            AppDialog.Show(this, "업데이트 실패",
                "모든 파일 다운로드에 실패했습니다.\n네트워크 상태를 확인 후 다시 시도해 주세요.",
                AppDialogButtons.Ok, AppDialogIcon.Error);
            return;
        }

        await ApplyUpdatesAsync();

        if (failed == 0)
        {
            lblFileName.Text = "업데이트 완료";
            lblFileCheck.Text = $"{succeeded}개 파일이 성공적으로 적용되었습니다.";

            // 자동실행이 꺼져 있으면 비차단 토스트로 완료 알림 (자동실행 시엔 곧 종료되므로 생략)
            if (chkAutoRun.IsChecked != true)
            {
                AppToast.Show(this, $"업데이트 완료 — {succeeded}개 파일이 적용되었습니다.",
                    AppToastType.Success, 4000);
            }
        }
        else
        {
            lblFileName.Text = "일부 파일 실패";
            lblFileCheck.Text = $"성공 {succeeded}개 / 실패 {failed}개. 자세한 내용은 로그를 확인해 주세요.";
            AppToast.Show(this, $"성공 {succeeded}개 / 실패 {failed}개 — 로그를 확인해 주세요.",
                AppToastType.Warning, 5000);
        }

        if (chkAutoRun.IsChecked == true && failed == 0)
        {
            StartTargetProgram();
        }
    }

    private void OnDownloadProgress(object? sender, DownloadProgress e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            pbThis.Maximum = e.TotalSize > 0 ? e.TotalSize : 1;
            pbThis.Value = e.DownloadedSize;
        });
    }

    private async Task ApplyUpdatesAsync()
    {
        if (!Directory.Exists(_tempPath)) return;

        // ZIP 압축해제 (압축해제된 폴더만 이후 복사 대상으로 사용)
        var zipFiles = Directory.GetFiles(_tempPath, "*.zip", SearchOption.TopDirectoryOnly);
        int corruptedZipCount = 0;
        foreach (var zipFile in zipFiles)
        {
            var extractPath = Path.Combine(_tempPath, Path.GetFileNameWithoutExtension(zipFile));
            try
            {
                if (Directory.Exists(extractPath))
                    Directory.Delete(extractPath, true);
                System.IO.Compression.ZipFile.ExtractToDirectory(zipFile, extractPath, true);
                lblFileCheck.Text = $"압축해제: {Path.GetFileName(zipFile)}";
                Logger.WriteLog("AUTOUPDATE", "MAIN", "Extract", "성공", zipFile);
            }
            catch (Exception ex)
            {
                corruptedZipCount++;
                Logger.Error("ApplyUpdates.Extract", ex);
                Logger.WriteLog("AUTOUPDATE", "MAIN", "Extract", "ZIP손상", zipFile);
                // 손상 파일 삭제 — 다음 실행 시 재다운로드되도록
                try { File.Delete(zipFile); } catch { }
                if (Directory.Exists(extractPath))
                {
                    try { Directory.Delete(extractPath, true); } catch { }
                }
            }
        }

        if (corruptedZipCount > 0)
        {
            lblFileCheck.Text = $"손상된 압축 파일 {corruptedZipCount}개 — 다음 실행 시 재다운로드됩니다.";
            AppDialog.Show(this, "압축 해제 실패",
                $"{corruptedZipCount}개의 압축 파일이 손상되어 적용되지 않았습니다.\n다음 업데이트 시 자동으로 재다운로드됩니다.",
                AppDialogButtons.Ok, AppDialogIcon.Warning);
        }

        if (!Directory.Exists(_backupPath))
            Directory.CreateDirectory(_backupPath);

        // ZIP 파일 자체는 복사 대상에서 제외
        var allFiles = Directory.GetFiles(_tempPath, "*.*", SearchOption.AllDirectories);
        var copyTargets = allFiles.Where(f => !f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)).ToArray();

        var baseFull = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory)
            .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var currentExeFull = Path.GetFullPath(Process.GetCurrentProcess().MainModule?.FileName ?? "");

        foreach (var file in copyTargets)
        {
            var relativePath = file.Substring(_tempPath.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var destPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, relativePath);
            var destFull = Path.GetFullPath(destPath);

            // Path traversal 방어 — 설치 폴더 밖으로 빠져나가는 경로 차단
            if (!destFull.StartsWith(baseFull, StringComparison.OrdinalIgnoreCase))
            {
                Logger.WriteLog("AUTOUPDATE", "MAIN", "Apply", "차단", $"BaseDirectory 외부 경로: {destFull}");
                continue;
            }

            // 자기 자신 EXE 보호 — 메인 채널이 OpenUpdater.exe 를 갱신하려 하면 스킵 (셀프업데이트는 별도 흐름)
            if (string.Equals(destFull, currentExeFull, StringComparison.OrdinalIgnoreCase))
            {
                Logger.WriteLog("AUTOUPDATE", "MAIN", "Apply", "자가갱신스킵", destFull);
                continue;
            }

            if (Path.GetExtension(destPath).Equals(".exe", StringComparison.OrdinalIgnoreCase))
            {
                var procName = Path.GetFileNameWithoutExtension(destPath);
                var currentProcessName = Path.GetFileNameWithoutExtension(currentExeFull);
                if (!string.Equals(procName, currentProcessName, StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var p in Process.GetProcessesByName(procName))
                    {
                        try { p.Kill(); } catch { }
                    }
                    await Task.Delay(500);
                }
            }

            try
            {
                if (File.Exists(destPath + "_OLD"))
                    File.Delete(destPath + "_OLD");
                if (File.Exists(destPath))
                    File.Move(destPath, destPath + "_OLD");

                var dir = Path.GetDirectoryName(destPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                File.Copy(file, destPath, true);

                Logger.WriteLog("AUTOUPDATE", "MAIN", "Apply", "복사", destPath);
            }
            catch (Exception ex)
            {
                Logger.Error("ApplyUpdates.Copy", ex);
            }
        }
    }

    private void SetBusy(bool busy)
    {
        btnUpdate.IsEnabled = !busy;
        navSettings.IsEnabled = !busy;
    }

    private void StartTargetProgram()
    {
        try
        {
            ApplySelfUpdateIfPending();

            var exePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, _targetExeName);
            if (File.Exists(exePath))
            {
                Process.Start(new ProcessStartInfo(exePath) { UseShellExecute = true });
                Application.Current.Shutdown();
            }
            else
            {
                AppDialog.Show(this, "실행 실패",
                    $"실행 파일을 찾을 수 없습니다: {_targetExeName}\n환경설정에서 실행 파일명을 확인해 주세요.",
                    AppDialogButtons.Ok, AppDialogIcon.Warning);
            }
        }
        catch (Exception ex)
        {
            Logger.Error("StartTargetProgram", ex);
        }
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }

    private async void btnUpdate_Click(object sender, RoutedEventArgs e)
    {
        await StartUpdateAsync();
    }

    private void btnCancel_Click(object sender, RoutedEventArgs e)
    {
        _isStop = true;
        _downloadCts?.Cancel();
        ApplySelfUpdateIfPending();
        Application.Current.Shutdown();
    }

    private void btnClose_Click(object sender, RoutedEventArgs e)
    {
        btnCancel_Click(sender, e);
    }

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (panelUpdate == null || panelSettings == null) return;

        if (sender == navSettings)
        {
            // 설정 탭 진입 시 항상 INI에서 최신 값을 다시 읽어 폼에 채움
            LoadSettingsForm();
            panelUpdate.Visibility = Visibility.Collapsed;
            panelSettings.Visibility = Visibility.Visible;
        }
        else
        {
            panelSettings.Visibility = Visibility.Collapsed;
            panelUpdate.Visibility = Visibility.Visible;
        }
    }

    private void LoadSettingsForm()
    {
        if (txtFtpServer == null) return;

        txtFtpServer.Text = IniFile.Read("업데이트정보", "FTP서버", _configPath, _ftpServer);
        txtFtpPort.Text = IniFile.Read("업데이트정보", "FTP포트", _configPath, "21");
        txtFtpUser.Text = IniFile.Read("업데이트정보", "FTP사용자", _configPath, _ftpUser);

        // PasswordBox에는 평문을 채우지 않음 — 별도 필드에 보관 + 상태 라벨로 가시화
        _existingPassword = IniFile.Read("업데이트정보", "FTP암호", _configPath, "");
        txtFtpPass.Password = string.Empty;
        UpdatePasswordStatus();

        txtProgramPath.Text = IniFile.Read("업데이트정보", "업데이트경로", _configPath, _programPath);
        txtExeName.Text = IniFile.Read("업데이트정보", "실행파일명", _configPath, _targetExeName);
    }

    private void UpdatePasswordStatus()
    {
        if (txtFtpPassStatus == null) return;

        bool typing = !string.IsNullOrEmpty(txtFtpPass.Password);
        bool storedExists = !string.IsNullOrEmpty(_existingPassword);

        if (typing)
        {
            txtFtpPassStatus.Text = "● 새 암호 입력 중 — 적용 시 갱신됩니다.";
            txtFtpPassStatus.Foreground = new SolidColorBrush(Color.FromRgb(0x16, 0xA3, 0x4A));
        }
        else if (storedExists)
        {
            txtFtpPassStatus.Text = $"● 저장된 암호 있음 ({_existingPassword.Length}자) — 비워 두면 그대로 유지됩니다.";
            txtFtpPassStatus.Foreground = new SolidColorBrush(Color.FromRgb(0x00, 0x78, 0xD4));
        }
        else
        {
            txtFtpPassStatus.Text = "● 저장된 암호 없음 — 새 암호를 입력하세요.";
            txtFtpPassStatus.Foreground = new SolidColorBrush(Color.FromRgb(0x66, 0x66, 0x66));
        }
    }

    private void txtFtpPass_PasswordChanged(object sender, RoutedEventArgs e)
    {
        UpdatePasswordStatus();
    }

    private void btnSettingsCancel_Click(object sender, RoutedEventArgs e)
    {
        // 변경 사항 폐기 후 업데이트 탭으로 복귀
        LoadSettingsForm();
        navUpdate.IsChecked = true;
    }

    private void UpdateAutoRunUiState()
    {
        if (chkAutoRun == null || lblAutoRunTarget == null) return;

        if (string.IsNullOrWhiteSpace(_targetExeName))
        {
            chkAutoRun.IsChecked = false;
            chkAutoRun.IsEnabled = false;
            lblAutoRunTarget.Visibility = Visibility.Collapsed;
        }
        else
        {
            chkAutoRun.IsEnabled = true;
            lblAutoRunTarget.Text = $"(실행 파일: {_targetExeName})";
            lblAutoRunTarget.Visibility = Visibility.Visible;
        }
    }

    // 테마 토큰 (라이트/다크)
    private static readonly Dictionary<string, Color> LightColors = new()
    {
        { "Primary",              Color.FromRgb(0x00, 0x78, 0xD4) },
        { "PrimaryHover",         Color.FromRgb(0x10, 0x6E, 0xBE) },
        { "PrimaryPressed",       Color.FromRgb(0x00, 0x5A, 0x9E) },
        { "PrimaryTint",          Color.FromRgb(0xE1, 0xF0, 0xFF) },
        { "Surface",              Color.FromRgb(0xFF, 0xFF, 0xFF) },
        { "Sidebar",              Color.FromRgb(0xF3, 0xF3, 0xF3) },
        { "SurfaceContainer",     Color.FromRgb(0xEE, 0xEE, 0xEE) },
        { "SurfaceContainerHigh", Color.FromRgb(0xE8, 0xE8, 0xE8) },
        { "BorderSoft",           Color.FromRgb(0xDA, 0xDA, 0xDA) },
        { "Divider",              Color.FromRgb(0xE5, 0xE5, 0xE5) },
        { "OnSurface",            Color.FromRgb(0x1A, 0x1A, 0x1A) },
        { "OnSurfaceVariant",     Color.FromRgb(0x66, 0x66, 0x66) },
        { "Tertiary",             Color.FromRgb(0x97, 0x47, 0x00) },
        { "TertiaryContainer",    Color.FromRgb(0xFF, 0xF4, 0xE5) },
        { "TertiaryBorder",       Color.FromRgb(0xFF, 0xD8, 0x9A) },
        { "Error",                Color.FromRgb(0xBA, 0x1A, 0x1A) },
    };

    private static readonly Dictionary<string, Color> DarkColors = new()
    {
        // 가이드 명세서의 Primary #0078D4를 라이트/다크 공통 사용 → 흰색 텍스트와 WCAG AA 대비
        { "Primary",              Color.FromRgb(0x00, 0x78, 0xD4) },
        { "PrimaryHover",         Color.FromRgb(0x1A, 0x8A, 0xE0) },
        { "PrimaryPressed",       Color.FromRgb(0x00, 0x5A, 0x9E) },
        { "PrimaryTint",          Color.FromRgb(0x0E, 0x2A, 0x47) },
        { "Surface",              Color.FromRgb(0x13, 0x13, 0x13) },
        { "Sidebar",              Color.FromRgb(0x1B, 0x1B, 0x1C) },
        { "SurfaceContainer",     Color.FromRgb(0x26, 0x26, 0x27) },
        { "SurfaceContainerHigh", Color.FromRgb(0x32, 0x32, 0x33) },
        { "BorderSoft",           Color.FromRgb(0x39, 0x39, 0x39) },
        { "Divider",              Color.FromRgb(0x2A, 0x2A, 0x2A) },
        { "OnSurface",            Color.FromRgb(0xFF, 0xFF, 0xFF) },
        { "OnSurfaceVariant",     Color.FromRgb(0xA0, 0xA0, 0xA0) },
        { "Tertiary",             Color.FromRgb(0xFF, 0xB6, 0x89) },
        { "TertiaryContainer",    Color.FromRgb(0x3A, 0x24, 0x10) },
        { "TertiaryBorder",       Color.FromRgb(0x5C, 0x39, 0x20) },
        { "Error",                Color.FromRgb(0xFF, 0xB4, 0xAB) },
    };

    private string _currentTheme = "Light";

    private void ApplyTheme(string theme)
    {
        var palette = theme == "Dark" ? DarkColors : LightColors;
        foreach (var kv in palette)
        {
            // BAML 컴파일러가 SolidColorBrush를 Frozen으로 만들 수 있어
            // Color 변경 대신 새 인스턴스로 교체. DynamicResource가 새 값을 픽업함.
            Resources[kv.Key] = new SolidColorBrush(kv.Value);
        }
        _currentTheme = theme == "Dark" ? "Dark" : "Light";

        if (rdoThemeLight != null && rdoThemeDark != null)
        {
            if (_currentTheme == "Dark") rdoThemeDark.IsChecked = true;
            else rdoThemeLight.IsChecked = true;
        }
    }

    private void Theme_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;

        var newTheme = (sender == rdoThemeDark) ? "Dark" : "Light";
        if (newTheme == _currentTheme) return;

        ApplyTheme(newTheme);
        try
        {
            IniFile.Write("업데이트정보", "테마", newTheme, _configPath);
            Logger.WriteLog("AUTOUPDATE", "MAIN", "Theme", "변경", newTheme);
        }
        catch (Exception ex)
        {
            Logger.Error("Theme_Checked", ex);
        }
    }

    private void btnSettingsSave_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            IniFile.Write("업데이트정보", "FTP서버", txtFtpServer.Text, _configPath);
            IniFile.Write("업데이트정보", "FTP포트", txtFtpPort.Text, _configPath);
            IniFile.Write("업데이트정보", "FTP사용자", txtFtpUser.Text, _configPath);

            // 빈 입력 시 기존 암호 보존 — 환경설정 진입만으로 암호가 사라지는 것을 방지
            var passwordToSave = string.IsNullOrEmpty(txtFtpPass.Password)
                ? _existingPassword
                : txtFtpPass.Password;
            IniFile.Write("업데이트정보", "FTP암호", passwordToSave, _configPath);

            IniFile.Write("업데이트정보", "업데이트경로", txtProgramPath.Text, _configPath);
            IniFile.Write("업데이트정보", "실행파일명", txtExeName.Text, _configPath);

            Logger.WriteLog("AUTOUPDATE", "MAIN", "SettingsSave", "설정저장", "성공");

            // 메모리상 설정값 갱신 + 헤더 라벨 갱신
            LoadSettings();
            lblProgramName.Text = _programPath;
            UpdateAutoRunUiState();

            // 서버/계정이 바뀌었을 수 있으므로 다음 업데이트 시 재접속하도록 초기화
            if (_ftpService != null)
            {
                _ftpService.ProgressChanged -= OnDownloadProgress;
                _ftpService = null;
            }
            _ftpConnected = false;

            navUpdate.IsChecked = true;

            AppToast.Show(this, "설정이 저장되었습니다.", AppToastType.Success, 2500);
        }
        catch (Exception ex)
        {
            Logger.Error("SettingsSave", ex);
            AppDialog.Show(this, "오류",
                $"설정 저장 실패: {ex.Message}",
                AppDialogButtons.Ok, AppDialogIcon.Error);
        }
    }
}