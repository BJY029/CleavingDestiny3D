using Photon.Pun;
using Photon.Realtime;
using UnityEngine;
using System;
using System.Collections.Generic;
using static UnityEngine.Rendering.DebugUI;

[Serializable] //MasterClient -> client
public struct AttackResult
{
	public int turnIndex;
	public int clientNonce;
	public int attackerNum;     //요청을 보낸 Actor 번호
	public int finalDamage;     //최종 확정 데미지(숨김 상태인 경우 다른 플레이어에겐 -1)
	public float convertedBarrier; //최종 방어력 Rate
	public bool hidden;         //데미지 숨김 상태인지 여부
	public float treeHpAfter;   //UI 반영용 treeHP 결과
}


public class ItemHandlingSystem : MonoBehaviourPunCallbacks
{
	public static ItemHandlingSystem instance;
	public readonly TurnAttackState AttackState = new();
	private readonly Dictionary<int, Action<AttackCommand, bool>> commitCallbacks = new();
	private int nextAttackNonce;
	private int lastResultTurn = -1;
	private AttackCommand resolvingAttack;
	private string cachedAttackResult;

	private bool CanAttack => PhotonNetwork.InRoom
		&& PhotonPropertyHelper.GetRoomProp<GamePhaseValue>(RoomPropKeys.GamePhase) == GamePhaseValue.DAY
		&& !PhotonPropertyHelper.GetRoomProp<bool>(RoomPropKeys.IsVillageUpgradePhase)
		&& (MatchResultManager.Instance == null || !MatchResultManager.Instance._isResultResolved);

	public void SyncAttackTurn()
	{
		AttackState.Begin(PhotonPropertyHelper.GetRoomProp<int>(RoomPropKeys.TurnIndex),
			PhotonPropertyHelper.GetRoomProp<int>(RoomPropKeys.CurrentTurnActor));
	}

	public bool ReserveTimeoutAttack()
	{
		if (!PhotonNetwork.IsMasterClient || !CanAttack) return false;
		SyncAttackTurn();
		return AttackState.TryExpire();
	}

	public void CommitAttack(int baseDamage, IPlayerAction requester, bool automatic, Action<AttackCommand, bool> callback)
	{
		var cmd = new AttackCommand
		{
			attackerNum = requester.PlayerActNum,
			baseDamage = baseDamage,
			isBasicAttack = true,
			turnIndex = PhotonPropertyHelper.GetRoomProp<int>(RoomPropKeys.TurnIndex),
			clientNonce = ++nextAttackNonce,
			automatic = automatic
		};
		commitCallbacks[cmd.clientNonce] = callback;
		photonView.RPC(nameof(RPC_CommitAttack), RpcTarget.MasterClient, JsonUtility.ToJson(cmd));
	}

	[PunRPC]
	private void RPC_CommitAttack(string json, PhotonMessageInfo info)
	{
		if (!PhotonNetwork.IsMasterClient) return;
		var cmd = JsonUtility.FromJson<AttackCommand>(json);
		bool authorized = info.Sender.ActorNumber == cmd.attackerNum ||
			(info.Sender.IsMasterClient && GameManager.Instance.isSoloPlay && PlayerManager.Instance.AIPlayerObj.ContainsKey(cmd.attackerNum));
		bool accepted = false;
		double deadline = TimeManager.instance.AttackDeadline;
		if (authorized && CanAttack)
		{
			SyncAttackTurn();
			accepted = AttackState.TryCommit(cmd, PhotonNetwork.Time, deadline,
				TimeManager.instance.TurnTimerActivated);
			if (accepted) TimeManager.instance.RPC_AbortTurnTimer();
		}
		string reason = accepted ? "accepted" : !authorized ? "sender" : !CanAttack ? "phase" :
			cmd.turnIndex != AttackState.TurnIndex ? "stale-turn" : cmd.attackerNum != AttackState.Actor ? "actor" :
			AttackState.Committed ? "already-committed" : AttackState.Expired ? "expired" : "deadline-or-inactive-timer";
		Debug.Log($"[Attack] Commit turn={cmd.turnIndex} actor={cmd.attackerNum} request={cmd.clientNonce} reason={reason} received={PhotonNetwork.Time:F3} deadline={deadline:F3}");
		photonView.RPC(nameof(RPC_AttackCommitted), info.Sender, json, accepted);
	}

	[PunRPC]
	private void RPC_AttackCommitted(string json, bool accepted, PhotonMessageInfo info)
	{
		if (!info.Sender.IsMasterClient) return;
		var cmd = JsonUtility.FromJson<AttackCommand>(json);
		if (!commitCallbacks.TryGetValue(cmd.clientNonce, out var callback)) return;
		commitCallbacks.Remove(cmd.clientNonce);
		callback?.Invoke(cmd, accepted && CanAttack && cmd.turnIndex == PhotonPropertyHelper.GetRoomProp<int>(RoomPropKeys.TurnIndex));
	}

	public void RequestCommittedHit(AttackCommand command)
	{
		if (!CanAttack) return;
		photonView.RPC(nameof(RPC_RequestAttack), RpcTarget.MasterClient, JsonUtility.ToJson(command));
	}

	private void Update()
	{
		if (!PhotonNetwork.InRoom) { commitCallbacks.Clear(); return; }
		if (!PhotonNetwork.IsMasterClient || !CanAttack) return;
		SyncAttackTurn();
		if (AttackState.NeedsFallback(PhotonNetwork.Time))
		{
			Debug.LogWarning($"[Attack] Impact fallback turn={AttackState.TurnIndex} actor={AttackState.Actor}");
			ApplyCommittedAttack(AttackState.Command);
		}
	}

	public override void OnLeftRoom()
	{
		commitCallbacks.Clear();
		AttackState.Begin(-1, 0);
		lastResultTurn = -1;
		cachedAttackResult = null;
	}

	private StatusSystem _statusSystem;
	private GameEventBus _gameEventBus;
	public DamageResolver _damageResolver { get; private set; }
	public DeterministicRng _rng { get; private set; }
	//Inventory usage limits
	private Dictionary<int, List<string>> UsedTurnItem;
	private Dictionary<int, List<string>> UsedDayItem;
	private Dictionary<int, List<string>> UsedGameItem;
	public event Action ItemUsageChanged;

	private void Awake()
	{
		if (instance == null) instance = this;
		else Destroy(gameObject);

		_statusSystem = new StatusSystem();
		_gameEventBus = new GameEventBus(_statusSystem);
		_damageResolver = new DamageResolver(_gameEventBus, _statusSystem);

		UsedTurnItem = new Dictionary<int, List<string>>();
		UsedDayItem = new Dictionary<int, List<string>>();
		UsedGameItem = new Dictionary<int, List<string>>();

		//Turn 시드 값 설정 및 적용
		//Turn이 변경될 때마다 재설정 된다.
		//재현 가능한 랜덤 시스템,
		InitRandomSystem();
	}

