# Agent Duel — LLM이 플레이어로 AI 모드를 플레이하기

Unity Editor의 실제 솔로 AI 모드에서, 외부 에이전트(Claude 등)가 사람 플레이어 자리를 조작하는 Editor 전용 도구입니다.
규칙을 따로 구현하지 않고 게임의 요청 함수를 그대로 부르므로, 상대는 실제 `AIBrain`입니다.
(`AISimulation`의 LLM 시뮬레이터는 규칙 사본 위에서 LLM끼리 싸우는 별개 도구입니다.)

## 사용법

프로젝트를 Unity로 연 뒤, 프로젝트 폴더에서 실행합니다.

```
unity command duel start                # Play Mode 진입, 솔로 경기 시작 (--speed 1~20, 기본 10)
unity command duel wait                 # 내 차례까지 대기하고 상태 출력
unity command duel state                # 현재 상태만 출력
unity command duel pick --item 2000     # 제안 선택
unity command duel use --slot 0         # 아이템 사용 (제물 바치기는 --sacrifice 슬롯)
unity command duel steal --slot 1       # 락픽으로 AI 슬롯 1 훔치기
unity command duel attack --ratio 100   # 게이지 0~100으로 공격, 다음 차례까지 대기
unity command duel upgrade --building Mine
unity command duel shop [--reload true]
unity command duel buy --item 2000
unity command duel ready                # 마을 종료, 다음 차례까지 대기
unity command duel stop                 # 종료
```

한 차례를 명령 하나로 끝내려면 다음을 씁니다. 아이템은 ID나 슬롯 번호로 지정합니다.

```
unity command duel turn --pick 1003 --use 2001,1000 --attack 100
unity command duel village --upgrade Mine,Mine,Barrier
```

### 자동 경기

에이전트 대신 내장 봇이 플레이어를 맡습니다. 한 경기에 1분 정도 걸립니다.

```
unity command duel auto --matches 5       # 5경기 연속 진행. 결과는 duel state에 표시
unity command duel auto --until-tree 9000 # 나무 체력이 9000 이하가 되면 멈추고 조작을 넘김
```

봇은 단순한 우선순위로 행동하고 종반에는 게임 AI와 같은 수읽기를 씁니다. 사람의 실력을 대신하지 않으므로 승률은 수정 전후를 비교하는 용도로만 보세요.

마을 판단만 많이 비교할 때는 Unity 없이 도는 `Tools/Tests/AIVillage`가 빠릅니다. 규칙을 줄인 모의 게임이므로 최종 확인은 실제 경기로 하세요. `balance`로 바꿔 볼 수 있는 수치는 `Balance.cs`에 있습니다.

```
dotnet run -c Release --project Tools/Tests/AIVillage                         # 규칙 검사
dotnet run -c Release --project Tools/Tests/AIVillage -- sim 1200 1           # 이전 정책과 1200판 (판수 승 무 ...)
dotnet run -c Release --project Tools/Tests/AIVillage -- sim 1200 1 income=2  # 가중치를 바꿔서 비교
dotnet run -c Release --project Tools/Tests/AIVillage -- balance 1200 1 ban=B # 한쪽만 방벽 금지 (판수 승 무 마을파괴 ...)
```

`wait`, `attack`, `ready`는 최대 45초 기다립니다. 결과가 `Waiting`이면 `wait`를 다시 부릅니다.

## 알아둘 점

- 대전 중에는 에디터 소리를 끄고, 끝나면 원래 설정으로 되돌립니다.
- 맵 소개, 턴 결과, 밤 전환처럼 배속을 무시하는 연출은 대전 중에만 0.1초로 줄입니다. 씬과 프리팹에는 저장되지 않습니다.
- **전적·보상은 기록하지 않습니다.** 경기 중 로컬 전적 저장과 서버 보상 정산을 막습니다. 관련 필드 이름이 바뀌면 `start`가 거부됩니다. 로비의 로그인과 지갑 동기화는 평소처럼 일어납니다.
- 에이전트가 생각하는 동안 턴·마을 제한 시간은 멈춥니다. 시간 압박은 시험하지 않습니다.
- 게이지는 지정값 ±5(`--error`)의 오차가 붙고, 훔치기는 게임 AI와 같은 확률로 판정합니다. 가지 줍기는 하지 않습니다.
- 상태에는 사람이 볼 수 있는 정보만 나옵니다. 연막 중에는 나무 체력이 `?`입니다.
- 경기 기록은 `Logs/AgentDuel/*.log`에 남습니다. AI의 후보별 점수(`(AI 판단)`)와 나무 체력이 들어 있으므로 **경기가 끝난 뒤에** 읽으세요.
