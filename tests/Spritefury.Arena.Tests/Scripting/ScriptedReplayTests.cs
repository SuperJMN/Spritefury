using SuppaBattle.Core;

namespace Spritefury.Arena.Tests;

/// <summary>
/// Rounds played with the engine's public scripted reference packs replay identically through the session runtime, and
/// their manifests record the runtime identity.
/// </summary>
public sealed class ScriptedReplayTests
{
    private static readonly string ReferencePacksRoot = Path.Combine(FindRepositoryRoot(), "external", "SuppaBattle", "packs");

    [Fact]
    public void Replay_ruleset_version_lists_source_packs_in_composition_order()
    {
        var session = new PackLoadService().Load(ReferencePacksRoot);

        Assert.Equal("aether-circuit@0.0.0;aether-scripted@1.0.0", session.ReplayRulesetVersion);
    }

    [Fact]
    public void Scripted_round_manifest_records_the_session_runtime_identity()
    {
        var session = new PackLoadService().Load(ReferencePacksRoot);
        var (_, turn) = PlayDecoyRound(session);

        var manifest = NormalBattleService.CaptureReplay(session, turn);

        Assert.True(turn.Result.State.GetCombatant("player-1").HasToken("decoy"));
        Assert.Equal(session.ScriptRuntime!.Identity, manifest.CustomEffectRuntimeIdentity);
        Assert.Equal(
            ("aether-circuit@0.0.0;aether-scripted@1.0.0", session.Pack.ContentHash, turn.Seed),
            (manifest.RulesetVersion, manifest.ContentHash, manifest.Seed));
    }

    [Fact]
    public void Scripted_round_replays_identically_in_a_freshly_loaded_session()
    {
        var recordingSession = new PackLoadService().Load(ReferencePacksRoot);
        var (initialState, turn) = PlayDecoyRound(recordingSession);
        var manifest = NormalBattleService.CaptureReplay(recordingSession, turn);
        var replaySession = new PackLoadService().Load(ReferencePacksRoot);

        var replay = NormalBattleService.RunReplay(replaySession, initialState, manifest);

        Assert.True(replay.MatchesManifest, string.Join(", ", replay.Mismatches.Select(x => x.Kind)));
        Assert.Equal(turn.Result.Messages.Count, replay.Result.Messages.Count);
    }

    [Fact]
    public void Scripted_round_replayed_without_scripts_reports_runtime_and_event_log_drift()
    {
        var session = new PackLoadService().Load(ReferencePacksRoot);
        var (initialState, turn) = PlayDecoyRound(session);
        var manifest = NormalBattleService.CaptureReplay(session, turn);

        var replay = BattleReplayRunner.Run(
            session.Pack.Ruleset,
            initialState,
            manifest,
            session.ReplayRulesetVersion,
            session.Pack.ContentHash,
            engineVersion: null,
            NoOpCustomEffectRuntime.Instance);

        Assert.Equal(
            [BattleReplayMismatchKind.CustomEffectRuntime, BattleReplayMismatchKind.EventLogHash],
            replay.Mismatches.Select(x => x.Kind).ToArray());
    }

    [Fact]
    public void Scripted_packs_installed_from_an_archive_replay_rounds_recorded_from_the_source_packs()
    {
        var workDirectory = Directory.CreateTempSubdirectory("spritefury-arena-scripted-archive-").FullName;
        try
        {
            var sourceRoot = Path.Combine(workDirectory, "source");
            CopyDirectory(ReferencePacksRoot, sourceRoot);
            File.WriteAllText(Path.Combine(sourceRoot, "arena.install.json"), """
            { "formatVersion": 1, "installationId": "scripted-reference", "displayName": "Scripted Reference" }
            """);
            var archivePath = Path.Combine(workDirectory, "scripted.fury");
            PackArchiveBuilder.Create(sourceRoot, archivePath);
            var installed = new PackArchiveInstaller().Install(archivePath, Path.Combine(workDirectory, "installed"));
            var sourceSession = new PackLoadService().Load(ReferencePacksRoot);
            var (initialState, turn) = PlayDecoyRound(sourceSession);
            var manifest = NormalBattleService.CaptureReplay(sourceSession, turn);
            var installedSession = new PackLoadService().Load(installed.RootDirectory);

            var replay = NormalBattleService.RunReplay(installedSession, initialState, manifest);

            Assert.True(replay.MatchesManifest, string.Join(", ", replay.Mismatches.Select(x => x.Kind)));
        }
        finally
        {
            Directory.Delete(workDirectory, recursive: true);
        }
    }

    private static (BattleState InitialState, NormalBattleTurnResult Turn) PlayDecoyRound(LoadedPackSession session)
    {
        var setup = NormalBattleService.Create(session, "shade-weaver", "prism-warden", seed: 7);
        var turn = NormalBattleService.ExecuteRoundDetailed(
            session,
            setup,
            BattleCommand.UseTechnique("decoy-split"),
            new FixedCommandStrategy(BattleCommand.UseTechnique("focus-breath")));
        return (setup.State, turn);
    }

    private static void CopyDirectory(string source, string destination)
    {
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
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
}
