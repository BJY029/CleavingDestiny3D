// UGS Cloud Code 스크립트 "SubmitMatchReward"의 사본입니다. 수정 후 대시보드에 붙여 넣고 Publish해야 적용됩니다.
const { DataApi } = require("@unity-services/cloud-save-1.4");
const { SettingsApi } = require("@unity-services/remote-config-1.1");

const STATE_KEY = "matchRewardState";
const REWARD_RULES_KEY = "REWARD_RULES";
const MAX_BALANCE = 2147483647;
const DAY_MS = 24 * 60 * 60 * 1000;

// Remote Config에서 보상 규칙 조회
async function loadRewardRules(context) {
  const { projectId, environmentId } = context;
  const remoteConfig = new SettingsApi(context);

  const response = await remoteConfig.assignSettingsGet(
    projectId,
    environmentId,
    "settings",
    [REWARD_RULES_KEY]
  );

  const rules =
    response?.data?.configs?.settings?.[REWARD_RULES_KEY];

  if (!rules || typeof rules !== "object" || Array.isArray(rules)) {
    throw new Error("REWARD_RULES is missing or invalid.");
  }

  // 모든 설정값 검증
  const fields = [
    "winCoins",
    "drawCoins",
    "lossCoins",
    "firstWinBonusCoins",
    "maxMatchSticks",
    "dailySticks",
    "dailyCoins",
    "dailyMatches",
    "retryWindowDays"
  ];

  for (const key of fields) {
    const value = rules[key];

    if (
      !Number.isSafeInteger(value) ||
      value < 0 ||
      value > MAX_BALANCE
    ) {
      throw new Error(`Invalid REWARD_RULES.${key}`);
    }
  }

  if (rules.dailyMatches < 1) {
    throw new Error("dailyMatches must be positive.");
  }

  if (rules.retryWindowDays < 1 || rules.retryWindowDays > 30) {
    throw new Error("retryWindowDays must be between 1 and 30.");
  }

  return {
    winCoins: rules.winCoins,
    drawCoins: rules.drawCoins,
    lossCoins: rules.lossCoins,
    firstWinBonusCoins: rules.firstWinBonusCoins,
    maxMatchSticks: rules.maxMatchSticks,
    dailySticks: rules.dailySticks,
    dailyCoins: rules.dailyCoins,
    dailyMatches: rules.dailyMatches,
    retryWindowMs: rules.retryWindowDays * DAY_MS
  };
}

