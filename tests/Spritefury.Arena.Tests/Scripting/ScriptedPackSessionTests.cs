using SuppaBattle.Content;
using SuppaBattle.Core;
using SuppaBattle.Scripting;

namespace Spritefury.Arena.Tests;

/// <summary>
/// Packs with script hooks play through the session's Lua runtime in every engine Arena builds: live rounds,
/// replacements, AI lookahead and replays.
/// </summary>
public sealed class ScriptedPackSessionTests : IDisposable
{
    private const string BurstScript = """
        local hooks = {}

        function hooks.strike(ctx)
          ctx.ops.dealDamage(ctx.targetId, 500, "script-burst")
        end

        function hooks.collapse(ctx)
          ctx.ops.defeat(ctx.sourceOwnerId, "brittle")
        end

        function hooks.spin(ctx)
          local turns = 0
          while true do
            turns = turns + 1
          end
        end

        return hooks
        """;

    private readonly string root = Path.Combine(Path.GetTempPath(), $"spritefury-arena-scripts-{Guid.NewGuid():N}");

    public ScriptedPackSessionTests()
    {
        Directory.CreateDirectory(root);
    }

    [Fact]
    public void Scripted_pack_session_carries_a_lua_runtime()
    {
        WriteScriptedRules(BurstScript);
        WriteRoster("""[ "jab" ]""", """[ "jab" ]""");

        var session = new PackLoadService().Load(root);

        Assert.True(session.IsPlayable);
        var runtime = Assert.IsType<LuaScriptRuntime>(session.ScriptRuntime);
        Assert.StartsWith("suppabattle-lua/", runtime.Identity, StringComparison.Ordinal);
    }

    [Fact]
    public void Script_that_does_not_compile_makes_the_session_unplayable()
    {
        WriteScriptedRules("local hooks = {\nreturn hooks");
        WriteRoster("""[ "jab" ]""", """[ "jab" ]""");

        var session = new PackLoadService().Load(root);

        Assert.False(session.IsPlayable);
        Assert.Null(session.ScriptRuntime);
        var issue = Assert.Single(session.ValidationIssues);
        Assert.Equal(
            (ContentPackValidationSeverity.Error, PackLoadService.ScriptRuntimeUnavailableCode, "scripts.burst"),
            (issue.Severity, issue.Code, issue.Path));
    }

    [Fact]
    public void Live_round_runs_the_technique_script()
    {
        WriteScriptedRules(BurstScript);
        WriteRoster("""[ "script-burst" ]""", """[ "brace" ]""");
        var battle = BattleSession.Start(new PackLoadService().Load(root), "caster", "target");

        battle.ChooseCommand(BattleCommand.UseTechnique("script-burst"));

        Assert.Equal(BattleOutcomeKind.PlayerWon, battle.ScreenState.Outcome.Kind);
    }

    [Fact]
    public void Ai_lookahead_sees_what_a_script_does()
    {
        WriteScriptedRules(BurstScript);
        WriteRoster("""[ "brace" ]""", """[ "weak-hit", "script-burst" ]""");
        var battle = BattleSession.Start(new PackLoadService().Load(root), "caster", "target");

        var playback = battle.ChooseCommand(BattleCommand.UseTechnique("brace"));

        Assert.Contains(playback.PresentationSteps, x =>
            x.Kind == BattleTimelineStepKind.TechniqueUsed && x.SubjectId == "rival-1" && x.SourceId == "script-burst");
        Assert.Equal(BattleOutcomeKind.EnemyWon, battle.ScreenState.Outcome.Kind);
    }

    [Fact]
    public void Ai_replacement_lookahead_avoids_a_reserve_whose_switch_in_script_defeats_it()
    {
        WriteScriptedRules(BurstScript);
        WriteRoster("""[ "script-burst" ]""", """[ "brace" ]""");
        var battle = BattleSession.Start(
            new PackLoadService().Load(root),
            new BattleTeamSetup("player", ["caster"], "caster"),
            new BattleTeamSetup("rival", ["target", "sound-reserve", "brittle-reserve"], "target"));

        var playback = battle.ChooseCommand(BattleCommand.UseTechnique("script-burst"));

        Assert.True(playback.TurnResult.State.GetCombatant("rival-1").IsDefeated);
        Assert.False(playback.TurnResult.State.GetCombatant("rival-3").IsDefeated);
        Assert.Equal("rival-2", playback.TurnResult.State.GetActiveCombatant("rival").Id);
    }

    [Fact]
    public void Live_replacement_runs_the_switch_in_script()
    {
        WriteScriptedRules(BurstScript);
        WriteRoster("""[ "script-burst" ]""", """[ "brace" ]""");
        var session = new PackLoadService().Load(root);
        var setup = NormalBattleService.Create(
            session,
            new BattleTeamSetup("player", ["target", "brittle-reserve"], "target"),
            new BattleTeamSetup("rival", ["caster"], "caster"));
        var round = NormalBattleService.ExecuteRoundDetailed(
            session,
            setup,
            BattleCommand.UseTechnique("brace"),
            new FixedCommandStrategy(BattleCommand.UseTechnique("script-burst")));
        setup = setup with { State = round.Result.State };
        Assert.True(setup.State.GetActiveCombatant("player").IsDefeated);

        var replacement = NormalBattleService.ReplaceDefeatedActive(session, setup, "player", "player-2");

        Assert.True(replacement.State.GetCombatant("player-2").IsDefeated);
    }

