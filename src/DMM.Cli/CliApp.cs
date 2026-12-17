// CLI argument parsing, command dispatch, help text and error mapping
using DMM.Core.Engine;
using DMM.Core.Logging;

namespace DMM.Cli;

internal sealed class CliApp(TextWriter stdout, TextWriter stderr, string? defaultDataDir = null)
{
    public int Run(string[] rawArgs)
    {
        var ctx = new CliContext { Out = stdout, Err = stderr, DataDir = defaultDataDir };
        try
        {
            if (rawArgs.Length == 0)
            {
                PrintHelp(stdout);
                return CliExit.Ok;
            }

            List<string> args = ParseGlobalOptions(rawArgs, ctx, out bool wantHelp, out bool wantVersion);
            if (wantVersion)
            {
                stdout.WriteLine($"DMM {Log.Version}");
                return CliExit.Ok;
            }
            if (args.Count == 0 || (wantHelp && args.Count == 0))
            {
                PrintHelp(stdout);
                return CliExit.Ok;
            }

            string command = args[0];
            List<string> rest = args.GetRange(1, args.Count - 1);

            if (wantHelp)
            {
                PrintHelp(stdout, command);
                return CliExit.Ok;
            }
            if (!command.StartsWith('-') && rest.Any(a => a is "-h" or "--help"))
            {
                PrintHelp(stdout, command);
                return CliExit.Ok;
            }
            rest = StripCommandOptions(rest, ctx);

            // SnakeBite / MakeBite compatibility proxy
            if (SnakeBiteCompat.LooksLikeSnakeBiteArgs(command))
                return SnakeBiteCompat.Run(ctx, [command, .. rest]);

            return command.ToLowerInvariant() switch
            {
                "help" => PrintHelpAndExit(rest.FirstOrDefault()),
                "version" => PrintVersion(),
                "status" => GameCommands.Status(ctx, rest),
                "setup" => GameCommands.Setup(ctx, rest),
                "takeover" => GameCommands.TakeOver(ctx, rest),
                "restore" => GameCommands.Restore(ctx, rest),
                "list" => ModCommands.List(ctx, rest),
                "folder" => ModCommands.Folder(ctx, rest),
                "add" => ModCommands.Add(ctx, rest),
                "update" => ModCommands.Update(ctx, rest),
                "remove" => ModCommands.Remove(ctx, rest),
                "enable" => ModCommands.SetEnabled(ctx, rest, enabled: true),
                "disable" => ModCommands.SetEnabled(ctx, rest, enabled: false),
                "order" => ModCommands.Order(ctx, rest),
                "conflicts" => ModCommands.Conflicts(ctx, rest),
                "apply" => ModCommands.Apply(ctx, rest),
                "preset" => PresetCommands.Run(ctx, rest),
                "build" => BuildCommand.Run(ctx, rest),
                "delete-file" => ModCommands.DeleteFile(ctx, rest),
                "sb" or "snakebite" => SnakeBiteCompat.Run(ctx, rest),
                "makebite" => SnakeBiteCompat.RunMakeBite(ctx, rest),
                _ => throw new CliUsageException($"Unknown command \"{command}\". Run \"dmm --help\" to see available commands."),
            };
        }
        catch (Exception e)
        {
            int code = ExitCodeFor(e);
            if (ctx.Json)
                ctx.WriteJson(new CliErrorDto(e.Message, code), CliJsonContext.Default.CliErrorDto);
            else
                stderr.WriteLine("Error: " + e.Message);
            return code;
        }
    }

    private int PrintHelpAndExit(string? command)
    {
        PrintHelp(stdout, command);
        return CliExit.Ok;
    }

    private int PrintVersion()
    {
        stdout.WriteLine($"DMM {Log.Version}");
        return CliExit.Ok;
    }

    private static List<string> ParseGlobalOptions(string[] rawArgs, CliContext ctx, out bool wantHelp, out bool wantVersion)
    {
        wantHelp = false;
        wantVersion = false;
        var remaining = new List<string>(rawArgs.Length);
        bool afterDoubleDash = false;

        for (int i = 0; i < rawArgs.Length; i++)
        {
            string arg = rawArgs[i];
            if (afterDoubleDash)
            {
                remaining.Add(arg);
                continue;
            }
            if (arg == "--")
            {
                afterDoubleDash = true;
                continue;
            }
            if (TryParseLockOption(rawArgs, ref i, ctx))
                continue;
            switch (arg)
            {
                case "--game":
                    ctx.GameDir = NextValue(rawArgs, ref i, "--game");
                    break;
                case "--mods":
                    ctx.ModsDir = NextValue(rawArgs, ref i, "--mods");
                    break;
                case "--presets":
                    ctx.PresetsDir = NextValue(rawArgs, ref i, "--presets");
                    break;
                case "--data":
                    ctx.DataDir = NextValue(rawArgs, ref i, "--data");
                    break;
                case "--json":
                    ctx.Json = true;
                    break;
                case "-q" or "--quiet":
                    ctx.Quiet = true;
                    break;
                case "-h" or "--help":
                    wantHelp = true;
                    break;
                case "--version":
                    wantVersion = true;
                    break;
                default:
                    if (arg.StartsWith("--game=", StringComparison.Ordinal))
                        ctx.GameDir = arg["--game=".Length..];
                    else if (arg.StartsWith("--mods=", StringComparison.Ordinal))
                        ctx.ModsDir = arg["--mods=".Length..];
                    else if (arg.StartsWith("--presets=", StringComparison.Ordinal))
                        ctx.PresetsDir = arg["--presets=".Length..];
                    else if (arg.StartsWith("--data=", StringComparison.Ordinal))
                        ctx.DataDir = arg["--data=".Length..];
                    else
                    {
                        // the first word that is not an option is the command; everything after it is the command's own
                        for (int j = i; j < rawArgs.Length; j++)
                            remaining.Add(rawArgs[j]);
                        return remaining;
                    }
                    break;
            }
        }
        return remaining;
    }

