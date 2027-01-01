using System.Collections.Concurrent;
using FusionRpg.Core.Battle;
using FusionRpg.Core.Battle.Legion;
using FusionRpg.Data.Seed;

namespace FusionRpg.Server;

/// <summary>
/// Legion vertical-slice surface (fantasy pack): list a pack's legion units and run a
/// headless auto-battle over HTTP. The endpoint owns IO only (find pack, read its
/// legion corpus); legality is `LegionUnitCatalog`, the battle is
/// `BattleEngine.LegionBattle` — no rule lives here.
/// </summary>
public static class LegionBattleEndpoints
{
    public sealed record StackRequest(string UnitId, long Count);
    public sealed record PlacementRequest(string Side, int StackIndex, HexRequest Head);

    public sealed record BattleRequest(
        IReadOnlyList<StackRequest>? Squad,
        IReadOnlyList<StackRequest>? Wave,
        ulong? Seed,
        string? Pack,
        IReadOnlyList<PlacementRequest>? Placements = null);

    public sealed record HexRequest(int Col, int Row);

    public sealed record StepRequest(string? ActionId, HexRequest? Destination = null, string? TargetKey = null);

    // Live sessions (HUD Group A): one sequential conversation each — the per-session
    // lock is what keeps Step calls total-ordered, which determinism depends on.
    static readonly ConcurrentDictionary<string, (BattleEngine.LegionBattle.Session Session, object Gate, LegionUnitCatalog Catalog, Random AiRng)> Sessions = new();

    static object StateJson(string sessionId, BattleEngine.LegionSessionState s) => new
    {
        SessionId = sessionId, s.Round, s.ActiveKey, s.QueueKeys, s.VictorSide, s.IsFinished, s.Log,
        s.AiStepsThisCall,
        Actors = s.Actors.Select(a => new
        {
            a.Key, a.Side, a.UnitId, a.UnitsRemaining, a.HpRemaining, a.Survived,
            Footprint = a.Footprint.Select(h => new { col = h.Col, row = h.Row }).ToArray(),
        }),
    };

    /// <summary>Playback queue payload (T1.5): each drained outcome carries its own
    /// post-step snapshot so the client animates every activation — including the
    /// wave's — instead of teleporting between endpoints.</summary>
    sealed record OutcomesPayload(object[] Outcomes);

    static OutcomesPayload OutcomesJson(BattleEngine.LegionBattle.Session session) => new(
        session.DrainOutcomes().Select(o => new
        {
            o.AttackerKey,
            o.TargetKey,
            o.SignedDelta,
            o.Retaliated,
            Movement = o.Movement is null ? null : new
            {
                o.Movement.ActorKey,
                o.Movement.Delivery,
                o.Movement.Distance,
                Path = o.Movement.PathHeads.Select(h => new { col = h.Col, row = h.Row }).ToArray(),
                Landing = o.Movement.LandingFootprint.Select(h => new { col = h.Col, row = h.Row }).ToArray(),
            },
            State = StateJson("", o.State),
        }).ToArray());

    // T1.5 dumb wave AI (DEC-5): server-driven interim policy. Weights/tuning live here as a
    // small named table (pack-tunable later); choice is weighted-random over the legal intent
    // surface with kill-biased target scoring, RNG seeded per session for determinism.
    static readonly Dictionary<string, double> AiActionWeights = new(StringComparer.Ordinal)
    {
        ["attack"] = 70.0,
        ["move"] = 20.0,
        ["wait"] = 5.0,
        ["defend"] = 5.0,
    };

    static int RunWaveAi(BattleEngine.LegionBattle.Session session, LegionUnitCatalog catalog, Random rng)
    {
        var guard = 0;
        var steps = 0;
        while (session.ActiveSide() == "wave" && guard++ < 64)
        {
            var snap = session.Snapshot();
            var active = snap.Actors.First(a => a.Key == snap.ActiveKey);
            var unit = catalog[active.UnitId];
            var legal = session.LegalForActive();

            double KillScore(BattleEngine.LegionLegalTarget t) =>
                t.KillsMax > 0 ? 1000.0 + t.KillsMax : t.DamageMax;

            string actionId;
            HexCoord? dest = null;
            string? targetKey = null;
            if (legal.Targets.Count > 0 && rng.NextDouble() < AiActionWeights["attack"] / 100.0)
            {
                var pool = legal.Targets
                    .Select(t => (t, w: 1.0 + Math.Max(0.0, KillScore(t)) / 50.0))
                    .ToArray();
                var total = pool.Sum(p => p.w);
                var roll = rng.NextDouble() * total;
                var chosen = pool[^1].t;
                foreach (var (t, w) in pool)
                {
                    if ((roll -= w) <= 0) { chosen = t; break; }
                }
                actionId = unit.BasicAttackId;
                targetKey = chosen.TargetKey;
            }
            else if (legal.Moves.Count > 0 && rng.NextDouble() < 0.8)
            {
                actionId = unit.Actions.First(a => catalog.Action(a).Command == "move");
                dest = legal.Moves[rng.Next(legal.Moves.Count)].Head;
            }
            else if (rng.NextDouble() < 0.5)
            {
                actionId = unit.Actions.First(a => catalog.Action(a).Command == "wait");
            }
            else
            {
                actionId = unit.Actions.First(a => catalog.Action(a).Command == "defend");
            }
            session.Step(actionId, dest, targetKey);
            steps++;
        }
        return steps;
    }