	public void InitRandomSystem()
	{
		int seed = UnityEngine.Random.Range(int.MinValue, int.MaxValue);
		Debug.Log($"[InitRandomSystem] Generated Turn Seed: {seed}");
		_rng = new DeterministicRng(seed);
	}

	/// <summary>
	/// Manage and control items that can only be used once in a day in a list
	/// </summary>
	/// <param name="itemId"></param>
	public void AddUsedDayItem(int actorNum, string itemId)
	{
		if (!UsedDayItem.ContainsKey(actorNum))
			UsedDayItem.Add(actorNum, new List<string>());
		UsedDayItem[actorNum].Add(itemId);
		ItemUsageChanged?.Invoke();
	}

	/// <summary>
	/// When the day is reset, it is reset.
	/// </summary>
	public void ClearUsedDayItem()
	{
		foreach (var I in UsedDayItem)
		{
			I.Value.Clear();
		}
		ItemUsageChanged?.Invoke();
		if (PhotonNetwork.IsMasterClient) photonView.RPC(nameof(RPC_ClearItemUsage), RpcTarget.Others, true);
	}

	/// <summary>
	/// Manage and control items that can only be used once in a turn in a list
	/// </summary>
	/// <param name="itemId"></param>
	public void AddUsedTurnItem(int actorNum, string itemId)
	{
		if (!UsedTurnItem.ContainsKey(actorNum))
			UsedTurnItem.Add(actorNum, new List<string>());

		UsedTurnItem[actorNum].Add(itemId);
		ItemUsageChanged?.Invoke();
	}

	/// <summary>
	/// When the turn is reset, it is reset.
	/// </summary>
	public void ClearUsedTurnItem()
	{
		foreach (var I in UsedTurnItem)
		{
			I.Value.Clear();
		}
		ItemUsageChanged?.Invoke();
		if (PhotonNetwork.IsMasterClient) photonView.RPC(nameof(RPC_ClearItemUsage), RpcTarget.Others, false);
	}

	public void AddUsedGameItem(int actorNum, string itemId)
	{
		if (!UsedGameItem.ContainsKey(actorNum))
			UsedGameItem.Add(actorNum, new List<string>());
		UsedGameItem[actorNum].Add(itemId);
		ItemUsageChanged?.Invoke();
	}

	/// <summary>
	/// Check if the item is available (check turn, wave).
	/// </summary>
	/// <param name="itemId"></param>
	/// <returns></returns>
	public bool CheckItemAvaiable(int actorNum, string itemId)
	{
		return GetItemUsageBlockReason(actorNum, itemId) == null;
	}

	public string GetItemUsageBlockReason(int actorNum, string itemId)
	{
		if (UsedGameItem.TryGetValue(actorNum, out var game) && game.Contains(itemId)) return "UI_ItemUse_GameUsed";
		if (UsedDayItem.TryGetValue(actorNum, out var day) && day.Contains(itemId)) return "UI_ItemUse_DayUsed";
		if (UsedTurnItem.TryGetValue(actorNum, out var turn) && turn.Contains(itemId)) return "UI_ItemUse_TurnUsed";
		return null;
	}

	[PunRPC]
	private void RPC_RecordItemUsage(int actorNum, string itemId, PhotonMessageInfo info)
	{
		if (!info.Sender.IsMasterClient) return;
		var item = ItemDB.Instance.Get(itemId);
		if (item == null) return;
		if (item.oncePerTurn) AddUsedTurnItem(actorNum, itemId);
		if (item.oncePerDay) AddUsedDayItem(actorNum, itemId);
		if (item.oncePerGame) AddUsedGameItem(actorNum, itemId);
	}

	[PunRPC]
	private void RPC_ClearItemUsage(bool day, PhotonMessageInfo info)
	{
		if (!info.Sender.IsMasterClient || PhotonNetwork.IsMasterClient) return;
		if (day) ClearUsedDayItem();
		else ClearUsedTurnItem();
	}

	public int HasLockPick(int actorNum)
	{
		var ctx = new EffectContext(_rng, Debug.Log);

		int lockPickCnt = ctx.GetPlayerLockPickCount(actorNum);
		return lockPickCnt;
	}

	public void UseLockPick(int actorNum)
	{
		photonView.RPC(nameof(RPC_UseLockPick), RpcTarget.MasterClient, actorNum);
	}

	public bool HasActiveStatus(int actorNum, string statusId)
	{
		foreach (var st in _statusSystem.ALL)
		{
			if (st.ownerActorNum == actorNum && st.remainingTurns > 0 && st.spec.statusId == statusId)
				return true;
		}
		return false;
	}

	public bool HasDebuff(int actNum)
	{
		foreach (var st in _statusSystem.ALL)
		{
			if (st.ownerActorNum != actNum) continue;

			if ((st.spec.tags & TagMask.Negative) != 0)
			{
				return true;
			}
		}

		return false;
	}

	[PunRPC]
	public void RPC_UseLockPick(int actorNum)
	{
		if (!PhotonNetwork.IsMasterClient) return;
		var ctx = new EffectContext(_rng, Debug.Log);

		ctx.RemovePlayerLockPickCount(actorNum);
	}


