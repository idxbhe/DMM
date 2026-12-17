// Build command: pack a mod folder into a .mgsv archive
using DMM.Core.Hashing;
using DMM.Core.Mgsv;

namespace DMM.Cli;

internal static class BuildCommand
{
    public static int Run(CliContext ctx, List<string> args)
    {
        string? folder = null, output = null, name = null, version = null, author = null, website = null, gameVersion = null, description = null;
        for (int i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "-o" or "--output":
                    output = CliApp.NextValue(args, ref i, args[i]);
                    break;
                case "--name":
                    name = CliApp.NextValue(args, ref i, "--name");
                    break;
                case "--version":
                    version = CliApp.NextValue(args, ref i, "--version");
                    break;
                case "--author":
                    author = CliApp.NextValue(args, ref i, "--author");
                    break;
                case "--website":
                    website = CliApp.NextValue(args, ref i, "--website");
                    break;
                case "--game-version":
                    gameVersion = CliApp.NextValue(args, ref i, "--game-version");
                    break;
                case "--description":
                    description = CliApp.NextValue(args, ref i, "--description");
                    break;
                default:
                    if (args[i].StartsWith('-'))
                        throw new CliUsageException($"Unknown option \"{args[i]}\" for build.");
                    if (folder != null)
                        throw new CliUsageException($"Unexpected argument \"{args[i]}\" for build.");
                    folder = args[i];
                    break;
            }
        }
        if (folder == null)
            throw new CliUsageException("Usage: dmm build <mod-folder> [-o <output.mgsv>] [--name ...] [--version ...] [--author ...]");

        return BuildFolder(ctx, folder, output, name, version, author, website, gameVersion, description);
    }

    internal static int BuildFolder(CliContext ctx, string folder, string? output = null, string? name = null, string? version = null,
        string? author = null, string? website = null, string? gameVersion = null, string? description = null)
    {
        string fullFolder = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (!Directory.Exists(fullFolder))
            throw new DirectoryNotFoundException($"Mod folder not found: {fullFolder}");

        ModInfo baseInfo = ModInfo.FromFolder(fullFolder)
                           ?? new ModInfo(Path.GetFileName(fullFolder), "1.0", "", "", ModInfo.DefaultGameVersion, "");
        var info = new ModInfo(
            name ?? (string.IsNullOrWhiteSpace(baseInfo.Name) ? Path.GetFileName(fullFolder) : baseInfo.Name),
            version ?? (string.IsNullOrWhiteSpace(baseInfo.Version) ? "1.0" : baseInfo.Version),
            author ?? baseInfo.Author,
            website ?? baseInfo.Website,
            gameVersion ?? (string.IsNullOrWhiteSpace(baseInfo.GameVersion) ? ModInfo.DefaultGameVersion : baseInfo.GameVersion),
            description ?? baseInfo.Description);

        string dataDir = ctx.DataDir ?? AppContext.BaseDirectory;
        QarDictionary qar;
        FpkDictionary fpk;
        using (TextReader reader = DictionaryFile.Open(dataDir, "qar_dictionary.txt"))
            qar = QarDictionary.Load(reader);
        using (TextReader reader = DictionaryFile.Open(dataDir, "fpk_dictionary.txt"))
            fpk = FpkDictionary.Load(reader);

        ModBuildPlan plan = ModBuilder.Plan(fullFolder, qar, fpk);
        string outputPath = Path.GetFullPath(output ?? DefaultOutput(fullFolder, info.Name));
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        ModBuildResult result = ModBuilder.Build(plan, info, outputPath);

        if (ctx.Json)
        {
            ctx.WriteJson(new BuildDto(outputPath, info.Name, info.Version, result.QarEntries, result.FpkEntries, result.FileEntries, result.WmvEntries, plan.Warnings),
                CliJsonContext.Default.BuildDto);
            return CliExit.Ok;
        }
        ctx.Info($"Built {outputPath} ({result.QarEntries} QAR, {result.FpkEntries} pack, {result.FileEntries} game folder, {result.WmvEntries} video).");
        foreach (string warning in plan.Warnings)
            ctx.Err.WriteLine("Warning: " + warning);
        return CliExit.Ok;
    }

    // Keep the archive out of the mod folder, otherwise the next build packs the previous .mgsv too.
    private static string DefaultOutput(string folder, string name)
    {
        string safeName = string.Concat((name ?? "").Trim().Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        if (safeName.Length == 0)
            safeName = "mod";
        string? parent = Directory.GetParent(folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))?.FullName;
        return Path.Combine(parent ?? folder, safeName + ".mgsv");
    }
}
