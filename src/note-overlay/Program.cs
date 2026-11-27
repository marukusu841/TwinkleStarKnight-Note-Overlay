using System.Text;
using System.Text.Json;
using TskBattle.LiveReader;
using TskBattle.LiveState;

namespace TskBattle.TurnOverlay;

internal static class Program
{
    private const string SingleInstanceMutexName = "Local\\TwinkleStarKnightNoteOverlay.SingleInstance";

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            string? Value(string flag)
            {
                int idx = Array.IndexOf(args, flag);
                return idx >= 0 && idx + 1 < args.Length ? args[idx + 1] : null;
            }

            string? explicitWork = Value("--work");
            string? workDir = explicitWork is not null ? Path.GetFullPath(explicitWork) : TryFindWorkDir();
            string? explicitGameDir = Value("--game-dir");
            string? expectedGameDir = explicitGameDir is not null ? Path.GetFullPath(explicitGameDir) : null;

            if (args.Contains("--self-test"))
            {
                Console.OutputEncoding = Encoding.UTF8;
                var report = SelfChecks.Run(workDir);
                Console.WriteLine(JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
                return report.Passed ? 0 : 1;
            }

            if (args.Contains("--probe"))
            {
                Console.OutputEncoding = Encoding.UTF8;
                return RunLiveProbe(expectedGameDir);
            }

            var uiStrings = UiLocalization.Get(OverlaySettings.Load(workDir).Language);
            using var mutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
            if (!createdNew)
            {
                MessageBox.Show(uiStrings.AlreadyRunningMessage, uiStrings.AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 0;
            }

            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new OverlayApplicationContext(workDir, expectedGameDir));
            return 0;
        }
        catch (Exception ex)
        {
            if (args.Contains("--self-test") || args.Contains("--probe"))
            {
                Console.Error.WriteLine(ex);
            }
            else
            {
                var errStrings = UiLocalization.Get(UiLocalization.DetectDefaultLanguage());
                MessageBox.Show(ex.Message, errStrings.ErrorTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }

            return 1;
        }
    }

    private static int RunLiveProbe(string? expectedGameDir)
    {
        using var source = new ReadOnlyLiveBattleSource(expectedGameDir, scanRetryInterval: TimeSpan.FromMilliseconds(200));
        LiveBattleSnapshot? snapshot = null;
        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(4);

        while (DateTimeOffset.UtcNow < deadline)
        {
            snapshot = source.Poll();
            if (snapshot is not null || source.Status.State is LiveConnectionState.WaitingForGame or LiveConnectionState.MetadataMismatch or LiveConnectionState.Error)
            {
                break;
            }

            Thread.Sleep(120);
        }

        var output = new
        {
            status = source.Status,
            abi = source.RuntimeAbi,
            diagnostic = source.ResolvedLayout?.FormatDiagnosticSummary(),
            snapshot = snapshot is null ? null : new
            {
                snapshot.BattleMode,
                snapshot.Wave,
                snapshot.TurnCount,
                snapshot.MaxTurnCount,
                snapshot.Scene,
                snapshot.EndStatus,
                snapshot.Timeline,
                badges = LiveTimelineCalculator.BuildNoteBadges(snapshot),
                unified = LiveTimelineCalculator.BuildUnifiedTimeline(snapshot)
            }
        };

        Console.WriteLine(JsonSerializer.Serialize(output, new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }

    private static string? TryFindWorkDir()
    {
        for (var current = new DirectoryInfo(AppContext.BaseDirectory); current is not null; current = current.Parent)
        {
            if (File.Exists(Path.Combine(current.FullName, "README.md"))
                && Directory.Exists(Path.Combine(current.FullName, "projects")))
            {
                return current.FullName;
            }
        }

        return null;
    }
}
