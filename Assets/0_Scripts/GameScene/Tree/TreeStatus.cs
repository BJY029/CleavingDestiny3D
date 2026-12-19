using ExitGames.Client.Photon;
using Photon.Pun;
using Photon.Realtime;
using System.Linq;
using UnityEngine;

public class TreeStatus : MonoBehaviourPunCallbacks
{
	public static TreeStatus Instance;
	private TreeDamageVisual treeDamageVisual;
	public TreeDamageVisual DamageVisual => treeDamageVisual;
	private void Awake()
	{
		if (Instance != null && Instance != this)
		{
			Destroy(gameObject);
			return;
		}
		Instance = this;

		treeDamageVisual = TreeTransform != null
		? TreeTransform.GetComponent<TreeDamageVisual>()
		: GetComponent<TreeDamageVisual>();

		if (treeDamageVisual == null)
		{
			Debug.LogError("TreeStatus: TreeDamageVisual 컴포넌트를 찾을 수 없습니다.", this);
		}
	}

	[SerializeField] private Transform TreeTransform;
	//���� ���� ����
	private float maxTreeHP;
	private float currentTreeHP;
	private float currentTreeAtkPow;

	private void Start()
	{
		GetCurrentTreeStatus();

		if (treeDamageVisual != null)
		{
			treeDamageVisual.UpdateVisual(currentTreeHP, maxTreeHP);
		}
	}

	//���� ������Ƽ ���� ��������
	public void GetCurrentTreeStatus()
	{
		maxTreeHP = PhotonPropertyHelper.GetRoomProp<float>(RoomPropKeys.TreeMaxHP);
		currentTreeHP = PhotonPropertyHelper.GetRoomProp<float>(RoomPropKeys.TreeHP);
		currentTreeAtkPow = PhotonPropertyHelper.GetRoomProp<float>(RoomPropKeys.TreeAtkPow);
	}

	//UI ������Ʈ
	public void SetTreeStatusUI()
	{
		float prevTreeHp = currentTreeHP;
		GetCurrentTreeStatus();

		if (GameStarter.instance.CurrentPhase == GameStartPhase.MainGame)
			if (prevTreeHp < currentTreeHP) GameVFXManager.Instance.Play("TreeHeal", TreeTransform);
		TreeCanvasController.Instance.UpdateTreeHP(maxTreeHP, currentTreeHP);

		if (treeDamageVisual != null)
			treeDamageVisual.UpdateVisual(currentTreeHP, maxTreeHP);
	}

	//���� ������Ƽ ����Ǹ� UI�� �ݿ��ϱ�
	public override void OnRoomPropertiesUpdate(Hashtable propertiesThatChanged)
	{
		if (propertiesThatChanged.ContainsKey(RoomPropKeys.TreeHP))
		{
			SetTreeStatusUI();
		}
	}

	//���� ü�� ����
	public void getHitByPlayer(int HitDamage)
	{
		if (!IsInitializer()) return;
		GetCurrentTreeStatus();

		//HitDamage ��ŭ ���� ü�� ���� ��Ű��
		currentTreeHP -= HitDamage;

		if (currentTreeHP <= 0)
		{
			currentTreeHP = 0;
			//���� ����
			Debug.Log("Game End");
		}
		PhotonPropertyHelper.SetRoomProp(RoomPropKeys.TreeHP, currentTreeHP);
	}

	//���� ��
	public void getHealByItem(int HealValue)
	{
		GetCurrentTreeStatus();
		// currentTreeHP = (currentTreeHP + HealValue) < GameManager.Instance.roomDefaultSetting.treeHP ? currentTreeHP + HealValue : GameManager.Instance.roomDefaultSetting.treeHP;

		float afterHeal = currentTreeHP + HealValue;
		currentTreeHP = Mathf.Clamp(afterHeal, 0, PhotonPropertyHelper.GetRoomProp<float>(RoomPropKeys.TreeMaxHP, afterHeal));
		PhotonPropertyHelper.SetRoomProp(RoomPropKeys.TreeHP, currentTreeHP);
	}

	//���� ���� �������� ��ȯ�ϴ� �Լ�
	public float getTreeAtkPow()
	{
		GetCurrentTreeStatus();
		int curDay = PhotonPropertyHelper.GetRoomProp<int>(RoomPropKeys.CurrentDay);
		int elapsedDays = Mathf.Max(0, curDay - 1);

		float poisonDamageIncreasePerDay = GameManager.Instance.roomDefaultSetting.poisonDamageIncreasePerDay;
		float maxPoisonDamage = GameManager.Instance.roomDefaultSetting.maxPoisonDamage;

		float damage = currentTreeAtkPow + poisonDamageIncreasePerDay * elapsedDays;
		//float calcTreeAtkPos = currentTreeAtkPow * Mathf.Pow(GameManager.Instance.roomDefaultSetting.poisonGrowthRate, curDay - 1);
		return Mathf.Min(damage, maxPoisonDamage);
	}

	private bool IsInitializer() => PhotonNetwork.IsMasterClient;
	//private bool IsInitializer()
	//{
	//	var players = PhotonNetwork.PlayerList;
	//	int myActor = PhotonNetwork.LocalPlayer.ActorNumber;
	//	int minActor = players.Min(p => p.ActorNumber);
	//	return myActor == minActor;
	//}
}
