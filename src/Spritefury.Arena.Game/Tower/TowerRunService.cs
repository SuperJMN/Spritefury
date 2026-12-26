namespace Spritefury.Arena.Game.Tower;

public enum TowerStepKind
{
    Normal,
    Elite,
    Boss,
}

public enum TowerBattleOutcome
{
    Victory,
    Defeat,
    Draw,
    Forfeit,
}

public enum TowerBattleSide
{
    Player,
    Rival,
}

public sealed record TowerBattleParticipantSummary(
    string ArchetypeId,
    string DisplayName,
    TowerBattleSide Side,
    bool IsDefeated,
    int CurrentHealth,
    int MaximumHealth,
    bool Contributed = false);

public sealed record TowerBattleSummary(
    TowerBattleOutcome Outcome,
    int TurnCount,
    IReadOnlyList<TowerBattleParticipantSummary> Participants)
{
    public IReadOnlyList<TowerBattleParticipantSummary> PlayerParticipants =>
        Participants.Where(x => x.Side == TowerBattleSide.Player).ToArray();

    public IReadOnlyList<TowerBattleParticipantSummary> RivalParticipants =>
        Participants.Where(x => x.Side == TowerBattleSide.Rival).ToArray();

    public IReadOnlyList<string> DefeatedRivalArchetypeIds =>
        RivalParticipants
            .Where(x => x.IsDefeated)
            .Select(x => x.ArchetypeId)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    public int SurvivingPlayerCount => PlayerParticipants.Count(x => !x.IsDefeated);

    public int DefeatedPlayerCount => PlayerParticipants.Count(x => x.IsDefeated);

    public static TowerBattleSummary FromOutcome(TowerBattleOutcome outcome)
    {
        return new TowerBattleSummary(outcome, TurnCount: 0, Participants: []);
    }
}

public sealed record TowerConfiguration
{
    public TowerConfiguration(int floorCount = 20, int stepsPerFloor = 3)
    {
        if (floorCount < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(floorCount), "Tower needs at least one floor.");
        }

        if (stepsPerFloor < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(stepsPerFloor), "Tower needs at least one step per floor.");
        }

        FloorCount = floorCount;
        StepsPerFloor = stepsPerFloor;
    }

    public int FloorCount { get; }

    public int StepsPerFloor { get; }

    public TowerStepKind StepKindFor(int stepIndex)
    {
        return StepKindFor(floor: 1, stepIndex);
    }

    public TowerStepKind StepKindFor(int floor, int stepIndex)
    {
        if (stepIndex < 0 || stepIndex >= StepsPerFloor)
        {
            throw new ArgumentOutOfRangeException(nameof(stepIndex), "Step index is outside the tower floor.");
        }

        if (floor < 1 || floor > FloorCount)
        {
            throw new ArgumentOutOfRangeException(nameof(floor), "Floor is outside the tower.");
        }

        if (stepIndex == StepsPerFloor - 1)
        {
            return TowerStepKind.Boss;
        }

        var nonBossSteps = StepsPerFloor - 1;
        var eliteCount = FloorCount > 1
            ? (floor - 1) * nonBossSteps / (FloorCount - 1)
            : nonBossSteps;

        return stepIndex < nonBossSteps - eliteCount
            ? TowerStepKind.Normal
            : TowerStepKind.Elite;
    }
}

public sealed record TowerRunState(
    LoadedPackSession Session,
    BattleTeamSetup PlayerTeam,
    IReadOnlyList<CombatantOption> Opponents,
    int Floor,
    int StepIndex,
    int Seed,
    int Coins,
    int CurrentWinStreak,
    int BestWinStreak,
    int EncounterCount,
    int DefeatCount,
    bool IsCompleted,
    TowerConfiguration Configuration)
{
    public int StepNumber => StepIndex + 1;

    public TowerStepKind CurrentStepKind => Configuration.StepKindFor(Floor, StepIndex);

    public IReadOnlyList<BattleTeamMemberSetup> ReserveMembers { get; init; } = [];

    public IReadOnlyList<TowerEncounteredRival> EncounteredRivals { get; init; } = [];

    public IReadOnlyList<BattleTeamMemberSetup> ActiveEncounterRivals { get; init; } = [];

    public int ConsecutiveDefeatsAtCurrentNode { get; init; }

    public int? DefeatStreakFloor { get; init; }

    public int? DefeatStreakStepIndex { get; init; }
}

