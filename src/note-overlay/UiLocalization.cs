using System.Globalization;
using TskBattle.LiveState;

namespace TskBattle.TurnOverlay;

public enum UiLanguage
{
    Ja = 0,
    En = 1,
    Ko = 2,
    ZhHans = 3,
    ZhHant = 4
}

public sealed record UiLanguageOption(UiLanguage Language, string Code, string NativeName)
{
    public override string ToString() => NativeName;
}

public sealed record UiStrings(
    UiLanguage Language,
    string Code,
    string NativeName,
    string FontFamilyName,
    string AppTitle,
    string ErrorTitle,
    string AlreadyRunningMessage,
    string MenuStatusPrefix,
    string MenuShowOverlay,
    string MenuLanguage,
    string MenuSettingsAndDiagnostics,
    string MenuExit,
    string SettingsWindowTitle,
    string LabelLanguage,
    string LabelOffsetX,
    string LabelOffsetY,
    string LabelBadgeScale,
    string LabelBadgeOpacity,
    string CheckOnlyWhenFocused,
    string CheckShowZeroBadge,
    string CheckShowShadowBadges,
    string ButtonResetDefaults,
    string ButtonCopyDiagnostics,
    string DiagStatusLabel,
    string DiagTimelineLabel,
    string DiagEnemyCtLabel,
    string DiagPlayerCtLabel,
    string StatusWaitingForGame,
    string StatusResolvingMetadataFormat,
    string StatusWaitingForBattle,
    string StatusInBattleFormat,
    string StatusMetadataMismatch,
    string StatusErrorPrefix);

public static class UiLocalization
{
    public static readonly IReadOnlyList<UiLanguageOption> Options =
    [
        new(UiLanguage.Ja, "ja", "日本語"),
        new(UiLanguage.En, "en", "English"),
        new(UiLanguage.Ko, "ko", "한국어"),
        new(UiLanguage.ZhHans, "zh-Hans", "简体中文"),
        new(UiLanguage.ZhHant, "zh-Hant", "繁體中文")
    ];

