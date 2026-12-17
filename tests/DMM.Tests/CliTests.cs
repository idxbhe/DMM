// CLI commands, JSON output, presets, builder and SnakeBite compatibility proxy
using System.Text.Json;
using DMM.Cli;
using DMM.Core.Engine;
using DMM.Core.Game;

namespace DMM.Tests;

public static class CliTests
{
    private static (int Code, string Out, string Err) Run(TestGame game, params string[] args)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var app = new CliApp(stdout, stderr, game.DataDir);
        int code = app.Run(["--game", game.GameDir, "--mods", game.ModsDir, "--presets", Path.Combine(game.Root, "presets"), .. args]);
        return (code, stdout.ToString(), stderr.ToString());
    }

    [Test]
    public static void SetupAddOrderToggleConflictsApplyAndRestore()
    {
        using var game = new TestGame();
        string a = game.Mgsv("a.mgsv", "Mod A", "1.0", [("/Assets/tpp/script/shared.lua", "A"u8.ToArray())]);
        string b = game.Mgsv("b.mgsv", "Mod B", "2.0", [("/Assets/tpp/script/shared.lua", "B"u8.ToArray())]);

        var statusBefore = Run(game, "status", "--json");
        Assert.Equal(CliExit.Ok, statusBefore.Code, statusBefore.Err);
        using (JsonDocument doc = JsonDocument.Parse(statusBefore.Out))
            Assert.Equal("Retail", doc.RootElement.GetProperty("state").GetString(), "retail status");

        Assert.Equal(CliExit.Ok, Run(game, "setup", "--keep-copies").Code, "setup");
        Assert.Equal(CliExit.Ok, Run(game, "add", a, b, "--apply").Code, "add both and apply");
        Assert.Bytes("B"u8, game.Content(game.Layout.ZeroPath, "/Assets/tpp/script/shared.lua"), "B wins initially");

        // conflicts json
        var conflicts = Run(game, "conflicts", "--json");
        Assert.Equal(CliExit.Ok, conflicts.Code, conflicts.Err);
        using (JsonDocument doc = JsonDocument.Parse(conflicts.Out))
        {
            Assert.Equal(1, doc.RootElement.GetArrayLength(), "one conflict");
            Assert.Equal("Mod B", doc.RootElement[0].GetProperty("winner").GetString(), "B wins conflict");
        }

        // reorder Mod A below Mod B so Mod A wins
        Assert.Equal(CliExit.Ok, Run(game, "order", "Mod A", "--below", "Mod B", "--apply").Code, "reorder");
        Assert.Bytes("A"u8, game.Content(game.Layout.ZeroPath, "/Assets/tpp/script/shared.lua"), "A wins after reorder");

        // disable Mod A, verify list filters and B wins again
        Assert.Equal(CliExit.Ok, Run(game, "disable", "Mod A", "--apply").Code, "disable A");
        Assert.Bytes("B"u8, game.Content(game.Layout.ZeroPath, "/Assets/tpp/script/shared.lua"), "B wins when A off");

        var disabledList = Run(game, "list", "--disabled", "--json");
        Assert.Equal(CliExit.Ok, disabledList.Code, disabledList.Err);
        using (JsonDocument doc = JsonDocument.Parse(disabledList.Out))
        {
            Assert.Equal(1, doc.RootElement.GetArrayLength(), "1 disabled mod");
            Assert.Equal("Mod A", doc.RootElement[0].GetProperty("name").GetString(), "disabled mod is A");
        }

        // folder filter: installed vs uninstalled
        string c = game.Mgsv("c.mgsv", "Mod C", "1.0", [("/Assets/tpp/script/only_c.lua", "C"u8.ToArray())]);
        Assert.True(File.Exists(c), "c created");
        var uninstalled = Run(game, "folder", "--uninstalled", "--json");
        Assert.Equal(CliExit.Ok, uninstalled.Code, uninstalled.Err);
        using (JsonDocument doc = JsonDocument.Parse(uninstalled.Out))
        {
            JsonElement mods = doc.RootElement.GetProperty("mods");
            Assert.Equal(1, mods.GetArrayLength(), "1 uninstalled mod");
            Assert.Equal("Mod C", mods[0].GetProperty("name").GetString(), "uninstalled is Mod C");
        }

        // remove Mod B and restore to retail
        Assert.Equal(CliExit.Ok, Run(game, "remove", "Mod B", "--apply").Code, "remove B");
        Assert.Equal(CliExit.Ok, Run(game, "restore").Code, "restore");
        using (JsonDocument doc = JsonDocument.Parse(Run(game, "status", "--json").Out))
            Assert.Equal("Retail", doc.RootElement.GetProperty("state").GetString(), "back to retail");
    }

    [Test]
    public static void PresetsAndBuildCommands()
    {
        using var game = new TestGame();
        Assert.Equal(CliExit.Ok, Run(game, "setup", "--no-copies").Code, "setup");

        string modFolder = Path.Combine(game.Root, "my_mod");
        Directory.CreateDirectory(Path.Combine(modFolder, "Assets", "tpp", "script"));
        File.WriteAllText(Path.Combine(modFolder, "Assets", "tpp", "script", "built.lua"), "-- built");
        string builtPath = Path.Combine(game.ModsDir, "built.mgsv");

        var built = Run(game, "build", modFolder, "-o", builtPath, "--name", "Built Mod", "--version", "1.2", "--json");
        Assert.Equal(CliExit.Ok, built.Code, built.Err);
        Assert.True(File.Exists(builtPath), "built package exists");

        Assert.Equal(CliExit.Ok, Run(game, "add", builtPath, "--apply").Code, "add built mod");
        Assert.Equal(CliExit.Ok, Run(game, "preset", "save", "Main").Code, "save preset");
        Assert.Equal(CliExit.Ok, Run(game, "disable", "--all", "--apply").Code, "disable all");
        Assert.True(!game.Has(game.Layout.ZeroPath, "/Assets/tpp/script/built.lua"), "disabled mod not in 00.dat");

        Assert.Equal(CliExit.Ok, Run(game, "preset", "load", "Main", "--apply").Code, "load preset");
        Assert.True(game.Has(game.Layout.ZeroPath, "/Assets/tpp/script/built.lua"), "preset restored mod in 00.dat");
        Assert.Equal(CliExit.Ok, Run(game, "preset", "delete", "Main").Code, "delete preset");
    }

    [Test]
    public static void SnakeBiteAndMakeBiteCompatProxy()
    {
        using var game = new TestGame();
        Assert.Equal(CliExit.Ok, Run(game, "setup", "--keep-copies").Code, "setup");

        string modFolder = Path.Combine(game.Root, "mb_mod");
        Directory.CreateDirectory(Path.Combine(modFolder, "Assets", "tpp", "script"));
        File.WriteAllText(Path.Combine(modFolder, "Assets", "tpp", "script", "mb.lua"), "-- mb");

        var mb = Run(game, "makebite", modFolder);
        Assert.Equal(CliExit.Ok, mb.Code, mb.Err);
        string mgsv = Path.Combine(modFolder, "mod.mgsv");
        Assert.True(File.Exists(mgsv), "makebite creates mod.mgsv in source folder");

        // SnakeBite -i -c -d -x installs and applies in one step
        var install = Run(game, "-i", mgsv, "-c", "-d", "-x");
        Assert.Equal(CliExit.Ok, install.Code, install.Err);
        Assert.True(game.Has(game.Layout.ZeroPath, "/Assets/tpp/script/mb.lua"), "installed via SnakeBite flags");

        // SnakeBite -u uninstalls by mod name (folder name fallback)
        var uninstall = Run(game, "-u", "mb_mod", "-x");
        Assert.Equal(CliExit.Ok, uninstall.Code, uninstall.Err);
        Assert.True(!game.Has(game.Layout.ZeroPath, "/Assets/tpp/script/mb.lua"), "uninstalled via SnakeBite flags");

        // SnakeBite -completeuninstall restores to retail
        var restore = Run(game, "-completeuninstall");
        Assert.Equal(CliExit.Ok, restore.Code, restore.Err);
        using (JsonDocument doc = JsonDocument.Parse(Run(game, "status", "--json").Out))
            Assert.Equal("Retail", doc.RootElement.GetProperty("state").GetString(), "restored via -completeuninstall");
    }

    [Test]
    public static void AddFromOutsideCopiesIntoTheModsFolderAndDeleteFileWorks()
    {
        using var game = new TestGame();
        Assert.Equal(CliExit.Ok, Run(game, "setup", "--keep-copies").Code, "setup");
        string outside = Path.Combine(game.Root, "downloads", "far.mgsv");
        Directory.CreateDirectory(Path.GetDirectoryName(outside)!);
        string inMods = game.Mgsv("far.mgsv", "Far Mod", "1.0", [("/Assets/tpp/script/far.lua", "F"u8.ToArray())]);
        File.Copy(inMods, outside);
        File.Delete(inMods);

        var (code, _, err) = Run(game, "add", outside, "--apply");
        Assert.Equal(CliExit.Ok, code, err);
        string copied = Path.Combine(game.ModsDir, "far.mgsv");
        Assert.True(File.Exists(copied), "add copies the file into the Mods folder");
        Assert.True(game.Has(game.Layout.ZeroPath, "/Assets/tpp/script/far.lua"), "added and applied");

        var (deleteUsed, _, deleteErr) = Run(game, "delete-file", copied);
        Assert.True(deleteUsed != CliExit.Ok, $"a mod in the load order is not deleted: {deleteErr}");
        Assert.True(deleteErr.Contains("remove"), "message points at dmm remove");

        var (removed, _, removeErr) = Run(game, "remove", "Far Mod", "--apply");
        Assert.Equal(CliExit.Ok, removed, removeErr);
        var (deleted, _, _) = Run(game, "delete-file", copied);
        Assert.Equal(CliExit.Ok, deleted, "file in the Mods folder deleted after removing the mod");
        Assert.True(!File.Exists(copied), "file gone");

        var (outsideFolder, _, outsideErr) = Run(game, "delete-file", outside);
        Assert.True(outsideFolder != CliExit.Ok, $"outside the Mods folder refused: {outsideErr}");

        // an unpacked mod folder is not a source; the error says how to pack it
        string unpacked = Path.Combine(game.Root, "unpacked");
        Directory.CreateDirectory(unpacked);
        File.WriteAllText(Path.Combine(unpacked, "metadata.xml"), "<ModEntry Name=\"x\"/>");
        var (unpackedCode, _, unpackedErr) = Run(game, "add", unpacked);
        Assert.True(unpackedCode != CliExit.Ok, unpackedErr);
        Assert.True(unpackedErr.Contains("dmm build"), "hint to build first");

        // remove --all clears the load order, even with several mods present
        string other = game.Mgsv("other.mgsv", "Other Mod", "1.0", [("/Assets/tpp/script/other.lua", "O"u8.ToArray())]);
        Assert.Equal(CliExit.Ok, Run(game, "add", outside, other, "--apply").Code, "add two");
        var (removedAll, outAll, _) = Run(game, "remove", "--all");
        Assert.Equal(CliExit.Ok, removedAll, outAll);
        Assert.True(outAll.Contains("Removed 2 mod(s)"), "all mods removed");
        using (JsonDocument doc = JsonDocument.Parse(Run(game, "list", "--json").Out))
            Assert.Equal(0, doc.RootElement.GetArrayLength(), "nothing left in the load order");
    }

    [Test]
    public static void BuildWritesThePackageNextToTheFolder()
    {
        using var game = new TestGame();
        string modFolder = Path.Combine(game.Root, "far_mod");
        Directory.CreateDirectory(Path.Combine(modFolder, "Assets", "tpp", "script"));
        File.WriteAllText(Path.Combine(modFolder, "metadata.xml"),
            "<?xml version=\"1.0\" encoding=\"utf-8\"?><ModEntry Name=\"Named Mod\" Version=\"2.0\"/>");
        File.WriteAllText(Path.Combine(modFolder, "Assets", "tpp", "script", "named.lua"), "-- named");

        var (code, _, err) = Run(game, "build", modFolder);
        Assert.Equal(CliExit.Ok, code, err);
        string expected = Path.Combine(game.Root, "Named Mod.mgsv");
        Assert.True(File.Exists(expected), "package written next to the folder, not inside it");
        Assert.True(!File.Exists(Path.Combine(modFolder, "mod.mgsv")), "nothing packed inside the source folder");

        string made = Run(game, "makebite", modFolder).Out;
        Assert.True(made.Contains(Path.Combine(modFolder, "mod.mgsv")), "makebite keeps writing mod.mgsv in the folder");

        // SnakeBite-style unknown flags are refused instead of read as file names
        var (unknown, _, unknownErr) = Run(game, "sb", "-z", "not-a-mod.mgsv");
        Assert.True(unknown != CliExit.Ok, unknownErr);
        Assert.True(unknownErr.Contains("Unknown SnakeBite option"), "unknown flag rejected");

        // trailing separator on folder still resolves the folder name
        string noMetaFolder = Path.Combine(game.Root, "trailing_mod");
        Directory.CreateDirectory(Path.Combine(noMetaFolder, "Assets", "tpp", "script"));
        File.WriteAllText(Path.Combine(noMetaFolder, "Assets", "tpp", "script", "t.lua"), "-- t");
        var trailingBuild = Run(game, "build", noMetaFolder + Path.DirectorySeparatorChar, "--json");
        Assert.Equal(CliExit.Ok, trailingBuild.Code, trailingBuild.Err);
        using (JsonDocument doc = JsonDocument.Parse(trailingBuild.Out))
            Assert.Equal("trailing_mod", doc.RootElement.GetProperty("name").GetString(), "trailing slash keeps folder name");
    }

    [Test]
    public static void EdgeCasesAndGuardRails()
    {
        using var game = new TestGame();
        string outsideDir = Path.Combine(game.Root, "incoming");
        Directory.CreateDirectory(outsideDir);
        string tmp = game.Mgsv("ext.mgsv", "Ext Mod", "1.0", [("/Assets/tpp/script/ext.lua", "E"u8.ToArray())]);
        string extPath = Path.Combine(outsideDir, "ext.mgsv");
        File.Move(tmp, extPath);

        // add before setup fails without copying into Mods folder
        Assert.Equal(CliExit.InvalidState, Run(game, "add", extPath).Code, "add before setup -> InvalidState");
        Assert.True(!File.Exists(Path.Combine(game.ModsDir, "ext.mgsv")), "failed add does not copy file");

        // remove --all before setup fails with InvalidState
        Assert.Equal(CliExit.InvalidState, Run(game, "remove", "--all").Code, "remove --all before setup -> InvalidState");

        // conflicting flags rejected
        Assert.Equal(CliExit.Error, Run(game, "setup", "--keep-copies", "--no-copies").Code, "mutually exclusive setup flags");
        Assert.Equal(CliExit.Ok, Run(game, "setup", "--keep-copies").Code, "setup");
        Assert.Equal(CliExit.Error, Run(game, "list", "--enabled", "--disabled").Code, "mutually exclusive list flags");
        Assert.Equal(CliExit.Error, Run(game, "folder", "--installed", "--uninstalled").Code, "mutually exclusive folder flags");
        Assert.Equal(CliExit.Error, Run(game, "remove", "--all", "Ext Mod").Code, "mutually exclusive remove flags");
        Assert.Equal(CliExit.Error, Run(game, "enable", "--all", "Ext Mod").Code, "mutually exclusive enable flags");

        // corrupt file is not copied into Mods folder
        string badFile = Path.Combine(outsideDir, "bad.mgsv");
        File.WriteAllText(badFile, "not a zip");
        Assert.Equal(CliExit.Error, Run(game, "add", badFile).Code, "corrupt file fails");
        Assert.True(!File.Exists(Path.Combine(game.ModsDir, "bad.mgsv")), "corrupt file not copied");
        File.Delete(badFile);

        // adding an external folder copies its .mgsv files into ModsDir
        var dirAdd = Run(game, "add", outsideDir, "--apply");
        Assert.Equal(CliExit.Ok, dirAdd.Code, dirAdd.Err);
        string copiedExt = Path.Combine(game.ModsDir, "ext.mgsv");
        Assert.True(File.Exists(copiedExt), "external directory scan copies into ModsDir");

        // SnakeBite auto-detection works with trailing global options (--json) and uppercase flags
        var sbJson = Run(game, "-I", extPath, "--json");
        Assert.Equal(CliExit.Ok, sbJson.Code, sbJson.Err);
        using (JsonDocument doc = JsonDocument.Parse(sbJson.Out))
            Assert.Equal("snakebite-install", doc.RootElement.GetProperty("action").GetString(), "trailing --json parsed for SnakeBite auto-detect");

        // preset load --apply --json includes apply result
        Assert.Equal(CliExit.Ok, Run(game, "preset", "save", "P1").Code, "save preset");
        var presetLoad = Run(game, "preset", "load", "P1", "--apply", "--json");
        Assert.Equal(CliExit.Ok, presetLoad.Code, presetLoad.Err);
        using (JsonDocument doc = JsonDocument.Parse(presetLoad.Out))
        {
            Assert.True(doc.RootElement.GetProperty("applied").GetBoolean(), "preset applied flag");
            Assert.True(doc.RootElement.TryGetProperty("apply", out JsonElement applyEl) && applyEl.ValueKind == JsonValueKind.Object, "preset load includes apply dto");
        }

        // delete-file validates all targets before deleting any, and accepts bare filenames inside ModsDir
        string extra = game.Mgsv("extra.mgsv", "Extra", "1.0", [("/Assets/tpp/script/extra.lua", "X"u8.ToArray())]);
        var partialFail = Run(game, "delete-file", extra, copiedExt);
        Assert.Equal(CliExit.InvalidState, partialFail.Code, "fails because ext.mgsv is in load order");
        Assert.True(File.Exists(extra), "extra.mgsv kept intact when batch fails");

        var bareDelete = Run(game, "delete-file", "extra.mgsv");
        Assert.Equal(CliExit.Ok, bareDelete.Code, bareDelete.Err);
        Assert.True(!File.Exists(extra), "bare filename inside ModsDir deleted");
    }

    [Test]
    public static void OfflineModUpdateCommand()
    {
        using var game = new TestGame();
        Assert.Equal(CliExit.Ok, Run(game, "setup", "--keep-copies").Code, "setup");

        string a1 = game.Mgsv("a_1.0.mgsv", "Mod A", "1.0", [("/Assets/tpp/script/a.lua", "A1"u8.ToArray())]);
        string b1 = game.Mgsv("b_1.0.mgsv", "Mod B", "1.0", [("/Assets/tpp/script/b.lua", "B1"u8.ToArray())]);
        Assert.Equal(CliExit.Ok, Run(game, "add", a1, b1).Code, "add A and B");
        Assert.Equal(CliExit.Ok, Run(game, "disable", "Mod B", "--apply").Code, "disable B and apply");
        Assert.Bytes("A1"u8, game.Content(game.Layout.ZeroPath, "/Assets/tpp/script/a.lua"), "A1 installed");

        // older version in Mods folder is never offered as an update
        string aOld = game.Mgsv("a_0.9.mgsv", "Mod A", "0.9", [("/Assets/tpp/script/a.lua", "A0"u8.ToArray())]);
        File.SetLastWriteTimeUtc(aOld, DateTime.UtcNow.AddMinutes(5));
        var noDowngrade = Run(game, "update", "--check", "--json");
        Assert.Equal(CliExit.Ok, noDowngrade.Code, noDowngrade.Err);
        using (JsonDocument doc = JsonDocument.Parse(noDowngrade.Out))
            Assert.Equal(0, doc.RootElement.GetProperty("updates").GetArrayLength(), "downgrade not offered");

        // newer version in Mods folder is detected
        string a2 = game.Mgsv("a_2.0.mgsv", "Mod A", "2.0", [("/Assets/tpp/script/a.lua", "A2"u8.ToArray())]);
        File.SetLastWriteTimeUtc(a2, DateTime.UtcNow.AddMinutes(10));
        var checkMods = Run(game, "update", "--check", "--json");
        Assert.Equal(CliExit.Ok, checkMods.Code, checkMods.Err);
        using (JsonDocument doc = JsonDocument.Parse(checkMods.Out))
        {
            Assert.True(doc.RootElement.GetProperty("checkOnly").GetBoolean(), "checkOnly true");
            JsonElement updates = doc.RootElement.GetProperty("updates");
            Assert.Equal(1, updates.GetArrayLength(), "one update available");
            Assert.Equal("Mod A", updates[0].GetProperty("name").GetString(), "Mod A update");
            Assert.Equal("1.0", updates[0].GetProperty("currentVersion").GetString(), "from 1.0");
            Assert.Equal("2.0", updates[0].GetProperty("newVersion").GetString(), "to 2.0");
        }

        // update Mod A from Mods folder and apply
        var updateA = Run(game, "update", "Mod A", "--apply", "--json");
        Assert.Equal(CliExit.Ok, updateA.Code, updateA.Err);
        Assert.Bytes("A2"u8, game.Content(game.Layout.ZeroPath, "/Assets/tpp/script/a.lua"), "A2 applied");

        // external folder has Mod B 2.0 (installed, disabled) and Mod C 1.0 (not installed)
        string externalDir = Path.Combine(game.Root, "downloads");
        Directory.CreateDirectory(externalDir);
        string tmpB2 = game.Mgsv("b_2.0.mgsv", "Mod B", "2.0", [("/Assets/tpp/script/b.lua", "B2"u8.ToArray())]);
        string extB2 = Path.Combine(externalDir, "b_2.0.mgsv");
        File.Move(tmpB2, extB2);
        File.SetLastWriteTimeUtc(extB2, DateTime.UtcNow.AddMinutes(15));

        string tmpC1 = game.Mgsv("c_1.0.mgsv", "Mod C", "1.0", [("/Assets/tpp/script/c.lua", "C1"u8.ToArray())]);
        string extC1 = Path.Combine(externalDir, "c_1.0.mgsv");
        File.Move(tmpC1, extC1);

        // --check --from does not copy files into ModsDir
        var checkExt = Run(game, "update", "--check", "--from", externalDir, "--json");
        Assert.Equal(CliExit.Ok, checkExt.Code, checkExt.Err);
        using (JsonDocument doc = JsonDocument.Parse(checkExt.Out))
        {
            JsonElement updates = doc.RootElement.GetProperty("updates");
            Assert.Equal(1, updates.GetArrayLength(), "only installed Mod B offered");
            Assert.Equal("Mod B", updates[0].GetProperty("name").GetString(), "Mod B matched");
        }
        Assert.True(!File.Exists(Path.Combine(game.ModsDir, "b_2.0.mgsv")), "--check does not copy into ModsDir");

        // actual update --from copies ONLY the updated mod, preserves disabled state and position
        var updateExt = Run(game, "update", "--from", externalDir, "--apply", "--json");
        Assert.Equal(CliExit.Ok, updateExt.Code, updateExt.Err);
        Assert.True(File.Exists(Path.Combine(game.ModsDir, "b_2.0.mgsv")), "updated mod copied into ModsDir");
        Assert.True(!File.Exists(Path.Combine(game.ModsDir, "c_1.0.mgsv")), "uninstalled mod not copied into ModsDir");
        using (JsonDocument doc = JsonDocument.Parse(Run(game, "list", "--json").Out))
        {
            Assert.Equal(2, doc.RootElement.GetArrayLength(), "still only 2 mods in load order");
            Assert.Equal("2.0", doc.RootElement[0].GetProperty("version").GetString(), "Mod A at pos 1 is 2.0");
            Assert.Equal("2.0", doc.RootElement[1].GetProperty("version").GetString(), "Mod B at pos 2 is 2.0");
            Assert.True(!doc.RootElement[1].GetProperty("enabled").GetBoolean(), "Mod B stays disabled");
        }

        // nothing left to update
        var upToDate = Run(game, "update", "--check");
        Assert.Equal(CliExit.Ok, upToDate.Code, upToDate.Err);
        Assert.True(upToDate.Out.Contains("up to date"), "reports up to date");

        // invalid option combinations and unknown mod
        Assert.Equal(CliExit.Error, Run(game, "update", "--check", "--apply").Code, "--check + --apply rejected");
        Assert.Equal(CliExit.Error, Run(game, "update", "--all", "Mod A").Code, "--all + target rejected");
        Assert.Equal(CliExit.NotFound, Run(game, "update", "No Such Mod").Code, "unknown mod -> NotFound");
    }

    [Test]
    public static void ErrorExitCodes()
    {
        using var game = new TestGame();
        Assert.Equal(CliExit.Error, Run(game, "not-a-command").Code, "unknown command -> Error");
        Assert.Equal(CliExit.InvalidState, Run(game, "apply").Code, "apply before setup -> InvalidState");

        Assert.Equal(CliExit.Ok, Run(game, "setup", "--no-copies").Code, "setup");
        Assert.Equal(CliExit.NotFound, Run(game, "remove", "Missing Mod").Code, "missing mod -> NotFound");

        using DmmManager held = DmmManager.Open(game.GameDir, game.DataDir);
        Assert.Equal(CliExit.Locked, Run(game, "status").Code, "held lock -> Locked");
    }
}
