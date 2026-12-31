namespace FusionRpg.Core.Cultivation;

/// <summary>
/// CultivationProgress backbone value object (blueprint
/// `cultivation-progress.ts`): one per (actor, track), owns ALL segment
/// arithmetic (grant min→max while filling labour, polish max→perfect, bank on
/// breakthrough, labour loss on failure). Transitions return a new immutable
/// value; snapshots are plain <see cref="CultivationProgressState"/> DTOs.
/// </summary>
public sealed class CultivationProgress
{
    public string TrackId { get; }
    public string StageId { get; }
    public double Labour { get; }
    public double PolishLabour { get; }
    public IReadOnlyDictionary<string, double> Banked { get; }
    public IReadOnlyList<BreakthroughHistoryEntry> History { get; }
    public IReadOnlyList<string> LearnedTechniques { get; }
    public IReadOnlyList<string> DissolvedTechniques { get; }
    public string? TechniqueId { get; }
    public IReadOnlyList<string> EquippedTechniques { get; }
    public IReadOnlyDictionary<string, double> Affinities { get; }
    public string? LastFamilyId { get; }
    public string? ElementAffinity { get; }
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, double>> TechniqueRolls { get; }
    public IReadOnlyDictionary<string, IReadOnlyList<string>> TechniqueAffixes { get; }
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, double>>> TechniqueAffixRolls { get; }

    public CultivationProgress(CultivationProgressState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        TrackId = state.TrackId;
        StageId = state.StageId;
        Labour = state.Labour;
        PolishLabour = state.PolishLabour;
        Banked = new Dictionary<string, double>(state.Banked ?? new Dictionary<string, double>(), StringComparer.Ordinal);
        History = (state.History ?? Array.Empty<BreakthroughHistoryEntry>()).Select(e => e with { }).ToArray();
        LearnedTechniques = (state.LearnedTechniques ?? Array.Empty<string>()).ToArray();
        DissolvedTechniques = (state.DissolvedTechniques ?? Array.Empty<string>()).ToArray();
        TechniqueId = state.TechniqueId;
        EquippedTechniques = state.EquippedTechniques is not null
            ? state.EquippedTechniques.ToArray()
            : state.TechniqueId is not null ? new[] { state.TechniqueId } : Array.Empty<string>();
        Affinities = new Dictionary<string, double>(state.Affinities ?? new Dictionary<string, double>(), StringComparer.Ordinal);
        LastFamilyId = state.LastFamilyId;
        ElementAffinity = TechniqueValues.IsElement(state.ElementAffinity) ? state.ElementAffinity : null;

        var rolls = new Dictionary<string, IReadOnlyDictionary<string, double>>(StringComparer.Ordinal);
        if (state.TechniqueRolls is not null)
        {
            foreach (var (techId, values) in state.TechniqueRolls)
                rolls[techId] = new Dictionary<string, double>(values, StringComparer.Ordinal);
        }
        TechniqueRolls = rolls;

        var affixes = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        if (state.TechniqueAffixes is not null)
        {
            foreach (var (techId, ids) in state.TechniqueAffixes)
                affixes[techId] = ids.ToArray();
        }
        TechniqueAffixes = affixes;

        var affixRolls = new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, double>>>(StringComparer.Ordinal);
        if (state.TechniqueAffixRolls is not null)
        {
            foreach (var (techId, perAffix) in state.TechniqueAffixRolls)
            {
                var copy = new Dictionary<string, IReadOnlyDictionary<string, double>>(StringComparer.Ordinal);
                foreach (var (affixId, values) in perAffix)
                    copy[affixId] = new Dictionary<string, double>(values, StringComparer.Ordinal);
                affixRolls[techId] = copy;
            }
        }
        TechniqueAffixRolls = affixRolls;
    }

    public static CultivationProgress At(string stageId, string trackId) =>
        new(new CultivationProgressState(trackId, stageId, 0, 0, new Dictionary<string, double>()));

