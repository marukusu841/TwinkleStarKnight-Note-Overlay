using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using TskBattle.LiveState;

namespace TskBattle.LiveReader;

/// <summary>
/// Zero-hook, read-only live battle reader.
/// Discovers IL2CPP class/field layouts dynamically from runtime metadata and reads TSKBattleMain state via ReadProcessMemory.
/// </summary>
public sealed class ReadOnlyLiveBattleSource : ILiveBattleSource
{
    private static readonly string[] DefaultProcessNames = ["twinkle_starknightsX", "twinkle_starknights"];
    public static IReadOnlyList<string> SupportedProcessNames => DefaultProcessNames;
    private const int UnityObjectCachedPtrOffset = 0x10;
    // Verified from UnityPlayer.dll (Unity 2021.3.25f1): Component::get_gameObject (+0x30), GameObject::get_activeSelf (+0x56).
    private const int UnityNativeComponentGameObjectOffset = 0x30;
    private const int UnityNativeGameObjectActiveSelfOffset = 0x56;
    private const int ListItemsOffset = 0x10;
    private const int ListSizeOffset = 0x18;
    private const int ArrayLengthOffset = 0x18;
    private const int ArrayElementsOffset = 0x20;

    private readonly string? expectedGameDirectory;
    private readonly string[] processNames;
    private readonly TimeSpan scanRetryInterval;

    private ProcessMemoryReader? memory;
    private string? attachedGameDirectory;
    private string? attachedProcessName;
    private Il2CppRuntimeAbi? abi;
    private MetadataDiskIndex? diskMetadata;
    private long runtimeMetadataBase;
    private Dictionary<string, long>? cachedClassPointers;
    private DateTimeOffset nextFullClassScanUtc = DateTimeOffset.MinValue;
    private BattleFieldLayout? layout;
    private long activeBattleMainPtr;
    private long lastFinishedBattleMainPtr;
    private long lastSeenBattleSingletonPtr;
    private int singletonScanAttempts;
    private DateTimeOffset nextDiscoveryAttemptUtc = DateTimeOffset.MinValue;
    private DateTimeOffset nextBattleScanUtc = DateTimeOffset.MinValue;
    private DateTimeOffset nextWindowCheckUtc = DateTimeOffset.MinValue;
    private nint cachedWindowHandle;
    private bool disposed;

    public LiveReaderStatus Status { get; private set; } = new(LiveConnectionState.WaitingForGame, "Waiting for game (twinkle_starknights / X)");
    public LiveBattleSnapshot? LatestSnapshot { get; private set; }
    public BattleFieldLayout? ResolvedLayout => layout;
    public Il2CppRuntimeAbi? RuntimeAbi => abi;

    public event Action<LiveReaderStatus>? StatusChanged;
    public event Action<LiveBattleSnapshot?>? SnapshotChanged;

    public ReadOnlyLiveBattleSource(string? expectedGameDirectory = null, string? processName = null, TimeSpan? scanRetryInterval = null)
    {
        this.expectedGameDirectory = string.IsNullOrWhiteSpace(expectedGameDirectory) ? null : Path.GetFullPath(expectedGameDirectory);
        processNames = string.IsNullOrWhiteSpace(processName) ? DefaultProcessNames : [processName];
        this.scanRetryInterval = scanRetryInterval ?? TimeSpan.FromMilliseconds(900);
    }

