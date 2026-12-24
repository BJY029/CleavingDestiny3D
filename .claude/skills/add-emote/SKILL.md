---
name: add-emote
description: CleavingDestiny3D에 새 이모트(감정표현, 춤, 포즈)를 추가하는 절차. Mixamo 등에서 받은 FBX의 Humanoid 임포트 설정, EmoteSO 생성, EmoteCatalogSO 등록, 이름 번역, 아이콘 촬영, 상점 가격 등록(SKIN_CATALOG), 검증까지 다룬다. 사용자가 이모트를 추가/등록/판매하려 하거나, 이모트용 FBX를 넣어 두고 "이것도 넣어줘", "새 춤 추가", "이모트 아이콘 다시 찍어줘"라고 할 때, 또는 추가한 이모트가 상점이나 휠에 안 보이거나 재생되지 않을 때도 반드시 사용한다.
---

# 이모트 추가

이모트 하나는 **클립(FBX) + EmoteSO + 카탈로그 등록 + 번역 + 아이콘**으로 이루어지고, 유료라면 **서버 가격**이 더해진다.
상점 목록, 인게임 휠, 미리보기 창은 모두 카탈로그를 읽으므로 코드, 씬, Animator Controller는 수정할 필요가 없다.

## 1. 정할 것

사용자 요청과 FBX 이름에서 알아내고, 정말 알 수 없는 것만 묻는다.

| 항목 | 규칙 |
|---|---|
| EmoteId | `emote_snake_case`. 세이브, 네트워크, 서버 구매 기록에 남으므로 **출시 후 변경 금지**. 허용 문자 `a-zA-Z0-9_-`, 최대 64자, 대소문자 구분. 이미 있는 ID는 형식이 달라도(`Emote_Silly_dancing`) 고치지 않는다 |
| 에셋 이름 | `Emote_PascalCase`. 번역 키와 아이콘 파일 이름도 같게 쓴다 |
| 이름 | 한국어, 영어 |
| 반복 여부 | 취소할 때까지 이어지면 반복(춤, 눕기), 한 번 하고 끝나면 비반복(경례) |
| 무료/유료 | 무료는 카탈로그의 `freeEmotes`에, 유료는 서버 가격표에 넣는다. 말이 없으면 유료로 보고 가격을 묻는다 |

클립 구성은 다음과 같다.
- **Main**은 필수. 시작 동작이 따로 있으면 **Intro**, 마무리 동작이 있으면 **Outro**에 넣는다.
- 반복 이모트는 취소로 끝나므로 Outro를 쓸 수 없다.
- 도끼를 넣고 꺼내는 동작은 게임이 앞뒤에 자동으로 붙인다. 클립에 넣지 않는다.

## 2. FBX 넣기

`Assets/Rig/Player1/Emotion/`에 동작 이름으로 저장한다. Mixamo에서는 **FBX for Unity, Without Skin, 30fps**로 받고, 제자리에서 벗어나는 동작은 **In Place**를 켠다.
Mixamo에는 로그인이 필요하므로 다운로드는 사용자에게 맡긴다.

## 3. 번역 추가

`Assets/Localization/EMOTE_CSV.csv`에 `에셋이름,한국어,English` 한 줄을 추가한다.
파일 끝에 줄바꿈이 없을 수 있다. 그대로 덧붙이면 마지막 이모트 이름과 합쳐지므로 먼저 확인한다. 이름에 쉼표는 쓰지 않는다.

## 4. 에셋 생성과 등록

