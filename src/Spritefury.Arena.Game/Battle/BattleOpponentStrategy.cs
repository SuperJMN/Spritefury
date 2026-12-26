using SuppaBattle.Core;
using SuppaBattle.Scripting;

namespace Spritefury.Arena.Game.Battle;

public interface IBattleOpponentStrategy
{
    BattleCommand ChooseCommand(BattleDecisionContext context);

    string ChooseReplacement(BattleDecisionContext context);
}

public sealed record BattleDecisionContext(
    LoadedPackSession Session,
    NormalBattleSetup Setup,
    NormalBattleSideSetup ActingSide,
    NormalBattleSideSetup OpposingSide,
    int Seed,
    BattleAiMemory? Memory = null);

public sealed record BattleAiProfile(
    int LookaheadDepth,
    int SimulationSeeds,
    int CandidateCommandLimit,
    int OpponentCommandLimit,
    decimal NearBestTolerance,
    decimal WinScore,
    decimal TeamHealthWeight,
    decimal ActiveHealthWeight,
    decimal DefeatedCombatantPenalty,
    decimal ActiveDefeatedPenalty,
    decimal SwitchPenalty,
    decimal RecentSwitchPenalty,
    decimal RedundantTokenPenalty,
    decimal RedundantStatStagePenalty,
    decimal StatStageWeight)
{
    public static BattleAiProfile Casual { get; } = new(
        LookaheadDepth: 1,
        SimulationSeeds: 1,
        CandidateCommandLimit: 4,
        OpponentCommandLimit: 3,
        NearBestTolerance: 14m,
        WinScore: 100_000m,
        TeamHealthWeight: 7m,
        ActiveHealthWeight: 2m,
        DefeatedCombatantPenalty: 550m,
        ActiveDefeatedPenalty: 250m,
        SwitchPenalty: 8m,
        RecentSwitchPenalty: 40m,
        RedundantTokenPenalty: 90m,
        RedundantStatStagePenalty: 70m,
        StatStageWeight: 4m);

    public static BattleAiProfile FairTense { get; } = new(
        LookaheadDepth: 2,
        SimulationSeeds: 2,
        CandidateCommandLimit: 4,
        OpponentCommandLimit: 3,
        NearBestTolerance: 8m,
        WinScore: 100_000m,
        TeamHealthWeight: 8m,
        ActiveHealthWeight: 2m,
        DefeatedCombatantPenalty: 600m,
        ActiveDefeatedPenalty: 300m,
        SwitchPenalty: 4m,
        RecentSwitchPenalty: 70m,
        RedundantTokenPenalty: 130m,
        RedundantStatStagePenalty: 100m,
        StatStageWeight: 5m);

    public static BattleAiProfile Tactical { get; } = new(
        LookaheadDepth: 2,
        SimulationSeeds: 2,
        CandidateCommandLimit: 5,
        OpponentCommandLimit: 4,
        NearBestTolerance: 4m,
        WinScore: 100_000m,
        TeamHealthWeight: 8.5m,
        ActiveHealthWeight: 2m,
        DefeatedCombatantPenalty: 625m,
        ActiveDefeatedPenalty: 325m,
        SwitchPenalty: 3m,
        RecentSwitchPenalty: 80m,
        RedundantTokenPenalty: 145m,
        RedundantStatStagePenalty: 110m,
        StatStageWeight: 5.5m);

    // Depth 3 grows too quickly in 3v3 tower battles; extra seeds and tight tolerance keep Expert sharp without blocking turns.
    public static BattleAiProfile Expert { get; } = new(
        LookaheadDepth: 2,
        SimulationSeeds: 3,
        CandidateCommandLimit: 5,
        OpponentCommandLimit: 4,
        NearBestTolerance: 0.5m,
        WinScore: 100_000m,
        TeamHealthWeight: 9.5m,
        ActiveHealthWeight: 2.5m,
        DefeatedCombatantPenalty: 700m,
        ActiveDefeatedPenalty: 380m,
        SwitchPenalty: 1.5m,
        RecentSwitchPenalty: 95m,
        RedundantTokenPenalty: 180m,
        RedundantStatStagePenalty: 140m,
        StatStageWeight: 7m);
}

