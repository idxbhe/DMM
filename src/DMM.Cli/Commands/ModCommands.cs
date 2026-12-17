// Mod commands: list, folder, add, remove, enable, disable, order, conflicts, apply
using DMM.Core.Engine;
using DMM.Core.Hashing;
using DMM.Core.Mgsv;
using DMM.Core.State;

namespace DMM.Cli;

internal static class ModCommands
{
    public static int List(CliContext ctx, List<string> args)
    {
        bool? enabledFilter = null;
        string? search = null;
        for (int i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--enabled":
                    if (enabledFilter == false)
                        throw new CliUsageException("Use either --enabled or --disabled, not both.");
                    enabledFilter = true;
                    break;
                case "--disabled":
                    if (enabledFilter == true)
                        throw new CliUsageException("Use either --enabled or --disabled, not both.");
                    enabledFilter = false;
                    break;
                case "--search" or "-s":
                    search = CliApp.NextValue(args, ref i, args[i]);
                    break;
                default:
                    throw new CliUsageException($"Unknown option \"{args[i]}\" for list.");
            }
        }

        using DmmManager manager = ctx.OpenManager();
        List<LibraryModRef> mods = manager.State?.Mods ?? [];
        var items = new List<ModItemDto>();
        for (int i = 0; i < mods.Count; i++)
        {
            LibraryModRef mod = mods[i];
            if (enabledFilter is bool want && mod.Enabled != want)
                continue;
            if (!string.IsNullOrWhiteSpace(search)
                && !mod.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                && !mod.Id.Contains(search, StringComparison.OrdinalIgnoreCase)
                && !mod.SourceFileName.Contains(search, StringComparison.OrdinalIgnoreCase))
                continue;
            items.Add(new ModItemDto(i + 1, mod.Id, mod.Name, mod.Version, mod.Enabled, mod.SourceFileName));
        }

