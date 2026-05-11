using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;

namespace AutoUpdate.Shared
{
    /// <summary>
    /// 로그 기록 유틸리티 (UTF-8 BOM, 레벨 + 스코프 형식).
    /// 폴더 구조: &lt;EXE&gt;/Log/{folderName}/{folderName}_yyyyMMdd.txt
    /// 라인 형식: [yyyy-MM-dd HH:mm:ss.fff] [LEVEL] CATEGORY | scope | message
    /// </summary>
    public static class Logger
    {
        private static readonly object _lock = new object();
        private static readonly Encoding _utf8Bom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
        private static string _logFolder = string.Empty;
        private static readonly HashSet<string> _headeredFiles = new();

        public static string LogFolder
        {
            set => _logFolder = value;
        }

        // ============ 신규 권장 API ============

        public static void Info(string category, string scope, string message)
            => Write("INFO ", category, scope, message);

        public static void Warn(string category, string scope, string message)
            => Write("WARN ", category, scope, message);

        public static void Error(string source, Exception ex)
        {
            Write("ERROR", "EXCEPTION", source, ex.Message);
            if (!string.IsNullOrEmpty(ex.StackTrace))
            {
                Write("ERROR", "STACK", source, FirstStackLines(ex.StackTrace!, 3));
            }
            if (ex.InnerException != null)
            {
                Write("ERROR", "INNER", source, ex.InnerException.Message);
            }
        }

        // ============ 기존 호출자 호환 ============

        public static void WriteLog(string folderName, string className, string methodName, string category, string message)
        {
            Write("INFO ", category, $"{className}.{methodName}", message, folderName);
        }

        // ============ 내부 ============

        private static void Write(string level, string category, string scope, string message, string folderName = "AUTOUPDATE")
        {
            try
            {
                var logPath = !string.IsNullOrEmpty(_logFolder)
                    ? _logFolder
                    : Path.Combine(Path.GetDirectoryName(Process.GetCurrentProcess().MainModule?.FileName) ?? ".", "Log");
                var subFolder = Path.Combine(logPath, folderName);
                if (!Directory.Exists(subFolder))
                    Directory.CreateDirectory(subFolder);

                var now = DateTime.Now;
                var fileName = Path.Combine(subFolder, $"{folderName}_{now:yyyyMMdd}.txt");

                // 컬럼 정렬: CATEGORY(좌측 10) | scope(좌측 50) | message
                var cat = (category ?? "").PadRight(10);
                var rawScope = scope ?? "";
                var scp = rawScope.Length > 50 ? rawScope.Substring(0, 50) : rawScope.PadRight(50);
                var line = $"[{now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] {cat} | {scp} | {message}";

                lock (_lock)
                {
                    EnsureHeader(fileName, now);
                    File.AppendAllText(fileName, line + Environment.NewLine, _utf8Bom);
                }
            }
            catch
            {
                // 로그 실패는 앱 흐름에 영향 주지 않음
            }
        }

        private static void EnsureHeader(string fileName, DateTime now)
        {
            if (_headeredFiles.Contains(fileName) && File.Exists(fileName)) return;
            _headeredFiles.Add(fileName);

            try
            {
                var asm = Assembly.GetEntryAssembly()?.GetName();
                if (!File.Exists(fileName))
                {
                    // 신규 파일 — 전체 헤더
                    var header = new[]
                    {
                        "============================================================",
                        $"  Session start  : {now:yyyy-MM-dd HH:mm:ss}",
                        $"  App            : {asm?.Name ?? "(unknown)"} v{asm?.Version}",
                        $"  OS             : {Environment.OSVersion.VersionString}",
                        $"  Runtime        : .NET {Environment.Version}",
                        $"  WorkingDir     : {Environment.CurrentDirectory}",
                        $"  ProcessId      : {Process.GetCurrentProcess().Id}",
                        "============================================================",
                    };
                    File.AppendAllText(fileName, string.Join(Environment.NewLine, header) + Environment.NewLine, _utf8Bom);
                }
                else
                {
                    // 기존 파일 — 세션 구분자 1줄
                    var sep = $"----- Session continued: {now:yyyy-MM-dd HH:mm:ss}  |  {asm?.Name} v{asm?.Version}  |  pid={Process.GetCurrentProcess().Id} -----";
                    File.AppendAllText(fileName, sep + Environment.NewLine, _utf8Bom);
                }
            }
            catch { }
        }

        private static string FirstStackLines(string stack, int max)
        {
            var lines = stack.Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
            var take = Math.Min(max, lines.Length);
            var sb = new StringBuilder();
            for (int i = 0; i < take; i++)
            {
                sb.Append(lines[i].Trim());
                if (i < take - 1) sb.Append(" → ");
            }
            return sb.ToString();
        }
    }

}
