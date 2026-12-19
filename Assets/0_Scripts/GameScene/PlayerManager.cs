using ExitGames.Client.Photon;
using Photon.Pun;
using Photon.Realtime;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Unity.VisualScripting;
using UnityEngine;

public class PlayerManager : MonoBehaviourPunCallbacks
{
	//전역 접근
	public static PlayerManager Instance { get; private set; }

	[SerializeField] private CharacterSkinCatalogSO characterSkinCatalog;
	private const float CharacterWalletTimeoutSeconds = 10f;

	[Header("QA 시작 아이템")]
	[Tooltip("MasterClient 설정을 사용하여 게임 시작 시 모든 플레이어(AI 포함)에게 지급합니다.")]
	[SerializeField] private bool enableQAStartingItems;
	[Tooltip("목록 순서대로 빈 슬롯에 지급합니다. 같은 아이템을 여러 번 넣을 수 있습니다.")]
	[SerializeField] private List<ItemSO> qaStartingItems = new();

	[SerializeField] private Terrain targetTerrain;
	[SerializeField] private float heightOffset = 0.1f;

	//플레이어 정보 관리용 딕셔너리(각 클라이언트마다 관리한다.)
	private Dictionary<int, RuntimePlayerInfo> players = new();
	//읽기 전용 딕셔너리
	public IReadOnlyDictionary<int, RuntimePlayerInfo> Players => players;
	//플레이어 인벤토리 관리용 딕셔너리(각 클라가 자신의 인벤토리만 관리한다. 즉 딕셔너리당 1개만 저장됨)
	//만약 싱글 플레이 모드인 경우, MasterClient가 자신의 인벤과 AI의 인벤 두 개를 저장한다.
	private Dictionary<int, WorldInventory> playersInv = new Dictionary<int, WorldInventory>();
	//읽기 전용 딕셔너리
	public IReadOnlyDictionary<int, WorldInventory> PlayersInv => playersInv;

	public Dictionary<int, GameObject> AIPlayerObj = new Dictionary<int, GameObject>();
	public PlayerController LocalPlayerPC;

	//AI 모드에서 사용되는 AI Actnum 저장용(만약에만약에 AI가 여러명이 된다면 폐기해야 함)
	public int AIActNum { get; private set; }

	//AI 에서 사용되는 플래그, 준비 완료 여부를 나타낸다.
	public bool succeedToPreapreGame = false;

	//중복 초기화 방지 플래그
	private bool isAlreadyInitialized = false;
	//MAsterClietn 에서만 사용
	private bool AllReadyFlag = false;

	public Transform CenterObject;
	private float hit_radius = 3.0f;
	private float radius = 4.5f;
	private float InvRadius = 16f;
	private Vector3[] spawnPos;
	public Vector3[] hitPos { get; private set; }
	private Vector3[] spawnInvPos;
	public Quaternion[] spawnRot { get; private set; }
	private Quaternion[] spawnInvRot;
	public GameObject LocalPlayerObj { get; private set; }

	public int TotalPlayerCount => players.Count;

	public bool IsPrepared { get; private set; }
	public bool IsPreparing { get; private set; }


	private void Awake()
	{
		if (Instance != null && Instance != this)
		{
			Destroy(gameObject);
			return;
		}
		Instance = this;
	}

	private bool IsInitializer() => PhotonNetwork.IsMasterClient;
	//private bool IsInitializer()
	//{
	//	var players = PhotonNetwork.PlayerList;
	//	int myActor = PhotonNetwork.LocalPlayer.ActorNumber;
	//	int minActor = players.Min(p => p.ActorNumber);
	//	return myActor == minActor;
	//}

	public override void OnRoomPropertiesUpdate(
	ExitGames.Client.Photon.Hashtable changedProps)
	{
		if (!PhotonNetwork.IsMasterClient)
		{
			return;
		}

		bool aiReadyChanged = false;

		foreach (object keyObject in changedProps.Keys)
		{
			if (keyObject is not string key)
			{
				continue;
			}

			if (key.StartsWith(
					$"{PlayerPropKeys.IsReady}_",
					StringComparison.Ordinal))
			{
				aiReadyChanged = true;
				break;
			}
		}

		if (aiReadyChanged)
		{
			StartMainGameWhenAllReady();
		}
	}

	public void BeginPrepareStartGame()
	{
		if (IsPrepared || IsPreparing) return;

		if (!PhotonNetwork.InRoom || PhotonNetwork.CurrentRoom == null) return;

		if (!PhotonNetwork.CurrentRoom.CustomProperties.ContainsKey("TurnInfo"))
			return;

		IsPreparing = true;
		StartCoroutine(PrepareStartGame());
	}