public sealed record BattleAiMemory(
    IReadOnlyDictionary<string, int> PlayerTechniqueUseCounts,
    IReadOnlyDictionary<string, int> PlayerAffinityUseCounts,
    IReadOnlyList<string> RecentPlayerCommandKeys,
    IReadOnlyList<string> RecentRivalCommandKeys,
    IReadOnlyList<string> RecentRivalSwitchIds,
    IReadOnlyCollection<string> KnownTokenKeys)
{
    private const int RecentLimit = 4;

    public static BattleAiMemory Empty { get; } = new(
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase),
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase),
        [],
        [],
        [],
        []);

    public BattleAiMemory RecordPlayerCommand(BattleCommand command, RulesetDefinition ruleset)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(ruleset);

        var techniqueCounts = new Dictionary<string, int>(PlayerTechniqueUseCounts, StringComparer.OrdinalIgnoreCase);
        var affinityCounts = new Dictionary<string, int>(PlayerAffinityUseCounts, StringComparer.OrdinalIgnoreCase);
        if (command.Kind == BattleCommandKind.UseTechnique && command.TechniqueId is { } techniqueId)
        {
            Increment(techniqueCounts, techniqueId);
            if (ruleset.TryGetTechnique(techniqueId, out var technique) && !string.IsNullOrWhiteSpace(technique.AffinityId))
            {
                Increment(affinityCounts, technique.AffinityId);
            }
        }

        return this with
        {
            PlayerTechniqueUseCounts = techniqueCounts,
            PlayerAffinityUseCounts = affinityCounts,
            RecentPlayerCommandKeys = PushRecent(RecentPlayerCommandKeys, CommandKey(command)),
        };
    }

    public BattleAiMemory RecordRivalCommand(BattleCommand command, RulesetDefinition ruleset)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(ruleset);

        return this with
        {
            RecentRivalCommandKeys = PushRecent(RecentRivalCommandKeys, CommandKey(command)),
            RecentRivalSwitchIds = command.Kind == BattleCommandKind.Switch && command.IncomingCombatantId is { } incoming
                ? PushRecent(RecentRivalSwitchIds, incoming)
                : RecentRivalSwitchIds,
        };
    }

    public BattleAiMemory RecordState(BattleState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        var tokenKeys = state.FieldTokens.Select(token => $"field:{token.Id}")
            .Concat(state.Sides.SelectMany(side => side.Tokens.Select(token => $"side:{side.Id}:{token.Id}")))
            .Concat(state.Combatants.SelectMany(combatant => combatant.Tokens.Select(token => $"combatant:{combatant.Id}:{token.Id}")))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return this with { KnownTokenKeys = tokenKeys };
    }

    public bool WasRecentRivalSwitchTarget(string combatantId)
    {
        return RecentRivalSwitchIds.Contains(combatantId, StringComparer.OrdinalIgnoreCase);
    }

    private static void Increment(IDictionary<string, int> values, string key)
    {
        values[key] = values.TryGetValue(key, out var count) ? count + 1 : 1;
    }

    private static IReadOnlyList<string> PushRecent(IReadOnlyList<string> values, string value)
    {
        return values
            .Prepend(value)
            .Take(RecentLimit)
            .Reverse()
            .ToArray();
    }

    private static string CommandKey(BattleCommand command)
    {
        return command.Kind switch
        {
            BattleCommandKind.UseTechnique => $"technique:{command.TechniqueId}",
            BattleCommandKind.Switch => $"switch:{command.IncomingCombatantId}",
            BattleCommandKind.Replacement => $"replacement:{command.IncomingCombatantId}",
            _ => command.ToString(),
        };
    }
}

public sealed class TacticalBattleOpponentStrategy : IBattleOpponentStrategy
{
    private const decimal InvalidScore = -1_000_000_000m;

    public static TacticalBattleOpponentStrategy FairTense { get; } = new(BattleAiProfile.FairTense);

    private readonly BattleAiProfile profile;

    public TacticalBattleOpponentStrategy(BattleAiProfile profile)
    {
        this.profile = profile;
    }

