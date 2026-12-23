namespace OneScript.Core;

public enum LogLevel { Info, Warn, Error }

public readonly record struct LogEntry(long Id, DateTime Time, LogLevel Level, string Message);

public static class Log
{
    const int Capacity = 500;
    static readonly LogEntry[] Ring = new LogEntry[Capacity];
    static readonly object Gate = new();
    static long _last;

    public static long LastId { get { lock (Gate) return _last; } }

    public static void Info(string message) => Write(LogLevel.Info, message);
    public static void Warn(string message) => Write(LogLevel.Warn, message);
    public static void Error(string message) => Write(LogLevel.Error, message);
    public static void Exception(string context, Exception ex) =>
        Write(LogLevel.Error, $"{context}: {ex.GetType().Name}: {ex.Message}");

    public static void Write(LogLevel level, string message)
    {
        LogEntry entry;
        lock (Gate)
        {
            entry = new LogEntry(_last + 1, DateTime.Now, level, message);
            Ring[entry.Id % Capacity] = entry;
            _last = entry.Id;
        }
        try { Console.WriteLine($"[{entry.Time:HH:mm:ss.fff}] {level}: {message}"); }
        catch (IOException) { }
    }

    public static LogEntry[] Since(long afterId, LogLevel? level = null, int limit = 50)
    {
        lock (Gate)
        {
            long first = Math.Max(Math.Max(afterId + 1, _last - Capacity + 1), 1);
            var list = new List<LogEntry>();
            for (long id = first; id <= _last; id++)
            {
                var e = Ring[id % Capacity];
                if (level == null || e.Level == level) list.Add(e);
            }
            if (limit > 0 && list.Count > limit) list.RemoveRange(0, list.Count - limit);
            return list.ToArray();
        }
    }
}