    private static readonly Dictionary<UiLanguage, UiStrings> Catalog = new()
    {
        [UiLanguage.Ko] = new(
            Language: UiLanguage.Ko,
            Code: "ko",
            NativeName: "한국어",
            FontFamilyName: "맑은 고딕",
            AppTitle: "TwinkleStarKnight Note Overlay",
            ErrorTitle: "TwinkleStarKnight Note Overlay 오류",
            AlreadyRunningMessage: "TwinkleStarKnight Note Overlay가 이미 실행 중입니다. 트레이 아이콘을 확인하세요.",
            MenuStatusPrefix: "상태",
            MenuShowOverlay: "오버레이 표시",
            MenuLanguage: "언어 (Language)",
            MenuSettingsAndDiagnostics: "위치·크기 미세 조정 및 진단…",
            MenuExit: "종료",
            SettingsWindowTitle: "TwinkleStarKnight Note Overlay · 설정 · 진단",
            LabelLanguage: "표시 언어",
            LabelOffsetX: "가로 미세 보정 (X)",
            LabelOffsetY: "세로 미세 보정 (Y)",
            LabelBadgeScale: "배지 크기 배율",
            LabelBadgeOpacity: "배지 불투명도",
            CheckOnlyWhenFocused: "게임 창이 활성 상태일 때만 표시",
            CheckShowZeroBadge: "도착(0) 캐릭터에도 0 표시",
            CheckShowShadowBadges: "이동 예정(차지·행동 후·넉백) 반투명 배지 표시",
            ButtonResetDefaults: "기본값 복원",
            ButtonCopyDiagnostics: "진단 정보 복사",
            DiagStatusLabel: "상태",
            DiagTimelineLabel: "타임라인",
            DiagEnemyCtLabel: "적 CT",
            DiagPlayerCtLabel: "아군 CT",
            StatusWaitingForGame: "게임 실행 대기 중 (twinkle_starknights / X)",
            StatusResolvingMetadataFormat: "게임 연결됨 (PID {0}) · 메타데이터 탐색 중",
            StatusWaitingForBattle: "전투 진입 대기 중",
            StatusInBattleFormat: "전투 중 · Wave {0} · Turn {1}",
            StatusMetadataMismatch: "메타데이터 구조 불일치",
            StatusErrorPrefix: "오류"),

        [UiLanguage.Ja] = new(
            Language: UiLanguage.Ja,
            Code: "ja",
            NativeName: "日本語",
            FontFamilyName: "Meiryo UI",
            AppTitle: "TwinkleStarKnight Note Overlay",
            ErrorTitle: "TwinkleStarKnight Note Overlay エラー",
            AlreadyRunningMessage: "TwinkleStarKnight Note Overlay はすでに起動しています。タスクトレイを確認してください。",
            MenuStatusPrefix: "状態",
            MenuShowOverlay: "オーバーレイを表示",
            MenuLanguage: "言語 (Language)",
            MenuSettingsAndDiagnostics: "位置・サイズ調整と診断…",
            MenuExit: "終了",
            SettingsWindowTitle: "TwinkleStarKnight Note Overlay · 設定・診断",
            LabelLanguage: "表示言語",
            LabelOffsetX: "横位置の微調整 (X)",
            LabelOffsetY: "縦位置の微調整 (Y)",
            LabelBadgeScale: "バッジサイズ倍率",
            LabelBadgeOpacity: "バッジ不透明度",
            CheckOnlyWhenFocused: "ゲームがアクティブな時のみ表示",
            CheckShowZeroBadge: "行動ライン到達 (0) にも 0 を表示",
            CheckShowShadowBadges: "移動予定（チャージ・行動後・ノックバック）を半透明で表示",
            ButtonResetDefaults: "初期値に戻す",
            ButtonCopyDiagnostics: "診断情報をコピー",
            DiagStatusLabel: "状態",
            DiagTimelineLabel: "タイムライン",
            DiagEnemyCtLabel: "敵 CT",
            DiagPlayerCtLabel: "味方 CT",
            StatusWaitingForGame: "ゲーム起動待機中 (twinkle_starknights / X)",
            StatusResolvingMetadataFormat: "ゲーム接続済み (PID {0})・メタデータ解析中",
            StatusWaitingForBattle: "バトル開始待機中",
            StatusInBattleFormat: "バトル中・Wave {0}・Turn {1}",
            StatusMetadataMismatch: "メタデータ構造が一致しません",
            StatusErrorPrefix: "エラー"),

        [UiLanguage.En] = new(
            Language: UiLanguage.En,
            Code: "en",
            NativeName: "English",
            FontFamilyName: "Segoe UI",
            AppTitle: "TwinkleStarKnight Note Overlay",
            ErrorTitle: "TwinkleStarKnight Note Overlay Error",
            AlreadyRunningMessage: "TwinkleStarKnight Note Overlay is already running. Please check the system tray.",
            MenuStatusPrefix: "Status",
            MenuShowOverlay: "Show Overlay",
            MenuLanguage: "Language",
            MenuSettingsAndDiagnostics: "Position, Size & Diagnostics…",
            MenuExit: "Exit",
            SettingsWindowTitle: "TwinkleStarKnight Note Overlay · Settings & Diagnostics",
            LabelLanguage: "Language",
            LabelOffsetX: "Horizontal Offset (X)",
            LabelOffsetY: "Vertical Offset (Y)",
            LabelBadgeScale: "Badge Scale",
            LabelBadgeOpacity: "Badge Opacity",
            CheckOnlyWhenFocused: "Only show when game window is active",
            CheckShowZeroBadge: "Show 0 badge for arrived characters",
            CheckShowShadowBadges: "Show translucent preview badges (Charge / Restart / Knockback)",
            ButtonResetDefaults: "Reset Defaults",
            ButtonCopyDiagnostics: "Copy Diagnostics",
            DiagStatusLabel: "Status",
            DiagTimelineLabel: "Timeline",
            DiagEnemyCtLabel: "Enemy CT",
            DiagPlayerCtLabel: "Ally CT",
            StatusWaitingForGame: "Waiting for game (twinkle_starknights / X)",
            StatusResolvingMetadataFormat: "Game attached (PID {0}) · Resolving metadata",
            StatusWaitingForBattle: "Waiting for battle",
            StatusInBattleFormat: "In battle · Wave {0} · Turn {1}",
            StatusMetadataMismatch: "Metadata mismatch",
            StatusErrorPrefix: "Error"),

        [UiLanguage.ZhHans] = new(
            Language: UiLanguage.ZhHans,
            Code: "zh-Hans",
            NativeName: "简体中文",
            FontFamilyName: "Microsoft YaHei UI",
            AppTitle: "TwinkleStarKnight Note Overlay",
            ErrorTitle: "TwinkleStarKnight Note Overlay 错误",
            AlreadyRunningMessage: "TwinkleStarKnight Note Overlay 已在运行，请查看系统托盘图标。",
            MenuStatusPrefix: "状态",
            MenuShowOverlay: "显示悬浮窗",
            MenuLanguage: "语言 (Language)",
            MenuSettingsAndDiagnostics: "位置·大小微调与诊断…",
            MenuExit: "退出",
            SettingsWindowTitle: "TwinkleStarKnight Note Overlay · 设置 · 诊断",
            LabelLanguage: "显示语言",
            LabelOffsetX: "水平微调 (X)",
            LabelOffsetY: "垂直微调 (Y)",
            LabelBadgeScale: "徽章缩放倍率",
            LabelBadgeOpacity: "徽章不透明度",
            CheckOnlyWhenFocused: "仅在游戏窗口激活时显示",
            CheckShowZeroBadge: "到达行动线 (0) 时也显示 0",
            CheckShowShadowBadges: "显示移动预览半透明徽章（蓄力・行动后・击退）",
            ButtonResetDefaults: "恢复默认",
            ButtonCopyDiagnostics: "复制诊断信息",
            DiagStatusLabel: "状态",
            DiagTimelineLabel: "时间轴",
            DiagEnemyCtLabel: "敌方 CT",
            DiagPlayerCtLabel: "我方 CT",
            StatusWaitingForGame: "等待游戏启动 (twinkle_starknights / X)",
            StatusResolvingMetadataFormat: "已连接游戏 (PID {0}) · 正在解析元数据",
            StatusWaitingForBattle: "等待进入战斗",
            StatusInBattleFormat: "战斗中 · Wave {0} · Turn {1}",
            StatusMetadataMismatch: "元数据结构不匹配",
            StatusErrorPrefix: "错误"),

        [UiLanguage.ZhHant] = new(
            Language: UiLanguage.ZhHant,
            Code: "zh-Hant",
            NativeName: "繁體中文",
            FontFamilyName: "Microsoft JhengHei UI",
            AppTitle: "TwinkleStarKnight Note Overlay",
            ErrorTitle: "TwinkleStarKnight Note Overlay 錯誤",
            AlreadyRunningMessage: "TwinkleStarKnight Note Overlay 已在執行中，請查看系統匣圖示。",
            MenuStatusPrefix: "狀態",
            MenuShowOverlay: "顯示懸浮窗",
            MenuLanguage: "語言 (Language)",
            MenuSettingsAndDiagnostics: "位置・大小微調與診斷…",
            MenuExit: "結束",
            SettingsWindowTitle: "TwinkleStarKnight Note Overlay · 設定 · 診斷",
            LabelLanguage: "顯示語言",
            LabelOffsetX: "水平微調 (X)",
            LabelOffsetY: "垂直微調 (Y)",
            LabelBadgeScale: "徽章縮放倍率",
            LabelBadgeOpacity: "徽章不透明度",
            CheckOnlyWhenFocused: "僅在遊戲視窗啟用時顯示",
            CheckShowZeroBadge: "到達行動線 (0) 時也顯示 0",
            CheckShowShadowBadges: "顯示移動預覽半透明徽章（蓄力・行動後・擊退）",
            ButtonResetDefaults: "恢復預設",
            ButtonCopyDiagnostics: "複製診斷資訊",
            DiagStatusLabel: "狀態",
            DiagTimelineLabel: "時間軸",
            DiagEnemyCtLabel: "敵方 CT",
            DiagPlayerCtLabel: "我方 CT",
            StatusWaitingForGame: "等待遊戲啟動 (twinkle_starknights / X)",
            StatusResolvingMetadataFormat: "已連接遊戲 (PID {0}) · 正在解析中繼資料",
            StatusWaitingForBattle: "等待進入戰鬥",
            StatusInBattleFormat: "戰鬥中 · Wave {0} · Turn {1}",
            StatusMetadataMismatch: "中繼資料結構不相符",
            StatusErrorPrefix: "錯誤")
    };

