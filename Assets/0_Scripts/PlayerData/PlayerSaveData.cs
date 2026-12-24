using System;
using System.Collections.Generic;

[Serializable]
public class PlayerSaveData
{
    public int version = 2;

    public int branchCount;
    public List<string> ownedAxeSkinIdx = new();
    public string equippedAxeSkinId;
    public string equippedCharacterSkinId;
    // 이모트 휠 슬롯별 ID. 비어 있으면 한 번도 변경하지 않은 것이므로 기본 장착을 사용한다.
    public List<string> emoteLoadout = new();
    public PlayerStatsData stats = new();
}