module.exports = async ({ params, context }) => {
  if (!context.playerId) {
    throw new Error("Player authentication required.");
  }

  const {
    settlementId,
    submittedAt,
    collectedSticks,
    result
  } = params;

  // 정산 ID 검증
  if (
    typeof settlementId !== "string" ||
    !/^[a-f0-9]{32}$/.test(settlementId)
  ) {
    throw new Error("Invalid settlementId.");
  }

  // 요청 시간 검증
  if (typeof submittedAt !== "string") {
    throw new Error("Invalid submittedAt.");
  }

  const timestamp = Date.parse(submittedAt);

  if (!Number.isFinite(timestamp)) {
    throw new Error("Invalid submittedAt.");
  }

  // Remote Config에서 설정값 불러오기
  const rules = await loadRewardRules(context);

  const api = new DataApi(context);
  const { projectId, playerId } = context;

  const now = Date.now();
  // UTC 기준 날짜 (한국 시간 오전 9시에 변경)
  const today = new Date(now).toISOString().slice(0, 10);

  // 동시 수정 충돌 시 최대 3회 재시도
  for (let attempt = 0; attempt < 3; attempt++) {
    const response = await api.getProtectedItems(
      projectId,
      playerId,
      ["coins", "sticks", STATE_KEY]
    );

    const items = new Map(
      response.data.results.map(item => [item.key, item])
    );

    const coinItem = items.get("coins");
    const stickItem = items.get("sticks");

    if (!coinItem || !stickItem) {
      throw new Error("Call InitWallet before submitting rewards.");
    }

    // 저장된 재화 검증
    for (const item of [coinItem, stickItem]) {
      if (
        !Number.isSafeInteger(item.value) ||
        item.value < 0 ||
        item.value > MAX_BALANCE ||
        !item.writeLock
      ) {
        throw new Error("Invalid stored wallet balance or write lock.");
      }
    }

    // 응답 생성. awardedCoins는 첫 승 보너스를 포함한 총 지급량입니다.
    const reply = (
      accepted,
      rejectionReason = "",
      awardedCoins = 0,
      awardedSticks = 0,
      firstWinBonusCoins = 0
    ) => ({
      ready: true,
      accepted,
      rejectionReason,
      settlementId,
      coins: coinItem.value,
      sticks: stickItem.value,
      awardedCoins,
      awardedSticks,
      firstWinBonusCoins
    });

    // 경기당 나뭇가지 최대치 검사
    if (
      !Number.isSafeInteger(collectedSticks) ||
      collectedSticks < 0 ||
      collectedSticks > rules.maxMatchSticks
    ) {
      return reply(false, "invalid_sticks");
    }

    if (!["win", "loss", "draw"].includes(result)) {
      return reply(false, "invalid_result");
    }

    // 요청 유효 기간 검사
    if (
      timestamp > now + 5 * 60 * 1000 ||
      timestamp + rules.retryWindowMs <= now
    ) {
      return reply(false, "expired_or_future_request");
    }

    const stateItem = items.get(STATE_KEY);

    const state = stateItem ?
      stateItem.value : {
        day: today,
        matches: 0,
        sticks: 0,
        coins: 0,
        receipts: []
      };

    // 정산 상태 검증 (firstWinDay는 기존 계정에 없을 수 있음)
    if (
      !state ||
      typeof state.day !== "string" ||
      !Array.isArray(state.receipts) ||
      ![state.matches, state.sticks, state.coins].every(
        value => Number.isSafeInteger(value) && value >= 0
      ) ||
      (stateItem && !stateItem.writeLock)
    ) {
      throw new Error("Invalid stored reward state.");
    }

    // 만료된 정산 기록 제거
    state.receipts = state.receipts.filter(
      receipt => receipt.expiresAt > now
    );

    // 중복 정산 검사
    const previous = state.receipts.find(
      receipt => receipt.id === settlementId
    );

    if (previous) {
      return reply(
        true,
        "",
        previous.coins,
        previous.sticks,
        previous.firstWinBonus ?? 0
      );
    }

    // 날짜 변경 시 일일 카운터 초기화
    if (state.day !== today) {
      state.day = today;
      state.matches = 0;
      state.sticks = 0;
      state.coins = 0;
    }

    // 하루 경기 정산 횟수 제한
    if (state.matches >= rules.dailyMatches) {
      return reply(false, "daily_match_limit");
    }

    // 나뭇가지 지급량 계산
    const awardedSticks = Math.min(
      collectedSticks,
      Math.max(0, rules.dailySticks - state.sticks)
    );

    // 경기 결과별 코인 지급
    const coinsByResult = {
      win: rules.winCoins,
      draw: rules.drawCoins,
      loss: rules.lossCoins
    };

    const matchCoins = Math.min(
      coinsByResult[result],
      Math.max(0, rules.dailyCoins - state.coins)
    );

    // 매일 첫 승리 보너스. 하루 한 번뿐이므로 dailyCoins 한도에는 포함하지 않습니다.
    const isFirstWin = result === "win" && state.firstWinDay !== today;
    const firstWinBonus = isFirstWin ? rules.firstWinBonusCoins : 0;
    const awardedCoins = matchCoins + firstWinBonus;

    // 보유 재화 최대치 검사
    if (
      coinItem.value + awardedCoins > MAX_BALANCE ||
      stickItem.value + awardedSticks > MAX_BALANCE
    ) {
      return reply(false, "wallet_overflow");
    }

    // 일일 카운터 갱신
    state.matches++;
    state.sticks += awardedSticks;
    state.coins += matchCoins;

    if (isFirstWin) {
      state.firstWinDay = today;
    }

    // 정산 기록 추가
    state.receipts.push({
      id: settlementId,
      expiresAt: now + rules.retryWindowMs,
      coins: awardedCoins,
      sticks: awardedSticks,
      firstWinBonus
    });

    const stateWrite = {
      key: STATE_KEY,
      value: state
    };

    if (stateItem) {
      stateWrite.writeLock = stateItem.writeLock;
    }

    try {
      // 재화와 정산 기록 원자적 저장
      await api.setProtectedItemBatch(
        projectId,
        playerId, {
          data: [{
              key: "coins",
              value: coinItem.value + awardedCoins,
              writeLock: coinItem.writeLock
            },
            {
              key: "sticks",
              value: stickItem.value + awardedSticks,
              writeLock: stickItem.writeLock
            },
            stateWrite
          ]
        }
      );

      const settled = reply(
        true,
        "",
        awardedCoins,
        awardedSticks,
        firstWinBonus
      );

      settled.coins += awardedCoins;
      settled.sticks += awardedSticks;

      return settled;
    } catch (error) {
      // Write Lock 충돌이면 다시 조회 후 재시도
      if (
        error.response?.status !== 409 ||
        attempt === 2
      ) {
        throw error;
      }
    }
  }
};
