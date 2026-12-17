// Shared CLI options, manager access, exit codes and JSON output models
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using DMM.Core.Engine;
using DMM.Core.Game;
using DMM.Core.Logging;
using DMM.Core.State;

namespace DMM.Cli;

internal static class CliExit
{
    public const int Ok = 0;
    public const int Error = 1;
    public const int Locked = 2;
    public const int InvalidState = 3;
    public const int NotFound = 4;
}

internal sealed class CliUsageException(string message) : Exception(message);

internal sealed class CliContext
{
    static CliContext()
    {
        // Presets and Mods belong beside DMM.exe, not beside the CLI's build output.
        string? dir = AppContext.BaseDirectory;
        for (int depth = 0; depth < 4 && dir != null; depth++, dir = Directory.GetParent(dir)?.FullName)
        {
            if (!File.Exists(Path.Combine(dir, "DMM.exe")))
                continue;
            AppConfig.PortableBaseDirectory = dir;
            break;
        }
    }

    public required TextWriter Out { get; init; }
    public required TextWriter Err { get; init; }
    public string? GameDir { get; set; }
    public string? ModsDir { get; set; }
    public string? PresetsDir { get; set; }
    public string? DataDir { get; set; }
    public TimeSpan LockTimeout { get; set; } = TimeSpan.FromSeconds(5);
    public bool Json { get; set; }
    public bool Quiet { get; set; }

    private AppConfig? config;
    public AppConfig Config => config ??= AppConfig.Load();

    public string ResolvedModsDir => !string.IsNullOrWhiteSpace(ModsDir) ? Path.GetFullPath(ModsDir) : Config.ResolvedModsFolder;

    public string ResolvedPresetsDir => !string.IsNullOrWhiteSpace(PresetsDir) ? Path.GetFullPath(PresetsDir) : AppConfig.PresetsFolder;

    public string ResolveGameDir()
    {
        string? dir = !string.IsNullOrWhiteSpace(GameDir) ? GameDir
            : !string.IsNullOrWhiteSpace(Config.GameDir) ? Config.GameDir
            : SteamLocator.FindGame();
        if (string.IsNullOrWhiteSpace(dir))
            throw new DirectoryNotFoundException("Couldn't find the MGSV game folder. Pass --game <MGS_TPP> or configure it in DMM first.");
        return Path.GetFullPath(dir);
    }

    public DmmManager OpenManager(string command, bool apply = false)
    {
        string operation = apply ? command + " --apply" : command;
        DmmManager manager = DmmManager.OpenCommand(ResolveGameDir(), DataDir, operation, LockTimeout);
        try
        {
            manager.SetModsFolder(ResolvedModsDir);
            if (!Quiet && !Json && manager.StartupNote != null)
                Err.WriteLine("Note: " + manager.StartupNote);
            return manager;
        }
        catch
        {
            manager.Dispose();
            throw;
        }
    }

    public DmmManager? OpenOptionalManager(string command)
    {
        try
        {
            return OpenManager(command);
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    public Action<string>? Progress() => Quiet || Json ? null : step => Err.WriteLine("  " + step);

    public void Info(string line)
    {
        if (!Quiet && !Json)
            Out.WriteLine(line);
    }

    public void WriteJson<T>(T value, JsonTypeInfo<T> typeInfo) =>
        Out.WriteLine(JsonSerializer.Serialize(value, typeInfo));
}

internal sealed record CliErrorDto(string Error, int Code);

internal sealed record StatusDto(
    string GameDir,
    string State,
    string Detail,
    string GameVersion,
    bool IsSteamInstall,
    bool SnakeBiteInstalled,
    int SnakeBiteMods,
    bool HasPendingChanges,
    bool AwaitingSteamVerify,
    int TotalMods,
    int EnabledMods,
    string ModsDir,
    string PresetsDir,
    List<DamagedModDto> DamagedMods);

internal sealed record DamagedModDto(string Id, string Name, string Version);

internal sealed record ModItemDto(int Position, string Id, string Name, string Version, bool Enabled, string File);

internal sealed record FolderItemDto(string Name, string Version, string Author, string File, string Path, string? InnerEntry, bool Installed, string? InstalledVersion);

internal sealed record FolderErrorDto(string Path, string Message, bool InUse);

internal sealed record FolderResultDto(string ModsDir, List<FolderItemDto> Mods, List<FolderErrorDto> Errors);

internal sealed record ApplyDto(bool ZeroWritten, bool OneWritten, bool Chunk0Written, int FilesPlaced, int FilesRemoved, int MergedPacks, int ReusedPacks, long Milliseconds, List<string> Warnings);

internal sealed record ConflictItemDto(string Kind, string Path, string? Pack, List<string> Mods, string Winner);

internal sealed record PresetSummaryDto(string Name, DateTime SavedUtc, int TotalMods, int EnabledMods, string Path);

internal sealed record PresetLoadDto(string Name, int Loaded, int Missing, int OtherVersion, bool Applied, ApplyDto? Apply = null);

internal sealed record BuildDto(string OutputPath, string Name, string Version, int QarCount, int FpkCount, int GameDirCount, int WmvCount, List<string> Warnings);

internal sealed record ModUpdateDto(string Id, string Name, string CurrentVersion, string NewVersion, string File, string Path);

internal sealed record UpdateResultDto(bool CheckOnly, List<ModUpdateDto> Updates, ApplyDto? Apply = null);

internal sealed record ActionResultDto(string Action, bool Ok, string Message, ApplyDto? Apply = null);

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(CliErrorDto))]
[JsonSerializable(typeof(StatusDto))]
[JsonSerializable(typeof(List<DamagedModDto>))]
[JsonSerializable(typeof(List<ModItemDto>))]
[JsonSerializable(typeof(FolderResultDto))]
[JsonSerializable(typeof(ApplyDto))]
[JsonSerializable(typeof(List<ConflictItemDto>))]
[JsonSerializable(typeof(List<PresetSummaryDto>))]
[JsonSerializable(typeof(PresetLoadDto))]
[JsonSerializable(typeof(BuildDto))]
[JsonSerializable(typeof(List<ModUpdateDto>))]
[JsonSerializable(typeof(UpdateResultDto))]
[JsonSerializable(typeof(ActionResultDto))]
internal sealed partial class CliJsonContext : JsonSerializerContext;
