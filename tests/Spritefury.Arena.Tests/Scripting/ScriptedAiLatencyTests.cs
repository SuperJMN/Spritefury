using System.Diagnostics;
using SuppaBattle.Core;
using SuppaBattle.Scripting;
using Xunit.Abstractions;

namespace Spritefury.Arena.Tests;

/// <summary>
/// Guards the AI turn latency with scripted packs. The rival AI (<see cref="TacticalBattleOpponentStrategy.FairTense"/>)
/// simulates hundreds of rounds per decision, and a ruleset hook bound to every hot phase runs in each of them. The
/// ceiling is deliberately generous: it catches pathological regressions (such as recompiling scripts per invocation or
/// an unbounded hook), not machine speed.
/// </summary>
public sealed class ScriptedAiLatencyTests(ITestOutputHelper output) : IDisposable
{
    private static readonly TimeSpan DecisionCeiling = TimeSpan.FromSeconds(2);

    private const string BusyScript = """
        local hooks = {}

        local function survey(ctx)
          local total = 0
          for _, id in ipairs(ctx.combatants()) do
            local combatant = ctx.combatant(id)
            for step = 1, 25 do
              total = total + combatant.health % (step + 1)
            end
          end
          return total
        end

        function hooks.observe(ctx)
          survey(ctx)
        end

        function hooks.tally(ctx)
          local ticks = ctx.getProperty("field", "ticks") or 0
          ctx.ops.setProperty("field", "ticks", ticks + 1)
          survey(ctx)
        end

        return hooks
        """;

    private const string RunawayScript = """
        local hooks = {}

        function hooks.observe(ctx)
          while true do
          end
        end

        function hooks.tally(ctx)
        end

        return hooks
        """;

    private readonly string root = Path.Combine(Path.GetTempPath(), $"spritefury-arena-ai-latency-{Guid.NewGuid():N}");

    [Fact]
    public void Ai_decision_with_hooks_on_every_hot_phase_stays_within_the_latency_ceiling()
    {
        WritePack(BusyScript);
        var loaded = new PackLoadService().Load(root);
        var playback = BattleSession.Start(loaded, Team("player"), Team("rival")).ChooseCommand(BattleCommand.UseTechnique("jab"));
        Assert.Equal(PropertyValue.FromNumber(2), playback.TurnResult.State.GetProperty("ticks"));
        var counter = new CountingRuntime(loaded.ScriptRuntime!);
        var session = loaded with { ScriptRuntime = counter };

        var elapsed = MedianDecisionTime(session);

        Assert.True(counter.Invocations > 1000, $"Only {counter.Invocations} hook invocations ran.");
        Assert.True(elapsed < DecisionCeiling, $"Scripted AI decision took {elapsed.TotalMilliseconds:0} ms.");
    }

    [Fact]
    public void Ai_decision_with_the_scripted_reference_pack_stays_within_the_latency_ceiling()
    {
        var loaded = new PackLoadService().Load(Path.Combine(FindRepositoryRoot(), "external", "SuppaBattle", "packs"));
        var counter = new CountingRuntime(loaded.ScriptRuntime!);
        var session = loaded with { ScriptRuntime = counter };
        string[] members = ["shade-weaver", "prism-warden", "echo-mime"];
        var setup = NormalBattleService.Create(
            session,
            new BattleTeamSetup("player", members, "shade-weaver"),
            new BattleTeamSetup("rival", members, "prism-warden"));

        var elapsed = MedianDecisionTime(session, setup);

        Assert.True(counter.Invocations > 0, "No hook ran during the AI decision.");
        Assert.True(elapsed < DecisionCeiling, $"Scripted AI decision took {elapsed.TotalMilliseconds:0} ms.");
    }