    const string LegionCorpus = "data/seed/legion";

    // No pack named means the legion content of every loaded pack; a named one must be loaded.
    static (LegionUnitCatalog? Catalog, string? Error) LoadCatalog(ContentPackSelection packs, string? requestedPack)
    {
        var named = string.IsNullOrWhiteSpace(requestedPack) ? null : packs.Packs.FirstOrDefault(p => p.Id == requestedPack);
        if (named is null && !string.IsNullOrWhiteSpace(requestedPack))
            return (null, $"pack '{requestedPack}' is not loaded ({packs.Label})");
        var packId = named?.Id ?? packs.Label;
        if (!(named?.Declares(LegionCorpus) ?? packs.Declares(LegionCorpus)))
            return (null, $"pack '{packId}' declares no {LegionCorpus}");
        var packRoot = named?.Root ?? packs.Root;
        var legion = Path.Combine(packRoot, "data", "seed", "legion");
        try
        {
            var catalog = LegionUnitCatalog.LoadText(
                File.ReadAllText(Path.Combine(legion, "units.v1.json")),
                File.ReadAllText(Path.Combine(legion, "actions.v1.json")),
                File.ReadAllText(Path.Combine(legion, "_registry", "ability-vocab.v1.json")),
                File.ReadAllText(Path.Combine(legion, "_tuning", "tier-bands.v1.json")));
            return (catalog, null);
        }
        catch (Exception ex) when (ex is IOException or LegionCatalogException or System.Text.Json.JsonException)
        {
            return (null, $"pack '{packId}' legion corpus rejected: {ex.Message}");
        }
    }

