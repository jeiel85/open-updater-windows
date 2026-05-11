using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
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

            // 원본 호환: 다운로드 시작 직전 로컬 EXE + 고정 프로세스 일괄 종료
            await PreKillTargetProcessesAsync();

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

    /// <summary>
    /// 원본(frmMain.cs btnUpdateRenew_Click)의 폴더별 정책을 그대로 포팅:
    /// - Compulsion: readonly 해제 + 강제 덮어쓰기 + (DLL/OCX면 regsvr32 등록)
    /// - Patch    : DBName이 bluepot1121/roro1121 + VCAT 버전 체크 통과 시에만 덮어쓰기
    /// - Default  : 기존 파일이 없을 때만 복사 (기존 보호) — 루트에만
    /// - Etc      : 기존 파일이 없을 때만 복사 + 하위 폴더 구조 유지
    /// - 그 외    : 안전 기본 = readonly 해제 + 덮어쓰기
    /// - Update.inf: BaseDir 루트 + BACKUP/ 양쪽 복사
    /// </summary>
    private async Task ApplyUpdatesAsync()
    {
        if (!Directory.Exists(_tempPath)) return;

        if (!Directory.Exists(_backupPath))
            Directory.CreateDirectory(_backupPath);

        var baseDir = AppDomain.CurrentDomain.BaseDirectory;
        var baseFull = Path.GetFullPath(baseDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var currentExeFull = Path.GetFullPath(Process.GetCurrentProcess().MainModule?.FileName ?? "");

        // === 1단계: ZIP 압축해제 ===
        lblFileName.Text = "압축 해제 중...";
        lblFileCheck.Text = "";
        var zipFiles = Directory.GetFiles(_tempPath, "*.zip", SearchOption.TopDirectoryOnly);
        int corruptedZipCount = 0;
        var zipExtracts = new List<(string ZipName, string ExtractPath, string[] Files)>();

        foreach (var zipFile in zipFiles)
        {
            var zipName = Path.GetFileNameWithoutExtension(zipFile);
            var extractPath = Path.Combine(_tempPath, zipName);
            lblFileCheck.Text = $"압축 해제: {Path.GetFileName(zipFile)}";
            await Task.Delay(50);

            try
            {
                if (Directory.Exists(extractPath))
                    Directory.Delete(extractPath, true);
                // ZIP 내부 entry name이 CP949(MS949)로 인코딩된 경우 — 한글 파일명 정상 복원
                // net48엔 ExtractToDirectory의 4-인수(overwrite) 오버로드가 없어 수동 추출
                await Task.Run(() =>
                {
                    using (var archive = System.IO.Compression.ZipFile.Open(
                        zipFile, System.IO.Compression.ZipArchiveMode.Read,
                        System.Text.Encoding.GetEncoding(949)))
                    {
                        foreach (var entry in archive.Entries)
                        {
                            var dest = Path.Combine(extractPath, entry.FullName);
                            if (string.IsNullOrEmpty(entry.Name))
                            {
                                // 디렉토리 엔트리
                                Directory.CreateDirectory(dest);
                                continue;
                            }
                            var destDir = Path.GetDirectoryName(dest);
                            if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
                                Directory.CreateDirectory(destDir);
                            entry.ExtractToFile(dest, overwrite: true);
                        }
                    }
                });
                var files = Directory.GetFiles(extractPath, "*.*", SearchOption.AllDirectories);
                zipExtracts.Add((zipName, extractPath, files));
                Logger.WriteLog("AUTOUPDATE", "MAIN", "Extract", "성공", $"{zipName} ({files.Length}개 파일)");
            }
            catch (Exception ex)
            {
                corruptedZipCount++;
                Logger.Error("ApplyUpdates.Extract", ex);
                Logger.WriteLog("AUTOUPDATE", "MAIN", "Extract", "ZIP손상", zipFile);
                try { File.Delete(zipFile); } catch { }
                if (Directory.Exists(extractPath))
                {
                    try { Directory.Delete(extractPath, true); } catch { }
                }
            }
        }

        if (corruptedZipCount > 0)
        {
            AppDialog.Show(this, "압축 해제 실패",
                $"{corruptedZipCount}개의 압축 파일이 손상되어 적용되지 않았습니다.\n다음 업데이트 시 자동으로 재다운로드됩니다.",
                AppDialogButtons.Ok, AppDialogIcon.Warning);
        }

        // === 2단계: Patch 폴더면 사전 버전 체크 ===
        bool patchNeeded = false;
        if (zipExtracts.Any(z => z.ZipName.Equals("Patch", StringComparison.OrdinalIgnoreCase)))
        {
            var dbName = RegistryHelper.ReadValue(
                @"Software\VB and VBA Program Settings\BIZMEKA\Settings", "DBName") ?? "";
            if (dbName == "bluepot1121" || dbName == "roro1121")
            {
                lblFileCheck.Text = "Patch 버전 확인 중...";
                await Task.Delay(50);
                patchNeeded = await Task.Run(() => FileCheckVcat());
                Logger.WriteLog("AUTOUPDATE", "MAIN", "PatchCheck", "결과", $"DBName={dbName}, needed={patchNeeded}");
            }
        }

        // === 3단계: 폴더별 정책 적용 ===
        int totalFiles = zipExtracts.Sum(z => z.Files.Length);
        pbAll.Maximum = Math.Max(1, totalFiles);
        pbAll.Value = 0;
        int processedFiles = 0;
        int registeredComCount = 0;

        foreach (var (zipName, extractPath, files) in zipExtracts)
        {
            lblFileName.Text = $"적용 중: {zipName}";
            await Task.Delay(30);

            foreach (var file in files)
            {
                if (_isStop) return;

                processedFiles++;
                pbAll.Value = processedFiles;
                lblCount.Text = $"{processedFiles}/{totalFiles}";

                // 대상 경로 결정 — 폴더별 정책
                string destPath;
                if (zipName.Equals("Etc", StringComparison.OrdinalIgnoreCase) ||
                    zipName.Equals("Patch", StringComparison.OrdinalIgnoreCase))
                {
                    // 하위 폴더 구조 유지
                    var rel = file.Substring(extractPath.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    destPath = Path.Combine(baseDir, rel);
                }
                else
                {
                    // 루트에만 복사 (Compulsion/Default/그 외)
                    destPath = Path.Combine(baseDir, Path.GetFileName(file));
                }

                var destFull = Path.GetFullPath(destPath);
                var destFileName = Path.GetFileName(destPath);
                var ext = Path.GetExtension(destPath).ToUpperInvariant();

                // Path traversal 가드
                if (!destFull.StartsWith(baseFull, StringComparison.OrdinalIgnoreCase))
                {
                    Logger.WriteLog("AUTOUPDATE", "MAIN", "Apply", "차단", $"BaseDirectory 외부 경로: {destFull}");
                    continue;
                }

                // 자기 자신 EXE 보호
                if (string.Equals(destFull, currentExeFull, StringComparison.OrdinalIgnoreCase))
                {
                    Logger.WriteLog("AUTOUPDATE", "MAIN", "Apply", "자가갱신스킵", destFull);
                    continue;
                }

                // EXE면 동명 프로세스 종료
                if (ext == ".EXE")
                {
                    await KillProcessIfNeededAsync(destPath, currentExeFull);
                }

                // 폴더별 정책 결정 — 복사 여부
                bool shouldCopy;
                if (zipName.Equals("Compulsion", StringComparison.OrdinalIgnoreCase))
                {
                    RemoveReadOnly(destPath);
                    shouldCopy = true;
                }
                else if (zipName.Equals("Patch", StringComparison.OrdinalIgnoreCase))
                {
                    shouldCopy = patchNeeded;
                    if (shouldCopy) RemoveReadOnly(destPath);
                }
                else if (zipName.Equals("Default", StringComparison.OrdinalIgnoreCase) ||
                         zipName.Equals("Etc", StringComparison.OrdinalIgnoreCase))
                {
                    shouldCopy = !File.Exists(destPath);
                }
                else
                {
                    // 알 수 없는 zipName — 안전 기본 = 덮어쓰기
                    RemoveReadOnly(destPath);
                    shouldCopy = true;
                }

                lblFileCheck.Text = shouldCopy
                    ? $"파일 복사: {destFileName}"
                    : $"기존 파일 유지: {destFileName}";
                if (processedFiles % 3 == 0) await Task.Delay(10); // UI 갱신 yield

                if (!shouldCopy)
                {
                    Logger.WriteLog("AUTOUPDATE", "MAIN", "Apply", "스킵", $"기존 파일 보존: {destPath}");
                    continue;
                }

                try
                {
                    var destDir = Path.GetDirectoryName(destPath);
                    if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
                        Directory.CreateDirectory(destDir);

                    File.Copy(file, destPath, true);
                    Logger.WriteLog("AUTOUPDATE", "MAIN", "Apply", "복사", destPath);

                    // DLL/OCX 자동 regsvr32 등록
                    if (ext == ".DLL" || ext == ".OCX")
                    {
                        lblFileCheck.Text = $"COM 등록: {destFileName}";
                        await Task.Delay(30);
                        TryRegsvr32(destPath);
                        registeredComCount++;
                    }
                }
                catch (Exception ex)
                {
                    Logger.Error("ApplyUpdates.Copy", ex);
                }
            }
        }

        // === 4단계: Update.inf (zip 외부 단일 파일) ===
        var infFiles = Directory.GetFiles(_tempPath, "Update.inf", SearchOption.TopDirectoryOnly);
        foreach (var inf in infFiles)
        {
            try
            {
                lblFileCheck.Text = "Update.inf 적용 중...";
                await Task.Delay(30);
                var destInf = Path.Combine(baseDir, "Update.inf");
                File.Copy(inf, destInf, true);
                File.Copy(destInf, Path.Combine(_backupPath, "Update.inf"), true);
                Logger.WriteLog("AUTOUPDATE", "MAIN", "Apply", "Update.inf", destInf);
            }
            catch (Exception ex)
            {
                Logger.Error("ApplyUpdates.UpdateInf", ex);
            }
        }

        lblFileName.Text = "적용 완료";
        lblFileCheck.Text = registeredComCount > 0
            ? $"{processedFiles}개 파일 처리 / COM 등록 {registeredComCount}개"
            : $"{processedFiles}개 파일 처리됨";
    }

    private static void RemoveReadOnly(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var attr = File.GetAttributes(path);
                if ((attr & FileAttributes.ReadOnly) == FileAttributes.ReadOnly)
                {
                    File.SetAttributes(path, attr & ~FileAttributes.ReadOnly);
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Error("RemoveReadOnly", ex);
        }
    }

    private async Task KillProcessIfNeededAsync(string filePath, string currentExeFull)
    {
        var procName = Path.GetFileNameWithoutExtension(filePath);
        if (string.IsNullOrEmpty(procName)) return;
        var currentProcName = Path.GetFileNameWithoutExtension(currentExeFull);
        if (string.Equals(procName, currentProcName, StringComparison.OrdinalIgnoreCase)) return;

        bool killed = false;
        foreach (var p in Process.GetProcessesByName(procName))
        {
            try { p.Kill(); killed = true; } catch { }
        }
        if (killed)
        {
            Logger.WriteLog("AUTOUPDATE", "MAIN", "Kill", "EXE", procName);
            await Task.Delay(500);
        }
    }

    private static void TryRegsvr32(string filePath)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "Regsvr32.exe",
                Arguments = $"/s \"{filePath}\"",
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory
            };
            Process.Start(psi);
            Logger.WriteLog("AUTOUPDATE", "MAIN", "Regsvr32", "등록", filePath);
        }
        catch (Exception ex)
        {
            Logger.Error("Regsvr32", ex);
        }
    }

    /// <summary>
    /// 원본 Program.fileCheckVcat() 포팅 — VCAT/FDIK/Win4POS의 핵심 3개 파일 버전 비교.
    /// 서버 또는 로컬 버전 미상이거나 서버 버전이 더 높으면 true 반환.
    /// </summary>
    private bool FileCheckVcat()
    {
        try
        {
            var files = new[] { "FDK_Module.dll", "Win4POS.exe", "Win4POSDll.dll" };
            var baseDir = AppDomain.CurrentDomain.BaseDirectory;
            foreach (var f in files)
            {
                var serverPath = Path.Combine(_tempPath, "Patch", "VCAT", "FDIK", "Win4POS", f);
                var localPath = Path.Combine(baseDir, "VCAT", "FDIK", "Win4POS", f);

                var serverVer = GetFileVersionSafe(serverPath);
                var localVer = GetFileVersionSafe(localPath);

                if (serverVer == null || localVer == null)
                {
                    Logger.WriteLog("AUTOUPDATE", "MAIN", "FileCheckVcat", "버전없음", f);
                    return true;
                }
                if (PrettyVersion(serverVer) > PrettyVersion(localVer))
                {
                    Logger.WriteLog("AUTOUPDATE", "MAIN", "FileCheckVcat", "갱신필요", $"{f} {localVer}→{serverVer}");
                    return true;
                }
            }
            return false;
        }
        catch (Exception ex)
        {
            Logger.Error("FileCheckVcat", ex);
            return false;
        }
    }

    private static string? GetFileVersionSafe(string filePath)
    {
        try
        {
            if (!File.Exists(filePath)) return null;
            return FileVersionInfo.GetVersionInfo(filePath).FileVersion;
        }
        catch
        {
            return null;
        }
    }

    private static long PrettyVersion(string ver)
    {
        try
        {
            var parts = ver.Split('.');
            return long.Parse(
                long.Parse(parts[0]).ToString("D4") +
                long.Parse(parts[1]).ToString("D4") +
                long.Parse(parts[2]).ToString("D4") +
                long.Parse(parts[3]).ToString("D4"));
        }
        catch { return 0; }
    }

    /// <summary>
    /// 원본의 다운로드 시작 직전 일괄 프로세스 종료 단계 포팅.
    /// BaseDir의 모든 EXE (자기 자신 제외) + 고정 프로세스 4개를 Kill.
    /// </summary>
    private async Task PreKillTargetProcessesAsync()
    {
        var baseDir = AppDomain.CurrentDomain.BaseDirectory;
        var currentExeFull = Path.GetFullPath(Process.GetCurrentProcess().MainModule?.FileName ?? "");
        var currentProcName = Path.GetFileNameWithoutExtension(currentExeFull);

        lblFileName.Text = "실행 중인 프로세스 정리 중...";
        await Task.Delay(30);

        try
        {
            foreach (var exe in Directory.GetFiles(baseDir, "*.exe", SearchOption.TopDirectoryOnly))
            {
                var name = Path.GetFileNameWithoutExtension(exe);
                if (string.IsNullOrEmpty(name)) continue;
                if (string.Equals(name, currentProcName, StringComparison.OrdinalIgnoreCase)) continue;

                foreach (var p in Process.GetProcessesByName(name))
                {
                    try
                    {
                        lblFileCheck.Text = $"프로세스 종료: {name}";
                        p.Kill();
                    }
                    catch { }
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Error("PreKill.LocalExe", ex);
        }

        // 원본 고정 프로세스 (Win4POS 가족 + vMEM/vORDER)
        foreach (var name in new[] { "Win4POS_Alive", "Win4POS", "vMEM", "vORDER" })
        {
            foreach (var p in Process.GetProcessesByName(name))
            {
                try
                {
                    lblFileCheck.Text = $"프로세스 종료: {name}";
                    p.Kill();
                }
                catch { }
            }
        }

        await Task.Delay(500);
        Logger.WriteLog("AUTOUPDATE", "MAIN", "PreKill", "완료", "사전 프로세스 종료");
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