    public LiveBattleSnapshot? Poll()
    {
        if (disposed)
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow;

        if (memory is null || memory.HasExited)
        {
            ResetConnection();
            if (!TryAttachToGame(now))
            {
                return null;
            }
        }

        if (now >= nextWindowCheckUtc || cachedWindowHandle == 0)
        {
            cachedWindowHandle = memory!.FindGameWindowHandle();
            nextWindowCheckUtc = now + TimeSpan.FromSeconds(1);
        }

        if (layout is null)
        {
            if (now < nextDiscoveryAttemptUtc)
            {
                return null;
            }

            nextDiscoveryAttemptUtc = now + scanRetryInterval;
            if (!TryResolveMetadata())
            {
                return null;
            }
        }

        if (activeBattleMainPtr != 0)
        {
            if (TryReadBattleSnapshot(activeBattleMainPtr, out var snapshot) && snapshot is not null && snapshot.IsBattleActive)
            {
                UpdateStatus(new LiveReaderStatus(
                    LiveConnectionState.InBattle,
                    $"In battle · Wave {snapshot.Wave} · Turn {snapshot.TurnCount}",
                    memory!.ProcessId,
                    cachedWindowHandle,
                    FormatDiagnosticSummary()));
                PublishSnapshot(snapshot);
                return snapshot;
            }

            // Battle ended, scene unloaded, or object recycled: keep pointer for zero-scan Rematch detection.
            lastFinishedBattleMainPtr = activeBattleMainPtr;
            activeBattleMainPtr = 0;
            PublishSnapshot(null);
            UpdateStatus(new LiveReaderStatus(
                LiveConnectionState.WaitingForBattle,
                "Waiting for battle",
                memory!.ProcessId,
                cachedWindowHandle,
                FormatDiagnosticSummary()));
            nextBattleScanUtc = now + TimeSpan.FromMilliseconds(500);
            return null;
        }

        // Fast zero-scan check: if player clicked Rematch/ReStart on the Result screen, the previous TSKBattleMain may reactivate.
        if (lastFinishedBattleMainPtr != 0)
        {
            if (IsValidActiveBattleMain(lastFinishedBattleMainPtr)
                && TryReadBattleSnapshot(lastFinishedBattleMainPtr, out var rematchSnapshot)
                && rematchSnapshot is not null && rematchSnapshot.IsBattleActive)
            {
                activeBattleMainPtr = lastFinishedBattleMainPtr;
                lastFinishedBattleMainPtr = 0;
                singletonScanAttempts = 0;
                UpdateStatus(new LiveReaderStatus(
                    LiveConnectionState.InBattle,
                    $"In battle · Wave {rematchSnapshot.Wave} · Turn {rematchSnapshot.TurnCount}",
                    memory!.ProcessId,
                    cachedWindowHandle,
                    FormatDiagnosticSummary()));
                PublishSnapshot(rematchSnapshot);
                return rematchSnapshot;
            }
        }

        // Zero-scan battle scene gate via SingletonMonoBehaviour<TSKBattleCameraManager / TSKBattleSkillEffectManager>.instance.
        // In lobby/menu/gacha/story, this reads only 24-48 bytes and skips all heap scanning (0% CPU).
        bool hasSingletonGate = layout!.BattleCameraSingletonClassPtr != 0 || layout.BattleSkillEffectSingletonClassPtr != 0;
        long gcHeapHintPtr = 0;
        if (hasSingletonGate)
        {
            if (!Il2CppMetadataResolver.TryReadLiveBattleSingleton(memory!, layout, abi!, out gcHeapHintPtr))
            {
                lastFinishedBattleMainPtr = 0;
                lastSeenBattleSingletonPtr = 0;
                singletonScanAttempts = 0;
                UpdateStatus(new LiveReaderStatus(
                    LiveConnectionState.WaitingForBattle,
                    "Waiting for battle",
                    memory!.ProcessId,
                    cachedWindowHandle,
                    FormatDiagnosticSummary()));
                return null;
            }

            if (gcHeapHintPtr != lastSeenBattleSingletonPtr)
            {
                // Fresh battle scene loaded! Trigger an immediate GC-proximity scan.
                lastSeenBattleSingletonPtr = gcHeapHintPtr;
                lastFinishedBattleMainPtr = 0;
                singletonScanAttempts = 0;
                nextBattleScanUtc = DateTimeOffset.MinValue;
            }
            else if (lastFinishedBattleMainPtr != 0)
            {
                // Still sitting on the post-battle Result screen of the same battle scene — no need to scan RAM.
                UpdateStatus(new LiveReaderStatus(
                    LiveConnectionState.WaitingForBattle,
                    "Waiting for battle",
                    memory!.ProcessId,
                    cachedWindowHandle,
                    FormatDiagnosticSummary()));
                return null;
            }
        }

        if (now >= nextBattleScanUtc)
        {
            TimeSpan retryDelay = hasSingletonGate
                ? singletonScanAttempts switch
                {
                    < 6 => TimeSpan.FromMilliseconds(450),
                    < 15 => TimeSpan.FromMilliseconds(1500),
                    _ => TimeSpan.FromMilliseconds(4000)
                }
                : TimeSpan.FromMilliseconds(3500);
            nextBattleScanUtc = now + retryDelay;
            singletonScanAttempts++;

            long found = FindActiveBattleMain(gcHeapHintPtr);
            if (found != 0 && TryReadBattleSnapshot(found, out var snapshot) && snapshot is not null && snapshot.IsBattleActive)
            {
                activeBattleMainPtr = found;
                lastFinishedBattleMainPtr = 0;
                singletonScanAttempts = 0;
                UpdateStatus(new LiveReaderStatus(
                    LiveConnectionState.InBattle,
                    $"In battle · Wave {snapshot.Wave} · Turn {snapshot.TurnCount}",
                    memory!.ProcessId,
                    cachedWindowHandle,
                    FormatDiagnosticSummary()));
                PublishSnapshot(snapshot);
                return snapshot;
            }

            UpdateStatus(new LiveReaderStatus(
                LiveConnectionState.WaitingForBattle,
                "Waiting for battle",
                memory!.ProcessId,
                cachedWindowHandle,
                FormatDiagnosticSummary()));
        }

        return null;
    }

    public static bool TryGetGameClientBounds(long hwnd, out int left, out int top, out int width, out int height, out bool minimized) =>
        ProcessMemoryReader.TryGetClientRectOnScreen((nint)hwnd, out left, out top, out width, out height, out minimized);

