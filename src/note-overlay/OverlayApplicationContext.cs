using System.Diagnostics;
using System.Drawing.Drawing2D;
using TskBattle.LiveReader;
using TskBattle.LiveState;

namespace TskBattle.TurnOverlay;

internal sealed class OverlayApplicationContext : ApplicationContext
{
    private const int ActivePollIntervalMs = 25;
    private const int IdlePollIntervalMs = 250;
    private const float TweenDurationSec = 0.20f;

    private readonly string settingsPath;
    private readonly OverlaySettings settings;
    private readonly BattleCanvasLayout layout = BattleCanvasLayout.Default;
    private readonly ILiveBattleSource source;
    private readonly LayeredOverlayWindow overlay;
    private readonly IOverlayLayer[] layers;
    private readonly NotifyIcon trayIcon;
    private readonly Icon appIcon;
    private readonly ToolStripMenuItem statusItem;
    private readonly ToolStripMenuItem toggleItem;
    private readonly ToolStripMenuItem languageMenu;
    private readonly Dictionary<UiLanguage, ToolStripMenuItem> languageItems = [];
    private readonly ToolStripMenuItem settingsItem;
    private readonly ToolStripMenuItem exitItem;
    private readonly System.Windows.Forms.Timer tickTimer;
    private readonly Stopwatch clock = Stopwatch.StartNew();

    private UiStrings strings;
    private CalibrationForm? calibrationForm;
    private long lastTickMs;
    private float currentShiftX;
    private float currentAlpha;
    private bool shiftInitialized;
    private bool disposed;

