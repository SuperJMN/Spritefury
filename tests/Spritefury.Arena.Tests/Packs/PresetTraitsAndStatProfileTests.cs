using System.IO.Compression;
using System.Text.Json;
using SuppaBattle.Content;
using SuppaBattle.Core;

namespace Spritefury.Arena.Tests;

public sealed class PresetTraitsAndStatProfileTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), $"spritefury-arena-preset-{Guid.NewGuid():N}");

    public PresetTraitsAndStatProfileTests()
    {
        Directory.CreateDirectory(root);
    }

    [Fact]
    public void Load_ExposesResolvedPresetTraitsBySlotInheritingArchetypeAndApplyingOverrides()
    {
        WriteRichPresetPack(root);

        var sessionEs = new PackLoadService().Load(root, "es-ES");
        var sessionEn = new PackLoadService().Load(root, "en-US");

        Assert.True(sessionEs.IsPlayable);
        Assert.True(sessionEn.IsPlayable);

        var strikerEs = sessionEs.Combatants.Single(x => x.Id == "volt-striker");
        Assert.Equal("steady-guard", strikerEs.TraitsBySlot["ability"]);
        Assert.Equal("mending-charm", strikerEs.TraitsBySlot["held-item"]);
        Assert.Equal(2, strikerEs.Traits.Count);
        Assert.Equal("Habilidad: Guardia Firme · Objeto equipado: Amuleto Curativo", strikerEs.TraitsSummary);

        var strikerEn = sessionEn.Combatants.Single(x => x.Id == "volt-striker");
        Assert.Equal("Ability: Steady Guard · Held item: Mending Charm", strikerEn.TraitsSummary);

        // Preset 1: overrides held-item only, inherits archetype ability.
        var breakerEs = strikerEs.Presets.Single(x => x.Id == "power-breaker");
        Assert.Equal("steady-guard", breakerEs.TraitsBySlot["ability"]);
        Assert.Equal("power-lens", breakerEs.TraitsBySlot["held-item"]);
        Assert.Equal("Habilidad: Guardia Firme · Objeto equipado: Lente de Poder", breakerEs.TraitsSummary);

        // Preset 2: overrides both ability (using different casing "ABILITY") and held-item.
        var wardenEs = strikerEs.Presets.Single(x => x.Id == "solar-warden");
        Assert.Equal(2, wardenEs.Traits.Count);
        Assert.Equal("solar-surge", wardenEs.TraitsBySlot["ability"]);
        Assert.Equal("mending-charm", wardenEs.TraitsBySlot["held-item"]);
        Assert.Equal("Habilidad: Pulso Solar · Objeto equipado: Amuleto Curativo", wardenEs.TraitsSummary);

        // Preset 3: omits traitsBySlot, inherits full archetype traits.
        var baselineEs = strikerEs.Presets.Single(x => x.Id == "baseline");
        Assert.Equal("steady-guard", baselineEs.TraitsBySlot["ability"]);
        Assert.Equal("mending-charm", baselineEs.TraitsBySlot["held-item"]);
    }

    [Fact]
    public void Load_UsesPackDeclaredTraitSlotDisplayNamesAndFallsBackToSlotId()
    {
        WriteRichPresetPack(root);

        var sessionEs = new PackLoadService().Load(root, "es-ES");
        var sessionEn = new PackLoadService().Load(root, "en-US");

        var sentinelEs = sessionEs.Combatants.Single(x => x.Id == "stone-sentinel");
        var rawPresetEs = sentinelEs.Presets.Single(x => x.Id == "raw-build");
        Assert.Equal("Reliquia: Sello Antiguo · unlabeled-slot: Marca Cruda", rawPresetEs.TraitsSummary);

        var sentinelEn = sessionEn.Combatants.Single(x => x.Id == "stone-sentinel");
        var rawPresetEn = sentinelEn.Presets.Single(x => x.Id == "raw-build");
        Assert.Equal("Relic: Ancient Seal · unlabeled-slot: Raw Mark", rawPresetEn.TraitsSummary);
    }

    [Fact]
    public void CombatantPresetOption_ValueEqualityHoldsAcrossSeparateLoads()
    {
        WriteRichPresetPack(root);

        var first = new PackLoadService().Load(root, "es")
            .Combatants.Single(x => x.Id == "volt-striker")
            .Presets.Single(x => x.Id == "power-breaker");
        var second = new PackLoadService().Load(root, "es")
            .Combatants.Single(x => x.Id == "volt-striker")
            .Presets.Single(x => x.Id == "power-breaker");

        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
    }

    [Fact]
    public void Load_ResolvesLocalizedStatProfileDisplayNamesByActiveLocale()
    {
        WriteRichPresetPack(root);

        var sessionEs = new PackLoadService().Load(root, "es-ES");
        var sessionEsMx = new PackLoadService().Load(root, "es-MX");
        var sessionEn = new PackLoadService().Load(root, "en");

        var strikerEs = sessionEs.Combatants.Single(x => x.Id == "volt-striker");
        var breakerEs = strikerEs.Presets.Single(x => x.Id == "power-breaker");
        var wardenEs = strikerEs.Presets.Single(x => x.Id == "solar-warden");
        var baselineEs = strikerEs.Presets.Single(x => x.Id == "baseline");

        Assert.Equal("fierce", breakerEs.StatProfileId);
        Assert.Equal("Feroz", breakerEs.StatProfileDisplayName);
        Assert.True(breakerEs.HasStatProfile);

        // "calm" only has an English displayName -> falls back to "en" when loading "es-ES".
        Assert.Equal("calm", wardenEs.StatProfileId);
        Assert.Equal("Calm", wardenEs.StatProfileDisplayName);

        // "baseline" has no statProfileId.
        Assert.Null(baselineEs.StatProfileId);
        Assert.Null(baselineEs.StatProfileDisplayName);
        Assert.False(baselineEs.HasStatProfile);

        // Regional locale es-MX uses exact match when provided.
        var breakerEsMx = sessionEsMx.Combatants
            .Single(x => x.Id == "volt-striker")
            .Presets.Single(x => x.Id == "power-breaker");
        Assert.Equal("Feroz MX", breakerEsMx.StatProfileDisplayName);

        // English locale resolves English displayName.
        var breakerEn = sessionEn.Combatants
            .Single(x => x.Id == "volt-striker")
            .Presets.Single(x => x.Id == "power-breaker");
        Assert.Equal("Fierce", breakerEn.StatProfileDisplayName);

        // StatProfile without any displayNames falls back to its raw ID.
        var sentinelEs = sessionEs.Combatants.Single(x => x.Id == "stone-sentinel");
        var rawPreset = sentinelEs.Presets.Single(x => x.Id == "raw-build");
        Assert.Equal("unlabeled-profile", rawPreset.StatProfileId);
        Assert.Equal("unlabeled-profile", rawPreset.StatProfileDisplayName);
    }

    [Fact]
    public void CombatantOptionAndPresetOption_FormatHelpers_ExposeProfileAndTraitsConsistently()
    {
        WriteRichPresetPack(root);

        var sessionEs = new PackLoadService().Load(root, "es");
        var sessionEn = new PackLoadService().Load(root, "en");

        var strikerEs = sessionEs.Combatants.Single(x => x.Id == "volt-striker");
        var breakerEs = strikerEs.Presets.Single(x => x.Id == "power-breaker");
        var baselineEs = strikerEs.Presets.Single(x => x.Id == "baseline");

        Assert.Equal("Rompedor (Feroz)", breakerEs.FormatPickerLabel());
        Assert.Equal("Perfil: Feroz · Habilidad: Guardia Firme · Objeto equipado: Lente de Poder", breakerEs.FormatDetailsSummary("es"));
        Assert.Equal("Rompedor · Perfil: Feroz · Habilidad: Guardia Firme · Objeto equipado: Lente de Poder", strikerEs.FormatMemberSummary("power-breaker", "es"));

        // Baseline preset has no statProfile -> omits "Perfil:" cleanly.
        Assert.Equal("Base", baselineEs.FormatPickerLabel());
        Assert.Equal("Habilidad: Guardia Firme · Objeto equipado: Amuleto Curativo", baselineEs.FormatDetailsSummary("es"));

        // Unknown presetId falls back cleanly to archetype traits.
        Assert.Equal(strikerEs.TraitsSummary, strikerEs.FormatMemberSummary("missing-preset", "es"));

        var strikerEn = sessionEn.Combatants.Single(x => x.Id == "volt-striker");
        var breakerEn = strikerEn.Presets.Single(x => x.Id == "power-breaker");
        Assert.Equal("Breaker (Fierce)", breakerEn.FormatPickerLabel());
        Assert.Equal("Profile: Fierce · Ability: Steady Guard · Held item: Power Lens", breakerEn.FormatDetailsSummary("en"));

        // Avoids duplicating stat profile in picker label when displayName already contains it.
        var alreadyNamed = breakerEn with { DisplayName = "Fierce Breaker" };
        Assert.Equal("Fierce Breaker", alreadyNamed.FormatPickerLabel());
    }

    [Fact]
    public void CombatantPresetOption_WithClone_RecomputesTraitsBySlotAndRejectsDuplicateSlots()
    {
        var original = new CombatantPresetOption(
            "p1",
            "Preset 1",
            "HP 100",
            "Strike",
            "fierce",
            "Feroz")
        {
            Traits =
            [
                new CombatantTraitOption("ability", "Habilidad", "steady-guard", "Guardia Firme"),
            ],
        };

        var updated = original with
        {
            Traits =
            [
                new CombatantTraitOption(" held-item ", "Objeto", " power-lens ", "Lente de Poder"),
            ],
        };

        Assert.Single(updated.TraitsBySlot);
        Assert.Equal("power-lens", updated.TraitsBySlot["held-item"]);
        Assert.False(updated.TraitsBySlot.ContainsKey("ability"));
        Assert.Equal("Objeto: Lente de Poder", updated.TraitsSummary);

        Assert.Throws<ArgumentException>(() => original with
        {
            Traits =
            [
                new CombatantTraitOption("ability", "Habilidad", "steady-guard", "Guardia Firme"),
                new CombatantTraitOption(" ABILITY ", "Habilidad", "solar-surge", "Pulso Solar"),
            ],
        });
    }

    [Fact]
    public void NormalBattleService_TwoPresetsOfSameCombatant_ApplyDistinctTraitsAndRealCombatEffects()
    {
        WriteRichPresetPack(root);
        var session = new PackLoadService().Load(root, "es");

        // Mirror matchup: same archetype on both sides, different presets with different traits.
        // power-breaker has power-lens (+50% damage) + steady-guard.
        // solar-warden has solar-surge + mending-charm (end-of-round heal + activates trait).
        var breakerTeam = new BattleTeamSetup(
            "player",
            [new BattleTeamMemberSetup("volt-striker", "power-breaker")],
            "volt-striker");
        var wardenTeam = new BattleTeamSetup(
            "rival",
            [new BattleTeamMemberSetup("volt-striker", "solar-warden")],
            "volt-striker");

        var setup = NormalBattleService.Create(session, breakerTeam, wardenTeam, seed: 17);
        var breaker = setup.State.GetActiveCombatant("player");
        var warden = setup.State.GetActiveCombatant("rival");

        Assert.Equal("steady-guard", breaker.TraitsBySlot["ability"]);
        Assert.Equal("power-lens", breaker.TraitsBySlot["held-item"]);
        Assert.Equal("solar-surge", warden.TraitsBySlot["ability"]);
        Assert.Equal("mending-charm", warden.TraitsBySlot["held-item"]);

        var wardenStartHp = warden.CurrentHealth;
        var breakerStartHp = breaker.CurrentHealth;

        var round = NormalBattleService.ExecuteRound(
            session,
            setup,
            BattleCommand.UseTechnique("spark-jab"),
            new FixedTechniqueStrategy("spark-jab"));

        var breakerDamageToWarden = round.Messages
            .Where(e => e.Kind == BattleEventKind.DamageApplied && e.SubjectId == warden.Id)
            .Sum(e => e.Value ?? 0);
        var wardenDamageToBreaker = round.Messages
            .Where(e => e.Kind == BattleEventKind.DamageApplied && e.SubjectId == breaker.Id)
            .Sum(e => e.Value ?? 0);
        var wardenHeal = round.Messages
            .Where(e => e.Kind == BattleEventKind.HealingApplied && e.SubjectId == warden.Id)
            .Sum(e => e.Value ?? 0);
        var breakerHeal = round.Messages
            .Where(e => e.Kind == BattleEventKind.HealingApplied && e.SubjectId == breaker.Id)
            .Sum(e => e.Value ?? 0);

        // power-breaker's power-lens + fierce stat profile deals noticeably more damage than solar-warden.
        Assert.True(
            breakerDamageToWarden > wardenDamageToBreaker,
            $"Expected power-breaker ({breakerDamageToWarden}) to out-damage solar-warden ({wardenDamageToBreaker}).");
        // solar-warden's mending-charm activates and heals at end of round; power-breaker does not have mending-charm.
        Assert.True(wardenHeal > 0, "Expected solar-warden's mending-charm to heal at round end.");
        Assert.Equal(0, breakerHeal);
        Assert.Contains(round.Messages, e => e.Kind == BattleEventKind.TraitActivated && e.SourceId == "mending-charm" && e.SubjectId == warden.Id);
        Assert.Contains(
            round.Calculations.Where(c => c.SubjectId == breaker.Id).SelectMany(c => c.Modifiers),
            modifier => string.Equals(modifier.Label, "power-lens.boost", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(
            round.Calculations.Where(c => c.SubjectId == warden.Id).SelectMany(c => c.Modifiers),
            modifier => string.Equals(modifier.Label, "power-lens.boost", StringComparison.OrdinalIgnoreCase));
        var breakerAfter = round.State.GetActiveCombatant("player");
        var wardenAfter = round.State.GetActiveCombatant("rival");
        Assert.Equal(wardenStartHp - breakerDamageToWarden + wardenHeal, wardenAfter.CurrentHealth);
        Assert.Equal(breakerStartHp - wardenDamageToBreaker, breakerAfter.CurrentHealth);
    }

    [Fact]
    public void TowerFlow_PreservesPresetTraitsAcrossEncountersMasteryProgressionShopAndCarryover()
    {
        WriteRichPresetPack(root);
        var session = new PackLoadService().Load(root, "es");

        // Pick non-default preset ("solar-warden") for volt-striker in Tower.
        var playerTeam = new BattleTeamSetup(
            "player",
            [new BattleTeamMemberSetup("volt-striker", "solar-warden")],
            "volt-striker");
        var run = TowerRunService.Start(session, playerTeam, seed: 5);

        // Win 2 battles so TowerMasteryService advances MasteryPoints to 2 (Potential rank P1, stat boost active!).
        for (var i = 0; i < 2; i++)
        {
            var enc = TowerRunService.BeginEncounter(run, encounterSeed: 10 + i);
            var summary = new TowerBattleSummary(
                TowerBattleOutcome.Victory,
                TurnCount: 2,
                [
                    new TowerBattleParticipantSummary("volt-striker", "Rayo", TowerBattleSide.Player, false, 90, 100, Contributed: true),
                    new TowerBattleParticipantSummary(enc.RivalTeam.Members[0].ArchetypeId, "Rival", TowerBattleSide.Rival, true, 0, 100, Contributed: true),
                ]);
            run = TowerRunService.ResolveBattle(enc, summary).Run;
        }

        // Also apply a Tower shop level-up to verify PresetId survives TowerShopService mutations.
        run = run with { Coins = 100 };
        var levelOffer = TowerShopService.GetOffers(run).First(x => x.Kind == TowerShopOfferKind.LevelUp);
        run = TowerShopService.Purchase(run, levelOffer).Run;

        var member = Assert.Single(run.PlayerTeam.Members);
        Assert.Equal("solar-warden", member.PresetId);
        Assert.Equal(2, member.MasteryPoints);

        // Start a real Tower encounter battle with MasteryPoints > 0 and Carryover.
        var nextEncounter = TowerRunService.BeginEncounter(run, encounterSeed: 99);
        var carryover = new BattleTeamCarryover(
            [new BattleCombatantCarryover("volt-striker", currentHealth: 60, maximumHealth: 150)]);
        var battleSetup = NormalBattleService.Create(
            session,
            nextEncounter.PlayerTeam,
            nextEncounter.RivalTeam,
            nextEncounter.Seed,
            playerCarryover: carryover);

        var playerCombatant = battleSetup.State.GetActiveCombatant("player");
        Assert.Equal("solar-surge", playerCombatant.TraitsBySlot["ability"]);
        Assert.Equal("mending-charm", playerCombatant.TraitsBySlot["held-item"]);

        var round = NormalBattleService.ExecuteRound(
            session,
            battleSetup,
            BattleCommand.UseTechnique("spark-jab"),
            new FixedTechniqueStrategy("spark-jab"));

        Assert.Contains(round.Messages, e => e.Kind == BattleEventKind.TraitActivated && e.SourceId == "mending-charm" && e.SubjectId == playerCombatant.Id);
        Assert.Contains(round.Messages, e => e.Kind == BattleEventKind.HealingApplied && e.SubjectId == playerCombatant.Id && (e.Value ?? 0) > 0);
    }

    [Fact]
    public void Load_IncompatibleFutureSchemaVersion_ReturnsUnplayableSessionWithClearLocalizedError()
    {
        WritePack(root, """
        {
          "id": "future-pack",
          "schemaVersion": 2,
          "ruleset": {
            "id": "future-pack",
            "futureIncompatibleSection": { "unexpected": true }
          }
        }
        """);

        var sessionEs = new PackLoadService().Load(root, "es-ES");
        var sessionEn = new PackLoadService().Load(root, "en-US");

        Assert.False(sessionEs.IsPlayable);
        var issueEs = Assert.Single(sessionEs.ValidationIssues, i => i.Code == "unsupported-schema-version");
        Assert.Equal(ContentPackValidationSeverity.Error, issueEs.Severity);
        Assert.Contains("future-pack", issueEs.Message, StringComparison.Ordinal);
        Assert.Contains("schemaVersion 2", issueEs.Message, StringComparison.Ordinal);
        Assert.Contains("1", issueEs.Message, StringComparison.Ordinal);
        Assert.Contains("Arena", issueEs.Message, StringComparison.Ordinal);

        Assert.False(sessionEn.IsPlayable);
        var issueEn = Assert.Single(sessionEn.ValidationIssues, i => i.Code == "unsupported-schema-version");
        Assert.Equal(ContentPackValidationSeverity.Error, issueEn.Severity);
        Assert.Contains("future-pack", issueEn.Message, StringComparison.Ordinal);
        Assert.Contains("schemaVersion 2", issueEn.Message, StringComparison.Ordinal);
        Assert.Contains("Update Arena", issueEn.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("0", "schemaVersion 0")]
    [InlineData("\"2\"", "schemaVersion")]
    [InlineData("1.5", "schemaVersion")]
    [InlineData("null", "schemaVersion")]
    public void Load_InvalidOrBelowMinimumSchemaVersion_ReturnsClearUnsupportedSchemaError(
        string schemaVersionJson,
        string expectedFragment)
    {
        WritePack(root, $$"""
        {
          "id": "bad-schema-pack",
          "schemaVersion": {{schemaVersionJson}}
        }
        """);

        var session = new PackLoadService().Load(root, "es");

        Assert.False(session.IsPlayable);
        var issue = Assert.Single(session.ValidationIssues, i => i.Code == "unsupported-schema-version");
        Assert.Equal(ContentPackValidationSeverity.Error, issue.Severity);
        Assert.Contains("bad-schema-pack", issue.Message, StringComparison.Ordinal);
        Assert.Contains(expectedFragment, issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_ValidBasePackWithIncompatibleOverlaySchemaVersion_ReportsSchemaErrorWithoutCrashing()
    {
        WriteRichPresetPack(Path.Combine(root, "base"));
        WritePack(Path.Combine(root, "future-overlay"), """
        {
          "id": "future-overlay",
          "schemaVersion": 99,
          "dependencies": [ { "id": "rich-preset-pack" } ]
        }
        """);

        var session = new PackLoadService().Load(root, "es");

        Assert.False(session.IsPlayable);
        Assert.Contains(session.SourcePacks, p => p.Id == "rich-preset-pack");
        var issue = Assert.Single(session.ValidationIssues, i => i.Code == "unsupported-schema-version");
        Assert.Contains("future-overlay", issue.Message, StringComparison.Ordinal);
        Assert.Contains("schemaVersion 99", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void InstalledPackCatalog_LoadWithCompatibleOverlays_IncompatibleBaseSchema_ReturnsLocalizedIssueInsteadOfThrowing()
    {
        var baseRoot = Path.Combine(root, "future-base");
        WritePack(baseRoot, """
        {
          "id": "future-base",
          "schemaVersion": 2
        }
        """);

        var installedRoot = Path.Combine(root, "installed");
        var overlayRoot = Path.Combine(installedRoot, "bonus-mod");
        ArenaInstallManifest.Write(overlayRoot, ArenaInstallManifest.Create("bonus-mod", "Bonus Mod", InstalledPackKind.Overlay));
        WritePack(overlayRoot, """
        {
          "id": "bonus-mod",
          "schemaVersion": 1,
          "dependencies": [ { "id": "future-base" } ]
        }
        """);

        var result = InstalledPackCatalog.LoadWithCompatibleOverlays(baseRoot, installedRoot, ["bonus-mod"], "es");

        Assert.False(result.Session.IsPlayable);
        Assert.Empty(result.ActiveOverlayIds);
        Assert.Equal(["bonus-mod"], result.DroppedOverlayIds);
        var issue = Assert.Single(result.Session.ValidationIssues, i => i.Code == "unsupported-schema-version");
        Assert.Equal(ContentPackValidationSeverity.Error, issue.Severity);
        Assert.Contains("future-base", issue.Message, StringComparison.Ordinal);
        Assert.Contains("schemaVersion 2", issue.Message, StringComparison.Ordinal);
        Assert.Contains("Actualiza Arena", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_UnsupportedSchemaVersionWithoutStringId_LabelsTheIssueWithThePackFolder()
    {
        WritePack(Path.Combine(root, "nameless-folder"), """
        {
          "id": 7,
          "schemaVersion": 0
        }
        """);

        var session = new PackLoadService().Load(root, "en");

        var issue = Assert.Single(session.ValidationIssues, i => i.Code == "unsupported-schema-version");
        Assert.Equal("packs.nameless-folder.schemaVersion", issue.Path);
        Assert.Equal(
            "Pack 'nameless-folder' uses an incompatible schema version (schemaVersion 0); minimum supported is schemaVersion 1 (current: 1).",
            issue.Message);
    }

    [Fact]
    public void Load_NonIntegerSchemaVersion_ReportsLocalizedIssueAtThePackPath()
    {
        WritePack(root, """
        {
          "id": "  typed-pack  ",
          "schemaVersion": "1"
        }
        """);

        var session = new PackLoadService().Load(root, "es");

        var issue = Assert.Single(session.ValidationIssues, i => i.Code == "unsupported-schema-version");
        Assert.Equal("packs.typed-pack.schemaVersion", issue.Path);
        Assert.Equal(
            "El pack 'typed-pack' declara un 'schemaVersion' no válido; debe ser un número entero compatible (1..1).",
            issue.Message);
    }

    [Fact]
    public void Load_MalformedJsonPack_ThrowsJsonExceptionRatherThanFalseSchemaError()
    {
        WritePack(root, "{ not valid json");

        Assert.ThrowsAny<JsonException>(() => new PackLoadService().Load(root, "es"));
    }

    [Fact]
    public void PackArchiveInstaller_IncompatibleSchemaVersionArchive_ThrowsClearLocalizedInvalidDataException()
    {
        var sourceRoot = Path.Combine(root, "future-archive-src", "future-pack");
        WritePack(sourceRoot, """
        {
          "id": "future-pack",
          "schemaVersion": 3
        }
        """);
        var archivePath = Path.Combine(root, "future-pack.fury");
        ZipFile.CreateFromDirectory(Path.Combine(root, "future-archive-src"), archivePath);
        var installedRoot = Path.Combine(root, "installed");

        var exEs = Assert.Throws<InvalidDataException>(() =>
            new PackArchiveInstaller().Install(archivePath, installedRoot, locale: "es"));
        Assert.Contains("future-pack", exEs.Message, StringComparison.Ordinal);
        Assert.Contains("schemaVersion 3", exEs.Message, StringComparison.Ordinal);
        Assert.Contains("Actualiza Arena", exEs.Message, StringComparison.Ordinal);

        var exEn = Assert.Throws<InvalidDataException>(() =>
            new PackArchiveInstaller().Install(archivePath, installedRoot, locale: "en"));
        Assert.Contains("future-pack", exEn.Message, StringComparison.Ordinal);
        Assert.Contains("schemaVersion 3", exEn.Message, StringComparison.Ordinal);
        Assert.Contains("Update Arena", exEn.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void PackArchiveBuilder_IncompatibleSchemaVersionSource_ThrowsClearInvalidDataException()
    {
        var sourceRoot = Path.Combine(root, "future-builder-src");
        Directory.CreateDirectory(sourceRoot);
        ArenaInstallManifest.Write(sourceRoot, ArenaInstallManifest.Create("future-pack", "Future Pack"));
        WritePack(Path.Combine(sourceRoot, "pack"), """
        {
          "id": "future-pack",
          "schemaVersion": 2
        }
        """);
        var archivePath = Path.Combine(root, "future-builder.fury");

        var ex = Assert.Throws<InvalidDataException>(() => PackArchiveBuilder.Create(sourceRoot, archivePath));
        Assert.Contains("future-pack", ex.Message, StringComparison.Ordinal);
        Assert.Contains("schemaVersion 2", ex.Message, StringComparison.Ordinal);
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static void WriteRichPresetPack(string directory)
    {
        WritePack(directory, """
        {
          "id": "rich-preset-pack",
          "schemaVersion": 1,
          "version": "1.0.0",
          "ruleset": {
            "id": "rich-preset-pack",
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "physical": "attack", "special": "attack", "default": "attack" },
              "defenseByCategory": { "physical": "defense", "special": "defense", "default": "defense" }
            },
            "statDerivation": {
              "levelStatId": "level",
              "defaultLevel": 50,
              "defaultIndividualValue": 15,
              "effortDivisor": 4,
              "scaleDivisor": 100,
              "healthLevelBonus": 10,
              "otherStatBonus": 5
            },
            "statProfiles": [
              {
                "id": "fierce",
                "displayNames": {
                  "en": "Fierce",
                  "es": "Feroz",
                  "es-MX": "Feroz MX"
                },
                "statMultipliers": {
                  "attack": 1.1,
                  "defense": 0.9
                }
              },
              {
                "id": "calm",
                "displayNames": {
                  "en": "Calm"
                },
                "statMultipliers": {
                  "defense": 1.1,
                  "attack": 0.9
                }
              },
              {
                "id": "unlabeled-profile",
                "statMultipliers": {
                  "speed": 1.1
                }
              }
            ],
            "affinities": [
              { "id": "neutral", "displayNames": { "en": "Neutral", "es": "Neutro" } }
            ],
            "traitSlots": [
              { "id": "ability", "displayNames": { "en": "Ability", "es": "Habilidad" } },
              { "id": "held-item", "displayNames": { "en": "Held item", "es": "Objeto equipado" } },
              { "id": "relic", "displayNames": { "en": "Relic", "es": "Reliquia" } },
              { "id": "unlabeled-slot" }
            ],
            "traits": [
              {
                "id": "steady-guard",
                "slotId": "ability",
                "displayNames": { "en": "Steady Guard", "es": "Guardia Firme" },
                "effects": []
              },
              {
                "id": "solar-surge",
                "slotId": "ability",
                "displayNames": { "en": "Solar Surge", "es": "Pulso Solar" },
                "effects": []
              },
              {
                "id": "ancient-seal",
                "slotId": "relic",
                "displayNames": { "en": "Ancient Seal", "es": "Sello Antiguo" },
                "effects": []
              },
              {
                "id": "raw-mark",
                "slotId": "unlabeled-slot",
                "displayNames": { "en": "Raw Mark", "es": "Marca Cruda" },
                "effects": []
              },
              {
                "id": "power-lens",
                "slotId": "held-item",
                "displayNames": { "en": "Power Lens", "es": "Lente de Poder" },
                "effects": [
                  {
                    "phase": "modifyDamage",
                    "kind": "modifyDamage",
                    "amount": 1.5,
                    "detailId": "power-lens.boost",
                    "when": { "kind": "sourceOwnerIsUser" }
                  }
                ]
              },
              {
                "id": "mending-charm",
                "slotId": "held-item",
                "displayNames": { "en": "Mending Charm", "es": "Amuleto Curativo" },
                "effects": [
                  {
                    "phase": "endRound",
                    "kind": "activateTrait",
                    "when": { "kind": "sourceOwnerIsUser" }
                  },
                  {
                    "phase": "endRound",
                    "kind": "heal",
                    "target": "sourceOwner",
                    "amount": 12,
                    "when": { "kind": "sourceOwnerIsUser" }
                  }
                ]
              }
            ],
            "techniques": [
              {
                "id": "spark-jab",
                "displayName": "Spark Jab",
                "displayNames": { "en": "Spark Jab", "es": "Golpe Chispa" },
                "affinityId": "neutral",
                "categoryId": "physical",
                "power": 30,
                "accuracy": 100
              },
              {
                "id": "heavy-slam",
                "displayName": "Heavy Slam",
                "displayNames": { "en": "Heavy Slam", "es": "Impacto Pesado" },
                "affinityId": "neutral",
                "categoryId": "physical",
                "power": 50,
                "accuracy": 100
              }
            ],
            "combatants": [
              {
                "id": "volt-striker",
                "displayName": "Volt Striker",
                "displayNames": { "en": "Volt Striker", "es": "Rayo" },
                "affinityIds": [ "neutral" ],
                "baseStats": { "hp": 80, "attack": 70, "defense": 65, "speed": 75 },
                "stats": { "hp": 140, "attack": 85, "defense": 80, "speed": 90, "level": 50 },
                "techniqueIds": [ "spark-jab" ],
                "techniquePoolIds": [ "spark-jab", "heavy-slam" ],
                "traitsBySlot": {
                  "ability": "steady-guard",
                  "held-item": "mending-charm"
                },
                "presets": [
                  {
                    "id": "power-breaker",
                    "displayName": "Breaker",
                    "displayNames": { "en": "Breaker", "es": "Rompedor" },
                    "statProfileId": "fierce",
                    "level": 50,
                    "techniqueIds": [ "spark-jab" ],
                    "traitsBySlot": {
                      "held-item": "power-lens"
                    }
                  },
                  {
                    "id": "solar-warden",
                    "displayName": "Warden",
                    "displayNames": { "en": "Warden", "es": "Guardián" },
                    "statProfileId": "calm",
                    "level": 50,
                    "techniqueIds": [ "spark-jab" ],
                    "traitsBySlot": {
                      "ABILITY": "solar-surge",
                      "held-item": "mending-charm"
                    }
                  },
                  {
                    "id": "baseline",
                    "displayName": "Base",
                    "displayNames": { "en": "Base", "es": "Base" },
                    "level": 50,
                    "techniqueIds": [ "spark-jab" ]
                  }
                ]
              },
              {
                "id": "stone-sentinel",
                "displayName": "Stone Sentinel",
                "displayNames": { "en": "Stone Sentinel", "es": "Centinela" },
                "affinityIds": [ "neutral" ],
                "baseStats": { "hp": 90, "attack": 60, "defense": 85, "speed": 50 },
                "stats": { "hp": 150, "attack": 75, "defense": 100, "speed": 65, "level": 50 },
                "techniqueIds": [ "spark-jab" ],
                "presets": [
                  {
                    "id": "raw-build",
                    "displayName": "Raw",
                    "statProfileId": "unlabeled-profile",
                    "level": 50,
                    "techniqueIds": [ "spark-jab" ],
                    "traitsBySlot": {
                      "relic": "ancient-seal",
                      "unlabeled-slot": "raw-mark"
                    }
                  }
                ]
              }
            ]
          }
        }
        """);
    }

    private static void WritePack(string directory, string json)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "pack.json"), json);
    }

    private sealed class FixedTechniqueStrategy(string techniqueId) : IBattleOpponentStrategy
    {
        public BattleCommand ChooseCommand(BattleDecisionContext context) =>
            BattleCommand.UseTechnique(techniqueId);

        public string ChooseReplacement(BattleDecisionContext context) =>
            context.Setup.State.Combatants
                .First(c => string.Equals(c.SideId, context.ActingSide.SideId, StringComparison.OrdinalIgnoreCase) && !c.IsDefeated)
                .Id;
    }
}
