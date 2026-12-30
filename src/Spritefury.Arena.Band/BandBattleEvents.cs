using System.Text.Json.Nodes;
using Spritefury.Arena.Game.Battle;
using Spritefury.Arena.Game.Packs;

namespace Spritefury.Arena.Band;

/// <summary>
/// Reduces a turn playback to the few things the band can draw: <c>t</c> text, <c>s</c> combatant sent out, <c>a</c> attack,
/// <c>h</c> health and <c>k</c> knockout. The second field is the side it concerns: 0 for the player and 1 for the rival.
/// </summary>
public static class BandBattleEvents
{
    public static JsonArray Combatant(BattleCombatantScreenState x) => new(
        x.ArchetypeId,
        x.DisplayName,
        x.Level ?? 0,
        x.CurrentHealth,
        x.MaxHealth,
        string.Join(" ", x.Tokens.Select(t => t.DisplayName).Concat(x.StatStages.Where(s => s.Stage != 0).Select(s => s.DisplayText))));

    public static JsonArray From(LoadedPackSession session, BattleScreenState before, BattleTurnPlayback playback)
    {
        var events = new JsonArray();
        var shown = before;
        foreach (var state in playback.PlaybackFrames)
        {
            Append(session, events, shown, state);
            shown = state.State;
        }

        AppendChanges(events, shown, playback.ScreenState);
        return events;
    }

    private static void Append(LoadedPackSession session, JsonArray events, BattleScreenState shown, BattlePresentationFrame frame)
    {
        // The first frame repeats the last line of the previous turn.
        if (frame.State.CurrentNarration is { Text.Length: > 0 } line && !ReferenceEquals(line, shown.CurrentNarration) && line != shown.CurrentNarration)
        {
            events.Add(new JsonArray("t", line.Text));
        }

        if (frame.VisualCue is { SubjectId: { } subject, SourceId: { } source }
            && session.Techniques.FirstOrDefault(x => string.Equals(x.Id, source, StringComparison.OrdinalIgnoreCase)) is { } technique)
        {
            events.Add(new JsonArray("a", SideOf(frame.State, subject), technique.AffinityId ?? "", technique.CategoryId, technique.AccentColor ?? ""));
        }

        AppendChanges(events, shown, frame.State);
    }

    private static void AppendChanges(JsonArray events, BattleScreenState shown, BattleScreenState state)
    {
        AppendSide(events, 0, shown.Player, state.Player);
        AppendSide(events, 1, shown.Enemy, state.Enemy);
    }

    private static void AppendSide(JsonArray events, int side, BattleCombatantScreenState shown, BattleCombatantScreenState current)
    {
        if (!string.Equals(shown.BattleId, current.BattleId, StringComparison.OrdinalIgnoreCase))
        {
            events.Add(new JsonArray("s", side, Combatant(current)));
            return;
        }

        if (shown.CurrentHealth == current.CurrentHealth)
        {
            return;
        }

        events.Add(new JsonArray("h", side, current.CurrentHealth));
        if (current.IsDefeated)
        {
            events.Add(new JsonArray("k", side));
        }
    }

    private static int SideOf(BattleScreenState state, string combatantId) =>
        state.PlayerSide.Team.Any(x => string.Equals(x.BattleId, combatantId, StringComparison.OrdinalIgnoreCase)) ? 0 : 1;
}
