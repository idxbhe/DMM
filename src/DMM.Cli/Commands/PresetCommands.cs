// Preset commands: list, save, load, delete
using DMM.Core.Engine;
using DMM.Core.Logging;
using DMM.Core.Mgsv;
using DMM.Core.State;

namespace DMM.Cli;

internal static class PresetCommands
{
    public static int Run(CliContext ctx, List<string> args)
    {
        if (args.Count == 0)
            throw new CliUsageException("Usage: dmm preset <list | save <name> | load <name-or-file> [--use-other-versions] [--apply] | delete <name>>");

        string sub = args[0].ToLowerInvariant();
        List<string> rest = args.GetRange(1, args.Count - 1);
        return sub switch
        {
            "list" => List(ctx, rest),
            "save" => Save(ctx, rest),
            "load" => Load(ctx, rest),
            "delete" => Delete(ctx, rest),
            _ => throw new CliUsageException($"Unknown preset subcommand \"{args[0]}\"."),
        };
    }

    private static int List(CliContext ctx, List<string> args)
    {
        if (args.Count > 0)
            throw new CliUsageException($"Unexpected argument \"{args[0]}\" for preset list.");

        List<Preset> presets = PresetStore.List(ctx.ResolvedPresetsDir);
        var items = presets.Select(p => new PresetSummaryDto(p.Name, p.SavedUtc, p.Mods.Count, p.Mods.Count(m => m.Enabled), p.Path)).ToList();
        if (ctx.Json)
        {
            ctx.WriteJson(items, CliJsonContext.Default.ListPresetSummaryDto);
            return CliExit.Ok;
        }
        if (items.Count == 0)
        {
            ctx.Info($"No presets in {ctx.ResolvedPresetsDir}.");
            return CliExit.Ok;
        }
        foreach (PresetSummaryDto item in items)
            ctx.Out.WriteLine($"{item.Name}  ({item.EnabledMods}/{item.TotalMods} on, saved {item.SavedUtc.ToLocalTime():dd/MM/yyyy HH:mm})");
        return CliExit.Ok;
    }

    private static int Save(CliContext ctx, List<string> args)
    {
        if (args.Count != 1)
            throw new CliUsageException("Usage: dmm preset save <name>");

        using DmmManager manager = ctx.OpenManager("preset save");
        if (manager.State == null)
            throw new InvalidOperationException("DMM isn't set up for this game yet.");
        string savedPath = PresetStore.Save(ctx.ResolvedPresetsDir, PresetLoader.FromLoadOrder(manager.State, args[0]));
        Log.Info($"[Preset] Saved \"{args[0]}\" ({manager.State.Mods.Count} mod(s), {manager.State.Mods.Count(m => m.Enabled)} on)");
        string msg = $"Saved preset \"{args[0]}\" to {savedPath}.";
        if (ctx.Json)
            ctx.WriteJson(new ActionResultDto("preset save", true, msg), CliJsonContext.Default.ActionResultDto);
        else
            ctx.Info(msg);
        return CliExit.Ok;
    }

    private static int Load(CliContext ctx, List<string> args)
    {
        bool useOther = false, apply = false;
        string? nameOrPath = null;
        foreach (string arg in args)
        {
            switch (arg)
            {
                case "--use-other-versions":
                    useOther = true;
                    break;
                case "--apply":
                    apply = true;
                    break;
                default:
                    if (arg.StartsWith('-'))
                        throw new CliUsageException($"Unknown option \"{arg}\" for preset load.");
                    if (nameOrPath != null)
                        throw new CliUsageException($"Unexpected argument \"{arg}\" for preset load.");
                    nameOrPath = arg;
                    break;
            }
        }
        if (nameOrPath == null)
            throw new CliUsageException("Usage: dmm preset load <name-or-file> [--use-other-versions] [--apply]");

        Preset preset = FindPreset(ctx.ResolvedPresetsDir, nameOrPath);
        using DmmManager manager = ctx.OpenManager("preset load", apply);
        if (manager.State == null)
            throw new InvalidOperationException("DMM isn't set up for this game yet.");

        (List<ModSource> available, _) = ModSources.Scan(ctx.ResolvedModsDir);
        PresetCheck check = PresetLoader.Check(preset, manager.State, available);
        PresetLoader.Load(manager, check, useOther);

        ApplyDto? applyDto = null;
        if (apply)
        {
            ApplyResult applied = manager.Apply(progress: ctx.Progress());
            applyDto = ModCommands.ToApplyDto(applied);
            if (!ctx.Json)
                foreach (string warning in applied.Plan.Warnings)
                    ctx.Err.WriteLine("Warning: " + warning);
        }

        int loaded = check.Found.Count + (useOther ? check.OtherVersion.Count : 0);
        if (ctx.Json)
        {
            ctx.WriteJson(new PresetLoadDto(preset.Name, loaded, check.Missing.Count, check.OtherVersion.Count, apply, applyDto), CliJsonContext.Default.PresetLoadDto);
            return CliExit.Ok;
        }
        ctx.Info($"Loaded preset \"{preset.Name}\": {loaded} mod(s), {check.Missing.Count} missing, {check.OtherVersion.Count} other version{(apply ? " (applied)" : "")}.");
        return CliExit.Ok;
    }

    private static int Delete(CliContext ctx, List<string> args)
    {
        if (args.Count != 1)
            throw new CliUsageException("Usage: dmm preset delete <name-or-file>");

        Preset preset = FindPreset(ctx.ResolvedPresetsDir, args[0]);
        PresetStore.Delete(preset);
        string msg = $"Deleted preset \"{preset.Name}\".";
        if (ctx.Json)
            ctx.WriteJson(new ActionResultDto("preset delete", true, msg), CliJsonContext.Default.ActionResultDto);
        else
            ctx.Info(msg);
        return CliExit.Ok;
    }

    private static Preset FindPreset(string folder, string nameOrPath)
    {
        if (File.Exists(nameOrPath))
            return PresetStore.Load(nameOrPath);
        Preset? found = PresetStore.List(folder).FirstOrDefault(p => string.Equals(p.Name, nameOrPath, StringComparison.OrdinalIgnoreCase));
        return found ?? throw new KeyNotFoundException($"Preset \"{nameOrPath}\" not found in {folder}.");
    }
}
