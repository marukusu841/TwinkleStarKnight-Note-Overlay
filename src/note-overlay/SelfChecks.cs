using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Text.RegularExpressions;
using TskBattle.LiveReader;
using TskBattle.LiveState;

namespace TskBattle.TurnOverlay;

internal static class SelfChecks
{
    public sealed record CheckResult(string Name, bool Passed, string Detail);
    public sealed record CheckReport(bool Passed, int Total, int Failed, CheckResult[] Results);

    public static CheckReport Run(string? workDir)
    {
        string? gameDir = workDir is null ? null : Path.GetDirectoryName(workDir);
        var results = new List<CheckResult>();

        void RunCase(string name, Func<string> body)
        {
            try
            {
                results.Add(new CheckResult(name, true, body()));
            }
            catch (Exception ex)
            {
                results.Add(new CheckResult(name, false, ex.Message));
            }
        }

        RunCase("LiveState.Badges.PureCtAndClamping", CheckBadges);
        RunCase("LiveState.Badges.ShadowPreviews", CheckShadowPreviews);
        RunCase("LiveState.CanvasProjection", CheckProjection);
        RunCase("LiveState.UnifiedTimelineMath", CheckUnifiedTimeline);
        if (gameDir is not null && File.Exists(Path.Combine(gameDir, "GameAssembly.dll")))
        {
            RunCase("LiveReader.DiskMetadataIndex", () => CheckDiskMetadata(gameDir));
            RunCase("LiveReader.PeExportAbi", () => CheckPeExportAbi(gameDir));
        }

        if (workDir is not null && Directory.Exists(Path.Combine(workDir, "derived")))
        {
            RunCase("LiveReader.DynamicFieldBindingAcrossBuilds", () => CheckDynamicBindingAcrossBuilds(workDir));
        }

        RunCase("TurnOverlay.BadgeLayerRendering", CheckBadgeLayerRender);
        RunCase("TurnOverlay.LocalizationCompleteness", CheckLocalization);
        RunCase("TurnOverlay.AppContextLifecycle", () => CheckAppContextLifecycle(workDir, gameDir));

        int failed = results.Count(r => !r.Passed);
        return new CheckReport(failed == 0, results.Count, failed, results.ToArray());
    }

    private static string CheckBadges()
    {
        var snapshot = CreateSampleSnapshot(isMovedLeft: true);
        var badges = LiveTimelineCalculator.BuildNoteBadges(snapshot);

        // 3 visible enemies (L0=23 offscreen, L2=12 stunned 5, L4=0 arrived) + 2 visible allies (L0=0, L3=7); dead & empty excluded.
        Require(badges.Count == 5, $"Expected 5 visible badges, got {badges.Count}");

        var enemyOff = badges.Single(b => b.Side == LiveTeamSide.Enemy && b.Lane == 0);
        Require(enemyOff.DisplayText == "23", $"Expected off-screen badge '23', got '{enemyOff.DisplayText}'");
        Require(enemyOff.IsOffScreen, "Expected IsOffScreen=true for CT 23");
        // Clamped at +288 -> note center Y = 344 - 288 = 56, badge Y = 56 - 10 = 46; lane 0 shifted X = 180 + 32 = 212
        Require(Math.Abs(enemyOff.CanvasX - 212f) < 0.01f && Math.Abs(enemyOff.CanvasY - 46f) < 0.01f,
            $"Unexpected off-screen enemy badge coords ({enemyOff.CanvasX}, {enemyOff.CanvasY})");

        var enemyStunned = badges.Single(b => b.Side == LiveTeamSide.Enemy && b.Lane == 2);
        // Must show pure noteCount (12), NOT 12+5=17.
        Require(enemyStunned.DisplayText == "12" && enemyStunned.IsStunned && enemyStunned.StunWt == 5,
            $"Expected stunned note pure CT '12', got '{enemyStunned.DisplayText}'");

        var playerArrived = badges.Single(b => b.Side == LiveTeamSide.Player && b.Lane == 0);
        Require(playerArrived.DisplayText == "0" && playerArrived.IsArrived, "Expected arrived player to display '0'");

        // Centered timeline (isMove == false) shifts lanes +260 to 440..840.
        var centered = LiveTimelineCalculator.BuildNoteBadges(CreateSampleSnapshot(isMovedLeft: false));
        var centeredEnemy0 = centered.Single(b => b.Side == LiveTeamSide.Enemy && b.Lane == 0);
        Require(Math.Abs(centeredEnemy0.CanvasX - (440f + 32f)) < 0.01f, $"Expected centered X=472, got {centeredEnemy0.CanvasX}");

        return "5 visible notes verified (0, pure CT under stun, 23 clamped, dead/empty skipped, centered & -260 shifted)";
    }

