// Plans archives, foxfs and game folder files for mods
using DMM.Core.Fpk;
using DMM.Core.Game;
using DMM.Core.Hashing;
using DMM.Core.Logging;
using DMM.Core.Mgsv;
using DMM.Core.Qar;

namespace DMM.Core.Engine;

/// <summary>Archives and data the planner reads. The caller owns and disposes the archives.</summary>
public sealed class PlanInputs
{
    public required GameLayout Layout { get; init; }
    public required QarArchive BaselineZero { get; init; }
    public required QarArchive BaselineOne { get; init; }
    public required byte[] BaseFoxfs { get; init; }
    /// <summary>Opened base archives in SnakeBite ReadBaseData priority order (missing ones left out), loaded on demand.</summary>
    public required Lazy<IReadOnlyList<QarArchive>> BaseArchives { get; init; }
    /// <summary>True when every base archive has the same size and timestamp as the last apply, so PreviousPacks VanillaId values are still valid.</summary>
    public bool BaseArchivesUnchanged { get; init; }
    /// <summary>The current 00.dat/01.dat when DMM wrote them: entries with matching content are copied unchanged.</summary>
    public QarArchive? CurrentZero { get; init; }
    public QarArchive? CurrentOne { get; init; }
    /// <summary>Pack records of the last apply, used with CurrentZero to skip merges whose inputs did not change.</summary>
    public IReadOnlyDictionary<string, PackRecord> PreviousPacks { get; init; } = new Dictionary<string, PackRecord>();
    public required Lazy<QarDictionary> QarDictionary { get; init; }
    public required Lazy<FpkDictionary> FpkDictionary { get; init; }
}

/// <summary>
/// Gives the same result as installing the mods one at a time, in order, with SnakeBite into a freshly prepared game
/// (InstallManager.InstallMods / AddToSettingsFpk / MergePacks / InstallLooseFtexs / InstallGameDirFiles, ModManager.UpdateFoxfs):
/// - QAR files go to 00.dat, except paths containing ".ftex" which go to 01.dat. Later mods replace earlier ones.
/// - A .fpk/.fpkd already placed by an earlier mod is merged with that mod's version.
/// - Otherwise, when the mod lists FpkEntries for the pack and a base archive has it, it is merged with the vanilla pack.
/// - Otherwise the mod's pack is used as it is.
/// - Game folder files are copied, later mods replacing earlier ones. Custom WMV codes are added to foxfs.dat.
/// Each file is worked out from only the mods that supply it, so a change to one mod redoes only that mod's files.
/// </summary>
public static class BuildPlanner
{
    private abstract record Content(string Name);
    private sealed record ModFileContent(string Name, LibraryMod Mod, string ZipName, UInt128 Md5) : Content(Name);
    private sealed record MergedContent(string Name, byte[] Data, UInt128 Md5) : Content(Name);
    private sealed record ReusedContent(string Name, QarArchive Archive, QarEntryInfo Entry) : Content(Name);

    private sealed record PackStep(LibraryMod Mod, string ZipName, bool ListsFpkEntries);

    public static BuildPlan Plan(PlanInputs inputs, IReadOnlyList<LibraryMod> mods)
    {
        var warnings = new List<string>();
        var zero = new Dictionary<ulong, Content>();
        var one = new Dictionary<ulong, Content>();
        var packSteps = new Dictionary<string, List<PackStep>>(StringComparer.Ordinal);
        var gameDir = new Dictionary<string, GameDirFile>(StringComparer.OrdinalIgnoreCase);
        var wmv = new List<ulong>();
        var wmvSeen = new HashSet<ulong>();

        foreach (LibraryMod mod in mods)
        {
            ModFileSet files = ModFiles.Read(mod.Metadata, inputs.QarDictionary.Value);
            warnings.AddRange(files.Warnings);
            foreach (ModQarFile file in files.Qar)
            {
                string zipName = ModFiles.ZipName(file, mod.HasFile);
                if (file.IsPack && !file.ToOne)
                {
                    if (!packSteps.TryGetValue(file.QarPath, out List<PackStep>? steps))
                        packSteps[file.QarPath] = steps = [];
                    steps.Add(new PackStep(mod, zipName, files.PackFiles.ContainsKey(file.QarPath)));
                    continue;
                }
                (file.ToOne ? one : zero)[file.Hash] = new ModFileContent(file.QarPath, mod, zipName, mod.FileMd5(zipName));
            }
            foreach (string relative in files.GameDir)
            {
                if (inputs.Layout.GameDirTarget(relative) == null)
                    continue;
                string zipName = MgsvPackage.GameDirFileName(relative);
                gameDir[relative] = new GameDirFile(relative, mod.Id, mod, zipName, Md5Key.ToHex(mod.FileMd5(zipName)));
            }
            foreach (ModWmvEntry entry in mod.Metadata.ModWmvEntries)
                if (wmvSeen.Add(entry.Hash))
                    wmv.Add(entry.Hash);
        }

        // Pack paths are independent of each other, so they resolve in parallel; steps within a pack keep load order.
        var packResults = new Dictionary<string, (Content Content, PackRecord Record, bool Reused, int Merges)>(StringComparer.Ordinal);
        var packWarnings = new List<string>();
        var gate = new object();
        Parallel.ForEach(packSteps, pair =>
        {
            var localWarnings = new List<string>();
            var result = ResolvePack(pair.Key, pair.Value, inputs, localWarnings);
            lock (gate)
            {
                packResults[pair.Key] = result;
                packWarnings.AddRange(localWarnings);
            }
        });
        warnings.AddRange(packWarnings.Order(StringComparer.Ordinal));
        foreach ((string path, var result) in packResults)
            zero[FoxPath.NameToHash(path)] = result.Content;

        return new BuildPlan
        {
            Zero = WriteItems(inputs.BaselineZero, zero, inputs.CurrentZero),
            One = WriteItems(inputs.BaselineOne, one, inputs.CurrentOne),
            Foxfs = Foxfs.AddWmvs(inputs.BaseFoxfs, wmv),
            WmvHashes = wmv,
            GameDir = gameDir,
            Packs = packResults.ToDictionary(p => p.Key, p => p.Value.Record, StringComparer.Ordinal),
            Warnings = warnings,
            ModIds = mods.Select(m => m.Id).ToList(),
            MergedPacks = packResults.Values.Sum(r => r.Merges),
            ReusedPacks = packResults.Values.Count(r => r.Reused),
        };
    }

