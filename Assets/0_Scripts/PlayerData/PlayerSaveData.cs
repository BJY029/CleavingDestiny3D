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
    public PlayerStatsData stats = new();
}
