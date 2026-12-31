namespace FusionRpg.Core.Cultivation;

/// <summary>Read-only view a gate evaluation needs (blueprint `GateView`).</summary>
public interface GateView
{
    double ChannelTotal(string trackId, string channel);
    double ChannelPrice(string channel);
    double TrackStep(string trackId);
    double TagValue(string tag);
}

public sealed record UnmetGate(CultivationGate Gate, double Actual);

/// <summary>Gate evaluation + view construction (blueprint `gates.ts`).</summary>
public static class CultivationGates
{
    public static IReadOnlyList<UnmetGate> EvaluateGates(
        IReadOnlyList<CultivationGate> gates, GateView view, string trackId)
    {
        var unmet = new List<UnmetGate>();
        foreach (var gate in gates)
        {
            double actual = gate switch
            {
                ChannelGate channel => view.ChannelTotal(trackId, channel.Channel),
                ChannelPowerGate power => view.ChannelTotal(trackId, power.Channel) * view.ChannelPrice(power.Channel),
                TrackStepGate step => view.TrackStep(step.TrackId),
                TagGate tag => view.TagValue(tag.Tag),
                _ => 0,
            };
            if (actual < GateAmount(gate)) unmet.Add(new UnmetGate(gate, actual));
        }
        return unmet;
    }

    static double GateAmount(CultivationGate gate) => gate switch
    {
        ChannelGate channel => channel.Amount,
        ChannelPowerGate power => power.Amount,
        TrackStepGate step => step.Amount,
        TagGate tag => tag.Amount,
        _ => 0,
    };

    public static GateView MakeGateView(
        CultivationProgressStore store, TrackRegistry registry, EnvironmentPort env, string actorId)
    {
        (CultivationProgress Progress, TrackDef Def, StageDef Stage)? Resolve(string trackId)
        {
            var progress = store.Get(actorId, trackId);
            var def = registry.GetTrack(trackId);
            if (progress is null || def is null) return null;
            var stage = registry.GetStage(trackId, progress.StageId);
            if (stage is null) return null;
            return (progress, def, stage);
        }

        return new DelegateGateView(
            (trackId, channel) =>
            {
                var resolved = Resolve(trackId);
                return resolved is null ? 0 : resolved.Value.Progress.ChannelTotal(channel, resolved.Value.Stage);
            },
            registry.PriceOf,
            trackId =>
            {
                var resolved = Resolve(trackId);
                return resolved is null ? 0 : resolved.Value.Progress.StepAt(resolved.Value.Stage);
            },
            tag => env.Tags(actorId).GetValueOrDefault(tag));
    }

    sealed class DelegateGateView : GateView
    {
        readonly Func<string, string, double> _channelTotal;
        readonly Func<string, double> _channelPrice;
        readonly Func<string, double> _trackStep;
        readonly Func<string, double> _tagValue;

        public DelegateGateView(
            Func<string, string, double> channelTotal,
            Func<string, double> channelPrice,
            Func<string, double> trackStep,
            Func<string, double> tagValue)
        {
            _channelTotal = channelTotal;
            _channelPrice = channelPrice;
            _trackStep = trackStep;
            _tagValue = tagValue;
        }

        public double ChannelTotal(string trackId, string channel) => _channelTotal(trackId, channel);
        public double ChannelPrice(string channel) => _channelPrice(channel);
        public double TrackStep(string trackId) => _trackStep(trackId);
        public double TagValue(string tag) => _tagValue(tag);
    }
}