    public BattleAiProfile Profile => profile;

    public BattleCommand ChooseCommand(BattleDecisionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var commands = BattleCommandPlanner.GetLegalTurnCommands(
            context.Setup.State,
            context.ActingSide,
            context.Session.Pack.Ruleset);
        if (commands.Count == 0)
        {
            throw new InvalidOperationException($"Side '{context.ActingSide.SideId}' has no legal commands.");
        }

        return SelectBest(
            commands.Select(command => new ScoredCommand(command, ScoreCommand(context, command, Math.Max(1, profile.LookaheadDepth)))),
            context.Seed);
    }

    public string ChooseReplacement(BattleDecisionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var replacements = BattleCommandPlanner.GetLivingReserveIds(context.Setup.State, context.ActingSide).ToArray();
        if (replacements.Length == 0)
        {
            return string.Empty;
        }

        return replacements
            .Select(id => new ScoredReplacement(id, ScoreReplacement(context, id)))
            .OrderByDescending(x => x.Score)
            .ThenBy(x => StableChoiceKey(context.Seed, x.CombatantId))
            .First()
            .CombatantId;
    }

    private BattleCommand SelectBest(IEnumerable<ScoredCommand> scoredCommands, int seed)
    {
        var scored = scoredCommands.ToArray();
        var best = scored.Max(x => x.Score);
        return scored
            .Where(x => x.Score >= best - profile.NearBestTolerance)
            .OrderBy(x => StableChoiceKey(seed, CommandKey(x.Command)))
            .ThenByDescending(x => x.Score)
            .First()
            .Command;
    }

    private decimal ScoreCommand(BattleDecisionContext context, BattleCommand command, int depth)
    {
        var opponentCommandOptions = GetOpponentCommandOptions(context);

        var total = 0m;
        var count = 0;
        var seedCount = Math.Max(1, profile.SimulationSeeds);
        for (var seedOffset = 0; seedOffset < seedCount; seedOffset++)
        {
            foreach (var opponentCommand in opponentCommandOptions)
            {
                total += ScoreSimulation(context, command, opponentCommand, context.Seed + seedOffset, depth);
                count++;
            }
        }

        return count == 0
            ? InvalidScore
            : total / count + CommandAiHintScore(context, command) - CommandPenalty(context, command);
    }

    private decimal ScoreSimulation(
        BattleDecisionContext context,
        BattleCommand command,
        BattleCommand? opponentCommand,
        int seed,
        int depth)
    {
        try
        {
            var choices = new List<TurnChoice>();
            if (opponentCommand is not null)
            {
                choices.Add(BattleCommandPlanner.ToTurnChoice(
                    opponentCommand,
                    context.Setup.State,
                    context.OpposingSide,
                    context.ActingSide));
            }

            choices.Add(BattleCommandPlanner.ToTurnChoice(
                command,
                context.Setup.State,
                context.ActingSide,
                context.OpposingSide));

            var result = context.Session.CreateBattleEngine(new SeededRandomSource(seed))
                .ExecuteRound(context.Setup.State, [.. choices]);
            var stateScore = ScoreState(result.State, context);
            if (depth <= 1 || IsTerminal(result.State, context))
            {
                return stateScore;
            }

            var nextContext = context with
            {
                Setup = context.Setup with { State = result.State },
                Seed = seed + 37,
            };
            var continuation = ScoreBestContinuation(nextContext, depth - 1);
            return (stateScore + continuation) / 2m;
        }
        catch (Exception exception) when (exception is InvalidOperationException or LuaScriptException)
        {
            // A hypothetical line whose pack script fails (or runs past its budget) is scored like an illegal one, so
            // the AI still decides in bounded time. If the live round triggers the same failure, it surfaces there.
            return InvalidScore / 2m;
        }
    }

    private decimal ScoreBestContinuation(BattleDecisionContext context, int depth)
    {
        var commands = BattleCommandPlanner.GetLegalTurnCommands(
            context.Setup.State,
            context.ActingSide,
            context.Session.Pack.Ruleset);
        if (commands.Count == 0)
        {
            return ScoreState(context.Setup.State, context);
        }

        return RankCandidates(context, commands)
            .Take(Math.Max(1, profile.CandidateCommandLimit))
            .Select(command => ScoreCommand(context, command, depth))
            .DefaultIfEmpty(ScoreState(context.Setup.State, context))
            .Max();
    }