    private static (Content Content, PackRecord Record, bool Reused, int Merges) ResolvePack(
        string packPath, List<PackStep> steps, PlanInputs inputs, List<string> warnings)
    {
        bool fpkd = FpkArchive.IsFpkdName(packPath);
        ulong hash = FoxPath.NameToHash(packPath);

        // SnakeBite pulls the vanilla pack only for the first mod to place the pack, and only when it lists FpkEntries for it
        string stepsPart = string.Join("|", steps.Select(s => $"{s.Mod.Id}:{Md5Key.ToHex(s.Mod.FileMd5(s.ZipName))}"));
        if (inputs.CurrentZero is { } cachedCurrent && inputs.PreviousPacks.TryGetValue(packPath, out PackRecord? cached)
            && cached.VanillaId != null && (inputs.BaseArchivesUnchanged || !steps[0].ListsFpkEntries))
        {
            string expectedVanillaId = steps[0].ListsFpkEntries ? cached.VanillaId : "";
            string cachedKey = PackKey(packPath, expectedVanillaId, stepsPart);
            if (cached.Key == cachedKey && cachedCurrent.TryGetEntry(hash, out QarEntryInfo cachedEntry)
                && Md5Key.ToHex(cachedEntry.Md5) == cached.Md5)
            {
                var reusedRecord = new PackRecord { Key = cachedKey, Md5 = cached.Md5, VanillaId = expectedVanillaId, Steps = steps.Select(s => s.Mod.Id).ToList() };
                return (new ReusedContent(packPath, cachedCurrent, cachedEntry), reusedRecord, true, 0);
            }
        }

        (QarArchive Archive, QarEntryInfo Entry)? vanilla = steps[0].ListsFpkEntries ? FindVanilla(hash, inputs.BaseArchives.Value) : null;
        string vanillaId = vanilla is { } v ? $"{Path.GetFileName(v.Archive.Path)}:{Md5Key.ToHex(v.Entry.Md5)}" : "";
        string key = PackKey(packPath, vanillaId, stepsPart);
        var record = new PackRecord { Key = key, VanillaId = vanillaId, Steps = steps.Select(s => s.Mod.Id).ToList() };

        if (inputs.PreviousPacks.TryGetValue(packPath, out PackRecord? previous) && previous.Key == key && inputs.CurrentZero is { } current
            && current.TryGetEntry(hash, out QarEntryInfo existingEntry) && Md5Key.ToHex(existingEntry.Md5) == previous.Md5)
        {
            record.Md5 = previous.Md5;
            return (new ReusedContent(packPath, current, existingEntry), record, true, 0);
        }

        Content? content = null;
        FpkArchive? currentPack = null;
        int merges = 0;
        foreach (PackStep step in steps)
        {
            string modName = step.Mod.Metadata.Name;
            string existingSource;
            if (currentPack != null)
            {
                existingSource = "earlier mod";
            }
            else if (content is ModFileContent earlier)
            {
                existingSource = "earlier mod";
                currentPack = ReadPackForMerge(earlier.Mod.ReadFile(earlier.ZipName), inputs.FpkDictionary.Value, modName, packPath, existingSource);
            }
            else if (vanilla is { } van)
            {
                existingSource = Path.GetFileName(van.Archive.Path);
                currentPack = ReadPackForMerge(van.Archive.ReadContent(van.Entry), inputs.FpkDictionary.Value, modName, packPath, existingSource);
            }
            else
            {
                content = new ModFileContent(packPath, step.Mod, step.ZipName, step.Mod.FileMd5(step.ZipName));
                continue;
            }

            FpkArchive modPack = ReadPackForMerge(step.Mod.ReadFile(step.ZipName), inputs.FpkDictionary.Value, modName, packPath, existingSource);
            foreach (string dropped in FpkMerge.DroppedNames(currentPack, modPack, fpkd))
                warnings.Add($"{modName}: {dropped} was left out when combining {packPath}, because the game doesn't read that file type there. That's harmless ({(fpkd ? "fpkd" : "fpk")} order table)");
            int existingCount = currentPack.Entries.Count;
            currentPack = FpkMerge.Merge(currentPack, modPack, fpkd);
            merges++;
            Log.Debug($"[Plan] {packPath}: merged {modName} with {existingSource} ({modPack.Entries.Count} files into {existingCount})");
        }
        if (currentPack != null)
        {
            byte[] mergedBytes = currentPack.Write();
            content = new MergedContent(packPath, mergedBytes, Md5Key.Of(mergedBytes));
        }

        record.Md5 = Md5Key.ToHex(ContentMd5(content!));
        return (content!, record, false, merges);
    }