	//플레이어가 사용한 아이템을 StatusInstance 객체로 객체화 후, 해당 플레이어의 _statuisSystem 리스트에 삽입한다.
	//후에 턴 변화가 발생할 때, 플레이어의 stasusSystem 내의 아이템들이 적절한 타이밍에 실행된다.
	public void AddItemStatusInstance(int actorNum, ItemSO item, int itemUID)
	{
		//MasterClient만 처리한다.
		if (!PhotonNetwork.IsMasterClient) return;

		if (item.oncePerTurn) AddUsedTurnItem(actorNum, item.itemId);
		if (item.oncePerDay) AddUsedDayItem(actorNum, item.itemId);
		if (item.oncePerGame) AddUsedGameItem(actorNum, item.itemId);
		if (item.oncePerTurn || item.oncePerDay || item.oncePerGame)
			photonView.RPC(nameof(RPC_RecordItemUsage), RpcTarget.Others, actorNum, item.itemId);

		//If Sacrifice Item
		if (item.itemId == "2002")
		{
			if (!GameHelper.IsCurrentTurnAI())
			{
				ItemSelectionController.instance.SetItemSelectionActive(actorNum, itemUID);
			}
		}
		//If Lockpick Item
		if (item.itemId == "4000")
		{
			var ctx = new EffectContext(_rng, Debug.Log);
			ctx.AddPlayerLockPickCount(actorNum);
			ctx.Log?.Invoke($"[ItemLockPick] Player{actorNum}'s LockPick added");
			return;
		}
		if (item.itemId == "4001")
		{
			PhotonPropertyHelper.SetRoomProp(ItemPropKeys.REINFORCED_LOCK(actorNum), true);
			Debug.Log($"[ItemReinforcedLock] Player{actorNum}'s Reinforced Lock activated");
			return;
		}
		//If Smoke Item
		if (item.itemId == "4002")
		{
			photonView.RPC(nameof(RPC_SetTreeHPHidden), RpcTarget.All, true);

			//AddStatus에 정의된 해당 아이템 정보를 가져온다.
			StatusSpec ss = item.effects[0].statusSpce;

			//남은 턴 수를 durationType을 기반으로 초기화하고
			int remainTurns = getRemainTurns(ss);

			var gbst = setAndGetStatusInstance(ss, actorNum, actorNum, remainTurns);

			_statusSystem.Add(gbst);

			Master_UpdateItemStatusUI(item, gbst);
			//디버깅
			Debug.Log($"[Item] AddStatus {ss.statusId} to {actorNum}");


			return;
		}
		if (item.itemId == "4006")
		{
			Player requestPlayer = null;
			Player targetPlayer = null;
			Player[] playerNums = PhotonNetwork.PlayerList;
			//다른 플레이어 찾기
			foreach (Player player in playerNums)
			{
				if (player.ActorNumber != actorNum)
					targetPlayer = player;
				else requestPlayer = player;
			}


			//임시, 1cost 도박 진행
			if (targetPlayer != null)
				BettingSystemController.instance.Master_StartBettingGame(requestPlayer.ActorNumber, targetPlayer.ActorNumber);
		}

		//아이템 적용 대상을 기준으로 분기하여 처리한다.
		switch (item.target)
		{
			//아이템 적용 대상이 자기 자신인 경우
			case ItemTarget.Self:
			case ItemTarget.SelfVillage:
			case ItemTarget.Tree:
				//해당 아이템에 부착된 효과들을 돌면서
				foreach (EffectSpec es in item.effects)
				{
					//AddStatus 외의 다른 아이템 효과로 정의된 아이템일 경우
					if (es.effectType != ItemEffect.AddStatus)
					{
						ItemProcessImm(actorNum, es);

						continue;
					}

					//AddStatus에 정의된 해당 아이템 정보를 가져온다.
					//이는 추후에 다른 아이템을 처리하기 위해 별개의 코드를 넣어야 할 듯 하다.
					StatusSpec ss = es.statusSpce;

					//남은 턴 수를 durationType을 기반으로 초기화하고
					int remainTurns = getRemainTurns(ss);

					//StatusIntance를 생성한 다음
					var st = setAndGetStatusInstance(ss, actorNum, actorNum, remainTurns);

					//플레이어의 상태 관리 시스템 리스트에 삽입
					_statusSystem.Add(st);

					Master_UpdateItemStatusUI(item, st);

					//디버깅
					Debug.Log($"[Item] AddStatus {ss.statusId} to {actorNum}");
				}
				break;

			//아이템 적용 대상이 다른 플레이어인 경우
			case ItemTarget.Opponent:
			case ItemTarget.OpponentVillage:
			case ItemTarget.OpponentTree:
				foreach (EffectSpec es in item.effects)
				{
					Player[] playerNums = PhotonNetwork.PlayerList;
					//AddStatus 외의 다른 아이템 효과로 정의된 아이템일 경우
					if (es.effectType != ItemEffect.AddStatus)
					{
						// if (GameManager.Instance.isSoloPlay)
						// {
						// 	foreach (int num in PlayerManager.Instance.AIPlayerObj.Keys)
						// 	{
						// 		ItemProcessImm(num, es);
						// 	}
						// }
						// else
						// {
						// 	//나를 제외한 다른 모든 플레이어에게 해당 즉시 적용 아이템 효과를 적용한다.
						// 	foreach (Player player in playerNums)
						// 	{
						// 		if (player.ActorNumber != actorNum)
						// 			ItemProcessImm(player.ActorNumber, es);
						// 	}
						// }
						// continue;
						List<int> targetActors = GetOpponentActors(actorNum);

						foreach (int targetActor in targetActors)
						{
							ItemProcessImm(targetActor, es);
							Debug.Log($"[Opponent Imm Item] caster={actorNum}, target={targetActor}, effect={es.effectType}");
						}

						continue;
					}

					//AddStatus에 정의된 해당 아이템 정보를 가져온다.
					StatusSpec ss = es.statusSpce;

					//남은 턴 수를 durationType을 기반으로 초기화하고
					int remainTurns = getRemainTurns(ss);

					// //다른 플레이어어정보로 초기화하여 해당 아이템 효과를 삽입한다.
					// if (GameManager.Instance.isSoloPlay)
					// {
					// 	foreach (int aiActorNum in PlayerManager.Instance.AIPlayerObj.Keys)
					// 	{
					// 		if (aiActorNum == actorNum) continue;

					// 		var opst = setAndGetStatusInstance(ss, aiActorNum, actorNum, remainTurns);

					// 		_statusSystem.Add(opst);

					// 		Master_UpdateItemStatusUI(item, opst);

					// 		Debug.Log($"[Item] AddStatus {ss.statusId} to AI {aiActorNum}");
					// 	}
					// }
					// else
					// {
					// 	foreach (Player player in playerNums)
					// 	{
					// 		if (player.ActorNumber != actorNum)
					// 		{
					// 			var opst = setAndGetStatusInstance(ss, player.ActorNumber, actorNum, remainTurns);

					// 			_statusSystem.Add(opst);

					// 			Master_UpdateItemStatusUI(item, opst);

					// 			Debug.Log($"[Item] AddStatus {ss.statusId} to {player.ActorNumber}");
					// 		}
					// 	}
					// }
					List<int> statusTargets = GetOpponentActors(actorNum);

					foreach (int targetActor in statusTargets)
					{
						var opst = setAndGetStatusInstance(ss, targetActor, actorNum, remainTurns);

						_statusSystem.Add(opst);

						Master_UpdateItemStatusUI(item, opst);

						Debug.Log(
							$"[Opponent AddStatus] caster={actorNum}, " +
							$"target={targetActor}, status={ss.statusId}, tags={ss.tags}"
						);
					}

				}
				break;


			//아이템 적용 대상이 전체인 경우
			case ItemTarget.Global:
				foreach (EffectSpec es in item.effects)
				{
					Player[] playerNums = PhotonNetwork.PlayerList;
					//AddStatus 외의 다른 아이템 효과로 정의된 아이템일 경우
					if (es.effectType != ItemEffect.AddStatus)
					{
						if (GameManager.Instance.isSoloPlay)
						{
							foreach (int num in PlayerManager.Instance.AIPlayerObj.Keys)
							{
								ItemProcessImm(num, es);
							}
						}
						else
						{
							//모두에게 즉시 적용
							foreach (Player player in playerNums)
							{
								ItemProcessImm(player.ActorNumber, es);
							}
						}
						continue;
					}

					//AddStatus에 정의된 해당 아이템 정보를 가져온다.
					StatusSpec ss = es.statusSpce;

					//남은 턴 수를 durationType을 기반으로 초기화하고
					int remainTurns = getRemainTurns(ss);

					//각 플레이어 정보로 초기화하여 아이템효과를 삽입한다.
					if (GameManager.Instance.isSoloPlay)
					{
						foreach (Player player in playerNums)
						{
							var gbst = setAndGetStatusInstance(ss, player.ActorNumber, actorNum, remainTurns);

							_statusSystem.Add(gbst);
							Master_UpdateItemStatusUI(item, gbst);

							Debug.Log($"[Item] AddStatus {ss.statusId} to Player {player.ActorNumber}");
						}

						foreach (int aiActorNum in PlayerManager.Instance.AIPlayerObj.Keys)
						{
							var gbst = setAndGetStatusInstance(ss, aiActorNum, actorNum, remainTurns);

							_statusSystem.Add(gbst);
							Master_UpdateItemStatusUI(item, gbst);

							Debug.Log($"[Item] AddStatus {ss.statusId} to AI {aiActorNum}");
						}
					}
					else
					{
						foreach (Player player in playerNums)
						{
							var gbst = setAndGetStatusInstance(ss, player.ActorNumber, actorNum, remainTurns);

							_statusSystem.Add(gbst);
							Master_UpdateItemStatusUI(item, gbst);

							Debug.Log($"[Item] AddStatus {ss.statusId} to {player.ActorNumber}");
						}
					}
				}
				break;
		}
	}