    private IReadOnlyList<BattleCommand?> GetOpponentCommandOptions(BattleDecisionContext context)
    {
        var opponentCommands = BattleCommandPlanner.GetLegalTurnCommands(
            context.Setup.State,
            context.OpposingSide,
            context.Session.Pack.Ruleset);
        if (opponentCommands.Count == 0)
        {
            return [null];
        }

        return opponentCommands
            .OrderByDescending(command => OpponentCommandLikelihood(context, command))
            .ThenBy(command => CommandKey(command), StringComparer.Ordinal)
            .Take(Math.Max(1, profile.OpponentCommandLimit))
            .Select<BattleCommand, BattleCommand?>(x => x)
            .ToArray();
    }

    private IEnumerable<BattleCommand> RankCandidates(BattleDecisionContext context, IReadOnlyList<BattleCommand> commands)
    {
        return commands
            .OrderByDescending(command => CommandAiHintScore(context, command) - CommandPenalty(context, command))
            .ThenBy(command => StableChoiceKey(context.Seed, CommandKey(command)));
    }

    private static decimal OpponentCommandLikelihood(BattleDecisionContext context, BattleCommand command)
    {
        var memory = context.Memory ?? BattleAiMemory.Empty;
        var key = CommandKey(command);
        var score = memory.RecentPlayerCommandKeys.Count(x => string.Equals(x, key, StringComparison.OrdinalIgnoreCase)) * 12m;

        if (command.Kind == BattleCommandKind.UseTechnique && command.TechniqueId is { } techniqueId)
        {
            if (memory.PlayerTechniqueUseCounts.TryGetValue(techniqueId, out var techniqueUses))
            {
                score += techniqueUses * 8m;
            }

            if (context.Session.Pack.Ruleset.TryGetTechnique(techniqueId, out var technique))
            {
                if (!string.IsNullOrWhiteSpace(technique.AffinityId)
                    && memory.PlayerAffinityUseCounts.TryGetValue(technique.AffinityId, out var affinityUses))
                {
                    score += affinityUses * 4m;
                }

                if (technique.DealsDamage)
                {
                    score += 3m;
                }
            }
        }

        return score;
    }

    private decimal ScoreReplacement(BattleDecisionContext context, string incomingCombatantId)
    {
        try
        {
            var result = context.Session.CreateBattleEngine(new SeededRandomSource(context.Seed))
                .ReplaceDefeatedActiveCombatant(context.Setup.State, context.ActingSide.SideId, incomingCombatantId);
            return ScoreState(result.State, context);
        }
        catch (Exception exception) when (exception is InvalidOperationException or LuaScriptException)
        {
            // A hypothetical line whose pack script fails (or runs past its budget) is scored like an illegal one, so
            // the AI still decides in bounded time. If the live round triggers the same failure, it surfaces there.
            return InvalidScore / 2m;
        }
    }

    private decimal ScoreState(BattleState state, BattleDecisionContext context)
    {
        var ownAlive = HasLivingCombatant(state, context.ActingSide);
        var opponentAlive = HasLivingCombatant(state, context.OpposingSide);
        var score = (ownAlive, opponentAlive) switch
        {
            (true, false) => profile.WinScore,
            (false, true) => -profile.WinScore,
            (false, false) => 0m,
            _ => 0m,
        };

        score += TeamHealthScore(state, context.ActingSide, context.Session.Pack.Ruleset.StatSchema.Health) * profile.TeamHealthWeight;
        score -= TeamHealthScore(state, context.OpposingSide, context.Session.Pack.Ruleset.StatSchema.Health) * profile.TeamHealthWeight;
        score += ActiveHealthScore(state, context.ActingSide, context.Session.Pack.Ruleset.StatSchema.Health) * profile.ActiveHealthWeight;
        score -= ActiveHealthScore(state, context.OpposingSide, context.Session.Pack.Ruleset.StatSchema.Health) * profile.ActiveHealthWeight;
        score -= DefeatedCount(state, context.ActingSide) * profile.DefeatedCombatantPenalty;
        score += DefeatedCount(state, context.OpposingSide) * profile.DefeatedCombatantPenalty;

        if (state.GetActiveCombatant(context.ActingSide.SideId).IsDefeated)
        {
            score -= profile.ActiveDefeatedPenalty;
        }

        if (state.GetActiveCombatant(context.OpposingSide.SideId).IsDefeated)
        {
            score += profile.ActiveDefeatedPenalty;
        }

        score += StatStageScore(state, context.ActingSide) * profile.StatStageWeight;
        score -= StatStageScore(state, context.OpposingSide) * profile.StatStageWeight;
        return score;
    }