    public static void MapLegionBattle(this WebApplication app, ContentPackSelection packs)
    {
        // Pack battlefield declaration (terrain + streamed background raw path).
        // The pack manifest owns it; this surface only reads it back.
        app.MapGet("/api/legion/battlefield", (string? pack) =>
        {
            try
            {
                // One battle has one field: the named pack's, else the first loaded pack that declares one.
                foreach (var loaded in packs.Packs.Where(p => string.IsNullOrWhiteSpace(pack) || p.Id == pack))
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(
                        File.ReadAllText(Path.Combine(loaded.Root, "pack.json")));
                    if (!doc.RootElement.TryGetProperty("battlefield", out var bf)) continue;
                    return Results.Ok(new
                    {
                        Terrain = bf.TryGetProperty("terrain", out var t) ? t.GetString() : null,
                        Background = bf.TryGetProperty("background", out var b) ? b.GetString() : null,
                    });
                }
                return Results.NotFound(new { error = $"no battlefield is declared by '{(string.IsNullOrWhiteSpace(pack) ? packs.Label : pack)}'" });
            }
            catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapGet("/api/legion/units", (string? pack) =>
        {
            var (catalog, error) = LoadCatalog(packs, pack);
            if (catalog is null) return Results.BadRequest(new { error });
            return Results.Ok(catalog.Units.Select(u => new
            {
                u.Id, u.Name, u.Tier, u.Role, u.Size, u.Flying, u.RetaliationCount, u.ArtCreature,
                u.Band.Hp, u.Band.Attack, u.Band.Defense, u.Band.DamageMin, u.Band.DamageMax,
                u.Band.Speed, u.Band.Shots,
                Abilities = u.Abilities.Select(a => a.Id).ToArray(),
                Actions = u.Actions.Select(id =>
                {
                    var def = catalog.Action(id);
                    var range = u.EffectiveRange(def);
                    return new
                    {
                        def.Id,
                        def.Name,
                        def.Command,
                        Range = new { range.Normal, range.Max, range.PenaltyPerIncrement },
                    };
                }).ToArray(),
                Range = u.Range is null ? null : new
                {
                    u.Range.Normal,
                    u.Range.Max,
                    u.Range.PenaltyPerIncrement,
                },
            }));
        });

        app.MapPost("/api/legion/battle", (BattleRequest req) =>
        {
            if (req.Squad is null || req.Wave is null)
                return Results.BadRequest(new { error = "squad and wave are required" });
            var (catalog, error) = LoadCatalog(packs, req.Pack);
            if (catalog is null) return Results.BadRequest(new { error });
            try
            {
                var result = BattleEngine.LegionBattle.Play(
                    catalog,
                    req.Squad.Select(s => new BattleEngine.LegionStackChoice(s.UnitId, s.Count)).ToArray(),
                    req.Wave.Select(s => new BattleEngine.LegionStackChoice(s.UnitId, s.Count)).ToArray(),
                    req.Seed ?? 42);
                return Results.Ok(new
                {
                    result.VictorSide, result.Rounds, result.Log,
                    Actors = result.Actors.Select(a => new
                    {
                        a.Key, a.Side, a.UnitId, a.UnitsRemaining, a.HpRemaining, a.Survived,
                        Footprint = a.Footprint.Select(h => new { col = h.Col, row = h.Row }).ToArray(),
                    }),
                });
            }
            catch (Exception ex) when (ex is ArgumentException or LegionCatalogException)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapPost("/api/legion/sessions", (BattleRequest req) =>
        {
            if (req.Squad is null || req.Wave is null)
                return Results.BadRequest(new { error = "squad and wave are required" });
            var (catalog, error) = LoadCatalog(packs, req.Pack);
            if (catalog is null) return Results.BadRequest(new { error });
            try
            {
                var session = new BattleEngine.LegionBattle.Session(
                    catalog,
                    req.Squad.Select(s => new BattleEngine.LegionStackChoice(s.UnitId, s.Count)).ToArray(),
                    req.Wave.Select(s => new BattleEngine.LegionStackChoice(s.UnitId, s.Count)).ToArray(),
                    req.Seed ?? 42,
                    placements: req.Placements?.Select(pl => new BattleEngine.LegionPlacement(
                        pl.Side, pl.StackIndex, HexCoord.FromOffset(pl.Head.Col, pl.Head.Row))).ToArray());
                var id = Guid.NewGuid().ToString("N");
                Sessions[id] = (session, new object(), catalog, new Random((int)(req.Seed ?? 42)));
                lock (Sessions[id].Gate)
                {
                    session.NoteAiSteps(RunWaveAi(session, catalog, Sessions[id].AiRng));
                    var outcomes = OutcomesJson(session);
                    return Results.Ok(new { State = StateJson(id, session.Snapshot()), outcomes.Outcomes });
                }
            }
            catch (Exception ex) when (ex is ArgumentException or LegionCatalogException)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapGet("/api/legion/sessions/{id}/legal", (string id) =>
        {
            if (!Sessions.TryGetValue(id, out var entry))
                return Results.NotFound(new { error = $"unknown legion session '{id}'" });
            lock (entry.Gate)
            {
                if (entry.Session.ActiveSide() == "wave")
                    return Results.BadRequest(new { error = "not the player's activation (wave is AI-driven)" });
                var legal = entry.Session.LegalForActive();
                return Results.Ok(new
                {
                    legal.ActiveKey,
                    Moves = legal.Moves.Select(m => new { col = m.Head.Col, row = m.Head.Row, cost = m.Cost }).ToArray(),
                    Targets = legal.Targets.Select(t => new
                    {
                        t.TargetKey, t.Delivery, t.Retaliation, t.TargetUnits, t.TargetHp,
                        t.DamageMin, t.DamageMax, t.KillsMin, t.KillsMax,
                        t.RetaliationDamageMin, t.RetaliationDamageMax,
                        t.HitChanceMilli, t.RangeBand, t.ShotsLeft,
                    }).ToArray(),
                    Threats = (legal.Threats ?? Array.Empty<BattleEngine.LegionThreatView>()).Select(th => new
                    {
                        th.EnemyKey,
                        Heads = th.ThreatHeads.Select(h => new { col = h.Col, row = h.Row }).ToArray(),
                    }).ToArray(),
                });
            }
        });

        app.MapGet("/api/legion/sessions/{id}", (string id) =>
        {
            if (!Sessions.TryGetValue(id, out var entry))
                return Results.NotFound(new { error = $"unknown legion session '{id}'" });
            lock (entry.Gate) return Results.Ok(StateJson(id, entry.Session.Snapshot()));
        });

        app.MapPost("/api/legion/sessions/{id}/step", (string id, StepRequest req) =>
        {
            if (!Sessions.TryGetValue(id, out var entry))
                return Results.NotFound(new { error = $"unknown legion session '{id}'" });
            // Data-driven: the id resolves through the pack catalog inside the
            // session (and must be declared by the active unit) — no action
            // vocabulary is hardcoded at this surface.
            lock (entry.Gate)
            {
                try
                {
                    if (entry.Session.ActiveSide() == "wave")
                        return Results.BadRequest(new { error = "wave is AI-driven; the client never steps for it" });
                    var dest = req.Destination is null
                        ? (HexCoord?)null
                        : HexCoord.FromOffset(req.Destination.Col, req.Destination.Row);
                    entry.Session.Step(req.ActionId, dest, req.TargetKey);
                    entry.Session.NoteAiSteps(RunWaveAi(entry.Session, entry.Catalog, entry.AiRng));
                }
                catch (Exception ex) when (ex is ArgumentException or LegionCatalogException)
                { return Results.BadRequest(new { error = ex.Message }); }
                var outcomes = OutcomesJson(entry.Session);
                return Results.Ok(new { State = StateJson(id, entry.Session.Snapshot()), outcomes.Outcomes });
            }
        });
    }
}