	private void Master_UpdateItemStatusUI(ItemSO item, StatusInstance st)
	{
		StatusSyncHub.instance.Master_BroadcastAdd(new ItemStatusInfo
		{
			itemId = item.itemId,
			statusId = st.spec.statusId,
			ownerActNum = st.ownerActorNum,
			sourceActNum = st.sourceActorNum,
			remainingTurns = st.remainingTurns,
			isHiddenToEnemy = (st.spec.tags & TagMask.Hidden) != 0,
			type = item.type,
			activateTrigger = st.spec.triggers,
			stackCount = 1
		});
	}

	//희생 아이템 최종 처리 프로세스
	public void ProcessSacrificeItem(int ActNum, int UID)
	{
		photonView.RPC(nameof(RPC_ProcessSacrificeItem), RpcTarget.MasterClient, ActNum, UID);
	}

	[PunRPC]
	public void RPC_ProcessSacrificeItem(int ActNum, int UID)
	{
		if (!PhotonNetwork.IsMasterClient) return;

		Debug.Log("Item Sacrifice Process Activated");
		//플레이어 번호 기준으로 인벤토리 정보 가져오기
		int capacity = PhotonPropertyHelper.GetRoomProp<int>(ItemPropKeys.INV_CAPACITY(ActNum));
		string invStr = PhotonPropertyHelper.GetRoomProp<string>(ItemPropKeys.INV(ActNum));

		//인벤토리 슬롯 가져오기
		var invSlots = ItemInfoSerializer.Decode(invStr, capacity);
		if (invSlots == null) return;

		//UID를 기반으로 아이템 정보 가져오기
		ItemSO selectedItem = null;
		for (int i = 0; i < invSlots.Length; i++)
		{
			if (invSlots[i].itemID == null) continue;
			if (UID == invSlots[i].uniqueId)
			{
				selectedItem = ItemDB.Instance.Get(invSlots[i].itemID);
				break;
			}
		}

		if (selectedItem == null) return;

		Debug.Log($"Selected Item ID = {selectedItem.itemId}");

		//Rate 값 가져오기
		float reduceRate = 1f;
		switch (selectedItem.itemClass)
		{
			case ItemClass.Common:
				reduceRate -= PhotonPropertyHelper.GetRoomProp<float>(ItemPropKeys.COMMON_RATE(ActNum));
				break;
			case ItemClass.Hero:
				reduceRate -= PhotonPropertyHelper.GetRoomProp<float>(ItemPropKeys.HERO_RATE(ActNum));
				break;
			case ItemClass.Rare:
				reduceRate -= PhotonPropertyHelper.GetRoomProp<float>(ItemPropKeys.RARE_RATE(ActNum));
				break;
			case ItemClass.Legendary:
				reduceRate -= PhotonPropertyHelper.GetRoomProp<float>(ItemPropKeys.LEGENDARY_RATE(ActNum));
				break;
		}

		//Rate 값 계산 및 반영
		float currentRate = PhotonPropertyHelper.GetPlayerProp<float>(ActNum, PlayerPropKeys.TreeAtkMulti);
		PhotonPropertyHelper.SetPlayerProp(ActNum, PlayerPropKeys.TreeAtkMulti, currentRate * reduceRate);
		Debug.Log($"Player{ActNum}'s Village Attack Mult Rate : {currentRate * reduceRate}");

		//해당 아이템 삭제
		InventoryAuthority.Instance.DeleteItemByUID(ActNum, UID);
		photonView.RPC(nameof(RPC_Play2DSFX), RpcTarget.All, "Sacrifice");
	}

	private int getRemainTurns(StatusSpec ss)
	{
		int remainTurns = 9999;
		switch (ss.durationType)
		{
			//이번 턴에만 사용되는 아이템인 경우
			case DurationType.ThisTurn:
				remainTurns = 1;
				break;
			//다음 턴까지 사용되는 아이템일 경우
			case DurationType.NextTurn:
				remainTurns = 2;
				break;
			//N번의 Turn 동안 활성화되는 아이템일 경우
			case DurationType.Turns:
				remainTurns = ss.durationTurns;
				break;
			//이번 일자 동안 활성화 되는 아이템일 경우
			case DurationType.UntilWaveEnd:
				//현재 wave 값
				int currentWave = PhotonPropertyHelper.GetRoomProp<int>(RoomPropKeys.CurrentWave);
				//최대 wave 값
				int MaxWaveCnt = PhotonPropertyHelper.GetRoomProp<int>(RoomPropKeys.MaxWaveCnt);
				//플레이어 수(Turn 수)
				int PlayerCnt = PhotonNetwork.PlayerList.Length;
				//현재 턴 인덱스
				int currentTurnIdx = PhotonPropertyHelper.GetRoomProp<int>(RoomPropKeys.CurrentTurn);
				//남은 턴 계산
				//ex) 2번째 wave의 첫번째 턴인 경우 
				//remainTurns = (3 - 1 - 1) * 2 + (2 - 0) = 4
				remainTurns = (MaxWaveCnt - currentWave - 1) * PlayerCnt + (PlayerCnt - currentTurnIdx);
				break;
		}
		return remainTurns;
	}


	//StatusInstance를 생성하고 반환하는 함수
	private StatusInstance setAndGetStatusInstance(StatusSpec ss, int ownerAct, int sourceAct, int remainTurns)
	{
		var st = new StatusInstance
		{
			spec = ss,
			ownerActorNum = ownerAct,
			sourceActorNum = sourceAct,
			remainingTurns = remainTurns
		};
		return st;
	}

	public void OnTurnStart()
	{
		if (!PhotonNetwork.IsMasterClient) return;

		var ctx = new EffectContext(_rng, Debug.Log);
		int turnActor = PhotonPropertyHelper.GetRoomProp<int>(RoomPropKeys.CurrentTurnActor);
		_damageResolver.ResolveWhenStartTurn(ctx, turnActor);
		ClearUsedTurnItem();
	}