    private static bool IsTerminal(BattleState state, BattleDecisionContext context)
    {
        return !HasLivingCombatant(state, context.ActingSide)
               || !HasLivingCombatant(state, context.OpposingSide);
    }

    private decimal CommandPenalty(BattleDecisionContext context, BattleCommand command)
    {
        var penalty = command.Kind == BattleCommandKind.Switch ? profile.SwitchPenalty : 0m;
        if (command.Kind == BattleCommandKind.Switch
            && command.IncomingCombatantId is { } incoming
            && (context.Memory ?? BattleAiMemory.Empty).WasRecentRivalSwitchTarget(incoming))
        {
            penalty += profile.RecentSwitchPenalty;
        }

        penalty += RedundancyPenalty(context, command);
        return penalty;
    }

    private static decimal CommandAiHintScore(BattleDecisionContext context, BattleCommand command)
    {
        if (command.Kind != BattleCommandKind.UseTechnique || command.TechniqueId is null)
        {
            return 0m;
        }

        if (!context.Session.Pack.Ruleset.TryGetTechnique(command.TechniqueId, out var technique))
        {
            return 0m;
        }

        var hints = technique.AiHints;
        var state = context.Setup.State;
        var healthStat = context.Session.Pack.Ruleset.StatSchema.Health;
        var actor = state.GetActiveCombatant(context.ActingSide.SideId);
        var opponent = state.GetActiveCombatant(context.OpposingSide.SideId);
        var actorHealth = HealthRatio(actor, healthStat);
        var opponentHealth = HealthRatio(opponent, healthStat);
        var hasOwnReserves = BattleCommandPlanner.GetLivingReserveIds(state, context.ActingSide).Any();
        var hasOpponentReserves = BattleCommandPlanner.GetLivingReserveIds(state, context.OpposingSide).Any();

        var score = hints.GetWeight("base");
        if (state.RoundNumber <= 2)
        {
            score += hints.GetWeight("opening");
        }

        if (actorHealth <= 0.35m)
        {
            score += hints.GetWeight("lowHealth");
        }

        if (actorHealth >= 0.70m)
        {
            score += hints.GetWeight("highHealth");
        }

        if (opponentHealth <= 0.35m)
        {
            score += hints.GetWeight("opponentLowHealth");
        }

        if (hasOwnReserves)
        {
            score += hints.GetWeight("ownHasReserves");
        }

        if (hasOpponentReserves)
        {
            score += hints.GetWeight("opponentHasReserves");
        }

        if (technique.DealsDamage)
        {
            score += hints.GetWeight("damage");
        }
        else
        {
            score += hints.GetWeight("utility");
        }

        return score + RoleScore(hints, technique, actorHealth, opponentHealth, hasOwnReserves, hasOpponentReserves, state.RoundNumber);
    }

