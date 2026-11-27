using System.Text;
using TskBattle.LiveState;

namespace TskBattle.TurnOverlay;

internal sealed class CalibrationForm : Form
{
    private readonly OverlaySettings settings;
    private readonly Action<OverlaySettings> onChanged;
    private readonly Action<UiLanguage> onLanguageSelected;
    private readonly Func<(LiveReaderStatus Status, LiveBattleSnapshot? Snapshot)> readDiagnostics;
    private readonly ComboBox languageCombo;
    private readonly NumericUpDown offsetX;
    private readonly NumericUpDown offsetY;
    private readonly NumericUpDown badgeScale;
    private readonly NumericUpDown badgeOpacity;
    private readonly CheckBox onlyWhenFocused;
    private readonly CheckBox showZeroBadge;
    private readonly CheckBox showShadowBadges;
    private readonly Button resetButton;
    private readonly Button copyButton;
    private readonly Label languageLabel;
    private readonly Label offsetXLabel;
    private readonly Label offsetYLabel;
    private readonly Label badgeScaleLabel;
    private readonly Label badgeOpacityLabel;
    private readonly TextBox diagnosticsBox;
    private readonly System.Windows.Forms.Timer refreshTimer;
    private UiStrings strings;
    private bool syncing;

    public CalibrationForm(
        OverlaySettings settings,
        Action<OverlaySettings> onChanged,
        Action<UiLanguage> onLanguageSelected,
        Func<(LiveReaderStatus Status, LiveBattleSnapshot? Snapshot)> readDiagnostics,
        Icon? appIcon = null)
    {
        this.settings = settings;
        this.onChanged = onChanged;
        this.onLanguageSelected = onLanguageSelected;
        this.readDiagnostics = readDiagnostics;
        strings = UiLocalization.Get(settings.Language);

        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;
        ClientSize = new Size(500, 480);
        if (appIcon is not null)
        {
            Icon = appIcon;
            ShowIcon = true;
        }

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(12),
            ColumnCount = 2,
            RowCount = 10
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 180));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < 8; i++) root.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(root);

        languageCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 170,
            Anchor = AnchorStyles.Left
        };
        foreach (var opt in UiLocalization.Options)
        {
            languageCombo.Items.Add(opt);
        }

        offsetX = CreateNumeric(-200, 200, 1, 0.5m);
        offsetY = CreateNumeric(-200, 200, 1, 0.5m);
        badgeScale = CreateNumeric(0.5m, 2.0m, 2, 0.05m);
        badgeOpacity = CreateNumeric(0.35m, 1.0m, 2, 0.05m);
        onlyWhenFocused = new CheckBox { AutoSize = true, Dock = DockStyle.Fill };
        showZeroBadge = new CheckBox { AutoSize = true, Dock = DockStyle.Fill };
        showShadowBadges = new CheckBox { AutoSize = true, Dock = DockStyle.Fill };

        languageLabel = AddRow(root, 0, languageCombo);
        offsetXLabel = AddRow(root, 1, offsetX);
        offsetYLabel = AddRow(root, 2, offsetY);
        badgeScaleLabel = AddRow(root, 3, badgeScale);
        badgeOpacityLabel = AddRow(root, 4, badgeOpacity);
        root.Controls.Add(onlyWhenFocused, 0, 5);
        root.SetColumnSpan(onlyWhenFocused, 2);
        root.Controls.Add(showZeroBadge, 0, 6);
        root.SetColumnSpan(showZeroBadge, 2);
        root.Controls.Add(showShadowBadges, 0, 7);
        root.SetColumnSpan(showShadowBadges, 2);

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight };
        resetButton = new Button { AutoSize = true };
        copyButton = new Button { AutoSize = true };
        resetButton.Click += (_, _) =>
        {
            var defaults = new OverlaySettings();
            settings.OffsetX = defaults.OffsetX;
            settings.OffsetY = defaults.OffsetY;
            settings.BadgeScale = defaults.BadgeScale;
            settings.BadgeOpacity = defaults.BadgeOpacity;
            settings.OnlyWhenGameFocused = defaults.OnlyWhenGameFocused;
            settings.ShowZeroBadge = defaults.ShowZeroBadge;
            settings.ShowShadowBadges = defaults.ShowShadowBadges;
            SyncFromSettings();
            onChanged(settings);
        };
        buttons.Controls.Add(resetButton);
        buttons.Controls.Add(copyButton);
        root.Controls.Add(buttons, 0, 8);
        root.SetColumnSpan(buttons, 2);

        diagnosticsBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Font = new Font("Consolas", 8.5f),
            BackColor = Color.FromArgb(245, 247, 250)
        };
        root.Controls.Add(diagnosticsBox, 0, 9);
        root.SetColumnSpan(diagnosticsBox, 2);

        copyButton.Click += (_, _) =>
        {
            if (!string.IsNullOrEmpty(diagnosticsBox.Text))
            {
                Clipboard.SetText(diagnosticsBox.Text);
            }
        };

        ApplyLanguage(UiLocalization.ParseLanguage(settings.Language));
        SyncFromSettings();

        languageCombo.SelectedIndexChanged += (_, _) =>
        {
            if (syncing || languageCombo.SelectedItem is not UiLanguageOption opt) return;
            onLanguageSelected(opt.Language);
        };
        offsetX.ValueChanged += (_, _) => PushChange();
        offsetY.ValueChanged += (_, _) => PushChange();
        badgeScale.ValueChanged += (_, _) => PushChange();
        badgeOpacity.ValueChanged += (_, _) => PushChange();
        onlyWhenFocused.CheckedChanged += (_, _) => PushChange();
        showZeroBadge.CheckedChanged += (_, _) => PushChange();
        showShadowBadges.CheckedChanged += (_, _) => PushChange();

        refreshTimer = new System.Windows.Forms.Timer { Interval = 250 };
        refreshTimer.Tick += (_, _) => RefreshDiagnostics();
        refreshTimer.Start();
        RefreshDiagnostics();
    }

    public void ApplyLanguage(UiLanguage language)
    {
        strings = UiLocalization.Get(language);
        Font = new Font(strings.FontFamilyName, 9f);
        Text = strings.SettingsWindowTitle;
        languageLabel.Text = strings.LabelLanguage;
        offsetXLabel.Text = strings.LabelOffsetX;
        offsetYLabel.Text = strings.LabelOffsetY;
        badgeScaleLabel.Text = strings.LabelBadgeScale;
        badgeOpacityLabel.Text = strings.LabelBadgeOpacity;
        onlyWhenFocused.Text = strings.CheckOnlyWhenFocused;
        showZeroBadge.Text = strings.CheckShowZeroBadge;
        showShadowBadges.Text = strings.CheckShowShadowBadges;
        resetButton.Text = strings.ButtonResetDefaults;
        copyButton.Text = strings.ButtonCopyDiagnostics;

        syncing = true;
        try
        {
            for (int i = 0; i < languageCombo.Items.Count; i++)
            {
                if (languageCombo.Items[i] is UiLanguageOption opt && opt.Language == language)
                {
                    languageCombo.SelectedIndex = i;
                    break;
                }
            }
        }
        finally
        {
            syncing = false;
        }

        RefreshDiagnostics();
    }

    private void SyncFromSettings()
    {
        syncing = true;
        try
        {
            var lang = UiLocalization.ParseLanguage(settings.Language);
            for (int i = 0; i < languageCombo.Items.Count; i++)
            {
                if (languageCombo.Items[i] is UiLanguageOption opt && opt.Language == lang)
                {
                    languageCombo.SelectedIndex = i;
                    break;
                }
            }

            offsetX.Value = Math.Clamp((decimal)settings.OffsetX, offsetX.Minimum, offsetX.Maximum);
            offsetY.Value = Math.Clamp((decimal)settings.OffsetY, offsetY.Minimum, offsetY.Maximum);
            badgeScale.Value = Math.Clamp((decimal)settings.BadgeScale, badgeScale.Minimum, badgeScale.Maximum);
            badgeOpacity.Value = Math.Clamp((decimal)settings.BadgeOpacity, badgeOpacity.Minimum, badgeOpacity.Maximum);
            onlyWhenFocused.Checked = settings.OnlyWhenGameFocused;
            showZeroBadge.Checked = settings.ShowZeroBadge;
            showShadowBadges.Checked = settings.ShowShadowBadges;
        }
        finally
        {
            syncing = false;
        }
    }

    private void PushChange()
    {
        if (syncing) return;
        settings.OffsetX = (float)offsetX.Value;
        settings.OffsetY = (float)offsetY.Value;
        settings.BadgeScale = (float)badgeScale.Value;
        settings.BadgeOpacity = (float)badgeOpacity.Value;
        settings.OnlyWhenGameFocused = onlyWhenFocused.Checked;
        settings.ShowZeroBadge = showZeroBadge.Checked;
        settings.ShowShadowBadges = showShadowBadges.Checked;
        onChanged(settings);
    }

    private void RefreshDiagnostics()
    {
        var (status, snapshot) = readDiagnostics();
        var sb = new StringBuilder();
        sb.AppendLine($"{strings.DiagStatusLabel}: {status.State} - {UiLocalization.FormatStatusMessage(strings, status, snapshot)}");
        if (status.ProcessId is int pid)
        {
            sb.AppendLine($"PID: {pid} | HWND: 0x{status.WindowHandle:X}");
        }

        if (!string.IsNullOrWhiteSpace(status.DiagnosticSummary))
        {
            sb.AppendLine(status.DiagnosticSummary);
        }
        else if (status.State is LiveConnectionState.Error or LiveConnectionState.MetadataMismatch
                 && !string.IsNullOrWhiteSpace(status.Message))
        {
            sb.AppendLine(status.Message);
        }

        if (snapshot is not null)
        {
            sb.AppendLine($"Scene={snapshot.Scene}, Mode={snapshot.BattleMode}, Wave={snapshot.Wave}, Turn={snapshot.TurnCount}/{snapshot.MaxTurnCount}");
            sb.AppendLine($"{strings.DiagTimelineLabel}: Active={snapshot.Timeline.IsActive}, MovedLeft={snapshot.Timeline.IsMovedLeft}");
            sb.AppendLine($"{strings.DiagEnemyCtLabel}:  {FormatNotes(snapshot.Enemy.Notes)}");
            sb.AppendLine($"{strings.DiagPlayerCtLabel}: {FormatNotes(snapshot.Player.Notes)}");
        }

        string next = sb.ToString();
        if (diagnosticsBox.Text != next)
        {
            diagnosticsBox.Text = next;
        }
    }

    private static string FormatNotes(IReadOnlyList<LiveNoteSnapshot> notes) =>
        string.Join(" | ", notes.OrderBy(n => n.Lane).Select(n =>
            !n.IsVisibleOnTimeline
                ? $"L{n.Lane + 1}:-"
                : $"L{n.Lane + 1}:{n.DisplayCt}"
                  + (n.StunWt > 0 ? $"(S{n.StunWt})" : "")
                  + (n.HasShadowPreview ? $"->{n.ShadowDisplayCt}" : "")));

    private static NumericUpDown CreateNumeric(decimal min, decimal max, int decimals, decimal step) =>
        new()
        {
            Minimum = min,
            Maximum = max,
            DecimalPlaces = decimals,
            Increment = step,
            Width = 100,
            Anchor = AnchorStyles.Left
        };

    private static Label AddRow(TableLayoutPanel table, int row, Control control)
    {
        var label = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
        table.Controls.Add(label, 0, row);
        table.Controls.Add(control, 1, row);
        return label;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            refreshTimer.Stop();
            refreshTimer.Dispose();
        }

        base.Dispose(disposing);
    }
}
