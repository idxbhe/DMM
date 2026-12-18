using DMM.Core.Engine;
using DMM.Core.Logging;

namespace DMM.App;

internal sealed partial class MainForm
{
    private readonly Label lockIndicator = new()
    {
        Dock = DockStyle.Right, AutoEllipsis = true, Font = Theme.Small, ForeColor = Theme.Warning,
        TextAlign = ContentAlignment.MiddleRight, Visible = false, UseMnemonic = false,
    };
    private readonly System.Windows.Forms.Timer syncTimer = new() { Interval = 200 };
    private FileSystemWatcher? stateWatcher;
    private bool externalBusy, syncing;
    private volatile bool syncRequested;
    private DateTime lastStateWrite;
    private long retrySyncAt;
    private string? waitingForGame;

    private void WatchGame()
    {
        StopWatchingGame();
        if (manager == null)
            return;
        try
        {
            stateWatcher = new FileSystemWatcher(manager.Layout.StateDir, "*.json");
            stateWatcher.Created += StateChanged;
            stateWatcher.Deleted += StateChanged;
            stateWatcher.Renamed += StateChanged;
            stateWatcher.Changed += StateChanged;
            stateWatcher.Error += (_, _) => syncRequested = true;
            stateWatcher.EnableRaisingEvents = true;
        }
        catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException)
        {
            Log.Warn($"Watching the game folder failed. Checking for changes on a timer. {error.Message}");
        }
        syncRequested = true;
        syncTimer.Start();
    }

    private void StopWatchingGame()
    {
        syncTimer.Stop();
        stateWatcher?.Dispose();
        stateWatcher = null;
        waitingForGame = null;
        retrySyncAt = 0;
        externalBusy = false;
        lockIndicator.Visible = false;
        workspace.Enabled = presetsCard.Enabled = true;
    }

    private void StateChanged(object sender, FileSystemEventArgs args) => syncRequested = true;

    private void ShowLock(string activity)
    {
        lockIndicator.Text = $"Locked · {activity}";
        lockIndicator.Visible = true;
        if (externalBusy)
            return;
        externalBusy = true;
        workspace.Enabled = presetsCard.Enabled = false;
        savePresetButton.Enabled = false;
        RefreshHeader();
        RefreshSettings();
    }

    private async void CheckGameChanges(object? sender, EventArgs args)
    {
        if (working || syncing || building || !Enabled || IsDisposed || orderList.Capture || Environment.TickCount64 < retrySyncAt)
            return;
        if (waitingForGame is { } folder)
        {
            StopWatchingGame();
            OpenGame(folder);
            return;
        }
        if (manager is not { } game)
            return;
        PollCliActivity();
        try
        {
            DateTime write = File.GetLastWriteTimeUtc(game.Layout.StateFile);
            if (!externalBusy && !syncRequested && write == lastStateWrite && !File.Exists(game.Layout.LockFile) && !File.Exists(game.Layout.JournalFile))
                return;
            syncing = true;
            syncRequested = false;
            using var scope = game.BeginSync(out bool changed);
            lastStateWrite = File.GetLastWriteTimeUtc(game.Layout.StateFile);
            if (!changed && !externalBusy && status != null)
                return;
            if (changed || status == null)
            {
                ShowLock("Refreshing game");
                status = await Task.Run(game.Status);
                gameProblem = null;
            }
            externalBusy = false;
            lockIndicator.Visible = false;
            workspace.Enabled = presetsCard.Enabled = true;
            syncing = false;
            RefreshView();
            PollCliActivity();
            if (changed)
            {
                Status = "Synced changes from another DMM command.";
                rescanTimer.Stop();
                rescanTimer.Start();
            }
        }
        catch (GameLockedException error)
        {
            ShowLock(error.Activity);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException or System.Text.Json.JsonException)
        {
            Log.Warn($"Could not refresh the game. {error.Message}");
            status = null;
            ShowLock("Sync failed, retrying");
            retrySyncAt = Environment.TickCount64 + 3000;
        }
        finally
        {
            syncing = false;
        }
    }

    private void OperationInterrupted(Exception error)
    {
        if (error is GameLockedException locked)
            ShowLock(locked.Activity);
        else
        {
            status = null;
            ShowLock("Refreshing game");
        }
        syncRequested = true;
        Status = error.Message;
    }
}
