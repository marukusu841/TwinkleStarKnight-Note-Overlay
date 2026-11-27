using System.Text.Json;
using TskBattle.LiveState;

namespace TskBattle.TurnOverlay;

public sealed class OverlaySettings
{
    public string Language { get; set; } = UiLocalization.ToCode(UiLocalization.DetectDefaultLanguage());
    public bool OverlayEnabled { get; set; } = true;
    public bool OnlyWhenGameFocused { get; set; } = false;
    public float OffsetX { get; set; } = 0f;
    public float OffsetY { get; set; } = 0f;
    public float BadgeScale { get; set; } = 1.0f;
    public float BadgeOpacity { get; set; } = 0.94f;
    public bool ShowZeroBadge { get; set; } = true;
    public bool ShowShadowBadges { get; set; } = true;

    public LayoutCalibration ToCalibration() => new(OffsetX, OffsetY, Math.Clamp(BadgeScale, 0.5f, 2.0f));

    public OverlaySettings Clone() => new()
    {
        Language = Language,
        OverlayEnabled = OverlayEnabled,
        OnlyWhenGameFocused = OnlyWhenGameFocused,
        OffsetX = OffsetX,
        OffsetY = OffsetY,
        BadgeScale = BadgeScale,
        BadgeOpacity = BadgeOpacity,
        ShowZeroBadge = ShowZeroBadge,
        ShowShadowBadges = ShowShadowBadges
    };

    public static string ResolveSettingsFilePath(string? workDir)
    {
        if (!string.IsNullOrWhiteSpace(workDir))
        {
            return Path.Combine(workDir, "data", "turn-overlay", "settings.json");
        }

        string exeDir = AppContext.BaseDirectory;
        if (!string.IsNullOrWhiteSpace(exeDir))
        {
            return Path.Combine(exeDir, "note-overlay-settings.json");
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "TwinkleStarKnightNoteOverlay",
            "settings.json");
    }

    public static OverlaySettings LoadFromPath(string settingsPath)
    {
        if (!File.Exists(settingsPath))
        {
            return new OverlaySettings();
        }

        try
        {
            var loaded = JsonSerializer.Deserialize<OverlaySettings>(File.ReadAllText(settingsPath));
            if (loaded is null)
            {
                return new OverlaySettings();
            }

            loaded.Language = UiLocalization.ToCode(UiLocalization.ParseLanguage(loaded.Language));
            loaded.BadgeScale = Math.Clamp(loaded.BadgeScale, 0.5f, 2.0f);
            loaded.BadgeOpacity = Math.Clamp(loaded.BadgeOpacity, 0.35f, 1.0f);
            loaded.OffsetX = Math.Clamp(loaded.OffsetX, -200f, 200f);
            loaded.OffsetY = Math.Clamp(loaded.OffsetY, -200f, 200f);
            return loaded;
        }
        catch
        {
            return new OverlaySettings();
        }
    }

    public static OverlaySettings Load(string? workDir) => LoadFromPath(ResolveSettingsFilePath(workDir));

    public void SaveToPath(string settingsPath)
    {
        try
        {
            WriteJson(settingsPath);
        }
        catch
        {
            // If running standalone from a read-only folder (e.g. Program Files), fall back to LocalAppData.
            string fallback = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "TwinkleStarKnightNoteOverlay",
                "settings.json");
            if (!string.Equals(settingsPath, fallback, StringComparison.OrdinalIgnoreCase))
            {
                try { WriteJson(fallback); } catch { }
            }
        }
    }

    public void Save(string? workDir) => SaveToPath(ResolveSettingsFilePath(workDir));

    private void WriteJson(string path)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(path, json + Environment.NewLine);
    }
}
