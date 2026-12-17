// Game lifecycle commands: status, setup, takeover, restore
using DMM.Core.Engine;
using DMM.Core.Game;

namespace DMM.Cli;

internal static class GameCommands
{
    public static int Status(CliContext ctx, List<string> args)
    {
        if (args.Count > 0)
            throw new CliUsageException($"Unexpected argument \"{args[0]}\" for status.");

        using DmmManager manager = ctx.OpenManager("status");
        GameStatus status = manager.Status();
        int total = manager.State?.Mods.Count ?? 0;
        int enabled = manager.State?.Mods.Count(m => m.Enabled) ?? 0;
        bool awaiting = manager.State?.AwaitingSteamVerify == true;
        List<DamagedModDto> damaged = manager.DamagedLibraryCopies().Select(m => new DamagedModDto(m.Id, m.Name, m.Version)).ToList();

        if (ctx.Json)
        {
            ctx.WriteJson(new StatusDto(
                manager.Layout.GameDir,
                status.State.ToString(),
                status.Detail,
                status.GameVersion.ToString(),
                manager.Layout.IsSteamInstall,
                status.SnakeBiteInstalled,
                status.SnakeBiteMods,
                manager.HasPendingChanges,
                awaiting,
                total,
                enabled,
                ctx.ResolvedModsDir,
                ctx.ResolvedPresetsDir,
                damaged), CliJsonContext.Default.StatusDto);
            return CliExit.Ok;
        }

        ctx.Out.WriteLine($"Game folder : {manager.Layout.GameDir} ({status.GameVersion})");
        ctx.Out.WriteLine($"State       : {status.State}");
        if (!string.IsNullOrWhiteSpace(status.Detail))
            ctx.Out.WriteLine($"Detail      : {status.Detail}");
        if (status.SnakeBiteInstalled)
            ctx.Out.WriteLine($"SnakeBite   : install found with {status.SnakeBiteMods} mod(s) (dmm takeover takes them over)");
        ctx.Out.WriteLine($"Mods        : {enabled}/{total} enabled{(manager.HasPendingChanges ? " (changes not applied)" : "")}");
        foreach (DamagedModDto mod in damaged)
            ctx.Err.WriteLine($"Warning: {mod.Name} {mod.Version} is broken in DMM's library; add its .mgsv again from \"dmm add\"");
        if (awaiting)
            ctx.Out.WriteLine("Pending     : waiting for Steam verify, then \"dmm restore --finish\"");
        ctx.Out.WriteLine($"Mods folder : {ctx.ResolvedModsDir}");
        return CliExit.Ok;
    }

    public static int Setup(CliContext ctx, List<string> args)
    {
        bool? keepCopies = null;
        foreach (string arg in args)
        {
            switch (arg)
            {
                case "--keep-copies":
                    if (keepCopies == false)
                        throw new CliUsageException("Use either --keep-copies or --no-copies, not both.");
                    keepCopies = true;
                    break;
                case "--no-copies":
                    if (keepCopies == true)
                        throw new CliUsageException("Use either --keep-copies or --no-copies, not both.");
                    keepCopies = false;
                    break;
                default:
                    throw new CliUsageException($"Unknown option \"{arg}\" for setup.");
            }
        }

        using DmmManager manager = ctx.OpenManager("setup");
        ctx.Info("Setting up game files...");
        manager.Setup(keepCopies ?? true);
        string msg = "Game files prepared for mods.";
        if (ctx.Json)
            ctx.WriteJson(new ActionResultDto("setup", true, msg), CliJsonContext.Default.ActionResultDto);
        else
            ctx.Info(msg);
        return CliExit.Ok;
    }

    public static int TakeOver(CliContext ctx, List<string> args)
    {
        if (args.Count > 0)
            throw new CliUsageException($"Unexpected argument \"{args[0]}\" for takeover.");

        using DmmManager manager = ctx.OpenManager("takeover");
        ctx.Info("Taking over SnakeBite install...");
        ApplyResult result = manager.TakeOverSnakeBite();
        ApplyDto applyDto = ModCommands.ToApplyDto(result);
        string msg = $"Took over SnakeBite install in {result.Milliseconds} ms.";
        if (ctx.Json)
            ctx.WriteJson(new ActionResultDto("takeover", true, msg, applyDto), CliJsonContext.Default.ActionResultDto);
        else
            ctx.Info(msg);
        return CliExit.Ok;
    }

    public static int Restore(CliContext ctx, List<string> args)
    {
        bool finish = false, cancel = false, overBroken = false;
        foreach (string arg in args)
        {
            switch (arg)
            {
                case "--finish":
                    finish = true;
                    break;
                case "--cancel":
                    cancel = true;
                    break;
                case "--over-broken":
                    overBroken = true;
                    break;
                default:
                    throw new CliUsageException($"Unknown option \"{arg}\" for restore.");
            }
        }
        int modes = (finish ? 1 : 0) + (cancel ? 1 : 0) + (overBroken ? 1 : 0);
        if (modes > 1)
            throw new CliUsageException("Use only one of --finish, --cancel, or --over-broken.");

        using DmmManager manager = ctx.OpenManager(finish ? "restore --finish" : cancel ? "restore --cancel"
            : overBroken ? "restore --over-broken" : "restore");
        string message;
        if (finish)
        {
            message = manager.FinishRestoreRetail();
        }
        else if (cancel)
        {
            manager.CancelRestoreRetail();
            message = "Restore cancelled. Load order kept.";
        }
        else if (overBroken)
        {
            manager.RestoreRetailCopiesOverBroken();
            message = "Game restored to retail from saved retail copies.";
        }
        else
        {
            bool done = manager.BeginRestoreRetail();
            message = done
                ? "Game restored to retail."
                : $"Mods removed. {manager.Layout.RetailFilesHint}, then run \"dmm restore --finish\".";
        }

        if (ctx.Json)
            ctx.WriteJson(new ActionResultDto("restore", true, message), CliJsonContext.Default.ActionResultDto);
        else
            ctx.Info(message);
        return CliExit.Ok;
    }
}
