// SnakeBite & MakeBite CLI compatibility proxy
using DMM.Core.Engine;
using DMM.Core.Mgsv;

namespace DMM.Cli;

internal static class SnakeBiteCompat
{
    public static bool LooksLikeSnakeBiteArgs(string first)
    {
        if (first.Equals("-completeuninstall", StringComparison.OrdinalIgnoreCase)
            || first.ToLowerInvariant() is "-i" or "-u" or "-c" or "-d" or "-s" or "-x")
            return true;
        return File.Exists(first) && ModSources.IsModFile(first);
    }

    public static int Run(CliContext ctx, List<string> args)
    {
        if (args.Count == 1 && args[0].Equals("-completeuninstall", StringComparison.OrdinalIgnoreCase))
            return GameCommands.Restore(ctx, []);

        bool uninstallMode = false;
        bool force = false;
        var items = new List<string>();
        foreach (string arg in args)
        {
            switch (arg.ToLowerInvariant())
            {
                case "-i":
                    uninstallMode = false;
                    break;
                case "-u":
                    uninstallMode = true;
                    break;
                case "-d":
                    force = true; // SnakeBite -d resets DatHash after external edits
                    break;
                case "-c" or "-s" or "-x":
                    break; // accepted for script compatibility
                case "-completeuninstall":
                    throw new CliUsageException("-completeuninstall must be the only SnakeBite argument.");
                default:
                    if (arg.StartsWith('-') && !File.Exists(arg))
                        throw new CliUsageException($"Unknown SnakeBite option \"{arg}\".");
                    items.Add(arg);
                    break;
            }
        }
        if (items.Count == 0)
            throw new CliUsageException("No mod files or mod names given.");

        using DmmManager manager = ctx.OpenManager(uninstallMode ? "snakebite -u" : "snakebite -i", apply: true);
        if (uninstallMode)
        {
            List<string> ids = items.Select(manager.ResolveId).Distinct(StringComparer.Ordinal).ToList();
            foreach (string id in ids)
                manager.RemoveMod(id);
            ApplyResult applied = manager.Apply(force: force, progress: ctx.Progress());
            string msg = $"Uninstalled {ids.Count} mod(s) in {applied.Milliseconds} ms.";
            if (ctx.Json)
                ctx.WriteJson(new ActionResultDto("snakebite-uninstall", true, msg, ModCommands.ToApplyDto(applied)), CliJsonContext.Default.ActionResultDto);
            else
                ctx.Info(msg);
            return CliExit.Ok;
        }
        else
        {
            if (manager.State == null)
                throw new InvalidOperationException("DMM isn't set up for this game yet. Set up the game files, or take over the SnakeBite install, first.");
            List<ModSource> sources = ModCommands.CollectSources(items, ctx.ResolvedModsDir);
            if (sources.Count == 0)
                throw new FileNotFoundException("No .mgsv or .zip mods found at the given path(s).");
            List<AddModResult> results = manager.AddMods(sources);
            int fresh = results.Count(r => !r.Replaced), updated = results.Count(r => r.Replaced);
            foreach (string warning in results.SelectMany(r => r.Warnings).Distinct(StringComparer.Ordinal))
                ctx.Err.WriteLine("Warning: " + warning);
            ApplyResult applied = manager.Apply(force: force, progress: ctx.Progress());
            foreach (string warning in applied.Plan.Warnings)
                ctx.Err.WriteLine("Warning: " + warning);
            string counts = updated == 0 ? $"{fresh} new" : fresh == 0 ? $"{updated} updated" : $"{fresh} new, {updated} updated";
            string msg = $"Installed {counts} mod(s) in {applied.Milliseconds} ms.";
            if (ctx.Json)
                ctx.WriteJson(new ActionResultDto("snakebite-install", true, msg, ModCommands.ToApplyDto(applied)), CliJsonContext.Default.ActionResultDto);
            else
                ctx.Info(msg);
            return CliExit.Ok;
        }
    }

    public static int RunMakeBite(CliContext ctx, List<string> args)
    {
        string? folder = null, output = null;
        for (int i = 0; i < args.Count; i++)
        {
            if (args[i] is "-o" or "--output")
                output = CliApp.NextValue(args, ref i, args[i]);
            else if (args[i].StartsWith('-'))
                throw new CliUsageException($"Unknown option \"{args[i]}\" for makebite.");
            else if (folder == null)
                folder = args[i];
            else
                throw new CliUsageException($"Unexpected argument \"{args[i]}\" for makebite.");
        }
        if (folder == null)
            throw new CliUsageException("Usage: dmm makebite <mod-folder> [-o <output.mgsv>]");
        string full = Path.GetFullPath(folder);
        // MakeBite writes mod.mgsv inside the mod folder; keep that for scripts that expect it there
        return BuildCommand.BuildFolder(ctx, full, output ?? Path.Combine(full, "mod.mgsv"));
    }
}