    public static UiStrings Get(UiLanguage language) => Catalog[language];

    public static UiStrings Get(string? code) => Catalog[ParseLanguage(code)];

    public static string ToCode(UiLanguage language) => Catalog[language].Code;

    public static UiLanguage DetectDefaultLanguage()
    {
        var culture = CultureInfo.CurrentUICulture;
        string iso = culture.TwoLetterISOLanguageName.ToLowerInvariant();
        if (iso == "zh")
        {
            string name = culture.Name.ToLowerInvariant();
            if (name.Contains("hant", StringComparison.Ordinal)
                || name.EndsWith("-tw", StringComparison.Ordinal)
                || name.EndsWith("-hk", StringComparison.Ordinal)
                || name.EndsWith("-mo", StringComparison.Ordinal))
            {
                return UiLanguage.ZhHant;
            }

            return UiLanguage.ZhHans;
        }

        return iso switch
        {
            "ja" => UiLanguage.Ja,
            "en" => UiLanguage.En,
            "ko" => UiLanguage.Ko,
            _ => UiLanguage.Ko
        };
    }

    public static UiLanguage ParseLanguage(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return DetectDefaultLanguage();
        }

        string normalized = code.Trim().ToLowerInvariant();
        if (normalized is "ja" or "ja-jp" or "jp") return UiLanguage.Ja;
        if (normalized is "en" or "en-us" or "en-gb") return UiLanguage.En;
        if (normalized is "ko" or "ko-kr") return UiLanguage.Ko;
        if (normalized is "zh-hant" or "zh-tw" or "zh-hk" or "zh-mo" or "zh-cht") return UiLanguage.ZhHant;
        if (normalized is "zh" or "zh-cn" or "zh-hans" or "zh-sg" or "zh-chs") return UiLanguage.ZhHans;
        return DetectDefaultLanguage();
    }

    public static string FormatStatusMessage(UiStrings strings, LiveReaderStatus status, LiveBattleSnapshot? snapshot) =>
        status.State switch
        {
            LiveConnectionState.WaitingForGame => strings.StatusWaitingForGame,
            LiveConnectionState.ResolvingMetadata => string.Format(
                CultureInfo.InvariantCulture,
                strings.StatusResolvingMetadataFormat,
                status.ProcessId ?? 0),
            LiveConnectionState.WaitingForBattle => strings.StatusWaitingForBattle,
            LiveConnectionState.InBattle when snapshot is not null => string.Format(
                CultureInfo.InvariantCulture,
                strings.StatusInBattleFormat,
                snapshot.Wave,
                snapshot.TurnCount),
            LiveConnectionState.InBattle => strings.StatusWaitingForBattle,
            LiveConnectionState.MetadataMismatch => string.IsNullOrWhiteSpace(status.Message)
                ? strings.StatusMetadataMismatch
                : $"{strings.StatusMetadataMismatch}: {status.Message}",
            LiveConnectionState.Error => string.IsNullOrWhiteSpace(status.Message)
                ? strings.StatusErrorPrefix
                : $"{strings.StatusErrorPrefix}: {status.Message}",
            _ => status.Message
        };

    public static string FormatTrayTooltip(UiStrings strings, LiveReaderStatus status, LiveBattleSnapshot? snapshot)
    {
        string combined = $"{strings.AppTitle} · {FormatStatusMessage(strings, status, snapshot)}";
        return combined.Length <= 63 ? combined : combined[..63];
    }
}