	public void OnWaveEnd()
	{
		if (!PhotonNetwork.IsMasterClient) return;
		//아이템 사용 길이가 '하루'에 속하는 아이템을 statusSystem에서 삭제하는 함수 실행
		_statusSystem.RemoveAllByDuration(DurationType.UntilWaveEnd);
		photonView.RPC(nameof(RPC_SetTreeHPHidden), RpcTarget.All, false);
		ItemVFXController.Instance?.StopBonFireVFX();
		ClearUsedDayItem();
	}

	[PunRPC]
	private void RPC_SetTreeHPHidden(bool hidden)
	{
		TreeCanvasController.Instance?.SetTreeHPHidden(hidden);
	}

	public void OnVillageStart()
	{
		if (!PhotonNetwork.IsMasterClient) return;
		var ctx = new EffectContext(_rng, Debug.Log);
		_damageResolver.ResolveWhenVillageStart(ctx);
		_statusSystem.RemoveRemainingTurns_Zero();
	}

	public void InitDay()
	{
		if (!PhotonNetwork.IsMasterClient) return;
		_statusSystem.RemoveRemainingTurns_Zero();
		ClearUsedDayItem();
		ClearUsedTurnItem();
	}

#if UNITY_EDITOR
	public System.Collections.Generic.IEnumerable<StatusInstance> GetQAStatuses() => _statusSystem?.ALL;
#endif

	public float GetCurrentDamageMultiplier(int actorNum, bool isBasicAttack = true)
	{
		var ctx = new EffectContext(_rng, Debug.Log);

		var dmg = new DamagePacket
		{
			attackerNum = actorNum,
			isBasicAttack = isBasicAttack,
			baseDamage = 0,
			multiplier = 1f,
			overrideDamage = -1,
			convertRateOverride = -1f
		};

		return _damageResolver.PreviewAttackMultiplier(dmg, ctx);
	}

	// public void OnTreeDamage()
	// {
	// 	if (!PhotonNetwork.IsMasterClient) return;
	// 	var ctx = new EffectContext(_rng, Debug.Log);
	// 	_damageResolver.ResolveWhenVillageStart(ctx);
	// }

	//사용 즉시 적용 될 아이템들을 확인하고 해당 아이템을 적용하는 함수
	public void CheckAndActivateImmItem()
	{
		if (!PhotonNetwork.IsMasterClient) return;

	}

	//턴 전환 시 호출될 함수
	public void RequestHit(int baseDamage, bool isBasicAttack, IPlayerAction requester)
	{
		// Compatibility entry point: all production strikes commit before animation.
		CommitAttack(baseDamage, requester, false, (cmd, accepted) => { if (accepted) RequestCommittedHit(cmd); });
	}

	//MasterClient에서 처리 수행
	[PunRPC]
	private void RPC_RequestAttack(string json, PhotonMessageInfo info)
	{
		//검증
		if (!PhotonNetwork.IsMasterClient) return;
		//Debug.Log("역직렬화 수행");
		//역직렬화
		var cmd = JsonUtility.FromJson<AttackCommand>(json);

		if (info.Sender.ActorNumber != cmd.attackerNum &&
			!(info.Sender.IsMasterClient && GameManager.Instance.isSoloPlay && PlayerManager.Instance.AIPlayerObj.ContainsKey(cmd.attackerNum))) return;
		if (CanAttack && AttackState.Applied && AttackState.Matches(cmd) && cachedAttackResult != null)
		{
			photonView.RPC(nameof(RPC_OnAttackResult), info.Sender, cmd.attackerNum, cachedAttackResult);
			return;
		}
		ApplyCommittedAttack(cmd);
	}

	private void ApplyCommittedAttack(AttackCommand cmd)
	{
		if (!CanAttack || !IsMyTurnCheckInMaster(cmd.attackerNum)) return;
		SyncAttackTurn();
		if (!AttackState.TryApply(cmd)) return;
		cmd = AttackState.Command; // The impact cannot change the damage accepted at commit.
		resolvingAttack = cmd;
		Debug.Log($"[Attack] Apply turn={cmd.turnIndex} actor={cmd.attackerNum} request={cmd.clientNonce}");

		//컨텍스트 생성
		var ctx = new EffectContext(_rng, Debug.Log);

		//데미지 객체 생성
		var dmg = new DamagePacket
		{
			attackerNum = cmd.attackerNum,
			isBasicAttack = cmd.isBasicAttack,
			baseDamage = cmd.baseDamage,
			hidden = PhotonPropertyHelper.GetRoomProp<bool>(ItemPropKeys.HIDEDMG(cmd.attackerNum))
		};

		//최종 데미지 계산(아이템도 함께 반영하여 계산)
		_damageResolver.Resolve(dmg, ctx);

		NotifyAttackActionForNewDrugMission(cmd.attackerNum, cmd.isBasicAttack);


		//각 아이템의 남은 턴 수 계산, 남은 턴수가 모두 지나면 해당 아이템을 _statusSystem 리스트에서 삭제한다.
		_statusSystem.TickTurnEnd(cmd.attackerNum);


		//나무 데미지 업데이트
		float hp = PhotonPropertyHelper.GetRoomProp<float>(RoomPropKeys.TreeHP);
		hp -= dmg.finalDamage;
		PhotonPropertyHelper.SetRoomProp(RoomPropKeys.TreeHP, hp);

		// 누적 데미지 저장
		int cumulativeDamage = PhotonPropertyHelper.GetPlayerProp<int>(cmd.attackerNum, PlayerPropKeys.CumulativeDamage, 0);
		cumulativeDamage += dmg.finalDamage;
		PhotonPropertyHelper.SetPlayerProp(cmd.attackerNum, PlayerPropKeys.CumulativeDamage, cumulativeDamage);

		NotifyTreeDamagedForNewDrugMission(cmd.attackerNum, dmg.finalDamage, hp);

		NotifyDefenseChangedForNewDrugMission(cmd.attackerNum, dmg.convertedToBarrier);

		photonView.RPC(nameof(RPC_LogHit), RpcTarget.All,
			cmd.attackerNum, (float)dmg.finalDamage, dmg.hidden);

		//계산된 결과를 각 클라이언트에게 브로드캐스트하는 함수 호출
		BroadcastHitResult(cmd.attackerNum, dmg.finalDamage, dmg.convertedToBarrier, dmg.hidden, hp);

		//TODO: 게임 종료 검증
		if (MatchResultManager.Instance.TryResolveResultByTreeHP())
		{
			Debug.Log("Match End By Tree HP 0");
			return;
		}
	}