    [Fact]
    public void Ai_scores_a_line_whose_script_runs_past_its_budget_as_invalid_and_still_decides()
    {
        WriteScriptedRules(BurstScript);
        WriteRoster("""[ "brace" ]""", """[ "runaway", "weak-hit" ]""");
        var battle = BattleSession.Start(new PackLoadService().Load(root), "caster", "target");

        var playback = battle.ChooseCommand(BattleCommand.UseTechnique("brace"));

        Assert.Contains(playback.PresentationSteps, x =>
            x.Kind == BattleTimelineStepKind.TechniqueUsed && x.SubjectId == "rival-1" && x.SourceId == "weak-hit");
    }

    [Fact]
    public void Live_round_whose_script_runs_past_its_budget_surfaces_the_script_failure()
    {
        WriteScriptedRules(BurstScript);
        WriteRoster("""[ "runaway" ]""", """[ "brace" ]""");
        var battle = BattleSession.Start(new PackLoadService().Load(root), "caster", "target");

        var failure = Assert.Throws<LuaScriptException>(() => battle.ChooseCommand(BattleCommand.UseTechnique("runaway")));

        Assert.Equal((LuaScriptErrorKind.InstructionBudgetExceeded, "burst", "spin"), (failure.Kind, failure.ScriptId, failure.HookName));
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private void WriteScriptedRules(string script)
    {
        var directory = Path.Combine(root, "rules");
        Directory.CreateDirectory(Path.Combine(directory, "scripts"));
        File.WriteAllText(Path.Combine(directory, "scripts", "burst.lua"), script);
        File.WriteAllText(Path.Combine(directory, "pack.json"), """
        {
          "id": "scripted-rules",
          "version": "1.0.0",
          "scripts": [ { "id": "burst", "path": "scripts/burst.lua" } ],
          "ruleset": {
            "id": "scripted-rules",
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "physical": "attack", "default": "attack" },
              "defenseByCategory": { "physical": "defense", "default": "defense" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "affinities": [ { "id": "neutral" } ],
            "traits": [
              {
                "id": "brittle",
                "slotId": "innate",
                "effects": [ { "phase": "switchIn", "kind": "invokeScript", "scriptId": "burst", "hook": "collapse" } ]
              }
            ],
            "techniques": [
              { "id": "brace", "displayName": "Brace", "affinityId": "neutral", "categoryId": "status", "power": 0, "accuracy": 100, "targeting": "self" },
              { "id": "jab", "displayName": "Jab", "affinityId": "neutral", "categoryId": "physical", "power": 20, "accuracy": 100 },
              { "id": "weak-hit", "displayName": "Weak Hit", "affinityId": "neutral", "categoryId": "physical", "power": 1, "accuracy": 100 },
              {
                "id": "script-burst",
                "displayName": "Script Burst",
                "affinityId": "neutral",
                "categoryId": "status",
                "power": 0,
                "accuracy": 100,
                "effects": [ { "phase": "afterAction", "kind": "invokeScript", "scriptId": "burst", "hook": "strike" } ]
              },
              {
                "id": "runaway",
                "displayName": "Runaway",
                "affinityId": "neutral",
                "categoryId": "status",
                "power": 0,
                "accuracy": 100,
                "effects": [ { "phase": "afterAction", "kind": "invokeScript", "scriptId": "burst", "hook": "spin" } ]
              }
            ]
          }
        }
        """);
    }

    private void WriteRoster(string casterTechniques, string targetTechniques)
    {
        var directory = Path.Combine(root, "roster");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "pack.json"), $$"""
        {
          "id": "scripted-roster",
          "version": "1.0.0",
          "dependencies": [ { "id": "scripted-rules" } ],
          "ruleset": {
            "id": "scripted-roster",
            "combatants": [
              {
                "id": "caster",
                "displayName": "Caster",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 10, "defense": 0, "speed": 20 },
                "techniqueIds": {{casterTechniques}}
              },
              {
                "id": "target",
                "displayName": "Target",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 10, "defense": 0, "speed": 10 },
                "techniqueIds": {{targetTechniques}}
              },
              {
                "id": "brittle-reserve",
                "displayName": "Brittle Reserve",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 10, "defense": 0, "speed": 10 },
                "traitsBySlot": { "innate": "brittle" },
                "techniqueIds": [ "weak-hit" ]
              },
              {
                "id": "sound-reserve",
                "displayName": "Sound Reserve",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 10, "defense": 0, "speed": 10 },
                "techniqueIds": [ "weak-hit" ]
              }
            ]
          }
        }
        """);
    }

    private sealed class FixedCommandStrategy(BattleCommand command) : IBattleOpponentStrategy
    {
        public BattleCommand ChooseCommand(BattleDecisionContext context) => command;

        public string ChooseReplacement(BattleDecisionContext context) => string.Empty;
    }
}
