using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;

namespace TskBattle.LiveReader;

/// <summary>
/// IL2CPP runtime struct ABI verified from GameAssembly.dll PE exports on startup.
/// Defaults match Unity 2021.3.x (metadata v29).
/// </summary>
public sealed record Il2CppRuntimeAbi(
    int ClassNameOffset = 0x10,
    int ClassNamespaceOffset = 0x18,
    int ClassParentOffset = 0x58,
    int ClassSelfOffset = 0x78,
    int ClassFieldsOffset = 0x80,
    int ClassStaticFieldsOffset = 0xB8,
    int ClassFieldCountOffset = 0x120,
    int FieldInfoSize = 0x20,
    int FieldNameOffset = 0x00,
    int FieldOffsetOffset = 0x18,
    bool VerifiedFromExports = false);

public sealed record MetadataDiskIndex(
    string MetadataPath,
    int MetadataLength,
    int MetadataVersion,
    int StringOffset,
    int StringSize,
    byte[] HeaderFingerprint,
    byte[] StringTableFingerprint,
    IReadOnlyDictionary<string, int> ClassNameOffsets);

public sealed record ResolvedClassLayout(
    string Name,
    long ClassPointer,
    long FieldsPointer,
    int FieldCount,
    IReadOnlyDictionary<string, int> Fields,
    long ParentClassPointer = 0)
{
    public bool TryGetField(string name, out int offset) => Fields.TryGetValue(name, out offset);
}

public sealed record BattleFieldLayout(
    ResolvedClassLayout BattleMain,
    ResolvedClassLayout BattleNote,
    ResolvedClassLayout BattleNoteView,
    ResolvedClassLayout BattleTimeLine,
    ResolvedClassLayout? BattleTeam,
    ResolvedClassLayout? BattleUnit,
    ResolvedClassLayout? BattleSkillData,
    ResolvedClassLayout? BattleManager,
    long BattleCameraSingletonClassPtr,
    long BattleSkillEffectSingletonClassPtr,
    // Required offsets resolved dynamically by field name:
    int MainScene,
    int MainEndStatus,
    int MainPlayerNotes,
    int MainEnemyNotes,
    int MainTimeLine,
    int MainPlayerTeam,
    int MainEnemyTeam,
    int MainNowWave,
    int MainTurnCount,
    int MainMaxTurnCount,
    int MainBattleMode,
    int NoteView,
    int NoteShadowView,
    int NoteUnitData,
    int NoteLaneId,
    int NoteIsDead,
    int NoteIsCharmNow,
    int NoteCurrentHp,
    int NoteMaxHp,
    int NoteStunWt,
    int NoteMoveStatus,
    int NoteStatus,
    int NoteCount,
    int NoteSkillEffects,
    int ViewIsPlayer,
    int ViewChargeObject,
    int ViewGridHeight,
    int ViewNotePosition,
    int TimeLineIsMove,
    int TimeLineIsActive,
    // Optional offsets (-1 when class not initialized yet or field absent):
    int TeamType,
    int TeamHp,
    int TeamMaxHp,
    int TeamStunGauge,
    int TeamMaxStunGauge,
    int TeamSkillGauge,
    int TeamMaxSkillGauge,
    int TeamSkillSubGauge,
    int TeamFieldSubGauge,
    int UnitId,
    int UnitCharacterName,
    int UnitName,
    int UnitAttrType,
    int UnitRole,
    int SkillDataId,
    int SkillDataType,
    int SkillDataTimeType,
    int SkillDataTime,
    int SkillDataTimeMax,
    int SkillDataSv1,
    int SkillDataSv2)
{
    public string FormatDiagnosticSummary() =>
        $"Main=0x{BattleMain.ClassPointer:X}(notes:+0x{MainPlayerNotes:X}/+0x{MainEnemyNotes:X}, tl:+0x{MainTimeLine:X}) | " +
        $"Note=0x{BattleNote.ClassPointer:X}(ct:+0x{NoteCount:X}, stun:+0x{NoteStunWt:X}, lane:+0x{NoteLaneId:X}, view:+0x{NoteView:X}) | " +
        $"View=0x{BattleNoteView.ClassPointer:X}(pos:+0x{ViewNotePosition:X}) | " +
        $"TL=0x{BattleTimeLine.ClassPointer:X}(move:+0x{TimeLineIsMove:X}, act:+0x{TimeLineIsActive:X})";
}

/// <summary>
/// Patch-resilient IL2CPP metadata resolver.
/// Reads global-metadata.dat and GameAssembly.dll exports on disk, then discovers Il2CppClass*
/// and runtime FieldInfo byte offsets purely by class/field name via read-only memory inspection.
/// </summary>
public static class Il2CppMetadataResolver
{
    private const uint MetadataMagic = 0xFAB11BAF;

