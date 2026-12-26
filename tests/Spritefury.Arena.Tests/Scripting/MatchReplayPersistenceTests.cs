using System.Text.Json.Nodes;
using SuppaBattle.Core;

namespace Spritefury.Arena.Tests;

/// <summary>
/// A captured match saved with <see cref="NormalBattleMatchReplayJson"/> and loaded back in a fresh session replays on
/// its own: the post-turn effects it recorded are resolved from their identities instead of being passed by the caller.
/// </summary>
public sealed class MatchReplayPersistenceTests
{
    private const string RecoveryIdentity = "tower-training-reserve-recovery;divisor=32";

    /// <summary>
    /// A match replay saved by the first <c>formatVersion: 1</c> build, with a scripted round and a replacement. Frozen:
    /// never regenerate it. When the saved shape changes (for example a new optional manifest property), add a new
    /// fixture next to it and keep checking that this one still loads.
    /// </summary>
    private const string FrozenFormatVersion1Document =
        """{"formatVersion":1,"configuration":{"seed":5,"player":{"sideId":"player","initialArchetypeId":"shade-weaver","members":[{"archetypeId":"shade-weaver","presetId":null,"levelOverride":null,"selectedTechniqueIds":[],"masteryPoints":0,"unlockedTechniqueIds":[]}]},"rival":{"sideId":"rival","initialArchetypeId":"cinder-kit","members":[{"archetypeId":"cinder-kit","presetId":null,"levelOverride":null,"selectedTechniqueIds":[],"masteryPoints":0,"unlockedTechniqueIds":[]}]},"playerCarryover":null},"steps":[{"manifest":{"stepKind":"round","engineVersion":"1.0.0","rulesetVersion":"arena","contentHash":"abc","customEffectRuntimeIdentity":"rt","seed":9,"choices":[{"kind":"useTechnique","userId":"player-1","techniqueId":"thorn-jab","targetId":"rival-1","incomingCombatantId":null,"targetSideId":null}],"eventLogHash":"e1"},"postTurnEffects":["tower-training-reserve-recovery;divisor=32"]},{"manifest":{"stepKind":"replacement","engineVersion":"1.0.0","rulesetVersion":"arena","contentHash":"abc","customEffectRuntimeIdentity":null,"seed":10,"choices":[{"kind":"switch","userId":"rival-1","techniqueId":null,"targetId":null,"incomingCombatantId":"rival-2","targetSideId":null}],"eventLogHash":"e2"},"postTurnEffects":[]}]}""";

    private static readonly string ReferencePacksRoot = Path.Combine(FindRepositoryRoot(), "external", "SuppaBattle", "packs");

    [Fact]
    public void Saved_tower_match_replays_without_drift_in_a_fresh_session_without_passing_effects()
    {
        var battle = StartRecoveryMatch(new PackLoadService().Load(ReferencePacksRoot));
        var afterHit = battle.ChooseCommand(BattleCommand.UseTechnique("thorn-jab")).TurnResult.State;
        var afterSwitch = battle.ChooseCommand(BattleCommand.SwitchTo("player-2")).TurnResult.State;
        var final = battle.ChooseCommand(BattleCommand.UseTechnique("thorn-jab")).TurnResult.State;
        var saved = NormalBattleMatchReplayJson.Serialize(battle.CaptureReplay());

        var loaded = NormalBattleMatchReplayJson.Deserialize(saved);
        var result = NormalBattleService.RunMatchReplay(new PackLoadService().Load(ReferencePacksRoot), loaded);

        Assert.True(afterHit.GetCombatant("player-1").CurrentHealth < afterHit.GetCombatant("player-1").MaxHealth("vitality"));
        Assert.True(final.GetCombatant("player-1").CurrentHealth > afterSwitch.GetCombatant("player-1").CurrentHealth);
        Assert.All(loaded.Steps, step => Assert.Equal([RecoveryIdentity], step.PostTurnEffectIdentities));
        Assert.True(result.MatchesManifest, Describe(result));
        Assert.Equal(Snapshot(final), Snapshot(result.FinalState));
    }

