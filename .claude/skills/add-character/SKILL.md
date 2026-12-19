---
name: add-character
description: CleavingDestiny3D에 새 플레이어 캐릭터(스킨)를 추가하는 절차. 리깅된 FBX로 인게임 플레이어 프리팹, 로비 전시 프리팹, 상점 아이콘, CharacterSkinSO를 만들고 카탈로그에 등록하며, 이모트/도끼/Photon 호환과 서버 가격(SKIN_CATALOG)까지 다룬다. 사용자가 캐릭터나 스킨을 추가/등록/판매하려 하거나, 캐릭터 FBX를 주면서 "이 캐릭터 넣어줘", "새 기사 추가"라고 할 때, 캐릭터 아이콘을 바꿀 때, 또는 새 캐릭터가 로비에 기본 캐릭터로 나오거나 이모트가 깨지거나 매치에서 다른 모습으로 나올 때도 반드시 사용한다. 도끼 스킨 추가나 리깅 작업에는 쓰지 않는다.
---

# 캐릭터 추가

대부분의 작업은 에디터 도구 `Assets/Editor/CharacterOnboarding/CharacterOnboarding.cs`가 한다. UnityMCP `execute_code`로 호출한다.
이 파일이 유일한 최신본이다. `Tools/Skills/unity-character-onboarding`은 Codex용 이전 버전이고 거기 든 스크립트에는 로비, 이모트 처리가 없으므로 덮어쓰지 않는다.

캐릭터 하나가 쓰이는 곳은 다음과 같다. 하나라도 빠지면 그 화면만 조용히 기본 캐릭터로 나온다.

| 쓰이는 곳 | 필요한 것 |
|---|---|
| 매치(Photon 생성) | `characterPrefab` = `Assets/Resources/Player/Characters/<id>.prefab` |
| 로비 전시, 이모트 미리보기(장착 캐릭터로 확장 시) | `lobbyPrefab` = `Assets/3_Prefabs/LobbyDisplay/Characters/<id>.prefab` |
| 상점 카드, 장착 표시 | `icon`, `displayName` |
| 구매 | 서버 `SKIN_CATALOG`의 가격. SO의 `price`는 기록용이며 서버 가격을 대신하지 않는다 |

## 1. 입력

- **FBX**: 리깅된 Humanoid 모델. 뼈가 없는 메시는 여기서 처리할 수 없으니 Mixamo 등에서 리깅해 오도록 안내한다. 텍스처는 FBX와 같은 폴더나 `.fbm` 폴더에 있어야 함께 복사된다. 원본은 `Assets/Rig/<이름>Player/`에 둔다.
- **표시 이름**, **가격**(0 이상의 정수, 코인)
- **ID**: `snake_case` 소문자. 세이브, 구매 기록, Photon 경로에 쓰이므로 공개 후 바꾸지 않는다. 도끼와 이모트 ID까지 포함해 겹치지 않아야 한다(서버 `ownedItems`를 함께 쓴다). 한글 이름이면 영문 ID를 제안한다.
- **아이콘**: 기존 캐릭터는 모두 **정면 T자 포즈, 투명 배경, 약 1254px PNG** 아트를 쓴다. FBX 옆에 정면도 PNG가 있으면 열어서 투명 배경인지 확인하고 아이콘으로 넘긴다. 없으면 모델을 찍어 대신 쓰고, 그림체가 다르다고 알린다.

이름과 가격을 모르면 묻고, 나머지는 위 규칙으로 정한다.

## 2. 생성

플레이 모드와 애니메이션 미리보기를 끄고, 컴파일 오류가 없는지 확인한 뒤 실행한다. 사용자가 준 문자열은 C# 리터럴로 안전하게 이스케이프한다.

```csharp
return CharacterOnboarding.Build("Assets/Rig/BluePlayer/model.fbx", "Blue Knight", 250, "blue_knight",
    iconPng: "Assets/Rig/BluePlayer/front.png");   // 아이콘 아트가 없으면 iconPng 생략
```

`Assets/CharacterOnboarding/<id>/`에 모델, 재질, 아이콘, SO, 미리보기, 보고서를 만들고 인게임/로비 프리팹을 생성한다. 카탈로그와 UGS는 바꾸지 않는다.

- 인게임 프리팹은 `Player1`을 복제해 몸만 바꾼 것이다. Photon, 카메라, 도끼, 이펙트, 이모트 카탈로그 연결은 그대로 유지된다.
- 키는 FBX 임포트 배율로 맞춘다. 아바타를 만든 뒤 뼈의 Transform을 조절하면 Humanoid 비율이 깨지므로 그렇게 고치지 않는다.
- 로비 프리팹은 애니메이터와 메시만 담고, 발 높이와 중심을 기본 캐릭터에 맞춘다. 로비 씬에서 따로 위치를 조정하지 않는다.
- 같은 입력으로 다시 실행하면 이어서 진행한다. 다른 입력으로 같은 ID를 쓰면 거부한다. 거부를 피하려고 폴더를 지우거나 `report.json`을 고치지 않는다.

## 3. 눈으로 확인

`report.json`의 `warnings`를 읽고, 아래 이미지를 **모두 실제로 열어서** 본다. 도구는 구조만 검사하므로 뒤틀림이나 색 문제는 여기서만 걸러진다.

