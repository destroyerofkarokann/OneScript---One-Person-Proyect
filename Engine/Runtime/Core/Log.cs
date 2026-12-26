using System.Diagnostics;

namespace OneScript.Core;

public enum LogLevel { Info, Warn, Error, Mcp }

public readonly record struct LogEntry(long Id, DateTime Time, LogLevel Level, string Message, string File = "", int Line = 0);

public static class Log
{
    const int Capacity = 2000;
    static readonly LogEntry[] Ring = new LogEntry[Capacity];
    static readonly object Gate = new();
    static long _last;

    public static long LastId { get { lock (Gate) return _last; } }

    public static void Info(string message) => Write(LogLevel.Info, message);
    public static void Warn(string message) => Write(LogLevel.Warn, message);
    public static void Error(string message) => Write(LogLevel.Error, message);
    public static void Error(string message, string file, int line) => Write(LogLevel.Error, message, file, line);

    public static void Exception(string context, Exception ex)
    {
        string file = "";
        int line = 0;
        foreach (var frame in new StackTrace(ex, true).GetFrames())
        {
            if (ScriptRoot.Length == 0 || frame.GetFileName() is not { } name || !name.StartsWith(ScriptRoot, StringComparison.OrdinalIgnoreCase)) continue;
            file = name;
            line = frame.GetFileLineNumber();
            break;
        }
        Write(LogLevel.Error, $"{context}: {ex.GetType().Name}: {ex.Message}", file, line);
    }

    public static string ScriptRoot = "";


    public static void Write(LogLevel level, string message, string file = "", int line = 0)
    {
        LogEntry entry;
        lock (Gate)
        {
            entry = new LogEntry(_last + 1, DateTime.Now, level, message, file, line);
            Ring[entry.Id % Capacity] = entry;
            _last = entry.Id;
        }
        try { Console.WriteLine($"[{entry.Time:HH:mm:ss.fff}] {level}: {message}"); }
        catch (IOException) { }
    }

    public static LogEntry[] Since(long afterId, LogLevel? level = null, int limit = 50, bool commands = true)
    {
        lock (Gate)
        {
            long first = Math.Max(Math.Max(afterId + 1, _last - Capacity + 1), 1);
            var list = new List<LogEntry>();
            for (long id = first; id <= _last; id++)
            {
                var e = Ring[id % Capacity];
                if (level == null ? commands || e.Level != LogLevel.Mcp : e.Level == level) list.Add(e);
            }
            if (limit > 0 && list.Count > limit) list.RemoveRange(0, list.Count - limit);
            return list.ToArray();
        }
    }
}