    private static bool TryParseLockOption(IReadOnlyList<string> args, ref int index, CliContext ctx)
    {
        string arg = args[index];
        if (arg == "--no-wait")
        {
            ctx.LockTimeout = TimeSpan.Zero;
            return true;
        }
        if (arg != "--wait" && !arg.StartsWith("--wait=", StringComparison.Ordinal))
            return false;

        string value = arg == "--wait" ? NextValue(args, ref index, arg) : arg["--wait=".Length..];
        if (!int.TryParse(value, out int seconds) || seconds < 0)
            throw new CliUsageException("--wait expects a non-negative whole number of seconds.");
        ctx.LockTimeout = TimeSpan.FromSeconds(seconds);
        return true;
    }

    internal static string NextValue(IReadOnlyList<string> args, ref int index, string flag)
    {
        if (index + 1 >= args.Count)
            throw new CliUsageException($"Missing value for {flag}.");
        return args[++index];
    }

    /// <summary>Global options also work after the command, so a command never sees them.</summary>
    internal static List<string> StripCommandOptions(List<string> args, CliContext ctx)
    {
        var kept = new List<string>(args.Count);
        bool afterDoubleDash = false;
        for (int i = 0; i < args.Count; i++)
        {
            string arg = args[i];
            if (afterDoubleDash)
            {
                kept.Add(arg);
                continue;
            }
            if (arg == "--")
            {
                afterDoubleDash = true;
                continue;
            }
            if (TryParseLockOption(args, ref i, ctx))
                continue;
            bool handled = true;
            switch (arg)
            {
                case "--game":
                    ctx.GameDir = NextValue(args, ref i, "--game");
                    break;
                case "--mods":
                    ctx.ModsDir = NextValue(args, ref i, "--mods");
                    break;
                case "--presets":
                    ctx.PresetsDir = NextValue(args, ref i, "--presets");
                    break;
                case "--data":
                    ctx.DataDir = NextValue(args, ref i, "--data");
                    break;
                case "--json":
                    ctx.Json = true;
                    break;
                case "-q" or "--quiet":
                    ctx.Quiet = true;
                    break;
                default:
                    handled = false;
                    break;
            }
            if (handled)
                continue;
            if (arg.StartsWith("--game=", StringComparison.Ordinal))
                ctx.GameDir = arg["--game=".Length..];
            else if (arg.StartsWith("--mods=", StringComparison.Ordinal))
                ctx.ModsDir = arg["--mods=".Length..];
            else if (arg.StartsWith("--presets=", StringComparison.Ordinal))
                ctx.PresetsDir = arg["--presets=".Length..];
            else if (arg.StartsWith("--data=", StringComparison.Ordinal))
                ctx.DataDir = arg["--data=".Length..];
            else
                kept.Add(arg);
        }
        return kept;
    }

    private static int ExitCodeFor(Exception e) => e switch
    {
        CliUsageException => CliExit.Error,
        ExternalChangeException => CliExit.InvalidState,
        KeyNotFoundException or FileNotFoundException or DirectoryNotFoundException => CliExit.NotFound,
        GameLockedException => CliExit.Locked,
        InvalidOperationException op when op.Message.Contains("mgsvtpp.exe", StringComparison.OrdinalIgnoreCase) => CliExit.Locked,
        InvalidOperationException => CliExit.InvalidState,
        _ => CliExit.Error,
    };