    private static string CheckShadowPreviews()
    {
        const float gridH = 288f / 22f;
        // Player L0: arrived (0) with Charge preview at 7; Player L1: arrived (0) with Attack restart preview at 20;
        // Enemy L0: off-screen 25 with off-screen KnockBack preview at 27 (must nudge horizontally instead of overlapping);
        // Enemy L2: 15 with KnockBack preview at 18.
        var players = new[]
        {
            new LiveNoteSnapshot(LiveTeamSide.Player, 0, true, false, 1, "P1", 1, 1, 0, 0, 2, 0, false, 100, 100, true, 0f, 0f, gridH, [],
                HasShadowPreview: true, ShadowNoteCount: 7, ShadowViewPositionY: -7f * gridH, ShadowIsCharge: true),
            new LiveNoteSnapshot(LiveTeamSide.Player, 1, true, false, 2, "P2", 1, 1, 0, 0, 2, 0, false, 100, 100, true, 0f, 0f, gridH, [],
                HasShadowPreview: true, ShadowNoteCount: 20, ShadowViewPositionY: -20f * gridH, ShadowIsCharge: false)
        };
        var enemies = new[]
        {
            new LiveNoteSnapshot(LiveTeamSide.Enemy, 0, true, false, 10, "E1", 1, 1, 25, 0, 1, 0, false, 100, 100, true, 0f, 25f * gridH, gridH, [],
                HasShadowPreview: true, ShadowNoteCount: 27, ShadowViewPositionY: 27f * gridH, ShadowIsCharge: false),
            new LiveNoteSnapshot(LiveTeamSide.Enemy, 2, true, false, 12, "E3", 1, 1, 15, 0, 1, 0, false, 100, 100, true, 0f, 15f * gridH, gridH, [],
                HasShadowPreview: true, ShadowNoteCount: 18, ShadowViewPositionY: 18f * gridH, ShadowIsCharge: false)
        };
        var snapshot = new LiveBattleSnapshot(DateTimeOffset.UtcNow, 1, 1, 1, 100, 9, 0,
            new LiveTimelineViewState(true, true),
            new LiveTeamSnapshot(LiveTeamSide.Player, 100, 100, 100, 0, 0, 300, 10, 10, players),
            new LiveTeamSnapshot(LiveTeamSide.Enemy, 100, 100, 100, 0, 0, 300, 10, 10, enemies));

        var badges = LiveTimelineCalculator.BuildNoteBadges(snapshot);
        var shadows = badges.Where(b => b.IsShadowPreview).ToArray();
        Require(shadows.Length == 4, $"Expected 4 shadow badges, got {shadows.Length}");

        var chargeShadow = shadows.Single(b => b.Side == LiveTeamSide.Player && b.Lane == 0);
        Require(chargeShadow.DisplayText == "7" && chargeShadow.IsChargePreview, $"Unexpected charge shadow: {chargeShadow}");

        var restartShadow = shadows.Single(b => b.Side == LiveTeamSide.Player && b.Lane == 1);
        Require(restartShadow.DisplayText == "20" && !restartShadow.IsChargePreview, $"Unexpected restart shadow: {restartShadow}");

        var enemyReal0 = badges.Single(b => !b.IsShadowPreview && b.Side == LiveTeamSide.Enemy && b.Lane == 0);
        var enemyShadow0 = shadows.Single(b => b.Side == LiveTeamSide.Enemy && b.Lane == 0);
        Require(enemyShadow0.DisplayText == "27" && enemyShadow0.CanvasX > enemyReal0.CanvasX + 20f,
            $"Expected off-screen knockback shadow '27' nudged right of real '25', got realX={enemyReal0.CanvasX}, shadowX={enemyShadow0.CanvasX}");

        var enemyShadow2 = shadows.Single(b => b.Side == LiveTeamSide.Enemy && b.Lane == 2);
        Require(enemyShadow2.DisplayText == "18", $"Expected knockback shadow '18', got '{enemyShadow2.DisplayText}'");

        // Also render translucent shadow badges onto bitmap and confirm semi-transparent pixel alpha.
        var layout = BattleCanvasLayout.Default;
        var settings = new OverlaySettings();
        var ctx = new OverlayRenderContext(snapshot, layout, settings.ToCalibration(), 1280, 720, snapshot.Timeline.TargetOffsetX, 1f, settings);
        using var bmp = new Bitmap(1280, 720, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            new NoteCtBadgeLayer().Render(g, ctx);
        }

        var (sx, sy, _) = layout.ProjectToClient(chargeShadow.CanvasX, chargeShadow.CanvasY, 1280, 720);
        var p = bmp.GetPixel((int)Math.Round(sx), (int)Math.Round(sy));
        Require(p.A >= 120, $"Expected visible translucent shadow badge at ({sx:F0},{sy:F0}), got A={p.A}");
        return "Charge(7), AttackRestart(20), KnockBack(18) & off-screen overlap nudge(25->27) verified";
    }