	//마스터 클라이언트가 계산 결과를 각 클라이언트에게 브로드캐스트 하는 함수
	private void BroadcastHitResult(int attackNum, int finalDmg, float finalBarrierConverted, bool hidden, float treeHPAfter)
	{
		Debug.Log("Broadcast in");
		Debug.Log("Final Damage : " + finalDmg);

		//플레이어 배열 가져오기
		Player[] playerNums = PhotonNetwork.PlayerList;

		//공격자와 그 외 플레이어 구분
		Player attacker = null;
		List<Player> opposites = new List<Player>();

		foreach (Player player in playerNums)
		{
			if (player.ActorNumber == attackNum)
			{
				attacker = player;
			}
			else
			{
				opposites.Add(player);
			}
		}

		//예외 처리
		if (attacker == null)
		{
			//해당 플레이어가 AI 플레이어인지 확인
			//AI이면 그냥 null 처리
			if (!PlayerManager.Instance.AIPlayerObj.ContainsKey(attackNum))
			{
				Debug.LogError("No Attacker Player Info");
				return;
			}
		}


		//공격자(요청자)에게 전달할 json 객체
		var fullInfo = new AttackResult
		{
			attackerNum = attackNum,
			turnIndex = resolvingAttack.turnIndex,
			clientNonce = resolvingAttack.clientNonce,
			finalDamage = finalDmg,
			convertedBarrier = finalBarrierConverted,
			hidden = hidden,
			treeHpAfter = treeHPAfter,
		};

		//그외 플레이어들에게 전달할 json 객체
		var maskedInfo = new AttackResult
		{
			attackerNum = attackNum,
			turnIndex = resolvingAttack.turnIndex,
			clientNonce = resolvingAttack.clientNonce,
			//hidden 여부에 따라서 데미지 정보 공개 혹은 비공개
			finalDamage = hidden ? -1 : finalDmg,
			convertedBarrier = hidden ? -1f : finalBarrierConverted,
			hidden = hidden,
			treeHpAfter = treeHPAfter,
		};

		//직렬화
		string fullInfoJson = JsonUtility.ToJson(fullInfo);
		cachedAttackResult = fullInfoJson;
		string maskedInfoJson = JsonUtility.ToJson(maskedInfo);


		//현재 턴이 AI인 경우
		if (GameHelper.IsCurrentTurnAI())
		{
			Debug.Log("AI_OnAttackResult : " + attackNum);
			//AI에게 공격 결과 전송
			AI_OnAttackResult(attackNum, fullInfoJson);
			//만약 AI의 상대방(즉, MasterClient)에게 관련 정보를 전달하려면, 추가함수를 구성하도록 설정
		}
		else
		{
			Debug.Log("MOT AI_OnAttackResult");
			//각 요청자와 그외 플레이어들에게 RPC로 결과 전송
			photonView.RPC(nameof(RPC_OnAttackResult), attacker, attacker.ActorNumber, fullInfoJson);
			if (GameManager.Instance.isSoloPlay)    //현재 싱글 플레이하는 중이면
			{
				foreach (var kvp in PlayerManager.Instance.Players)
				{
					//ai 플레이어 찾고
					int actNum = kvp.Value.actorNumber;
					Player p = PhotonNetwork.CurrentRoom.GetPlayer(actNum);

					if (p == null)  //p == ai 플레이어
					{
						//해당 플레이어의 준비 여부 임의로 설정
						PhotonPropertyHelper.SetPlayerProp(actNum, PlayerPropKeys.PDamageProcessCompleted, true);
						// Human client acknowledgment completes the solo turn.
					}
				}
			}
			else
			{
				foreach (Player player in opposites)
				{
					photonView.RPC(nameof(RPC_OnAttackResult), player, attacker.ActorNumber, maskedInfoJson);
				}
			}
		}
	}

	[PunRPC]
	private void RPC_OnAttackResult(int attackerNum, string json, PhotonMessageInfo info)
	{
		if (!info.Sender.IsMasterClient) return;
		var res = JsonUtility.FromJson<AttackResult>(json);
		if (res.turnIndex <= lastResultTurn)
		{
			if (res.turnIndex == lastResultTurn) TurnManager.Instance.PlayerDamageChecker(attackerNum, res.turnIndex, res.clientNonce);
			return;
		}
		lastResultTurn = res.turnIndex;
		bool isLocalAttacker = res.attackerNum == PhotonNetwork.LocalPlayer.ActorNumber;
		if (isLocalAttacker && !res.hidden && res.convertedBarrier > 0f)
			BattleLogController.AddHitBarrierLog(res.convertedBarrier);

		//UI 처리
		if (res.hidden && res.finalDamage < 0)
		{
			//데미지를 가리는 UI 처리 수행
			DamageTextManager.instance?.ShowHiddenDamage();
			PhotonPropertyHelper.SetRoomProp(ItemPropKeys.HIDEDMG(attackerNum), false);
		}
		else
		{
			//기본 처리(데미지 공개)
			DamageTextManager.instance?.ShowResolveDamage(res.finalDamage, isLocalAttacker);
		}

		if (isLocalAttacker)
		{
			float currentTotalDamage = PhotonPropertyHelper.GetPlayerProp<float>(PhotonNetwork.LocalPlayer.ActorNumber, PlayerPropKeys.TotalDamage);
			float currentBarrier = PhotonPropertyHelper.GetPlayerProp<float>(PhotonNetwork.LocalPlayer.ActorNumber, PlayerPropKeys.VillageBarrier);

			//데미지 합계 계산
			currentTotalDamage += res.finalDamage;
			//Barrier 값 계산
			currentBarrier = currentBarrier + res.convertedBarrier;
			//변경된 스탯 값 프로퍼티에 업데이트
			PhotonPropertyHelper.SetPlayerProp(PhotonNetwork.LocalPlayer.ActorNumber, PlayerPropKeys.TotalDamage, currentTotalDamage);
			Debug.Log($"Player{PhotonNetwork.LocalPlayer.ActorNumber}s TotalDamage : {currentTotalDamage}");
			PhotonPropertyHelper.SetPlayerProp(PhotonNetwork.LocalPlayer.ActorNumber, PlayerPropKeys.VillageBarrier, currentBarrier);
			Debug.Log($"Player{PhotonNetwork.LocalPlayer.ActorNumber}s Barrier : {currentBarrier}");
		}
		PhotonPropertyHelper.SetPlayerProp(PhotonNetwork.LocalPlayer.ActorNumber, PlayerPropKeys.PDamageProcessCompleted, true);
		TurnManager.Instance.PlayerDamageChecker(attackerNum, res.turnIndex, res.clientNonce);
	}