    [Fact]
    public void Saved_match_with_player_carryover_replays_from_the_carried_state()
    {
        var session = new PackLoadService().Load(ReferencePacksRoot);
        var battle = BattleSession.Start(
            session,
            new BattleTeamSetup("player", ["shade-weaver", "bulwark-seed"], "shade-weaver"),
            new BattleTeamSetup("rival", ["bulwark-seed"], "bulwark-seed"),
            new FixedCommandStrategy(BattleCommand.UseTechnique("thorn-jab")),
            seed: 11,
            playerCarryover: new BattleTeamCarryover(
            [
                new BattleCombatantCarryover("shade-weaver", 999, 999, tokens: [new BattleCarryoverToken("battle-focus", 1, 3)]),
                new BattleCombatantCarryover("bulwark-seed", 15, 200),
            ]),
            postTurnEffects: [TowerTrainingReserveRecoveryEffect.Instance]);
        battle.ChooseCommand(BattleCommand.UseTechnique("thorn-jab"));
        var final = battle.ChooseCommand(BattleCommand.UseTechnique("thorn-jab")).TurnResult.State;
        var saved = NormalBattleMatchReplayJson.Serialize(battle.CaptureReplay());

        var result = NormalBattleService.RunMatchReplay(
            new PackLoadService().Load(ReferencePacksRoot),
            NormalBattleMatchReplayJson.Deserialize(saved));

        Assert.True(final.GetCombatant("player-2").CurrentHealth > 15);
        Assert.True(result.MatchesManifest, Describe(result));
        Assert.Equal(Snapshot(final), Snapshot(result.FinalState));
    }

    [Fact]
    public void Saved_scripted_match_with_replacements_replays_without_drift_in_a_fresh_session()
    {
        var battle = BattleSession.Start(
            new PackLoadService().Load(ReferencePacksRoot),
            new BattleTeamSetup("player", ["shade-weaver", "echo-mime", "sky-glider"], "shade-weaver"),
            new BattleTeamSetup("rival", ["cinder-kit", "relay-moth", "spark-imp"], "cinder-kit"),
            new TacticalBattleOpponentStrategy(BattleAiProfile.Casual),
            seed: 31);
        var final = PlayToTheEnd(battle);
        var saved = NormalBattleMatchReplayJson.Serialize(battle.CaptureReplay());

        var loaded = NormalBattleMatchReplayJson.Deserialize(saved);
        var result = NormalBattleService.RunMatchReplay(new PackLoadService().Load(ReferencePacksRoot), loaded);

        Assert.Contains(loaded.Steps, x => x.Manifest.StepKind == BattleReplayStepKind.Replacement);
        Assert.True(result.MatchesManifest, Describe(result));
        Assert.Equal(Snapshot(final), Snapshot(result.FinalState));
    }

    [Fact]
    public void Replay_with_an_effect_recorded_under_different_parameters_reports_drift_at_that_step_and_stops()
    {
        var battle = StartRecoveryMatch(new PackLoadService().Load(ReferencePacksRoot));
        battle.ChooseCommand(BattleCommand.UseTechnique("thorn-jab"));
        battle.ChooseCommand(BattleCommand.UseTechnique("thorn-jab"));
        var replay = battle.CaptureReplay();
        var tampered = replay with
        {
            Steps = replay.Steps.Select((step, i) => i == 0 ? step with { PostTurnEffectIdentities = ["tower-training-reserve-recovery;divisor=16"] } : step).ToArray(),
        };

        var result = NormalBattleService.RunMatchReplay(new PackLoadService().Load(ReferencePacksRoot), tampered);

        Assert.Equal(2, replay.Steps.Count);
        Assert.False(result.MatchesManifest);
        Assert.Single(result.Steps);
        Assert.Equal(
            [new NormalBattleMatchPostTurnEffectDrift(0, "tower-training-reserve-recovery;divisor=16")],
            result.PostTurnEffectDrifts);
        Assert.Equal(Snapshot(result.Steps[0].Result.State), Snapshot(result.FinalState));
    }