	private void StartMainGameWhenAllReady()
	{
		if (!PhotonNetwork.IsMasterClient || AllReadyFlag || !AllPlayersReady()) return;

		AllReadyFlag = true;

		int[] turnOrder = PhotonPropertyHelper.GetRoomProp<int[]>(RoomPropKeys.TurnOrder);

		int firstActor = turnOrder[0];

		int turnIndex = PhotonPropertyHelper.GetRoomProp<int>(RoomPropKeys.TurnIndex);

		string offers = OfferAuthority.Instance.MakeOfferForTurn(firstActor, turnIndex);

		var properties = new ExitGames.Client.Photon.Hashtable
		{
			{ RoomPropKeys.CurrentTurn, 0 },
			{ RoomPropKeys.CurrentTurnActor, firstActor },
			{ ItemPropKeys.OFFER(firstActor), offers ?? "" },
			{ GameStartRoomKeys.Phase, (byte)GameStartPhase.TurnResult},
			{ GameStartRoomKeys.PhaseStartTime, PhotonNetwork.Time},
			{ GameStartRoomKeys.PhaseDuration, 3d}
		};

		AppendQAStartingItems(properties, turnOrder);
		PhotonNetwork.CurrentRoom.SetCustomProperties(properties);
		TurnManager.Instance.setOfferGeneratedFromOutsied(true);
	}

	private void AppendQAStartingItems(ExitGames.Client.Photon.Hashtable properties, int[] actors)
	{
		if (!PhotonNetwork.IsMasterClient || !enableQAStartingItems || qaStartingItems.Count == 0) return;

		var validItems = new List<ItemSO>();
		foreach (var item in qaStartingItems)
		{
			if (item == null || string.IsNullOrEmpty(item.itemId) || ItemDB.Instance.Get(item.itemId) == null)
			{
				Debug.LogWarning("[QA Starting Items] 비어 있거나 ItemDB에 등록되지 않은 아이템을 건너뜁니다.", this);
				continue;
			}
			validItems.Add(item);
		}
		if (validItems.Count == 0) return;

		// 서버 반영을 기다리며 반복 지급하지 않고, 양쪽 인벤토리와 UID를 한 번에 갱신한다.
		int nextUid = Mathf.Max(1, PhotonPropertyHelper.GetRoomProp<int>(ItemPropKeys.NEXT_UID));
		foreach (int actor in actors.Distinct())
		{
			int capacity = PhotonPropertyHelper.GetRoomProp<int>(ItemPropKeys.INV_CAPACITY(actor));
			string inventory = PhotonPropertyHelper.GetRoomProp<string>(ItemPropKeys.INV(actor));
			var slots = ItemInfoSerializer.Decode(inventory, capacity);
			int added = 0;
			foreach (var item in validItems)
			{
				if (!ItemInfoSerializer.TryAddFirstEmpty(slots, (nextUid, item.itemId))) break;
				nextUid++;
				added++;
			}
			properties[ItemPropKeys.INV(actor)] = ItemInfoSerializer.Encode(slots);
			Debug.Log($"[QA Starting Items] Actor {actor}: {added}개 지급", this);
			if (added < validItems.Count)
				Debug.LogWarning($"[QA Starting Items] Actor {actor}: 슬롯 부족으로 {validItems.Count - added}개를 지급하지 못했습니다.", this);
		}
		properties[ItemPropKeys.NEXT_UID] = nextUid;
	}


	//플레이어 프로퍼티 감지
	//모든 플레이어들이 준비가 되었는지 확인하기 위한 함수
	public override void OnPlayerPropertiesUpdate(Player targetPlayer, ExitGames.Client.Photon.Hashtable changedProps)
	{
		if (!PhotonNetwork.IsMasterClient) return;

		if (changedProps.ContainsKey(PlayerPropKeys.IsReady))
		{
			StartMainGameWhenAllReady();
		}
	}

	//AI 플레이어가 프로퍼티 초기화 후 호출하는 확인 함수
	private void InitPlayerPropsInStartGame()
	{
		if (!AllPlayersReady() || AllReadyFlag) return;

		//준비 된 경우, 플래그를 설정하고
		AllReadyFlag = true;

		//첫 턴/오퍼를 "원자적으로" 세팅
		int[] turnOrder = PhotonPropertyHelper.GetRoomProp<int[]>(RoomPropKeys.TurnOrder);
		int firstActor = turnOrder[0];
		int turnIndex = PhotonPropertyHelper.GetRoomProp<int>(RoomPropKeys.TurnIndex);
		string offers = OfferAuthority.Instance.MakeOfferForTurn(firstActor, turnIndex);
		Debug.Log($"First Offer Gened : {offers}");
		//프로퍼티 한 번에 업데이트
		var ht = new ExitGames.Client.Photon.Hashtable
			{
				{ RoomPropKeys.CurrentTurn, 0 },
				{ RoomPropKeys.CurrentTurnActor, firstActor },
				{ ItemPropKeys.OFFER(firstActor), offers ?? "" },
			};
		PhotonNetwork.CurrentRoom.SetCustomProperties(ht);
		//UI 처리를 위한 함수 호출
		TurnManager.Instance.setOfferGeneratedFromOutsied(true);
	}