    public static readonly string[] TargetClassNames =
    [
        "TSKBattleManager",
        "TSKBattleMain",
        "TSKBattleNote",
        "TSKBattleNoteView",
        "TSKBattleTimeLine",
        "TSKBattleTeam",
        "TSKBattleUnit",
        "TSKBattleSkillData",
        "TSKBattleCameraManager",
        "TSKBattleSkillEffectManager"
    ];

    public static MetadataDiskIndex LoadDiskMetadataIndex(string gameDirectory, string? dataFolderName = null)
    {
        string? metadataPath = ResolveMetadataPath(gameDirectory, dataFolderName);
        if (metadataPath is null || !File.Exists(metadataPath))
        {
            throw new FileNotFoundException("global-metadata.dat not found.", Path.Combine(gameDirectory, dataFolderName ?? "twinkle_starknightsX_Data", "il2cpp_data", "Metadata", "global-metadata.dat"));
        }

        byte[] bytes = File.ReadAllBytes(metadataPath);
        if (bytes.Length < 0x40)
        {
            throw new InvalidDataException("global-metadata.dat size is invalid.");
        }

        uint magic = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(0, 4));
        if (magic != MetadataMagic)
        {
            throw new InvalidDataException($"Unexpected global-metadata.dat magic header (0x{magic:X8}).");
        }