    public static bool IsGameForeground(long hwnd) => ProcessMemoryReader.IsWindowForeground((nint)hwnd);

    private bool TryAttachToGame(DateTimeOffset now)
    {
        if (now < nextDiscoveryAttemptUtc)
        {
            return false;
        }

        nextDiscoveryAttemptUtc = now + scanRetryInterval;
        Process? chosen = null;
        string? gameDir = null;
        string? dataFolder = null;
        string? exeFileName = null;

        foreach (string name in processNames)
        {
            foreach (var candidate in Process.GetProcessesByName(name))
            {
                string? exePath = null;
                try
                {
                    exePath = candidate.MainModule?.FileName;
                }
                catch
                {
                    candidate.Dispose();
                    continue;
                }

                if (string.IsNullOrWhiteSpace(exePath))
                {
                    candidate.Dispose();
                    continue;
                }

                string? dir = Path.GetDirectoryName(exePath);
                if (dir is null)
                {
                    candidate.Dispose();
                    continue;
                }

                if (expectedGameDirectory is not null && !string.Equals(Path.GetFullPath(dir), expectedGameDirectory, StringComparison.OrdinalIgnoreCase))
                {
                    candidate.Dispose();
                    continue;
                }

                if (chosen is null)
                {
                    chosen = candidate;
                    gameDir = dir;
                    exeFileName = Path.GetFileName(exePath);
                    dataFolder = Path.GetFileNameWithoutExtension(exePath) + "_Data";
                }
                else
                {
                    candidate.Dispose();
                }
            }
        }

        if (chosen is null || gameDir is null)
        {
            UpdateStatus(new LiveReaderStatus(LiveConnectionState.WaitingForGame, "Waiting for game (twinkle_starknights / X)"));
            PublishSnapshot(null);
            return false;
        }

        try
        {
            memory = ProcessMemoryReader.OpenReadOnly(chosen);
            attachedGameDirectory = gameDir;
            attachedProcessName = exeFileName;
            abi = Il2CppMetadataResolver.ProbeRuntimeAbi(gameDir);
            diskMetadata = Il2CppMetadataResolver.LoadDiskMetadataIndex(gameDir, dataFolder);
            cachedWindowHandle = memory.FindGameWindowHandle();
            runtimeMetadataBase = 0;
            layout = null;
            activeBattleMainPtr = 0;
            nextDiscoveryAttemptUtc = DateTimeOffset.MinValue;
            UpdateStatus(new LiveReaderStatus(
                LiveConnectionState.ResolvingMetadata,
                $"Attached (PID {memory.ProcessId}) · Resolving metadata",
                memory.ProcessId,
                cachedWindowHandle,
                attachedProcessName));
            return true;
        }
        catch (Exception ex)
        {
            chosen.Dispose();
            ResetConnection();
            UpdateStatus(new LiveReaderStatus(LiveConnectionState.Error, "Attach failed: " + ex.Message));
            return false;
        }
    }

    private bool TryResolveMetadata()
    {
        if (memory is null || diskMetadata is null || abi is null)
        {
            return false;
        }

        try
        {
            if (runtimeMetadataBase == 0)
            {
                runtimeMetadataBase = Il2CppMetadataResolver.FindRuntimeMetadataBase(memory, diskMetadata);
                if (runtimeMetadataBase == 0)
                {
                    UpdateStatus(new LiveReaderStatus(
                        LiveConnectionState.ResolvingMetadata,
                        "Waiting for runtime metadata",
                        memory.ProcessId,
                        cachedWindowHandle,
                        attachedProcessName));
                    return false;
                }
            }

            Dictionary<string, ResolvedClassLayout> classes;
            bool hasAllCorePointers = cachedClassPointers is not null
                && cachedClassPointers.ContainsKey("TSKBattleMain")
                && cachedClassPointers.ContainsKey("TSKBattleNote")
                && cachedClassPointers.ContainsKey("TSKBattleNoteView")
                && cachedClassPointers.ContainsKey("TSKBattleTimeLine");

            if (hasAllCorePointers)
            {
                // Zero-scan refresh: Il2CppClass* addresses never move; just re-read their ~3 KB headers
                // to check whether IL2CPP has lazily initialized `fields` when the first battle begins.
                classes = Il2CppMetadataResolver.RefreshCachedClasses(memory, diskMetadata, runtimeMetadataBase, cachedClassPointers!, abi);
            }
            else if (DateTimeOffset.UtcNow >= nextFullClassScanUtc)
            {
                classes = Il2CppMetadataResolver.DiscoverRuntimeClasses(memory, diskMetadata, runtimeMetadataBase, abi);
                if (classes.Count > 0)
                {
                    cachedClassPointers = classes.ToDictionary(kv => kv.Key, kv => kv.Value.ClassPointer, StringComparer.Ordinal);
                }

                nextFullClassScanUtc = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(4);
            }
            else
            {
                return false;
            }

            if (!Il2CppMetadataResolver.TryBindBattleLayout(classes, out var bound, out bool waitingForInit, out string? reason))
            {
                string diag = string.IsNullOrWhiteSpace(attachedProcessName)
                    ? $"meta=0x{runtimeMetadataBase:X}, classes={classes.Count}"
                    : $"{attachedProcessName} | meta=0x{runtimeMetadataBase:X}, classes={classes.Count}";
                if (!string.IsNullOrWhiteSpace(reason))
                {
                    diag += " | " + reason;
                }

                UpdateStatus(new LiveReaderStatus(
                    waitingForInit ? LiveConnectionState.WaitingForBattle : LiveConnectionState.MetadataMismatch,
                    reason ?? (waitingForInit ? "Waiting for battle" : "Metadata mismatch"),
                    memory.ProcessId,
                    cachedWindowHandle,
                    diag));
                return false;
            }

            layout = bound;
            UpdateStatus(new LiveReaderStatus(
                LiveConnectionState.WaitingForBattle,
                "Metadata resolved · Waiting for battle",
                memory.ProcessId,
                cachedWindowHandle,
                FormatDiagnosticSummary()));
            nextBattleScanUtc = DateTimeOffset.MinValue;
            return true;
        }
        catch (Exception ex)
        {
            UpdateStatus(new LiveReaderStatus(
                LiveConnectionState.Error,
                "Metadata resolution error: " + ex.Message,
                memory?.ProcessId,
                cachedWindowHandle,
                attachedProcessName));
            return false;
        }
    }