    [Fact]
    public void Replay_with_an_effect_missing_from_the_catalog_reports_drift()
    {
        var battle = StartRecoveryMatch(new PackLoadService().Load(ReferencePacksRoot));
        battle.ChooseCommand(BattleCommand.UseTechnique("thorn-jab"));
        var replay = battle.CaptureReplay();

        var result = NormalBattleService.RunMatchReplay(
            new PackLoadService().Load(ReferencePacksRoot),
            replay,
            new BattleTurnStateEffectCatalog([]));

        Assert.False(result.MatchesManifest);
        Assert.Equal([new NormalBattleMatchPostTurnEffectDrift(0, RecoveryIdentity)], result.PostTurnEffectDrifts);
    }

    [Fact]
    public void Replay_resolves_effects_from_the_catalog_it_is_given()
    {
        var battle = StartRecoveryMatch(new PackLoadService().Load(ReferencePacksRoot));
        battle.ChooseCommand(BattleCommand.UseTechnique("thorn-jab"));
        var replay = battle.CaptureReplay();
        var counting = new CountingEffect(RecoveryIdentity);

        NormalBattleService.RunMatchReplay(new PackLoadService().Load(ReferencePacksRoot), replay, new BattleTurnStateEffectCatalog([counting]));

        Assert.Equal(1, counting.Applications);
    }