    private static string PackKey(string packPath, string vanillaId, string stepsPart) =>
        Md5Key.ToHex(Md5Key.Of(AnsiText.GetBytes(packPath + "|" + vanillaId + "|" + stepsPart)));

    private static FpkArchive ReadPackForMerge(byte[] data, FpkDictionary dictionary, string modName, string packPath, string existingSource)
    {
        try
        {
            return FpkArchive.Read(data, dictionary);
        }
        catch (InvalidDataException e)
        {
            throw new InvalidDataException($"{modName}: couldn't combine {packPath} with the version from {existingSource} ({e.Message})", e);
        }
    }

    private static (QarArchive Archive, QarEntryInfo Entry)? FindVanilla(ulong hash, IReadOnlyList<QarArchive> archives)
    {
        foreach (QarArchive archive in archives)
            if (archive.TryGetEntry(hash, out QarEntryInfo entry))
                return (archive, entry);
        return null;
    }

    private static UInt128 ContentMd5(Content content) => content switch
    {
        ModFileContent file => file.Md5,
        MergedContent merged => merged.Md5,
        ReusedContent reused => reused.Entry.Md5,
        _ => throw new InvalidOperationException(),
    };

    /// <summary>Baseline entries not replaced by a mod, in baseline order, then mod files by path.</summary>
    private static List<QarWriteItem> WriteItems(QarArchive baseline, Dictionary<ulong, Content> contents, QarArchive? current)
    {
        var items = new List<QarWriteItem>();
        var baselineHashes = new HashSet<ulong>();
        foreach (QarEntryInfo entry in baseline.Entries)
        {
            if (contents.ContainsKey(entry.Hash) || !baselineHashes.Add(entry.Hash))
                continue;
            // the same entry in the current archive is used instead, so an unchanged archive is recognised and not rewritten
            QarSource source = current != null && current.TryGetEntry(entry.Hash, out QarEntryInfo same)
                && same.Md5 == entry.Md5 && same.StoredSize == entry.StoredSize && same.UncompressedSize == entry.UncompressedSize
                ? new RawQarSource(current, same)
                : new RawQarSource(baseline, entry);
            items.Add(new QarWriteItem(entry.Hash, $"baseline {entry.Hash:x16}", source));
        }

        var archives = new[] { current, baseline }.Where(a => a != null).Select(a => a!).ToList();
        foreach ((ulong hash, Content content) in contents.OrderBy(c => c.Value.Name, StringComparer.Ordinal))
        {
            if (content is ReusedContent reused)
            {
                items.Add(new QarWriteItem(hash, content.Name, new RawQarSource(reused.Archive, reused.Entry)));
                continue;
            }
            bool compress = FpkLayout.LastExtension(content.Name) is "fpk" or "fpkd";
            UInt128 md5 = ContentMd5(content);
            QarSource source = content switch
            {
                ModFileContent file => new FileQarSource(() => file.Mod.OpenFile(file.ZipName), file.Mod.FileSize(file.ZipName), compress, file.Md5),
                MergedContent merged => new BytesQarSource(merged.Data, compress, merged.Md5),
                _ => throw new InvalidOperationException(),
            };
            foreach (QarArchive archive in archives)
                if (archive.TryGetEntry(hash, out QarEntryInfo existing) && existing.Md5 == md5 && existing.Compressed == compress)
                {
                    source = new RawQarSource(archive, existing);
                    break;
                }
            items.Add(new QarWriteItem(hash, content.Name, source));
        }
        return items;
    }
}