    public CultivationProgressState ToState()
    {
        var rolls = new Dictionary<string, IReadOnlyDictionary<string, double>>(StringComparer.Ordinal);
        foreach (var (techId, values) in TechniqueRolls)
            rolls[techId] = new Dictionary<string, double>(values, StringComparer.Ordinal);
        var affixes = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var (techId, ids) in TechniqueAffixes)
            affixes[techId] = ids.ToArray();
        var affixRolls = new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, double>>>(StringComparer.Ordinal);
        foreach (var (techId, perAffix) in TechniqueAffixRolls)
        {
            var copy = new Dictionary<string, IReadOnlyDictionary<string, double>>(StringComparer.Ordinal);
            foreach (var (affixId, values) in perAffix)
                copy[affixId] = new Dictionary<string, double>(values, StringComparer.Ordinal);
            affixRolls[techId] = copy;
        }
        return new CultivationProgressState(
            TrackId,
            StageId,
            Labour,
            PolishLabour,
            new Dictionary<string, double>(Banked, StringComparer.Ordinal),
            History.Select(e => e with { }).ToArray(),
            LearnedTechniques.ToArray(),
            DissolvedTechniques.ToArray(),
            EquippedTechniques.Count > 0 ? EquippedTechniques[0] : null,
            EquippedTechniques.ToArray(),
            rolls,
            affixes,
            affixRolls,
            new Dictionary<string, double>(Affinities, StringComparer.Ordinal),
            LastFamilyId,
            ElementAffinity);
    }

    public CultivationProgress WithLearned(
        string techniqueId,
        IReadOnlyDictionary<string, double>? rolls = null,
        IReadOnlyList<string>? affixIds = null,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, double>>? affixRolls = null)
    {
        if (LearnedTechniques.Contains(techniqueId)) return this;
        var state = ToState();
        var learned = LearnedTechniques.Append(techniqueId).ToArray();
        var newRolls = new Dictionary<string, IReadOnlyDictionary<string, double>>(TechniqueRolls, StringComparer.Ordinal)
        {
            [techniqueId] = new Dictionary<string, double>(rolls ?? new Dictionary<string, double>(), StringComparer.Ordinal),
        };
        var newAffixes = new Dictionary<string, IReadOnlyList<string>>(TechniqueAffixes, StringComparer.Ordinal)
        {
            [techniqueId] = (affixIds ?? Array.Empty<string>()).ToArray(),
        };
        var copyAffixRolls = new Dictionary<string, IReadOnlyDictionary<string, double>>(StringComparer.Ordinal);
        if (affixRolls is not null)
        {
            foreach (var (affixId, values) in affixRolls)
                copyAffixRolls[affixId] = new Dictionary<string, double>(values, StringComparer.Ordinal);
        }
        var newAffixRolls = new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, double>>>(TechniqueAffixRolls, StringComparer.Ordinal)
        {
            [techniqueId] = copyAffixRolls,
        };
        return new CultivationProgress(state with
        {
            LearnedTechniques = learned,
            TechniqueRolls = newRolls,
            TechniqueAffixes = newAffixes,
            TechniqueAffixRolls = newAffixRolls,
        });
    }

    public CultivationProgress WithEquipped(string? techniqueId, string? familyId = null)
    {
        return new CultivationProgress(ToState() with
        {
            TechniqueId = techniqueId,
            EquippedTechniques = techniqueId is null ? Array.Empty<string>() : new[] { techniqueId },
            LastFamilyId = familyId ?? LastFamilyId,
        });
    }

    public CultivationProgress WithDissolved(string techniqueId)
    {
        var state = ToState();
        var learned = LearnedTechniques.Where(id => id != techniqueId).ToArray();
        var equipped = EquippedTechniques.Where(id => id != techniqueId).ToArray();
        var rolls = TechniqueRolls
            .Where(kv => kv.Key != techniqueId)
            .ToDictionary(kv => kv.Key, kv => (IReadOnlyDictionary<string, double>)new Dictionary<string, double>(kv.Value, StringComparer.Ordinal), StringComparer.Ordinal);
        var affixes = TechniqueAffixes
            .Where(kv => kv.Key != techniqueId)
            .ToDictionary(kv => kv.Key, kv => (IReadOnlyList<string>)kv.Value.ToArray(), StringComparer.Ordinal);
        var affixRolls = TechniqueAffixRolls
            .Where(kv => kv.Key != techniqueId)
            .ToDictionary(kv => kv.Key, kv =>
            {
                var copy = new Dictionary<string, IReadOnlyDictionary<string, double>>(StringComparer.Ordinal);
                foreach (var (affixId, values) in kv.Value)
                    copy[affixId] = new Dictionary<string, double>(values, StringComparer.Ordinal);
                return (IReadOnlyDictionary<string, IReadOnlyDictionary<string, double>>)copy;
            }, StringComparer.Ordinal);
        var dissolved = DissolvedTechniques.Contains(techniqueId)
            ? DissolvedTechniques.ToArray()
            : DissolvedTechniques.Append(techniqueId).ToArray();
        return new CultivationProgress(state with
        {
            LearnedTechniques = learned,
            DissolvedTechniques = dissolved,
            EquippedTechniques = equipped,
            TechniqueId = equipped.Length > 0 ? equipped[0] : null,
            TechniqueRolls = rolls,
            TechniqueAffixes = affixes,
            TechniqueAffixRolls = affixRolls,
        });
    }

    public CultivationProgress WithEquippedAdded(string techniqueId, string? familyId = null)
    {
        var list = EquippedTechniques.Contains(techniqueId)
            ? EquippedTechniques.ToArray()
            : EquippedTechniques.Append(techniqueId).ToArray();
        return new CultivationProgress(ToState() with
        {
            EquippedTechniques = list,
            TechniqueId = list.Length > 0 ? list[0] : null,
            LastFamilyId = familyId ?? LastFamilyId,
        });
    }

    public CultivationProgress WithEquippedRemoved(string techniqueId)
    {
        var list = EquippedTechniques.Where(id => id != techniqueId).ToArray();
        return new CultivationProgress(ToState() with
        {
            EquippedTechniques = list,
            TechniqueId = list.Length > 0 ? list[0] : null,
        });
    }

    public CultivationProgress WithLabourSpent(double amount)
    {
        return new CultivationProgress(ToState() with
        {
            Labour = Math.Max(0, Labour - Math.Max(0, amount)),
        });
    }

    public CultivationProgress WithBankLoss(double pct)
    {
        var keep = 1 - Math.Min(1, Math.Max(0, pct));
        var banked = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var (ch, value) in Banked) banked[ch] = value * keep;
        return new CultivationProgress(ToState() with { Banked = banked });
    }

    public CultivationProgress WithSwitchCost(double pct)
    {
        var keep = 1 - Math.Min(1, Math.Max(0, pct));
        return new CultivationProgress(ToState() with
        {
            Labour = Labour * keep,
            PolishLabour = 0,
        });
    }

    public double SegmentValue(string channel, StageDef stage)
    {
        if (!stage.Grant.TryGetValue(channel, out var band) || !stage.Perfect.TryGetValue(channel, out var perfect))
            return 0;
        if (Labour < stage.Labour)
        {
            var p = stage.Labour > 0 ? Labour / stage.Labour : 1;
            return band.Min + (band.Max - band.Min) * CultivationMath.Clamp01(p);
        }
        var q = stage.Labour > 0 ? CultivationMath.Clamp01(PolishLabour / stage.Labour) : 1;
        return band.Max + (perfect - band.Max) * q;
    }

    public double ChannelTotal(string channel, StageDef stage) =>
        Banked.GetValueOrDefault(channel) + SegmentValue(channel, stage);

    public IReadOnlyDictionary<string, double> ChannelTotals(StageDef stage)
    {
        var result = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var channel in stage.Grant.Keys) result[channel] = ChannelTotal(channel, stage);
        return result;
    }

    public double LabourProgress(StageDef stage) =>
        stage.Labour > 0 ? CultivationMath.Clamp01(Labour / stage.Labour) : 1;

    public double PolishProgress(StageDef stage)
    {
        if (Labour < stage.Labour) return 0;
        return stage.Labour > 0 ? CultivationMath.Clamp01(PolishLabour / stage.Labour) : 1;
    }

    public double StepAt(StageDef stage)
    {
        var p = LabourProgress(stage);
        return stage.FromStep + (stage.ToStep - stage.FromStep) * p;
    }

    public GainResult Gain(double amount, StageDef stage, double polishMultiplier = 1)
    {
        var polishMult = double.IsFinite(polishMultiplier) && polishMultiplier > 0 ? polishMultiplier : 1;
        var remaining = Math.Max(0, amount);
        var labour = Labour;
        var polish = PolishLabour;
        var toLabour = Math.Min(remaining, Math.Max(0, stage.Labour - labour));
        labour += toLabour;
        remaining -= toLabour;
        var toPolish = labour >= stage.Labour
            ? Math.Min(remaining * polishMult, Math.Max(0, stage.Labour - polish))
            : 0;
        polish += toPolish;
        remaining -= toPolish / polishMult;
        return new GainResult(
            new CultivationProgress(ToState() with { Labour = labour, PolishLabour = polish }),
            toLabour, toPolish, Math.Max(0, remaining));
    }

    public CultivationProgress LoseOnFailure(double failureLabourLossPct)
    {
        var keep = 1 - CultivationMath.Clamp01(failureLabourLossPct);
        return new CultivationProgress(ToState() with
        {
            Labour = Labour * keep,
            PolishLabour = 0,
        });
    }

    public CultivationProgress BankAndAdvance(
        string nextStageId,
        StageDef stage,
        double gradeMultiplier = 1,
        BreakthroughHistoryEntry? historyEntry = null,
        IReadOnlyDictionary<string, double>? channelMultipliers = null)
    {
        var banked = new Dictionary<string, double>(Banked, StringComparer.Ordinal);
        foreach (var channel in stage.Grant.Keys)
        {
            var channelMult = channelMultipliers is not null && channelMultipliers.TryGetValue(channel, out var m) ? m : 1;
            banked[channel] = banked.GetValueOrDefault(channel)
                + SegmentValue(channel, stage) * gradeMultiplier * channelMult;
        }
        var history = historyEntry is null
            ? History.Select(e => e with { }).ToArray()
            : History.Select(e => e with { }).Append(historyEntry with { }).ToArray();
        return new CultivationProgress(ToState() with
        {
            StageId = nextStageId,
            Labour = 0,
            PolishLabour = 0,
            Banked = banked,
            History = history,
            TechniqueId = EquippedTechniques.Count > 0 ? EquippedTechniques[0] : null,
        });
    }

    public sealed record GainResult(
        CultivationProgress Next, double AppliedLabour, double AppliedPolish, double Overflow);
}

/// <summary>Deterministic affinity/element rolls at adoption (blueprint exports from cultivation-progress.ts).</summary>
public static class CultivationRolls
{
    public static IReadOnlyDictionary<string, double> RollAffinities(
        string actorId, string trackId, IReadOnlyList<string> channelNames)
    {
        var result = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var channel in channelNames) result[channel] = 1;
        if (channelNames.Count == 0) return result;

        var h = CultivationMath.Fnv1a($"{actorId}|{trackId}");
        var dominantIdx = (int)(h % (uint)channelNames.Count);
        var weakIdx = (int)((h >> 8) % (uint)channelNames.Count);
        if (channelNames.Count > 1 && weakIdx == dominantIdx) weakIdx = (weakIdx + 1) % channelNames.Count;
        result[channelNames[dominantIdx]] = 1.25;
        if (channelNames.Count > 1) result[channelNames[weakIdx]] = 0.8;
        return result;
    }

    public static string RollElementAffinity(string actorId, string trackId)
    {
        var h = CultivationMath.Fnv1a($"{actorId}|{trackId}|element");
        return TechniqueValues.Elements[(int)(h % (uint)TechniqueValues.Elements.Count)];
    }
}
