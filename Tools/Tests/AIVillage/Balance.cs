using System.Globalization;

// 마을 수치를 바꿔 가며 건물의 가치를 재는 실험. 기본값은 현재 게임의 수치다.
public static class Balance
{
    public static int[] MineBonus = { 210, 490, 840, 1260 };               // 테마 기본 수입에 더한다. 비우면(MineBonus=) 예전 공식 50*(L^2+L)
    public static int GoldIncome = 300;                    // 테마별 기본 일일 골드에 더하는 값
    public static int StartGold = 0;                     // 테마별 시작 골드에 더하는 값
    public static int[] Cost = { 100, 200, 400, 800 };
    public static int[] Armor = { 300, 600, 900, 1200 };
    public static float FarmStep = 1.2f;
    public static int Energy = 1;                        // 테마별 하루 기력과 최대 기력에 더하는 값
    public static int ForgeMin = 50, ForgeMax = 150;
    public static float NightBase = 1500, Growth = 1, Cap = 1, TreeHP = 1;  // Growth, Cap, TreeHP는 테마 값의 배율
    public static int[] Price = { 100, 200, 400, 700 }; // Common, Hero, Rare, Legendary
    // 상점 등장 확률: 표시 레벨 d에서 Base + Step*(d - Min), Min 미만이면 0
    public static int RareMin = 1, HeroMin = 1, LegendaryMin = 3;
    public static float RareBase = .07f, RareStep = .07f, HeroBase = .2f, HeroStep = .02f, LegendaryBase = .03f, LegendaryStep = .03f;
    // 상점 레벨당 낮 제안의 일반 가중치(50)를 줄이고 희귀(20)·영웅(30)에 더하는 값
    public static float OfferRare = 8, OfferHero = 0;
    public static float OfferLegendary = 6;             // 낮 제안의 전설 가중치
    // 날씨별(맑음,안개,폭풍) 첫날 밤 피해, 하루 증가량, 상한. 비우면 Theme 값에 위 배율을 곱한다.
    public static int[] NightT = { 1500, 1300, 2100 }, GrowthT = { 700, 550, 800 }, CapT = { 5000, 5000, 5500 };
    public static int ThemeOnly = -1;

    // Item=ID:비용,등급(C H R L),배율,회복,효과값  빈칸은 그대로 둔다. Remove=ID,ID는 목록에서 뺀다.
    private static void SetItem(string value)
    {
        var parts = value.Split(':'); var v = (parts[1] + ",,,,").Split(',');
        int i = Array.FindIndex(Game.Catalog, x => x.Id == parts[0]); var item = Game.Catalog[i];
        float F(string t, float old) => t == "" ? old : float.Parse(t, CultureInfo.InvariantCulture);
        Game.Catalog[i] = item with
        {
            Cost = (int)F(v[0], item.Cost), Class = v[1] == "" ? item.Class : (ItemClass)"CHRL".IndexOf(v[1][0]),
            Mult = F(v[2], item.Mult), Heal = F(v[3], item.Heal), Power = F(v[4], item.Power)
        };
    }

    public static void Set(string name, string value)
    {
        if (name == "Item") { SetItem(value); return; }
        if (name == "Remove") { var ids = value.Split(','); Game.Catalog = Game.Catalog.Where(i => !ids.Contains(i.Id)).ToArray(); return; }
        var field = typeof(Balance).GetField(name) ?? throw new ArgumentException(name);
        object v = value == "" ? null! : field.FieldType == typeof(int[]) ? value.Split(',').Select(int.Parse).ToArray()
            : field.FieldType == typeof(int) ? (object)int.Parse(value) : float.Parse(value, CultureInfo.InvariantCulture);
        field.SetValue(null, v);
    }

