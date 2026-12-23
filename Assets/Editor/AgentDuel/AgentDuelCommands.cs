using System;
using System.Threading.Tasks;
using Unity.Pipeline.Commands;
using UnityEditor;

//`unity command duel <이름>`으로 호출하는 명령. 모든 명령은 그동안의 사건과 현재 상태를 출력한다.
internal static class AgentDuelCommands
{
    private const string Group = "duel";
    //한 번의 호출이 끊기지 않도록 CLI 제한 시간보다 짧게 기다린다. 아직 대기 중이면 wait를 다시 호출한다.
    private const double MaxWait = 45d;

    [CliGroupCommand(Group, "AI 모드 대전을 시작한다. 전적과 보상은 기록하지 않는다.", Effect = CommandEffect.Additive)]
    internal static ExitCode Start(CommandContext cmd, [CliArg("speed", "게임 배속(1~20)")] float speed = AgentDuel.DefaultSpeed)
    {
        AgentDuel.ResetAuto();
        AgentDuel.Start(speed);
        cmd.Result.Write("Play Mode 진입 중. duel wait로 첫 차례를 기다리세요.");
        return ExitCode.Success;
    }

    [CliGroupCommand(Group, "내장 봇이 플레이어를 맡아 경기를 자동으로 진행한다. 경기 중에 호출하면 이어서 맡는다.", Effect = CommandEffect.Additive)]
    internal static ExitCode Auto(CommandContext cmd, [CliArg("matches", "연속으로 진행할 경기 수")] int matches = 1,
        [CliArg("until-tree", "나무 체력이 이 값 이하가 되면 멈추고 조작을 넘긴다. 0이면 끝까지")] int untilTree = 0,
        [CliArg("speed", "게임 배속(1~20). 새 경기를 시작할 때만 적용")] float speed = AgentDuel.DefaultSpeed)
    {
        AgentDuel.StartAuto(matches, untilTree, speed);
        cmd.Result.Write("자동 진행 중. duel wait로 결과를 기다리세요.");
        return ExitCode.Success;
    }

    [CliGroupCommand(Group, "내 턴 전체를 한 번에 처리한다. 제안 선택 → 아이템 사용 → 공격 순서.", Effect = CommandEffect.Additive)]
    internal static async Task<ExitCode> Turn(CommandContext cmd, [CliArg("attack", "게이지 위치 0~100")] float attack,
        [CliArg("pick", "받을 아이템 ID")] string pick = null,
        [CliArg("use", "사용할 아이템 ID 또는 슬롯 번호(쉼표로 구분)")] string use = null,
        [CliArg("sacrifice", "제물로 쓸 아이템 ID 또는 슬롯 번호")] string sacrifice = null,
        [CliArg("error", "게이지 조작 오차(±)")] float error = 5f)
    {
        if (!string.IsNullOrEmpty(pick)) AgentDuel.PickOffer(pick);
        foreach (string item in Split(use)) await UseItem(cmd, AgentDuel.ResolveSlot(item), sacrifice);
        AgentDuel.Attack(attack, error);
        return await Finish(cmd, NextDecision);
    }

    [CliGroupCommand(Group, "마을 전체를 한 번에 처리하고 다음 차례까지 기다린다.", Effect = CommandEffect.Additive)]
    internal static Task<ExitCode> Village(CommandContext cmd, [CliArg("upgrade", "올릴 건물(쉼표로 구분)")] string upgrade = null)
    {
        foreach (string building in Split(upgrade)) AgentDuel.Upgrade((VillageType)Enum.Parse(typeof(VillageType), building.Trim(), true));
        AgentDuel.LeaveVillage();
        return Finish(cmd, NextDecision);
    }

    [CliGroupCommand(Group, "대전을 끝내고 Play Mode를 종료한다.", Effect = CommandEffect.Additive)]
    internal static ExitCode Stop(CommandContext cmd)
    {
        AgentDuel.Stop();
        cmd.Result.Write("종료");
        return ExitCode.Success;
    }

    [CliGroupCommand(Group, "내가 행동할 차례나 경기 종료까지 기다린다.", Effect = CommandEffect.ReadOnly)]
    internal static Task<ExitCode> Wait(CommandContext cmd) => Finish(cmd, NextDecision);

    [CliGroupCommand(Group, "현재 상태를 출력한다.", Effect = CommandEffect.ReadOnly)]
    internal static Task<ExitCode> State(CommandContext cmd) => Finish(cmd, () => true);

    [CliGroupCommand(Group, "제안된 아이템 하나를 받는다.", Effect = CommandEffect.Additive)]
    internal static Task<ExitCode> Pick(CommandContext cmd, [CliArg("item", "아이템 ID")] string item)
    {
        AgentDuel.PickOffer(item);
        return Finish(cmd, null);
    }

    [CliGroupCommand(Group, "인벤토리 아이템을 사용한다.", Effect = CommandEffect.Additive)]
    internal static async Task<ExitCode> Use(CommandContext cmd, [CliArg("slot", "슬롯 번호")] int slot,
        [CliArg("sacrifice", "제물로 쓸 아이템 ID 또는 슬롯 번호")] string sacrifice = null)
    {
        await UseItem(cmd, slot, sacrifice);
        return await Finish(cmd, null);
    }