    private static string CheckProjection()
    {
        var layout = BattleCanvasLayout.Default;
        // 1024x576 (0.8x of 1280x720)
        var p16x9 = layout.ProjectToClient(212f, 46f, 1024, 576);
        Require(Math.Abs(p16x9.Scale - 0.8f) < 0.001f && Math.Abs(p16x9.X - 169.6f) < 0.1f && Math.Abs(p16x9.Y - 36.8f) < 0.1f,
            $"Unexpected 16:9 projection: {p16x9}");

        // Ultrawide 2560x1080 -> scale = 1080/720 = 1.5, pillarbox originX = (2560 - 1920)/2 = 320
        var pWide = layout.ProjectToClient(640f, 360f, 2560, 1080);
        Require(Math.Abs(pWide.Scale - 1.5f) < 0.001f && Math.Abs(pWide.X - 1280f) < 0.1f && Math.Abs(pWide.Y - 540f) < 0.1f,
            $"Unexpected ultrawide projection: {pWide}");

        return $"16:9 ({p16x9.X:F1},{p16x9.Y:F1}) & ultrawide ({pWide.X:F1},{pWide.Y:F1}) verified";
    }

    private static string CheckUnifiedTimeline()
    {
        var snapshot = CreateSampleSnapshot(isMovedLeft: true);
        var timeline = LiveTimelineCalculator.BuildUnifiedTimeline(snapshot);
        Require(timeline.Count == 5, $"Expected 5 timeline entries, got {timeline.Count}");
        // P1(0) & E5(0) first, then P4(7 -> speed 2 => 4 ticks), then E3(12 + stun 5 = 17), then E1(23)
        Require(timeline[0].RawCt == 0 && timeline[1].RawCt == 0, "Expected arrived notes first");
        Require(timeline[2].Side == LiveTeamSide.Player && timeline[2].Lane == 3 && timeline[2].EffectiveTicksToArrival == 4,
            $"Expected speed-2 player note at 4 ticks, got {timeline[2]}");
        Require(timeline[3].Side == LiveTeamSide.Enemy && timeline[3].Lane == 2 && timeline[3].EffectiveTicksToArrival == 17,
            $"Expected stunned enemy at 17 ticks, got {timeline[3]}");
        Require(timeline[4].Side == LiveTeamSide.Enemy && timeline[4].Lane == 0 && timeline[4].EffectiveTicksToArrival == 23,
            $"Expected off-screen enemy at 23 ticks, got {timeline[4]}");
        return "Unified arrival order verified (0, 0, speed-2->4, stun 12+5->17, 23)";
    }

    private static string CheckDiskMetadata(string gameDir)
    {
        var index = Il2CppMetadataResolver.LoadDiskMetadataIndex(gameDir);
        Require(index.MetadataVersion == 29, $"Unexpected metadata version {index.MetadataVersion}");
        foreach (string name in Il2CppMetadataResolver.TargetClassNames)
        {
            Require(index.ClassNameOffsets.ContainsKey(name), $"Missing class name '{name}' in global-metadata.dat");
        }

        return $"v{index.MetadataVersion}, {index.MetadataLength:N0} bytes, {index.ClassNameOffsets.Count}/{Il2CppMetadataResolver.TargetClassNames.Length} classes indexed";
    }

