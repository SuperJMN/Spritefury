using SuppaBattle.Core;

namespace Spritefury.Arena.Tests;

/// <summary>
/// Guards that the script runtime leaves unscripted packs untouched: their rounds record no runtime identity and replay
/// identically.
/// </summary>
public sealed class UnscriptedBattleParityTests
{
    private static readonly string RepositoryRoot = FindRepositoryRoot();

    [Fact]
    public void Unscripted_round_manifest_has_no_runtime_identity_and_replays_identically()
    {
        var session = new PackLoadService().Load(Path.Combine(RepositoryRoot, "external", "SuppaBattle", "packs", "aether-circuit"), "en-US");
        var setup = NormalBattleService.Create(session, session.Combatants[0].Id, session.Combatants[3].Id, seed: 4242);
        var turn = NormalBattleService.ExecuteRoundDetailed(session, setup, new TacticalBattleOpponentStrategy(BattleAiProfile.Casual)
            .ChooseCommand(new BattleDecisionContext(session, setup, setup.Player, setup.Rival, setup.State.RoundNumber)));

        var manifest = NormalBattleService.CaptureReplay(session, turn);
        var replay = NormalBattleService.RunReplay(session, setup.State, manifest);

        Assert.Null(manifest.CustomEffectRuntimeIdentity);
        Assert.True(replay.MatchesManifest, string.Join(", ", replay.Mismatches.Select(x => x.Kind)));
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
}
