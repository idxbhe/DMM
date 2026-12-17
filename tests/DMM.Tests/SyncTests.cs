using System.Diagnostics;
using System.Text.Json;
using DMM.Cli;
using DMM.Core.Engine;
using DMM.Core.Game;

namespace DMM.Tests;

public static class SyncTests
{
    private const string Shared = "/Assets/tpp/script/shared.lua";

    private static Process StartCli(TestGame game, params string[] args)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = game.Root,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            ArgumentList =
            {
                typeof(CliApp).Assembly.Location,
                "--game", game.GameDir, "--mods", game.ModsDir,
                "--presets", Path.Combine(game.Root, "presets"), "--data", game.DataDir
            }
        };
        foreach (string arg in args)
            start.ArgumentList.Add(arg);
        return Process.Start(start) ?? throw new InvalidOperationException("Could not start the CLI");
    }

    private static string FinishCli(Process cli, int expected, int timeoutMs = 30000)
    {
        Task<string> output = cli.StandardOutput.ReadToEndAsync();
        Task<string> error = cli.StandardError.ReadToEndAsync();
        if (!cli.WaitForExit(timeoutMs))
        {
            cli.Kill(entireProcessTree: true);
            cli.WaitForExit();
            throw new TimeoutException($"CLI did not exit within {timeoutMs} ms");
        }
        string stdout = output.GetAwaiter().GetResult();
        string stderr = error.GetAwaiter().GetResult();
        Assert.Equal(expected, cli.ExitCode, $"{string.Join(' ', cli.StartInfo.ArgumentList)}\n{stdout}\n{stderr}");
        return stdout;
    }

    private static void Run(TestGame game, params string[] args)
    {
        using Process cli = StartCli(game, args);
        FinishCli(cli, CliExit.Ok);
    }

    [Test]
    public static void IdleGuiRefreshesAfterCliSetupAddUpdateRemoveAndRestore()
    {
        using var game = new TestGame();
        using var gui = DmmManager.OpenGui(game.GameDir, game.DataDir);
        gui.SetModsFolder(game.ModsDir);
        Assert.True(!gui.Synchronize(), "unchanged retail game");
        Run(game, "--no-wait", "setup", "--keep-copies");
        Assert.True(gui.Synchronize(), "setup created state");
        Assert.Equal(GameFilesState.Managed, gui.Status().State, "setup visible");

        string first = game.Mgsv("a1.mgsv", "Mod A", "1.0", [(Shared, "A1"u8.ToArray())]);
        Run(game, "add", first, "--apply");
        Assert.True(gui.Synchronize(), "addition visible");
        string id = gui.State!.Mods.Single().Id;
        Assert.Equal("1.0", gui.Mod(id)!.Metadata.Version, "initial cached version");
        Assert.True(!gui.HasPendingChanges, "initial version applied");

        string second = game.Mgsv("a2.mgsv", "Mod A", "2.0", [(Shared, "A2"u8.ToArray())]);
        File.SetLastWriteTimeUtc(second, File.GetLastWriteTimeUtc(first).AddMinutes(1));
        Run(game, "update", "Mod A");
        Assert.True(gui.Synchronize(), "replacement visible");
        Assert.Equal("2.0", gui.State!.Mods.Single().Version, "updated load order");
        Assert.Equal("2.0", gui.Mod(id)!.Metadata.Version, "cached metadata invalidated for same id");
        Assert.True(gui.HasPendingChanges, "updated package differs from applied version");
        Run(game, "apply");
        Assert.True(gui.Synchronize(), "apply visible");
        Assert.True(!gui.HasPendingChanges, "new package applied");
        Assert.Bytes("A2"u8, game.Content(game.Layout.ZeroPath, Shared), "updated package in archive");

        Run(game, "remove", "Mod A", "--apply");
        Assert.True(gui.Synchronize(), "removal visible");
        Assert.Equal(0, gui.State!.Mods.Count, "load order cleared");
        Assert.True(gui.Mod(id) == null, "removed mod no longer cached");
        Run(game, "restore");
        Assert.True(gui.Synchronize(), "state deletion visible");
        Assert.True(gui.State == null, "restore cleared state");
        Assert.Equal(GameFilesState.Retail, gui.Status().State, "retail files restored");
        Assert.True(!gui.Synchronize(), "restore reported only once");
    }

    [Test]
    public static void GuiSeesCliOrderEnabledFlagsAndAppliedWinner()
    {
        using var game = new TestGame();
        string a = game.Mgsv("a.mgsv", "Mod A", "1.0", [(Shared, "A"u8.ToArray())]);
        string b = game.Mgsv("b.mgsv", "Mod B", "1.0", [(Shared, "B"u8.ToArray())]);
        using var gui = DmmManager.OpenGui(game.GameDir, game.DataDir);
        using (gui.BeginOperation("setup"))
        {
            gui.Setup(keepRetailCopies: true);
            gui.AddMods([a, b]);
            gui.Apply();
        }
        Assert.True(!gui.Synchronize(), "GUI writes are already current");
        Run(game, "order", "Mod A", "--below", "Mod B", "--apply");
        Assert.True(gui.Synchronize(), "new order visible");
        Assert.Equal("Mod A", gui.State!.Mods.Last().Name, "A moved below B");
        Assert.Bytes("A"u8, game.Content(game.Layout.ZeroPath, Shared), "A wins after reorder");
        Run(game, "disable", "Mod A");
        Assert.True(gui.Synchronize(), "disable visible");
        Assert.True(!gui.State!.Mods.Last().Enabled && gui.HasPendingChanges, "disable pending");
        Run(game, "apply");
        Assert.True(gui.Synchronize(), "apply visible");
        Assert.True(!gui.HasPendingChanges, "disable applied");
        Assert.Bytes("B"u8, game.Content(game.Layout.ZeroPath, Shared), "B wins with A off");
        Run(game, "enable", "Mod A", "--apply");
        Assert.True(gui.Synchronize(), "enable visible");
        Assert.True(gui.State!.Mods.Last().Enabled && !gui.HasPendingChanges, "enable applied");
        Assert.Bytes("A"u8, game.Content(game.Layout.ZeroPath, Shared), "A wins again");
    }

    [Test]
    public static void StaleGuiAbortsBeforeWritingAndCanRetryWithFreshState()
    {
        using var game = new TestGame();
        using var gui = DmmManager.OpenGui(game.GameDir, game.DataDir);
        using (gui.BeginOperation("setup"))
            gui.Setup(keepRetailCopies: true);
        string mod = game.Mgsv("a.mgsv", "Mod A", "1.0", [(Shared, "A"u8.ToArray())]);
        Run(game, "add", mod);
        Assert.Throws<StateChangedException>(() =>
        {
            using var operation = gui.BeginOperation("disable all");
            gui.SetAllEnabled(false);
        }, "stale action rejected");
        Assert.True(gui.State!.Mods.Single().Enabled, "abort refreshed the GUI without disabling the new mod");
        using (var reader = DmmManager.Open(game.GameDir, game.DataDir))
            Assert.True(reader.State!.Mods.Single().Enabled, "operation lock released and CLI change intact on disk");
        using (gui.BeginOperation("disable all"))
            gui.SetAllEnabled(false);
        Assert.True(!gui.Synchronize(), "retry did not invalidate its own state");
        using var reopened = DmmManager.Open(game.GameDir, game.DataDir);
        Assert.True(!reopened.State!.Mods.Single().Enabled, "retry persisted");
    }

    [Test]
    public static void GuiRecoversInterruptedJournalOnlyAfterTakingTheOperationLock()
    {
        using var game = new TestGame();
        string mod = game.Mgsv("a.mgsv", "Mod A", "1.0", [(Shared, "A"u8.ToArray())]);
        using var gui = DmmManager.OpenGui(game.GameDir, game.DataDir);
        using (gui.BeginOperation("setup"))
        {
            gui.Setup(keepRetailCopies: true);
            gui.AddMods([mod]);
        }
        using (var writer = DmmManager.Open(game.GameDir, game.DataDir))
        {
            var next = writer.State!;
            next.Mods.Single().Enabled = false;
            var journal = new Journal(game.Layout, "disable mod");
            journal.CommitState(next);
            var pending = new JournalData { Description = "disable mod", Ops = [.. journal.Ops] };
            File.WriteAllText(game.Layout.JournalFile, JsonSerializer.Serialize(pending, JournalJsonContext.Default.JournalData));
            Assert.Throws<GameLockedException>(() => gui.Synchronize(), "refresh cannot recover another writer's journal");
            Assert.True(File.Exists(game.Layout.JournalFile), "journal untouched while writer is active");
        }
        Assert.True(gui.Synchronize(), "recovery reported as a change");
        Assert.True(!gui.State!.Mods.Single().Enabled, "GUI loaded state committed by recovery");
        Assert.True(!File.Exists(game.Layout.JournalFile), "journal consumed");
        Assert.True(!gui.Synchronize(), "journal recovered once");
    }

    [Test]
    public static void GuiLockIsExclusiveAndOperationLocksArePerGame()
    {
        using var game = new TestGame();
        using var other = new TestGame();
        using (var gui = DmmManager.OpenGui(game.GameDir, game.DataDir))
        {
            Assert.True(File.Exists(game.Layout.GuiLockFile), "idle GUI holds gui.lock");
            Assert.True(!File.Exists(game.Layout.LockFile), "idle GUI released dmod.lock");
            Assert.Throws<GameLockedException>(() => DmmManager.OpenGui(game.GameDir, game.DataDir).Dispose(), "second GUI rejected even when idle");
            using (var exclusive = DmmManager.Open(game.GameDir, game.DataDir))
            {
                Assert.Throws<GameLockedException>(() => gui.BeginOperation("setup").Dispose(), "GUI respects lifetime lock");
            }
            using (gui.BeginOperation("setup"))
            {
                Assert.True(File.Exists(game.Layout.LockFile), "GUI operation holds dmod.lock");
                Assert.Throws<GameLockedException>(() => DmmManager.Open(game.GameDir, game.DataDir).Dispose(), "GUI operation excludes other managers");
                Run(other, "status", "--no-wait");
            }
            Run(game, "status", "--no-wait");
        }
        Assert.True(!File.Exists(game.Layout.GuiLockFile), "gui.lock removed on close");
        using var replacement = DmmManager.OpenGui(game.GameDir, game.DataDir);
        Assert.True(!replacement.Synchronize(), "GUI lock released on close");
    }

    [Test]
    public static void NoWaitBeforeOrAfterCommandReturnsBusyWithoutWriting()
    {
        using var game = new TestGame();
        using var gui = DmmManager.OpenGui(game.GameDir, game.DataDir);
        using (gui.BeginOperation("busy"))
        {
            using var before = StartCli(game, "--no-wait", "setup");
            FinishCli(before, 2, 4000);
            using var after = StartCli(game, "setup", "--no-wait", "--json");
            using var error = JsonDocument.Parse(FinishCli(after, 2, 4000));
            Assert.Equal(2, error.RootElement.GetProperty("code").GetInt32(), "busy JSON code");
        }
        Assert.True(!gui.Synchronize() && gui.State == null, "blocked setup left retail state unchanged");
    }

    [Test]
    public static void WaitSucceedsAfterGuiOperationEnds()
    {
        using var game = new TestGame();
        using var gui = DmmManager.OpenGui(game.GameDir, game.DataDir);
        Process waiting;
        bool exitedEarly;
        using (gui.BeginOperation("busy"))
        {
            waiting = StartCli(game, "--wait", "10", "setup", "--keep-copies");
            exitedEarly = waiting.WaitForExit(500);
        }
        using (waiting)
            FinishCli(waiting, CliExit.Ok);
        Assert.True(!exitedEarly, "CLI must wait for the GUI to release the operation lock");
        Assert.True(gui.Synchronize(), "waiting CLI saved its changes");
        Assert.Equal(GameFilesState.Managed, gui.Status().State, "waiting setup completed");
    }

    [Test]
    public static void WaitTimesOutWhileGuiOperationIsHeld()
    {
        using var game = new TestGame();
        using var gui = DmmManager.OpenGui(game.GameDir, game.DataDir);
        using var operation = gui.BeginOperation("busy");
        var elapsed = Stopwatch.StartNew();
        using var cli = StartCli(game, "status", "--wait", "1");
        FinishCli(cli, 2, 4000);
        Assert.True(elapsed.ElapsedMilliseconds >= 900, "one-second wait must not return immediately");
    }
}
