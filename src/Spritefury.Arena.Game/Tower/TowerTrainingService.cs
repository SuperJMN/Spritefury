namespace Spritefury.Arena.Game.Tower;

public sealed record TowerTrainingCandidate(
    string Id,
    string ArchetypeId,
    string CombatantName,
    int SourceFloor,
    int? SourceStepNumber,
    TowerStepKind? SourceStepKind,
    bool IsFallback,
    BattleTeamMemberSetup Member);

public sealed record TowerTrainingEncounter(
    TowerRunState Run,
    BattleTeamSetup PlayerTeam,
    BattleTeamSetup RivalTeam,
    int Seed,
    IReadOnlyList<TowerTrainingCandidate> Candidates,
    TowerTrainingSession Session,
    int RoundNumber);

public enum TowerTrainingEndReason
{
    Checkpoint,
    Retired,
    Defeated,
    Completed,
}

public sealed record TowerTrainingSession(
    TowerRunState Run,
    BattleTeamSetup PlayerTeam,
    int NodeSeed,
    int SessionSeed,
    IReadOnlyList<TowerTrainingCandidate> Candidates,
    IReadOnlyList<TowerTrainingCandidate> RivalAgenda,
    int Victories,
    int LastReward,
    int Bank,
    BattleTeamCarryover PlayerCarryover,
    bool IsFinished)
{
    public bool CanStartNextRound => !IsFinished && Victories < TowerTrainingService.MaxVictories;

    public int NextRoundNumber => Victories + 1;

    public int Seed => SessionSeed;
}

public sealed record TowerTrainingResolution(
    TowerRunState Run,
    TowerBattleOutcome Outcome,
    int CoinsAwarded,
    TowerTrainingEndReason EndReason,
    int Victories,
    int LastReward,
    int Bank,
    int CoinsPaid,
    TowerTrainingSession Session);

public static class TowerTrainingService
{
    public const int RequiredConsecutiveDefeats = 2;
    public const int MaxVictories = 9;
    public const int VictoryCoins = 3;
    public static IReadOnlyList<int> RivalLevelOffsets { get; } = [-3, -2, -1, 0, 1, 1, 2, 2, 3];
    private const int BonusEveryVictories = 3;
    private const int BonusCoins = 1;

    public static bool CanStartTraining(TowerRunState run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return !run.IsCompleted
               && run.ConsecutiveDefeatsAtCurrentNode >= RequiredConsecutiveDefeats
               && run.DefeatStreakFloor == run.Floor
               && run.DefeatStreakStepIndex == run.StepIndex
               && GetCandidatesCore(run).Count > 0;
    }

    public static IReadOnlyList<TowerTrainingCandidate> GetCandidates(TowerRunState run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return CanStartTraining(run)
            ? GetCandidatesCore(run)
            : [];
    }

    public static TowerTrainingEncounter BeginTraining(TowerRunState run, int encounterSeed)
    {
        return BeginNextRound(StartSession(run, encounterSeed));
    }

    public static TowerTrainingEncounter BeginTraining(
        TowerRunState run,
        int encounterSeed,
        BattleTeamSetup? selectedPlayerTeam)
    {
        return BeginNextRound(StartSession(run, encounterSeed, selectedPlayerTeam));
    }

    public static TowerTrainingSession StartSession(
        TowerRunState run,
        int encounterSeed,
        BattleTeamSetup? selectedPlayerTeam = null)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (!CanStartTraining(run))
        {
            throw new InvalidOperationException("Tower training requires two consecutive defeats on the current tower node.");
        }

