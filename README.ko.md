[English](README.md) | [한국어](README.ko.md) | [日本語](README.ja.md)

# TwinkleStarKnight Note Overlay

PC판 *트윙클 스타 나이츠*(`twinkle_starknights.exe` 및 `twinkle_starknightsX.exe`) 전투 화면에서 아군·적 각 캐릭터 노트의 우측 상단에 **남은 CT 숫자(`0`~`30`)**를 깔끔한 원형 배지로 표시하는 **완전 무훅 · 읽기 전용** 투명 오버레이 도구입니다.

## 주요 기능

- **모든 캐릭터의 실제 남은 CT 표시 (`0`~`30`):**
  - **행동 라인 도착 (`0`):** 금색 테두리 원형 배지에 `0` 표시
  - **화면 표시 구간 (`1`~`22`):** 아군(하늘색 테두리) · 적(분홍 테두리) 원형 배지 표시
  - **화면 밖 구간 (`23`~`30`):** 기존 인게임 넘침 표시 자리를 불투명 원형 배지로 덮어 실제 남은 CT(`23`~`30`)로 통일 표시
  - **스턴 상태:** 순수 `noteCount` 표시
- **이동 예정 반투명 배지 표시:**
  - **차지**(핑크), **공격·유니존 행동 후 재출발**(하늘색), **적 넉백**(주황-코랄) 미리보기 박스가 뜰 때 우측 상단에 점선 테두리 반투명 원형으로 이동 예정 CT를 함께 표시합니다.
- **타임라인 이동 및 연출 자동 추적:**
  - 커맨드 선택 시 타임라인 좌측 이동을 자연스럽게 따라가며, EX 컷인·보스 연출·로비·창 최소화 시 자동으로 숨깁니다.
- **100% 무훅 · 순수 읽기 전용:**
  - 게임 프로세스를 `PROCESS_VM_READ | PROCESS_QUERY_INFORMATION` 권한으로만 엽니다.
  - 게임 파일·메모리·코드를 단 1바이트도 수정하지 않으며, DLL 인젝션·훅·스레드 정지·자동 입력이 전혀 없습니다.
- **패치 자동 대응:**
  - 고정 RVA나 고정 오프셋을 쓰지 않고, 실행 시 `GameAssembly.dll` 익스포트와 `global-metadata.dat`에서 `Il2CppClass`·`FieldInfo` 오프셋을 이름 기준으로 동적 해석합니다.
- **일반판 / X판 동시 지원:** `twinkle_starknights.exe`와 `twinkle_starknightsX.exe`를 모두 자동 인식합니다.
- **5개 언어 실시간 전환:** 日本語 / English / 한국어 / 简体中文 / 繁體中文.

## 실행 요구 사항

- Windows 10 / 11 (x64)
- [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) (경량 단일 EXE 실행 시 필요)
- [.NET 10 SDK (x64)](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) (소스에서 직접 빌드할 경우)

## 사용 방법

1. **Releases**에서 `TwinkleStarKnightNoteOverlay.exe`를 받거나 아래 명령으로 빌드합니다.
2. 게임 실행 전이나 전투 도중에 `TwinkleStarKnightNoteOverlay.exe`를 실행하면 트레이 아이콘으로 상주하며 게임에 자동으로 붙습니다.
3. 트레이 아이콘을 우클릭(또는 더블 클릭)하면 다음 설정을 바로 바꿀 수 있습니다.
   - 오버레이 표시 켜기/끄기
   - 표시 언어 변경 (`日本語` / `English` / `한국어` / `简体中文` / `繁體中文`)
   - **위치·크기 미세 조정 및 진단** 창 (X/Y 미세 보정, 크기 배율, 불투명도, 실시간 상태 확인)

설정은 실행 파일 옆 `note-overlay-settings.json`에 저장됩니다(쓰기 불가 폴더에서는 `%LOCALAPPDATA%\TwinkleStarKnightNoteOverlay\settings.json` 사용).

## 소스에서 빌드 및 배포

```powershell
# 전체 솔루션 빌드
dotnet build TwinkleStarKnightNoteOverlay.sln -c Release

# 오프라인 자가 검증 실행
dotnet run --project src/note-overlay/TwinkleStarKnightNoteOverlay.csproj -c Release -- --self-test

# 경량 단일 EXE 빌드 (약 0.5 MB, .NET 10 Desktop Runtime 필요)
.\scripts\publish.ps1

# 선택: .NET 런타임 포함 단일 EXE 빌드
.\scripts\publish.ps1 -SelfContained
```

## 프로젝트 구성

| 경로 | 역할 |
|---|---|
| `src/live-state/` | 전투 스냅숏 DTO, 배지 좌표 계산 및 타임라인 계산 (`net10.0`) |
| `src/live-reader/` | 무훅·읽기 전용 프로세스 리더 및 런타임 IL2CPP 동적 메타데이터 해석 (`net10.0`) |
| `src/note-overlay/` | Win32 `UpdateLayeredWindow` 투명 클릭 통과 오버레이, 트레이 메뉴, 설정·진단 창, 5개 언어 UI (`net10.0-windows`) |

## 주의 사항

본 프로그램은 개인 편의를 위한 비공식 외부 도구입니다. 게임 파일이나 메모리, 네트워크 패킷을 일절 변조하지 않는 읽기 전용 방식으로 동작하지만, 사용에 따른 책임은 사용자 본인에게 있습니다.