public sealed record TowerEncounteredRival(
    int Floor,
    int StepIndex,
    TowerStepKind StepKind,
    BattleTeamMemberSetup Member)
{
    public int StepNumber => StepIndex + 1;

    public string ArchetypeId => Member.ArchetypeId;
}

public sealed record TowerEncounter(
    TowerRunState Run,
    BattleTeamSetup PlayerTeam,
    BattleTeamSetup RivalTeam,
    int Seed,
    TowerStepKind StepKind);

public sealed record TowerBattleResolution(
    TowerRunState Run,
    TowerBattleOutcome Outcome,
    int CoinsAwarded,
    int BaseCoins,
    int StreakBonus,
    bool Advanced,
    TowerBattleSummary Summary)
{
    public IReadOnlyList<TowerMasteryProgression> MasteryProgressions { get; init; } = [];
}

public static class TowerRunService
{
    public const int CombatTeamSize = 3;
    public const int NormalVictoryCoins = 5;
    public const int EliteVictoryCoins = 9;
    public const int BossVictoryCoins = 16;
    public const int DefeatConsolationCoins = 2;
    private const int MaxStreakBonusCoins = 5;
    private const int MaxEnemyLevel = 100;

    public static TowerRunState Start(
        LoadedPackSession session,
        BattleTeamSetup playerTeam,
        int seed = 0,
        TowerConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(playerTeam);
        EnsurePlayable(session);

        if (playerTeam.Members.Count > CombatTeamSize)
        {
            throw new InvalidOperationException($"Tower combat team can contain at most {CombatTeamSize} combatants.");
        }

        foreach (var member in playerTeam.Members)
        {
            if (!session.Combatants.Any(x => string.Equals(x.Id, member.ArchetypeId, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException($"Combatant '{member.ArchetypeId}' is not available.");
            }
        }

        var playerIds = playerTeam.ArchetypeIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var opponents = session.Combatants
            .Where(x => !playerIds.Contains(x.Id))
            .OrderBy(x => StableEncounterKey(seed, x.Id))
            .ThenBy(x => x.Id, StringComparer.Ordinal)
            .ToArray();

        if (opponents.Length < playerTeam.Members.Count)
        {
            throw new InvalidOperationException($"Tower needs at least {playerTeam.Members.Count} available rival combatant(s).");
        }

        return new TowerRunState(
            session,
            playerTeam,
            opponents,
            Floor: 1,
            StepIndex: 0,
            seed,
            Coins: 0,
            CurrentWinStreak: 0,
            BestWinStreak: 0,
            EncounterCount: 0,
            DefeatCount: 0,
            IsCompleted: false,
            configuration ?? new TowerConfiguration());
    }

    public static TowerRunState Start(LoadedPackSession session, string playerArchetypeId, int seed = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(playerArchetypeId);
        return Start(session, new BattleTeamSetup("player", [playerArchetypeId], playerArchetypeId), seed);
    }

    public static bool CanBeginEncounter(TowerRunState run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return !run.IsCompleted
               && run.PlayerTeam.Members.Count <= CombatTeamSize
               && run.Opponents.Count >= run.PlayerTeam.Members.Count;
    }

    public static TowerEncounter BeginEncounter(TowerRunState run, int encounterSeed)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (run.IsCompleted)
        {
            throw new InvalidOperationException("Tower run is already completed.");
        }

        if (!CanBeginEncounter(run))
        {
            throw new InvalidOperationException("Tower cannot build a rival team for the current encounter.");
        }

        var combinedSeed = CombineSeed(run.Seed, encounterSeed, run.Floor, run.StepIndex, run.EncounterCount);
        var rivals = SelectRivalCombatants(run, combinedSeed)
            .Select(combatant => ToTeamMember(run, combatant))
            .ToArray();

        if (rivals.Length != run.PlayerTeam.Members.Count)
        {
            throw new InvalidOperationException("Tower cannot build a rival team for the current encounter.");
        }

        var updatedRun = run with
        {
            EncounterCount = run.EncounterCount + 1,
            ActiveEncounterRivals = rivals,
        };
        return new TowerEncounter(
            updatedRun,
            updatedRun.PlayerTeam,
            new BattleTeamSetup("rival", rivals, rivals[0].ArchetypeId),
            combinedSeed,
            updatedRun.CurrentStepKind);
    }

    public static TowerBattleResolution ResolveBattle(TowerEncounter encounter, TowerBattleOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(encounter);
        return ResolveBattle(encounter, TowerBattleSummary.FromOutcome(outcome));
    }

    public static TowerBattleResolution ResolveBattle(TowerEncounter encounter, TowerBattleSummary summary)
    {
        ArgumentNullException.ThrowIfNull(encounter);
        return ResolveBattleCore(encounter.Run, summary, encounter.RivalTeam.Members);
    }

    public static TowerBattleResolution ResolveBattle(TowerRunState run, TowerBattleOutcome outcome)
    {
        return ResolveBattle(run, TowerBattleSummary.FromOutcome(outcome));
    }

    public static TowerBattleResolution ResolveBattle(TowerRunState run, TowerBattleSummary summary)
    {
        ArgumentNullException.ThrowIfNull(run);
        return ResolveBattleCore(run, summary, run.ActiveEncounterRivals);
    }

    private static TowerBattleResolution ResolveBattleCore(
        TowerRunState run,
        TowerBattleSummary summary,
        IReadOnlyList<BattleTeamMemberSetup> encounterRivals)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(summary);
        if (run.IsCompleted)
        {
            throw new InvalidOperationException("Tower run is already completed.");
        }

        var recordedRivals = SelectDefeatedRivalsToRecord(summary, encounterRivals);
        var updatedEncounteredRivals = recordedRivals.Count > 0
            ? AppendEncounteredRivals(run, recordedRivals)
            : run.EncounteredRivals;

        return summary.Outcome switch
        {
            TowerBattleOutcome.Victory => ResolveVictory(run, summary, updatedEncounteredRivals),
            TowerBattleOutcome.Defeat => ResolveNonVictory(run, summary, updatedEncounteredRivals),
            TowerBattleOutcome.Draw => ResolveNonVictory(run, summary, updatedEncounteredRivals),
            TowerBattleOutcome.Forfeit => ResolveForfeit(run, summary),
            _ => throw new ArgumentOutOfRangeException(nameof(summary), summary.Outcome, "Unsupported tower battle outcome."),
        };
    }

