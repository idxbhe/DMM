using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DMM.Core.Engine;

public sealed class GameLockedException(string activity, bool windowOpen = false) : IOException($"DMM is already running for this game folder ({activity}).")
{
    public string Activity { get; } = activity;
    public bool WindowOpen { get; } = windowOpen;
}

public sealed class StateChangedException() : InvalidOperationException(
    "Another DMM command changed the game or load order. Review the refreshed list and try again.");

internal sealed record LockOwner(int Pid, string Owner, string Operation, DateTime StartedUtc);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(LockOwner))]
internal sealed partial class LockJsonContext : JsonSerializerContext;

internal static class OperationLock
{
    internal static FileStream Acquire(string path, string owner, string operation, TimeSpan timeout, bool window = false)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(timeout, TimeSpan.Zero);
        var elapsed = Stopwatch.StartNew();
        byte[] metadata = JsonSerializer.SerializeToUtf8Bytes(
            new LockOwner(Environment.ProcessId, owner, operation, DateTime.UtcNow), LockJsonContext.Default.LockOwner);
        FileStream stream;
        while (true)
        {
            try
            {
                stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite,
                    OperatingSystem.IsWindows() ? FileShare.Read : FileShare.None, 1, FileOptions.DeleteOnClose);
                break;
            }
            catch (IOException error) when ((error.HResult & 0xffff) is 32 or 33 or 11)
            {
                TimeSpan remaining = timeout - elapsed.Elapsed;
                if (remaining <= TimeSpan.Zero)
                    throw new GameLockedException(Describe(path), window);
                Thread.Sleep(Math.Clamp((int)Math.Ceiling(Math.Min(remaining.TotalMilliseconds, 50)), 1, 50));
            }
        }
        try
        {
            stream.Write(metadata);
            if (stream.Length != metadata.Length)
                stream.SetLength(metadata.Length);
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    private static string Describe(string path)
    {
        try
        {
            using var reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (reader.Length is > 0 and <= 4096 && JsonSerializer.Deserialize(reader, LockJsonContext.Default.LockOwner) is { } info)
                return $"{info.Owner}: {info.Operation}";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        return "another operation";
    }
}