    private decimal RedundancyPenalty(BattleDecisionContext context, BattleCommand command)
    {
        if (command.Kind != BattleCommandKind.UseTechnique || command.TechniqueId is null)
        {
            return 0m;
        }

        if (!context.Session.Pack.Ruleset.TryGetTechnique(command.TechniqueId, out var technique))
        {
            return 0m;
        }

        var penalty = 0m;
        foreach (var effect in technique.Effects)
        {
            if (effect.Kind == AtomKind.ApplyToken && effect.TokenId is { } tokenId)
            {
                var existing = FindExistingToken(context, technique, effect);
                if (existing is not null
                    && !TokenStackCanStillMatter(context.Session.Pack.Ruleset, technique.AiHints, tokenId, existing)
                    && !TokenRefreshCanMatter(technique.AiHints, existing))
                {
                    penalty += profile.RedundantTokenPenalty;
                }
            }

            if (effect.Kind == AtomKind.ModifyStatStage
                && effect.StatId is not null
                && TryGetConstantAmount(effect.Amount, out var amount)
                && StatStageChangeWouldBeRedundant(context, technique, effect, amount))
            {
                penalty += profile.RedundantStatStagePenalty;
            }

            if (effect.Kind == AtomKind.Heal
                && ResolveActorForEffect(context, technique, effect.Target) is { } actor
                && HealthRatio(actor, context.Session.Pack.Ruleset.StatSchema.Health) >= 0.98m)
            {
                penalty += profile.RedundantTokenPenalty / 2m;
            }
        }

        return penalty;
    }

    private static bool TokenStackCanStillMatter(
        RulesetDefinition ruleset,
        AiHintDefinition hints,
        string tokenId,
        StateToken existing)
    {
        var stackDeclared = hints.GetWeight("stack") > 0m || TokenDefinitionUsesStacks(ruleset, tokenId);
        if (!stackDeclared)
        {
            return false;
        }

        var maxStacks = hints.GetWeight("maxStacks");
        var effectiveMaxStacks = maxStacks > 0m ? (int)Math.Floor(maxStacks) : 3;
        return existing.Stacks < Math.Max(1, effectiveMaxStacks);
    }

    private static bool TokenRefreshCanMatter(AiHintDefinition hints, StateToken existing)
    {
        if (hints.GetWeight("refresh") > 0m)
        {
            return true;
        }

        return existing.Duration is { } duration && duration - existing.RoundsActive <= 1;
    }

    private static bool TokenDefinitionUsesStacks(RulesetDefinition ruleset, string tokenId)
    {
        var token = ruleset.FindToken(tokenId);
        return token?.Effects.Any(effect =>
            FormulaReferencesTokenStacks(effect.Amount, tokenId) ||
            FormulaReferencesTokenStacks(effect.ChancePercent, tokenId)) == true;
    }