    private long FindActiveBattleMain(long gcHeapHintPtr)
    {
        if (memory is null || layout is null)
        {
            return 0;
        }

        long targetClass = layout.BattleMain.ClassPointer;
        var regions = memory.EnumerateReadableRegions(privateReadWriteOnly: true);

        // Prioritize Boehm GC heap blocks: exact hint region first, then <= 16 MB blocks ordered by proximity to gcHeapHintPtr,
        // leaving huge > 16 MB texture/WebView buffers for last.
        regions.Sort((a, b) =>
        {
            if (gcHeapHintPtr != 0)
            {
                bool aHasHint = gcHeapHintPtr >= a.BaseAddress && gcHeapHintPtr < a.BaseAddress + a.Size;
                bool bHasHint = gcHeapHintPtr >= b.BaseAddress && gcHeapHintPtr < b.BaseAddress + b.Size;
                if (aHasHint != bHasHint) return aHasHint ? -1 : 1;
            }

            bool aSmall = a.Size <= 16L * 1024 * 1024;
            bool bSmall = b.Size <= 16L * 1024 * 1024;
            if (aSmall != bSmall) return aSmall ? -1 : 1;

            if (gcHeapHintPtr != 0)
            {
                long aDist = Math.Abs(a.BaseAddress - gcHeapHintPtr);
                long bDist = Math.Abs(b.BaseAddress - gcHeapHintPtr);
                int cmp = aDist.CompareTo(bDist);
                if (cmp != 0) return cmp;
            }

            return a.Size.CompareTo(b.Size);
        });

        const int chunkBytes = 2 * 1024 * 1024;
        byte[] buffer = ArrayPool<byte>.Shared.Rent(chunkBytes);
        try
        {
            foreach (var region in regions)
            {
                for (long cursor = region.BaseAddress; cursor < region.BaseAddress + region.Size; cursor += chunkBytes)
                {
                    int toRead = (int)Math.Min(chunkBytes, region.BaseAddress + region.Size - cursor);
                    if (!memory.TryReadPartial(cursor, buffer.AsSpan(0, toRead), out int read) || read < 8)
                    {
                        continue;
                    }

                    ReadOnlySpan<long> qwords = MemoryMarshal.Cast<byte, long>(buffer.AsSpan(0, read & ~7));
                    for (int i = 0; i < qwords.Length; i++)
                    {
                        if (qwords[i] != targetClass)
                        {
                            continue;
                        }

                        long candidate = cursor + (long)i * 8;
                        if (IsValidActiveBattleMain(candidate))
                        {
                            return candidate;
                        }
                    }
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        return 0;
    }

    private bool IsValidActiveBattleMain(long mainPtr)
    {
        if (memory is null || layout is null)
        {
            return false;
        }

        if (!memory.TryReadPointer(mainPtr, out long klass) || klass != layout.BattleMain.ClassPointer)
        {
            return false;
        }

        if (!memory.TryReadPointer(mainPtr + UnityObjectCachedPtrOffset, out long cachedPtr) || cachedPtr == 0)
        {
            return false;
        }

        if (!memory.TryReadInt32(mainPtr + layout.MainEndStatus, out int endStatus) || endStatus != 0)
        {
            return false;
        }

        if (!memory.TryReadInt32(mainPtr + layout.MainScene, out int scene) || scene is < 0 or > 60 or 26 or 27 or 28)
        {
            return false;
        }

        if (!memory.TryReadPointer(mainPtr + layout.MainPlayerNotes, out long playerListPtr)
            || !memory.TryReadPointer(mainPtr + layout.MainEnemyNotes, out long enemyListPtr)
            || !ProcessMemoryReader.IsValidUserPointer(playerListPtr)
            || !ProcessMemoryReader.IsValidUserPointer(enemyListPtr)
            || playerListPtr == enemyListPtr)
        {
            return false;
        }

        if (!TryReadNoteListPointers(playerListPtr, out var playerNotes) || playerNotes.Length == 0)
        {
            return false;
        }

        if (!TryReadNoteListPointers(enemyListPtr, out var enemyNotes) || enemyNotes.Length == 0)
        {
            return false;
        }

        // Verify at least one note element carries the exact TSKBattleNote class pointer.
        long noteClass = layout.BattleNote.ClassPointer;
        if (!memory.TryReadPointer(playerNotes[0], out long p0Class) || p0Class != noteClass)
        {
            return false;
        }

        if (!memory.TryReadPointer(enemyNotes[0], out long e0Class) || e0Class != noteClass)
        {
            return false;
        }

        if (memory.TryReadPointer(mainPtr + layout.MainTimeLine, out long tlPtr)
            && ProcessMemoryReader.IsValidUserPointer(tlPtr)
            && memory.TryReadPointer(tlPtr, out long tlClass)
            && tlClass != layout.BattleTimeLine.ClassPointer)
        {
            return false;
        }

        return true;
    }

    private bool TryReadBattleSnapshot(long mainPtr, out LiveBattleSnapshot? snapshot)
    {
        snapshot = null;
        if (memory is null || layout is null)
        {
            return false;
        }

        if (!memory.TryReadPointer(mainPtr, out long klass) || klass != layout.BattleMain.ClassPointer)
        {
            return false;
        }

        if (!memory.TryReadPointer(mainPtr + UnityObjectCachedPtrOffset, out long cachedPtr) || cachedPtr == 0)
        {
            return false;
        }

        if (!memory.TryReadInt32(mainPtr + layout.MainScene, out int scene)
            || !memory.TryReadInt32(mainPtr + layout.MainEndStatus, out int endStatus)
            || !memory.TryReadPointer(mainPtr + layout.MainPlayerNotes, out long playerListPtr)
            || !memory.TryReadPointer(mainPtr + layout.MainEnemyNotes, out long enemyListPtr))
        {
            return false;
        }

        if (!TryReadNoteListPointers(playerListPtr, out var playerPtrs)
            || !TryReadNoteListPointers(enemyListPtr, out var enemyPtrs))
        {
            return false;
        }

        int wave = layout.MainNowWave >= 0 && memory.TryReadInt32(mainPtr + layout.MainNowWave, out int w) ? w : 1;
        int turn = layout.MainTurnCount >= 0 && memory.TryReadInt32(mainPtr + layout.MainTurnCount, out int t) ? t : 0;
        int maxTurn = layout.MainMaxTurnCount >= 0 && memory.TryReadInt32(mainPtr + layout.MainMaxTurnCount, out int mt) ? mt : 0;
        int battleMode = layout.MainBattleMode >= 0 && memory.TryReadInt32(mainPtr + layout.MainBattleMode, out int bm) ? bm : 0;

        bool tlActive = true;
        bool tlMoved = false;
        if (memory.TryReadPointer(mainPtr + layout.MainTimeLine, out long tlPtr) && ProcessMemoryReader.IsValidUserPointer(tlPtr))
        {
            if (memory.TryReadByte(tlPtr + layout.TimeLineIsActive, out byte activeByte))
            {
                tlActive = activeByte != 0;
            }

            if (memory.TryReadByte(tlPtr + layout.TimeLineIsMove, out byte movedByte))
            {
                tlMoved = movedByte != 0;
            }
        }

        var playerNotes = ReadNotes(LiveTeamSide.Player, playerPtrs);
        var enemyNotes = ReadNotes(LiveTeamSide.Enemy, enemyPtrs);

        long playerTeamPtr = layout.MainPlayerTeam >= 0 && memory.TryReadPointer(mainPtr + layout.MainPlayerTeam, out long pt) ? pt : 0;
        long enemyTeamPtr = layout.MainEnemyTeam >= 0 && memory.TryReadPointer(mainPtr + layout.MainEnemyTeam, out long et) ? et : 0;

        var playerTeam = ReadTeam(LiveTeamSide.Player, playerTeamPtr, playerNotes);
        var enemyTeam = ReadTeam(LiveTeamSide.Enemy, enemyTeamPtr, enemyNotes);

        snapshot = new LiveBattleSnapshot(
            CapturedAtUtc: DateTimeOffset.UtcNow,
            BattleMode: battleMode,
            Wave: wave,
            TurnCount: turn,
            MaxTurnCount: maxTurn,
            Scene: scene,
            EndStatus: endStatus,
            Timeline: new LiveTimelineViewState(tlActive, tlMoved),
            Player: playerTeam,
            Enemy: enemyTeam);
        return true;
    }

    private bool TryReadNoteListPointers(long listPtr, out long[] notePtrs)
    {
        notePtrs = [];
        if (memory is null || !ProcessMemoryReader.IsValidUserPointer(listPtr))
        {
            return false;
        }

        if (!memory.TryReadPointer(listPtr + ListItemsOffset, out long itemsPtr)
            || !memory.TryReadInt32(listPtr + ListSizeOffset, out int size)
            || !ProcessMemoryReader.IsValidUserPointer(itemsPtr)
            || size <= 0 || size > 10)
        {
            return false;
        }

        if (!memory.TryReadInt32(itemsPtr + ArrayLengthOffset, out int arrLen) || arrLen < size || arrLen > 32)
        {
            return false;
        }

        byte[] raw = new byte[size * 8];
        if (!memory.TryReadBytes(itemsPtr + ArrayElementsOffset, raw))
        {
            return false;
        }

        var result = new List<long>(size);
        for (int i = 0; i < size; i++)
        {
            long ptr = BinaryPrimitives.ReadInt64LittleEndian(raw.AsSpan(i * 8, 8));
            if (ProcessMemoryReader.IsValidUserPointer(ptr))
            {
                result.Add(ptr);
            }
        }

        notePtrs = result.ToArray();
        return notePtrs.Length > 0;
    }

    private LiveNoteSnapshot[] ReadNotes(LiveTeamSide side, long[] notePtrs)
    {
        if (memory is null || layout is null)
        {
            return [];
        }

        var list = new List<LiveNoteSnapshot>(notePtrs.Length);
        foreach (long notePtr in notePtrs)
        {
            if (!memory.TryReadInt32(notePtr + layout.NoteLaneId, out int lane)
                || !memory.TryReadInt32(notePtr + layout.NoteCount, out int noteCount)
                || !memory.TryReadInt32(notePtr + layout.NoteStunWt, out int stunWt)
                || !memory.TryReadInt32(notePtr + layout.NoteMoveStatus, out int moveStatus))
            {
                continue;
            }

            long unitPtr = memory.TryReadPointer(notePtr + layout.NoteUnitData, out long up) ? up : 0;
            bool hasUnit = ProcessMemoryReader.IsValidUserPointer(unitPtr);
            bool isDead = layout.NoteIsDead >= 0 && memory.TryReadByte(notePtr + layout.NoteIsDead, out byte deadByte) && deadByte != 0;
            bool isCharmNow = layout.NoteIsCharmNow >= 0 && memory.TryReadByte(notePtr + layout.NoteIsCharmNow, out byte charmByte) && charmByte != 0;
            long curHp = layout.NoteCurrentHp >= 0 && memory.TryReadInt64(notePtr + layout.NoteCurrentHp, out long chp) ? chp : 0;
            long maxHp = layout.NoteMaxHp >= 0 && memory.TryReadInt64(notePtr + layout.NoteMaxHp, out long mhp) ? mhp : 0;
            int noteStatus = layout.NoteStatus >= 0 && memory.TryReadInt32(notePtr + layout.NoteStatus, out int ns) ? ns : 0;

            int unitId = 0, attr = 0, role = 0;
            string charName = string.Empty;
            if (hasUnit && layout.BattleUnit is not null)
            {
                if (layout.UnitId >= 0) memory.TryReadInt32(unitPtr + layout.UnitId, out unitId);
                if (layout.UnitAttrType >= 0) memory.TryReadInt32(unitPtr + layout.UnitAttrType, out attr);
                if (layout.UnitRole >= 0) memory.TryReadInt32(unitPtr + layout.UnitRole, out role);
                if (layout.UnitCharacterName >= 0 && memory.TryReadPointer(unitPtr + layout.UnitCharacterName, out long namePtr))
                {
                    charName = memory.ReadIl2CppString(namePtr);
                }

                if (string.IsNullOrWhiteSpace(charName) && layout.UnitName >= 0 && memory.TryReadPointer(unitPtr + layout.UnitName, out long unitNamePtr))
                {
                    charName = memory.ReadIl2CppString(unitNamePtr);
                }
            }

            bool hasViewPos = false;
            float posX = 0f, posY = 0f;
            float gridHeight = LiveNoteSnapshot.ScreenLaneHeight / LiveNoteSnapshot.ScreenGridMax;
            if (memory.TryReadPointer(notePtr + layout.NoteView, out long viewPtr)
                && ProcessMemoryReader.IsValidUserPointer(viewPtr)
                && memory.TryReadPointer(viewPtr + UnityObjectCachedPtrOffset, out long viewNative)
                && viewNative != 0)
            {
                if (memory.TryReadSingle(viewPtr + layout.ViewNotePosition, out float vx)
                    && memory.TryReadSingle(viewPtr + layout.ViewNotePosition + 4, out float vy)
                    && float.IsFinite(vx) && float.IsFinite(vy))
                {
                    hasViewPos = true;
                    posX = vx;
                    posY = vy;
                }

                if (layout.ViewGridHeight >= 0 && memory.TryReadSingle(viewPtr + layout.ViewGridHeight, out float gh) && gh > 1f && gh < 100f)
                {
                    gridHeight = gh;
                }
            }

            bool hasShadow = false;
            int shadowCt = 0;
            float shadowPosY = 0f;
            bool shadowIsCharge = false;
            if (hasUnit && !isDead && layout.NoteShadowView >= 0
                && memory.TryReadPointer(notePtr + layout.NoteShadowView, out long shadowViewPtr)
                && IsComponentGameObjectActive(shadowViewPtr))
            {
                float shadowGridH = gridHeight;
                if (layout.ViewGridHeight >= 0
                    && memory.TryReadSingle(shadowViewPtr + layout.ViewGridHeight, out float sgh)
                    && sgh > 1f && sgh < 100f)
                {
                    shadowGridH = sgh;
                }

                if (memory.TryReadSingle(shadowViewPtr + layout.ViewNotePosition + 4, out float svy)
                    && float.IsFinite(svy))
                {
                    hasShadow = true;
                    shadowPosY = svy;
                    shadowCt = Math.Max(0, (int)Math.Round(Math.Abs(svy) / shadowGridH));
                    if (layout.ViewChargeObject >= 0
                        && memory.TryReadPointer(shadowViewPtr + layout.ViewChargeObject, out long chargeObjPtr))
                    {
                        shadowIsCharge = IsGameObjectActive(chargeObjPtr);
                    }
                }
            }

            var effects = ReadStatusEffects(notePtr);

            list.Add(new LiveNoteSnapshot(
                Side: side,
                Lane: lane,
                HasUnit: hasUnit,
                IsDead: isDead,
                UnitId: unitId,
                CharacterName: charName,
                Attribute: attr,
                Role: role,
                NoteCount: noteCount,
                StunWt: stunWt,
                NoteMoveStatus: moveStatus,
                NoteStatus: noteStatus,
                IsCharmNow: isCharmNow,
                CurrentHp: curHp,
                MaxHp: maxHp,
                HasViewPosition: hasViewPos,
                ViewPositionX: posX,
                ViewPositionY: posY,
                ViewGridHeight: gridHeight,
                StatusEffects: effects,
                HasShadowPreview: hasShadow,
                ShadowNoteCount: shadowCt,
                ShadowViewPositionY: shadowPosY,
                ShadowIsCharge: shadowIsCharge));
        }

        return list.ToArray();
    }

    private bool IsComponentGameObjectActive(long componentPtr)
    {
        if (memory is null || !ProcessMemoryReader.IsValidUserPointer(componentPtr))
        {
            return false;
        }

        if (!memory.TryReadPointer(componentPtr + UnityObjectCachedPtrOffset, out long nativeComponent)
            || !ProcessMemoryReader.IsValidUserPointer(nativeComponent))
        {
            return false;
        }

        if (!memory.TryReadPointer(nativeComponent + UnityNativeComponentGameObjectOffset, out long nativeGameObject)
            || !ProcessMemoryReader.IsValidUserPointer(nativeGameObject))
        {
            return false;
        }

        return memory.TryReadByte(nativeGameObject + UnityNativeGameObjectActiveSelfOffset, out byte active) && active != 0;
    }

    private bool IsGameObjectActive(long gameObjectPtr)
    {
        if (memory is null || !ProcessMemoryReader.IsValidUserPointer(gameObjectPtr))
        {
            return false;
        }

        if (!memory.TryReadPointer(gameObjectPtr + UnityObjectCachedPtrOffset, out long nativeGameObject)
            || !ProcessMemoryReader.IsValidUserPointer(nativeGameObject))
        {
            return false;
        }

        return memory.TryReadByte(nativeGameObject + UnityNativeGameObjectActiveSelfOffset, out byte active) && active != 0;
    }

    private LiveStatusEffectSnapshot[] ReadStatusEffects(long notePtr)
    {
        if (memory is null || layout is null || layout.NoteSkillEffects < 0 || layout.SkillDataType < 0)
        {
            return [];
        }

        if (!memory.TryReadPointer(notePtr + layout.NoteSkillEffects, out long listPtr)
            || !ProcessMemoryReader.IsValidUserPointer(listPtr))
        {
            return [];
        }

        if (!memory.TryReadPointer(listPtr + ListItemsOffset, out long itemsPtr)
            || !memory.TryReadInt32(listPtr + ListSizeOffset, out int size)
            || !ProcessMemoryReader.IsValidUserPointer(itemsPtr)
            || size <= 0 || size > 64)
        {
            return [];
        }

        if (!memory.TryReadInt32(itemsPtr + ArrayLengthOffset, out int arrLen) || arrLen < size || arrLen > 256)
        {
            return [];
        }

        byte[] raw = new byte[size * 8];
        if (!memory.TryReadBytes(itemsPtr + ArrayElementsOffset, raw))
        {
            return [];
        }

        var effects = new List<LiveStatusEffectSnapshot>(size);
        for (int i = 0; i < size; i++)
        {
            long ptr = BinaryPrimitives.ReadInt64LittleEndian(raw.AsSpan(i * 8, 8));
            if (!ProcessMemoryReader.IsValidUserPointer(ptr))
            {
                continue;
            }

            if (!memory.TryReadInt32(ptr + layout.SkillDataType, out int type))
            {
                continue;
            }

            int id = layout.SkillDataId >= 0 && memory.TryReadInt32(ptr + layout.SkillDataId, out int sid) ? sid : 0;
            int timeType = layout.SkillDataTimeType >= 0 && memory.TryReadInt32(ptr + layout.SkillDataTimeType, out int tt) ? tt : 0;
            int time = layout.SkillDataTime >= 0 && memory.TryReadInt32(ptr + layout.SkillDataTime, out int tm) ? tm : 0;
            int timeMax = layout.SkillDataTimeMax >= 0 && memory.TryReadInt32(ptr + layout.SkillDataTimeMax, out int tmx) ? tmx : 0;
            int sv1 = layout.SkillDataSv1 >= 0 && memory.TryReadInt32(ptr + layout.SkillDataSv1, out int v1) ? v1 : 0;
            int sv2 = layout.SkillDataSv2 >= 0 && memory.TryReadInt32(ptr + layout.SkillDataSv2, out int v2) ? v2 : 0;

            effects.Add(new LiveStatusEffectSnapshot(id, type, timeType, time, timeMax, sv1, sv2));
        }

        return effects.ToArray();
    }

    private LiveTeamSnapshot ReadTeam(LiveTeamSide side, long teamPtr, LiveNoteSnapshot[] notes)
    {
        if (memory is null || layout is null || !ProcessMemoryReader.IsValidUserPointer(teamPtr))
        {
            return new LiveTeamSnapshot(side, 0, 0, 0, 0, 0, 0, 0, 0, notes);
        }

        long hp = layout.TeamHp >= 0 && memory.TryReadInt64(teamPtr + layout.TeamHp, out long h) ? h : 0;
        long maxHp = layout.TeamMaxHp >= 0 && memory.TryReadInt64(teamPtr + layout.TeamMaxHp, out long mh) ? mh : 0;
        int ex = layout.TeamSkillGauge >= 0 && memory.TryReadInt32(teamPtr + layout.TeamSkillGauge, out int g) ? g : 0;
        int maxEx = layout.TeamMaxSkillGauge >= 0 && memory.TryReadInt32(teamPtr + layout.TeamMaxSkillGauge, out int mg) ? mg : 0;
        int skillSub = layout.TeamSkillSubGauge >= 0 && memory.TryReadInt32(teamPtr + layout.TeamSkillSubGauge, out int ss) ? ss : 0;
        int fieldSub = layout.TeamFieldSubGauge >= 0 && memory.TryReadInt32(teamPtr + layout.TeamFieldSubGauge, out int fs) ? fs : 0;
        int stun = layout.TeamStunGauge >= 0 && memory.TryReadInt32(teamPtr + layout.TeamStunGauge, out int sg) ? sg : 0;
        int maxStun = layout.TeamMaxStunGauge >= 0 && memory.TryReadInt32(teamPtr + layout.TeamMaxStunGauge, out int msg) ? msg : 0;

        return new LiveTeamSnapshot(side, hp, maxHp, ex, skillSub, fieldSub, maxEx, stun, maxStun, notes);
    }

    private string? FormatDiagnosticSummary()
    {
        if (layout is null) return attachedProcessName;
        string summary = layout.FormatDiagnosticSummary();
        return string.IsNullOrWhiteSpace(attachedProcessName) ? summary : $"{attachedProcessName} | {summary}";
    }

    private void ResetConnection()
    {
        memory?.Dispose();
        memory = null;
        attachedGameDirectory = null;
        attachedProcessName = null;
        abi = null;
        diskMetadata = null;
        runtimeMetadataBase = 0;
        cachedClassPointers = null;
        nextFullClassScanUtc = DateTimeOffset.MinValue;
        layout = null;
        activeBattleMainPtr = 0;
        lastFinishedBattleMainPtr = 0;
        lastSeenBattleSingletonPtr = 0;
        singletonScanAttempts = 0;
        cachedWindowHandle = 0;
        PublishSnapshot(null);
    }

    private void UpdateStatus(LiveReaderStatus next)
    {
        if (Status == next)
        {
            return;
        }

        Status = next;
        StatusChanged?.Invoke(next);
    }

    private void PublishSnapshot(LiveBattleSnapshot? snapshot)
    {
        LatestSnapshot = snapshot;
        SnapshotChanged?.Invoke(snapshot);
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        ResetConnection();
    }
}
