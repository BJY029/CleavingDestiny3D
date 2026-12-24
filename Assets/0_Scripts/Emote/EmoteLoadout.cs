using System;
using System.Collections.Generic;

// 이모트 휠 슬롯(위쪽부터 시계 방향)의 장착 규칙. 빈 슬롯은 빈 문자열로 나타낸다.
public static class EmoteLoadout
{
    public const int SlotCount = 5;

    public static string[] Normalize(IReadOnlyList<string> ids)
    {
        var slots = new string[SlotCount];
        for (int i = 0; i < SlotCount; i++)
        {
            string id = ids != null && i < ids.Count ? ids[i] : null;
            // 같은 이모트는 한 슬롯에만 장착할 수 있다.
            slots[i] = string.IsNullOrWhiteSpace(id) || Array.IndexOf(slots, id, 0, i) >= 0 ? "" : id;
        }
        return slots;
    }

    public static bool IsValidSlot(int slot) => slot >= 0 && slot < SlotCount;

    // 이미 다른 슬롯에 있는 이모트라면 두 슬롯을 맞바꾸고, 아니면 해당 슬롯을 교체한다.
    public static bool Place(string[] slots, string emoteId, int slot)
    {
        if (string.IsNullOrWhiteSpace(emoteId) || !IsValidSlot(slot)) return false;

        int current = Array.IndexOf(slots, emoteId);
        if (current == slot) return false;
        if (current >= 0) slots[current] = slots[slot];
        slots[slot] = emoteId;
        return true;
    }

    public static bool Clear(string[] slots, int slot)
    {
        if (!IsValidSlot(slot) || string.IsNullOrEmpty(slots[slot])) return false;
        slots[slot] = "";
        return true;
    }
}