	private void AI_OnAttackResult(int attackerNum, string json)
	{
		var res = JsonUtility.FromJson<AttackResult>(json);
		if (res.turnIndex <= lastResultTurn) return;
		lastResultTurn = res.turnIndex;

		if (res.hidden)
		{
			DamageTextManager.instance?.ShowHiddenDamage();
			PhotonPropertyHelper.SetRoomProp(ItemPropKeys.HIDEDMG(attackerNum), false);
		}
		else
		{
			DamageTextManager.instance?.ShowResolveDamage(res.finalDamage, false);
		}

		float currentTotalDamage = PhotonPropertyHelper.GetPlayerProp<float>(attackerNum, PlayerPropKeys.TotalDamage);
		float currentBarrier = PhotonPropertyHelper.GetPlayerProp<float>(attackerNum, PlayerPropKeys.VillageBarrier);

		//데미지 합계 계산
		currentTotalDamage += res.finalDamage;
		//Barrier 값 계산
		currentBarrier = currentBarrier + res.convertedBarrier;
		//변경된 스탯 값 프로퍼티에 업데이트
		PhotonPropertyHelper.SetPlayerProp(attackerNum, PlayerPropKeys.TotalDamage, currentTotalDamage);
		Debug.Log($"Player{attackerNum}s TotalDamage : {currentTotalDamage}");
		PhotonPropertyHelper.SetPlayerProp(attackerNum, PlayerPropKeys.VillageBarrier, currentBarrier);
		Debug.Log($"Player{attackerNum}s Barrier : {currentBarrier}");

		//AI 플레이어와 다른 플레이어(즉 마스트 클라)의 준비 여부 설정
		PhotonPropertyHelper.SetPlayerProp(attackerNum, PlayerPropKeys.PDamageProcessCompleted, true);
		PhotonPropertyHelper.SetPlayerProp(PhotonNetwork.LocalPlayer.ActorNumber, PlayerPropKeys.PDamageProcessCompleted, true);
		TurnManager.Instance.PlayerDamageChecker(attackerNum, res.turnIndex, res.clientNonce);
	}

	[PunRPC]
	private void RPC_LogHit(int attackerNum, float damage, bool hidden)
	{
		string attackerName = GetPlayerName(attackerNum);
		if (hidden)
			BattleLogController.AddLog(BattleLogType.Hit, attackerName, "?");
		else
			BattleLogController.AddHitLog(attackerName, damage);
	}

	private static string GetPlayerName(int actorNum)
	{
		if (PlayerManager.Instance != null &&
			PlayerManager.Instance.Players.TryGetValue(actorNum, out RuntimePlayerInfo playerInfo))
			return playerInfo.playerName;

		Player player = PhotonNetwork.CurrentRoom?.GetPlayer(actorNum);
		return player == null || string.IsNullOrEmpty(player.NickName) ? $"Player_{actorNum}" : player.NickName;
	}

	//즉시 적용되는 아이템 실행 함수
	private void ItemProcessImm(int actorNum, EffectSpec es)
	{
		if (!PhotonNetwork.IsMasterClient) return;
		//EffectContext 발행
		var ctx = new EffectContext(_rng, Debug.Log);

		//ItemEffect 타입 기준 구분
		switch (es.effectType)
		{
			//나무 체력에 추가 HP를 +/- 하는 아이템이라면
			case ItemEffect.DeltaTreeUp:
				float val = es.floatValue1;
				if (Mathf.Approximately(val, 0f))
				{
					ctx.Log?.Invoke("Item Heal Value null Exception");
					return;
				}
				val += ctx.GetTreeHP();
				ctx.SetTreeHP(val);

				ctx.Log?.Invoke($"[ItemProcessImm] TreeHP Changed to {val}");
				break;
			//마을 체력에 추가 HP를 +/- 하는 아이템이라면
			case ItemEffect.DeltaVillageHp:
				float delta = es.floatValue1;
				if (Mathf.Approximately(delta, 0f))
				{
					ctx.Log?.Invoke("Item Village Heal Value null Exception");
					return;
				}
				float cur = ctx.GetPlayerVillageHP(actorNum);
				//아래 코드는 해당 아이템을 사용하면 게임을 바로 지게 되는 요인을 막기 위한 플레이어를 위한 장치
				//도입 여부는 아직 모름
				//if (delta < 0f && cur + delta <= 0f)
				//{
				//	ctx.Log?.Invoke("[ItemProcessImm] Not enough VillageHP for donation");
				//	return;
				//}
				float next = delta + cur;
				ctx.SetPlayerVIllageHP(actorNum, next);

				ctx.Log?.Invoke($"[ItemProcessImm] VillageHP Changed to {next}");
				break;
			//마을 쉴드량에 추가 쉴드를 +/- 하는 아이템이라면
			case ItemEffect.DeltaVillageShield:
				float shield = es.floatValue1;
				if (Mathf.Approximately(shield, 0f))
				{
					ctx.Log?.Invoke("Item Shield Value null Exception");
					return;
				}
				float beforeShield = ctx.GetPlayerVillageShield(actorNum);
				float afterShield = beforeShield + shield;

				ctx.SetPlayerVIllageShield(actorNum, afterShield);

				NotifyDefenseChangedForNewDrugMission(actorNum, shield);

				ctx.Log?.Invoke($"[ItemProcessImm] Player{actorNum}'s VillageShield Changed to {shield}");
				break;
			//마을 쉴드량에 특정 값(비율)을 곱하는 아이템이라면
			case ItemEffect.MultVillageShield:
				float mult = es.floatValue1;
				if (Mathf.Approximately(mult, 0f))
				{
					ctx.Log?.Invoke("Item Shield Value null Exception");
					return;
				}
				float beforeShield_m = ctx.GetPlayerVillageShield(actorNum);
				float afterShield_m = beforeShield_m * mult;
				float deltaShield_m = afterShield_m - beforeShield_m;

				ctx.SetPlayerVIllageShield(actorNum, afterShield_m);

				NotifyDefenseChangedForNewDrugMission(actorNum, deltaShield_m);

				ctx.Log?.Invoke($"[ItemProcessImm] Player{actorNum}'s VillageShield Changed to {afterShield_m}");
				break;
			//플레이어 기력에 추가 기력을 +/- 하는 아이템이라면
			case ItemEffect.DeltaPlayerEng:
				int eng = es.intValue1;
				if (eng == 0)
				{
					ctx.Log?.Invoke("Item Charge Value null Exception");
					return;
				}
				int beforeEng = ctx.GetPlayerEng(actorNum);
				int afterEng = Mathf.Min(beforeEng + eng, ctx.GetPlayerMaxEng(actorNum));
				int deltaEng = afterEng - beforeEng;
				//eng += ctx.GetPlayerEng(actorNum);

				ctx.SetPlayerEng(actorNum, afterEng);

				if (deltaEng < 0)
				{
					int spentAmount = Mathf.Abs(deltaEng);

					NotifyStaminaSpentForNewDrugMission(actorNum, spentAmount);
				}

				ctx.Log?.Invoke($"[ItemProcessImm] Player{actorNum}'s Energy Changed to {afterEng}");
				break;

			case ItemEffect.TransferOpponentShieldPct:
				int targetActNum = getRandomActNum_ExceptMe(actorNum);
				if (targetActNum == -1)
				{
					Debug.LogError("There is only me in this Game...");
					return;
				}
				float VillageShieldPct = es.floatValue1;

				float targetShieldValue = ctx.GetPlayerVillageShield(targetActNum);
				float myShieldValue = ctx.GetPlayerVillageShield(actorNum);
				float deltaValue = targetShieldValue * VillageShieldPct;

				ctx.SetPlayerVIllageShield(actorNum, myShieldValue + deltaValue);
				ctx.SetPlayerVIllageShield(targetActNum, Mathf.Max(0f, targetShieldValue - deltaValue));

				ctx.Log?.Invoke($"[ItemProcessImm] Player{actorNum}'s VillageShield Changed from {myShieldValue} to {myShieldValue + deltaValue}");
				ctx.Log?.Invoke($"[ItemProcessImm] Player{targetActNum}'s VillageShield Changed from {targetShieldValue} to {targetShieldValue - deltaValue}");
				break;

			case ItemEffect.NewDrugDevelopment:
				if (!PhotonNetwork.IsMasterClient) return;

				if (NewDrugMissionManager.instance == null) return;

				bool reserved = NewDrugMissionManager.instance.ReserveMissionForNextDay(actorNum);

				if (!reserved)
				{
					ctx.Log?.Invoke("[NewDrugDevelopment] Mission reservation failed");
					return;
				}

				ctx.Log?.Invoke($"[NewDrugDevelopment] Player{actorNum} started new drug mission.");
				break;

			case ItemEffect.DispelStatusByTag:
				TagMask removeTags = es.targetTags;

				if (removeTags == TagMask.None)
				{
					ctx.Log?.Invoke("[DispelStatusByTag] RemoveTags is None");
					return;
				}

				int removedCount = _statusSystem.DispelByTags(actorNum, removeTags);
				if (removedCount > 0)
				{
					float multiplier = GetCurrentDamageMultiplier(actorNum);
					// AI actors have no Photon player; keep VFX refresh outside this UI-only check.
					if (PlayerCanvasController.Instance != null && PhotonNetwork.CurrentRoom.GetPlayer(actorNum) != null)
						PlayerCanvasController.Instance.UpdateDmgMulitValue(multiplier, actorNum);
					ItemVFXController.Instance?.Master_RefreshStatusVFX(actorNum, multiplier);
				}
				ctx.Log?.Invoke($"[DispelStatusByTag] Player{actorNum}'s statuses removed. Tags: {removeTags}, Count: {removedCount}");
				break;
		}
	}

