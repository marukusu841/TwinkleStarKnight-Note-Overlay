[English](README.md) | [한국어](README.ko.md) | [日本語](README.ja.md)

# TwinkleStarKnight Note Overlay

PC版『ティンクルスターナイツ』（`twinkle_starknights.exe` / `twinkle_starknightsX.exe`）のバトル画面において、味方・敵それぞれのノーツ右上に**正確な残りCT（`0`〜`30`）**を円形バッジで表示する、**完全ノーフック・読み取り専用**の透過オーバーレイツールです。

## 主な機能

- **全ノーツの正確な残りCT表示（`0`〜`30`）：**
  - **行動ライン到達（`0`）：** 金枠の円形バッジで `0` を表示
  - **画面内区間（`1`〜`22`）：** 味方（シアン枠）・敵（ピンク枠）の円形バッジを表示
  - **画面外区間（`23`〜`30`）：** ゲーム内の超過表示位置を不透明バッジで覆い、実際の残りCT（`23`〜`30`）を統一表示
  - **スタン中：** 純粋な `noteCount` を表示
- **移動予定の半透明プレビューバッジ：**
  - **チャージ**（ピンク）、**攻撃・ユニゾン後の再配置**（シアン）、**敵ノックバック**（コーラルオレンジ）の予測ボックス表示時に、点線枠の半透明バッジで移動後のCTを併記します。
- **タイムライン移動・演出への自動追従：**
  - コマンド選択時のタイムライン左スライドに追従し、EXカットイン・ボス演出・ホーム画面・最小化時は自動で非表示になります。
- **完全ノーフック・読み取り専用：**
  - ゲームプロセスは `PROCESS_VM_READ | PROCESS_QUERY_INFORMATION` のみで開きます。
  - ゲームファイル・メモリ・コードを一切書き換えず、DLLインジェクション・フック・スレッド停止・自動入力を行いません。
- **アップデート耐性のある動的メタデータ解析：**
  - 固定RVAや固定オフセットを使わず、起動時に `GameAssembly.dll` のエクスポートと `global-metadata.dat` から `Il2CppClass` / `FieldInfo` オフセットを名前ベースで動的取得します。
- **通常版 / X版の両対応：** `twinkle_starknights.exe` と `twinkle_starknightsX.exe` の両方を自動認識します。
- **5言語リアルタイム切替：** 日本語 / English / 한국어 / 简体中文 / 繁體中文。

## 動作環境

- Windows 10 / 11 (x64)
- [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)（軽量単体EXEの実行に必要）
- [.NET 10 SDK (x64)](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)（ソースからビルドする場合）

## 使い方

1. **Releases** から `TwinkleStarKnightNoteOverlay.exe` をダウンロードするか、ソースからビルドします。
2. ゲーム起動前またはバトル中に `TwinkleStarKnightNoteOverlay.exe` を起動すると、タスクトレイに常駐して自動接続します。
3. タスクトレイアイコンを右クリック（またはダブルクリック）して以下を操作できます。
   - オーバーレイ表示のON/OFF
   - 表示言語の切替（`日本語` / `English` / `한국어` / `简体中文` / `繁體中文`）
   - **位置・サイズ調整と診断** ウィンドウ（X/Y微調整、サイズ倍率、不透明度、状態確認）

設定は実行ファイルと同じフォルダの `note-overlay-settings.json` に保存されます（書き込み不可フォルダでは `%LOCALAPPDATA%\TwinkleStarKnightNoteOverlay\settings.json` を使用）。

## ビルド方法

```powershell
# ソリューションをビルド
dotnet build TwinkleStarKnightNoteOverlay.sln -c Release

# オフライン自己検証を実行
dotnet run --project src/note-overlay/TwinkleStarKnightNoteOverlay.csproj -c Release -- --self-test

# 軽量単体EXEを出力（約0.5 MB、.NET 10 Desktop Runtime が必要）
.\scripts\publish.ps1

# オプション: .NET ランタイム同梱の単体EXEを出力
.\scripts\publish.ps1 -SelfContained
```

## 構成

| ディレクトリ | 役割 |
|---|---|
| `src/live-state/` | バトルスナップショットDTO、バッジ座標・タイムライン計算 (`net10.0`) |
| `src/live-reader/` | ノーフック読み取り専用リーダー、動的IL2CPPメタデータ解析 (`net10.0`) |
| `src/note-overlay/` | Win32 `UpdateLayeredWindow` 透過オーバーレイ、トレイUI、設定・診断画面、5言語対応 (`net10.0-windows`) |

## 免責事項

本ツールは個人利用向けの非公式ユーティリティです。ゲームファイル・メモリ・通信内容の改変は一切行いませんが、ご利用は自己責任でお願いいたします。
