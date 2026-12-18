// Main window: Activity timeline page, daily log history, and live CLI log sync
using System.Text;
using DMM.Core.Logging;

namespace DMM.App;

internal sealed partial class MainForm
{
    private const int MaxActivityEntries = 500;

    private readonly Panel activityPage = new() { Dock = DockStyle.Fill, Visible = false };
    private readonly Segmented activityFilter = new("All", "Changes", "Warnings", "CLI");
    private readonly TextBox activitySearchBox = new() { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = Theme.Surface, ForeColor = Theme.Text, Font = Theme.Body, PlaceholderText = "Search activity (Ctrl+F)" };
    private readonly InfoText activityStats = new() { Dock = DockStyle.Fill, AlignRight = true };
    private readonly UiButton copyActivityButton = new("Copy", ButtonKind.Secondary, Theme.IconCopy, "Copy selected or visible activity entries");
    private readonly UiButton clearActivityButton = new("Clear view", ButtonKind.Subtle, tip: "Clear entries from this view (log files on disk stay intact)");
    private readonly List<LogEntry> activityEntries = [];

    private string? activityLoadedGameDir;
    private string? cliLogPath;
    private long cliLogOffset;

    private void BuildActivity()
    {
        var topBar = new Panel
        {
            Dock = DockStyle.Top,
            Height = Theme.Scale(this, Theme.Compact ? 34 : 40),
            Padding = new Padding(0, 0, Theme.Scale(this, 6), Theme.Scale(this, Theme.Compact ? 4 : 6)),
        };
        activityFilter.Dock = DockStyle.Left;
        activityFilter.SelectedChanged += _ => RefreshActivity(resetScroll: true);
        topBar.Controls.Add(activityStats);
        topBar.Controls.Add(new Panel { Dock = DockStyle.Left, Width = Theme.Scale(this, 12) });
        topBar.Controls.Add(activityFilter);
        activityStats.BringToFront();

        Panel searchBar = BuildSearchBar(activitySearchBox, () => RefreshActivity(resetScroll: true));
        searchBar.Padding = new Padding(0, 0, Theme.Scale(this, 6), Theme.Scale(this, Theme.Compact ? 6 : 10));

        copyActivityButton.Click += (_, _) => CopyText(() => logView.FormatSelectedOrAllText(), "Activity copied");
        clearActivityButton.Click += (_, _) =>
        {
            activityEntries.Clear();
            RefreshActivity(resetScroll: true);
        };

        var feedHost = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Content };
        feedHost.Controls.Add(logView);
        feedHost.Controls.Add(activityEmpty);
        activityEmpty.BringToFront();

