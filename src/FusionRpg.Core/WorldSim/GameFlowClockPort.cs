using FusionRpg.Contracts;
using FusionRpg.Core.GameFlow;

namespace FusionRpg.Core.WorldSim;

/// <summary>
/// Read-only campaign clock adapter over game-flow state, ported from
/// blueprint `world-sim-engine/src/clock.ts` with the D1(a) turn view: the
/// value returned is the campaign's whole-turn clock (never wall time, never
/// minutes). Refusal codes mirror the blueprint names.
/// </summary>
public sealed class GameFlowClockPort : SimulationClockPort
{
    readonly Func<string, Task<GameFlowState?>> _readCampaign;

    public GameFlowClockPort(Func<string, Task<GameFlowState?>> readCampaign)
    {
        _readCampaign = readCampaign ?? throw new ArgumentNullException(nameof(readCampaign));
    }

    public GameFlowClockPort(Func<string, GameFlowState?> readCampaign)
        : this(id => Task.FromResult(readCampaign(id)))
    {
    }

    public async Task<ReadResult<SimulationClockView>> ReadClockAsync(string campaignId)
    {
        if (string.IsNullOrWhiteSpace(campaignId))
            return ReadResult<SimulationClockView>.Refused(new Refusal(
                "invalid_request", "campaignId must be a non-empty string"));

        GameFlowState? state;
        try
        {
            state = await _readCampaign(campaignId);
        }
        catch (Exception ex)
        {
            return ReadResult<SimulationClockView>.Refused(new Refusal(
                "clock_read_failed",
                $"Reading Game-Flow campaign \"{campaignId}\" failed: {ex.Message}",
                new Dictionary<string, System.Text.Json.Nodes.JsonNode?> { ["campaignId"] = System.Text.Json.Nodes.JsonValue.Create(campaignId) }));
        }

        if (state is null || !state.Campaigns.TryGetValue(campaignId, out var campaign))
        {
            return ReadResult<SimulationClockView>.Refused(new Refusal(
                "campaign_not_found",
                $"Campaign \"{campaignId}\" was not found in Game-Flow",
                new Dictionary<string, System.Text.Json.Nodes.JsonNode?> { ["campaignId"] = System.Text.Json.Nodes.JsonValue.Create(campaignId) }));
        }

        var turn = campaign.ClockTurn ?? 0;
        if (turn < 0)
        {
            return ReadResult<SimulationClockView>.Refused(new Refusal(
                "invalid_clock",
                $"Campaign \"{campaignId}\" clock.turn must be an integer >= 0",
                new Dictionary<string, System.Text.Json.Nodes.JsonNode?> { ["campaignId"] = System.Text.Json.Nodes.JsonValue.Create(campaignId) }));
        }
        return ReadResult<SimulationClockView>.Success(new SimulationClockView(campaignId, turn));
    }
}