| 파일 | 볼 것 |
|---|---|
| `Preview_idle.png`, `Preview_walk.png` | 비율, 텍스처와 색, 발 위치, 오른손의 도끼 위치 |
| `Preview_hit.png` | 어깨와 팔꿈치 변형 |
| `Preview_emotes.png` | 카탈로그 순서대로 모든 이모트의 중간 자세. 무릎 꿇기와 눕기에서 치마나 갑옷이 크게 뚫리거나 찢어지는지, 손이 몸에 깊이 파묻히는지 |
| `Icon.png` | 투명 배경, 잘림, 다른 캐릭터와 어울리는지 |

왼손이 도끼 자루에서 떨어져 보이는 것은 정상이다. 왼손 위치는 게임 중 IK가 맞추므로 정지 이미지로는 판단할 수 없다.

프리팹이나 재질을 고쳤다면 `return CharacterOnboarding.RefreshPreviews("<report.json 경로>");`를 실행하고 다시 본다. 아이콘은 바뀌지 않는다. 등록 전에 이모트를 추가하거나 수정한 경우에도 프리팹의 의존성이 바뀌어 등록이 거부되므로 같은 방법으로 갱신한다.

문제를 자신 있게 고칠 수 없으면 등록하지 말고, 무엇이 막혔는지 이미지와 함께 보고한다.

## 4. 이모트 재생 검사

```csharp
return string.Join("\n", QARegressionChecks.Emotes());
```

`Assets/Resources/Player` 아래 모든 캐릭터로 모든 이모트를 실제 Animator에서 재생한다. `<id>`로 시작하는 줄이 이모트마다 있어야 한다. 이모트는 공용 카탈로그를 쓰므로 캐릭터별로 등록할 것은 없다.

새 이모트를 만드는 작업은 `add-emote` 스킬을 쓴다.

## 5. 등록

확인을 마친 뒤에만 실행한다. 두 번째 인자는 "이미지를 직접 봤다"는 뜻이다.

```csharp
return CharacterOnboarding.Register("Assets/CharacterOnboarding/blue_knight/report.json", true);
```

## 6. 상점과 로비 확인

플레이 모드에서 상점의 캐릭터 탭을 열어 카드의 아이콘과 이름을 본다. 가격은 서버에 등록하기 전까지 나오지 않는 것이 정상이다.
아직 보유하지 않은 캐릭터는 장착할 수 없다. 로비 모습은 로비 프리팹이 참조되어 있는지로 확인하고, 세이브나 보유 목록을 조작해서 확인하지 않는다.

`git status`로 바뀐 파일이 `Assets/CharacterOnboarding/<id>/`, 두 프리팹, `CharacterSkinCatalogSO.asset`(각 .meta 포함)뿐인지 본다.

## 7. 사용자에게 알릴 것

- 캐릭터 ID와 만든 프리팹, 확인한 것과 확인하지 못한 것
- `remote-config-entry.json`의 내용. Remote Config `SKIN_CATALOG`에 **기존 항목을 유지한 채 추가**하고, 게임이 접속하는 환경에 게시해야 한다. 통화는 `coins`, 가격은 따옴표 없는 정수다. 서버의 `PurchaseSkin`은 카탈로그의 ID를 모두 처리하므로 수정하지 않는다
- 직접 해 볼 것: 실제 구매와 장착, 로비 표시, 2인 매치에서 상대에게 보이는 모습, 자기 시점에서 몸이 가려지는지, 도끼 타격과 왼손 위치, 이모트 때 도끼가 등에 붙는지

UGS 게시, 실제 구매, 커밋은 사용자가 요청하지 않으면 하지 않는다.

## 기존 캐릭터를 바꿀 때

- **아이콘 교체**: `Assets/CharacterOnboarding/<id>/Icon.png`를 덮어쓴다. `.meta`를 유지하면 연결이 끊기지 않는다.
- **`Player1` 프리팹을 고쳤을 때**: 캐릭터 프리팹은 상속이 아닌 복사본이라 자동으로 반영되지 않는다. 새 컴포넌트나 참조를 추가했다면 `Player/Characters/`의 프리팹과 `RedPlayer`, `Player2`에도 필요한지 확인한다.
- **이모트 미리보기를 장착 캐릭터로 바꿀 때**: `EmotePreviewStage.PreviewCharacter` 한 곳만 바꾼다. 이 화면은 `lobbyPrefab`을 쓴다.

## 문제가 생겼을 때

| 증상 | 원인 |
|---|---|
| `Humanoid mapping failed` | 리깅이 안 됐거나 필수 뼈가 매핑되지 않음. FBX 원본을 고쳐야 한다 |
| `no base texture` 경고 | 텍스처가 FBX 옆에 없음. 단색이 의도된 것인지 사용자에게 확인한다 |
| `Prefab dependencies changed` | 미리보기 이후 프리팹, 재질, 이모트가 바뀜. `RefreshPreviews` 후 다시 본다 |
| `Emote catalog: ...` | 캐릭터가 아니라 이모트 카탈로그의 오류. `add-emote`로 해결한다 |
| `ID already belongs` / `already exists` | 이미 쓰는 ID. 다른 ID를 쓴다 |
| 로비에 기본 캐릭터가 나옴 | SO의 `lobbyPrefab`이 비어 있음 |
| 매치에서 기본 캐릭터가 나옴 | 보유 확인 실패나 시간 초과(약 10초), 또는 프리팹이 Resources 경로와 다름. 장착 변경은 다음 매치부터 적용된다 |
| 상점 가격이 안 나옴 | `SKIN_CATALOG`에 없거나 ID나 통화가 다름. 게임을 다시 실행해야 읽는다 |