    [Fact]
    public void Ai_decision_when_every_simulated_hook_runs_past_its_budget_stays_within_the_latency_ceiling()
    {
        WritePack(RunawayScript, observedPhase: "endRound");
        var session = new PackLoadService().Load(root);
        var setup = NormalBattleService.Create(session, Team("player"), Team("rival"));
        var context = new BattleDecisionContext(session, setup, setup.Rival, setup.Player, setup.State.RoundNumber);
        var failure = Assert.Throws<LuaScriptException>(() => session.CreateBattleEngine(new SeededRandomSource(1))
            .ExecuteRound(setup.State, [TurnChoice.UseTechnique("player-1", "jab", "rival-1"), TurnChoice.UseTechnique("rival-1", "jab", "player-1")]));
        Assert.Equal(LuaScriptErrorKind.InstructionBudgetExceeded, failure.Kind);

        var command = TacticalBattleOpponentStrategy.FairTense.ChooseCommand(context);
        var elapsed = MedianDecisionTime(session);

        Assert.Equal(BattleCommandKind.UseTechnique, command.Kind);
        Assert.True(elapsed < DecisionCeiling, $"Runaway AI decision took {elapsed.TotalMilliseconds:0} ms.");
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private TimeSpan MedianDecisionTime(LoadedPackSession session, NormalBattleSetup? setup = null)
    {
        setup ??= NormalBattleService.Create(session, Team("player"), Team("rival"));
        var context = new BattleDecisionContext(session, setup, setup.Rival, setup.Player, setup.State.RoundNumber);
        TacticalBattleOpponentStrategy.FairTense.ChooseCommand(context);
        var samples = Enumerable.Range(0, 3)
            .Select(_ =>
            {
                var watch = Stopwatch.StartNew();
                TacticalBattleOpponentStrategy.FairTense.ChooseCommand(context);
                return watch.Elapsed;
            })
            .Order()
            .ToArray();
        output.WriteLine($"Median warm FairTense decision: {samples[1].TotalMilliseconds:0} ms ({(session.ScriptRuntime as CountingRuntime)?.Invocations ?? 0} hook invocations over 4 decisions)");
        return samples[1];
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

    private static BattleTeamSetup Team(string sideId) =>
        new(sideId, ["striker", "guardian", "skirmisher"], "striker");

    private void WritePack(string script, string observedPhase = "afterAction")
    {
        Directory.CreateDirectory(Path.Combine(root, "scripts"));
        File.WriteAllText(Path.Combine(root, "scripts", "busy.lua"), script);
        File.WriteAllText(Path.Combine(root, "pack.json"), $$"""
        {
          "id": "busy-rules",
          "version": "1.0.0",
          "scripts": [ { "id": "busy", "path": "scripts/busy.lua" } ],
          "ruleset": {
            "id": "busy-rules",
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "physical": "attack", "default": "attack" },
              "defenseByCategory": { "physical": "defense", "default": "defense" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "affinities": [ { "id": "neutral" } ],
            "scriptHooks": [
              { "id": "observe-before", "phase": "beforeAction", "kind": "invokeScript", "scriptId": "busy", "hook": "observe" },
              { "id": "observe-damage", "phase": "modifyDamage", "kind": "invokeScript", "scriptId": "busy", "hook": "observe" },
              { "id": "observe-main", "phase": "{{observedPhase}}", "kind": "invokeScript", "scriptId": "busy", "hook": "observe" },
              { "id": "tally-round", "phase": "endRound", "kind": "invokeScript", "scriptId": "busy", "hook": "tally" }
            ],
            "techniques": [
              { "id": "jab", "displayName": "Jab", "affinityId": "neutral", "categoryId": "physical", "power": 20, "accuracy": 100 },
              { "id": "heavy-blow", "displayName": "Heavy Blow", "affinityId": "neutral", "categoryId": "physical", "power": 35, "accuracy": 85 },
              { "id": "quick-tap", "displayName": "Quick Tap", "affinityId": "neutral", "categoryId": "physical", "power": 10, "accuracy": 100, "priority": 1 },
              { "id": "brace", "displayName": "Brace", "affinityId": "neutral", "categoryId": "status", "power": 0, "accuracy": 100, "targeting": "self" }
            ],
            "combatants": [
              {
                "id": "striker",
                "displayName": "Striker",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 120, "attack": 20, "defense": 10, "speed": 30 },
                "techniqueIds": [ "jab", "heavy-blow", "quick-tap", "brace" ]
              },
              {
                "id": "guardian",
                "displayName": "Guardian",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 160, "attack": 12, "defense": 20, "speed": 10 },
                "techniqueIds": [ "jab", "heavy-blow", "quick-tap", "brace" ]
              },
              {
                "id": "skirmisher",
                "displayName": "Skirmisher",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 18, "defense": 8, "speed": 40 },
                "techniqueIds": [ "jab", "heavy-blow", "quick-tap", "brace" ]
              }
            ]
          }
        }
        """);
    }

    /// <summary>Counts the hooks the real runtime runs, so the latency tests prove scripts actually ran.</summary>
    private sealed class CountingRuntime(ICustomEffectRuntime inner) : ICustomEffectRuntime
    {
        public int Invocations { get; private set; }

        public string? Identity => inner.Identity;

        public void Invoke(CustomEffectInvocation invocation, IProposalContext context)
        {
            Invocations++;
            inner.Invoke(invocation, context);
        }
    }
}