	private void UploadTurnInfoPropertyToRoom()
	{
		if (!IsInitializer())
			return;


	}

	private IEnumerator PrepareStartGame()
	{
		//IEnumerator handelUI = BranchUIController.Instance.FadeoutCurtain_GameStart();
		//StartCoroutine(handelUI);
		Coroutine curtainCoroutine = StartCoroutine(BranchUIController.Instance.FadeoutCurtain_GameStart());

		InitPlayersInfo();
		SpawnPlayersOnCircle();

		PlayerStatus.Instance.ApplyVillageVFXBase();
		InitPlayerProps();
		if (IsInitializer()) InitAIProps();

		yield return curtainCoroutine;

		BranchSpawner.Instance.DestroyBranchs();
		CameraSwitchManager.Instance.MainCameraOn();

		int myActNum = PhotonNetwork.LocalPlayer.ActorNumber;

		var spawningRoom = PhotonNetwork.CurrentRoom;
		string playerPrefabPath = CharacterSpawnResolver.DefaultPrefabPath;
		yield return ResolveCharacterPrefabForSpawn(path => playerPrefabPath = path);
		if (!isActiveAndEnabled || !PhotonNetwork.InRoom || PhotonNetwork.CurrentRoom != spawningRoom)
		{
			IsPreparing = false;
			yield break;
		}
		GameObject spawnPlayer = PhotonNetwork.Instantiate(playerPrefabPath, spawnPos[myActNum - 1], spawnRot[myActNum - 1]);
		PlayerController pc = spawnPlayer.GetComponent<PlayerController>();
		LocalPlayerPC = pc;
		pc.PlayerActNum = myActNum;
		LocalPlayerObj = spawnPlayer;

		string tentColor = myActNum == 1 ? "Red" : "Blue";
		GameObject PlayersInv = PhotonNetwork.Instantiate($"Inventory/{tentColor}Tent", spawnInvPos[myActNum - 1], spawnInvRot[myActNum - 1]);
		PlayerStatus.Instance.SetPlayerInventory(PlayersInv);
		InventoryBarrier ib = PlayersInv.GetComponentInChildren<InventoryBarrier>();
		playersInv.Add(myActNum, PlayersInv.GetComponent<WorldInventory>());
		ib.SetPermission(spawnPlayer);

		TrySpawnAI();
		if (IsInitializer()) yield return StartCoroutine(WaitForAIInitialization());

		//CameraSwitchManager.Instance.Off_ExceptPlayerCam();

		GameCanvasController.Instance.gameObject.SetActive(true);
		GameCanvasController.Instance.UpdateDayText();
		GameCanvasController.Instance.UpdateWaveText();

		Cursor.lockState = CursorLockMode.Locked;
		Cursor.visible = false;

		IsPreparing = false;
		IsPrepared = true;
		//AI에서 사용될 플래그, AI 모드에선 MasterClient만 해당 코드를 수행하므로, 별도의 처리 없이 그냥 플래그 초기화
		succeedToPreapreGame = true;

		//모든 프로퍼티가 준비 완료된 경우
		PhotonPropertyHelper.SetPlayerProp(PhotonNetwork.LocalPlayer.ActorNumber, PlayerPropKeys.IsReady, true);
	}