        int version = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4, 4));
        int stringOffset = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(0x18, 4));
        int stringSize = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(0x1C, 4));
        if (stringOffset <= 0 || stringSize <= 0 || stringOffset + stringSize > bytes.Length)
        {
            throw new InvalidDataException($"Invalid global-metadata.dat string table range (v{version}).");
        }

        ReadOnlySpan<byte> stringTable = bytes.AsSpan(stringOffset, stringSize);
        var offsets = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (string className in TargetClassNames)
        {
            byte[] needle = Encoding.ASCII.GetBytes("\0" + className + "\0");
            int found = stringTable.IndexOf(needle);
            if (found >= 0)
            {
                offsets[className] = stringOffset + found + 1;
            }
        }

        if (!offsets.ContainsKey("TSKBattleMain") || !offsets.ContainsKey("TSKBattleNote"))
        {
            throw new InvalidDataException("Required battle class names were not found in global-metadata.dat.");
        }

        byte[] headerFingerprint = bytes.AsSpan(0, 64).ToArray();
        int strFpLen = Math.Min(64, stringSize);
        byte[] stringFingerprint = bytes.AsSpan(stringOffset, strFpLen).ToArray();
        return new MetadataDiskIndex(metadataPath, bytes.Length, version, stringOffset, stringSize, headerFingerprint, stringFingerprint, offsets);
    }

    private static string? ResolveMetadataPath(string gameDirectory, string? preferredDataFolder)
    {
        if (!string.IsNullOrWhiteSpace(preferredDataFolder))
        {
            string preferred = Path.Combine(gameDirectory, preferredDataFolder, "il2cpp_data", "Metadata", "global-metadata.dat");
            if (File.Exists(preferred)) return preferred;
        }

        foreach (string folder in new[] { "twinkle_starknightsX_Data", "twinkle_starknights_Data" })
        {
            string candidate = Path.Combine(gameDirectory, folder, "il2cpp_data", "Metadata", "global-metadata.dat");
            if (File.Exists(candidate)) return candidate;
        }

        if (Directory.Exists(gameDirectory))
        {
            foreach (string dir in Directory.GetDirectories(gameDirectory, "*_Data"))
            {
                string candidate = Path.Combine(dir, "il2cpp_data", "Metadata", "global-metadata.dat");
                if (File.Exists(candidate)) return candidate;
            }
        }

        return null;
    }

    /// <summary>
    /// Reads tiny exported getter stubs from GameAssembly.dll on disk to confirm Unity's Il2CppClass/FieldInfo ABI offsets.
    /// </summary>
    public static Il2CppRuntimeAbi ProbeRuntimeAbi(string gameDirectory)
    {
        string dllPath = Path.Combine(gameDirectory, "GameAssembly.dll");
        if (!File.Exists(dllPath))
        {
            return new Il2CppRuntimeAbi();
        }

        try
        {
            byte[] dll = File.ReadAllBytes(dllPath);
            if (dll.Length < 0x200)
            {
                return new Il2CppRuntimeAbi();
            }

            int pe = BinaryPrimitives.ReadInt32LittleEndian(dll.AsSpan(0x3C, 4));
            if (pe <= 0 || pe + 0x100 > dll.Length || BinaryPrimitives.ReadUInt32LittleEndian(dll.AsSpan(pe, 4)) != 0x00004550)
            {
                return new Il2CppRuntimeAbi();
            }

            int numSections = BinaryPrimitives.ReadUInt16LittleEndian(dll.AsSpan(pe + 6, 2));
            int optHeaderSize = BinaryPrimitives.ReadUInt16LittleEndian(dll.AsSpan(pe + 20, 2));
            int opt = pe + 24;
            int sectionTable = opt + optHeaderSize;
            var sections = new (uint Rva, uint Raw, uint Size)[numSections];
            for (int i = 0; i < numSections; i++)
            {
                int p = sectionTable + i * 40;
                sections[i] = (
                    BinaryPrimitives.ReadUInt32LittleEndian(dll.AsSpan(p + 12, 4)),
                    BinaryPrimitives.ReadUInt32LittleEndian(dll.AsSpan(p + 20, 4)),
                    BinaryPrimitives.ReadUInt32LittleEndian(dll.AsSpan(p + 16, 4)));
            }

            int ToOffset(uint rva)
            {
                foreach (var s in sections)
                {
                    if (rva >= s.Rva && rva < s.Rva + s.Size)
                    {
                        return (int)(s.Raw + (rva - s.Rva));
                    }
                }
                return -1;
            }

            uint exportRva = BinaryPrimitives.ReadUInt32LittleEndian(dll.AsSpan(opt + 112, 4));
            int exp = ToOffset(exportRva);
            if (exp < 0)
            {
                return new Il2CppRuntimeAbi();
            }

            int numNames = BinaryPrimitives.ReadInt32LittleEndian(dll.AsSpan(exp + 24, 4));
            int funcsOff = ToOffset(BinaryPrimitives.ReadUInt32LittleEndian(dll.AsSpan(exp + 28, 4)));
            int namesOff = ToOffset(BinaryPrimitives.ReadUInt32LittleEndian(dll.AsSpan(exp + 32, 4)));
            int ordsOff = ToOffset(BinaryPrimitives.ReadUInt32LittleEndian(dll.AsSpan(exp + 36, 4)));
            if (funcsOff < 0 || namesOff < 0 || ordsOff < 0)
            {
                return new Il2CppRuntimeAbi();
            }

            var exports = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < numNames; i++)
            {
                int nameOff = ToOffset(BinaryPrimitives.ReadUInt32LittleEndian(dll.AsSpan(namesOff + i * 4, 4)));
                if (nameOff < 0) continue;
                int end = nameOff;
                while (end < dll.Length && dll[end] != 0) end++;
                string name = Encoding.ASCII.GetString(dll, nameOff, end - nameOff);
                if (name is "il2cpp_class_get_name" or "il2cpp_class_get_namespace" or "il2cpp_class_get_parent"
                    or "il2cpp_class_get_static_field_data" or "il2cpp_class_num_fields"
                    or "il2cpp_field_get_name" or "il2cpp_field_get_offset"
                    or "il2cpp_class_get_fields")
                {
                    int ord = BinaryPrimitives.ReadUInt16LittleEndian(dll.AsSpan(ordsOff + i * 2, 2));
                    uint fnRva = BinaryPrimitives.ReadUInt32LittleEndian(dll.AsSpan(funcsOff + ord * 4, 4));
                    int fnOff = ToOffset(fnRva);
                    if (fnOff >= 0) exports[name] = fnOff;
                }
            }

            int className = TryMatchMovRaxFromRcxDisp(dll, exports, "il2cpp_class_get_name") ?? 0x10;
            int classNs = TryMatchMovRaxFromRcxDisp(dll, exports, "il2cpp_class_get_namespace") ?? 0x18;
            int classParent = TryMatchMovRaxFromRcxDisp(dll, exports, "il2cpp_class_get_parent") ?? 0x58;
            int classStaticFields = TryMatchMovRaxFromRcxDisp(dll, exports, "il2cpp_class_get_static_field_data") ?? 0xB8;
            int classFieldCount = TryMatchMovzxEaxWordFromRcxDisp(dll, exports, "il2cpp_class_num_fields") ?? 0x120;
            int fieldName = TryMatchMovRaxFromRcxDisp(dll, exports, "il2cpp_field_get_name") ?? 0x00;
            int fieldOffset = TryMatchMovsxdRaxFromRcxDisp(dll, exports, "il2cpp_field_get_offset") ?? 0x18;

            int classFields = 0x80;
            int fieldInfoSize = 0x20;
            if (exports.TryGetValue("il2cpp_class_get_fields", out int gfOff) && gfOff + 96 <= dll.Length)
            {
                ReadOnlySpan<byte> body = dll.AsSpan(gfOff, 96);
                // Look for "48 8B 83 <disp32>" (mov rax, [rbx + fieldsOffset]) and "48 83 C0 <imm8>" (add rax, sizeof(FieldInfo))
                int movIdx = body.IndexOf(new byte[] { 0x48, 0x8B, 0x83 });
                if (movIdx >= 0 && movIdx + 7 <= body.Length)
                {
                    int disp = BinaryPrimitives.ReadInt32LittleEndian(body.Slice(movIdx + 3, 4));
                    if (disp is >= 0x40 and <= 0x120) classFields = disp;
                }

                int addIdx = body.IndexOf(new byte[] { 0x48, 0x83, 0xC0 });
                if (addIdx >= 0 && addIdx + 4 <= body.Length)
                {
                    int stride = body[addIdx + 3];
                    if (stride is 0x18 or 0x20 or 0x28 or 0x30) fieldInfoSize = stride;
                }
            }

            bool verified = exports.ContainsKey("il2cpp_class_get_name")
                && exports.ContainsKey("il2cpp_class_num_fields")
                && exports.ContainsKey("il2cpp_field_get_offset");

            return new Il2CppRuntimeAbi(
                ClassNameOffset: className,
                ClassNamespaceOffset: classNs,
                ClassParentOffset: classParent,
                ClassSelfOffset: classFields - 8,
                ClassFieldsOffset: classFields,
                ClassStaticFieldsOffset: classStaticFields,
                ClassFieldCountOffset: classFieldCount,
                FieldInfoSize: fieldInfoSize,
                FieldNameOffset: fieldName,
                FieldOffsetOffset: fieldOffset,
                VerifiedFromExports: verified);
        }
        catch
        {
            return new Il2CppRuntimeAbi();
        }
    }

    internal static long FindRuntimeMetadataBase(ProcessMemoryReader memory, MetadataDiskIndex disk)
    {
        var regions = memory.EnumerateReadableRegions(privateReadWriteOnly: false);
        byte[] headerProbe = new byte[disk.HeaderFingerprint.Length];
        byte[] stringProbe = new byte[disk.StringTableFingerprint.Length];

        // Fast path: Unity loads global-metadata.dat at the start of its own VirtualAlloc/MapViewOfFile allocation.
        foreach (var region in regions)
        {
            if (region.Size < disk.MetadataLength)
            {
                continue;
            }

            if (memory.TryReadBytes(region.BaseAddress, headerProbe)
                && headerProbe.AsSpan().SequenceEqual(disk.HeaderFingerprint)
                && memory.TryReadBytes(region.BaseAddress + disk.StringOffset, stringProbe)
                && stringProbe.AsSpan().SequenceEqual(disk.StringTableFingerprint))
            {
                return region.BaseAddress;
            }
        }

        // Fallback: scan page-aligned offsets inside regions large enough to contain global-metadata.dat.
        const int chunkBytes = 2 * 1024 * 1024;
        byte[] buffer = new byte[chunkBytes];
        foreach (var region in regions)
        {
            if (region.Size < disk.MetadataLength)
            {
                continue;
            }

            long limit = region.BaseAddress + region.Size - disk.MetadataLength;
            for (long addr = region.BaseAddress; addr <= limit; addr += chunkBytes)
            {
                int toRead = (int)Math.Min(chunkBytes, limit - addr + disk.HeaderFingerprint.Length);
                if (!memory.TryReadPartial(addr, buffer.AsSpan(0, toRead), out int read) || read < disk.HeaderFingerprint.Length)
                {
                    continue;
                }

                for (int off = 0; off + disk.HeaderFingerprint.Length <= read; off += 0x1000)
                {
                    if (buffer.AsSpan(off, disk.HeaderFingerprint.Length).SequenceEqual(disk.HeaderFingerprint)
                        && memory.TryReadBytes(addr + off + disk.StringOffset, stringProbe)
                        && stringProbe.AsSpan().SequenceEqual(disk.StringTableFingerprint))
                    {
                        return addr + off;
                    }
                }
            }
        }

        return 0;
    }

    internal static Dictionary<string, ResolvedClassLayout> DiscoverRuntimeClasses(
        ProcessMemoryReader memory,
        MetadataDiskIndex disk,
        long metadataBase,
        Il2CppRuntimeAbi abi)
    {
        var nameAddressToClass = new Dictionary<long, string>(disk.ClassNameOffsets.Count);
        foreach (var (name, offset) in disk.ClassNameOffsets)
        {
            nameAddressToClass[metadataBase + offset] = name;
        }

        var found = new Dictionary<string, ResolvedClassLayout>(StringComparer.Ordinal);
        var regions = memory.EnumerateReadableRegions(privateReadWriteOnly: true);
        // IL2CPP class metadata pools live in small/medium allocations (<= 16 MB), not huge asset/WebView buffers.
        regions.Sort((a, b) =>
        {
            bool aSmall = a.Size <= 16L * 1024 * 1024;
            bool bSmall = b.Size <= 16L * 1024 * 1024;
            if (aSmall != bSmall) return aSmall ? -1 : 1;
            return a.Size.CompareTo(b.Size);
        });

        const int chunkBytes = 2 * 1024 * 1024;
        byte[] buffer = ArrayPool<byte>.Shared.Rent(chunkBytes);
        long metaEnd = metadataBase + disk.MetadataLength;
        try
        {
            foreach (var region in regions)
            {
                if (region.BaseAddress >= metadataBase && region.BaseAddress < metaEnd)
                {
                    continue;
                }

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
                        long val = qwords[i];
                        if (!nameAddressToClass.TryGetValue(val, out string? className))
                        {
                            continue;
                        }

                        long candidateClass = cursor + (long)i * 8 - abi.ClassNameOffset;
                        if (TryValidateAndReadClass(memory, candidateClass, className, val, abi, out var layout))
                        {
                            // Prefer a class layout whose FieldInfo table is already populated.
                            if (!found.TryGetValue(className, out var existing)
                                || (existing.FieldsPointer == 0 && layout.FieldsPointer != 0)
                                || layout.Fields.Count > existing.Fields.Count)
                            {
                                found[className] = layout;
                            }
                        }
                    }

                    if (found.Count == nameAddressToClass.Count)
                    {
                        return found;
                    }
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        return found;
    }

    /// <summary>
    /// Zero-scan refresh of already-discovered Il2CppClass* pointers (reads only ~3 KB total).
    /// Used while waiting in lobby for IL2CPP to lazily initialize battle class FieldInfo tables.
    /// </summary>
    internal static Dictionary<string, ResolvedClassLayout> RefreshCachedClasses(
        ProcessMemoryReader memory,
        MetadataDiskIndex disk,
        long metadataBase,
        IReadOnlyDictionary<string, long> cachedClassPointers,
        Il2CppRuntimeAbi abi)
    {
        var refreshed = new Dictionary<string, ResolvedClassLayout>(cachedClassPointers.Count, StringComparer.Ordinal);
        foreach (var (name, classPtr) in cachedClassPointers)
        {
            if (disk.ClassNameOffsets.TryGetValue(name, out int nameOffset)
                && TryValidateAndReadClass(memory, classPtr, name, metadataBase + nameOffset, abi, out var layout))
            {
                refreshed[name] = layout;
            }
        }

        return refreshed;
    }

    /// <summary>
    /// Zero-scan battle scene liveness check using SingletonMonoBehaviour&lt;T&gt;.instance.
    /// Reads only 24–48 bytes per poll instead of scanning gigabytes of process RAM.
    /// </summary>
    internal static bool TryReadLiveBattleSingleton(
        ProcessMemoryReader memory,
        BattleFieldLayout layout,
        Il2CppRuntimeAbi abi,
        out long liveInstancePtr)
    {
        liveInstancePtr = 0;
        if (TryReadSingletonInstance(memory, layout.BattleCameraSingletonClassPtr, abi, out liveInstancePtr))
        {
            return true;
        }

        if (TryReadSingletonInstance(memory, layout.BattleSkillEffectSingletonClassPtr, abi, out liveInstancePtr))
        {
            return true;
        }

        return false;
    }

    private static bool TryReadSingletonInstance(
        ProcessMemoryReader memory,
        long singletonBaseClassPtr,
        Il2CppRuntimeAbi abi,
        out long instancePtr)
    {
        instancePtr = 0;
        if (!ProcessMemoryReader.IsValidUserPointer(singletonBaseClassPtr))
        {
            return false;
        }

        if (!memory.TryReadPointer(singletonBaseClassPtr + abi.ClassStaticFieldsOffset, out long staticFieldsPtr)
            || !ProcessMemoryReader.IsValidUserPointer(staticFieldsPtr))
        {
            return false;
        }

        // SingletonMonoBehaviour<T>.instance is the only static field (+0x0).
        if (!memory.TryReadPointer(staticFieldsPtr, out long candidate)
            || !ProcessMemoryReader.IsValidUserPointer(candidate))
        {
            return false;
        }

        // UnityEngine.Object.m_CachedPtr (+0x10) becomes 0 when the battle scene is unloaded/destroyed.
        if (!memory.TryReadPointer(candidate + 0x10, out long nativePtr) || nativePtr == 0)
        {
            return false;
        }

        instancePtr = candidate;
        return true;
    }

    internal static bool TryValidateAndReadClass(
        ProcessMemoryReader memory,
        long classPtr,
        string expectedName,
        long expectedNamePtr,
        Il2CppRuntimeAbi abi,
        out ResolvedClassLayout layout)
    {
        layout = null!;
        if (!ProcessMemoryReader.IsValidUserPointer(classPtr) || (classPtr & 7) != 0)
        {
            return false;
        }

        int headerSize = Math.Max(abi.ClassFieldCountOffset + 4, abi.ClassFieldsOffset + 16);
        Span<byte> header = stackalloc byte[headerSize];
        if (!memory.TryReadBytes(classPtr, header))
        {
            return false;
        }

        long image = BinaryPrimitives.ReadInt64LittleEndian(header.Slice(0, 8));
        long namePtr = BinaryPrimitives.ReadInt64LittleEndian(header.Slice(abi.ClassNameOffset, 8));
        long nsPtr = BinaryPrimitives.ReadInt64LittleEndian(header.Slice(abi.ClassNamespaceOffset, 8));
        long parentPtr = BinaryPrimitives.ReadInt64LittleEndian(header.Slice(abi.ClassParentOffset, 8));
        long selfPtr = BinaryPrimitives.ReadInt64LittleEndian(header.Slice(abi.ClassSelfOffset, 8));

        if (!ProcessMemoryReader.IsValidUserPointer(image) || namePtr != expectedNamePtr || selfPtr != classPtr)
        {
            return false;
        }

        // All target TSKBattle* classes live in the global namespace (empty C string).
        if (!ProcessMemoryReader.IsValidUserPointer(nsPtr) || !memory.TryReadByte(nsPtr, out byte nsFirst) || nsFirst != 0)
        {
            return false;
        }

        var fields = ReadAllFieldsIncludingParents(memory, classPtr, abi, out long fieldsPtr, out int fieldCount);
        layout = new ResolvedClassLayout(expectedName, classPtr, fieldsPtr, fieldCount, fields, parentPtr);
        return true;
    }

    internal static Dictionary<string, int> ReadAllFieldsIncludingParents(
        ProcessMemoryReader memory,
        long classPtr,
        Il2CppRuntimeAbi abi,
        out long ownFieldsPtr,
        out int ownFieldCount)
    {
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        ownFieldsPtr = 0;
        ownFieldCount = 0;

        long current = classPtr;
        for (int depth = 0; depth < 8 && ProcessMemoryReader.IsValidUserPointer(current); depth++)
        {
            if (!memory.TryReadPointer(current + abi.ClassFieldsOffset, out long fieldsPtr))
            {
                break;
            }

            if (!memory.TryRead(current + abi.ClassFieldCountOffset, out ushort count))
            {
                break;
            }

            if (depth == 0)
            {
                ownFieldsPtr = fieldsPtr;
                ownFieldCount = count;
            }

            if (ProcessMemoryReader.IsValidUserPointer(fieldsPtr) && count > 0 && count <= 512)
            {
                int totalBytes = count * abi.FieldInfoSize;
                byte[] fieldBytes = new byte[totalBytes];
                if (memory.TryReadBytes(fieldsPtr, fieldBytes))
                {
                    for (int i = 0; i < count; i++)
                    {
                        int baseOff = i * abi.FieldInfoSize;
                        long fieldNamePtr = BinaryPrimitives.ReadInt64LittleEndian(fieldBytes.AsSpan(baseOff + abi.FieldNameOffset, 8));
                        int fieldOffset = BinaryPrimitives.ReadInt32LittleEndian(fieldBytes.AsSpan(baseOff + abi.FieldOffsetOffset, 4));
                        if (fieldOffset < 0 || fieldOffset > 0x4000)
                        {
                            continue;
                        }

                        if (memory.TryReadAsciiZ(fieldNamePtr, 128, out string fieldName) && fieldName.Length > 0)
                        {
                            result.TryAdd(fieldName, fieldOffset);
                        }
                    }
                }
            }

            if (!memory.TryReadPointer(current + abi.ClassParentOffset, out long parent) || parent == current)
            {
                break;
            }

            current = parent;
        }

        return result;
    }

    public static bool TryBindBattleLayout(
        IReadOnlyDictionary<string, ResolvedClassLayout> classes,
        out BattleFieldLayout? layout,
        out bool waitingForClassInit,
        out string? missingReason)
    {
        layout = null;
        waitingForClassInit = false;
        missingReason = null;

        // Before entering a battle, IL2CPP may allocate Il2CppClass headers for TSKBattle*
        // while leaving their own `fields` table null/uninitialized (parent UnityEngine.Object still has m_CachedPtr).
        static bool IsOwnFieldsInitialized(IReadOnlyDictionary<string, ResolvedClassLayout> map, string name, out ResolvedClassLayout cls) =>
            map.TryGetValue(name, out cls!)
            && cls.FieldsPointer != 0
            && cls.FieldCount > 0
            && cls.Fields.Count > 0;

        if (!IsOwnFieldsInitialized(classes, "TSKBattleMain", out var main))
        {
            waitingForClassInit = true;
            missingReason = "Waiting for IL2CPP class init: TSKBattleMain";
            return false;
        }

        if (!IsOwnFieldsInitialized(classes, "TSKBattleNote", out var note))
        {
            waitingForClassInit = true;
            missingReason = "Waiting for IL2CPP class init: TSKBattleNote";
            return false;
        }

        if (!IsOwnFieldsInitialized(classes, "TSKBattleNoteView", out var view))
        {
            waitingForClassInit = true;
            missingReason = "Waiting for IL2CPP class init: TSKBattleNoteView";
            return false;
        }

        if (!IsOwnFieldsInitialized(classes, "TSKBattleTimeLine", out var tl))
        {
            waitingForClassInit = true;
            missingReason = "Waiting for IL2CPP class init: TSKBattleTimeLine";
            return false;
        }

        var missing = new List<string>();
        int Req(ResolvedClassLayout cls, params string[] names)
        {
            foreach (string n in names)
            {
                if (cls.TryGetField(n, out int off)) return off;
            }
            missing.Add($"{cls.Name}.{names[0]}");
            return -1;
        }

        int Opt(ResolvedClassLayout? cls, params string[] names)
        {
            if (cls is null) return -1;
            foreach (string n in names)
            {
                if (cls.TryGetField(n, out int off)) return off;
            }
            return -1;
        }

        classes.TryGetValue("TSKBattleTeam", out var team);
        classes.TryGetValue("TSKBattleUnit", out var unit);
        classes.TryGetValue("TSKBattleSkillData", out var skill);
        classes.TryGetValue("TSKBattleManager", out var manager);
        classes.TryGetValue("TSKBattleCameraManager", out var cameraMgr);
        classes.TryGetValue("TSKBattleSkillEffectManager", out var skillFxMgr);

        int mainScene = Req(main, "scene");
        int mainEndStatus = Req(main, "endStatus");
        int mainPlayerNotes = Req(main, "playerNotes");
        int mainEnemyNotes = Req(main, "enemyNotes");
        int mainTimeLine = Req(main, "timeLine");
        int mainPlayerTeam = Opt(main, "playerTeam");
        int mainEnemyTeam = Opt(main, "enemyTeam");
        int mainNowWave = Opt(main, "nowWave");
        int mainTurnCount = Opt(main, "turnCount");
        int mainMaxTurnCount = Opt(main, "maxTurnCount");
        int mainBattleMode = Opt(main, "battleMode");

        int noteView = Req(note, "noteView");
        int noteShadowView = Opt(note, "shadowNoteView");
        int noteUnitData = Req(note, "<UnitData>k__BackingField", "UnitData");
        int noteLaneId = Req(note, "<LaneId>k__BackingField", "LaneId");
        int noteIsDead = Opt(note, "<isDead>k__BackingField", "isDead");
        int noteIsCharmNow = Opt(note, "<isCharmNow>k__BackingField", "isCharmNow");
        int noteCurrentHp = Opt(note, "<CurrentHP>k__BackingField", "CurrentHP");
        int noteMaxHp = Opt(note, "<MaxHP>k__BackingField", "MaxHP");
        int noteStunWt = Req(note, "<StunWT>k__BackingField", "StunWT");
        int noteMoveStatus = Req(note, "noteMoveStatus");
        int noteStatus = Opt(note, "noteStatus");
        int noteCount = Req(note, "noteCount");
        int noteSkillEffects = Opt(note, "skillEffectList");

        int viewIsPlayer = Req(view, "isPlayer");
        int viewChargeObject = Opt(view, "chargeObject");
        int viewGridHeight = Opt(view, "GRID_HEIGHT");
        int viewNotePosition = Req(view, "notePosition");

        int tlIsMove = Req(tl, "isMove");
        int tlIsActive = Req(tl, "isActive");

        if (missing.Count > 0)
        {
            missingReason = "Missing fields: " + string.Join(", ", missing);
            return false;
        }

        layout = new BattleFieldLayout(
            BattleMain: main,
            BattleNote: note,
            BattleNoteView: view,
            BattleTimeLine: tl,
            BattleTeam: team,
            BattleUnit: unit,
            BattleSkillData: skill,
            BattleManager: manager,
            BattleCameraSingletonClassPtr: cameraMgr?.ParentClassPointer ?? 0,
            BattleSkillEffectSingletonClassPtr: skillFxMgr?.ParentClassPointer ?? 0,
            MainScene: mainScene,
            MainEndStatus: mainEndStatus,
            MainPlayerNotes: mainPlayerNotes,
            MainEnemyNotes: mainEnemyNotes,
            MainTimeLine: mainTimeLine,
            MainPlayerTeam: mainPlayerTeam,
            MainEnemyTeam: mainEnemyTeam,
            MainNowWave: mainNowWave,
            MainTurnCount: mainTurnCount,
            MainMaxTurnCount: mainMaxTurnCount,
            MainBattleMode: mainBattleMode,
            NoteView: noteView,
            NoteShadowView: noteShadowView,
            NoteUnitData: noteUnitData,
            NoteLaneId: noteLaneId,
            NoteIsDead: noteIsDead,
            NoteIsCharmNow: noteIsCharmNow,
            NoteCurrentHp: noteCurrentHp,
            NoteMaxHp: noteMaxHp,
            NoteStunWt: noteStunWt,
            NoteMoveStatus: noteMoveStatus,
            NoteStatus: noteStatus,
            NoteCount: noteCount,
            NoteSkillEffects: noteSkillEffects,
            ViewIsPlayer: viewIsPlayer,
            ViewChargeObject: viewChargeObject,
            ViewGridHeight: viewGridHeight,
            ViewNotePosition: viewNotePosition,
            TimeLineIsMove: tlIsMove,
            TimeLineIsActive: tlIsActive,
            TeamType: Opt(team, "teamType"),
            TeamHp: Opt(team, "<HP>k__BackingField", "HP"),
            TeamMaxHp: Opt(team, "<MaxHP>k__BackingField", "MaxHP"),
            TeamStunGauge: Opt(team, "<StunGauge>k__BackingField", "StunGauge"),
            TeamMaxStunGauge: Opt(team, "<MaxStunGauge>k__BackingField", "MaxStunGauge"),
            TeamSkillGauge: Opt(team, "<SkillGauge>k__BackingField", "SkillGauge"),
            TeamMaxSkillGauge: Opt(team, "<MaxSkillGauge>k__BackingField", "MaxSkillGauge"),
            TeamSkillSubGauge: Opt(team, "<SkillEffectSubSkillGauge>k__BackingField"),
            TeamFieldSubGauge: Opt(team, "<FieleEffectSubSkillGauge>k__BackingField", "<FieldEffectSubSkillGauge>k__BackingField"),
            UnitId: Opt(unit, "<Id>k__BackingField", "Id"),
            UnitCharacterName: Opt(unit, "<CharacterName>k__BackingField", "CharacterName"),
            UnitName: Opt(unit, "<UnitName>k__BackingField", "UnitName"),
            UnitAttrType: Opt(unit, "<AttrType>k__BackingField", "AttrType"),
            UnitRole: Opt(unit, "<Role>k__BackingField", "Role"),
            SkillDataId: Opt(skill, "<ID>k__BackingField", "ID"),
            SkillDataType: Opt(skill, "<Type>k__BackingField", "Type"),
            SkillDataTimeType: Opt(skill, "<TimeType>k__BackingField", "TimeType"),
            SkillDataTime: Opt(skill, "<Time>k__BackingField", "Time"),
            SkillDataTimeMax: Opt(skill, "<TimeMax>k__BackingField", "TimeMax"),
            SkillDataSv1: Opt(skill, "<SkillValue1>k__BackingField", "SkillValue1"),
            SkillDataSv2: Opt(skill, "<SkillValue2>k__BackingField", "SkillValue2"));
        return true;
    }

    private static int? TryMatchMovRaxFromRcxDisp(byte[] dll, Dictionary<string, int> exports, string name)
    {
        if (!exports.TryGetValue(name, out int off) || off + 8 > dll.Length) return null;
        // 48 8B 01 C3 -> mov rax, [rcx]; ret
        if (dll[off] == 0x48 && dll[off + 1] == 0x8B && dll[off + 2] == 0x01 && dll[off + 3] == 0xC3) return 0;
        // 48 8B 41 <disp8> C3 -> mov rax, [rcx + disp8]; ret
        if (dll[off] == 0x48 && dll[off + 1] == 0x8B && dll[off + 2] == 0x41 && dll[off + 4] == 0xC3) return dll[off + 3];
        // 48 8B 81 <disp32> C3 -> mov rax, [rcx + disp32]; ret
        if (dll[off] == 0x48 && dll[off + 1] == 0x8B && dll[off + 2] == 0x81 && dll[off + 7] == 0xC3)
            return BinaryPrimitives.ReadInt32LittleEndian(dll.AsSpan(off + 3, 4));
        return null;
    }

    private static int? TryMatchMovsxdRaxFromRcxDisp(byte[] dll, Dictionary<string, int> exports, string name)
    {
        if (!exports.TryGetValue(name, out int off) || off + 8 > dll.Length) return null;
        // 48 63 41 <disp8> C3 -> movsxd rax, dword ptr [rcx + disp8]; ret
        if (dll[off] == 0x48 && dll[off + 1] == 0x63 && dll[off + 2] == 0x41 && dll[off + 4] == 0xC3) return dll[off + 3];
        // 48 63 81 <disp32> C3 -> movsxd rax, dword ptr [rcx + disp32]; ret
        if (dll[off] == 0x48 && dll[off + 1] == 0x63 && dll[off + 2] == 0x81 && dll[off + 7] == 0xC3)
            return BinaryPrimitives.ReadInt32LittleEndian(dll.AsSpan(off + 3, 4));
        return null;
    }

    private static int? TryMatchMovzxEaxWordFromRcxDisp(byte[] dll, Dictionary<string, int> exports, string name)
    {
        if (!exports.TryGetValue(name, out int off) || off + 8 > dll.Length) return null;
        // 0F B7 41 <disp8> C3
        if (dll[off] == 0x0F && dll[off + 1] == 0xB7 && dll[off + 2] == 0x41 && dll[off + 4] == 0xC3) return dll[off + 3];
        // 0F B7 81 <disp32> C3
        if (dll[off] == 0x0F && dll[off + 1] == 0xB7 && dll[off + 2] == 0x81 && dll[off + 7] == 0xC3)
            return BinaryPrimitives.ReadInt32LittleEndian(dll.AsSpan(off + 3, 4));
        return null;
    }
}