        if (ctx.Json)
        {
            ctx.WriteJson(items, CliJsonContext.Default.ListModItemDto);
            return CliExit.Ok;
        }
        if (items.Count == 0)
        {
            ctx.Info("No mods in the load order match.");
            return CliExit.Ok;
        }
        foreach (ModItemDto item in items)
            ctx.Out.WriteLine($"{item.Position,3}. [{(item.Enabled ? "ON " : "OFF")}] {item.Name} ({item.Version})  [{item.Id}]");
        return CliExit.Ok;
    }

    public static int Folder(CliContext ctx, List<string> args)
    {
        bool? installedFilter = null;
        string? search = null;
        for (int i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--installed":
                    if (installedFilter == false)
                        throw new CliUsageException("Use either --installed or --uninstalled, not both.");
                    installedFilter = true;
                    break;
                case "--uninstalled" or "--not-installed":
                    if (installedFilter == true)
                        throw new CliUsageException("Use either --installed or --uninstalled, not both.");
                    installedFilter = false;
                    break;
                case "--search" or "-s":
                    search = CliApp.NextValue(args, ref i, args[i]);
                    break;
                default:
                    throw new CliUsageException($"Unknown option \"{args[i]}\" for folder.");
            }
        }

        Dictionary<string, LibraryModRef> installed = new(StringComparer.OrdinalIgnoreCase);
        try
        {
            using DmmManager manager = ctx.OpenManager();
            foreach (LibraryModRef m in manager.State?.Mods ?? [])
                installed[m.Id] = m;
        }
        catch (DirectoryNotFoundException)
        {
            // allow inspecting the Mods folder even before --game is configured
        }

        string modsDir = ctx.ResolvedModsDir;
        (List<ModSource> scanned, List<ModSourceError> errors) = ModSources.Scan(modsDir);
        List<ModSource> listed = scanned.Where(s => s.InnerEntry == null || !scanned.Any(t => t.InnerEntry == null
            && string.Equals(t.Metadata.Name, s.Metadata.Name, StringComparison.OrdinalIgnoreCase) && t.Metadata.Version == s.Metadata.Version)).ToList();

        var modsOut = new List<FolderItemDto>();
        foreach (ModSource source in listed.OrderBy(s => s.Metadata.Name, StringComparer.OrdinalIgnoreCase))
        {
            bool isInstalled = installed.TryGetValue(ModLibrary.MakeId(source.Metadata.Name), out LibraryModRef? mod);
            if (installedFilter is bool want && isInstalled != want)
                continue;
            if (!string.IsNullOrWhiteSpace(search)
                && !source.Metadata.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                && !source.Metadata.Author.Contains(search, StringComparison.OrdinalIgnoreCase)
                && !source.DisplayFile.Contains(search, StringComparison.OrdinalIgnoreCase))
                continue;
            modsOut.Add(new FolderItemDto(
                source.Metadata.Name,
                source.Metadata.Version,
                source.Metadata.Author,
                source.DisplayFile,
                source.FilePath,
                source.InnerEntry,
                isInstalled,
                mod?.Version));
        }

        var errorsOut = installedFilter == null
            ? errors.Where(e => string.IsNullOrWhiteSpace(search) || Path.GetFileName(e.FilePath).Contains(search, StringComparison.OrdinalIgnoreCase))
                .Select(e => new FolderErrorDto(e.FilePath, e.Message, e.InUse)).ToList()
            : [];

        if (ctx.Json)
        {
            ctx.WriteJson(new FolderResultDto(modsDir, modsOut, errorsOut), CliJsonContext.Default.FolderResultDto);
            return CliExit.Ok;
        }

        if (modsOut.Count == 0 && errorsOut.Count == 0)
        {
            ctx.Info($"No matching mods in {modsDir}.");
            return CliExit.Ok;
        }
        foreach (FolderItemDto item in modsOut)
        {
            string tag = !item.Installed ? "NEW" : item.InstalledVersion == item.Version ? "IN " : "UPD";
            ctx.Out.WriteLine($"[{tag}] {item.Name} ({item.Version})  -  {item.File}");
        }
        foreach (FolderErrorDto err in errorsOut)
            ctx.Err.WriteLine($"[ERR] {Path.GetFileName(err.Path)}: {err.Message}");
        return CliExit.Ok;
    }

    public static int Add(CliContext ctx, List<string> args)
    {
        bool apply = false, placeAbove = false, placeBelow = false;
        var paths = new List<string>();
        foreach (string arg in args)
        {
            switch (arg)
            {
                case "--apply":
                    apply = true;
                    break;
                case "--above":
                    placeAbove = true;
                    break;
                case "--below":
                    placeBelow = true;
                    break;
                default:
                    if (arg.StartsWith('-'))
                        throw new CliUsageException($"Unknown option \"{arg}\" for add.");
                    paths.Add(arg);
                    break;
            }
        }
        if (paths.Count == 0)
            throw new CliUsageException("Usage: dmm add <file-or-dir...> [--apply] [--above | --below]");
        if (placeAbove && placeBelow)
            throw new CliUsageException("Use either --above or --below, not both.");

        using DmmManager manager = ctx.OpenManager();
        if (manager.State == null)
            throw new InvalidOperationException("DMM isn't set up for this game yet. Set up the game files, or take over the SnakeBite install, first.");

        List<ModSource> sources = CollectSources(paths, ctx.ResolvedModsDir);
        if (sources.Count == 0)
            throw new FileNotFoundException("No .mgsv or .zip mods found at the given path(s).");

        List<AddModResult> results = manager.AddMods(sources);
        var addedIds = results.Select(a => a.Mod.Id).ToHashSet(StringComparer.Ordinal);
        int fresh = results.Count(r => !r.Replaced);
        int updated = results.Count(r => r.Replaced);
        List<string> warnings = results.SelectMany(r => r.Warnings).Distinct(StringComparer.Ordinal).ToList();

        if ((placeAbove || placeBelow) && manager.State != null)
            PlaceAroundConflicts(manager, addedIds, placeAbove);

        ApplyDto? applyDto = null;
        if (apply)
        {
            ApplyResult applied = manager.Apply(progress: ctx.Progress());
            applyDto = ToApplyDto(applied);
            warnings.AddRange(applied.Plan.Warnings);
        }

        if (!ctx.Json)
            foreach (string warning in warnings.Distinct(StringComparer.Ordinal))
                ctx.Err.WriteLine("Warning: " + warning);
        string counts = updated == 0 ? $"{fresh} new" : fresh == 0 ? $"{updated} updated" : $"{fresh} new, {updated} updated";
        string msg = $"Added {counts} mod(s)" + (applyDto != null ? $" and applied in {applyDto.Milliseconds} ms." : ".");
        if (ctx.Json)
            ctx.WriteJson(new ActionResultDto("add", true, msg, applyDto), CliJsonContext.Default.ActionResultDto);
        else
            ctx.Info(msg);
        return CliExit.Ok;
    }

    public static int Update(CliContext ctx, List<string> args)
    {
        bool checkOnly = false, all = false, apply = false, placeAbove = false, placeBelow = false;
        var targets = new List<string>();
        var fromPaths = new List<string>();
        for (int i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--check" or "--dry-run":
                    checkOnly = true;
                    break;
                case "--all":
                    all = true;
                    break;
                case "--from":
                    fromPaths.Add(CliApp.NextValue(args, ref i, "--from"));
                    break;
                case "--apply":
                    apply = true;
                    break;
                case "--above":
                    placeAbove = true;
                    break;
                case "--below":
                    placeBelow = true;
                    break;
                default:
                    if (args[i].StartsWith('-'))
                        throw new CliUsageException($"Unknown option \"{args[i]}\" for update.");
                    targets.Add(args[i]);
                    break;
            }
        }
        if (all && targets.Count > 0)
            throw new CliUsageException("Use either mod names/IDs or --all, not both.");
        if (placeAbove && placeBelow)
            throw new CliUsageException("Use either --above or --below, not both.");
        if (checkOnly && (apply || placeAbove || placeBelow))
            throw new CliUsageException("Cannot combine --check with --apply, --above, or --below.");

        using DmmManager manager = ctx.OpenManager();
        if (manager.State == null)
            throw new InvalidOperationException("DMM isn't set up for this game yet. Set up the game files, or take over the SnakeBite install, first.");

        HashSet<string>? filterIds = targets.Count > 0
            ? targets.Select(manager.ResolveId).ToHashSet(StringComparer.Ordinal)
            : null;

        var candidates = new List<ModSource>();
        var scanWarnings = new List<string>();
        if (fromPaths.Count == 0)
        {
            (List<ModSource> scanned, List<ModSourceError> errors) = ModSources.Scan(ctx.ResolvedModsDir);
            candidates.AddRange(scanned);
            foreach (ModSourceError err in errors)
                scanWarnings.Add($"{Path.GetFileName(err.FilePath)}: {err.Message}");
        }
        else
        {
            foreach (string raw in fromPaths)
            {
                if (Directory.Exists(raw))
                {
                    (List<ModSource> scanned, List<ModSourceError> errors) = ModSources.Scan(raw);
                    candidates.AddRange(scanned);
                    foreach (ModSourceError err in errors)
                        scanWarnings.Add($"{Path.GetFileName(err.FilePath)}: {err.Message}");
                }
                else if (File.Exists(raw))
                {
                    candidates.AddRange(ModSources.Read(raw));
                }
                else
                {
                    throw new FileNotFoundException($"File or directory not found: {raw}");
                }
            }
        }

        List<ModUpdate> updates = manager.FindUpdates(candidates);
        if (filterIds != null)
            updates = updates.Where(u => filterIds.Contains(u.Mod.Id)).ToList();

        if (!ctx.Json)
            foreach (string warning in scanWarnings.Distinct(StringComparer.Ordinal))
                ctx.Err.WriteLine("Warning: " + warning);

        if (checkOnly || updates.Count == 0)
        {
            var checkDtos = updates.Select(u => new ModUpdateDto(
                u.Mod.Id, u.Mod.Name, u.Mod.Version, u.Source.Metadata.Version, u.Source.DisplayFile, u.Source.FilePath)).ToList();
            if (ctx.Json)
            {
                ctx.WriteJson(new UpdateResultDto(checkOnly, checkDtos), CliJsonContext.Default.UpdateResultDto);
                return CliExit.Ok;
            }
            if (checkDtos.Count == 0)
            {
                ctx.Info("All mods are up to date.");
                return CliExit.Ok;
            }
            foreach (ModUpdateDto item in checkDtos)
                ctx.Out.WriteLine($"{item.Name}: {item.CurrentVersion} -> {item.NewVersion}  ({item.File})");
            return CliExit.Ok;
        }

        var copiedFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var stagedSources = new List<ModSource>(updates.Count);
        var resultDtos = new List<ModUpdateDto>(updates.Count);
        foreach (ModUpdate u in updates)
        {
            if (!copiedFiles.TryGetValue(u.Source.FilePath, out string? targetPath))
                targetPath = copiedFiles[u.Source.FilePath] = CopyIntoModsFolder(u.Source.FilePath, ctx.ResolvedModsDir);
            ModSource staged = string.Equals(targetPath, u.Source.FilePath, StringComparison.OrdinalIgnoreCase)
                ? u.Source
                : u.Source with { FilePath = targetPath };
            stagedSources.Add(staged);
            resultDtos.Add(new ModUpdateDto(u.Mod.Id, u.Mod.Name, u.Mod.Version, staged.Metadata.Version, staged.DisplayFile, staged.FilePath));
        }

        List<AddModResult> added = manager.AddMods(stagedSources);
        var updatedIds = added.Select(a => a.Mod.Id).ToHashSet(StringComparer.Ordinal);
        List<string> warnings = added.SelectMany(r => r.Warnings).Distinct(StringComparer.Ordinal).ToList();

        if (placeAbove || placeBelow)
            PlaceAroundConflicts(manager, updatedIds, placeAbove);

        ApplyDto? applyDto = null;
        if (apply)
        {
            ApplyResult applied = manager.Apply(progress: ctx.Progress());
            applyDto = ToApplyDto(applied);
            warnings.AddRange(applied.Plan.Warnings);
        }

        if (!ctx.Json)
            foreach (string warning in warnings.Distinct(StringComparer.Ordinal))
                ctx.Err.WriteLine("Warning: " + warning);

        if (ctx.Json)
        {
            ctx.WriteJson(new UpdateResultDto(false, resultDtos, applyDto), CliJsonContext.Default.UpdateResultDto);
            return CliExit.Ok;
        }
        foreach (ModUpdateDto item in resultDtos)
            ctx.Info($"Updated {item.Name}: {item.CurrentVersion} -> {item.NewVersion} ({item.File})");
        ctx.Info($"Updated {resultDtos.Count} mod(s)" + (applyDto != null ? $" and applied in {applyDto.Milliseconds} ms." : "."));
        return CliExit.Ok;
    }

    private static void PlaceAroundConflicts(DmmManager manager, HashSet<string> targetIds, bool placeAbove)
    {
        if (manager.State == null)
            return;
        ConflictReport report = manager.Conflicts();
        var otherIds = report.Conflicts
            .Where(c => c.ModIds.Any(targetIds.Contains))
            .SelectMany(c => c.ModIds)
            .Where(id => !targetIds.Contains(id))
            .ToHashSet(StringComparer.Ordinal);
        if (otherIds.Count == 0)
            return;
        List<string> order = manager.State.Mods.Select(m => m.Id).ToList();
        List<string> reordered = placeAbove
            ? LoadOrder.PlaceAbove(order, targetIds, otherIds)
            : LoadOrder.PlaceBelow(order, targetIds, otherIds);
        if (!reordered.SequenceEqual(order))
            manager.SetOrder(reordered);
    }

    public static int Remove(CliContext ctx, List<string> args)
    {
        bool apply = false, all = false;
        var targets = new List<string>();
        foreach (string arg in args)
        {
            switch (arg)
            {
                case "--apply":
                    apply = true;
                    break;
                case "--all":
                    all = true;
                    break;
                default:
                    if (arg.StartsWith('-'))
                        throw new CliUsageException($"Unknown option \"{arg}\" for remove.");
                    targets.Add(arg);
                    break;
            }
        }
        if (!all && targets.Count == 0)
            throw new CliUsageException("Usage: dmm remove (<name-or-id...> | --all) [--apply]");
        if (all && targets.Count > 0)
            throw new CliUsageException("Use either mod names/IDs or --all, not both.");

        using DmmManager manager = ctx.OpenManager();
        if (manager.State == null)
            throw new InvalidOperationException("DMM isn't set up for this game yet. Set up the game files, or take over the SnakeBite install, first.");
        List<string> ids = all
            ? manager.State.Mods.Select(m => m.Id).Distinct(StringComparer.Ordinal).ToList()
            : targets.Select(manager.ResolveId).Distinct(StringComparer.Ordinal).ToList();
        foreach (string id in ids)
            manager.RemoveMod(id);

        ApplyDto? applyDto = RunApplyIfRequested(ctx, manager, apply);
        string msg = $"Removed {ids.Count} mod(s)" + (applyDto != null ? $" and applied in {applyDto.Milliseconds} ms." : ".");
        if (ctx.Json)
            ctx.WriteJson(new ActionResultDto("remove", true, msg, applyDto), CliJsonContext.Default.ActionResultDto);
        else
            ctx.Info(msg);
        return CliExit.Ok;
    }

    public static int SetEnabled(CliContext ctx, List<string> args, bool enabled)
    {
        bool apply = false, all = false;
        var targets = new List<string>();
        string verb = enabled ? "enable" : "disable";
        foreach (string arg in args)
        {
            switch (arg)
            {
                case "--apply":
                    apply = true;
                    break;
                case "--all":
                    all = true;
                    break;
                default:
                    if (arg.StartsWith('-'))
                        throw new CliUsageException($"Unknown option \"{arg}\" for {verb}.");
                    targets.Add(arg);
                    break;
            }
        }
        if (!all && targets.Count == 0)
            throw new CliUsageException($"Usage: dmm {verb} (<name-or-id...> | --all) [--apply]");
        if (all && targets.Count > 0)
            throw new CliUsageException("Use either mod names/IDs or --all, not both.");

        using DmmManager manager = ctx.OpenManager();
        int changedCount;
        if (all)
        {
            manager.SetAllEnabled(enabled);
            changedCount = manager.State?.Mods.Count ?? 0;
        }
        else
        {
            List<string> ids = targets.Select(manager.ResolveId).Distinct(StringComparer.Ordinal).ToList();
            manager.SetEnabled(ids, enabled);
            changedCount = ids.Count;
        }

        ApplyDto? applyDto = RunApplyIfRequested(ctx, manager, apply);
        string msg = $"{(enabled ? "Enabled" : "Disabled")} {(all ? "all mods" : $"{changedCount} mod(s)")}"
                     + (applyDto != null ? $" and applied in {applyDto.Milliseconds} ms." : ".");
        if (ctx.Json)
            ctx.WriteJson(new ActionResultDto(verb, true, msg, applyDto), CliJsonContext.Default.ActionResultDto);
        else
            ctx.Info(msg);
        return CliExit.Ok;
    }

    public static int Order(CliContext ctx, List<string> args)
    {
        string? modArg = null, aboveArg = null, belowArg = null;
        int? toPos = null;
        bool apply = false;

        for (int i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--to":
                    string raw = CliApp.NextValue(args, ref i, "--to");
                    if (!int.TryParse(raw, out int parsed) || parsed < 1)
                        throw new CliUsageException($"--to expects a 1-based position, got \"{raw}\".");
                    toPos = parsed;
                    break;
                case "--above":
                    aboveArg = CliApp.NextValue(args, ref i, "--above");
                    break;
                case "--below":
                    belowArg = CliApp.NextValue(args, ref i, "--below");
                    break;
                case "--apply":
                    apply = true;
                    break;
                default:
                    if (args[i].StartsWith('-'))
                        throw new CliUsageException($"Unknown option \"{args[i]}\" for order.");
                    if (modArg != null)
                        throw new CliUsageException($"Unexpected argument \"{args[i]}\" for order.");
                    modArg = args[i];
                    break;
            }
        }
        int targets = (toPos != null ? 1 : 0) + (aboveArg != null ? 1 : 0) + (belowArg != null ? 1 : 0);
        if (modArg == null || targets != 1)
            throw new CliUsageException("Usage: dmm order <name-or-id> (--to <pos> | --above <other> | --below <other>) [--apply]");

        using DmmManager manager = ctx.OpenManager();
        string id = manager.ResolveId(modArg);
        List<string> order = manager.State!.Mods.Select(m => m.Id).ToList();
        List<string> updated;
        if (toPos is int pos)
        {
            updated = order.Where(x => x != id).ToList();
            updated.Insert(Math.Clamp(pos - 1, 0, updated.Count), id);
        }
        else if (aboveArg != null)
        {
            string other = manager.ResolveId(aboveArg);
            updated = LoadOrder.PlaceAbove(order, new HashSet<string> { id }, new HashSet<string> { other });
        }
        else
        {
            string other = manager.ResolveId(belowArg!);
            updated = LoadOrder.PlaceBelow(order, new HashSet<string> { id }, new HashSet<string> { other });
        }

        if (!updated.SequenceEqual(order))
            manager.SetOrder(updated);

        ApplyDto? applyDto = RunApplyIfRequested(ctx, manager, apply);
        int newPos = updated.IndexOf(id) + 1;
        string msg = $"Moved {modArg} to position {newPos}" + (applyDto != null ? $" and applied in {applyDto.Milliseconds} ms." : ".");
        if (ctx.Json)
            ctx.WriteJson(new ActionResultDto("order", true, msg, applyDto), CliJsonContext.Default.ActionResultDto);
        else
            ctx.Info(msg);
        return CliExit.Ok;
    }

    public static int Conflicts(CliContext ctx, List<string> args)
    {
        bool includeDisabled = false;
        string? modArg = null;
        for (int i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--all":
                    includeDisabled = true;
                    break;
                case "--mod":
                    modArg = CliApp.NextValue(args, ref i, "--mod");
                    break;
                default:
                    throw new CliUsageException($"Unknown option \"{args[i]}\" for conflicts.");
            }
        }

        using DmmManager manager = ctx.OpenManager();
        ConflictReport report = includeDisabled ? manager.PotentialConflicts() : manager.Conflicts();
        string? filterId = modArg != null ? manager.ResolveId(modArg) : null;
        var names = (manager.State?.Mods ?? []).ToDictionary(m => m.Id, m => m.Name, StringComparer.Ordinal);
        string Label(string id) => names.TryGetValue(id, out string? n) ? n : id;

        IEnumerable<Conflict> list = filterId != null ? report.For(filterId) : report.Conflicts;
        var items = list.Select(c => new ConflictItemDto(
            c.Kind.ToString(),
            c.Path,
            c.Pack,
            c.ModIds.Select(Label).ToList(),
            Label(c.Winner))).ToList();

        if (ctx.Json)
        {
            ctx.WriteJson(items, CliJsonContext.Default.ListConflictItemDto);
            return CliExit.Ok;
        }
        if (items.Count == 0)
        {
            ctx.Info("No conflicts found.");
            return CliExit.Ok;
        }
        foreach (ConflictItemDto item in items)
        {
            string where = item.Pack != null ? $"{item.Pack} -> {item.Path}" : item.Path;
            ctx.Out.WriteLine($"[{item.Kind}] {where}");
            ctx.Out.WriteLine($"  Mods: {string.Join(" -> ", item.Mods)}  (winner: {item.Winner})");
        }
        return CliExit.Ok;
    }

    public static int DeleteFile(CliContext ctx, List<string> args)
    {
        if (args.Count == 0)
            throw new CliUsageException("Usage: dmm delete-file <file...>");
        string modsDir = Path.GetFullPath(ctx.ResolvedModsDir);
        string modsPrefix = modsDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

        var targets = new List<string>();
        foreach (string raw in args)
        {
            if (raw.StartsWith('-'))
                throw new CliUsageException($"Unknown option \"{raw}\" for delete-file.");
            bool isBareName = !Path.IsPathRooted(raw) && !raw.Contains(Path.DirectorySeparatorChar) && !raw.Contains(Path.AltDirectorySeparatorChar);
            string full = isBareName ? Path.GetFullPath(Path.Combine(modsDir, raw)) : Path.GetFullPath(raw);
            if (!full.StartsWith(modsPrefix, StringComparison.OrdinalIgnoreCase))
                throw new CliUsageException($"Only files inside the Mods folder can be deleted: {full}");
            if (Directory.Exists(full))
                throw new CliUsageException($"Only .mgsv and .zip files can be deleted: {full}");
            if (!File.Exists(full))
                throw new FileNotFoundException($"File not found: {full}");
            if (!targets.Contains(full, StringComparer.OrdinalIgnoreCase))
                targets.Add(full);
        }

        List<(string Name, string? PackageFile)> usedPackages = [];
        try
        {
            using DmmManager manager = ctx.OpenManager();
            usedPackages = (manager.State?.Mods ?? [])
                .Select(m => (m.Name, manager.Mod(m.Id)?.PackageFile))
                .ToList();
        }
        catch (DirectoryNotFoundException)
        {
            // allow deleting from the Mods folder before --game is configured
        }

        foreach (string full in targets)
        {
            List<string> mods = usedPackages
                .Where(m => string.Equals(m.PackageFile, full, StringComparison.OrdinalIgnoreCase))
                .Select(m => m.Name)
                .ToList();
            if (mods.Count > 0)
            {
                throw new InvalidOperationException($"{Path.GetFileName(full)} is used by {string.Join(", ", mods)} in the load order. " +
                    $"Remove {(mods.Count == 1 ? "it" : "them")} with \"dmm remove\" first.");
            }
        }

        foreach (string full in targets)
            File.Delete(full);

        string names = string.Join(", ", targets.Select(Path.GetFileName));
        string msg = $"Deleted {targets.Count} file(s): {names}";
        if (ctx.Json)
            ctx.WriteJson(new ActionResultDto("delete-file", true, msg, null), CliJsonContext.Default.ActionResultDto);
        else
            ctx.Info(msg);
        return CliExit.Ok;
    }

    public static int Apply(CliContext ctx, List<string> args)
    {
        bool force = false;
        string? reapplyArg = null;
        for (int i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--force" or "-f":
                    force = true;
                    break;
                case "--reapply":
                    reapplyArg = CliApp.NextValue(args, ref i, "--reapply");
                    break;
                default:
                    throw new CliUsageException($"Unknown option \"{args[i]}\" for apply.");
            }
        }

        using DmmManager manager = ctx.OpenManager();
        string? reapplyId = reapplyArg != null ? manager.ResolveId(reapplyArg) : null;
        ApplyResult result = manager.Apply(force: force, reapply: reapplyId, progress: ctx.Progress());
        ApplyDto dto = ToApplyDto(result);

        if (ctx.Json)
        {
            ctx.WriteJson(dto, CliJsonContext.Default.ApplyDto);
            return CliExit.Ok;
        }
        ctx.Info($"Applied in {result.Milliseconds} ms (00.dat {(result.ZeroWritten ? "rebuilt" : "unchanged")}, " +
                 $"01.dat {(result.OneWritten ? "rebuilt" : "unchanged")}, chunk0.dat {(result.Chunk0Written ? "rebuilt" : "unchanged")}, " +
                 $"{result.FilesPlaced} placed, {result.FilesRemoved} removed).");
        foreach (string warning in result.Plan.Warnings)
            ctx.Err.WriteLine("Warning: " + warning);
        return CliExit.Ok;
    }

    internal static List<ModSource> CollectSources(IEnumerable<string> paths, string? modsDir = null)
    {
        var sources = new List<ModSource>();
        var copiedFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string CopyCached(string file)
        {
            if (modsDir == null)
                return file;
            if (!copiedFiles.TryGetValue(file, out string? copied))
                copied = copiedFiles[file] = CopyIntoModsFolder(file, modsDir);
            return copied;
        }

        foreach (string raw in paths)
        {
            if (Directory.Exists(raw))
            {
                (List<ModSource> found, List<ModSourceError> problems) = ModSources.Scan(raw);
                foreach (ModSourceError problem in problems)
                    throw new InvalidDataException($"{Path.GetFileName(problem.FilePath)}: {problem.Message}");
                if (found.Count == 0 && File.Exists(Path.Combine(raw, "metadata.xml")))
                    throw new CliUsageException($"{raw} is an unpacked mod folder. Pack it first with \"dmm build {raw}\", then add the .mgsv.");
                foreach (ModSource source in found)
                {
                    string targetPath = CopyCached(source.FilePath);
                    sources.Add(string.Equals(targetPath, source.FilePath, StringComparison.OrdinalIgnoreCase)
                        ? source
                        : source with { FilePath = targetPath });
                }
            }
            else if (File.Exists(raw))
            {
                // validate before copying so corrupt or non-mod files never end up in the Mods folder
                List<ModSource> read = ModSources.Read(raw);
                if (read.Count == 0)
                    continue;
                string targetPath = CopyCached(raw);
                foreach (ModSource source in read)
                    sources.Add(string.Equals(targetPath, source.FilePath, StringComparison.OrdinalIgnoreCase)
                        ? source
                        : source with { FilePath = targetPath });
            }
            else
            {
                throw new FileNotFoundException($"File or directory not found: {raw}");
            }
        }
        return sources;
    }

    private static ApplyDto? RunApplyIfRequested(CliContext ctx, DmmManager manager, bool apply)
    {
        if (!apply)
            return null;
        ApplyResult applied = manager.Apply(progress: ctx.Progress());
        if (!ctx.Json)
            foreach (string warning in applied.Plan.Warnings)
                ctx.Err.WriteLine("Warning: " + warning);
        return ToApplyDto(applied);
    }

    /// <summary>Copies a mod file into the mods folder unless it is already there; an existing different file gets a numbered name.</summary>
    internal static string CopyIntoModsFolder(string path, string modsDir)
    {
        string folder = Path.GetFullPath(modsDir);
        string full = Path.GetFullPath(path);
        if (full.StartsWith(folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            return full;
        Directory.CreateDirectory(folder);
        string target = Path.Combine(folder, Path.GetFileName(full));
        for (int n = 2; File.Exists(target); n++)
        {
            if (new FileInfo(target).Length == new FileInfo(full).Length && Md5Key.OfFile(target) == Md5Key.OfFile(full))
                return target;
            target = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(full)} ({n}){Path.GetExtension(full)}");
        }
        // copied under a name the scan ignores, then renamed: the folder watcher must not read a half-written file
        string part = target + ".part";
        try
        {
            File.Copy(full, part, overwrite: true);
            File.Move(part, target);
        }
        catch
        {
            try { File.Delete(part); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            throw;
        }
        return target;
    }

    internal static ApplyDto ToApplyDto(ApplyResult result) => new(
        result.ZeroWritten,
        result.OneWritten,
        result.Chunk0Written,
        result.FilesPlaced,
        result.FilesRemoved,
        result.Plan.MergedPacks,
        result.Plan.ReusedPacks,
        result.Milliseconds,
        result.Plan.Warnings);
}