플레이 모드가 아닌 상태에서 `scripts/register_emote.cs`의 맨 위 설정값만 바꿔 UnityMCP `execute_code`로 실행한다(C# 6, 메서드 본문 형태). 파일을 프로젝트에 복사할 필요는 없다.

이 스크립트는 FBX 임포트 설정, EmoteSO 생성, 카탈로그 등록을 하고 마지막에 카탈로그 오류를 돌려준다. `errors: 0`이어야 다음으로 넘어간다. 같은 ID가 다른 에셋에 있으면 아무것도 바꾸지 않고 멈춘다. 같은 에셋으로 다시 실행하면 갱신한다.

UnityMCP가 없으면 사용자에게 아래를 인스펙터에서 하도록 안내한다.
1. FBX > Rig: `Humanoid`, `Copy From Other Avatar`, Source는 `Salute.fbx`와 같은 아바타
2. FBX > Animation: 클립 이름 변경, 반복이면 `Loop Time` 켜기, `Root Transform Position (Y)`의 `Bake Into Pose` 켜기, Based Upon은 `Original`
3. `Assets/4_ScriptableObjects/Emote/`에서 Create > Scriptable Objects > EmoteSO를 만들고 값을 채운다. Display Name의 Table Type은 `Emote`
4. `EmoteCatalogSO`의 Emotes에 추가하고, 무료면 Free Emotes에도 추가

Y를 포즈에 굽는 이유는 게임이 이모트 중 루트 이동을 무시하기 때문이다. 굽지 않으면 앉거나 눕는 동작에서 몸이 공중에 뜬다. XZ는 굽지 않아야 이동량이 버려져 제자리에서 재생된다.

**몸이 도는 동작**(스핀, 턴)은 같은 이유로 회전이 버려져 앞만 보고 발만 움직인다. `bakeRotation = true`로 등록한다(인스펙터에서는 `Root Transform Rotation`의 `Bake Into Pose`, Based Upon은 `Body Orientation`). 한 바퀴를 온전히 돌면 `averageAngularSpeed`가 0으로 나오므로 수치로 판단하지 말고 5단계의 시트에서 뒷모습이 나오는지 본다.

사용자가 EmoteSO를 미리 만들어 두었다면 그 ID, 번역 키, 반복 여부를 스크립트 설정값에 옮겨 쓴다. 복제해서 만든 SO에는 다른 이모트의 아이콘이 남아 있을 수 있으니 새로 찍는다.

`defaultLoadout`은 건드리지 않는다. 슬롯 5개가 차 있고, 바꾸면 휠을 편집한 적 없는 모든 플레이어의 기본 구성이 바뀐다.

## 5. 아이콘

1. `scripts/icon_sheet.cs`를 실행하면 Main 클립을 8개 시점에서 찍은 `Temp/emote_icon_sheet.png`가 나온다.
2. 이미지를 열어 **작게 봐도 무슨 동작인지 알 수 있는 칸**을 고른다. 시점은 `(칸 번호 + 0.5) / 8`이고 칸 번호는 왼쪽부터 0이다.
3. 눕는 동작처럼 형태가 안 보이면 EmoteSO의 `previewAngle`을 바꾸고 다시 찍는다. X는 내려다보는 각도, Y는 좌우 각도이다. 기본은 (8, 20), 눕기는 (50, 60)을 쓴다. 상점 미리보기도 이 각도를 쓴다.
4. `execute_code`로 확정한다: `return EmoteIconCapture.Capture(emote, 시점);` 저장과 아이콘 연결까지 된다.

기존 아이콘 전체를 다시 찍으라는 요청이 아니면 다른 이모트의 아이콘은 건드리지 않는다.

## 6. 가격 등록 (유료만)

UGS 대시보드는 사용자가 직접 바꿔야 한다. Remote Config `SKIN_CATALOG`에 추가할 항목을 그대로 붙여 넣을 수 있게 준다.

```json
"emote_example": { "currency": "coins", "price": 100 }
```

- 이모트 상점은 `coins`만 받는다. 다른 통화를 넣으면 판매 정보가 없는 것으로 표시된다.
- 가격은 따옴표 없는 정수다. 문자열이면 서버의 `PurchaseSkin`이 오류를 낸다.
- 게임이 접속하는 환경에 게시해야 한다. 서버 스크립트는 수정할 필요가 없다.

## 7. 검증

1. `execute_code`로 `return string.Join("\n", QARegressionChecks.Emotes());` 실행. 모든 캐릭터에서 새 이모트가 재생되는지 확인한다. 실패하면 예외가 난다.
2. 플레이 모드에서 상점의 이모트 탭을 열어 이름, 아이콘, 가격을 보고, 칸에 마우스를 올려 미리보기가 잘리거나 떠 있지 않은지 본다.
3. 콘솔에 `[EmoteCatalog]` 오류가 없는지 확인하고 플레이 모드를 종료한다.
4. `git status`로 예상한 파일만 바뀌었는지 본다: FBX, EmoteSO, 아이콘 PNG(각 .meta 포함), `EmoteCatalogSO.asset`, `EMOTE_CSV.csv`.

이모트는 모든 캐릭터가 함께 쓴다. 크게 앉거나 눕는 동작이면 체형이 다른 캐릭터 한둘도 확인한다: `EmoteIconCapture.Render(클립, 시점, emote.PreviewAngle, 캐릭터SO.LobbyPrefab)`이 PNG 바이트를 돌려준다. 새 캐릭터를 만드는 작업은 `add-character` 스킬을 쓴다.

실제 구매와 2인 매치 동기화는 자동으로 확인할 수 없으니 사용자에게 남은 일로 알린다. 커밋은 요청받았을 때만 한다.

## 문제가 생겼을 때

| 증상 | 원인 |
|---|---|
| 상점에 안 보임 | 카탈로그 `emotes`에 없음 |
| 이름이 키 그대로 나오거나 비어 있음 | CSV에 키가 없거나, 줄이 합쳐졌거나, `textID`가 다름 |
| 가격이 `—` | `SKIN_CATALOG`에 없거나 ID 대소문자가 다르거나 통화가 `coins`가 아님. 게임을 다시 실행해야 새 가격을 읽는다 |
| `Loop 설정과 Main 클립의 Loop Time이 다릅니다` | EmoteSO의 Loop와 FBX의 Loop Time을 맞춘다 |
| `Humanoid 클립이 아닙니다` | FBX Rig이 Humanoid가 아님 |
| 자세가 뒤틀림 | 골격이 Mixamo와 다름. `copyAvatar`를 `false`로 두고 다시 등록한다 |
| 몸이 뜨거나 땅에 묻힘 | Y 포즈 굽기가 꺼져 있음 |
| 도는 동작인데 앞만 봄 | 회전 포즈 굽기가 꺼져 있음. `bakeRotation = true`로 다시 등록한다 |
| 반복 이음매가 튐 | 첫 프레임과 끝 프레임의 자세가 다름. FBX의 클립 구간을 자르거나 Loop Pose를 켠다 |