    [Fact]
    public void Replay_whose_configuration_the_content_cannot_build_throws_naming_both_content_hashes()
    {
        var battle = StartRecoveryMatch(new PackLoadService().Load(ReferencePacksRoot));
        battle.ChooseCommand(BattleCommand.UseTechnique("thorn-jab"));
        var replay = battle.CaptureReplay();
        var stale = replay with
        {
            Configuration = replay.Configuration with { Rival = new BattleTeamSetup("rival", ["retired-archetype"]) },
            Steps = replay.Steps.Select(step => step with { Manifest = step.Manifest with { ContentHash = "recorded-hash" } }).ToArray(),
        };
        var session = new PackLoadService().Load(ReferencePacksRoot);

        var exception = Assert.Throws<InvalidOperationException>(() => NormalBattleService.RunMatchReplay(session, stale));

        Assert.Contains("'recorded-hash'", exception.Message, StringComparison.Ordinal);
        Assert.Contains($"'{session.Pack.ContentHash}'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Replay_with_a_null_effect_identity_is_rejected()
    {
        var battle = StartRecoveryMatch(new PackLoadService().Load(ReferencePacksRoot));
        battle.ChooseCommand(BattleCommand.UseTechnique("thorn-jab"));
        var replay = battle.CaptureReplay();
        var broken = replay with { Steps = [replay.Steps[0] with { PostTurnEffectIdentities = [null!] }] };

        Assert.Throws<ArgumentException>(() => NormalBattleService.RunMatchReplay(new PackLoadService().Load(ReferencePacksRoot), broken));
    }

    [Fact]
    public void Serialized_replay_reloads_to_the_same_document()
    {
        var battle = StartRecoveryMatch(new PackLoadService().Load(ReferencePacksRoot));
        battle.ChooseCommand(BattleCommand.UseTechnique("thorn-jab"));
        battle.ChooseCommand(BattleCommand.SwitchTo("player-2"));
        var saved = NormalBattleMatchReplayJson.Serialize(battle.CaptureReplay());

        var reloaded = NormalBattleMatchReplayJson.Serialize(NormalBattleMatchReplayJson.Deserialize(saved));

        Assert.Equal(saved, reloaded);
    }

    [Fact]
    public void Configuration_round_trips_every_member_and_carryover_field()
    {
        var configuration = new NormalBattleMatchConfiguration(
            new BattleTeamSetup(
                "player",
                [
                    new BattleTeamMemberSetup("shade-weaver", "veteran", levelOverride: 40, selectedTechniqueIds: ["thorn-jab", "hex-mark"], masteryPoints: 3, unlockedTechniqueIds: ["decoy-split"]),
                    new BattleTeamMemberSetup("bulwark-seed"),
                ],
                "bulwark-seed"),
            new BattleTeamSetup("rival", ["cinder-kit"]),
            Seed: -7,
            PlayerCarryover: new BattleTeamCarryover(
                [
                    new BattleCombatantCarryover(
                        "shade-weaver",
                        12,
                        90,
                        new Dictionary<string, int> { ["thorn-jab"] = 4 },
                        [new BattleCarryoverToken("battle-focus", 2, null, "rival-1")],
                        new Dictionary<string, int> { ["force"] = -1 }),
                ],
                "shade-weaver"));

        var loaded = NormalBattleMatchReplayJson.Deserialize(
            NormalBattleMatchReplayJson.Serialize(new NormalBattleMatchReplay(configuration, []))).Configuration;

        var member = loaded.Player.Members[0];
        Assert.Equal(
            ("shade-weaver", "veteran", (int?)40, "thorn-jab,hex-mark", 3, "decoy-split"),
            (member.ArchetypeId, member.PresetId, member.LevelOverride, string.Join(',', member.SelectedTechniqueIds), member.MasteryPoints, string.Join(',', member.UnlockedTechniqueIds)));
        Assert.Equal(("bulwark-seed", "rival", "cinder-kit", -7), (loaded.Player.InitialArchetypeId, loaded.Rival.SideId, loaded.Rival.InitialArchetypeId, loaded.Seed));
        var carried = Assert.Single(loaded.PlayerCarryover!.Members);
        Assert.Equal(("shade-weaver", 12, 90, 4, -1), (carried.ArchetypeId, carried.CurrentHealth, carried.MaximumHealth, carried.TechniqueResources["thorn-jab"], carried.StatStages["force"]));
        Assert.Equal(new BattleCarryoverToken("battle-focus", 2, null, "rival-1"), Assert.Single(carried.Tokens));
        Assert.Equal("shade-weaver", loaded.PlayerCarryover.ActiveArchetypeId);
    }

    [Fact]
    public void Serialized_format_is_stable()
    {
        var replay = new NormalBattleMatchReplay(
            new NormalBattleMatchConfiguration(
                new BattleTeamSetup("player", ["shade-weaver"]),
                new BattleTeamSetup("rival", ["cinder-kit"]),
                Seed: 5),
            [
                new NormalBattleMatchReplayStep(
                    new BattleReplayManifest("1.0.0", "arena", "abc", 9, [TurnChoice.UseTechnique("player-1", "thorn-jab", "rival-1")], "e1")
                    {
                        CustomEffectRuntimeIdentity = "rt",
                    },
                    [RecoveryIdentity]),
                new NormalBattleMatchReplayStep(
                    new BattleReplayManifest("1.0.0", "arena", "abc", 10, [TurnChoice.Switch("rival-1", "rival-2")], "e2")
                    {
                        StepKind = BattleReplayStepKind.Replacement,
                    }),
            ]);

        var json = NormalBattleMatchReplayJson.Serialize(replay);

        Assert.Equal(
            """{"formatVersion":1,"configuration":{"seed":5,"player":{"sideId":"player","initialArchetypeId":"shade-weaver","members":[{"archetypeId":"shade-weaver","presetId":null,"levelOverride":null,"selectedTechniqueIds":[],"masteryPoints":0,"unlockedTechniqueIds":[]}]},"rival":{"sideId":"rival","initialArchetypeId":"cinder-kit","members":[{"archetypeId":"cinder-kit","presetId":null,"levelOverride":null,"selectedTechniqueIds":[],"masteryPoints":0,"unlockedTechniqueIds":[]}]},"playerCarryover":null},"steps":[{"manifest":{"stepKind":"round","engineVersion":"1.0.0","rulesetVersion":"arena","contentHash":"abc","customEffectRuntimeIdentity":"rt","seed":9,"choices":[{"kind":"useTechnique","userId":"player-1","techniqueId":"thorn-jab","targetId":"rival-1","incomingCombatantId":null,"targetSideId":null}],"eventLogHash":"e1"},"postTurnEffects":["tower-training-reserve-recovery;divisor=32"]},{"manifest":{"stepKind":"replacement","engineVersion":"1.0.0","rulesetVersion":"arena","contentHash":"abc","customEffectRuntimeIdentity":null,"seed":10,"choices":[{"kind":"switch","userId":"rival-1","techniqueId":null,"targetId":null,"incomingCombatantId":"rival-2","targetSideId":null}],"eventLogHash":"e2"},"postTurnEffects":[]}]}""",
            json);
    }

    [Fact]
    public void Frozen_format_version_1_document_still_loads()
    {
        var loaded = NormalBattleMatchReplayJson.Deserialize(FrozenFormatVersion1Document);

        Assert.Equal((5, "player", "rival"), (loaded.Configuration.Seed, loaded.Configuration.Player.SideId, loaded.Configuration.Rival.SideId));
        Assert.Equal(
            [
                ("1.0.0", "arena", "abc", BattleReplayStepKind.Round, "rt", 9, "e1", 1),
                ("1.0.0", "arena", "abc", BattleReplayStepKind.Replacement, null, 10, "e2", 0),
            ],
            loaded.Steps.Select(x => (x.Manifest.EngineVersion, x.Manifest.RulesetVersion, x.Manifest.ContentHash, x.Manifest.StepKind, x.Manifest.CustomEffectRuntimeIdentity, x.Manifest.Seed, x.Manifest.EventLogHash, x.PostTurnEffectIdentities.Count)));
        Assert.Equal(
            [TurnChoice.UseTechnique("player-1", "thorn-jab", "rival-1"), TurnChoice.Switch("rival-1", "rival-2")],
            loaded.Steps.SelectMany(x => x.Manifest.Choices));
        Assert.Equal([RecoveryIdentity], loaded.Steps[0].PostTurnEffectIdentities);
    }

    [Fact]
    public void Saved_steps_embed_the_manifest_in_the_engine_canonical_shape()
    {
        var manifest = new BattleReplayManifest("1.0.0", "arena", "abc", 9, [new TurnChoice(TurnChoiceKind.Switch, "player-1", "thorn-jab", "rival-1", "player-2", "rival")], "e1")
        {
            CustomEffectRuntimeIdentity = "rt",
            StepKind = BattleReplayStepKind.Replacement,
        };
        var replay = new NormalBattleMatchReplay(
            new NormalBattleMatchConfiguration(new BattleTeamSetup("player", ["shade-weaver"]), new BattleTeamSetup("rival", ["cinder-kit"]), Seed: 5),
            [new NormalBattleMatchReplayStep(manifest)]);

        var document = JsonNode.Parse(NormalBattleMatchReplayJson.Serialize(replay))!;

        Assert.Equal(BattleReplayManifestJson.Serialize(manifest), document["steps"]![0]!["manifest"]!.ToJsonString());
    }

    [Fact]
    public void Invalid_manifest_values_are_reported_under_their_path_in_the_document()
    {
        var document = SampleDocument();
        document["steps"]![0]!["manifest"]!["seed"] = 1.5;

        var exception = Assert.Throws<InvalidDataException>(() => NormalBattleMatchReplayJson.Deserialize(document.ToJsonString()));

        Assert.Contains("'$.steps[0].manifest.seed'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Carryover_maps_are_written_in_ordinal_key_order()
    {
        var configuration = new NormalBattleMatchConfiguration(
            new BattleTeamSetup("player", ["shade-weaver"]),
            new BattleTeamSetup("rival", ["cinder-kit"]),
            Seed: 0,
            PlayerCarryover: new BattleTeamCarryover(
            [
                new BattleCombatantCarryover("shade-weaver", 10, 10, statStages: new Dictionary<string, int> { ["ward"] = 1, ["force"] = 2, ["guard"] = -1 }),
            ]));

        var json = NormalBattleMatchReplayJson.Serialize(new NormalBattleMatchReplay(configuration, []));

        Assert.Contains("\"statStages\":{\"force\":2,\"guard\":-1,\"ward\":1}", json, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(0)]
    public void Unsupported_format_versions_are_rejected(int formatVersion)
    {
        var document = SampleDocument();
        document["formatVersion"] = formatVersion;

        Assert.Throws<InvalidDataException>(() => NormalBattleMatchReplayJson.Deserialize(document.ToJsonString()));
    }

    [Fact]
    public void Document_without_format_version_is_rejected()
    {
        var document = SampleDocument();
        document.Remove("formatVersion");

        Assert.Throws<InvalidDataException>(() => NormalBattleMatchReplayJson.Deserialize(document.ToJsonString()));
    }

    [Fact]
    public void Unknown_properties_are_rejected()
    {
        var document = SampleDocument();
        document["steps"]![0]!["manifest"]!["extra"] = true;

        Assert.Throws<InvalidDataException>(() => NormalBattleMatchReplayJson.Deserialize(document.ToJsonString()));
    }

    [Fact]
    public void Missing_required_properties_are_rejected()
    {
        var document = SampleDocument();
        document["steps"]![0]!["manifest"]!.AsObject().Remove("eventLogHash");

        Assert.Throws<InvalidDataException>(() => NormalBattleMatchReplayJson.Deserialize(document.ToJsonString()));
    }

    [Theory]
    [InlineData("1")]
    [InlineData("Round")]
    [InlineData("turn")]
    public void Step_kinds_other_than_their_names_are_rejected(string stepKind)
    {
        var document = SampleDocument();
        document["steps"]![0]!["manifest"]!["stepKind"] = stepKind;

        Assert.Throws<InvalidDataException>(() => NormalBattleMatchReplayJson.Deserialize(document.ToJsonString()));
    }

    [Fact]
    public void Numeric_step_kind_is_rejected()
    {
        var document = SampleDocument();
        document["steps"]![0]!["manifest"]!["stepKind"] = 1;

        Assert.Throws<InvalidDataException>(() => NormalBattleMatchReplayJson.Deserialize(document.ToJsonString()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Blank_post_turn_effect_identities_are_rejected(string identity)
    {
        var document = SampleDocument();
        document["steps"]![0]!["postTurnEffects"] = new JsonArray(identity);

        Assert.Throws<InvalidDataException>(() => NormalBattleMatchReplayJson.Deserialize(document.ToJsonString()));
    }

    [Fact]
    public void Invalid_team_setup_is_rejected_as_invalid_data()
    {
        var document = SampleDocument();
        document["configuration"]!["player"]!["members"] = new JsonArray();

        Assert.Throws<InvalidDataException>(() => NormalBattleMatchReplayJson.Deserialize(document.ToJsonString()));
    }

    [Fact]
    public void Configuration_with_the_same_side_for_both_teams_is_rejected()
    {
        var document = SampleDocument();
        document["configuration"]!["rival"]!["sideId"] = "Player";

        Assert.Throws<InvalidDataException>(() => NormalBattleMatchReplayJson.Deserialize(document.ToJsonString()));
    }

    [Fact]
    public void Malformed_json_is_rejected_as_invalid_data()
    {
        Assert.Throws<InvalidDataException>(() => NormalBattleMatchReplayJson.Deserialize("{\"formatVersion\":1,"));
    }

    [Fact]
    public void Tower_reserve_recovery_identity_names_its_divisor()
    {
        Assert.Equal(RecoveryIdentity, TowerTrainingReserveRecoveryEffect.Instance.Identity);
    }

    [Fact]
    public void Default_catalog_resolves_tower_reserve_recovery()
    {
        Assert.True(BattleTurnStateEffectCatalog.Default.TryResolve(RecoveryIdentity, out var effect));
        Assert.Same(TowerTrainingReserveRecoveryEffect.Instance, effect);
    }

    [Fact]
    public void Catalog_rejects_duplicate_identities()
    {
        Assert.Throws<ArgumentException>(() => new BattleTurnStateEffectCatalog([new CountingEffect("a"), new CountingEffect("a")]));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void Catalog_rejects_blank_identities(string identity)
    {
        Assert.Throws<ArgumentException>(() => new BattleTurnStateEffectCatalog([new CountingEffect(identity)]));
    }

    [Fact]
    public void Battle_rejects_post_turn_effects_without_identity()
    {
        var session = new PackLoadService().Load(ReferencePacksRoot);

        Assert.Throws<ArgumentException>(() => BattleSession.Start(
            session,
            new BattleTeamSetup("player", ["shade-weaver"]),
            new BattleTeamSetup("rival", ["cinder-kit"]),
            postTurnEffects: [new CountingEffect(" ")]));
    }

    private static JsonObject SampleDocument()
    {
        var replay = new NormalBattleMatchReplay(
            new NormalBattleMatchConfiguration(new BattleTeamSetup("player", ["shade-weaver"]), new BattleTeamSetup("rival", ["cinder-kit"]), Seed: 5),
            [new NormalBattleMatchReplayStep(new BattleReplayManifest("1.0.0", "arena", "abc", 9, [TurnChoice.Switch("player-1", "player-2")], "e1"), [RecoveryIdentity])]);
        var document = JsonNode.Parse(NormalBattleMatchReplayJson.Serialize(replay))!.AsObject();
        Assert.NotNull(NormalBattleMatchReplayJson.Deserialize(document.ToJsonString()));
        return document;
    }

    private static BattleSession StartRecoveryMatch(LoadedPackSession session)
    {
        return BattleSession.Start(
            session,
            new BattleTeamSetup("player", ["shade-weaver", "bulwark-seed"], "shade-weaver"),
            new BattleTeamSetup("rival", ["bulwark-seed"], "bulwark-seed"),
            new FixedCommandStrategy(BattleCommand.UseTechnique("thorn-jab")),
            seed: 11,
            postTurnEffects: [TowerTrainingReserveRecoveryEffect.Instance]);
    }

    private static BattleState PlayToTheEnd(BattleSession battle)
    {
        BattleState? state = null;
        for (var turn = 0; turn < 80 && battle.ScreenState.Outcome.Kind == BattleOutcomeKind.InProgress; turn++)
        {
            var actions = battle.ScreenState.Actions.Where(x => x.IsEnabled && x.Kind is BattleActionKind.Technique or BattleActionKind.Replacement).ToArray();
            var action = actions[turn % actions.Length];
            var command = action.Kind == BattleActionKind.Replacement
                ? BattleCommand.ReplaceWith(action.IncomingCombatantId!)
                : BattleCommand.UseTechnique(action.TechniqueId!);
            state = battle.ChooseCommand(command).TurnResult.State;
        }

        Assert.NotEqual(BattleOutcomeKind.InProgress, battle.ScreenState.Outcome.Kind);
        return state!;
    }

    private static string Snapshot(BattleState state)
    {
        var combatants = state.Combatants
            .OrderBy(x => x.Id, StringComparer.Ordinal)
            .Select(x => $"{x.Id}:{x.ArchetypeId}:{x.CurrentHealth}:{string.Join('+', x.Tokens.Select(t => $"{t.Id}/{t.Stacks}/{t.Duration}").Order(StringComparer.Ordinal))}");
        var actives = state.Sides.OrderBy(x => x.Id, StringComparer.Ordinal).Select(x => $"{x.Id}>{x.ActiveCombatantId}");
        var field = state.FieldTokens.Select(t => $"{t.Id}/{t.Stacks}/{t.Duration}").Order(StringComparer.Ordinal);
        return $"round {state.RoundNumber}; field {string.Join('+', field)}; {string.Join("; ", actives)}; {string.Join("; ", combatants)}";
    }

    private static string Describe(NormalBattleMatchReplayResult result)
    {
        return string.Join(", ", result.Steps.SelectMany((x, i) => x.Mismatches.Select(m => $"{i}:{m.Kind}"))
            .Concat(result.PostTurnEffectDrifts.Select(x => $"{x.StepIndex}:effect {x.Identity}")));
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Spritefury.Arena.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not find Spritefury.Arena.slnx.");
    }

    private sealed class FixedCommandStrategy(BattleCommand command) : IBattleOpponentStrategy
    {
        public BattleCommand ChooseCommand(BattleDecisionContext context) => command;

        public string ChooseReplacement(BattleDecisionContext context) => string.Empty;
    }

    private sealed class CountingEffect(string identity) : IBattleTurnStateEffect
    {
        public int Applications { get; private set; }

        public string Identity => identity;

        public void Apply(LoadedPackSession session, NormalBattleSetup setup) => Applications++;
    }
}
