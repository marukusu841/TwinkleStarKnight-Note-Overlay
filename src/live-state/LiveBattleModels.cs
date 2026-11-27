namespace TskBattle.LiveState;

public enum LiveTeamSide
{
    Player = 0,
    Enemy = 1
}

public enum LiveNoteMoveStatus
{
    None = 0,
    Move = 1,
    Action = 2,
    Wait = 3
}

public enum LiveConnectionState
{
    WaitingForGame = 0,
    ResolvingMetadata = 1,
    WaitingForBattle = 2,
    InBattle = 3,
    MetadataMismatch = 4,
    Error = 5
}

public sealed record LiveStatusEffectSnapshot(
    int Id,
    int Type,
    int TimeType,
    int Time,
    int TimeMax,
    int Sv1,
    int Sv2);

public sealed record LiveNoteSnapshot(
    LiveTeamSide Side,
    int Lane,
    bool HasUnit,
    bool IsDead,
    int UnitId,
    string CharacterName,
    int Attribute,
    int Role,
    int NoteCount,
    int StunWt,
    int NoteMoveStatus,
    int NoteStatus,
    bool IsCharmNow,
    long CurrentHp,
    long MaxHp,
    bool HasViewPosition,
    float ViewPositionX,
    float ViewPositionY,
    float ViewGridHeight,
    IReadOnlyList<LiveStatusEffectSnapshot> StatusEffects,
    bool HasShadowPreview = false,
    int ShadowNoteCount = 0,
    float ShadowViewPositionY = 0f,
    bool ShadowIsCharge = false)
{
    public const int ScreenGridMax = 22;
    public const int GridMax = 30;
    public const float ScreenLaneHeight = 288f;

    public bool IsVisibleOnTimeline => HasUnit && !IsDead;

    /// <summary>Pure CT distance shown on the character badge (0 at ACT line, 1..30 along/beyond the lane).</summary>
    public int DisplayCt => Math.Max(0, NoteCount);

    public int ShadowDisplayCt => Math.Max(0, ShadowNoteCount);

    public int EffectiveCtWithStun => Math.Max(0, NoteCount) + Math.Max(0, StunWt);

    public bool IsArrived => NoteCount <= 0 && NoteMoveStatus == (int)LiveNoteMoveStatus.Action && StunWt <= 0;

    public bool IsOffScreen => NoteCount > ScreenGridMax;

    /// <summary>
    /// Signed Unity Canvas Y offset from the team's ACT anchor (Enemy: 0..+288 up; Player: 0..-288 down),
    /// mirroring TSKBattleNoteView.OffSetNotePosition clamping at +/-288 when noteCount >= 23.
    /// </summary>
    public float VisualOffsetY => ComputeClampedVisualOffsetY(HasViewPosition, ViewPositionY, NoteCount);

    public float ShadowVisualOffsetY => ComputeClampedVisualOffsetY(HasShadowPreview && float.IsFinite(ShadowViewPositionY), ShadowViewPositionY, ShadowNoteCount);

    private float ComputeClampedVisualOffsetY(bool hasPosition, float rawPosY, int count)
    {
        if (hasPosition && float.IsFinite(rawPosY))
        {
            if (Math.Abs(rawPosY) >= ScreenLaneHeight && count > ScreenGridMax)
            {
                return Side == LiveTeamSide.Enemy ? ScreenLaneHeight : -ScreenLaneHeight;
            }

            return Math.Clamp(rawPosY, -ScreenLaneHeight, ScreenLaneHeight);
        }

        float gridHeight = ViewGridHeight > 0.1f ? ViewGridHeight : ScreenLaneHeight / ScreenGridMax;
        float distance = Math.Min(ScreenLaneHeight, Math.Max(0, count) * gridHeight);
        return Side == LiveTeamSide.Enemy ? distance : -distance;
    }
}

public sealed record LiveTeamSnapshot(
    LiveTeamSide Side,
    long Hp,
    long MaxHp,
    int ExGauge,
    int SkillReserve,
    int FieldReserve,
    int MaxExGauge,
    int StunGauge,
    int MaxStunGauge,
    IReadOnlyList<LiveNoteSnapshot> Notes)
{
    public int TotalExGauge => unchecked(ExGauge + (SkillReserve + FieldReserve) * 100);
}

public sealed record LiveTimelineViewState(
    bool IsActive,
    bool IsMovedLeft)
{
    public const float ShiftedOffsetX = -260f;
    public float TargetOffsetX => IsMovedLeft ? ShiftedOffsetX : 0f;
}

public sealed record LiveBattleSnapshot(
    DateTimeOffset CapturedAtUtc,
    int BattleMode,
    int Wave,
    int TurnCount,
    int MaxTurnCount,
    int Scene,
    int EndStatus,
    LiveTimelineViewState Timeline,
    LiveTeamSnapshot Player,
    LiveTeamSnapshot Enemy)
{
    // TSKBattleMain.MainScene: Retire = 26, TimeOver = 27, End = 28.
    public bool IsBattleActive => EndStatus == 0 && Scene is not (26 or 27 or 28);

    public bool ShouldDisplayTimelineOverlay => IsBattleActive && Timeline.IsActive;
}

public sealed record LiveReaderStatus(
    LiveConnectionState State,
    string Message,
    int? ProcessId = null,
    long WindowHandle = 0,
    string? DiagnosticSummary = null);

public interface ILiveBattleSource : IDisposable
{
    LiveReaderStatus Status { get; }
    LiveBattleSnapshot? LatestSnapshot { get; }
    event Action<LiveReaderStatus>? StatusChanged;
    event Action<LiveBattleSnapshot?>? SnapshotChanged;
    LiveBattleSnapshot? Poll();
}