    private static string CheckPeExportAbi(string gameDir)
    {
        var abi = Il2CppMetadataResolver.ProbeRuntimeAbi(gameDir);
        Require(abi.VerifiedFromExports, "Failed to verify IL2CPP ABI from GameAssembly.dll exports");
        Require(abi.ClassNameOffset == 0x10 && abi.ClassNamespaceOffset == 0x18 && abi.ClassParentOffset == 0x58
            && abi.ClassFieldsOffset == 0x80 && abi.ClassStaticFieldsOffset == 0xB8 && abi.ClassFieldCountOffset == 0x120
            && abi.FieldInfoSize == 0x20 && abi.FieldNameOffset == 0x00 && abi.FieldOffsetOffset == 0x18,
            $"Unexpected ABI offsets: {abi}");
        return $"Verified from PE exports: name=+0x{abi.ClassNameOffset:X}, fields=+0x{abi.ClassFieldsOffset:X}, staticFields=+0x{abi.ClassStaticFieldsOffset:X}, count=+0x{abi.ClassFieldCountOffset:X}, stride=0x{abi.FieldInfoSize:X}";
    }

    private static string CheckDynamicBindingAcrossBuilds(string workDir)
    {
        string derivedRoot = Path.Combine(workDir, "derived");
        if (!Directory.Exists(derivedRoot))
        {
            return "Skipped (no derived dumps present)";
        }

        var dumps = Directory.GetDirectories(derivedRoot)
            .Select(dir => (Build: Path.GetFileName(dir), Dump: Path.Combine(dir, "il2cppdumper", "dump.cs")))
            .Where(x => File.Exists(x.Dump))
            .OrderBy(x => x.Build, StringComparer.Ordinal)
            .ToArray();

        Require(dumps.Length > 0, "No dump.cs files found under work/derived");
        var summaries = new List<string>();
        foreach (var (build, dumpPath) in dumps)
        {
            var classes = ParseDumpClasses(dumpPath, Il2CppMetadataResolver.TargetClassNames);
            bool ok = Il2CppMetadataResolver.TryBindBattleLayout(classes, out var bound, out bool waiting, out string? reason);
            Require(ok && !waiting && bound is not null, $"{build}: failed to bind layout ({reason})");
            summaries.Add($"{build}(noteCount=0x{bound!.NoteCount:X}, stun=0x{bound.NoteStunWt:X})");
        }

        // Verify uninitialized lobby state (fieldsPtr==0, only inherited UnityEngine.Object.m_CachedPtr present)
        // is classified as waitingForClassInit rather than MetadataMismatch.
        var uninitClasses = new Dictionary<string, ResolvedClassLayout>(StringComparer.Ordinal)
        {
            ["TSKBattleMain"] = new("TSKBattleMain", 0x100000, 0, 0, new Dictionary<string, int> { ["m_CachedPtr"] = 0x10 }),
            ["TSKBattleNote"] = new("TSKBattleNote", 0x101000, 0, 0, new Dictionary<string, int> { ["m_CachedPtr"] = 0x10 }),
            ["TSKBattleNoteView"] = new("TSKBattleNoteView", 0x102000, 0, 0, new Dictionary<string, int> { ["m_CachedPtr"] = 0x10 }),
            ["TSKBattleTimeLine"] = new("TSKBattleTimeLine", 0x103000, 0, 0, new Dictionary<string, int> { ["m_CachedPtr"] = 0x10 })
        };
        bool boundUninit = Il2CppMetadataResolver.TryBindBattleLayout(uninitClasses, out _, out bool waitingUninit, out _);
        Require(!boundUninit && waitingUninit, "Expected uninitialized battle classes with only inherited fields to report waitingForClassInit=true");

        return $"Bound {dumps.Length} historical builds dynamically (+ uninit lobby class detection): " + string.Join(", ", summaries);
    }