        activityPage.Controls.Add(feedHost);
        activityPage.Controls.Add(searchBar);
        activityPage.Controls.Add(topBar);
        pages.Controls.Add(activityPage);
    }

    private void LoadActivityHistory()
    {
        if (manager == null)
            return;
        string gameDir = manager.Layout.GameDir;
        string logDir = manager.Layout.LogDir;

        // Restoring after a theme/font/layout rebuild keeps the exact in-memory timeline without duplicating lines
        if (context.ActivityEntries is { } kept && string.Equals(context.ActivityLoadedGameDir, gameDir, StringComparison.OrdinalIgnoreCase))
        {
            activityEntries.Clear();
            activityEntries.AddRange(kept);
            unseenWarnings = context.ActivityUnseenWarnings;
            nav[PageActivity].Count = unseenWarnings > 0 ? unseenWarnings.ToString() : null;
            nav.Invalidate();
            activityLoadedGameDir = gameDir;
            context.ActivityEntries = null;
            context.ActivityUnseenWarnings = 0;
            context.ActivityLoadedGameDir = null;

            string cliToday = TodayLogPath(logDir, cli: true);
            cliLogPath = cliToday;
            cliLogOffset = File.Exists(cliToday) ? new FileInfo(cliToday).Length : 0;
            RefreshActivity(resetScroll: true);
            return;
        }

        context.ActivityEntries = null;
        context.ActivityUnseenWarnings = 0;
        context.ActivityLoadedGameDir = null;

        if (string.Equals(activityLoadedGameDir, gameDir, StringComparison.OrdinalIgnoreCase))
            return;

        activityLoadedGameDir = gameDir;
        string guiToday = TodayLogPath(logDir, cli: false);
        string cliPath = TodayLogPath(logDir, cli: true);
        cliLogPath = cliPath;

        var loaded = new List<LogEntry>();
        loaded.AddRange(ReadLogFile(guiToday, "GUI", 0, out _));
        loaded.AddRange(ReadLogFile(cliPath, "CLI", 0, out cliLogOffset));

        // Preserve any lines already emitted in this session (e.g. startup warnings before OpenGame finished)
        foreach (LogEntry existing in activityEntries)
        {
            if (!loaded.Any(e => e.Source == existing.Source && e.Tag == existing.Tag && e.Text == existing.Text && Math.Abs((e.Time - existing.Time).TotalSeconds) < 2))
                loaded.Add(existing);
        }

        loaded.Sort((a, b) => a.Time.CompareTo(b.Time));
        if (loaded.Count > MaxActivityEntries)
            loaded.RemoveRange(0, loaded.Count - MaxActivityEntries);

        activityEntries.Clear();
        activityEntries.AddRange(loaded);
        RefreshActivity(resetScroll: true);
    }

    private void PollCliActivity()
    {
        if (manager == null || IsDisposed)
            return;
        string cliToday = TodayLogPath(manager.Layout.LogDir, cli: true);
        if (!string.Equals(cliLogPath, cliToday, StringComparison.OrdinalIgnoreCase))
        {
            cliLogPath = cliToday;
            cliLogOffset = 0;
        }
        if (!File.Exists(cliToday))
            return;
        long length;
        try { length = new FileInfo(cliToday).Length; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }

        if (length == cliLogOffset)
            return;
        if (length < cliLogOffset)
            cliLogOffset = 0;

        List<LogEntry> added = ReadLogFile(cliToday, "CLI", cliLogOffset, out long nextOffset);
        cliLogOffset = nextOffset;
        if (added.Count == 0)
            return;

        foreach (LogEntry entry in added)
        {
            AppendActivityEntry(entry);
            if (entry.Level != LogLevel.Info && page != PageActivity)
                IncrementUnseenWarnings();
        }
        RefreshActivity();
    }

    private void AppendActivityEntry(LogEntry entry)
    {
        activityEntries.Add(entry);
        if (activityEntries.Count > MaxActivityEntries)
            activityEntries.RemoveRange(0, activityEntries.Count - MaxActivityEntries);
    }

    private void IncrementUnseenWarnings()
    {
        unseenWarnings++;
        nav[PageActivity].Count = unseenWarnings.ToString();
        nav.Invalidate();
    }

    private void RefreshActivity(bool resetScroll = false)
    {
        string query = activitySearchBox.Text.Trim();
        var filtered = new List<LogEntry>(activityEntries.Count);
        int warnings = 0, cliCount = 0;
        foreach (LogEntry entry in activityEntries)
        {
            if (entry.Level != LogLevel.Info)
                warnings++;
            if (entry.IsCli)
                cliCount++;

            bool passFilter = activityFilter.SelectedIndex switch
            {
                1 => entry.IsChange,
                2 => entry.Level != LogLevel.Info,
                3 => entry.IsCli,
                _ => true,
            };
            if (!passFilter)
                continue;
            if (query.Length > 0
                && !entry.Text.Contains(query, StringComparison.OrdinalIgnoreCase)
                && !entry.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                && !entry.Category.Contains(query, StringComparison.OrdinalIgnoreCase)
                && !entry.Source.Contains(query, StringComparison.OrdinalIgnoreCase))
                continue;
            filtered.Add(entry);
        }

        filtered.Reverse(); // newest first
        logView.SetEntries(filtered, resetScroll);

        var stats = new List<string> { Words.Count(activityEntries.Count, "event") };
        if (warnings > 0)
            stats.Add(Words.Count(warnings, "warning"));
        if (cliCount > 0)
            stats.Add($"{cliCount} from CLI");
        activityStats.Text = activityEntries.Count == 0 ? "" : string.Join("  ·  ", stats);

        activityEmpty.Text = activityEntries.Count == 0
            ? "No activity recorded yet today.\n\nAdding, toggling, reordering, applying, presets, builds and CLI commands show up here."
            : query.Length > 0
                ? $"No activity matches \"{query}\"."
                : activityFilter.SelectedIndex switch
                {
                    2 => "No warnings or errors today.",
                    3 => "No CLI commands recorded today.",
                    _ => "No matching activity entries.",
                };
        bool empty = filtered.Count == 0;
        activityEmpty.Visible = empty;
        logView.Visible = !empty;
        copyActivityButton.Enabled = !empty;
        clearActivityButton.Enabled = activityEntries.Count > 0;
    }

    private static string TodayLogPath(string logDir, bool cli) =>
        Path.Combine(logDir, $"{(cli ? "dmod_cli" : "dmod")}_{DateTime.Now:yyyyMMdd}.log");

    private static List<LogEntry> ReadLogFile(string path, string source, long startOffset, out long newOffset)
    {
        newOffset = startOffset;
        var entries = new List<LogEntry>();
        if (!File.Exists(path))
            return entries;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (startOffset > 0 && startOffset <= stream.Length)
                stream.Seek(startOffset, SeekOrigin.Begin);
            else if (startOffset > stream.Length)
                stream.Seek(0, SeekOrigin.Begin);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                if (LogEntry.TryParseFileLine(line, source) is { } parsed)
                    entries.Add(parsed);
            }
            newOffset = stream.Position;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // log file busy or unavailable; retry next poll
        }
        return entries;
    }
}
