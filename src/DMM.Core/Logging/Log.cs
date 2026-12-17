// Thread-safe log to file and listeners
using System.Reflection;
using System.Text;

namespace DMM.Core.Logging;

public enum LogLevel { Info, Warning, Error, Debug }

public static class Log
{
    private static readonly object Gate = new();
    private static readonly List<LogSession> sessions = [];

    private sealed class LogSession(string path, StreamWriter writer) : IDisposable
    {
        public string Path => path;
        public StreamWriter Writer => writer;

        public void Dispose()
        {
            lock (Gate)
                if (sessions.Remove(this))
                    writer.Dispose();
        }
    }

    /// <summary>Raised for every line, on the logging thread. UI handlers must marshal to their own thread.</summary>
    public static event Action<LogLevel, string>? Line;

    public static string? FilePath { get { lock (Gate) return sessions.LastOrDefault()?.Path; } }

    public static string BuildMarker { get; } =
        typeof(Log).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "BuildMarker")?.Value ?? "unknown";

    public static string Version { get; } = typeof(Log).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    /// <summary>Starts a log file in folder, named dmod_YYYYMMDD.log, appending.</summary>
    public static IDisposable Open(string folder, bool cli = false)
    {
        Directory.CreateDirectory(folder);
        string prefix = cli ? "dmod_cli" : "dmod";
        string path = Path.Combine(folder, $"{prefix}_{DateTime.Now:yyyyMMdd}.log");
        var writer = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read), new UTF8Encoding(false)) { AutoFlush = true };
        var session = new LogSession(path, writer);
        lock (Gate)
            sessions.Add(session);
        return session;
    }

    public static void Close()
    {
        lock (Gate)
            sessions.LastOrDefault()?.Dispose();
    }

    public static void Info(string message) => Write(LogLevel.Info, message);
    public static void Warn(string message) => Write(LogLevel.Warning, message);
    public static void Error(string message) => Write(LogLevel.Error, message);
    public static void Debug(string message) => Write(LogLevel.Debug, message);

    public static void Write(LogLevel level, string message)
    {
        string tag = level switch { LogLevel.Warning => "WARN ", LogLevel.Error => "ERROR", LogLevel.Debug => "DEBUG", _ => "INFO " };
        string line = $"{DateTime.Now:dd/MM/yyyy HH:mm:ss.fff} {tag} {message}";
        lock (Gate)
            sessions.LastOrDefault()?.Writer.WriteLine(line);
        Line?.Invoke(level, message);
    }
}