    public static TowerRunState CompleteFloor(TowerRunState run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return ResetCurrentNodeDefeatStreak(run with
        {
            Floor = Math.Min(run.Configuration.FloorCount, run.Floor + 1),
            StepIndex = 0,
        });
    }

    internal static BattleTeamMemberSetup CreateRivalTeamMember(
        TowerRunState run,
        CombatantOption combatant,
        int? floor = null,
        TowerStepKind? stepKind = null)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(combatant);
        var presetId = combatant.Presets.FirstOrDefault()?.Id;
        return new BattleTeamMemberSetup(
            combatant.Id,
            presetId,
            RivalLevelOverride(run, floor, stepKind));
    }

    private static TowerBattleResolution ResolveVictory(
        TowerRunState run,
        TowerBattleSummary summary,
        IReadOnlyList<TowerEncounteredRival> encounteredRivals)
    {
        var nextStreak = run.CurrentWinStreak + 1;
        var streakBonus = Math.Min(Math.Max(0, nextStreak - 1), MaxStreakBonusCoins);
        var baseCoins = BaseCoinsFor(run.CurrentStepKind);
        var coinsAwarded = baseCoins + streakBonus;
        var bestStreak = Math.Max(run.BestWinStreak, nextStreak);

        var (updatedPlayerTeam, masteryProgressions) = TowerMasteryService.ApplyVictoryProgression(run, summary);

        var completed = run.CurrentStepKind == TowerStepKind.Boss && run.Floor >= run.Configuration.FloorCount;
        var nextRun = completed
            ? run with
            {
                PlayerTeam = updatedPlayerTeam,
                Coins = run.Coins + coinsAwarded,
                CurrentWinStreak = nextStreak,
                BestWinStreak = bestStreak,
                IsCompleted = true,
                EncounteredRivals = encounteredRivals,
                ActiveEncounterRivals = [],
            }
            : Advance(run) with
            {
                PlayerTeam = updatedPlayerTeam,
                Coins = run.Coins + coinsAwarded,
                CurrentWinStreak = nextStreak,
                BestWinStreak = bestStreak,
                EncounteredRivals = encounteredRivals,
                ActiveEncounterRivals = [],
            };
        nextRun = ResetCurrentNodeDefeatStreak(nextRun);

        return new TowerBattleResolution(nextRun, TowerBattleOutcome.Victory, coinsAwarded, baseCoins, streakBonus, Advanced: true, Summary: summary)
        {
            MasteryProgressions = masteryProgressions,
        };
    }

    private static TowerBattleResolution ResolveNonVictory(
        TowerRunState run,
        TowerBattleSummary summary,
        IReadOnlyList<TowerEncounteredRival> encounteredRivals)
    {
        var sameNode = run.DefeatStreakFloor == run.Floor
                       && run.DefeatStreakStepIndex == run.StepIndex;
        var nextRun = run with
        {
            Coins = run.Coins + DefeatConsolationCoins,
            CurrentWinStreak = 0,
            DefeatCount = run.DefeatCount + 1,
            ConsecutiveDefeatsAtCurrentNode = sameNode ? run.ConsecutiveDefeatsAtCurrentNode + 1 : 1,
            DefeatStreakFloor = run.Floor,
            DefeatStreakStepIndex = run.StepIndex,
            EncounteredRivals = encounteredRivals,
            ActiveEncounterRivals = [],
        };

        return new TowerBattleResolution(nextRun, summary.Outcome, DefeatConsolationCoins, BaseCoins: 0, StreakBonus: 0, Advanced: false, Summary: summary);
    }

    private static TowerBattleResolution ResolveForfeit(TowerRunState run, TowerBattleSummary summary)
    {
        var nextRun = ResetCurrentNodeDefeatStreak(run with
        {
            StepIndex = Math.Max(0, run.StepIndex - 1),
            CurrentWinStreak = 0,
            DefeatCount = run.DefeatCount + 1,
            ActiveEncounterRivals = [],
        });

        return new TowerBattleResolution(nextRun, TowerBattleOutcome.Forfeit, CoinsAwarded: 0, BaseCoins: 0, StreakBonus: 0, Advanced: false, Summary: summary);
    }

    private static IReadOnlyList<BattleTeamMemberSetup> SelectDefeatedRivalsToRecord(
        TowerBattleSummary summary,
        IReadOnlyList<BattleTeamMemberSetup> encounterRivals)
    {
        if (encounterRivals.Count == 0 || summary.Outcome == TowerBattleOutcome.Forfeit)
        {
            return [];
        }

        if (summary.Outcome == TowerBattleOutcome.Victory && summary.Participants.Count == 0)
        {
            return encounterRivals;
        }

        if (summary.DefeatedRivalArchetypeIds.Count == 0)
        {
            return [];
        }

        var defeatedIds = summary.DefeatedRivalArchetypeIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return encounterRivals
            .Where(rival => defeatedIds.Contains(rival.ArchetypeId))
            .ToArray();
    }

    private static TowerRunState Advance(TowerRunState run)
    {
        return run.CurrentStepKind == TowerStepKind.Boss
            ? run with { Floor = run.Floor + 1, StepIndex = 0 }
            : run with { StepIndex = run.StepIndex + 1 };
    }

    private static int BaseCoinsFor(TowerStepKind stepKind)
    {
        return stepKind switch
        {
            TowerStepKind.Normal => NormalVictoryCoins,
            TowerStepKind.Elite => EliteVictoryCoins,
            TowerStepKind.Boss => BossVictoryCoins,
            _ => throw new ArgumentOutOfRangeException(nameof(stepKind), stepKind, "Unsupported tower step kind."),
        };
    }

    private static BattleTeamMemberSetup ToTeamMember(TowerRunState run, CombatantOption combatant)
    {
        return CreateRivalTeamMember(run, combatant);
    }

    private static IReadOnlyList<CombatantOption> SelectRivalCombatants(TowerRunState run, int combinedSeed)
    {
        var teamSize = run.PlayerTeam.Members.Count;
        var towerStep = run.Session.TowerCatalog?.FindFloor(run.Floor)?.GetStep(run.StepIndex);
        if (towerStep?.Pool.Count is not > 0)
        {
            return StableOrder(run.Opponents, combinedSeed)
                .Take(teamSize)
                .ToArray();
        }

        var opponentsById = run.Opponents.ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
        var themed = towerStep.Pool
            .Select(id => opponentsById.TryGetValue(id, out var combatant) ? combatant : null)
            .Where(x => x is not null)
            .Cast<CombatantOption>()
            .DistinctBy(x => x.Id, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (themed.Length >= teamSize)
        {
            return StableOrder(themed, combinedSeed)
                .Take(teamSize)
                .ToArray();
        }

        var themedIds = themed.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return StableOrder(themed, combinedSeed)
            .Concat(StableOrder(run.Opponents.Where(x => !themedIds.Contains(x.Id)), combinedSeed))
            .Take(teamSize)
            .ToArray();
    }

    private static IOrderedEnumerable<CombatantOption> StableOrder(
        IEnumerable<CombatantOption> combatants,
        int seed)
    {
        return combatants
            .OrderBy(x => StableEncounterKey(seed, x.Id))
            .ThenBy(x => x.Id, StringComparer.Ordinal);
    }

    private static IReadOnlyList<TowerEncounteredRival> AppendEncounteredRivals(
        TowerRunState run,
        IReadOnlyList<BattleTeamMemberSetup> rivals)
    {
        return run.EncounteredRivals
            .Concat(rivals.Select(member => new TowerEncounteredRival(
                run.Floor,
                run.StepIndex,
                run.CurrentStepKind,
                member)))
            .ToArray();
    }

    private static int? RivalLevelOverride(
        TowerRunState run,
        int? floor = null,
        TowerStepKind? stepKind = null)
    {
        var derivation = run.Session.Pack.Ruleset.StatDerivation;
        if (derivation is null)
        {
            return null;
        }

        var floorIndex = (floor ?? run.Floor) - 1;
        var baseLevel = run.Configuration.FloorCount <= 1
            ? derivation.DefaultLevel
            : derivation.DefaultLevel + floorIndex * (MaxEnemyLevel - derivation.DefaultLevel) / (run.Configuration.FloorCount - 1);
        var stepBonus = (stepKind ?? run.CurrentStepKind) switch
        {
            TowerStepKind.Elite => 1,
            TowerStepKind.Boss => 2,
            _ => 0,
        };

        return Math.Clamp(baseLevel + stepBonus, 1, MaxEnemyLevel);
    }

    internal static TowerRunState ResetCurrentNodeDefeatStreak(TowerRunState run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return run with
        {
            ConsecutiveDefeatsAtCurrentNode = 0,
            DefeatStreakFloor = null,
            DefeatStreakStepIndex = null,
        };
    }

    private static void EnsurePlayable(LoadedPackSession session)
    {
        if (!session.IsPlayable)
        {
            throw new InvalidOperationException("Loaded pack session is not playable.");
        }
    }

    private static int CombineSeed(params int[] values)
    {
        unchecked
        {
            var hash = 17;
            foreach (var value in values)
            {
                hash = (hash * 397) ^ value;
            }

            return hash;
        }
    }

    private static int StableEncounterKey(int seed, string id)
    {
        unchecked
        {
            var hash = seed;
            foreach (var character in id)
            {
                hash = (hash * 397) ^ character;
            }

            return hash;
        }
    }
}