	// Select once per spawn. A late wallet response never replaces a live player.
	private IEnumerator ResolveCharacterPrefabForSpawn(Action<string> select)
	{
		SaveManager.Initialize();
		string fallback = CharacterSpawnResolver.DefaultPrefabPath;
		if (characterSkinCatalog == null || characterSkinCatalog.DefaultSkin == null)
		{
			Debug.LogWarning("[CharacterSpawn] Missing catalog/default; using Player1.");
			select(fallback);
			yield break;
		}
		if (CharacterSpawnResolver.TryGetPrefabPath(characterSkinCatalog.DefaultSkin, out string defaultPath))
			fallback = defaultPath;
		else Debug.LogWarning("[CharacterSpawn] Invalid default prefab; using Player1.");
		select(fallback);
		string selectedId = PlayerProfile.EquippedCharacterSkinId;
		if (string.IsNullOrEmpty(selectedId) || selectedId == characterSkinCatalog.DefaultSkin.SkinId)
			yield break;

		var originalRoom = PhotonNetwork.CurrentRoom;
		UGSManager wallet = UGSManager.Instance;
		Task refresh;
		try { refresh = wallet.LoadPlayerData().AsTask(); }
		catch (Exception error)
		{
			Debug.LogWarning($"[CharacterSpawn] Wallet refresh failed; using default. {error.Message}");
			yield break;
		}
		// Observe faults even if the coroutine times out or its player is destroyed.
		_ = refresh.ContinueWith(task => { _ = task.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
		float deadline = Time.realtimeSinceStartup + CharacterWalletTimeoutSeconds;
		while (!refresh.IsCompleted && Time.realtimeSinceStartup < deadline)
		{
			if (!isActiveAndEnabled || !PhotonNetwork.InRoom || PhotonNetwork.CurrentRoom != originalRoom) yield break;
			yield return null;
		}
		if (!isActiveAndEnabled || !PhotonNetwork.InRoom) yield break;
		if (!refresh.IsCompleted || refresh.IsFaulted || refresh.IsCanceled)
		{
			Debug.LogWarning("[CharacterSpawn] Wallet unavailable or timed out; using default this match. Saved selection retained.");
			yield break;
		}

		// Only a successful authoritative read may repair the saved selection.
		PlayerProfile.ApplyCharacterOwnership(characterSkinCatalog, wallet.OwnedItems);
		SaveManager.Save();
		if (!PlayerProfile.OwnsCharacterSkin(selectedId) || !characterSkinCatalog.TryGetSkin(selectedId, out CharacterSkinSO skin))
		{
			Debug.LogWarning("[CharacterSpawn] Selected character is not owned or registered; using default.");
			yield break;
		}
		if (CharacterSpawnResolver.TryGetPrefabPath(skin, out string path)) select(path);
		else Debug.LogWarning($"[CharacterSpawn] Invalid player prefab for {selectedId}; using default this match.");
	}

	//Masterclient가(즉 싱글 모드의 로컬 플레이어) AI 스폰 수행
	private void TrySpawnAI()
	{
		if (!IsInitializer()) return;

		foreach (var kvp in players)
		{
			RuntimePlayerInfo rp = kvp.Value;
			Player p = PhotonNetwork.CurrentRoom.GetPlayer(rp.actorNumber);

			if (p == null)
			{
				if (AIPlayerObj.TryGetValue(rp.actorNumber, out GameObject existingAI) && existingAI != null) continue;

				object[] initData = new object[1] { rp.actorNumber };
				//int aiActNum = rp.actorNumber;
				int myActNum = PhotonNetwork.LocalPlayer.ActorNumber;
				int opposite_num = myActNum == 1 ? 2 : 1;

				GameObject spawnAI = PhotonNetwork.InstantiateRoomObject(
					$"Player/Player{opposite_num}_AI",
					spawnPos[opposite_num - 1],
					spawnRot[opposite_num - 1],
					0,
					initData);
				AIPlayerObj.Add(rp.actorNumber, spawnAI);
				AIActNum = rp.actorNumber;
				//PlayerController AIController = spawnAI.GetComponent<PlayerController>();
				//AIController.PlayerActNum = rp.actorNumber;

				string tentColor = opposite_num == 1 ? "Red" : "Blue";
				GameObject spawnAIInv = PhotonNetwork.InstantiateRoomObject(
					$"Inventory/{tentColor}Tent",
					spawnInvPos[opposite_num - 1],
					spawnInvRot[opposite_num - 1],
					0,
					initData
				);
				//GameObject spawnAIInv = PhotonNetwork.Instantiate("Inventory/InventoryTent", spawnInvPos[opposite_num - 1], spawnInvRot[opposite_num - 1]);
				PlayerStatus.Instance.SetAIInventory(spawnAIInv);
				InventoryBarrier ib = spawnAIInv.GetComponentInChildren<InventoryBarrier>();
				//ib.SetPermission(spawnAIInv);

				//ai 플레이어의 인벤토리 등록
				AIController ai = spawnAI.GetComponent<AIController>();
				playersInv.Add(rp.actorNumber, spawnAIInv.GetComponent<WorldInventory>());
				ai.aiBrain.InventoryManager.AIInv = spawnAIInv.GetComponent<WorldInventory>();
			}
		}
	}

	private IEnumerator WaitForAIInitialization()
	{
		if (!PhotonNetwork.IsMasterClient || !GameManager.Instance.isSoloPlay) yield break; ;

		yield return null;

		float timeout = 5f;
		float elapsed = 0f;

		while (elapsed < timeout)
		{
			bool allAIReady = true;

			foreach (RuntimePlayerInfo runtimePlayer in players.Values)
			{
				int actorNum = runtimePlayer.actorNumber;

				Player photonPlayer = PhotonNetwork.CurrentRoom.GetPlayer(actorNum);

				if (photonPlayer != null) continue;

				if (!AIPlayerObj.TryGetValue(actorNum, out GameObject aiObject) || aiObject == null)
				{
					allAIReady = false;
					break;
				}

				AIController aIController = aiObject.GetComponent<AIController>();

				if (aIController == null || aIController.aiBrain == null || aIController.aiBrain.InventoryManager == null
				|| aIController.aiBrain.InventoryManager.AIInv == null)
				{
					allAIReady = false;
					break;
				}
			}

			if (allAIReady)
			{
				MarkAIPlayersReady();
				yield break;
			}

			elapsed += Time.deltaTime;
			yield return null;
		}

		Debug.LogError(
		"[PlayerManager] AI 초기화 대기 시간이 초과되었습니다.");
	}

	//미니게임으로부터 turn 순서가 정해지면, 해당 정보 기반으로 플레이어 정보 채워넣을 예정
	private void InitPlayersInfo()
	{

		players.Clear();
		var room = PhotonNetwork.CurrentRoom;
		var props = room.CustomProperties;
		int[] TurnList = (int[])props["TurnInfo"];
		if (TurnList == null) Debug.LogError("TurnList is null");

		// 각 플레이어 정보 삽입
		for (int i = 0; i < TurnList.Length; i++)
		{
			int turnId = TurnList[i];
			Player p = PhotonNetwork.CurrentRoom.GetPlayer(turnId);
			if (p != null)
			{
				var rp = new RuntimePlayerInfo(p, i);
				players.Add(rp.actorNumber, rp);

				if (p == PhotonNetwork.LocalPlayer)
				{
					PhotonPropertyHelper.SetPlayerProp(p.ActorNumber, PlayerPropKeys.MyTurn, i);
				}
			}
			else
			{
				//AI 플레이어인 경우 AI 정보 삽입
				var rp = new RuntimePlayerInfo(turnId, i);
				players.Add(rp.actorNumber, rp);
			}

			if (IsInitializer() && i == 0)
			{
				PhotonPropertyHelper.SetRoomProp(RoomPropKeys.CurrentTurnActor, turnId);
			}
		}
		// Debug.Log("PlayerManager: InitPlayersInfo completed. players: " + players.Count);

		//각 플레이어에 대해서
		// foreach (Player p in PhotonNetwork.PlayerList)
		// {
		// 	//정보 삽입
		// 	var rp = new RuntimePlayerInfo(p);

		// 	// //플레이어 프로퍼티 불러오기
		// 	// var ht = p.CustomProperties;
		// 	// //플레이어 이름, 내 턴 정보 초기화
		// 	// rp.playerName = ht.TryGetValue("playerName", out var name) ? (string)name : "player" + rp.actorNumber;
		// 	//해당 플레이어의 턴 정보 불러오기
		// 	int playerTurn = getIndex(TurnList, p.ActorNumber);
		// 	if (playerTurn == -1)
		// 	{
		// 		Debug.LogError("No Player Turn");
		// 		rp.turnIdx = -1;
		// 		return;
		// 	}
		// 	rp.turnIdx = playerTurn;

		// 	if (p == PhotonNetwork.LocalPlayer)
		// 	{
		// 		PhotonPropertyHelper.SetPlayerProp(p, PlayerPropKeys.MyTurn, playerTurn);
		// 	}
		// 	if (IsInitializer() && playerTurn == 0)
		// 	{
		// 		PhotonPropertyHelper.SetRoomProp(RoomPropKeys.CurrentTurnActor, p.ActorNumber);
		// 	}
		// 	Debug.Log($"playerActorNum : {rp.actorNumber}, turn:{rp.turnIdx}");
		// 	players.Add(rp.actorNumber, rp);
		// }
	}

	private void SpawnPlayersOnCircle()
	{
		spawnPos = new Vector3[players.Count];
		hitPos = new Vector3[players.Count];
		spawnInvPos = new Vector3[players.Count];
		spawnRot = new Quaternion[players.Count];
		spawnInvRot = new Quaternion[players.Count];

		if (targetTerrain == null) return;

		float ang = 360 / (float)players.Count;

		for (int i = 0; i < players.Count; i++)
		{
			float angle = 2f * Mathf.PI * i / players.Count;

			//플레이어 스폰 위치 계산
			Vector3 offset = CenterObject.position + new Vector3(
				Mathf.Cos(angle) * radius,
				0f,
				Mathf.Sin(angle) * radius);

			float terrainHeight = targetTerrain.SampleHeight(offset) + targetTerrain.transform.position.y;
			offset.y = terrainHeight + heightOffset;

			Vector3 hit_offset = CenterObject.position + new Vector3(
				Mathf.Cos(angle) * hit_radius,
				0f,
				Mathf.Sin(angle) * hit_radius);
			terrainHeight = targetTerrain.SampleHeight(hit_offset) + targetTerrain.transform.position.y;
			hit_offset.y = terrainHeight + heightOffset;


			//플레이어 인벤토리 스폰 위치 계산
			Vector3 InvOffset = CenterObject.position + new Vector3(
				Mathf.Cos(angle) * InvRadius,
				0f,
				Mathf.Sin(angle) * InvRadius);

			terrainHeight = targetTerrain.SampleHeight(InvOffset) + targetTerrain.transform.position.y;
			InvOffset.y = terrainHeight;

			spawnPos[i] = offset;
			hitPos[i] = hit_offset;
			spawnInvPos[i] = InvOffset;
			spawnRot[i] = Quaternion.LookRotation(CenterObject.position - spawnPos[i]);
			spawnInvRot[i] = Quaternion.Euler(0f, (180f + (ang * i)) % 360f, 0f);
		}
	}


	private void InitPlayerProps()
	{
		Player player = PhotonNetwork.LocalPlayer;
		var playerSetting = GameManager.Instance.playerDefaultSetting;
		var roomSetting = GameManager.Instance.roomDefaultSetting;

		var ht = new ExitGames.Client.Photon.Hashtable
		{
			{ PlayerPropKeys.VillageHP, playerSetting.villageHP},
			{ PlayerPropKeys.MaxVillageHP, playerSetting.villageHP},
			{ PlayerPropKeys.VillageBarrier, playerSetting.villageBarrier},
			{PlayerPropKeys.TreeAtkMulti, playerSetting.VillageDmgMulti},
			{ PlayerPropKeys.BarrierArmor, playerSetting.initialBarrierArmor},
			// 참조 복사를 방지하기 위해 Clone() 또는 ToArray() 사용
			{ PlayerPropKeys.VillageUpgrades, (int[])playerSetting.initialVillageUpgrades.Clone()},
			{ PlayerPropKeys.Gold, playerSetting.initialGold },
			{ PlayerPropKeys.DayGoldIncome, playerSetting.initialDayGoldIncome},
			{ PlayerPropKeys.MaxAtkPow, playerSetting.maxAtkPow },
			{ PlayerPropKeys.MinAtkPow, playerSetting.minAtkPow},
			{ PlayerPropKeys.Energy, playerSetting.initialEnergy},
			{ PlayerPropKeys.MaxEnergy, playerSetting.maxEnergy },
			{ PlayerPropKeys.EnergyIncome, playerSetting.energyIncomePerDay},
			{ PlayerPropKeys.CarryOverEnergy, playerSetting.carryOverEnergy},
			{ PlayerPropKeys.DayTimeDamage, playerSetting.dayTimeDamage },
			{ PlayerPropKeys.TotalDamage, playerSetting.initialTotalDamage },
			{ PlayerPropKeys.BarrierConversionRate, playerSetting.barrierConversionRate },
			{ PlayerPropKeys.Item_CommonWeight, playerSetting.commonWeight },
			{ PlayerPropKeys.Item_HeroWeight, playerSetting.heroWeight },
			{ PlayerPropKeys.Item_RareWeight, playerSetting.rareWeight },
			{ PlayerPropKeys.Item_LegendaryWeight, playerSetting.legendaryWeight},
			{ PlayerPropKeys.VDamageProcessCompleted, false},
			{ PlayerPropKeys.PDamageProcessCompleted, false},
			{ PlayerPropKeys.CumulativeDamage, 0},
			{ PlayerPropKeys.CumulativeDamageReceived, 0f},
			{ PlayerPropKeys.ItemsUsedCount, 0},
			{ PlayerPropKeys.CumulativeGoldSpent, 0},
		};
		PhotonNetwork.LocalPlayer.SetCustomProperties(ht);

		var rt = new ExitGames.Client.Photon.Hashtable
		{
			{ItemPropKeys.INV(player.ActorNumber), ItemInfoSerializer.MakeEmptyInv(playerSetting.inventoryCapacity) },
			{ItemPropKeys.INV_NEWDRUG(player.ActorNumber), false },
			{ItemPropKeys.INV_CAPACITY(player.ActorNumber), playerSetting.inventoryCapacity },
			{ItemPropKeys.OFFER(player.ActorNumber),"" },
			{ItemPropKeys.LOCKPICK(player.ActorNumber), roomSetting.lockpickCount },
			{ItemPropKeys.LOCKCNT(player.ActorNumber), roomSetting.lockCount},
			{ItemPropKeys.REINFORCED_LOCK(player.ActorNumber), false},
			{ItemPropKeys.HIDEDMG(player.ActorNumber), false},
			{ItemPropKeys.COMMON_RATE(player.ActorNumber), roomSetting.common_reduction_rate},
			{ItemPropKeys.HERO_RATE(player.ActorNumber), roomSetting.hero_reduction_rate},
			{ItemPropKeys.RARE_RATE(player.ActorNumber), roomSetting.rare_reduction_rate},
			{ItemPropKeys.LEGENDARY_RATE(player.ActorNumber), roomSetting.legendary_reduction_rate},
		};
		PhotonNetwork.CurrentRoom.SetCustomProperties(rt);

		Debug.Log("Init Player Props Success");
	}

	//기존 멀티 환경에서의 PlayerProperty를
	//AI 환경에선 프로퍼티를 RoomProperty로 설정
	//TODO : 각 플레이어 프로퍼티 접근 로직을 변경해야 함
	private void InitAIProps()
	{
		var playerSetting = GameManager.Instance.playerDefaultSetting;
		var roomSetting = GameManager.Instance.roomDefaultSetting;

		foreach (var kvp in players)
		{
			RuntimePlayerInfo rp = kvp.Value;

			Player p = PhotonNetwork.CurrentRoom.GetPlayer(rp.actorNumber);
			if (p == null)
			{
				var ht = new ExitGames.Client.Photon.Hashtable
		{
			{ $"{PlayerPropKeys.VillageHP}_{rp.actorNumber}", playerSetting.villageHP},
			{ $"{PlayerPropKeys.MaxVillageHP}_{rp.actorNumber}", playerSetting.villageHP},
			{ $"{PlayerPropKeys.VillageBarrier}_{rp.actorNumber}", playerSetting.villageBarrier},
			{ $"{PlayerPropKeys.TreeAtkMulti}_{rp.actorNumber}", playerSetting.VillageDmgMulti},
			{ $"{PlayerPropKeys.BarrierArmor}_{rp.actorNumber}", playerSetting.initialBarrierArmor},
			// 참조 복사를 방지하기 위해 Clone() 사용 (스크립터블 값이 바뀌는 문제가 있었음)
			{ $"{PlayerPropKeys.VillageUpgrades}_{rp.actorNumber}", (int[])playerSetting.initialVillageUpgrades.Clone()},
			{ $"{PlayerPropKeys.Gold}_{rp.actorNumber}", playerSetting.initialGold },
			{ $"{PlayerPropKeys.DayGoldIncome}_{rp.actorNumber}", playerSetting.initialDayGoldIncome},
			{ $"{PlayerPropKeys.MaxAtkPow}_{rp.actorNumber}", playerSetting.maxAtkPow },
			{ $"{PlayerPropKeys.MinAtkPow}_{rp.actorNumber}", playerSetting.minAtkPow},
			{ $"{PlayerPropKeys.Energy}_{rp.actorNumber}", playerSetting.initialEnergy},
			{ $"{PlayerPropKeys.MaxEnergy}_{rp.actorNumber}", playerSetting.maxEnergy },
			{ $"{PlayerPropKeys.EnergyIncome}_{rp.actorNumber}", playerSetting.energyIncomePerDay},
			{ $"{PlayerPropKeys.CarryOverEnergy}_{rp.actorNumber}", playerSetting.carryOverEnergy},
			{ $"{PlayerPropKeys.DayTimeDamage}_{rp.actorNumber}", playerSetting.dayTimeDamage },
			{ $"{PlayerPropKeys.TotalDamage}_{rp.actorNumber}", playerSetting.initialTotalDamage },
			{ $"{PlayerPropKeys.BarrierConversionRate}_{rp.actorNumber}", playerSetting.barrierConversionRate },
			{ $"{PlayerPropKeys.Item_CommonWeight}_{rp.actorNumber}", playerSetting.commonWeight },
			{ $"{PlayerPropKeys.Item_HeroWeight}_{rp.actorNumber}", playerSetting.heroWeight },
			{ $"{PlayerPropKeys.Item_RareWeight}_{rp.actorNumber}", playerSetting.rareWeight },
			{ $"{PlayerPropKeys.Item_LegendaryWeight}_{rp.actorNumber}", playerSetting.legendaryWeight},
			{ $"{PlayerPropKeys.VDamageProcessCompleted}_{rp.actorNumber}", false},
			{ $"{PlayerPropKeys.PDamageProcessCompleted}_{rp.actorNumber}", false},
			{ $"{PlayerPropKeys.CumulativeDamage}_{rp.actorNumber}", 0},
			{ $"{PlayerPropKeys.CumulativeDamageReceived}_{rp.actorNumber}", 0f},
			{ $"{PlayerPropKeys.ItemsUsedCount}_{rp.actorNumber}", 0},
			{ $"{PlayerPropKeys.CumulativeGoldSpent}_{rp.actorNumber}", 0},
			{ItemPropKeys.INV(rp.actorNumber), ItemInfoSerializer.MakeEmptyInv(playerSetting.inventoryCapacity) },
			{ItemPropKeys.INV_NEWDRUG(rp.actorNumber), false },
			{ItemPropKeys.INV_CAPACITY(rp.actorNumber), playerSetting.inventoryCapacity },
			{ItemPropKeys.OFFER(rp.actorNumber),"" },
			{ItemPropKeys.LOCKPICK(rp.actorNumber), roomSetting.lockpickCount },
			{ItemPropKeys.LOCKCNT(rp.actorNumber), roomSetting.lockCount},
			{ItemPropKeys.REINFORCED_LOCK(rp.actorNumber), false},
			{ItemPropKeys.HIDEDMG(rp.actorNumber), false},
			{ItemPropKeys.COMMON_RATE(rp.actorNumber), roomSetting.common_reduction_rate},
			{ItemPropKeys.HERO_RATE(rp.actorNumber), roomSetting.hero_reduction_rate},
			{ItemPropKeys.RARE_RATE(rp.actorNumber), roomSetting.rare_reduction_rate},
			{ItemPropKeys.LEGENDARY_RATE(rp.actorNumber), roomSetting.legendary_reduction_rate},
		};

				PhotonNetwork.CurrentRoom.SetCustomProperties(ht);
			}
			//AI 플레이어도 Ready 됨을 명시하고, 해당 프로퍼티는 RoomProp에 저장되므로 따로 확인 함수를 호출해줘야 한다.
			//PhotonPropertyHelper.SetRoomProp($"{PlayerPropKeys.IsReady}_{rp.actorNumber}", true);
			//InitPlayerPropsInStartGame();
		}

	}

	private void MarkAIPlayersReady()
	{
		if (!PhotonNetwork.IsMasterClient || !GameManager.Instance.isSoloPlay) return;

		var readyProperties = new ExitGames.Client.Photon.Hashtable();

		foreach (RuntimePlayerInfo runtimePlayer in players.Values)
		{
			int actorNum = runtimePlayer.actorNumber;
			Player photonPlayer = PhotonNetwork.CurrentRoom.GetPlayer(actorNum);

			if (photonPlayer != null) continue;

			readyProperties[$"{PlayerPropKeys.IsReady}_{actorNum}"] = true;
		}

		if (readyProperties.Count > 0) PhotonNetwork.CurrentRoom.SetCustomProperties(readyProperties);
	}

	//모든 플레이어의 프로퍼티가 초기화 되었는지 확인
	//싱글 모드일 경우 AI 프로퍼티 초기화도 확인(RoomProp 확인)
	private bool AllPlayersReady()
	{
		bool usersReady = PhotonNetwork.PlayerList.All(p => p.CustomProperties.TryGetValue(PlayerPropKeys.IsReady, out var v) && (bool)v);

		if (!usersReady) return false;

		//싱글 플레이 모드인 경우
		if (GameManager.Instance.isSoloPlay)
		{
			//room 프로퍼티 가져와서
			var roomProps = PhotonNetwork.CurrentRoom.CustomProperties;
			foreach (var kvp in PlayerManager.Instance.Players)
			{
				//ai 플레이어 찾고
				int actNum = kvp.Value.actorNumber;
				Player p = PhotonNetwork.CurrentRoom.GetPlayer(actNum);

				if (p == null)  //p == ai 플레이어
				{
					string aiKey = $"{PlayerPropKeys.IsReady}_{actNum}";
					//프로퍼티 값 확인
					if (!roomProps.TryGetValue(aiKey, out var v) || !(bool)v)
					{
						return false;
					}
				}
			}
		}
		return true;
	}

	public int GetOppActNum(int myActNum, bool isAIMode = false)
	{
		if (!isAIMode)
		{
			foreach (var kvp in Players)
			{
				int actNum = kvp.Value.actorNumber;
				if (myActNum != actNum) return actNum;
			}
		}
		else
		{
			bool isAITurn = GameManager.Instance.isSoloPlay && myActNum == AIActNum;
			if (isAITurn) return PhotonNetwork.LocalPlayer.ActorNumber;
			return AIActNum;
		}

		return -1;
	}
}