    private static string CheckBadgeLayerRender()
    {
        var snapshot = CreateSampleSnapshot(isMovedLeft: true);
        var layout = BattleCanvasLayout.Default;
        var layer = new NoteCtBadgeLayer();
        var settings = new OverlaySettings();
        var ctx = new OverlayRenderContext(snapshot, layout, settings.ToCalibration(), 1280, 720, snapshot.Timeline.TargetOffsetX, 1f, settings);

        using var bmp = new Bitmap(1280, 720, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            layer.Render(g, ctx);
        }

        // Verify opaque pixels at every rendered badge center and transparent background outside badges.
        var badges = LiveTimelineCalculator.BuildNoteBadges(snapshot, layout, snapshot.Timeline.TargetOffsetX);
        foreach (var badge in badges)
        {
            var (x, y, _) = layout.ProjectToClient(badge.CanvasX, badge.CanvasY, 1280, 720);
            var pixel = bmp.GetPixel((int)Math.Round(x), (int)Math.Round(y));
            Require(pixel.A >= 200, $"Expected opaque badge pixel at ({x:F0},{y:F0}) for CT {badge.DisplayText}, got A={pixel.A}");
        }

        var emptyPixel = bmp.GetPixel(10, 10);
        Require(emptyPixel.A == 0, $"Expected transparent pixel at (10,10), got A={emptyPixel.A}");
        return $"Rendered {badges.Count} anti-aliased circular badges cleanly onto 1280x720 32bppPArgb surface";
    }

    private static string CheckLocalization()
    {
        var sampleStatus = new LiveReaderStatus(LiveConnectionState.InBattle, "in-battle", 1234, 0x1000, "diag");
        var sampleSnap = CreateSampleSnapshot(isMovedLeft: true);
        var settings = new OverlaySettings();
        using var form = new CalibrationForm(settings, _ => { }, _ => { }, () => (sampleStatus, sampleSnap));

        var expectedOrder = new[] { UiLanguage.Ja, UiLanguage.En, UiLanguage.Ko, UiLanguage.ZhHans, UiLanguage.ZhHant };
        Require(UiLocalization.Options.Select(o => o.Language).SequenceEqual(expectedOrder),
            "Unexpected language option order: " + string.Join(", ", UiLocalization.Options.Select(o => o.Code)));

        foreach (var opt in UiLocalization.Options)
        {
            Require(UiLocalization.ParseLanguage(opt.Code) == opt.Language, $"Language round-trip failed for {opt.Code}");
            var s = UiLocalization.Get(opt.Language);
            foreach (var prop in typeof(UiStrings).GetProperties().Where(p => p.PropertyType == typeof(string)))
            {
                string? val = (string?)prop.GetValue(s);
                Require(!string.IsNullOrWhiteSpace(val), $"Missing string {prop.Name} for {opt.Code}");
            }

            string tooltip = UiLocalization.FormatTrayTooltip(s, sampleStatus, sampleSnap);
            Require(tooltip.Length is > 0 and <= 63, $"Tooltip length out of range ({tooltip.Length}) for {opt.Code}");

            // Ensure MetadataMismatch & Error tray status labels stay short and never leak raw long diagnostics or other-language text.
            var mismatchStatus = new LiveReaderStatus(LiveConnectionState.MetadataMismatch, new string('X', 300), 1234, 0x1000, "diag");
            string mismatchLabel = UiLocalization.FormatStatusMessage(s, mismatchStatus, null);
            Require(mismatchLabel == s.StatusMetadataMismatch && mismatchLabel.Length <= 48,
                $"Tray mismatch label too long or leaked raw detail for {opt.Code}: '{mismatchLabel}'");

            form.ApplyLanguage(opt.Language);
            Require(form.Text == s.SettingsWindowTitle, $"Dialog title mismatch for {opt.Code}");
        }

        return "All 5 languages (ja, en, ko, zh-Hans, zh-Hant) verified in order across strings, tray tooltip <= 63 chars, and live CalibrationForm switching";
    }

    private static string CheckAppContextLifecycle(string? workDir, string? gameDir)
    {
        using var icon = OverlayApplicationContext.LoadAppIcon();
        Require(icon.Width >= 16 && icon.Height >= 16, $"Invalid embedded app icon dimensions: {icon.Width}x{icon.Height}");
        Require(ReadOnlyLiveBattleSource.SupportedProcessNames.Contains("twinkle_starknightsX")
            && ReadOnlyLiveBattleSource.SupportedProcessNames.Contains("twinkle_starknights"),
            "Expected both twinkle_starknightsX and twinkle_starknights in SupportedProcessNames");

        using var context = new OverlayApplicationContext(workDir, gameDir);
        using var window = new LayeredOverlayWindow();
        window.HideOverlay();
        return $"OverlayApplicationContext, LayeredOverlayWindow, embedded app.ico ({icon.Width}x{icon.Height}), and dual-edition process detection verified";
    }