    [CliGroupCommand(Group, "제물 바치기의 제물을 고른다.", Effect = CommandEffect.Additive)]
    internal static Task<ExitCode> Sacrifice(CommandContext cmd, [CliArg("slot", "슬롯 번호")] int slot)
    {
        if (!AgentDuel.SacrificeOpen) throw new InvalidOperationException("제물을 고르는 중이 아닙니다.");
        AgentDuel.Sacrifice(slot);
        return Finish(cmd, null);
    }

    [CliGroupCommand(Group, "락픽으로 AI의 아이템을 훔친다. 성공 확률은 게임 AI와 같다.", Effect = CommandEffect.Additive)]
    internal static Task<ExitCode> Steal(CommandContext cmd, [CliArg("slot", "AI 인벤토리 슬롯 번호")] int slot)
    {
        AgentDuel.Steal(slot);
        return Finish(cmd, null);
    }

    [CliGroupCommand(Group, "나무를 때려 턴을 마치고 다음 차례까지 기다린다.", Effect = CommandEffect.Additive)]
    internal static Task<ExitCode> Attack(CommandContext cmd, [CliArg("ratio", "게이지 위치. 0=최소, 100=최대 데미지")] float ratio,
        [CliArg("error", "게이지 조작 오차(±)")] float error = 5f)
    {
        AgentDuel.Attack(ratio, error);
        return Finish(cmd, NextDecision);
    }

    [CliGroupCommand(Group, "마을 건물을 올린다.", Effect = CommandEffect.Additive)]
    internal static Task<ExitCode> Upgrade(CommandContext cmd, [CliArg("building", "Mine, Forge, Shop, Farm, Barrier")] VillageType building)
    {
        AgentDuel.Upgrade(building);
        return Finish(cmd, null);
    }

    [CliGroupCommand(Group, "상점을 열거나(무료) 새로고침한다(유료).", Effect = CommandEffect.Additive)]
    internal static async Task<ExitCode> Shop(CommandContext cmd, [CliArg("reload", "새로고침")] bool reload = false)
    {
        AgentDuel.OpenShop(reload);
        await Until(cmd, () => AgentDuel.ShopReady, 5d);
        return await Finish(cmd, null);
    }

    [CliGroupCommand(Group, "상점 아이템을 산다.", Effect = CommandEffect.Additive)]
    internal static Task<ExitCode> Buy(CommandContext cmd, [CliArg("item", "아이템 ID")] string item)
    {
        AgentDuel.Buy(item);
        return Finish(cmd, null);
    }

    [CliGroupCommand(Group, "마을을 마치고 다음 차례까지 기다린다.", Effect = CommandEffect.Additive)]
    internal static Task<ExitCode> Ready(CommandContext cmd)
    {
        AgentDuel.LeaveVillage();
        return Finish(cmd, NextDecision);
    }

    private static string[] Split(string value) =>
        string.IsNullOrEmpty(value) ? Array.Empty<string>() : value.Split(',', StringSplitOptions.RemoveEmptyEntries);

    private static async Task UseItem(CommandContext cmd, int slot, string sacrifice)
    {
        int uid = AgentDuel.UseItem(slot);
        await Until(cmd, () => !AgentDuel.HasUid(uid) && (!AgentDuel.AwaitingSacrifice || AgentDuel.SacrificeOpen), 5d);
        if (!AgentDuel.AwaitingSacrifice) return;
        if (string.IsNullOrEmpty(sacrifice)) throw new ArgumentException("제물이 필요합니다. duel sacrifice --slot N으로 고르세요.");
        AgentDuel.Sacrifice(AgentDuel.ResolveSlot(sacrifice));
        await Until(cmd, () => !AgentDuel.SacrificeOpen, 1d);
    }

    //자동 진행 중에는 봇이 조작을 넘기거나 모든 경기가 끝날 때까지 기다린다.
    private static bool NextDecision() => !AgentDuel.AutoRunning &&
        AgentDuel.CurrentPhase() is AgentDuel.Phase.MyTurn or AgentDuel.Phase.Village or AgentDuel.Phase.Over or AgentDuel.Phase.Idle;

    //condition이 없으면 프로퍼티가 반영될 만큼만 기다린다.
    private static async Task<ExitCode> Finish(CommandContext cmd, Func<bool> condition)
    {
        if (condition == null) await Until(cmd, () => false, 0.1d);
        else await Until(cmd, condition, MaxWait);
        cmd.Result.Write(AgentDuel.Describe());
        return ExitCode.Success;
    }

    private static async Task Until(CommandContext cmd, Func<bool> condition, double seconds)
    {
        double end = EditorApplication.timeSinceStartup + seconds;
        while (!condition() && EditorApplication.timeSinceStartup < end)
        {
            await Task.Yield();
            cmd.CancellationToken.ThrowIfCancellationRequested();
        }
    }
}
