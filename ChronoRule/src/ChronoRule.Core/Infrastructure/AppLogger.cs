using System.Collections.Concurrent;
using System.IO;
using System.Text;
using ChronoRule.Core.Interfaces;

namespace ChronoRule.Core.Infrastructure;

public sealed class AppLogger : IAppLogger
{
    private readonly object _fileLock = new();
    private readonly ConcurrentQueue<string> _recentEntries = new();
    private readonly ConcurrentQueue<string> _recentErrors = new();
    private const int MaxInMemoryEntries = 500;
    private const int MaxInMemoryErrors = 100;

    public string LogDirectoryPath { get; }

    public AppLogger(string? logDirectoryPath = null)
    {
        LogDirectoryPath = string.IsNullOrWhiteSpace(logDirectoryPath)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ChronoRule",
                "Logs")
            : logDirectoryPath;

        Directory.CreateDirectory(LogDirectoryPath);
    }

    public void Info(string source, string message) => Write("INFO", source, message, null);

    public void Warning(string source, string message) => Write("WARN", source, message, null);

    public void Error(string source, string message, Exception? ex = null) => Write("ERROR", source, message, ex);

    public IReadOnlyList<string> GetRecentEntries(int count = 200)
    {
        var snapshot = _recentEntries.ToArray();
        if (snapshot.Length <= count)
        {
            return snapshot;
        }
        return snapshot[^count..];
    }

    public IReadOnlyList<string> GetRecentErrors(int count = 20)
    {
        var snapshot = _recentErrors.ToArray();
        if (snapshot.Length <= count)
        {
            return snapshot;
        }
        return snapshot[^count..];
    }

    public int CleanupOldLogs(int retentionDays = 14)
    {
        int deleted = 0;
        var cutoff = DateTime.UtcNow.AddDays(-Math.Max(1, retentionDays));

        lock (_fileLock)
        {
            try
            {
                if (!Directory.Exists(LogDirectoryPath))
                {
                    return 0;
                }

                foreach (var file in Directory.EnumerateFiles(LogDirectoryPath, "chronorule-*.log"))
                {
                    try
                    {
                        var info = new FileInfo(file);
                        if (info.LastWriteTimeUtc < cutoff)
                        {
                            info.Delete();
                            deleted++;
                        }
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }
        }

        return deleted;
    }

    private void Write(string level, string source, string message, Exception? ex)
    {
        var timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
        var sb = new StringBuilder();
        sb.Append('[').Append(timestamp).Append("] [").Append(level).Append("] [").Append(source).Append("] ").Append(message);

        if (ex is not null)
        {
            sb.AppendLine();
            sb.Append("  Exception: ").Append(ex.GetType().FullName).Append(": ").Append(ex.Message);
            if (!string.IsNullOrWhiteSpace(ex.StackTrace))
            {
                sb.AppendLine();
                sb.Append(ex.StackTrace);
            }
        }

        var formatted = sb.ToString();

        _recentEntries.Enqueue(formatted);
        while (_recentEntries.Count > MaxInMemoryEntries && _recentEntries.TryDequeue(out _))
        {
        }

        if (level == "ERROR")
        {
            var compactError = ex is null
                ? $"[{timestamp}] [{source}] {message}"
                : $"[{timestamp}] [{source}] {message} -> {ex.Message}";
            _recentErrors.Enqueue(compactError);
            while (_recentErrors.Count > MaxInMemoryErrors && _recentErrors.TryDequeue(out _))
            {
            }
        }

        lock (_fileLock)
        {
            try
            {
                var logFile = Path.Combine(LogDirectoryPath, $"chronorule-{DateTime.Now:yyyyMMdd}.log");
                File.AppendAllText(logFile, formatted + Environment.NewLine, Encoding.UTF8);
            }
            catch
            {
                // Avoid throwing from logger on transient I/O errors
            }
        }
    }
}
