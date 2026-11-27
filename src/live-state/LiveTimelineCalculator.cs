namespace TskBattle.LiveState;

public sealed record LayoutCalibration(
    float OffsetX = 0f,
    float OffsetY = 0f,
    float BadgeScale = 1f)
{
    public static readonly LayoutCalibration Default = new();
}

/// <summary>
/// Reference layout of the battle timeline in Unity's 1280x720 Canvas space.
/// Lane centers are 440..840 when centered (isMove == false) and shift by -260 to 180..580 once ActionCommand starts.
/// </summary>
public sealed record BattleCanvasLayout(
    float ReferenceWidth = 1280f,
    float ReferenceHeight = 720f,
    float CenterLaneX = 640f,
    float LaneSpacing = 100f,
    float EnemyActCenterY = 344f,
    float PlayerActCenterY = 376f,
    float BadgeOffsetX = 32f,
    float BadgeOffsetY = -10f,
    float BadgeRadius = 11.5f)
{
    public static readonly BattleCanvasLayout Default = new();

    public float GetLaneCenterX(int lane, float timelineShiftX)
    {
        float relativeLane = (lane - 2) * LaneSpacing;
        return CenterLaneX + relativeLane + timelineShiftX;
    }

    public float GetNoteCenterY(LiveTeamSide side, float visualOffsetY)
    {
        // Unity Canvas Y goes up while Win32 client Y goes down.
        float anchorY = side == LiveTeamSide.Enemy ? EnemyActCenterY : PlayerActCenterY;
        return anchorY - visualOffsetY;
    }

    public (float X, float Y, float Scale) ProjectToClient(
        float canvasX,
        float canvasY,
        int clientWidth,
        int clientHeight,
        LayoutCalibration? calibration = null)
    {
        if (clientWidth <= 0 || clientHeight <= 0)
        {
            return (0f, 0f, 1f);
        }

        float scale = Math.Min(clientWidth / ReferenceWidth, clientHeight / ReferenceHeight);
        float originX = (clientWidth - ReferenceWidth * scale) * 0.5f;
        float originY = (clientHeight - ReferenceHeight * scale) * 0.5f;
        var cal = calibration ?? LayoutCalibration.Default;

        float x = originX + (canvasX + cal.OffsetX) * scale;
        float y = originY + (canvasY + cal.OffsetY) * scale;
        return (x, y, scale);
    }
}

public sealed record LiveNoteBadgeInfo(
    LiveTeamSide Side,
    int Lane,
    int RawCt,
    int StunWt,
    string DisplayText,
    float CanvasX,
    float CanvasY,
    bool IsArrived,
    bool IsOffScreen,
    bool IsStunned,
    bool IsShadowPreview = false,
    bool IsChargePreview = false);

/// <summary>
/// Precomputed entry for the future unified-axis comparison UI (sorting allies and enemies on one CT scale).
/// </summary>
public sealed record LiveUnifiedTimelineEntry(
    LiveTeamSide Side,
    int Lane,
    string Name,
    int RawCt,
    int StunWt,
    int EffectiveTicksToArrival,
    int MoveSpeed,
    bool IsMoveBlocked,
    bool IsReverse,
    bool IsStationaryMode,
    bool IsArrived,
    bool IsWaiting);

public static class LiveTimelineCalculator
{
    /// <summary>
    /// Computes top-right circular badge coordinates for every live note.
    /// Displays pure NoteCount (0 at ACT line, 1..30 along/beyond the timeline), matching the user's specification.
    /// </summary>
    public static IReadOnlyList<LiveNoteBadgeInfo> BuildNoteBadges(
        LiveBattleSnapshot snapshot,
        BattleCanvasLayout? layout = null,
        float? currentTimelineShiftX = null)
    {
        var spec = layout ?? BattleCanvasLayout.Default;
        float shiftX = currentTimelineShiftX ?? snapshot.Timeline.TargetOffsetX;
        var result = new List<LiveNoteBadgeInfo>(10);

        AppendTeam(snapshot.Enemy.Notes);
        AppendTeam(snapshot.Player.Notes);
        return result;

        void AppendTeam(IReadOnlyList<LiveNoteSnapshot> notes)
        {
            foreach (var note in notes)
            {
                if (!note.IsVisibleOnTimeline || note.Lane is < 0 or > 4)
                {
                    continue;
                }

                float noteCenterX = spec.GetLaneCenterX(note.Lane, shiftX);
                float noteCenterY = spec.GetNoteCenterY(note.Side, note.VisualOffsetY);
                float badgeX = noteCenterX + spec.BadgeOffsetX;
                float badgeY = noteCenterY + spec.BadgeOffsetY;
                int ct = note.DisplayCt;

                result.Add(new LiveNoteBadgeInfo(
                    Side: note.Side,
                    Lane: note.Lane,
                    RawCt: ct,
                    StunWt: Math.Max(0, note.StunWt),
                    DisplayText: ct.ToString(),
                    CanvasX: badgeX,
                    CanvasY: badgeY,
                    IsArrived: ct == 0,
                    IsOffScreen: note.IsOffScreen,
                    IsStunned: note.StunWt > 0));

                if (note.HasShadowPreview)
                {
                    int shadowCt = note.ShadowDisplayCt;
                    float shadowCenterY = spec.GetNoteCenterY(note.Side, note.ShadowVisualOffsetY);
                    float shadowBadgeX = noteCenterX + spec.BadgeOffsetX;
                    float shadowBadgeY = shadowCenterY + spec.BadgeOffsetY;

                    bool overlapsReal = Math.Abs(shadowBadgeY - badgeY) < 16f;
                    if (overlapsReal && shadowCt == ct)
                    {
                        continue;
                    }

                    if (overlapsReal)
                    {
                        // Both badges are clamped at +/-288 (e.g. 25 -> knocked back to 27): nudge shadow beside real badge.
                        shadowBadgeX += spec.BadgeRadius * 2.15f;
                    }

                    result.Add(new LiveNoteBadgeInfo(
                        Side: note.Side,
                        Lane: note.Lane,
                        RawCt: shadowCt,
                        StunWt: 0,
                        DisplayText: shadowCt.ToString(),
                        CanvasX: shadowBadgeX,
                        CanvasY: shadowBadgeY,
                        IsArrived: shadowCt == 0,
                        IsOffScreen: shadowCt > LiveNoteSnapshot.ScreenGridMax,
                        IsStunned: false,
                        IsShadowPreview: true,
                        IsChargePreview: note.ShadowIsCharge));
                }
            }
        }
    }