    // ban: 올리지 않을 건물(M F S A B, I는 상점 구매). opening: 첫날 밤에 먼저 올릴 건물 순서
    public static Action<Game, Side> Policy(AIVillageWeights w, string ban, string opening, string gift = "") => (g, s) =>
    {
        // gift: "밤:G골드", "밤:I아이템", "밤:B건물글자". 그날 밤 공짜로 받는다.
        if (gift != "" && g.Day == gift[0] - '0') Give(g, s, gift[2], gift[3..]);
        if (g.Day == 1)
            foreach (char c in opening)
            {
                var b = (AIVillageBuilding)"MFSAB".IndexOf(c);
                if (s.Level(b) < 4 && Cost[s.Level(b)] <= s.Gold) Policies.Upgrade(g, s, b);
            }
        var offer = g.ShopRoll(s.Levels[2]);
        while (true)
        {
            var state = Policies.Snapshot(g, s);
            float best = w.minRatio; int choice = -1;
            for (int i = 0; i < 5; i++)
            {
                int level = s.Levels[i];
                if (level >= 4 || Cost[level] > s.Gold || ban.Contains("MFSAB"[i])) continue;
                float ratio = AIVillagePlanner.UpgradeValue(state, (AIVillageBuilding)i, g.Rules, w) / Cost[level];
                if (ratio > best) { best = ratio; choice = i; }
            }
            for (int i = 0; i < offer.Count && !ban.Contains('I'); i++)
            {
                var item = offer[i];
                if (item.Price > s.Gold) continue;
                float ratio = AIVillagePlanner.ItemValue(state, new AIShopItem
                {
                    price = item.Price, plan = new AIPlanItem { cost = item.Cost, multiplier = item.Mult, treeHeal = item.Heal },
                    shieldGain = Policies.ShieldGain(g, s, item), held = s.Items.Count(x => x.Id == item.Id)
                }, g.Rules, w) / item.Price;
                if (ratio > best) { best = ratio; choice = 10 + i; }
            }
            if (choice < 0) break;
            if (choice < 10) Policies.Upgrade(g, s, (AIVillageBuilding)choice);
            else { Policies.Buy(s, offer[choice - 10]); offer.RemoveAt(choice - 10); }
        }
        if (g.Day == 1) s.NightLevels = (int[])s.Levels.Clone();
    };

    private static void Give(Game g, Side s, char kind, string what)
    {
        if (kind == 'G') s.Gold += int.Parse(what);
        else if (kind == 'I') { if (s.Items.Count < Game.Capacity) s.Items.Add(Game.Catalog.First(i => i.Id == what)); }
        else
        {
            var b = (AIVillageBuilding)"MFSAB".IndexOf(what[0]);
            if (s.Level(b) >= 4) return;
            s.Levels[(int)b]++;
            if (b == AIVillageBuilding.Mine) s.GoldIncome = g.Rules.goldIncome[s.Level(b)];
        }
    }

    // 인자: 판수 시드 [이름=값]... @파일은 한 줄에 하나씩 적은 인자 목록이다. A: ban= open= w.이름=값, B는 이름 앞에 b.
    // gift="밤:I아이템" 등으로 공짜 선물을 줘서 아이템·건물·골드의 가치를 비교할 수 있다.
    // 출력: 판수 승 무 마을로끝남 일수합 | A 최종레벨합 5개 | A 첫날밤레벨합 5개 | A지출 A구매 | A 마을HP비율합
    public static void Main(string[] args)
    {
        string[] ban = { "", "" }, open = { "", "" }, gift = { "", "" };
        object[] w = { AIVillageWeights.Default, AIVillageWeights.Default };
        foreach (string arg in args[2..].SelectMany(x => x.StartsWith('@') ? File.ReadAllLines(x[1..]) : new[] { x }))
        {
            var kv = arg.Split('=');
            int side = kv[0].StartsWith("b.") ? 1 : 0; string name = side == 1 ? kv[0][2..] : kv[0];
            if (name == "ban") ban[side] = kv[1];
            else if (name == "open") open[side] = kv[1];
            else if (name == "gift") gift[side] = kv[1];
            else if (name.StartsWith("w.")) typeof(AIVillageWeights).GetField(name[2..])!.SetValue(w[side], float.Parse(kv[1], CultureInfo.InvariantCulture));
            else Set(name, kv[1]);
        }
        var a = Policy((AIVillageWeights)w[0], ban[0], open[0], gift[0]); var b = Policy((AIVillageWeights)w[1], ban[1], open[1], gift[1]);
        int games = int.Parse(args[0]), seed = int.Parse(args[1]);
        var r = new double[18];
        for (int i = 0; i < games; i++)
        {
            var game = new Game(Theme.All[ThemeOnly >= 0 ? ThemeOnly : i / 2 % 3], new Random(seed + i / 2), i % 2, a, b);
            int winner = game.Play(out bool village); var s = game.Sides[0];
            r[0]++; if (winner == 0) r[1]++; if (winner < 0) r[2]++; if (village) r[3]++; r[4] += game.Day;
            for (int k = 0; k < 5; k++) { r[5 + k] += s.Levels[k]; r[10 + k] += s.NightLevels[k]; }
            r[15] += s.Spent; r[16] += s.Bought; r[17] += Math.Max(0, s.HP) / game.Theme.VillageHP;
        }
        if (Environment.GetEnvironmentVariable("USED") == "1")
        { Console.WriteLine(string.Join(" ", Side.Used.OrderBy(x => x.Key).Select(x => $"{x.Key}:{(float)x.Value / games / 2:F2}"))); return; }
        Console.WriteLine(string.Join(" ", r.Select(x => x.ToString(CultureInfo.InvariantCulture))));
    }
}