    private static Dictionary<string, ResolvedClassLayout> ParseDumpClasses(string dumpPath, IEnumerable<string> names)
    {
        var wanted = new HashSet<string>(names, StringComparer.Ordinal);
        var result = new Dictionary<string, ResolvedClassLayout>(StringComparer.Ordinal);
        var classRx = new Regex(@"^(?:public|private|internal|protected|sealed|abstract|static|\s)+class\s+([A-Za-z0-9_.]+)\b", RegexOptions.Compiled);
        var fieldRx = new Regex(@"^\s+(?!public const |private const |public static |private static ).+\s+([<>\w]+);\s*//\s*0x([0-9A-Fa-f]+)\s*$", RegexOptions.Compiled);

        string? currentName = null;
        Dictionary<string, int>? currentFields = null;
        long fakePtr = 0x100000;

        foreach (string line in File.ReadLines(dumpPath))
        {
            if (line.Length > 0 && line[0] != '\t' && line[0] != ' ')
            {
                var m = classRx.Match(line);
                if (m.Success && wanted.Contains(m.Groups[1].Value))
                {
                    currentName = m.Groups[1].Value;
                    currentFields = new Dictionary<string, int>(StringComparer.Ordinal);
                }
                else if (line == "}")
                {
                    if (currentName is not null && currentFields is not null)
                    {
                        result[currentName] = new ResolvedClassLayout(currentName, fakePtr += 0x1000, fakePtr + 0x80, currentFields.Count, currentFields);
                    }
                    currentName = null;
                    currentFields = null;
                }
            }
            else if (currentFields is not null)
            {
                var fm = fieldRx.Match(line);
                if (fm.Success && int.TryParse(fm.Groups[2].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int off))
                {
                    currentFields.TryAdd(fm.Groups[1].Value, off);
                }
            }
        }

        return result;
    }

    private static LiveBattleSnapshot CreateSampleSnapshot(bool isMovedLeft)
    {
        const float gridH = 288f / 22f;
        LiveNoteSnapshot Note(LiveTeamSide side, int lane, bool hasUnit, bool dead, int ct, int stun, int moveStatus, params LiveStatusEffectSnapshot[] fx) =>
            new(side, lane, hasUnit, dead, lane + 100, $"{side}{lane + 1}", 1, 1, ct, stun, moveStatus, 0, false, 1000, 1000,
                HasViewPosition: true, ViewPositionX: 0f,
                ViewPositionY: (side == LiveTeamSide.Enemy ? 1f : -1f) * ct * gridH,
                ViewGridHeight: gridH, StatusEffects: fx);

        var enemies = new[]
        {
            Note(LiveTeamSide.Enemy, 0, true, false, 23, 0, 1),
            Note(LiveTeamSide.Enemy, 1, true, true, 10, 0, 1),   // dead -> hidden
            Note(LiveTeamSide.Enemy, 2, true, false, 12, 5, 1),  // stunned -> displays pure 12, unified ticks 17
            Note(LiveTeamSide.Enemy, 3, false, false, 15, 0, 1), // empty -> hidden
            Note(LiveTeamSide.Enemy, 4, true, false, 0, 0, 2)    // arrived -> displays 0
        };

        var players = new[]
        {
            Note(LiveTeamSide.Player, 0, true, false, 0, 0, 2),
            Note(LiveTeamSide.Player, 1, false, false, 10, 0, 1),
            Note(LiveTeamSide.Player, 2, false, false, 10, 0, 1),
            Note(LiveTeamSide.Player, 3, true, false, 7, 0, 1, new LiveStatusEffectSnapshot(1, 30021, 1, 10, 10, 1, 0)), // speed +1 => 2/tick => 4 ticks
            Note(LiveTeamSide.Player, 4, false, false, 10, 0, 1)
        };

        return new LiveBattleSnapshot(
            CapturedAtUtc: DateTimeOffset.UtcNow,
            BattleMode: 1,
            Wave: 1,
            TurnCount: 15,
            MaxTurnCount: 100,
            Scene: 9,
            EndStatus: 0,
            Timeline: new LiveTimelineViewState(IsActive: true, IsMovedLeft: isMovedLeft),
            Player: new LiveTeamSnapshot(LiveTeamSide.Player, 90942, 90942, 360, 0, 0, 300, 10, 10, players),
            Enemy: new LiveTeamSnapshot(LiveTeamSide.Enemy, 28556050, 30000000, 100, 0, 0, 300, 10, 10, enemies));
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