        var candidates = GetCandidatesCore(run);
        var playerTeam = ResolvePlayerTeam(run, selectedPlayerTeam);
        var nodeSeed = CombineSeed(run.Seed, run.Floor, run.StepIndex);
        var sessionSeed = CombineSeed(nodeSeed, encounterSeed);
        var agenda = BuildRivalAgenda(candidates, sessionSeed);
        return new TowerTrainingSession(
            run,
            playerTeam,
            nodeSeed,
            sessionSeed,
            candidates,
            agenda,
            Victories: 0,
            LastReward: 0,
            Bank: 0,
            BattleTeamCarryover.Empty,
            IsFinished: false);
    }

    public static TowerTrainingEncounter BeginNextRound(TowerTrainingSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!session.CanStartNextRound)
        {
            throw new InvalidOperationException("Tower training session has already finished.");
        }

        if (session.RivalAgenda.Count <= session.Victories)
        {
            throw new InvalidOperationException("Tower training cannot build a rival team for the current run.");
        }

        var roundSeed = CombineSeed(session.SessionSeed, session.Victories);
        var rival = session.RivalAgenda[session.Victories];
        var playerTeam = ApplyCarryoverLead(session.PlayerTeam, session.PlayerCarryover);
        var rivalMember = CreateRoundRivalMember(session, rival);
        return new TowerTrainingEncounter(
            session.Run,
            playerTeam,
            new BattleTeamSetup("rival", [rivalMember], rivalMember.ArchetypeId),
            roundSeed,
            session.Candidates,
            session,
            session.NextRoundNumber);
    }

    public static TowerTrainingResolution ResolveBattle(TowerRunState run, TowerBattleOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(run);
        var candidates = GetCandidatesCore(run);
        var nodeSeed = CombineSeed(run.Seed, run.Floor, run.StepIndex);
        return ResolveBattle(new TowerTrainingSession(
            run,
            run.PlayerTeam,
            nodeSeed,
            run.Seed,
            candidates,
            BuildRivalAgenda(candidates, run.Seed),
            Victories: 0,
            LastReward: 0,
            Bank: 0,
            BattleTeamCarryover.Empty,
            IsFinished: false), outcome);
    }

    public static TowerTrainingResolution ResolveBattle(
        TowerTrainingSession session,
        TowerBattleOutcome outcome,
        BattleTeamCarryover? playerCarryover = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        var previousCarryover = session.PlayerCarryover;
        session = playerCarryover is null ? session : session with { PlayerCarryover = playerCarryover };
        var run = session.Run;
        if (run.IsCompleted)
        {
            throw new InvalidOperationException("Tower run is already completed.");
        }

        if (session.IsFinished)
        {
            throw new InvalidOperationException("Tower training session has already finished.");
        }

        return outcome == TowerBattleOutcome.Victory
            ? ResolveVictory(session, previousCarryover)
            : ResolveDefeat(session, outcome);
    }

    public static TowerTrainingResolution Retire(TowerTrainingSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session.IsFinished)
        {
            throw new InvalidOperationException("Tower training session has already finished.");
        }

        return Finish(
            session,
            TowerBattleOutcome.Victory,
            TowerTrainingEndReason.Retired,
            coinsPaid: session.Bank);
    }

    public static int GetRewardForVictory(int victoryNumber)
    {
        if (victoryNumber < 1 || victoryNumber > MaxVictories)
        {
            throw new ArgumentOutOfRangeException(nameof(victoryNumber), "Training victory number is outside the session.");
        }

        return VictoryCoins + (victoryNumber % BonusEveryVictories == 0 ? BonusCoins : 0);
    }

    public static int GetDefeatPayout(int bank)
    {
        return Math.Max(0, bank) / 2;
    }

    private static TowerTrainingResolution ResolveVictory(
        TowerTrainingSession session,
        BattleTeamCarryover previousCarryover)
    {
        var victories = session.Victories + 1;
        var lastReward = GetRewardForVictory(victories);
        var bank = session.Bank + lastReward;
        var carryover = TowerTrainingCarryoverPolicy.AfterVictory(
            session.Run.Session,
            session.PlayerTeam,
            session.PlayerCarryover,
            previousCarryover);
        var updatedSession = session with
        {
            Victories = victories,
            LastReward = lastReward,
            Bank = bank,
            PlayerCarryover = carryover,
        };

        return victories < MaxVictories
            ? new TowerTrainingResolution(
                updatedSession.Run,
                TowerBattleOutcome.Victory,
                CoinsAwarded: 0,
                TowerTrainingEndReason.Checkpoint,
                updatedSession.Victories,
                updatedSession.LastReward,
                updatedSession.Bank,
                CoinsPaid: 0,
                updatedSession)
            : Finish(updatedSession, TowerBattleOutcome.Victory, TowerTrainingEndReason.Completed, coinsPaid: bank);
    }

    private static TowerTrainingResolution ResolveDefeat(TowerTrainingSession session, TowerBattleOutcome outcome)
    {
        return Finish(session, outcome, TowerTrainingEndReason.Defeated, GetDefeatPayout(session.Bank));
    }

    private static TowerTrainingResolution Finish(
        TowerTrainingSession session,
        TowerBattleOutcome outcome,
        TowerTrainingEndReason endReason,
        int coinsPaid)
    {
        var remainingDefeats = Math.Min(session.Run.ConsecutiveDefeatsAtCurrentNode, RequiredConsecutiveDefeats - 1);
        var updatedRun = session.Run with
        {
            Coins = session.Run.Coins + coinsPaid,
            ConsecutiveDefeatsAtCurrentNode = remainingDefeats,
            DefeatStreakFloor = remainingDefeats > 0 ? session.Run.Floor : null,
            DefeatStreakStepIndex = remainingDefeats > 0 ? session.Run.StepIndex : null,
        };
        var finishedSession = session with
        {
            Run = updatedRun,
            IsFinished = true,
        };

        return new TowerTrainingResolution(
            updatedRun,
            outcome,
            coinsPaid,
            endReason,
            finishedSession.Victories,
            finishedSession.LastReward,
            finishedSession.Bank,
            coinsPaid,
            finishedSession);
    }

    private static BattleTeamSetup ResolvePlayerTeam(TowerRunState run, BattleTeamSetup? selectedPlayerTeam)
    {
        if (selectedPlayerTeam is null)
        {
            return run.PlayerTeam;
        }

        var activeMembers = run.PlayerTeam.Members.ToDictionary(x => x.ArchetypeId, StringComparer.OrdinalIgnoreCase);
        if (selectedPlayerTeam.Members.Count != run.PlayerTeam.Members.Count
            || selectedPlayerTeam.Members.Any(member => !activeMembers.ContainsKey(member.ArchetypeId)))
        {
            throw new InvalidOperationException("Tower training selected team must match the current active tower roster.");
        }

        var orderedMembers = selectedPlayerTeam.Members
            .Select(member => activeMembers[member.ArchetypeId])
            .ToArray();
        return new BattleTeamSetup(
            run.PlayerTeam.SideId,
            orderedMembers,
            selectedPlayerTeam.InitialArchetypeId);
    }

    private static BattleTeamSetup ApplyCarryoverLead(BattleTeamSetup playerTeam, BattleTeamCarryover carryover)
    {
        var initial = carryover.PreferredLeadArchetypeId(playerTeam);
        if (string.IsNullOrWhiteSpace(initial)
            || string.Equals(initial, playerTeam.InitialArchetypeId, StringComparison.OrdinalIgnoreCase))
        {
            return playerTeam;
        }

        return new BattleTeamSetup(playerTeam.SideId, playerTeam.Members, initial);
    }

    private static BattleTeamMemberSetup CreateRoundRivalMember(TowerTrainingSession session, TowerTrainingCandidate rival)
    {
        var levelOverride = GetRivalLevelOverride(session);
        return levelOverride is null
            ? rival.Member
            : new BattleTeamMemberSetup(
                rival.Member.ArchetypeId,
                rival.Member.PresetId,
                levelOverride,
                rival.Member.SelectedTechniqueIds);
    }

    private static int? GetRivalLevelOverride(TowerTrainingSession session)
    {
        var levels = session.PlayerTeam.Members
            .Select(member => TowerShopService.GetCurrentLevel(session.Run, member))
            .OfType<int>()
            .ToArray();
        if (levels.Length == 0)
        {
            return null;
        }

        var averageLevel = (int)Math.Round(levels.Average(), MidpointRounding.AwayFromZero);
        var offset = RivalLevelOffsets[Math.Min(session.Victories, RivalLevelOffsets.Count - 1)];
        return Math.Clamp(averageLevel + offset, 1, TowerShopService.MaxLevel);
    }

    private static IReadOnlyList<TowerTrainingCandidate> GetCandidatesCore(TowerRunState run)
    {
        var candidates = new List<TowerTrainingCandidate>();
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        AddEncounteredCandidates(run, candidates, existing);
        AddCatalogCandidates(run, candidates, existing);
        if (candidates.Count < MaxVictories)
        {
            AddSafePoolCandidates(run, candidates, existing);
        }

        if (candidates.Count == 0 && run.Session.TowerCatalog is null)
        {
            AddLegacyFallbackCandidates(run, candidates, existing);
        }

        return candidates.ToArray();
    }

    private static void AddEncounteredCandidates(
        TowerRunState run,
        List<TowerTrainingCandidate> candidates,
        HashSet<string> existing)
    {
        foreach (var encountered in run.EncounteredRivals
                     .Where(encountered => encountered.Floor < run.Floor)
                     .GroupBy(encountered => encountered.ArchetypeId, StringComparer.OrdinalIgnoreCase)
                     .Select(group => group
                         .OrderByDescending(encountered => encountered.Floor)
                         .ThenByDescending(encountered => encountered.StepIndex)
                         .First()))
        {
            if (!existing.Add(encountered.ArchetypeId))
            {
                continue;
            }

            var archetype = run.Session.Pack.Ruleset.GetCombatantArchetype(encountered.ArchetypeId);
            candidates.Add(new TowerTrainingCandidate(
                $"training:encounter:{encountered.Floor}:{encountered.StepNumber}:{encountered.ArchetypeId}",
                encountered.ArchetypeId,
                archetype.GetDisplayName(run.Session.Locale),
                encountered.Floor,
                encountered.StepNumber,
                encountered.StepKind,
                IsFallback: false,
                encountered.Member));
        }
    }

    private static void AddCatalogCandidates(
        TowerRunState run,
        List<TowerTrainingCandidate> candidates,
        HashSet<string> existing)
    {
        var catalog = run.Session.TowerCatalog;
        if (catalog is null)
        {
            return;
        }

        var opponentsById = run.Opponents.ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
        foreach (var floor in catalog.Floors.Where(floor => floor.Floor < run.Floor).OrderBy(floor => floor.Floor))
        {
            foreach (var step in floor.Steps.OrderBy(step => step.StepIndex))
            {
                var stepKind = step.Kind ?? TryGetStepKind(run.Configuration, floor.Floor, step.StepIndex);
                foreach (var archetypeId in step.Pool)
                {
                    if (!existing.Add(archetypeId) || !opponentsById.TryGetValue(archetypeId, out var opponent))
                    {
                        continue;
                    }

                    candidates.Add(ToCatalogCandidate(run, opponent, floor.Floor, step.StepIndex, stepKind));
                }
            }
        }
    }

    private static void AddSafePoolCandidates(
        TowerRunState run,
        List<TowerTrainingCandidate> candidates,
        HashSet<string> existing)
    {
        var safePool = run.Session.TowerCatalog?.Training.SafePool ?? [];
        if (safePool.Count == 0)
        {
            return;
        }

        var opponentsById = run.Opponents.ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
        foreach (var archetypeId in safePool)
        {
            if (!existing.Add(archetypeId) || !opponentsById.TryGetValue(archetypeId, out var opponent))
            {
                continue;
            }

            candidates.Add(ToSafePoolCandidate(run, opponent));
            if (candidates.Count >= MaxVictories)
            {
                return;
            }
        }
    }

    private static void AddLegacyFallbackCandidates(
        TowerRunState run,
        List<TowerTrainingCandidate> candidates,
        HashSet<string> existing)
    {
        foreach (var opponent in run.Opponents)
        {
            if (!existing.Add(opponent.Id))
            {
                continue;
            }

            candidates.Add(ToSafePoolCandidate(run, opponent));
            if (candidates.Count >= run.PlayerTeam.Members.Count)
            {
                return;
            }
        }
    }

    private static TowerTrainingCandidate ToCatalogCandidate(
        TowerRunState run,
        CombatantOption opponent,
        int floor,
        int stepIndex,
        TowerStepKind stepKind)
    {
        return new TowerTrainingCandidate(
            $"training:catalog:{floor}:{stepIndex + 1}:{opponent.Id}",
            opponent.Id,
            opponent.DisplayName,
            floor,
            stepIndex + 1,
            stepKind,
            IsFallback: false,
            TowerRunService.CreateRivalTeamMember(run, opponent, floor, stepKind));
    }

    private static TowerTrainingCandidate ToSafePoolCandidate(TowerRunState run, CombatantOption opponent)
    {
        return new TowerTrainingCandidate(
            $"training:safe:{opponent.Id}",
            opponent.Id,
            opponent.DisplayName,
            SourceFloor: 1,
            SourceStepNumber: null,
            SourceStepKind: null,
            IsFallback: true,
            TowerRunService.CreateRivalTeamMember(run, opponent, floor: 1, TowerStepKind.Normal));
    }

    private static IReadOnlyList<TowerTrainingCandidate> BuildRivalAgenda(
        IReadOnlyList<TowerTrainingCandidate> candidates,
        int sessionSeed)
    {
        if (candidates.Count == 0)
        {
            return [];
        }

        var agenda = new List<TowerTrainingCandidate>(MaxVictories);
        string? lastArchetypeId = null;
        var cycleIndex = 0;
        while (agenda.Count < MaxVictories)
        {
            var cycleSeed = CombineSeed(sessionSeed, cycleIndex);
            var cycle = candidates
                .OrderBy(candidate => StableEncounterKey(cycleSeed, candidate.Id))
                .ThenBy(candidate => candidate.ArchetypeId, StringComparer.Ordinal)
                .ToList();

            if (cycle.Count > 1
                && lastArchetypeId is not null
                && string.Equals(cycle[0].ArchetypeId, lastArchetypeId, StringComparison.OrdinalIgnoreCase))
            {
                var swapIndex = cycle.FindIndex(candidate =>
                    !string.Equals(candidate.ArchetypeId, lastArchetypeId, StringComparison.OrdinalIgnoreCase));
                (cycle[0], cycle[swapIndex]) = (cycle[swapIndex], cycle[0]);
            }

            foreach (var candidate in cycle)
            {
                agenda.Add(candidate);
                lastArchetypeId = candidate.ArchetypeId;
                if (agenda.Count == MaxVictories)
                {
                    break;
                }
            }

            cycleIndex++;
        }

        return agenda;
    }

    private static TowerStepKind TryGetStepKind(TowerConfiguration configuration, int floor, int stepIndex)
    {
        return floor >= 1 && floor <= configuration.FloorCount && stepIndex >= 0 && stepIndex < configuration.StepsPerFloor
            ? configuration.StepKindFor(floor, stepIndex)
            : TowerStepKind.Normal;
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