    /// <summary>
    /// Computes a unified ally+enemy arrival schedule on a single axis, ready for the future comparison panel.
    /// Mirrors NoteMovementRules movement modifiers (stun, paralysis/frostbite/sleep/charm, reverse, speed buffs, stationary mode).
    /// </summary>
    public static IReadOnlyList<LiveUnifiedTimelineEntry> BuildUnifiedTimeline(LiveBattleSnapshot snapshot)
    {
        var entries = new List<LiveUnifiedTimelineEntry>(10);
        AppendTeam(snapshot.Player.Notes, snapshot.BattleMode);
        AppendTeam(snapshot.Enemy.Notes, snapshot.BattleMode);

        entries.Sort(static (a, b) =>
        {
            int c = a.EffectiveTicksToArrival.CompareTo(b.EffectiveTicksToArrival);
            if (c != 0) return c;
            c = a.RawCt.CompareTo(b.RawCt);
            if (c != 0) return c;
            c = a.Side.CompareTo(b.Side);
            return c != 0 ? c : a.Lane.CompareTo(b.Lane);
        });
        return entries;

        void AppendTeam(IReadOnlyList<LiveNoteSnapshot> notes, int battleMode)
        {
            foreach (var note in notes)
            {
                if (!note.IsVisibleOnTimeline || note.Lane is < 0 or > 4)
                {
                    continue;
                }

                bool stationary = note.Side == LiveTeamSide.Enemy && battleMode is 4 or 6;
                bool blocked = note.IsCharmNow || note.StatusEffects.Any(e => e.Type is 501 or 508 or 443 or 413);
                bool reverse = note.StatusEffects.Any(e => e.Type == 427);
                int speed = ComputeMoveSpeed(note.StatusEffects);
                int rawCt = note.DisplayCt;
                int stunWt = Math.Max(0, note.StunWt);

                int ticks;
                if (rawCt == 0 && stunWt == 0)
                {
                    ticks = 0;
                }
                else if (stationary || reverse)
                {
                    ticks = int.MaxValue;
                }
                else
                {
                    int moveTicks = (rawCt + speed - 1) / speed;
                    int ccDelay = blocked ? ComputeBlockingDelay(note.StatusEffects) : 0;
                    ticks = moveTicks + stunWt + ccDelay;
                }

                string label = string.IsNullOrWhiteSpace(note.CharacterName)
                    ? $"{(note.Side == LiveTeamSide.Player ? "P" : "E")}{note.Lane + 1}"
                    : note.CharacterName;

                entries.Add(new LiveUnifiedTimelineEntry(
                    Side: note.Side,
                    Lane: note.Lane,
                    Name: label,
                    RawCt: rawCt,
                    StunWt: stunWt,
                    EffectiveTicksToArrival: ticks,
                    MoveSpeed: speed,
                    IsMoveBlocked: blocked,
                    IsReverse: reverse,
                    IsStationaryMode: stationary,
                    IsArrived: note.IsArrived,
                    IsWaiting: note.NoteMoveStatus == (int)LiveNoteMoveStatus.Wait));
            }
        }
    }

    private static int ComputeMoveSpeed(IReadOnlyList<LiveStatusEffectSnapshot> effects)
    {
        int amount = 1;
        foreach (var effect in effects)
        {
            if (effect.Type == 30016)
            {
                amount = unchecked(effect.Sv2 + 1);
                break;
            }
        }

        foreach (var effect in effects)
        {
            if (effect.Type == 30021)
            {
                amount = unchecked(amount + effect.Sv1);
                break;
            }
        }

        return Math.Max(1, amount);
    }

    private static int ComputeBlockingDelay(IReadOnlyList<LiveStatusEffectSnapshot> effects)
    {
        int maxBlockingCt = 0;
        foreach (var effect in effects)
        {
            if (effect.Type is 501 or 508 or 443 or 413 && effect.Time > maxBlockingCt)
            {
                maxBlockingCt = effect.Time;
            }
        }

        return maxBlockingCt;
    }
}