    public OverlayApplicationContext(string? workDir, string? expectedGameDirectory = null)
    {
        settingsPath = OverlaySettings.ResolveSettingsFilePath(workDir);
        settings = OverlaySettings.LoadFromPath(settingsPath);
        strings = UiLocalization.Get(settings.Language);
        source = new ReadOnlyLiveBattleSource(expectedGameDirectory);
        overlay = new LayeredOverlayWindow();
        layers = [new NoteCtBadgeLayer()];

        appIcon = LoadAppIcon();
        statusItem = new ToolStripMenuItem { Enabled = false };
        toggleItem = new ToolStripMenuItem { Checked = settings.OverlayEnabled, CheckOnClick = true };
        toggleItem.CheckedChanged += (_, _) =>
        {
            settings.OverlayEnabled = toggleItem.Checked;
            settings.SaveToPath(settingsPath);
            if (!settings.OverlayEnabled)
            {
                overlay.HideOverlay();
            }
        };

        languageMenu = new ToolStripMenuItem();
        foreach (var opt in UiLocalization.Options)
        {
            var langItem = new ToolStripMenuItem(opt.NativeName);
            var captured = opt.Language;
            langItem.Click += (_, _) => SetLanguage(captured);
            languageItems[captured] = langItem;
            languageMenu.DropDownItems.Add(langItem);
        }

        settingsItem = new ToolStripMenuItem();
        settingsItem.Click += (_, _) => OpenCalibration();

        exitItem = new ToolStripMenuItem();
        exitItem.Click += (_, _) => ExitThread();

        var menu = new ContextMenuStrip();
        menu.Items.Add(statusItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(toggleItem);
        menu.Items.Add(languageMenu);
        menu.Items.Add(settingsItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(exitItem);

        trayIcon = new NotifyIcon
        {
            Icon = appIcon,
            ContextMenuStrip = menu,
            Visible = true
        };
        trayIcon.DoubleClick += (_, _) => OpenCalibration();

        lastTickMs = clock.ElapsedMilliseconds;
        tickTimer = new System.Windows.Forms.Timer { Interval = IdlePollIntervalMs };
        tickTimer.Tick += (_, _) => OnTick();

        ApplyLanguageToTray(UiLocalization.ParseLanguage(settings.Language));

        source.StatusChanged += OnStatusChanged;
        OnStatusChanged(source.Status);

        tickTimer.Start();
    }

    public void SetLanguage(UiLanguage language)
    {
        settings.Language = UiLocalization.ToCode(language);
        settings.SaveToPath(settingsPath);
        ApplyLanguageToTray(language);
        if (calibrationForm is { IsDisposed: false })
        {
            calibrationForm.ApplyLanguage(language);
        }
    }

    private void ApplyLanguageToTray(UiLanguage language)
    {
        strings = UiLocalization.Get(language);
        toggleItem.Text = strings.MenuShowOverlay;
        languageMenu.Text = strings.MenuLanguage;
        settingsItem.Text = strings.MenuSettingsAndDiagnostics;
        exitItem.Text = strings.MenuExit;

        foreach (var (lang, item) in languageItems)
        {
            item.Checked = lang == language;
        }

        RefreshStatusText(source.Status, source.LatestSnapshot);
    }

    private void OnStatusChanged(LiveReaderStatus status)
    {
        RefreshStatusText(status, source.LatestSnapshot);
        tickTimer.Interval = status.State == LiveConnectionState.InBattle ? ActivePollIntervalMs : IdlePollIntervalMs;
    }

    private void RefreshStatusText(LiveReaderStatus status, LiveBattleSnapshot? snapshot)
    {
        string formatted = UiLocalization.FormatStatusMessage(strings, status, snapshot);
        statusItem.Text = $"{strings.MenuStatusPrefix}: {formatted}";
        trayIcon.Text = UiLocalization.FormatTrayTooltip(strings, status, snapshot);
    }

    private void OnTick()
    {
        if (disposed)
        {
            return;
        }

        long nowMs = clock.ElapsedMilliseconds;
        float dt = Math.Clamp((nowMs - lastTickMs) / 1000f, 0.001f, 0.25f);
        lastTickMs = nowMs;

        var snapshot = source.Poll();
        var status = source.Status;

        if (status.State == LiveConnectionState.InBattle && snapshot is not null)
        {
            RefreshStatusText(status, snapshot);
        }

        if (!settings.OverlayEnabled || snapshot is null || !snapshot.IsBattleActive || status.WindowHandle == 0)
        {
            shiftInitialized = false;
            currentAlpha = 0f;
            overlay.HideOverlay();
            return;
        }

        if (settings.OnlyWhenGameFocused && !ReadOnlyLiveBattleSource.IsGameForeground(status.WindowHandle))
        {
            overlay.HideOverlay();
            return;
        }

        if (!ReadOnlyLiveBattleSource.TryGetGameClientBounds(status.WindowHandle, out int left, out int top, out int width, out int height, out _))
        {
            overlay.HideOverlay();
            return;
        }

        // Smoothly mirror TSKBattleTimeLine.Move() (0 <-> -260 over 0.2s) and SetActive() alpha fade (0.2s).
        float targetShiftX = snapshot.Timeline.TargetOffsetX;
        if (!shiftInitialized)
        {
            currentShiftX = targetShiftX;
            shiftInitialized = true;
        }
        else if (targetShiftX == 0f)
        {
            currentShiftX = 0f;
        }
        else
        {
            float shiftStep = Math.Abs(LiveTimelineViewState.ShiftedOffsetX) * (dt / TweenDurationSec);
            currentShiftX = MoveTowards(currentShiftX, targetShiftX, shiftStep);
        }

        float targetAlpha = snapshot.ShouldDisplayTimelineOverlay ? 1f : 0f;
        float alphaStep = dt / TweenDurationSec;
        currentAlpha = MoveTowards(currentAlpha, targetAlpha, alphaStep);

        if (currentAlpha <= 0.01f)
        {
            overlay.HideOverlay();
            return;
        }

        var context = new OverlayRenderContext(
            Snapshot: snapshot,
            Layout: layout,
            Calibration: settings.ToCalibration(),
            ClientWidth: width,
            ClientHeight: height,
            CurrentTimelineShiftX: currentShiftX,
            GlobalAlpha: currentAlpha,
            Settings: settings);

        overlay.RenderFrame(left, top, width, height, g =>
        {
            foreach (var layer in layers)
            {
                if (layer.Enabled)
                {
                    layer.Render(g, context);
                }
            }
        });
    }

    private void OpenCalibration()
    {
        if (calibrationForm is { IsDisposed: false })
        {
            calibrationForm.Activate();
            return;
        }

        calibrationForm = new CalibrationForm(
            settings,
            updated => updated.SaveToPath(settingsPath),
            SetLanguage,
            () => (source.Status, source.LatestSnapshot),
            appIcon);
        calibrationForm.FormClosed += (_, _) => calibrationForm = null;
        calibrationForm.Show();
    }

    private static float MoveTowards(float current, float target, float maxDelta)
    {
        if (Math.Abs(target - current) <= maxDelta) return target;
        return current + Math.Sign(target - current) * maxDelta;
    }

    internal static Icon LoadAppIcon()
    {
        using var stream = typeof(OverlayApplicationContext).Assembly.GetManifestResourceStream("TskBattle.TurnOverlay.app.ico");
        if (stream is not null)
        {
            return new Icon(stream);
        }

        return BuildFallbackTrayIcon();
    }

    private static Icon BuildFallbackTrayIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var fill = new SolidBrush(Color.FromArgb(240, 22, 28, 42));
            using var pen = new Pen(Color.FromArgb(255, 102, 217, 255), 3f);
            using var font = new Font("Segoe UI", 13f, FontStyle.Bold, GraphicsUnit.Pixel);
            using var textBrush = new SolidBrush(Color.White);
            using var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.FillEllipse(fill, 3, 3, 26, 26);
            g.DrawEllipse(pen, 3, 3, 26, 26);
            g.DrawString("CT", font, textBrush, new RectangleF(1, 2, 30, 29), fmt);
        }

        nint hIcon = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(nint hIcon);

    protected override void Dispose(bool disposing)
    {
        if (disposed) return;
        disposed = true;
        if (disposing)
        {
            tickTimer.Stop();
            tickTimer.Dispose();
            calibrationForm?.Close();
            calibrationForm?.Dispose();
            overlay.HideOverlay();
            overlay.Dispose();
            source.Dispose();
            trayIcon.Visible = false;
            trayIcon.Dispose();
            appIcon.Dispose();
        }

        base.Dispose(disposing);
    }
}