	public List<StatusInstance> GetStatusesByTags(int actorNum, TagMask tags)
	{
		return _statusSystem.GetStatusByTags(actorNum, tags);
	}

	private int getRandomActNum_ExceptMe(int myActNum)
	{
		var playerList = PhotonNetwork.PlayerList;

		List<int> candidates = new List<int>();

		foreach (var player in playerList)
		{
			if (player.ActorNumber != myActNum)
			{
				candidates.Add(player.ActorNumber);
			}
		}

		if (candidates.Count == 0)
		{
			if (GameManager.Instance.isSoloPlay)
			{
				foreach (int num in PlayerManager.Instance.AIPlayerObj.Keys)
				{
					candidates.Add(num);
				}
			}
			else return -1;
		}

		int randomIndex = _rng.Range(0, candidates.Count);
		return candidates[randomIndex];
	}

	private bool IsMyTurnCheckInMaster(int attackerNum)
	{
		int cur = PhotonPropertyHelper.GetRoomProp<int>(RoomPropKeys.CurrentTurnActor);
		return cur == attackerNum;
	}

	private void SendNewDrugMissionEvent(NewDrugGameEvent gameEvent)
	{
		if (!PhotonNetwork.IsMasterClient) return;
		if (NewDrugMissionManager.instance == null) return;

		NewDrugMissionManager.instance.ReceiveGameEvent(gameEvent);
	}

	private void NotifyAttackActionForNewDrugMission(int attackerNum, bool isBasicAttack)
	{
		SendNewDrugMissionEvent(new NewDrugGameEvent
		{
			Type = isBasicAttack
				? NewDrugGameEventType.BasicAttackUsed
				: NewDrugGameEventType.SkillUsed,

			ActorNumber = attackerNum,
			TurnIndex = GetCurrentTurnIndex(),
			WaveIndex = GetCurrentWaveIndex()
		});
	}

	private void NotifyTreeDamagedForNewDrugMission(int attackerNum, int finalDamage, float treeHpAfter)
	{
		if (finalDamage <= 0) return;

		SendNewDrugMissionEvent(new NewDrugGameEvent
		{
			Type = NewDrugGameEventType.TreeDamaged,

			ActorNumber = attackerNum,
			DamageAmount = finalDamage,
			TreeHPAfter = treeHpAfter,

			TurnIndex = GetCurrentTurnIndex(),
			WaveIndex = GetCurrentWaveIndex()
		});
	}

	private void NotifyDefenseChangedForNewDrugMission(int actorNum, float defenseDelta)
	{
		if (defenseDelta <= 0f) return;

		SendNewDrugMissionEvent(new NewDrugGameEvent
		{
			Type = NewDrugGameEventType.DefenseChanged,

			ActorNumber = actorNum,
			DefneseDelta = defenseDelta,

			TurnIndex = GetCurrentTurnIndex(),
			WaveIndex = GetCurrentWaveIndex()
		});
	}

	private void NotifyStaminaSpentForNewDrugMission(int actorNum, int staminaValue)
	{
		if (staminaValue <= 0) return;

		SendNewDrugMissionEvent(new NewDrugGameEvent
		{
			Type = NewDrugGameEventType.StaminaSpent,
			ActorNumber = actorNum,
			StaminaAmount = staminaValue,
			TurnIndex = GetCurrentTurnIndex(),
			WaveIndex = GetCurrentWaveIndex()
		});
	}

	private int GetCurrentTurnIndex()
	{
		return PhotonPropertyHelper.GetRoomProp<int>(RoomPropKeys.TurnIndex);
	}

	private int GetCurrentWaveIndex()
	{
		return PhotonPropertyHelper.GetRoomProp<int>(RoomPropKeys.CurrentWave);
	}

	private List<int> GetOpponentActors(int actorNum)
	{
		List<int> targets = new List<int>();

		if (GameManager.Instance.isSoloPlay)
		{
			bool actorIsAI = PlayerManager.Instance.AIPlayerObj.ContainsKey(actorNum);

			if (actorIsAI)
			{
				// AI가 아이템을 썼으면 상대는 실제 플레이어
				foreach (Player player in PhotonNetwork.PlayerList)
				{
					targets.Add(player.ActorNumber);
				}
			}
			else
			{
				// 실제 플레이어가 아이템을 썼으면 상대는 AI
				foreach (int aiActorNum in PlayerManager.Instance.AIPlayerObj.Keys)
				{
					targets.Add(aiActorNum);
				}
			}
		}
		else
		{
			foreach (Player player in PhotonNetwork.PlayerList)
			{
				if (player.ActorNumber != actorNum)
				{
					targets.Add(player.ActorNumber);
				}
			}
		}

		return targets;
	}

	[PunRPC]
	public void RPC_Play2DSFX(string audioId)
	{
		AudioManager.Instance.PlaySfx2D("Sacrifice");
	}

	[PunRPC]
	public void RPC_ShowWarning(string textId)
	{
		PlayerCanvasController.Instance.SetWarningTextActive(textId);
	}
}
