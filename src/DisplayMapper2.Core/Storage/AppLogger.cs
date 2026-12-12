using System.Text;

namespace DisplayMapper2.Core.Storage;

public sealed class AppLogger
{
    private const long MaxLogBytes = 512 * 1024; // 512 KB rotation
    private readonly string _logPath;
    private readonly object _sync = new();

    public AppLogger(string logPath)
    {
        _logPath = logPath;
    }

    public string LogPath => _logPath;

    public void Info(string message) => Write("INFO", message);
    public void Warn(string message) => Write("WARN", message);
    public void Error(string message, Exception? ex = null)
    {
        string full = ex == null ? message : $"{message} | {ex.GetType().Name}: {ex.Message}";
        Write("ERROR", full);
    }

    private void Write(string level, string message)
    {
        try
        {
            lock (_sync)
            {
                string? dir = Path.GetDirectoryName(_logPath);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);

                RotateIfNeeded();

                string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] {message}{Environment.NewLine}";
                File.AppendAllText(_logPath, line, Encoding.UTF8);
            }
        }
        catch
        {
            // Logging must never crash the agent or UI
        }
    }

    private void RotateIfNeeded()
    {
        if (!File.Exists(_logPath))
            return;

        var info = new FileInfo(_logPath);
        if (info.Length < MaxLogBytes)
            return;

        string backup = _logPath + ".1";
        try
        {
            File.Move(_logPath, backup, overwrite: true);
        }
        catch
        {
            // Ignore rotation failure if locked
        }
    }

    public static string ReadRecentLines(string logPath, int maxLines = 150)
    {
        try
        {
            if (!File.Exists(logPath))
                return "No log entries yet.";

            using var fs = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(fs, Encoding.UTF8);
            var lines = new Queue<string>(maxLines + 1);
            while (reader.ReadLine() is { } line)
            {
                lines.Enqueue(line);
                if (lines.Count > maxLines)
                    lines.Dequeue();
            }

            return lines.Count == 0 ? "No log entries yet." : string.Join(Environment.NewLine, lines);
        }
        catch (Exception ex)
        {
            return $"Failed to read log: {ex.Message}";
        }
    }
}
