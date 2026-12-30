using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

/// <summary>
/// 언어별 한자 글꼴의 우선순위를 관리합니다.
/// 일본어와 중국어는 같은 유니코드를 쓰는 한자가 많아, 먼저 연결된 대체 글꼴의 글자가 표시됩니다.
/// 두 글꼴을 모두 연결해 두고 순서만 바꾸므로, 다른 언어로 된 플레이어 이름도 계속 표시됩니다.
/// </summary>
[CreateAssetMenu(menuName = "Localization/Language Font Settings")]
public class LanguageFontSettings : ScriptableObject
{
	[Serializable]
	private class FontEntry
	{
		public TMP_FontAsset baseFont;
		public TMP_FontAsset japanese;
		public TMP_FontAsset chinese;
	}

	[SerializeField] private List<FontEntry> fonts = new List<FontEntry>();

	[Tooltip("위 글꼴을 대체 글꼴로 사용하는 글꼴. 순서는 바꾸지 않고 찾아 둔 글자만 비웁니다.")]
	[SerializeField] private List<TMP_FontAsset> dependentFonts = new List<TMP_FontAsset>();

	public void Apply(Language language)
	{
		bool chineseFirst = language == Language.CN;
		bool changed = false;

		foreach (FontEntry entry in fonts)
		{
			if (entry.baseFont == null || entry.japanese == null || entry.chinese == null) continue;

			TMP_FontAsset first = chineseFirst ? entry.chinese : entry.japanese;
			TMP_FontAsset second = chineseFirst ? entry.japanese : entry.chinese;

			List<TMP_FontAsset> table = entry.baseFont.fallbackFontAssetTable ??= new List<TMP_FontAsset>();
			if (table.Count >= 2 && table[0] == first && table[1] == second) continue;

			table.Remove(first);
			table.Remove(second);
			table.Insert(0, first);
			table.Insert(1, second);
			changed = true;
		}

		if (!changed) return;

		// TMP는 대체 글꼴에서 찾은 글자를 기본 글꼴에 저장해 두므로, 비우지 않으면 이전 언어의 글자가 남음
		foreach (FontEntry entry in fonts)
			if (entry.baseFont != null) entry.baseFont.ReadFontAssetDefinition();
		foreach (TMP_FontAsset font in dependentFonts)
			if (font != null) font.ReadFontAssetDefinition();
	}
}