    private static bool FormulaReferencesTokenStacks(FormulaExpression? formula, string tokenId)
    {
        if (formula is null)
        {
            return false;
        }

        if (formula.Kind == FormulaKind.TokenStacks
            && string.Equals(formula.TokenId, tokenId, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return FormulaReferencesTokenStacks(formula.Left, tokenId)
               || FormulaReferencesTokenStacks(formula.Right, tokenId);
    }

    private static bool TryGetConstantAmount(FormulaExpression? formula, out decimal amount)
    {
        if (formula?.Kind == FormulaKind.Constant)
        {
            amount = formula.Value;
            return true;
        }

        amount = 0m;
        return false;
    }

    private static bool StatStageChangeWouldBeRedundant(
        BattleDecisionContext context,
        TechniqueDefinition technique,
        EffectAtom effect,
        decimal amount)
    {
        var actor = ResolveActorForEffect(context, technique, effect.Target);
        if (actor is null || effect.StatId is null)
        {
            return false;
        }

        var current = actor.GetStatStage(effect.StatId);
        return amount > 0m && current >= 6 || amount < 0m && current <= -6;
    }

    private static StateToken? FindExistingToken(
        BattleDecisionContext context,
        TechniqueDefinition technique,
        EffectAtom effect)
    {
        if (effect.TokenId is null)
        {
            return null;
        }

        var state = context.Setup.State;
        return effect.Target switch
        {
            ActorSelector.UserSide => state.GetSide(context.ActingSide.SideId).Tokens
                .FirstOrDefault(token => TokenMatches(token, effect.TokenId)),
            ActorSelector.TargetSide => state.GetSide(context.OpposingSide.SideId).Tokens
                .FirstOrDefault(token => TokenMatches(token, effect.TokenId)),
            ActorSelector.Field => state.FieldTokens.FirstOrDefault(token => TokenMatches(token, effect.TokenId)),
            _ => ResolveActorForEffect(context, technique, effect.Target)?.Tokens
                .FirstOrDefault(token => TokenMatches(token, effect.TokenId)),
        };
    }

    private static CombatantState? ResolveActorForEffect(
        BattleDecisionContext context,
        TechniqueDefinition technique,
        ActorSelector selector)
    {
        var state = context.Setup.State;
        var user = state.GetActiveCombatant(context.ActingSide.SideId);
        var target = technique.Targeting == TargetPolicy.Self
            ? user
            : state.GetActiveCombatant(context.OpposingSide.SideId);

        return selector switch
        {
            ActorSelector.User => user,
            ActorSelector.Target => target,
            ActorSelector.OpponentActive => state.GetActiveCombatant(context.OpposingSide.SideId),
            _ => null,
        };
    }

    private static bool TokenMatches(StateToken token, string tokenId)
    {
        return string.Equals(token.Id, tokenId, StringComparison.OrdinalIgnoreCase);
    }

    private static decimal RoleScore(
        AiHintDefinition hints,
        TechniqueDefinition technique,
        decimal actorHealth,
        decimal opponentHealth,
        bool hasOwnReserves,
        bool hasOpponentReserves,
        int roundNumber)
    {
        var score = 0m;

        if (hints.HasRole("setup"))
        {
            score += roundNumber <= 3 && actorHealth > 0.35m ? 16m : 4m;
        }

        if (hints.HasRole("finisher") && opponentHealth <= 0.35m)
        {
            score += 18m;
        }

        if (hints.HasRole("defense") && actorHealth <= 0.60m)
        {
            score += 14m;
        }

        if (hints.HasRole("recovery") && actorHealth <= 0.55m)
        {
            score += 20m;
        }

        if (hints.HasRole("hazard"))
        {
            score += hasOpponentReserves ? 18m : 4m;
        }

        if (hints.HasRole("control"))
        {
            score += opponentHealth > 0.35m ? 10m : 2m;
        }

        if (hints.HasRole("weather"))
        {
            score += roundNumber <= 3 ? 10m : 3m;
        }

        if (hints.HasRole("utility"))
        {
            score += 4m;
        }

        if (hints.HasRole("pivot") && hasOwnReserves)
        {
            score += 10m;
        }

        if (hints.HasRole("risk") && actorHealth <= 0.35m)
        {
            score -= 14m;
        }

        return score;
    }

    private static decimal TeamHealthScore(BattleState state, NormalBattleSideSetup side, string healthStat)
    {
        return side.CombatantIds.Sum(id => HealthPercentScore(state.GetCombatant(id), healthStat));
    }

    private static decimal ActiveHealthScore(BattleState state, NormalBattleSideSetup side, string healthStat)
    {
        return HealthPercentScore(state.GetActiveCombatant(side.SideId), healthStat);
    }

    private static decimal HealthPercentScore(CombatantState combatant, string healthStat)
    {
        return 100m * HealthRatio(combatant, healthStat);
    }

    private static decimal HealthRatio(CombatantState combatant, string healthStat)
    {
        var maxHealth = Math.Max(1, combatant.MaxHealth(healthStat));
        return combatant.CurrentHealth / (decimal)maxHealth;
    }

    private static int DefeatedCount(BattleState state, NormalBattleSideSetup side)
    {
        return side.CombatantIds.Count(id => state.GetCombatant(id).IsDefeated);
    }

    private static bool HasLivingCombatant(BattleState state, NormalBattleSideSetup side)
    {
        return side.CombatantIds.Any(id => !state.GetCombatant(id).IsDefeated);
    }

    private static decimal StatStageScore(BattleState state, NormalBattleSideSetup side)
    {
        return side.CombatantIds
            .Select(state.GetCombatant)
            .Sum(combatant => combatant.StatStages.Values.Sum());
    }

    private static int StableChoiceKey(int seed, string key)
    {
        unchecked
        {
            var hash = seed;
            foreach (var character in key)
            {
                hash = (hash * 397) ^ character;
            }

            return hash & int.MaxValue;
        }
    }

    private static string CommandKey(BattleCommand command)
    {
        return command.Kind switch
        {
            BattleCommandKind.UseTechnique => $"technique:{command.TechniqueId}",
            BattleCommandKind.Switch => $"switch:{command.IncomingCombatantId}",
            BattleCommandKind.Replacement => $"replacement:{command.IncomingCombatantId}",
            _ => command.ToString(),
        };
    }

    private sealed record ScoredCommand(BattleCommand Command, decimal Score);

    private sealed record ScoredReplacement(string CombatantId, decimal Score);
}

internal static class BattleCommandPlanner
{
    public static IReadOnlyList<BattleCommand> GetLegalTurnCommands(
        BattleState state,
        NormalBattleSideSetup actingSide,
        RulesetDefinition ruleset)
    {
        var active = state.GetActiveCombatant(actingSide.SideId);
        if (active.IsDefeated)
        {
            return [];
        }

        if (!string.IsNullOrWhiteSpace(active.PendingTechniqueId))
        {
            return [BattleCommand.UseTechnique(active.PendingTechniqueId)];
        }

        var techniques = active.TechniqueIds
            .Select(id => ruleset.TryGetTechnique(id, out var technique) ? technique : null)
            .OfType<TechniqueDefinition>()
            .ToArray();
        var lockedIds = GetLockedTechniqueIds(state, active, ruleset);
        var unlockedTechniques = techniques.Where(x => !lockedIds.Contains(x.Id)).ToArray();
        var availableTechniques = unlockedTechniques.Length > 0 ? unlockedTechniques : techniques;
        var payableTechniques = availableTechniques.Where(active.CanPayTechniqueResource).ToArray();
        var selectableTechniques = payableTechniques.Length > 0 ? payableTechniques : availableTechniques;
        var techniqueCommands = selectableTechniques
            .Select(technique => BattleCommand.UseTechnique(technique.Id));
        var switchCommands = GetLivingReserveIds(state, actingSide)
            .Select(BattleCommand.SwitchTo);

        return techniqueCommands.Concat(switchCommands).ToArray();
    }

    /// <summary>Techniques of <paramref name="active"/> that would fail because it is locked into another one.</summary>
    public static IReadOnlySet<string> GetLockedTechniqueIds(BattleState state, CombatantState active, RulesetDefinition ruleset)
    {
        var locked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (active.TechniqueLocks.Count == 0)
        {
            return locked;
        }

        // The query runs no scripts and draws no random numbers.
        var engine = new BattleEngine(ruleset, new SeededRandomSource(0), proposalInterceptor: null, NoOpCustomEffectRuntime.Instance);
        locked.UnionWith(active.TechniqueIds.Where(id =>
            ruleset.TryGetTechnique(id, out _) && engine.IsBlockedByTechniqueLock(state, active.Id, id)));
        return locked;
    }

    public static IEnumerable<string> GetLivingReserveIds(BattleState state, NormalBattleSideSetup side)
    {
        var activeId = state.GetSide(side.SideId).ActiveCombatantId;
        return side.CombatantIds.Where(id =>
            !string.Equals(id, activeId, StringComparison.OrdinalIgnoreCase)
            && !state.GetCombatant(id).IsDefeated);
    }

    public static TurnChoice ToTurnChoice(
        BattleCommand command,
        BattleState state,
        NormalBattleSideSetup actingSide,
        NormalBattleSideSetup opposingSide)
    {
        var active = state.GetActiveCombatant(actingSide.SideId);
        return command.Kind switch
        {
            BattleCommandKind.UseTechnique => TurnChoice.UseTechniqueAgainstSide(
                active.Id,
                command.TechniqueId ?? throw new InvalidOperationException("Technique command is missing a technique id."),
                opposingSide.SideId),
            BattleCommandKind.Switch => TurnChoice.Switch(
                active.Id,
                command.IncomingCombatantId ?? throw new InvalidOperationException("Switch command is missing an incoming combatant.")),
            BattleCommandKind.Replacement => throw new InvalidOperationException("Replacement commands are not normal turn choices."),
            _ => throw new InvalidOperationException($"Unsupported battle command '{command.Kind}'."),
        };
    }
}