    internal static void PrintHelp(TextWriter w, string? command = null)
    {
        if (!string.IsNullOrEmpty(command))
        {
            string? detail = command.ToLowerInvariant() switch
            {
                "status" => "Usage: dmm status [--game <dir>] [--json]\nShow the game files state, mod counts, and pending changes.",
                "setup" => "Usage: dmm setup [--keep-copies | --no-copies]\nPrepare retail MGSV files for modding (same layout as SnakeBite).",
                "takeover" => "Usage: dmm takeover\nTake over an existing SnakeBite install and clean SnakeBite mods out.",
                "restore" => "Usage: dmm restore [--finish | --cancel | --over-broken]\nRestore game files to retail (uses *.original copies when valid, or prepares for Steam verify).",
                "list" => "Usage: dmm list [--enabled | --disabled] [--search <query>] [--json]\nList mods in the load order.",
                "folder" => "Usage: dmm folder [--installed | --uninstalled] [--search <query>] [--json]\nList .mgsv and .zip mods in the Mods folder.",
                "add" => "Usage: dmm add <file-or-dir...> [--apply] [--above | --below]\nAdd mods to the load order; optionally resolve clashes (--above/--below) and apply.",
                "update" => "Usage: dmm update [<name-or-id...> | --all] [--from <file-or-dir>...] [--check] [--above | --below] [--apply]\nCheck for or install newer versions of installed mods from the Mods folder or local files/folders.",
                "remove" => "Usage: dmm remove (<name-or-id...> | --all) [--apply]\nRemove mods from the load order.",
                "enable" => "Usage: dmm enable (<name-or-id...> | --all) [--apply]\nEnable mods in the load order.",
                "disable" => "Usage: dmm disable (<name-or-id...> | --all) [--apply]\nDisable mods in the load order.",
                "order" => "Usage: dmm order <name-or-id> (--to <pos> | --above <other> | --below <other>) [--apply]\nChange a mod's position in the load order (1 = top, lower mods win clashes).",
                "conflicts" => "Usage: dmm conflicts [--all] [--mod <name-or-id>] [--json]\nShow shared files and which mod wins each file (--all includes disabled mods).",
                "apply" => "Usage: dmm apply [--force] [--reapply <name-or-id>]\nApply the current load order to the game files.",
                "preset" => "Usage: dmm preset <list | save <name> | load <name-or-file> [--use-other-versions] [--apply] | delete <name>>\nManage saved load order presets.",
                "build" => "Usage: dmm build <mod-folder> [-o <output.mgsv>] [--name <n>] [--version <v>] [--author <a>] [--website <w>] [--game-version <gv>] [--description <d>]\nBuild a .mgsv package from a mod folder (the archive is written next to the folder by default).",
                "delete-file" => "Usage: dmm delete-file <file...>\nDelete a .mgsv or .zip from the Mods folder (refuses files a mod in the load order reads from).",
                "sb" or "snakebite" => "Usage: dmm sb [-i <path...>] [-u <mod-name...>] [-c] [-d] [-s] [-x] [-completeuninstall]\nSnakeBite-compatible CLI proxy.",
                "makebite" => "Usage: dmm makebite <mod-folder> [-o <output.mgsv>]\nMakeBite-compatible package builder (outputs <mod-folder>\\mod.mgsv by default).",
                _ => null,
            };
            if (detail != null)
            {
                w.WriteLine(detail);
                return;
            }
        }

        w.WriteLine($"""
            DMM {Log.Version} - Diamond Mod Manager CLI

            Usage:
              dmm <command> [options]

            Game commands:
              status                                Show game status and pending changes
              setup [--keep-copies | --no-copies]   Prepare retail game files for mods
              takeover                              Take over a SnakeBite install
              restore [--finish | --cancel]         Restore game files to retail

            Mod commands:
              list [--enabled | --disabled]         List mods in the load order
              folder [--installed | --uninstalled]  List mods in the Mods folder
              add <path...> [--apply]               Add .mgsv/.zip or folders to load order
              update [<mod...> | --all] [--check]   Update installed mods from local files
              remove (<mod...> | --all) [--apply]   Remove mods from the load order
              enable (<mod...> | --all) [--apply]   Enable mods in the load order
              disable (<mod...> | --all) [--apply]  Disable mods in the load order
              order <mod> (--to <n> | --above <m> | --below <m>) [--apply]
              conflicts [--all] [--mod <mod>]       Show file conflicts between mods
              apply [--force] [--reapply <mod>]     Apply the load order to the game

            Preset & build commands:
              preset <list|save|load|delete> ...    Manage load order presets
              build <folder> [-o <out.mgsv>] ...    Build a .mgsv package
              delete-file <file...>                 Delete a mod file from the Mods folder

            Compatibility proxy:
              sb / -i / -u / -completeuninstall     SnakeBite-compatible arguments
              makebite <folder>                     MakeBite-compatible builder

            Global options:
              --game <dir>       Path to MGS_TPP game folder
              --mods <dir>       Path to Mods folder
              --presets <dir>    Path to Presets folder
              --wait <seconds>   Wait for the game lock (default 5 seconds)
              --no-wait          Exit with code 2 immediately if the game lock is busy
              --json             Output structured JSON
              -q, --quiet        Suppress progress and informational output
              -h, --help         Show help (use "dmm <command> --help" for details)
              --version          Show version
            """);
    }
}
