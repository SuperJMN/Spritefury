using System.Reflection;
using SuppaBattle.Core;
using SuppaBattle.Presentation;

namespace Spritefury.Arena.Tests;

public sealed class BattleSessionTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), $"spritefury-arena-session-{Guid.NewGuid():N}");

    public BattleSessionTests()
    {
        Directory.CreateDirectory(root);
    }

    [Fact]
    public void Start_uses_background_override_for_initial_and_playback_states()
    {
        WriteDemoRulesPack(root);
        WriteDemoAssetsPack(Path.Combine(root, "assets"));
        WriteDemoRosterPack(Path.Combine(root, "roster"));
        var loaded = new PackLoadService().Load(root);
        var battlefield = new BattleSceneAssetReference(
            "tower-floor-01-hive",
            Path.Combine(root, "assets/background/tower-floor-01-hive.png"),
            "background",
            IsAnimated: false);

        var session = BattleSession.Start(
            loaded,
            "spark-kit",
            "stone-bulwark",
            battleBackground: battlefield);
        var playback = session.ChooseAction("jab");

        Assert.Equal(battlefield, session.ScreenState.BattleBackground);
        Assert.Equal(battlefield, playback.ScreenState.BattleBackground);
        Assert.All(playback.PlaybackFrames, frame => Assert.Equal(battlefield, frame.State.BattleBackground));
    }

    [Fact]
    public void Start_exposes_active_combatants_actions_health_and_assets()
    {
        WriteDemoRulesPack(root);
        WriteDemoAssetsPack(Path.Combine(root, "assets"));
        WriteDemoRosterPack(Path.Combine(root, "roster"));
        var loaded = new PackLoadService().Load(root);

        var session = BattleSession.Start(loaded, "spark-kit", "stone-bulwark");

        Assert.Equal("Spark Kit", session.ScreenState.Player.DisplayName);
        Assert.Equal("Stone Bulwark", session.ScreenState.Enemy.DisplayName);
        Assert.Equal("100/100", session.ScreenState.Player.HealthText);
        Assert.Equal("100/100", session.ScreenState.Enemy.HealthText);
        Assert.True(session.ScreenState.Player.ShowHealthText);
        Assert.False(session.ScreenState.Enemy.ShowHealthText);
        Assert.Equal(BattleOutcomeKind.InProgress, session.ScreenState.Outcome.Kind);
        Assert.Equal(["jab"], session.ScreenState.Actions.Select(x => x.TechniqueId ?? string.Empty).ToArray());
        Assert.All(session.ScreenState.Actions, x => Assert.True(x.IsEnabled));
        var jabAction = Assert.Single(session.ScreenState.Actions, x => x.TechniqueId == "jab");
        Assert.NotNull(jabAction.Resource);
        Assert.Equal("EN", jabAction.Resource!.Label);
        Assert.Equal(6, jabAction.Resource.Current);
        Assert.Equal(6, jabAction.Resource.Maximum);
        Assert.Equal(2, jabAction.Resource.Cost);
        Assert.Equal(3, jabAction.Resource.RemainingUses);
        Assert.Equal(3, jabAction.Resource.MaximumUses);
        Assert.Equal(
            Path.Combine(root, "assets", "combatants/spark-kit/back.png"),
            session.ScreenState.Player.BackAsset?.SourcePath);
        Assert.Equal(
            Path.Combine(root, "assets", "combatants/stone-bulwark/front.png"),
            session.ScreenState.Enemy.FrontAsset?.SourcePath);
    }

    [Fact]
    public void Pending_continuation_exposes_only_the_continuing_action()
    {
        WriteContinuationPack(root);
        var loaded = new PackLoadService().Load(root);
        var session = BattleSession.Start(
            loaded,
            new BattleTeamSetup("player", ["spark-kit", "glass-wisp"], "spark-kit"),
            new BattleTeamSetup("rival", ["stone-bulwark"], "stone-bulwark"),
            new FixedOpponentStrategy(BattleCommand.UseTechnique("wait")));

        Assert.Contains(session.ScreenState.Actions, x => x.TechniqueId == "jab");
        Assert.Contains(session.ScreenState.Actions, x => x.Kind == BattleActionKind.Switch);

        var charging = session.ChooseAction("dig");

        Assert.Equal("dig", charging.TurnResult.State.GetCombatant("player-1").PendingTechniqueId);
        var action = Assert.Single(session.ScreenState.Actions);
        Assert.Equal(BattleActionKind.Technique, action.Kind);
        Assert.Equal("dig", action.TechniqueId);
        Assert.Equal("Dig", action.DisplayName);
        Assert.True(action.IsEnabled);

        var release = session.ChooseCommand(BattleCommand.UseTechnique(action.TechniqueId!));

        Assert.Null(release.TurnResult.State.GetCombatant("player-1").PendingTechniqueId);
        Assert.Equal(35, release.TurnResult.State.GetCombatant("rival-1").CurrentHealth);
    }

    [Fact]
    public void Rival_pending_continuation_uses_continuation_when_strategy_requests_switch()
    {
        WriteContinuationPack(root);
        var loaded = new PackLoadService().Load(root);
        var setup = NormalBattleService.Create(
            loaded,
            new BattleTeamSetup("player", ["stone-bulwark"], "stone-bulwark"),
            new BattleTeamSetup("rival", ["spark-kit", "glass-wisp"], "spark-kit"));

        var charge = NormalBattleService.ExecuteRoundDetailed(
            loaded,
            setup,
            BattleCommand.UseTechnique("wait"),
            new FixedOpponentStrategy(BattleCommand.UseTechnique("dig")));
        setup = setup with { State = charge.Result.State };

        Assert.Equal("dig", setup.State.GetCombatant("rival-1").PendingTechniqueId);

        var release = NormalBattleService.ExecuteRoundDetailed(
            loaded,
            setup,
            BattleCommand.UseTechnique("wait"),
            new FixedOpponentStrategy(BattleCommand.SwitchTo("rival-2")));

        Assert.Equal(BattleCommand.UseTechnique("dig"), release.RivalCommand);
        Assert.Equal("rival-1", release.Result.State.GetSide("rival").ActiveCombatantId);
        Assert.Null(release.Result.State.GetCombatant("rival-1").PendingTechniqueId);
        Assert.Equal(35, release.Result.State.GetCombatant("player-1").CurrentHealth);
    }

    [Fact]
    public void Player_pending_continuation_rejects_switch_command()
    {
        WriteContinuationPack(root);
        var loaded = new PackLoadService().Load(root);
        var session = BattleSession.Start(
            loaded,
            new BattleTeamSetup("player", ["spark-kit", "glass-wisp"], "spark-kit"),
            new BattleTeamSetup("rival", ["stone-bulwark"], "stone-bulwark"),
            new FixedOpponentStrategy(BattleCommand.UseTechnique("wait")));

        session.ChooseAction("dig");

        var reserve = session.ScreenState.PlayerSide.Team.Single(x => x.ArchetypeId == "glass-wisp");
        Assert.Throws<InvalidOperationException>(() => session.ChooseCommand(BattleCommand.SwitchTo(reserve.BattleId)));
        var action = Assert.Single(session.ScreenState.Actions);
        Assert.Equal(BattleActionKind.Technique, action.Kind);
        Assert.Equal("dig", action.TechniqueId);
    }

    [Fact]
    public void Start_resolves_combat_assets_when_preview_labels_are_localized()
    {
        WriteDemoRulesPack(root);
        WriteDemoAssetsPack(Path.Combine(root, "assets"));
        WriteDemoRosterPack(Path.Combine(root, "roster"));
        var loaded = new PackLoadService().Load(root, "es");

        var session = BattleSession.Start(loaded, "spark-kit", "stone-bulwark");

        Assert.Equal(["Frente", "Espalda"], loaded.Combatants.Single(x => x.Id == "spark-kit").AssetPreviews.Select(x => x.Label).ToArray());
        Assert.Equal("spark-kit-front", session.ScreenState.Player.FrontAsset?.AssetId);
        Assert.Equal("spark-kit-back", session.ScreenState.Player.BackAsset?.AssetId);
        Assert.Equal("stone-bulwark-front", session.ScreenState.Enemy.FrontAsset?.AssetId);
        Assert.Equal("stone-bulwark-back", session.ScreenState.Enemy.BackAsset?.AssetId);
    }

    [Fact]
    public void Choose_action_returns_presentation_steps_and_updates_screen_state()
    {
        WriteDemoRulesPack(root);
        WriteDemoAssetsPack(Path.Combine(root, "assets"));
        WriteDemoRosterPack(Path.Combine(root, "roster"));
        var loaded = new PackLoadService().Load(root);
        var session = BattleSession.Start(loaded, "spark-kit", "stone-bulwark");

        var playback = session.ChooseAction("jab");

        Assert.False(session.ScreenState.IsPlaybackLocked);
        Assert.Equal(65, session.ScreenState.Enemy.CurrentHealth);
        Assert.NotEmpty(playback.PlaybackFrames);
        var introFrame = playback.PlaybackFrames[0];
        Assert.True(introFrame.State.IsPlaybackLocked);
        Assert.Equal(BattlePresentationTimings.IntroDelayMilliseconds, introFrame.DelayMilliseconds);
        Assert.All(introFrame.State.Actions, x => Assert.False(x.IsEnabled));

        var animatedDamage = Assert.Single(playback.PlaybackFrames, x => x.HealthAnimation?.CombatantId == "rival-1");
        Assert.Equal(BattlePresentationTimings.PostAnimationDelayMilliseconds, animatedDamage.DelayMilliseconds);
        Assert.Equal(1400, animatedDamage.HealthAnimation!.DurationMilliseconds);
        Assert.Equal(65, animatedDamage.State.Enemy.CurrentHealth);
        Assert.Equal(100d, animatedDamage.State.Enemy.DisplayedHealthPercent);
        var animatedDamageIndex = playback.PlaybackFrames.ToList().IndexOf(animatedDamage);
        Assert.Equal(65d, playback.PlaybackFrames[animatedDamageIndex + 1].State.Enemy.DisplayedHealthPercent);

        Assert.Contains(playback.PresentationSteps, x =>
            x.Kind == BattleTimelineStepKind.TechniqueUsed
            && x.SubjectId == "player-1"
            && x.Text == "Spark Kit uses Jab.");
        var enemyDamage = Assert.Single(playback.PresentationSteps, x =>
            x.Kind == BattleTimelineStepKind.Damage
            && x.SubjectId == "rival-1");
        Assert.Equal(35, enemyDamage.Value);
        Assert.Equal(35, enemyDamage.FinalValue);
        Assert.Contains(session.ScreenState.Log, x => x.Contains("Stone Bulwark takes 35 damage.", StringComparison.Ordinal));
        Assert.Contains(session.ScreenState.Narration, x =>
            x.EventKind == BattleEventKind.DamageApplied
            && x.SubjectId == "rival-1"
            && x.SourceId == "jab"
            && x.Value == 35);
    }

    [Fact]
    public async Task Optional_trigger_failures_are_kept_out_of_player_narration()
    {
        WriteOptionalTriggerPack(root);
        var loaded = new PackLoadService().Load(root, "es-ES");
        var session = BattleSession.Start(
            loaded,
            "spark-kit",
            "stone-bulwark",
            new FixedOpponentStrategy(BattleCommand.UseTechnique("brace")));

        var playback = session.ChooseAction("jab");

        Assert.Contains(playback.TurnResult.Messages, x => x.Kind == BattleEventKind.ChanceFailed);
        Assert.DoesNotContain(playback.PresentationSteps, x => x.EventKind == BattleEventKind.ChanceFailed);
        Assert.DoesNotContain(playback.ScreenState.Narration, x => x.EventKind == BattleEventKind.ChanceFailed);
        Assert.DoesNotContain(playback.PlaybackFrames, x => x.State.CurrentNarration?.EventKind == BattleEventKind.ChanceFailed);
        Assert.DoesNotContain(playback.ScreenState.Log, x => x.Contains("no activa", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Presentation_hidden_tokens_stay_in_rules_state_without_player_facing_noise()
    {
        WritePresentationHiddenTokenPack(root);
        var loaded = new PackLoadService().Load(root, "es-ES");
        var session = BattleSession.Start(
            loaded,
            "spark-kit",
            "stone-bulwark",
            new FixedOpponentStrategy(BattleCommand.UseTechnique("wait")));

        var playback = session.ChooseAction("brace");

        Assert.Contains(playback.TurnResult.Messages, x =>
            x.Kind == BattleEventKind.TokenApplied
            && string.Equals(x.DetailId, "guard-chain", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(playback.TurnResult.State.GetCombatant("player-1").Tokens, x => x.Id == "guard-chain");
        Assert.Contains(playback.TurnResult.State.GetSide("player").Tokens, x => x.Id == "side-counter");
        Assert.Contains(playback.TurnResult.State.FieldTokens, x => x.Id == "field-counter");

        Assert.Contains(playback.ScreenState.Player.Tokens, x => x.Id == "guarded");
        Assert.DoesNotContain(playback.ScreenState.Player.Tokens, x => x.Id == "guard-chain");
        Assert.DoesNotContain(playback.ScreenState.PlayerSide.Tokens, x => x.Id == "side-counter");
        Assert.DoesNotContain(playback.ScreenState.FieldTokens, x => x.Id == "field-counter");

        var narration = string.Join('\n', playback.ScreenState.Narration.Select(x => x.Text));
        Assert.Contains("Kit Chispa se protegió.", narration);
        Assert.DoesNotContain("NO MOSTRAR", narration, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Cadena interna", narration, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Marcador interno", narration, StringComparison.OrdinalIgnoreCase);

        Assert.Contains(playback.PresentationSteps, x =>
            x.EventKind == BattleEventKind.TokenApplied
            && string.Equals(x.DetailId, "guard-chain", StringComparison.OrdinalIgnoreCase)
            && x.Visibility == BattleTimelineStepVisibility.Silent);
        Assert.Contains(playback.PresentationSteps, x =>
            x.EventKind == BattleEventKind.TokenApplied
            && string.Equals(x.DetailId, "side-counter", StringComparison.OrdinalIgnoreCase)
            && x.Visibility == BattleTimelineStepVisibility.Silent);
        Assert.Contains(playback.PresentationSteps, x =>
            x.EventKind == BattleEventKind.TokenApplied
            && string.Equals(x.DetailId, "field-counter", StringComparison.OrdinalIgnoreCase)
            && x.Visibility == BattleTimelineStepVisibility.Silent);
    }

    [Fact]
    public async Task Failure_text_can_narrate_blocked_action_attempt_without_exposing_defensive_setup()
    {
        WriteBlockedActionNarrationPack(root);
        var loaded = new PackLoadService().Load(root, "es-ES");
        var session = BattleSession.Start(
            loaded,
            "spark-kit",
            "stone-bulwark",
            new FixedOpponentStrategy(BattleCommand.UseTechnique("brace")));

        var playback = session.ChooseAction("jab");

        var narration = playback.ScreenState.Narration.Select(x => x.Text).ToArray();
        Assert.Equal(
            [
                "Kit Chispa usa Puñetazo.",
                "Baluarte Piedra se protegió."
            ],
            narration);
        Assert.Contains(playback.TurnResult.Messages, x =>
            x.Kind == BattleEventKind.ActionFailed
            && string.Equals(x.DetailId, "guard.block", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(playback.ScreenState.Log, x => x.Contains("Baluarte Piedra usa Protegerse.", StringComparison.Ordinal));
        Assert.DoesNotContain(playback.ScreenState.Log, x => x.Contains("Cadena interna", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Pack_battle_text_localizes_status_application_and_action_blocking()
    {
        WriteLocalizedStatusTextPack(root);
        var loaded = new PackLoadService().Load(root, "es-ES");
        var session = BattleSession.Start(
            loaded,
            "spark-kit",
            "stone-bulwark",
            new FixedOpponentStrategy(BattleCommand.UseTechnique("jab")));

        var playback = session.ChooseAction("sleep-dust");

        Assert.Contains(playback.ScreenState.Narration, x => x.Text == "Baluarte Piedra se ha dormido.");
        Assert.Contains(playback.ScreenState.Narration, x => x.Text == "Baluarte Piedra está dormido.");
        Assert.DoesNotContain(playback.PresentationSteps, x =>
            x.Kind == BattleTimelineStepKind.TechniqueUsed
            && x.SubjectId == "rival-1"
            && x.SourceId == "jab");
        Assert.DoesNotContain(playback.PlaybackFrames, x =>
            x.VisualCue?.SubjectId == "rival-1"
            && x.VisualCue.SourceId == "jab");
        Assert.DoesNotContain(playback.ScreenState.Narration, x => x.Text.Contains("sleep", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Battle_screen_uses_session_locale_for_actions_resources_tokens_and_narration()
    {
        WritePack(root, """
        {
          "id": "localized-battle",
          "ruleset": {
            "id": "localized-battle",
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "physical": "attack", "default": "attack" },
              "defenseByCategory": { "physical": "defense", "default": "defense" }
            },
            "affinities": [
              { "id": "neutral", "displayNames": { "en": "Neutral", "es": "Neutro" } }
            ],
            "tokens": [
              { "id": "guarded", "scope": "combatant", "displayNames": { "en": "Guarded", "es": "Guardia" } }
            ],
            "techniques": [
              {
                "id": "brace",
                "displayName": "Brace",
                "displayNames": { "en": "Brace", "es": "Cubrirse" },
                "affinityId": "neutral",
                "categoryId": "physical",
                "power": 0,
                "accuracy": 100,
                "baseResource": 6,
                "resourceCost": 2,
                "targeting": "self",
                "effects": [
                  { "phase": "afterAction", "kind": "applyToken", "target": "user", "tokenId": "guarded", "duration": 2 }
                ]
              }
            ],
            "combatants": [
              {
                "id": "spark-kit",
                "displayName": "Spark Kit",
                "displayNames": { "en": "Spark Kit", "es": "Kit Chispa" },
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 30, "defense": 20, "speed": 25 },
                "techniqueIds": [ "brace" ]
              },
              {
                "id": "stone-bulwark",
                "displayName": "Stone Bulwark",
                "displayNames": { "en": "Stone Bulwark", "es": "Baluarte Piedra" },
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 20, "defense": 15, "speed": 10 },
                "techniqueIds": [ "brace" ]
              }
            ]
          },
          "presentation": {
            "techniqueResourceStyle": {
              "shortNames": { "en": "Uses", "es": "Usos" },
              "displayNames": { "en": "Uses", "es": "Usos" }
            }
          }
        }
        """);
        var loaded = new PackLoadService().Load(root, "es-ES");
        var session = BattleSession.Start(
            loaded,
            "spark-kit",
            "stone-bulwark",
            new FixedOpponentStrategy(BattleCommand.UseTechnique("brace")));

        Assert.Equal("Kit Chispa", session.ScreenState.Player.DisplayName);
        var action = Assert.Single(session.ScreenState.Actions, x => x.TechniqueId == "brace");
        Assert.Equal("Cubrirse", action.DisplayName);
        Assert.Equal("Usos", action.Resource?.Label);

        session.ChooseAction("brace");

        Assert.Contains(session.ScreenState.Player.Tokens, token => token.Id == "guarded" && token.DisplayName == "Guardia");
        Assert.Contains(session.ScreenState.Log, line => line.Contains("Kit Chispa usa Cubrirse.", StringComparison.Ordinal));
    }

    [Fact]
    public void Battle_screen_exposes_localized_stat_stage_badges()
    {
        WriteStatStagePack(root);
        var loaded = new PackLoadService().Load(root, "es-ES");
        var session = BattleSession.Start(
            loaded,
            "spark-kit",
            "stone-bulwark",
            new FixedOpponentStrategy(BattleCommand.UseTechnique("wait")));

        Assert.Empty(session.ScreenState.Player.StatStages);

        session.ChooseAction("focus");

        Assert.Equal(
            ["Atq. +1", "Atq. Sp. +2", "Vel. -1"],
            session.ScreenState.Player.StatStages.Select(x => x.DisplayText).ToArray());
        Assert.Equal(
            ["attack", "specialAttack", "speed"],
            session.ScreenState.Player.StatStages.Select(x => x.StatId).ToArray());
    }

    [Fact]
    public void Battle_screen_exposes_styled_affinity_chips_with_slash_separators()
    {
        WriteStyledAffinityPack(root);
        var loaded = new PackLoadService().Load(root, "es-ES");

        var session = BattleSession.Start(
            loaded,
            "spark-kit",
            "stone-bulwark",
            new FixedOpponentStrategy(BattleCommand.UseTechnique("wait")));

        Assert.Equal(
            ["Neutro", "Chispa"],
            session.ScreenState.Player.Affinities.Select(x => x.DisplayName).ToArray());
        Assert.Equal(
            ["#62748E", "#F2C94C"],
            session.ScreenState.Player.Affinities.Select(x => x.AccentColor).ToArray());
        Assert.Equal(
            ["#F8FAFC", "#141414"],
            session.ScreenState.Player.Affinities.Select(x => x.ForegroundColor).ToArray());
        Assert.Equal(
            ["/", ""],
            session.ScreenState.Player.Affinities.Select(x => x.SeparatorAfter).ToArray());
        Assert.Equal("Neutro / Chispa", session.ScreenState.Player.AffinitiesSummary);
    }

    [Fact]
    public void Battle_screen_exposes_combatant_level_when_ruleset_declares_level_stat()
    {
        WriteLeveledPack(root);
        var loaded = new PackLoadService().Load(root, "es-ES");
        var session = BattleSession.Start(
            loaded,
            new BattleTeamSetup("player", [new BattleTeamMemberSetup("spark-kit", "default")], "spark-kit"),
            new BattleTeamSetup("rival", [new BattleTeamMemberSetup("stone-bulwark", "default", levelOverride: 75)], "stone-bulwark"));

        Assert.True(session.ScreenState.Player.HasLevel);
        Assert.Equal(50, session.ScreenState.Player.Level);
        Assert.Equal("Nv. 50", session.ScreenState.Player.LevelText);
        Assert.True(session.ScreenState.Enemy.HasLevel);
        Assert.Equal(75, session.ScreenState.Enemy.Level);
        Assert.Equal("Nv. 75", session.ScreenState.Enemy.LevelText);
        Assert.Equal(
            $"{session.ScreenState.Player.DisplayName} {session.ScreenState.Player.LevelText}",
            session.ScreenState.Player.DisplayTitleText);
        Assert.Equal(
            $"{session.ScreenState.Enemy.DisplayName} {session.ScreenState.Enemy.LevelText}",
            session.ScreenState.Enemy.DisplayTitleText);
    }

    [Fact]
    public void Battle_screen_omits_combatant_level_when_no_level_stat_is_available()
    {
        WriteDemoRulesPack(root);
        WriteDemoAssetsPack(Path.Combine(root, "assets"));
        WriteDemoRosterPack(Path.Combine(root, "roster"));
        var loaded = new PackLoadService().Load(root);

        var session = BattleSession.Start(loaded, "spark-kit", "stone-bulwark");

        Assert.False(session.ScreenState.Player.HasLevel);
        Assert.Null(session.ScreenState.Player.Level);
        Assert.Equal(string.Empty, session.ScreenState.Player.LevelText);
        Assert.False(session.ScreenState.Enemy.HasLevel);
        Assert.Null(session.ScreenState.Enemy.Level);
        Assert.Equal(string.Empty, session.ScreenState.Enemy.LevelText);
        Assert.Equal(session.ScreenState.Player.DisplayName, session.ScreenState.Player.DisplayTitleText);
        Assert.Equal(session.ScreenState.Enemy.DisplayName, session.ScreenState.Enemy.DisplayTitleText);
    }

    [Fact]
    public async Task Choose_action_attaches_pack_animation_to_technique_frame()
    {
        WriteDemoRulesPack(root);
        WriteDemoAssetsPack(Path.Combine(root, "assets"));
        WritePack(Path.Combine(root, "animations"), """
        {
          "id": "arena-animations",
          "presentation": {
            "animations": [
              {
                "id": "jab",
                "root": {
                  "kind": "sequence",
                  "steps": [
                    { "kind": "lunge", "actor": "user", "distance": 24, "durationMs": 80 },
                    { "kind": "shakeActor", "target": "target", "amplitude": 5, "durationMs": 120 },
                    { "kind": "returnActor", "actor": "user", "durationMs": 90 }
                  ]
                }
              }
            ]
          }
        }
        """);
        WriteDemoRosterPack(Path.Combine(root, "roster"));
        var loaded = new PackLoadService().Load(root);
        var session = BattleSession.Start(loaded, "spark-kit", "stone-bulwark");

        var playback = session.ChooseAction("jab");

        var frame = Assert.Single(playback.PlaybackFrames, x =>
            x.VisualCue?.SourceId == "jab"
            && x.VisualCue.SubjectId == "player-1");
        Assert.Equal("player-1", frame.VisualCue!.SubjectId);
        Assert.Equal("rival-1", frame.VisualCue.TargetId);
        Assert.IsType<SequenceStep>(frame.VisualCue.Root);
        Assert.Contains(frame.VisualCue.Calculations, calculation =>
            calculation.Kind == CalculationKind.Damage
            && calculation.SubjectId == "player-1"
            && calculation.TargetId == "rival-1"
            && calculation.SourceId == "jab");
        Assert.Contains(playback.PlaybackFrames, x =>
            x.VisualCue?.SourceId == "jab"
            && x.VisualCue.SubjectId == "rival-1"
            && x.VisualCue.TargetId == "player-1");
    }

    [Fact]
    public async Task Sync_delay_counts_flock_and_rising_particle_steps_before_damage()
    {
        WriteDemoRulesPack(root);
        WriteDemoAssetsPack(Path.Combine(root, "assets"));
        WritePack(Path.Combine(root, "animations"), """
        {
          "id": "arena-animations",
          "presentation": {
            "animations": [
              {
                "id": "jab",
                "root": {
                  "kind": "sequence",
                  "steps": [
                    {
                      "kind": "projectileFlock",
                      "spriteKey": "ice",
                      "origin": "projectileOrigin",
                      "destination": "targetCenter",
                      "count": 4,
                      "launchWindowMs": 100,
                      "travelDurationMs": 200
                    },
                    {
                      "kind": "risingParticles",
                      "target": "targetCenter",
                      "count": 3,
                      "durationMs": 150,
                      "staggerDelayMs": 25
                    },
                    { "kind": "syncBattleEvent", "eventKind": "damageApplied", "sourceId": "jab", "occurrence": 1, "pauseMs": 80 }
                  ]
                }
              }
            ],
            "assets": [
              { "id": "ice", "path": "effects/ice.png", "kind": "sprite" }
            ]
          }
        }
        """);
        WriteDemoRosterPack(Path.Combine(root, "roster"));
        var loaded = new PackLoadService().Load(root);
        var session = BattleSession.Start(loaded, "spark-kit", "stone-bulwark");

        var playback = session.ChooseAction("jab");

        var frame = Assert.Single(playback.PlaybackFrames, x =>
            x.VisualCue?.SourceId == "jab"
            && x.VisualCue.SubjectId == "player-1");
        Assert.True(frame.ContinueVisualCueAfterDelay);
        Assert.Equal(500, frame.DelayMilliseconds);
    }

    [Fact]
    public async Task Sync_events_match_token_details_and_keep_visual_cue_alive_until_later_sync()
    {
        WritePack(root, """
        {
          "id": "arena-rules",
          "ruleset": {
            "id": "arena-rules",
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "physical": "attack", "default": "attack" },
              "defenseByCategory": { "physical": "defense", "default": "defense" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "affinities": [
              { "id": "neutral" }
            ],
            "tokens": [
              { "id": "guarded", "scope": "combatant" },
              { "id": "charged", "scope": "combatant" }
            ],
            "techniques": [
              {
                "id": "brace",
                "displayName": "Brace",
                "affinityId": "neutral",
                "categoryId": "physical",
                "power": 0,
                "accuracy": 100,
                "targeting": "self",
                "effects": [
                  { "phase": "afterAction", "kind": "applyToken", "target": "user", "tokenId": "guarded", "duration": 2 },
                  { "phase": "afterAction", "kind": "applyToken", "target": "user", "tokenId": "charged", "duration": 2 }
                ]
              }
            ]
          },
          "presentation": {
            "animations": [
              {
                "id": "brace",
                "root": {
                  "kind": "sequence",
                  "steps": [
                    { "kind": "wait", "durationMs": 120 },
                    { "kind": "syncBattleEvent", "eventKind": "tokenApplied", "sourceId": "brace", "detailId": "guarded", "occurrence": 1, "pauseMs": 40 },
                    { "kind": "wait", "durationMs": 240 },
                    { "kind": "syncBattleEvent", "eventKind": "tokenApplied", "sourceId": "brace", "detailId": "charged", "occurrence": 1, "pauseMs": 40 }
                  ]
                }
              }
            ]
          }
        }
        """);
        WritePack(Path.Combine(root, "roster"), """
        {
          "id": "arena-roster",
          "ruleset": {
            "id": "arena-roster",
            "combatants": [
              {
                "id": "spark-kit",
                "displayName": "Spark Kit",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 30, "defense": 20, "speed": 25 },
                "techniqueIds": [ "brace" ]
              },
              {
                "id": "stone-bulwark",
                "displayName": "Stone Bulwark",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 20, "defense": 15, "speed": 10 },
                "techniqueIds": [ "brace" ]
              }
            ]
          }
        }
        """);
        var loaded = new PackLoadService().Load(root);
        var session = BattleSession.Start(loaded, "spark-kit", "stone-bulwark");

        var playback = session.ChooseAction("brace");

        var techniqueFrame = Assert.Single(playback.PlaybackFrames, x =>
            x.VisualCue?.SourceId == "brace"
            && x.VisualCue.SubjectId == "player-1");
        Assert.Equal(120, techniqueFrame.DelayMilliseconds);
        Assert.True(techniqueFrame.ContinueVisualCueAfterDelay);

        var guardedFrame = Assert.Single(playback.PlaybackFrames, x =>
            x.State.Timeline.LastOrDefault() is { SubjectId: "player-1" } step
            && string.Equals(step.DetailId, "guarded", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(guardedFrame.State.Player.Tokens, token => token.Id == "guarded");
        Assert.DoesNotContain(guardedFrame.State.Player.Tokens, token => token.Id == "charged");
        Assert.Equal(280, guardedFrame.DelayMilliseconds);
        Assert.True(guardedFrame.ContinueVisualCueAfterDelay);

        var chargedFrame = Assert.Single(playback.PlaybackFrames, x =>
            x.State.Timeline.LastOrDefault() is { SubjectId: "player-1" } step
            && string.Equals(step.DetailId, "charged", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(chargedFrame.State.Player.Tokens, token => token.Id == "guarded");
        Assert.Contains(chargedFrame.State.Player.Tokens, token => token.Id == "charged");
    }

    [Fact]
    public async Task Knockout_attaches_pack_animation_for_defeated_combatant_after_health_reaches_zero()
    {
        WriteDemoRulesPack(root);
        WriteDemoAssetsPack(Path.Combine(root, "assets"));
        WritePack(Path.Combine(root, "animations"), """
        {
          "id": "arena-animations",
          "presentation": {
            "animations": [
              {
                "id": "faint:glass-wisp",
                "root": {
                  "kind": "parallel",
                  "steps": [
                    { "kind": "playSound", "soundId": "glass-wisp-death" },
                    {
                      "kind": "emitParticles",
                      "particleAssetId": "glass-wisp-death-dot",
                      "origin": "user",
                      "count": 24,
                      "spreadRadius": 82,
                      "durationMs": 900,
                      "particleLifetimeMs": 700,
                      "layer": "effect"
                    }
                  ]
                }
              }
            ],
            "assets": [
              { "id": "glass-wisp-death", "path": "audio/glass-wisp-death.wav", "kind": "sound" },
              { "id": "glass-wisp-death-dot", "path": "effects/glass-wisp-death-dot.png", "kind": "sprite" }
            ]
          }
        }
        """);
        WriteDemoRosterPack(Path.Combine(root, "roster"));
        var loaded = new PackLoadService().Load(root);
        var session = BattleSession.Start(
            loaded,
            new BattleTeamSetup("player", ["hammer-lynx"], "hammer-lynx"),
            new BattleTeamSetup("rival", ["glass-wisp"], "glass-wisp"));

        var playback = session.ChooseCommand(BattleCommand.UseTechnique("jab"));

        var healthFrame = Assert.Single(playback.PlaybackFrames, x => x.HealthAnimation?.CombatantId == "rival-1");
        Assert.Equal(0, healthFrame.State.Enemy.CurrentHealth);
        var faintFrame = Assert.Single(playback.PlaybackFrames, x =>
            x.VisualCue?.SourceId == "faint:glass-wisp"
            && x.VisualCue.SubjectId == "rival-1");
        Assert.True(playback.PlaybackFrames.ToList().IndexOf(faintFrame) > playback.PlaybackFrames.ToList().IndexOf(healthFrame));
        Assert.Equal(0d, faintFrame.State.Enemy.DisplayedHealthPercent);
        Assert.Equal("rival-1", faintFrame.VisualCue!.SubjectId);
        Assert.Null(faintFrame.VisualCue.TargetId);
        var faintSteps = FlattenSteps(faintFrame.VisualCue.Root).ToArray();
        Assert.Contains(faintSteps, x => x is PlaySoundStep { SoundId: "glass-wisp-death" });
        Assert.Contains(faintSteps, x => x is EmitParticlesStep
        {
            ParticleAssetId: "glass-wisp-death-dot",
            Origin: ActorAnchor.User,
            Count: 24
        });
        Assert.Contains(faintSteps, x => x is FadeActorStep { Actor: ActorAnchor.User, Opacity: 0m });
    }

    [Fact]
    public async Task Knockout_uses_generic_lifecycle_animation_when_pack_animation_is_missing()
    {
        WriteDemoRulesPack(root);
        WriteDemoAssetsPack(Path.Combine(root, "assets"));
        WriteDemoRosterPack(Path.Combine(root, "roster"));
        var loaded = new PackLoadService().Load(root);
        var session = BattleSession.Start(
            loaded,
            new BattleTeamSetup("player", ["hammer-lynx"], "hammer-lynx"),
            new BattleTeamSetup("rival", ["glass-wisp"], "glass-wisp"));

        var playback = session.ChooseCommand(BattleCommand.UseTechnique("jab"));

        var faintFrame = Assert.Single(playback.PlaybackFrames, x =>
            x.VisualCue?.SourceId == "ko"
            && x.VisualCue.SubjectId == "rival-1");
        var steps = FlattenSteps(faintFrame.VisualCue!.Root).ToArray();
        Assert.Contains(steps, x => x is FadeActorStep { Actor: ActorAnchor.User, Opacity: 0m });
        Assert.Contains(steps, x => x is ShiftActorStep { Actor: ActorAnchor.User, VerticalOffset: > 0m });
        Assert.DoesNotContain(steps, x => x is ScaleActorStep or BlinkActorStep);
    }

    [Fact]
    public async Task Knockout_uses_pack_defined_generic_ko_animation()
    {
        WriteDemoRulesPack(root);
        WriteDemoAssetsPack(Path.Combine(root, "assets"));
        WritePack(Path.Combine(root, "animations"), """
        {
          "id": "arena-animations",
          "presentation": {
            "animations": [
              {
                "id": "ko",
                "root": {
                  "kind": "parallel",
                  "steps": [
                    { "kind": "playSound", "soundId": "ko-impact" },
                    { "kind": "screenTint", "target": "field", "color": "#FFFFFF", "opacity": 0.5, "holdMs": 120, "fadeOutMs": 180 }
                  ]
                }
              }
            ],
            "assets": [
              { "id": "ko-impact", "path": "audio/ko.wav", "kind": "sound" }
            ]
          }
        }
        """);
        WriteDemoRosterPack(Path.Combine(root, "roster"));
        var loaded = new PackLoadService().Load(root);
        var session = BattleSession.Start(
            loaded,
            new BattleTeamSetup("player", ["hammer-lynx"], "hammer-lynx"),
            new BattleTeamSetup("rival", ["glass-wisp"], "glass-wisp"));

        var playback = session.ChooseCommand(BattleCommand.UseTechnique("jab"));

        var koFrame = Assert.Single(playback.PlaybackFrames, x =>
            x.VisualCue?.SourceId == "ko"
            && x.VisualCue.SubjectId == "rival-1");
        var steps = FlattenSteps(koFrame.VisualCue!.Root).ToArray();
        Assert.Contains(steps, x => x is PlaySoundStep { SoundId: "ko-impact" });
        Assert.Contains(steps, x => x is ScreenTintStep { Target: ActorAnchor.Field });
    }

    [Fact]
    public void Action_failed_attaches_pack_defined_fail_animation()
    {
        WriteDemoRulesPack(root);
        WriteDemoAssetsPack(Path.Combine(root, "assets"));
        WritePack(Path.Combine(root, "animations"), """
        {
          "id": "arena-animations",
          "presentation": {
            "animations": [
              {
                "id": "fail",
                "root": {
                  "kind": "parallel",
                  "steps": [
                    { "kind": "playSound", "soundId": "fail-sound" },
                    { "kind": "shakeActor", "target": "user", "amplitude": 4, "oscillations": 2, "durationMs": 160 }
                  ]
                }
              }
            ],
            "assets": [
              { "id": "fail-sound", "path": "audio/fail.wav", "kind": "sound" }
            ]
          }
        }
        """);
        WriteDemoRosterPack(Path.Combine(root, "roster"));
        var loaded = new PackLoadService().Load(root);
        var session = BattleSession.Start(loaded, "spark-kit", "stone-bulwark");

        var frames = BattlePresentationBuilder.BuildPlaybackFrames(
            loaded,
            session.ScreenState,
            [new BattleTimelineStep(BattleTimelineStepKind.ActionFailed, "Spark Kit could not act.", "player-1")],
            []);

        var failFrame = Assert.Single(frames, x => x.VisualCue?.SourceId == "fail");
        Assert.Equal("player-1", failFrame.VisualCue!.SubjectId);
        var steps = FlattenSteps(failFrame.VisualCue.Root).ToArray();
        Assert.Contains(steps, x => x is PlaySoundStep { SoundId: "fail-sound" });
        Assert.Contains(steps, x => x is ShakeActorStep { Target: ActorAnchor.User });
    }

    [Fact]
    public void Action_failed_prefers_detail_specific_animation_when_available()
    {
        WriteDemoRulesPack(root);
        WriteDemoAssetsPack(Path.Combine(root, "assets"));
        WritePack(Path.Combine(root, "animations"), """
        {
          "id": "arena-animations",
          "presentation": {
            "animations": [
              {
                "id": "charged-ray.charge",
                "root": { "kind": "fadeActor", "actor": "user", "opacity": 0, "durationMs": 120 }
              },
              {
                "id": "fail",
                "root": { "kind": "shakeActor", "target": "user", "amplitude": 4, "oscillations": 2, "durationMs": 160 }
              }
            ]
          }
        }
        """);
        WriteDemoRosterPack(Path.Combine(root, "roster"));
        var loaded = new PackLoadService().Load(root);
        var session = BattleSession.Start(loaded, "spark-kit", "stone-bulwark");

        var frames = BattlePresentationBuilder.BuildPlaybackFrames(
            loaded,
            session.ScreenState,
            [
                new BattleTimelineStep(
                    BattleTimelineStepKind.ActionFailed,
                    "Spark Kit is charging.",
                    "player-1",
                    "rival-1",
                    "charged-ray",
                    DetailId: "charged-ray.charge",
                    EventKind: BattleEventKind.ActionFailed)
            ],
            []);

        var chargeFrame = Assert.Single(frames, x => x.VisualCue?.SourceId == "charged-ray.charge");
        Assert.Equal("player-1", chargeFrame.VisualCue!.SubjectId);
        Assert.IsType<FadeActorStep>(chargeFrame.VisualCue.Root);
        Assert.DoesNotContain(frames, x => x.VisualCue?.SourceId == "fail");
    }

    [Fact]
    public async Task Choose_action_uses_generic_visual_cues_when_exact_animation_is_missing()
    {
        WritePack(root, """
        {
          "id": "arena-rules",
          "ruleset": {
            "id": "arena-rules",
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "physical": "attack", "default": "attack" },
              "defenseByCategory": { "physical": "defense", "default": "defense" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "affinities": [
              { "id": "neutral" }
            ],
            "techniques": [
              {
                "id": "body-check",
                "displayName": "Body Check",
                "affinityId": "neutral",
                "categoryId": "physical",
                "power": 20,
                "accuracy": 100
              },
              {
                "id": "quick-stance",
                "displayName": "Quick Stance",
                "affinityId": "neutral",
                "power": 0,
                "accuracy": 100,
                "targeting": "self"
              }
            ]
          }
        }
        """);
        WritePack(Path.Combine(root, "animations"), """
        {
          "id": "arena-animations",
          "presentation": {
            "animations": [
              {
                "id": "fallback-impact",
                "root": {
                  "kind": "sequence",
                  "steps": [
                    { "kind": "lunge", "actor": "user", "distance": 18, "durationMs": 80 },
                    { "kind": "shakeActor", "target": "target", "amplitude": 4, "durationMs": 120 },
                    { "kind": "returnActor", "actor": "user", "durationMs": 80 }
                  ]
                }
              },
              {
                "id": "fallback-focus",
                "root": {
                  "kind": "sequence",
                  "steps": [
                    { "kind": "shiftActor", "actor": "user", "forwardOffset": 0, "verticalOffset": -8, "durationMs": 90 },
                    { "kind": "flash", "target": "user", "color": "#DDF8FF", "durationMs": 140 },
                    { "kind": "returnActor", "actor": "user", "durationMs": 90 }
                  ]
                }
              }
            ]
          }
        }
        """);
        WritePack(Path.Combine(root, "roster"), """
        {
          "id": "arena-roster",
          "ruleset": {
            "id": "arena-roster",
            "combatants": [
              {
                "id": "spark-kit",
                "displayName": "Spark Kit",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 30, "defense": 20, "speed": 25 },
                "techniqueIds": [ "quick-stance" ]
              },
              {
                "id": "stone-bulwark",
                "displayName": "Stone Bulwark",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 20, "defense": 15, "speed": 10 },
                "techniqueIds": [ "body-check" ]
              }
            ]
          }
        }
        """);
        var loaded = new PackLoadService().Load(root);
        var session = BattleSession.Start(loaded, "spark-kit", "stone-bulwark");

        var playback = session.ChooseAction("quick-stance");

        var focusFrame = Assert.Single(playback.PlaybackFrames, x =>
            x.VisualCue?.SourceId == "quick-stance"
            && x.VisualCue.SubjectId == "player-1");
        var focusRoot = Assert.IsType<SequenceStep>(focusFrame.VisualCue!.Root);
        Assert.Contains(focusRoot.Steps, x => x is FlashStep { Target: ActorAnchor.User });

        var impactFrame = Assert.Single(playback.PlaybackFrames, x =>
            x.VisualCue?.SourceId == "body-check"
            && x.VisualCue.SubjectId == "rival-1");
        var impactRoot = Assert.IsType<SequenceStep>(impactFrame.VisualCue!.Root);
        Assert.Contains(impactRoot.Steps, x => x is ShakeActorStep { Target: ActorAnchor.Target });
    }

    [Fact]
    public async Task Battle_screen_exposes_tokens_and_projects_persistent_visual_attachments()
    {
        WritePack(root, """
        {
          "id": "arena-rules",
          "ruleset": {
            "id": "arena-rules",
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "physical": "attack", "default": "attack" },
              "defenseByCategory": { "physical": "defense", "default": "defense" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "affinities": [
              { "id": "neutral" }
            ],
            "tokens": [
              { "id": "guarded", "scope": "combatant" }
            ],
            "techniques": [
              {
                "id": "brace",
                "displayName": "Brace",
                "affinityId": "neutral",
                "categoryId": "physical",
                "power": 0,
                "accuracy": 100,
                "targeting": "self",
                "effects": [
                  { "phase": "afterAction", "kind": "applyToken", "target": "user", "tokenId": "guarded", "duration": 2 }
                ]
              },
              {
                "id": "jab",
                "displayName": "Jab",
                "affinityId": "neutral",
                "categoryId": "physical",
                "power": 1,
                "accuracy": 100
              }
            ]
          },
          "presentation": {
            "visualAttachments": [
              {
                "id": "guarded-aura",
                "tokenId": "guarded",
                "scope": "combatant",
                "target": "userFront",
                "layer": "status",
                "loop": true,
                "visual": {
                  "kind": "asset",
                  "assetId": "guarded-aura"
                }
              }
            ],
            "assets": [
              { "id": "guarded-aura", "path": "overlays/guarded-aura.gif", "kind": "animatedSprite" }
            ]
          }
        }
        """);
        WritePack(Path.Combine(root, "roster"), """
        {
          "id": "arena-roster",
          "ruleset": {
            "id": "arena-roster",
            "combatants": [
              {
                "id": "spark-kit",
                "displayName": "Spark Kit",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 30, "defense": 20, "speed": 25 },
                "techniqueIds": [ "brace" ]
              },
              {
                "id": "stone-bulwark",
                "displayName": "Stone Bulwark",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 20, "defense": 15, "speed": 10 },
                "techniqueIds": [ "jab" ]
              }
            ]
          }
        }
        """);
        var loaded = new PackLoadService().Load(root);
        var session = BattleSession.Start(loaded, "spark-kit", "stone-bulwark");

        session.ChooseAction("brace");

        Assert.Contains(session.ScreenState.Player.Tokens, x => x.Id == "guarded" && x.Duration == 1);
        var attachment = Assert.Single(BattleVisualAttachmentProjector.Project(loaded, session.ScreenState));
        Assert.Equal("guarded-aura", attachment.Id);
        Assert.Equal("player-1", attachment.OwnerId);
        Assert.Equal(VisualAttachmentScope.Combatant, attachment.Scope);
        Assert.NotNull(attachment.Asset);
        Assert.Equal("guarded-aura", attachment.Asset!.Id);
        Assert.Equal(ActorAnchor.UserFront, attachment.Target);
        Assert.Equal("status", attachment.Layer);
        Assert.True(attachment.Loop);
    }

    [Fact]
    public async Task Battle_screen_projects_animation_visual_attachments_from_active_tokens()
    {
        WritePack(root, """
        {
          "id": "arena-rules",
          "ruleset": {
            "id": "arena-rules",
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "physical": "attack", "default": "attack" },
              "defenseByCategory": { "physical": "defense", "default": "defense" }
            },
            "affinities": [
              { "id": "neutral" }
            ],
            "tokens": [
              { "id": "guarded", "scope": "combatant" }
            ],
            "techniques": [
              {
                "id": "brace",
                "displayName": "Brace",
                "affinityId": "neutral",
                "categoryId": "physical",
                "power": 0,
                "accuracy": 100,
                "targeting": "self",
                "effects": [
                  { "phase": "afterAction", "kind": "applyToken", "target": "user", "tokenId": "guarded", "duration": 2 }
                ]
              },
              {
                "id": "jab",
                "displayName": "Jab",
                "affinityId": "neutral",
                "categoryId": "physical",
                "power": 1,
                "accuracy": 100
              }
            ]
          },
          "presentation": {
            "animations": [
              {
                "id": "guarded-loop",
                "root": {
                  "kind": "sequence",
                  "steps": [
                    { "kind": "wait", "durationMs": 160 }
                  ]
                }
              }
            ],
            "visualAttachments": [
              {
                "id": "guarded-aura",
                "tokenId": "guarded",
                "scope": "combatant",
                "target": "userFront",
                "layer": "status",
                "loop": true,
                "visual": {
                  "kind": "animation",
                  "animationId": "guarded-loop"
                }
              }
            ]
          }
        }
        """);
        WritePack(Path.Combine(root, "roster"), """
        {
          "id": "arena-roster",
          "ruleset": {
            "id": "arena-roster",
            "combatants": [
              {
                "id": "spark-kit",
                "displayName": "Spark Kit",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 30, "defense": 20, "speed": 25 },
                "techniqueIds": [ "brace" ]
              },
              {
                "id": "stone-bulwark",
                "displayName": "Stone Bulwark",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 20, "defense": 15, "speed": 10 },
                "techniqueIds": [ "jab" ]
              }
            ]
          }
        }
        """);
        var loaded = new PackLoadService().Load(root);
        var session = BattleSession.Start(loaded, "spark-kit", "stone-bulwark");

        session.ChooseAction("brace");

        var attachment = Assert.Single(BattleVisualAttachmentProjector.Project(loaded, session.ScreenState));
        Assert.Equal(VisualAttachmentKind.Animation, attachment.Kind);
        Assert.NotNull(attachment.Animation);
        Assert.IsType<SequenceStep>(attachment.Animation);
        Assert.Equal("player-1", attachment.OwnerId);
        Assert.Null(attachment.Asset);
    }

    [Fact]
    public async Task Protection_shield_attachment_is_active_only_during_turn_playback()
    {
        WritePack(root, """
        {
          "id": "arena-rules",
          "ruleset": {
            "id": "arena-rules",
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "physical": "attack", "status": "attack", "default": "attack" },
              "defenseByCategory": { "physical": "defense", "status": "defense", "default": "defense" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "affinities": [
              { "id": "neutral" }
            ],
            "tokens": [
              {
                "id": "protected",
                "scope": "combatant",
                "effects": [
                  {
                    "phase": "beforeAction",
                    "kind": "failAction",
                    "detailId": "protect.block",
                    "when": {
                      "kind": "all",
                      "children": [
                        { "kind": "sourceOwnerIsTarget" },
                        { "kind": "techniqueHasTag", "tag": "hostile" }
                      ]
                    }
                  }
                ]
              },
              {
                "id": "protect-chain",
                "scope": "combatant",
                "tags": [ "presentation:hidden" ]
              }
            ],
            "techniques": [
              {
                "id": "protect",
                "displayName": "Protect",
                "affinityId": "neutral",
                "categoryId": "status",
                "power": 0,
                "accuracy": 100,
                "priority": 4,
                "targeting": "self",
                "tags": [ "presentation:hidden" ],
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "applyToken",
                    "target": "user",
                    "tokenId": "protected",
                    "duration": 1,
                    "when": { "kind": "not", "child": { "kind": "actorHasToken", "actor": "user", "tokenId": "protect-chain" } }
                  },
                  {
                    "phase": "afterAction",
                    "kind": "applyToken",
                    "target": "user",
                    "tokenId": "protected",
                    "duration": 1,
                    "chancePercent": 0,
                    "when": { "kind": "actorHasToken", "actor": "user", "tokenId": "protect-chain" }
                  },
                  { "phase": "afterAction", "kind": "applyToken", "target": "user", "tokenId": "protect-chain" }
                ]
              },
              {
                "id": "jab",
                "displayName": "Jab",
                "affinityId": "neutral",
                "categoryId": "physical",
                "power": 20,
                "accuracy": 100,
                "tags": [ "hostile" ]
              }
            ],
            "combatants": [
              {
                "id": "spark-kit",
                "displayName": "Spark Kit",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 30, "defense": 20, "speed": 25 },
                "techniqueIds": [ "protect" ]
              },
              {
                "id": "stone-bulwark",
                "displayName": "Stone Bulwark",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 20, "defense": 15, "speed": 10 },
                "techniqueIds": [ "jab" ]
              }
            ]
          },
          "presentation": {
            "animations": [
              {
                "id": "protect",
                "root": {
                  "kind": "sequence",
                  "steps": [
                    { "kind": "syncBattleEvent", "eventKind": "tokenApplied", "sourceId": "protect", "detailId": "protected" },
                    { "kind": "wait", "durationMs": 600 }
                  ]
                }
              }
            ],
            "visualAttachments": [
              {
                "id": "protected-shield",
                "tokenId": "protected",
                "scope": "combatant",
                "target": "userFront",
                "layer": "status",
                "loop": true,
                "visual": {
                  "kind": "shield",
                  "color": "#FFDD44",
                  "opacity": 0.58
                }
              }
            ],
            "battleText": {
              "failures": {
                "protect.block": { "en": "{target} protected itself." },
                "protected": { "en": "{technique} failed." }
              }
            }
          }
        }
        """);
        var loaded = new PackLoadService().Load(root);
        var session = BattleSession.Start(
            loaded,
            "spark-kit",
            "stone-bulwark",
            new FixedOpponentStrategy(BattleCommand.UseTechnique("jab")));

        Assert.Empty(BattleVisualAttachmentProjector.Project(loaded, session.ScreenState));

        var playback = session.ChooseAction("protect");

        Assert.DoesNotContain(playback.ScreenState.Player.Tokens, token => token.Id == "protected");
        Assert.Empty(BattleVisualAttachmentProjector.Project(loaded, playback.PlaybackFrames[0].State));

        var protectedFrame = Assert.Single(playback.PlaybackFrames, frame =>
            frame.State.Timeline.LastOrDefault() is
            {
                EventKind: BattleEventKind.TokenApplied,
                DetailId: "protected"
            });
        var protectedAttachment = Assert.Single(BattleVisualAttachmentProjector.Project(loaded, protectedFrame.State));
        Assert.Equal("protected-shield", protectedAttachment.Id);
        Assert.Equal("player-1", protectedAttachment.OwnerId);
        Assert.Equal(VisualAttachmentKind.Shield, protectedAttachment.Kind);
        Assert.Equal("#FFDD44", protectedAttachment.Color);
        Assert.Equal(0.58m, protectedAttachment.Opacity);

        var blockedFrame = Assert.Single(playback.PlaybackFrames, frame =>
            frame.State.Timeline.LastOrDefault() is
            {
                EventKind: BattleEventKind.ActionFailed,
                DetailId: "protect.block"
            });
        Assert.Single(BattleVisualAttachmentProjector.Project(loaded, blockedFrame.State));
        Assert.Empty(BattleVisualAttachmentProjector.Project(loaded, playback.ScreenState));

        var failedPlayback = session.ChooseAction("protect");

        Assert.Contains(failedPlayback.TurnResult.Messages, x =>
            x.Kind == BattleEventKind.ChanceFailed
            && x.SourceId == "protect"
            && x.DetailId == "protected");
        var failedStep = Assert.Single(failedPlayback.PresentationSteps, x =>
            x.EventKind == BattleEventKind.ChanceFailed
            && x.SourceId == "protect"
            && x.DetailId == "protected");
        Assert.Equal("Protect failed.", failedStep.Text);
        Assert.DoesNotContain(failedPlayback.PlaybackFrames, frame =>
            frame.VisualCue?.SourceId == "protect"
            && frame.VisualCue.SubjectId == "player-1");
        Assert.All(failedPlayback.PlaybackFrames, frame =>
            Assert.Empty(BattleVisualAttachmentProjector.Project(loaded, frame.State)));
    }

    [Fact]
    public async Task Switch_action_changes_player_active_and_rival_hits_new_active()
    {
        WriteDemoRulesPack(root);
        WriteDemoAssetsPack(Path.Combine(root, "assets"));
        WriteDemoRosterPack(Path.Combine(root, "roster"));
        var loaded = new PackLoadService().Load(root);
        var session = BattleSession.Start(
            loaded,
            new BattleTeamSetup("player", ["spark-kit", "glass-wisp"], "spark-kit"),
            new BattleTeamSetup("rival", ["stone-bulwark"], "stone-bulwark"));

        var reserve = session.ScreenState.PlayerSide.Team.Single(x => x.ArchetypeId == "glass-wisp");
        var playback = session.ChooseCommand(BattleCommand.SwitchTo(reserve.BattleId));

        Assert.Equal("Glass Wisp", session.ScreenState.Player.DisplayName);
        Assert.Equal(5, session.ScreenState.Player.CurrentHealth);
        Assert.Equal(100, session.ScreenState.PlayerSide.Team.Single(x => x.ArchetypeId == "spark-kit").CurrentHealth);
        Assert.Contains(playback.PlaybackFrames, x =>
            x.State.Player.BattleId == reserve.BattleId
            && x.State.IsPlaybackLocked);
        Assert.Contains(playback.PresentationSteps, x =>
            x.Kind == BattleTimelineStepKind.Switch &&
            x.SubjectId == "player-1" &&
            x.TargetId == "player-2");
        Assert.Contains(playback.PlaybackFrames, x =>
            x.VisualCue?.SourceId == "switch-out"
            && x.VisualCue.SubjectId == "player-1"
            && FlattenSteps(x.VisualCue.Root).Any(step => step is FadeActorStep { Actor: ActorAnchor.User, Opacity: 0m }));
        Assert.Contains(playback.PlaybackFrames, x =>
            x.VisualCue?.SourceId == "switch-in"
            && x.VisualCue.SubjectId == "player-2"
            && x.State.Player.BattleId == reserve.BattleId
            && FlattenSteps(x.VisualCue.Root).Any(step => step is PrepareEntryPoseStep { Actor: ActorAnchor.User }));
    }

    [Fact]
    public async Task Player_knockout_with_reserves_requires_replacement_before_actions_resume()
    {
        WriteDemoRulesPack(root);
        WriteDemoAssetsPack(Path.Combine(root, "assets"));
        WriteDemoRosterPack(Path.Combine(root, "roster"));
        var loaded = new PackLoadService().Load(root);
        var session = BattleSession.Start(
            loaded,
            new BattleTeamSetup("player", ["glass-wisp", "spark-kit"], "glass-wisp"),
            new BattleTeamSetup("rival", ["hammer-lynx"], "hammer-lynx"));

        session.ChooseCommand(BattleCommand.UseTechnique("jab"));

        Assert.True(session.ScreenState.IsChoosingReplacement);
        Assert.Equal(BattleOutcomeKind.InProgress, session.ScreenState.Outcome.Kind);
        var replacement = Assert.Single(session.ScreenState.Actions, x => x.Kind == BattleActionKind.Replacement);
        Assert.Equal("spark-kit", session.ScreenState.PlayerSide.Team.Single(x => x.BattleId == replacement.IncomingCombatantId).ArchetypeId);

        session.ChooseCommand(BattleCommand.ReplaceWith(replacement.IncomingCombatantId!));

        Assert.False(session.ScreenState.IsChoosingReplacement);
        Assert.Equal("Spark Kit", session.ScreenState.Player.DisplayName);
        Assert.Contains(session.ScreenState.Actions, x => x.Kind == BattleActionKind.Technique && x.TechniqueId == "jab");
    }

    [Fact]
    public async Task Rival_knockout_automatically_replaces_first_living_reserve()
    {
        WriteDemoRulesPack(root);
        WriteDemoAssetsPack(Path.Combine(root, "assets"));
        WriteDemoRosterPack(Path.Combine(root, "roster"));
        var loaded = new PackLoadService().Load(root);
        var session = BattleSession.Start(
            loaded,
            new BattleTeamSetup("player", ["hammer-lynx"], "hammer-lynx"),
            new BattleTeamSetup("rival", ["glass-wisp", "stone-bulwark"], "glass-wisp"),
            new FixedOpponentStrategy(BattleCommand.UseTechnique("jab")));

        session.ChooseCommand(BattleCommand.UseTechnique("jab"));

        Assert.Equal(BattleOutcomeKind.InProgress, session.ScreenState.Outcome.Kind);
        Assert.Equal("Stone Bulwark", session.ScreenState.Enemy.DisplayName);
        Assert.Contains(session.ScreenState.Timeline, x =>
            x.Kind == BattleTimelineStepKind.Switch &&
            x.SourceId == "replacement" &&
            x.TargetId == "rival-2");
    }

    [Fact]
    public async Task Force_switch_event_updates_enemy_active_and_timeline_source()
    {
        WritePack(root, """
        {
          "id": "force-switch-rules",
          "ruleset": {
            "id": "force-switch-rules",
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "physical": "attack", "utility": "attack", "default": "attack" },
              "defenseByCategory": { "physical": "defense", "utility": "defense", "default": "defense" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "affinities": [
              { "id": "neutral" }
            ],
            "techniques": [
              {
                "id": "drag-away",
                "displayName": "Drag Away",
                "affinityId": "neutral",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "effects": [
                  { "phase": "afterAction", "kind": "forceSwitch", "target": "target" }
                ]
              },
              {
                "id": "jab",
                "displayName": "Jab",
                "affinityId": "neutral",
                "categoryId": "physical",
                "power": 20,
                "accuracy": 100
              }
            ]
          }
        }
        """);
        WriteDemoAssetsPack(Path.Combine(root, "assets"));
        WritePack(Path.Combine(root, "roster"), """
        {
          "id": "force-switch-roster",
          "ruleset": {
            "id": "force-switch-roster",
            "combatants": [
              {
                "id": "spark-kit",
                "displayName": "Spark Kit",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 30, "defense": 20, "speed": 30 },
                "techniqueIds": [ "drag-away" ],
                "portraitAssetId": "spark-kit-front"
              },
              {
                "id": "stone-bulwark",
                "displayName": "Stone Bulwark",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 20, "defense": 15, "speed": 10 },
                "techniqueIds": [ "jab" ],
                "portraitAssetId": "stone-bulwark-front"
              },
              {
                "id": "hammer-lynx",
                "displayName": "Hammer Lynx",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 120, "attack": 120, "defense": 30, "speed": 5 },
                "techniqueIds": [ "jab" ],
                "portraitAssetId": "spark-kit-front"
              }
            ]
          }
        }
        """);
        var session = BattleSession.Start(
            new PackLoadService().Load(root),
            new BattleTeamSetup("player", ["spark-kit"], "spark-kit"),
            new BattleTeamSetup("rival", ["stone-bulwark", "hammer-lynx"], "stone-bulwark"),
            new FixedOpponentStrategy(BattleCommand.UseTechnique("jab")));

        session.ChooseCommand(BattleCommand.UseTechnique("drag-away"));

        Assert.Equal("Hammer Lynx", session.ScreenState.Enemy.DisplayName);
        Assert.Equal(100, session.ScreenState.Player.CurrentHealth);
        Assert.Contains(session.ScreenState.Timeline, x =>
            x.Kind == BattleTimelineStepKind.Switch &&
            x.SubjectId == "rival-1" &&
            x.TargetId == "rival-2" &&
            x.SourceId == "drag-away");
    }

    [Fact]
    public async Task Replacement_after_knockout_skips_switch_out_animation_for_defeated_combatant()
    {
        WriteDemoRulesPack(root);
        WriteDemoAssetsPack(Path.Combine(root, "assets"));
        WritePack(Path.Combine(root, "animations"), """
        {
          "id": "arena-lifecycle-animations",
          "presentation": {
            "animations": [
              {
                "id": "faint:glass-wisp",
                "root": { "kind": "fadeActor", "actor": "user", "opacity": 0, "durationMs": 1 }
              },
              {
                "id": "switch-out:glass-wisp",
                "root": { "kind": "fadeActor", "actor": "user", "opacity": 0, "durationMs": 1 }
              },
              {
                "id": "switch-in:stone-bulwark",
                "root": { "kind": "prepareEntryPose", "actor": "user", "opacity": 0 }
              }
            ]
          }
        }
        """);
        WriteDemoRosterPack(Path.Combine(root, "roster"));
        var loaded = new PackLoadService().Load(root);
        var session = BattleSession.Start(
            loaded,
            new BattleTeamSetup("player", ["hammer-lynx"], "hammer-lynx"),
            new BattleTeamSetup("rival", ["glass-wisp", "stone-bulwark"], "glass-wisp"),
            new FixedOpponentStrategy(BattleCommand.UseTechnique("jab")));

        var playback = session.ChooseCommand(BattleCommand.UseTechnique("jab"));

        var replacementStep = Assert.Single(playback.PresentationSteps, x =>
            x.Kind == BattleTimelineStepKind.Switch
            && x.SourceId == "replacement");
        Assert.Equal("Stone Bulwark enters the battle.", replacementStep.Text);
        Assert.Contains(playback.PlaybackFrames, x =>
            x.VisualCue?.SourceId == "faint:glass-wisp"
            && x.VisualCue.SubjectId == "rival-1");
        Assert.DoesNotContain(playback.PlaybackFrames, x =>
            x.VisualCue?.SourceId == "switch-out:glass-wisp"
            && x.VisualCue.SubjectId == "rival-1");
        Assert.Contains(playback.PlaybackFrames, x =>
            x.VisualCue?.SourceId == "switch-in:stone-bulwark"
            && x.VisualCue.SubjectId == "rival-2"
            && x.State.Enemy.BattleId == "rival-2");
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Shader_effect_steps_contribute_to_timeline_duration()
    {
        var step = new ShaderEffectStep(
            "laser-shader",
            ActorAnchor.ProjectileOrigin,
            ActorAnchor.TargetCenter,
            720,
            AnimationEasing.Linear,
            "between-actors",
            new Dictionary<string, ShaderUniformValue>(StringComparer.OrdinalIgnoreCase));

        Assert.Equal(720, StepDurationMilliseconds(step));
    }

    [Fact]
    public void Actor_subsurface_steps_contribute_to_timeline_duration()
    {
        Assert.Equal(
            420,
            StepDurationMilliseconds(new BurrowActorStep(
                ActorAnchor.User,
                "soil",
                84m,
                420,
                AnimationEasing.CubicEaseIn,
                "front-actor")));
        Assert.Equal(
            360,
            StepDurationMilliseconds(new EmergeActorStep(
                ActorAnchor.User,
                "soil",
                84m,
                360,
                AnimationEasing.CubicEaseOut,
                "front-actor")));
        Assert.Equal(0, StepDurationMilliseconds(new SetActorVisibilityStep(ActorAnchor.User, false)));
    }

    private static void WritePack(string directory, string json)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "pack.json"), json);
    }

    private static IEnumerable<AnimationStep> FlattenSteps(AnimationStep step)
    {
        yield return step;

        var children = step switch
        {
            SequenceStep sequence => sequence.Steps,
            ParallelStep parallel => parallel.Steps,
            RepeatStep repeat => [repeat.Step],
            _ => [],
        };

        foreach (var child in children.SelectMany(FlattenSteps))
        {
            yield return child;
        }
    }

    private static int StepDurationMilliseconds(AnimationStep step)
    {
        var method = typeof(BattlePresentationBuilder)
                         .GetMethod("StepDurationMilliseconds", BindingFlags.NonPublic | BindingFlags.Static)
                     ?? throw new InvalidOperationException("StepDurationMilliseconds was not found.");
        return (int)(method.Invoke(null, [step])
                     ?? throw new InvalidOperationException("StepDurationMilliseconds returned null."));
    }

    private static void WriteDemoRulesPack(string directory)
    {
        WritePack(directory, """
        {
          "id": "arena-rules",
          "ruleset": {
            "id": "arena-rules",
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "physical": "attack", "default": "attack" },
              "defenseByCategory": { "physical": "defense", "default": "defense" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "affinities": [
              { "id": "neutral" }
            ],
            "techniques": [
              {
                "id": "jab",
                "displayName": "Jab",
                "affinityId": "neutral",
                "categoryId": "physical",
                "power": 20,
                "accuracy": 100,
                "baseResource": 6,
                "resourceCost": 2
              }
            ]
          },
          "presentation": {
            "techniqueResourceStyle": {
              "shortNames": { "en": "EN", "es": "EN" },
              "displayNames": { "en": "Energy", "es": "Energia" }
            }
          }
        }
        """);
    }

    private static void WriteDemoAssetsPack(string directory)
    {
        WritePack(directory, """
        {
          "id": "arena-assets",
          "presentation": {
            "assets": [
              { "id": "spark-kit-front", "path": "combatants/spark-kit/front.png", "kind": "sprite" },
              { "id": "spark-kit-back", "path": "combatants/spark-kit/back.png", "kind": "sprite" },
              { "id": "stone-bulwark-front", "path": "combatants/stone-bulwark/front.png", "kind": "sprite" },
              { "id": "stone-bulwark-back", "path": "combatants/stone-bulwark/back.png", "kind": "sprite" }
            ]
          }
        }
        """);
    }

    private static void WriteDemoRosterPack(string directory)
    {
        WritePack(directory, """
        {
          "id": "arena-roster",
          "ruleset": {
            "id": "arena-roster",
            "combatants": [
              {
                "id": "spark-kit",
                "displayName": "Spark Kit",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 30, "defense": 20, "speed": 25 },
                "techniqueIds": [ "jab" ],
                "portraitAssetId": "spark-kit-front"
              },
              {
                "id": "stone-bulwark",
                "displayName": "Stone Bulwark",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 20, "defense": 15, "speed": 10 },
                "techniqueIds": [ "jab" ],
                "portraitAssetId": "stone-bulwark-front"
              },
              {
                "id": "glass-wisp",
                "displayName": "Glass Wisp",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 45, "attack": 5, "defense": 0, "speed": 15 },
                "techniqueIds": [ "jab" ],
                "portraitAssetId": "spark-kit-front"
              },
              {
                "id": "hammer-lynx",
                "displayName": "Hammer Lynx",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 120, "attack": 120, "defense": 30, "speed": 30 },
                "techniqueIds": [ "jab" ],
                "portraitAssetId": "spark-kit-front"
              }
            ]
          }
        }
        """);
    }

    private static void WriteContinuationPack(string directory)
    {
        WritePack(directory, """
        {
          "id": "continuation-pack",
          "ruleset": {
            "id": "continuation-pack",
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "physical": "attack", "utility": "attack", "default": "attack" },
              "defenseByCategory": { "physical": "defense", "utility": "defense", "default": "defense" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "affinities": [
              { "id": "neutral" }
            ],
            "techniques": [
              {
                "id": "dig",
                "displayName": "Dig",
                "affinityId": "neutral",
                "categoryId": "physical",
                "power": 50,
                "accuracy": 100,
                "effects": [
                  {
                    "phase": "beforeAction",
                    "kind": "queueContinuation",
                    "continuationTechniqueId": "dig",
                    "detailId": "dig.charge",
                    "when": {
                      "kind": "not",
                      "child": { "kind": "isContinuationRelease" }
                    }
                  }
                ]
              },
              {
                "id": "jab",
                "displayName": "Jab",
                "affinityId": "neutral",
                "categoryId": "physical",
                "power": 20,
                "accuracy": 100
              },
              {
                "id": "wait",
                "displayName": "Wait",
                "affinityId": "neutral",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "targeting": "self"
              }
            ],
            "combatants": [
              {
                "id": "spark-kit",
                "displayName": "Spark Kit",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 30, "defense": 20, "speed": 25 },
                "techniqueIds": [ "dig", "jab" ]
              },
              {
                "id": "glass-wisp",
                "displayName": "Glass Wisp",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 45, "attack": 5, "defense": 0, "speed": 15 },
                "techniqueIds": [ "jab" ]
              },
              {
                "id": "stone-bulwark",
                "displayName": "Stone Bulwark",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 20, "defense": 15, "speed": 10 },
                "techniqueIds": [ "wait" ]
              }
            ]
          }
        }
        """);
    }

    private static void WriteStyledAffinityPack(string directory)
    {
        WritePack(directory, """
        {
          "id": "styled-affinity-pack",
          "ruleset": {
            "id": "styled-affinity-pack",
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "status": "attack", "default": "attack" },
              "defenseByCategory": { "status": "defense", "default": "defense" }
            },
            "affinities": [
              { "id": "neutral", "displayNames": { "en": "Neutral", "es": "Neutro" } },
              { "id": "spark", "displayNames": { "en": "Spark", "es": "Chispa" } }
            ],
            "techniques": [
              {
                "id": "wait",
                "displayName": "Wait",
                "displayNames": { "en": "Wait", "es": "Esperar" },
                "affinityId": "neutral",
                "categoryId": "status",
                "power": 0,
                "accuracy": 100,
                "targeting": "self"
              }
            ],
            "combatants": [
              {
                "id": "spark-kit",
                "displayName": "Spark Kit",
                "displayNames": { "en": "Spark Kit", "es": "Kit Chispa" },
                "affinityIds": [ "neutral", "spark" ],
                "stats": { "hp": 100, "attack": 30, "defense": 20, "speed": 25 },
                "techniqueIds": [ "wait" ]
              },
              {
                "id": "stone-bulwark",
                "displayName": "Stone Bulwark",
                "displayNames": { "en": "Stone Bulwark", "es": "Baluarte Piedra" },
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 20, "defense": 15, "speed": 10 },
                "techniqueIds": [ "wait" ]
              }
            ]
          },
          "presentation": {
            "affinityStyles": [
              { "affinityId": "neutral", "accentColor": "#62748E", "foregroundColor": "#F8FAFC" },
              { "affinityId": "spark", "accentColor": "#F2C94C", "foregroundColor": "#141414" }
            ]
          }
        }
        """);
    }

    private static void WriteLeveledPack(string directory)
    {
        WritePack(directory, """
        {
          "id": "leveled-pack",
          "ruleset": {
            "id": "leveled-pack",
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "physical": "attack", "default": "attack" },
              "defenseByCategory": { "physical": "defense", "default": "defense" }
            },
            "damageModel": {
              "kind": "levelScaled",
              "defaultLevel": 50,
              "levelStatId": "level"
            },
            "statDerivation": {
              "kind": "scaled",
              "levelStatId": "level",
              "defaultLevel": 50,
              "defaultIndividualValue": 31,
              "healthLevelBonus": 10,
              "otherStatBonus": 5
            },
            "affinities": [
              { "id": "neutral" }
            ],
            "techniques": [
              {
                "id": "jab",
                "displayName": "Jab",
                "affinityId": "neutral",
                "categoryId": "physical",
                "power": 20,
                "accuracy": 100
              }
            ],
            "combatants": [
              {
                "id": "spark-kit",
                "displayName": "Spark Kit",
                "affinityIds": [ "neutral" ],
                "stats": { "level": 50, "hp": 100, "attack": 30, "defense": 20, "speed": 25 },
                "baseStats": { "hp": 35, "attack": 55, "defense": 40, "speed": 90 },
                "techniqueIds": [ "jab" ],
                "presets": [
                  {
                    "id": "default",
                    "displayName": "Default",
                    "techniqueIds": [ "jab" ],
                    "level": 50
                  }
                ]
              },
              {
                "id": "stone-bulwark",
                "displayName": "Stone Bulwark",
                "affinityIds": [ "neutral" ],
                "stats": { "level": 50, "hp": 100, "attack": 20, "defense": 15, "speed": 10 },
                "baseStats": { "hp": 70, "attack": 40, "defense": 65, "speed": 20 },
                "techniqueIds": [ "jab" ],
                "presets": [
                  {
                    "id": "default",
                    "displayName": "Default",
                    "techniqueIds": [ "jab" ],
                    "level": 50
                  }
                ]
              }
            ]
          }
        }
        """);
    }

    private static void WriteStatStagePack(string directory)
    {
        WritePack(directory, """
        {
          "id": "stat-stage-pack",
          "ruleset": {
            "id": "stat-stage-pack",
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "physical": "attack", "special": "specialAttack", "status": "attack", "default": "attack" },
              "defenseByCategory": { "physical": "defense", "special": "specialDefense", "status": "defense", "default": "defense" }
            },
            "affinities": [
              { "id": "neutral", "displayNames": { "en": "Neutral", "es": "Neutro" } }
            ],
            "techniques": [
              {
                "id": "focus",
                "displayName": "Focus",
                "displayNames": { "en": "Focus", "es": "Concentración" },
                "affinityId": "neutral",
                "categoryId": "status",
                "power": 0,
                "accuracy": 100,
                "targeting": "self",
                "effects": [
                  { "phase": "afterAction", "kind": "modifyStatStage", "target": "user", "statId": "attack", "amount": 1 },
                  { "phase": "afterAction", "kind": "modifyStatStage", "target": "user", "statId": "speed", "amount": -1 },
                  { "phase": "afterAction", "kind": "modifyStatStage", "target": "user", "statId": "specialAttack", "amount": 2 }
                ]
              },
              {
                "id": "wait",
                "displayName": "Wait",
                "displayNames": { "en": "Wait", "es": "Esperar" },
                "affinityId": "neutral",
                "categoryId": "status",
                "power": 0,
                "accuracy": 100,
                "targeting": "self"
              }
            ],
            "combatants": [
              {
                "id": "spark-kit",
                "displayName": "Spark Kit",
                "displayNames": { "en": "Spark Kit", "es": "Kit Chispa" },
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 30, "defense": 20, "specialAttack": 40, "specialDefense": 25, "speed": 25 },
                "techniqueIds": [ "focus" ]
              },
              {
                "id": "stone-bulwark",
                "displayName": "Stone Bulwark",
                "displayNames": { "en": "Stone Bulwark", "es": "Baluarte Piedra" },
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 20, "defense": 15, "specialAttack": 20, "specialDefense": 15, "speed": 10 },
                "techniqueIds": [ "wait" ]
              }
            ]
          }
        }
        """);
    }

    private static void WriteOptionalTriggerPack(string directory)
    {
        WritePack(directory, """
        {
          "id": "optional-trigger-pack",
          "ruleset": {
            "id": "optional-trigger-pack",
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "physical": "attack", "default": "attack" },
              "defenseByCategory": { "physical": "defense", "default": "defense" }
            },
            "affinities": [
              { "id": "neutral", "displayNames": { "en": "Neutral", "es": "Neutro" } }
            ],
            "tokens": [
              { "id": "daze", "scope": "combatant", "displayNames": { "en": "Daze", "es": "Aturdimiento" } },
              { "id": "scorch", "scope": "combatant", "displayNames": { "en": "Scorch", "es": "Quemadura" } }
            ],
            "techniques": [
              {
                "id": "jab",
                "displayName": "Jab",
                "affinityId": "neutral",
                "categoryId": "physical",
                "power": 20,
                "accuracy": 100,
                "effects": [
                  { "phase": "afterAction", "kind": "applyToken", "target": "target", "tokenId": "daze", "chancePercent": 0 },
                  { "phase": "afterAction", "kind": "applyToken", "target": "target", "tokenId": "scorch", "chancePercent": 0 }
                ]
              },
              {
                "id": "brace",
                "displayName": "Brace",
                "affinityId": "neutral",
                "categoryId": "physical",
                "power": 0,
                "accuracy": 100,
                "targeting": "self"
              }
            ],
            "combatants": [
              {
                "id": "spark-kit",
                "displayName": "Spark Kit",
                "displayNames": { "en": "Spark Kit", "es": "Kit Chispa" },
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 30, "defense": 20, "speed": 25 },
                "techniqueIds": [ "jab" ]
              },
              {
                "id": "stone-bulwark",
                "displayName": "Stone Bulwark",
                "displayNames": { "en": "Stone Bulwark", "es": "Baluarte Piedra" },
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 20, "defense": 15, "speed": 10 },
                "techniqueIds": [ "brace" ]
              }
            ]
          }
        }
        """);
    }

    private static void WriteBlockedActionNarrationPack(string directory)
    {
        WritePack(directory, """
        {
          "id": "blocked-action-narration-pack",
          "ruleset": {
            "id": "blocked-action-narration-pack",
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "physical": "attack", "utility": "attack", "default": "attack" },
              "defenseByCategory": { "physical": "defense", "utility": "defense", "default": "defense" }
            },
            "affinities": [
              { "id": "neutral", "displayNames": { "en": "Neutral", "es": "Neutro" } }
            ],
            "tokens": [
              {
                "id": "guarded",
                "scope": "combatant",
                "displayNames": { "en": "Guarded", "es": "Protegido" },
                "effects": [
                  {
                    "phase": "beforeAction",
                    "kind": "failAction",
                    "detailId": "guard.block",
                    "when": {
                      "kind": "all",
                      "children": [
                        { "kind": "sourceOwnerIsTarget" },
                        { "kind": "techniqueHasTag", "tag": "hostile" }
                      ]
                    }
                  }
                ]
              },
              {
                "id": "guard-chain",
                "scope": "combatant",
                "tags": [ "presentation:hidden" ],
                "displayNames": { "en": "Internal chain", "es": "Cadena interna" }
              }
            ],
            "techniques": [
              {
                "id": "jab",
                "displayName": "Jab",
                "displayNames": { "en": "Jab", "es": "Puñetazo" },
                "affinityId": "neutral",
                "categoryId": "physical",
                "power": 20,
                "accuracy": 100,
                "tags": [ "hostile" ]
              },
              {
                "id": "brace",
                "displayName": "Brace",
                "displayNames": { "en": "Brace", "es": "Protegerse" },
                "affinityId": "neutral",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "targeting": "self",
                "tags": [ "status", "presentation:hidden" ],
                "effects": [
                  { "phase": "afterAction", "kind": "applyToken", "target": "user", "tokenId": "guarded", "duration": 1 },
                  { "phase": "afterAction", "kind": "applyToken", "target": "user", "tokenId": "guard-chain", "duration": 2 }
                ]
              }
            ],
            "combatants": [
              {
                "id": "spark-kit",
                "displayName": "Spark Kit",
                "displayNames": { "en": "Spark Kit", "es": "Kit Chispa" },
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 30, "defense": 20, "speed": 20 },
                "techniqueIds": [ "jab" ]
              },
              {
                "id": "stone-bulwark",
                "displayName": "Stone Bulwark",
                "displayNames": { "en": "Stone Bulwark", "es": "Baluarte Piedra" },
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 20, "defense": 15, "speed": 30 },
                "techniqueIds": [ "brace" ]
              }
            ]
          },
          "presentation": {
            "battleText": {
              "failures": {
                "guard.block": { "en": "{target} protected itself.", "es": "{target} se protegió." }
              }
            }
          }
        }
        """);
    }

    private static void WritePresentationHiddenTokenPack(string directory)
    {
        WritePack(directory, """
        {
          "id": "presentation-hidden-token-pack",
          "ruleset": {
            "id": "presentation-hidden-token-pack",
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "physical": "attack", "utility": "attack", "default": "attack" },
              "defenseByCategory": { "physical": "defense", "utility": "defense", "default": "defense" }
            },
            "affinities": [
              { "id": "neutral", "displayNames": { "en": "Neutral", "es": "Neutro" } }
            ],
            "tokens": [
              {
                "id": "guarded",
                "scope": "combatant",
                "displayNames": { "en": "Guarded", "es": "Protegido" }
              },
              {
                "id": "guard-chain",
                "scope": "combatant",
                "tags": [ "presentation:hidden" ],
                "displayNames": { "en": "Internal chain", "es": "Cadena interna" }
              },
              {
                "id": "side-counter",
                "scope": "side",
                "tags": [ "presentation:hidden" ],
                "displayNames": { "en": "Internal side marker", "es": "Marcador interno de bando" }
              },
              {
                "id": "field-counter",
                "scope": "field",
                "tags": [ "presentation:hidden" ],
                "displayNames": { "en": "Internal field marker", "es": "Marcador interno de campo" }
              }
            ],
            "techniques": [
              {
                "id": "brace",
                "displayName": "Brace",
                "displayNames": { "en": "Brace", "es": "Protegerse" },
                "affinityId": "neutral",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "targeting": "self",
                "effects": [
                  { "phase": "afterAction", "kind": "applyToken", "target": "user", "tokenId": "guarded", "duration": 2 },
                  { "phase": "afterAction", "kind": "applyToken", "target": "user", "tokenId": "guard-chain", "duration": 2 },
                  { "phase": "afterAction", "kind": "applyToken", "target": "userSide", "tokenId": "side-counter", "duration": 2 },
                  { "phase": "afterAction", "kind": "applyToken", "target": "field", "tokenId": "field-counter", "duration": 2 }
                ]
              },
              {
                "id": "wait",
                "displayName": "Wait",
                "displayNames": { "en": "Wait", "es": "Esperar" },
                "affinityId": "neutral",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "targeting": "self"
              }
            ],
            "combatants": [
              {
                "id": "spark-kit",
                "displayName": "Spark Kit",
                "displayNames": { "en": "Spark Kit", "es": "Kit Chispa" },
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 30, "defense": 20, "speed": 25 },
                "techniqueIds": [ "brace" ]
              },
              {
                "id": "stone-bulwark",
                "displayName": "Stone Bulwark",
                "displayNames": { "en": "Stone Bulwark", "es": "Baluarte Piedra" },
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 20, "defense": 15, "speed": 10 },
                "techniqueIds": [ "wait" ]
              }
            ]
          },
          "presentation": {
            "battleText": {
              "tokens": {
                "guarded": {
                  "applied": { "en": "{subject} protected itself.", "es": "{subject} se protegió." }
                },
                "guard-chain": {
                  "applied": { "en": "DO NOT SHOW {token}.", "es": "NO MOSTRAR {token}." }
                },
                "side-counter": {
                  "applied": { "en": "DO NOT SHOW {token}.", "es": "NO MOSTRAR {token}." }
                },
                "field-counter": {
                  "applied": { "en": "DO NOT SHOW {token}.", "es": "NO MOSTRAR {token}." }
                }
              }
            }
          }
        }
        """);
    }

    private static void WriteLocalizedStatusTextPack(string directory)
    {
        WritePack(directory, """
        {
          "id": "localized-status-text-pack",
          "ruleset": {
            "id": "localized-status-text-pack",
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "physical": "attack", "utility": "attack", "default": "attack" },
              "defenseByCategory": { "physical": "defense", "utility": "defense", "default": "defense" }
            },
            "affinities": [
              { "id": "neutral", "displayNames": { "en": "Neutral", "es": "Neutro" } }
            ],
            "tokens": [
              {
                "id": "sleep",
                "scope": "combatant",
                "displayNames": { "en": "Sleep", "es": "Sueño" },
                "effects": [
                  {
                    "phase": "beforeAction",
                    "kind": "failAction",
                    "detailId": "sleep",
                    "when": { "kind": "sourceOwnerIsUser" }
                  }
                ]
              }
            ],
            "techniques": [
              {
                "id": "sleep-dust",
                "displayName": "Sleep Dust",
                "displayNames": { "en": "Sleep Dust", "es": "Polvo sueño" },
                "affinityId": "neutral",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "effects": [
                  { "phase": "afterAction", "kind": "applyToken", "target": "target", "tokenId": "sleep", "duration": 2 }
                ]
              },
              {
                "id": "jab",
                "displayName": "Jab",
                "affinityId": "neutral",
                "categoryId": "physical",
                "power": 20,
                "accuracy": 100
              }
            ],
            "combatants": [
              {
                "id": "spark-kit",
                "displayName": "Spark Kit",
                "displayNames": { "en": "Spark Kit", "es": "Kit Chispa" },
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 30, "defense": 20, "speed": 25 },
                "techniqueIds": [ "sleep-dust" ]
              },
              {
                "id": "stone-bulwark",
                "displayName": "Stone Bulwark",
                "displayNames": { "en": "Stone Bulwark", "es": "Baluarte Piedra" },
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 20, "defense": 15, "speed": 10 },
                "techniqueIds": [ "jab" ]
              }
            ]
          },
          "presentation": {
            "battleText": {
              "tokens": {
                "sleep": {
                  "applied": { "en": "{subject} fell asleep.", "es": "{subject} se ha dormido." },
                  "blocked": { "en": "{subject} is asleep.", "es": "{subject} está dormido." }
                }
              }
            }
          }
        }
        """);
    }

    private sealed class FixedOpponentStrategy(BattleCommand command) : IBattleOpponentStrategy
    {
        public BattleCommand ChooseCommand(BattleDecisionContext context) => command;

        public string ChooseReplacement(BattleDecisionContext context) => string.Empty;
    }

}
