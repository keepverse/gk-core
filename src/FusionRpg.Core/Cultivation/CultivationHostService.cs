using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.Content;
using FusionRpg.Core.WorldSim;

namespace FusionRpg.Core.Cultivation;

/// <summary>
/// Host-facing cultivation service (blueprint `host/cultivation-host-service.ts`):
/// owns the pure <see cref="CultivationEngine"/> plus per-zone qi stock and
/// registered qi sites, adapting onto the existing W3/W5 owners
/// (<see cref="QiZoneProvider"/>, <see cref="QiSiteProvider"/>,
/// <see cref="QiDensity"/>, <see cref="MapTimeScales"/>, <see cref="QiSites"/>).
/// The host keeps its per-instance local-minute clock for blueprint parity;
/// zone week boundaries map onto the W3 provider's turn-week rule by grouping
/// zones per local day scale (day = turn); site expiry uses the host minute as
/// its turn index. Callers supply a prose description or preset id — never
/// numbers for density. One round = one absorb activity.
/// </summary>
public sealed class CultivationHostService
{
    sealed class HostRng : DeterministicRandomPort
    {
        public static readonly HostRng Instance = new();
        public double Roll01(string @namespace, string key) => 0;
    }

    const string ZoneProviderId = QiZoneProvider.ProviderId;
    const string SiteProviderId = QiSiteProvider.ProviderId;

    readonly CultivationEngine _engine;
    readonly QiZoneProvider _zoneProvider = new();
    readonly QiSiteProvider _siteProvider = new();
    QiSiteState _siteState = QiSiteState.Empty();
    QiZoneState _zoneState = QiZoneState.Empty();
    readonly Dictionary<string, QiPresetId> _zonePresets = new(StringComparer.Ordinal);
    readonly Dictionary<string, MapTimeScale> _zoneScales = new(StringComparer.Ordinal);
    readonly Dictionary<string, double> _birthByActor = new(StringComparer.Ordinal);
    readonly Dictionary<string, int> _highestRealmByActor = new(StringComparer.Ordinal);
    readonly ICultivationProfilePersistence? _persistence;
    readonly HashSet<string> _loadedActors = new(StringComparer.Ordinal);
    double _clockMinute;

    public CultivationHostService(CultivationHostOptions? options = null)
    {
        options ??= new CultivationHostOptions();
        _persistence = options.Persistence;
        _engine = new CultivationEngine(new CultivationEngineOptions(
            Dice: options.Dice,
            Environment: options.Environment,
            Resources: options.Resources,
            PowerK: options.PowerK ?? CultivationEngine.DefaultPowerK));
        var registered = _engine.RegisterTrack(CultivationQiPack.QiTrack());
        if (!registered.Ok) throw new InvalidOperationException($"qi track registration failed: {registered.Refusal!.Code}");
        var techniques = _engine.RegisterTechniques(CultivationTechniquePack.Techniques());
        if (!techniques.Ok) throw new InvalidOperationException($"qi technique registration failed: {techniques.Refusal!.Code}");
        var families = _engine.RegisterTechniqueFamilies(CultivationTechniquePack.Families());
        if (!families.Ok) throw new InvalidOperationException($"qi technique families registration failed: {families.Refusal!.Code}");
        var affixes = _engine.RegisterTechniqueAffixes(CultivationTechniquePack.Affixes());
        if (!affixes.Ok) throw new InvalidOperationException($"qi technique affixes registration failed: {affixes.Refusal!.Code}");
    }

    public CultivationEngine Engine => _engine;

    static readonly string TrackId = CultivationQiPack.QiTrack().Id;

    public IReadOnlyList<QiSiteInstance> RegisteredSites() => _siteState.Sites.Values.ToArray();

    // --------------------------------------------------------------- helpers

    void EnsureLoaded(string actorId)
    {
        if (_persistence is null || !_loadedActors.Add(actorId)) return;
        var stored = _persistence.Load(actorId);
        if (stored is not null) _engine.ImportProfile(actorId, stored);
    }

    void Persist(string actorId)
    {
        if (_persistence is null) return;
        _persistence.Save(actorId, _engine.Snapshot(actorId));
    }

    double EnsureBirth(string actorId)
    {
        if (_birthByActor.TryGetValue(actorId, out var birth)) return birth;
        _birthByActor[actorId] = _clockMinute;
        return _clockMinute;
    }

    int HighestRealmOrder(string actorId)
    {
        var best = _highestRealmByActor.GetValueOrDefault(actorId);
        var snapshot = _engine.Snapshot(actorId);
        foreach (var (trackId, state) in snapshot.Tracks)
        {
            var def = _engine.Registry.GetTrack(trackId);
            if (def is null) continue;
            var stage = def.Stages.FirstOrDefault(s => s.Id == state.StageId);
            if (stage is null) continue;
            var realm = def.Realms.FirstOrDefault(r => r.Id == stage.RealmId);
            if (realm is not null && realm.Order > best) best = realm.Order;
        }
        _highestRealmByActor[actorId] = best;
        return best;
    }

    Refusal? DeceasedRefusal(string actorId)
    {
        var birth = EnsureBirth(actorId);
        var budget = CultivationLifespan.LifespanBudgetMinutes(HighestRealmOrder(actorId));
        if (_clockMinute - birth >= budget)
        {
            var ageYears = Math.Floor((_clockMinute - birth) / CultivationLifespan.LifespanYearMinutes);
            return new Refusal("actor_deceased", $"ageYears:{ageYears}");
        }
        return null;
    }

    static QiPresetId ParsePreset(string presetId) => presetId switch
    {
        "barren" => QiPresetId.Barren,
        "thin" => QiPresetId.Thin,
        "ordinary" => QiPresetId.Ordinary,
        "rich" => QiPresetId.Rich,
        "blessed" => QiPresetId.Blessed,
        _ => QiPresetId.Ordinary,
    };

    static string PresetWireName(QiPresetId presetId) => presetId switch
    {
        QiPresetId.Barren => "barren",
        QiPresetId.Thin => "thin",
        QiPresetId.Ordinary => "ordinary",
        QiPresetId.Rich => "rich",
        _ => "blessed",
    };

    static int WeekIndex(double minute, int minutesPerDay) =>
        (int)Math.Floor(minute / (7.0 * minutesPerDay));

    /// <summary>
    /// Compose effective standing facts: caller-supplied tile facts merged with
    /// registered sites matching the hero tile (world-forge resolver, ADR-0042).
    /// No standing → no standing; no hero tile → facts pass through unchanged.
    /// </summary>
    StandingContext? ResolveStanding(StandingContext? standing)
    {
        if (standing is null) return null;
        var sites = _siteState.Sites.Values.ToArray();
        HeroTileLike? hero = standing.HeroTile is null
            ? null
            : new HeroTileLike(
                standing.HeroTile.X,
                standing.HeroTile.ZoneId,
                standing.HeroTile.Y,
                standing.HeroTile.Z,
                standing.HeroTile.Level);
        var resolved = QiSites.ResolveStandingEnvironment(
            standing.TerrainTags,
            standing.FieldBand,
            sites,
            hero,
            (int)Math.Floor(_clockMinute));
        var siteTags = new Dictionary<string, double>(StringComparer.Ordinal);
        if (standing.SiteTags is not null)
            foreach (var (key, value) in standing.SiteTags) siteTags[key] = value;
        foreach (var (key, value) in resolved.SiteTags) siteTags[key] = value;
        return new StandingContext(resolved.TerrainTags, resolved.FieldBand, siteTags, standing.HeroTile);
    }

    // ------------------------------------------------------------ qi sites

    public ReadResult<CultivationQiSite> RegisterQiSite(CultivationQiSite instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (string.IsNullOrWhiteSpace(instance.Id))
            return ReadResult<CultivationQiSite>.Refused(new Refusal("site_unnamed", "site_unnamed"));
        if (QiSites.KindById(instance.KindId) is null)
            return ReadResult<CultivationQiSite>.Refused(new Refusal("unknown_site_kind", instance.KindId));
        foreach (var (key, value) in new (string, double?)[]
        {
            ("x", instance.X), ("y", instance.Y), ("z", instance.Z),
            ("level", instance.Level), ("radius", instance.Radius),
            ("expiresAtMinute", instance.ExpiresAtMinute),
        })
        {
            if (value is not null && !(double.IsFinite(value.Value) && value.Value >= 0))
                return ReadResult<CultivationQiSite>.Refused(new Refusal("site_bad_coordinate", $"{instance.Id}:{key}"));
        }
        var stored = new QiSiteInstance(
            instance.Id,
            instance.KindId,
            instance.ZoneId,
            instance.X,
            instance.Y,
            instance.Z,
            instance.Level,
            instance.Radius,
            instance.ExpiresAtMinute is null ? null : (int)Math.Floor(instance.ExpiresAtMinute.Value));
        _siteState = QiSiteProvider.RegisterQiSite(_siteState, stored);
        return ReadResult<CultivationQiSite>.Success(instance);
    }

    // -------------------------------------------------------------- lifespan

    public LifespanView? LifespanView(string actorId)
    {
        EnsureLoaded(actorId);
        if (_engine.Progress(actorId, TrackId) is null) return null;
        var birth = EnsureBirth(actorId);
        var highestRealmOrder = HighestRealmOrder(actorId);
        var budget = CultivationLifespan.LifespanBudgetMinutes(highestRealmOrder);
        var age = Math.Max(0, _clockMinute - birth);
        return new LifespanView(
            age / CultivationLifespan.LifespanYearMinutes,
            budget / CultivationLifespan.LifespanYearMinutes,
            Math.Max(0, budget - age) / CultivationLifespan.LifespanYearMinutes,
            highestRealmOrder,
            age >= budget);
    }

    // ------------------------------------------------------------- tile/absorb

    public HostResult<TileInfo> TileInfo(TileInput? input = null)
    {
        input ??= new TileInput();
        var zoneId = !string.IsNullOrWhiteSpace(input.ZoneId) ? input.ZoneId! : "default";
        string presetId;
        string labelKey;
        if (!string.IsNullOrEmpty(input.PresetId))
        {
            var preset = QiDensity.QiPresetById(input.PresetId!);
            if (!preset.Ok) return HostResult<TileInfo>.Refuse(preset.Refusal!.Code, input.PresetId);
            presetId = preset.Value!.Id;
            labelKey = preset.Value.LabelKey;
        }
        else
        {
            var preset = QiDensity.ResolveQiDensityPreset(input.Description ?? "");
            if (!preset.Ok) return HostResult<TileInfo>.Refuse(preset.Refusal!.Code);
            presetId = preset.Value!.Id;
            labelKey = preset.Value.LabelKey;
        }

        var level = QiDensity.TileQiLevelFor(presetId, input.TerrainTags ?? Array.Empty<string>());
        if (!level.Ok) return HostResult<TileInfo>.Refuse(level.Refusal!.Code, presetId);

        var scale = _zoneScales.GetValueOrDefault(zoneId) ?? MapTimeScales.Standard;
        if (input.MinutesPerDay is not null)
        {
            var made = MapTimeScales.MakeMapTimeScale(input.MinutesPerDay.Value);
            if (!made.Ok) return HostResult<TileInfo>.Refuse(made.Refusal!.Code,
                input.MinutesPerDay.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
            scale = made.Value!;
            _zoneScales[zoneId] = scale;
        }
        _zonePresets[zoneId] = ParsePreset(presetId);
        var capacity = QiZoneProvider.Presets[ParsePreset(presetId)].Capacity;
        if (!_zoneState.Zones.ContainsKey(zoneId))
        {
            _zoneState = QiZoneProvider.ApplyQiAbsorption(
                _zoneState, zoneId, 0, ParsePreset(presetId), WeekIndex(_clockMinute, scale.MinutesPerDay)).State;
        }
        var stock = _zoneState.Zones[zoneId].Stock;
        if (input.FieldBand is not null)
        {
            var effective = QiAvailability.EffectiveQiBand(input.FieldBand, stock, capacity);
            var yieldMultiplier = QiAvailability.BandYield(effective);
            return HostResult<TileInfo>.Success(new TileInfo(
                zoneId,
                presetId,
                $"qi.density.{effective}",
                effective,
                yieldMultiplier,
                stock,
                capacity,
                yieldMultiplier > 0 ? QiZoneProvider.RoundsUntilEmpty(stock, yieldMultiplier) : 0,
                scale.MinutesPerDay,
                MapTimeScales.MinutesPerRound(scale)));
        }
        return HostResult<TileInfo>.Success(new TileInfo(
            zoneId,
            presetId,
            labelKey,
            level.Value!.Level,
            level.Value.YieldMultiplier,
            stock,
            capacity,
            QiZoneProvider.RoundsUntilEmpty(stock, level.Value.YieldMultiplier),
            scale.MinutesPerDay,
            MapTimeScales.MinutesPerRound(scale)));
    }

    public HostResult<AbsorbOutcome> Absorb(string actorId, int rounds, TileInput? input = null)
    {
        EnsureLoaded(actorId);
        if (DeceasedRefusal(actorId) is { } deceased)
            return HostResult<AbsorbOutcome>.Refuse(deceased.Code, deceased.Message);
        if (rounds <= 0)
            return HostResult<AbsorbOutcome>.Refuse("bad_rounds", rounds.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (_engine.Progress(actorId, TrackId) is null)
            return HostResult<AbsorbOutcome>.Refuse("track_not_adopted", TrackId);
        var tile = TileInfo(input);
        if (!tile.Ok) return HostResult<AbsorbOutcome>.Refuse(tile.RefusalCode!, tile.Detail);
        if (rounds > tile.Value!.RoundsAvailable)
            return HostResult<AbsorbOutcome>.Refuse("qi_insufficient", tile.Value.ZoneId, tile.Value.RoundsAvailable);
        var fx = _engine.EquippedTechniqueEffects(actorId, TrackId);
        var outcomes = new List<ActivityOutcome>();
        for (var i = 0; i < rounds; i++)
        {
            var res = _engine.PerformActivity(
                actorId, TrackId, "cultivation_activity.qi.absorb_qi",
                tile.Value.YieldMultiplier * fx.YieldMultiplier, fx.PolishMultiplier);
            if (!res.Ok) return HostResult<AbsorbOutcome>.Refuse(res.Refusal!.Code, res.Refusal.Message);
            outcomes.Add(res.Value!);
        }
        var debited = QiZoneProvider.ApplyQiAbsorption(
            _zoneState,
            tile.Value.ZoneId,
            rounds * tile.Value.YieldMultiplier * fx.StockMultiplier,
            ParsePreset(tile.Value.PresetId),
            WeekIndex(_clockMinute, tile.Value.MinutesPerDay));
        _zoneState = debited.State;
        var stockAfter = _zoneState.Zones[tile.Value.ZoneId].Stock;
        var tileAfter = tile.Value with
        {
            Stock = stockAfter,
            RoundsAvailable = QiZoneProvider.RoundsUntilEmpty(stockAfter, tile.Value.YieldMultiplier),
        };
        var timeCostMinutes = rounds * tile.Value.MinutesPerRound;
        var outcome = new AbsorbOutcome(
            tileAfter, rounds, timeCostMinutes, outcomes, stockAfter, _engine.Progress(actorId, TrackId)!);
        // Time is the shared price (ADR-0037): absorb advances the host clock so
        // zone refill happens as in-fiction time passes.
        AdvanceClockTo((int)CultivationMath.JsRound(_clockMinute + timeCostMinutes));
        Persist(actorId);
        return HostResult<AbsorbOutcome>.Success(outcome);
    }

    // ------------------------------------------------------------ commands

    public ReadResult<CultivationProgress> Adopt(string actorId)
    {
        EnsureLoaded(actorId);
        var adopted = _engine.Adopt(actorId, TrackId);
        if (adopted.Ok)
        {
            EnsureBirth(actorId);
            Persist(actorId);
        }
        return adopted;
    }

    public ReadResult<BreakthroughOutcome> Breakthrough(string actorId)
    {
        EnsureLoaded(actorId);
        if (DeceasedRefusal(actorId) is { } deceased)
            return ReadResult<BreakthroughOutcome>.Refused(deceased);
        var view = TrackView(actorId);
        var nextCrossing = view?.NextStage;
        var seclusion = 0.0;
        if (view is not null && nextCrossing?.Crossing == "major")
        {
            var enteredOrder = view.RealmOrder + 1;
            seclusion = CultivationLifespan.SeclusionMinutes(enteredOrder);
            var birth = EnsureBirth(actorId);
            var budget = CultivationLifespan.LifespanBudgetMinutes(HighestRealmOrder(actorId));
            if (_clockMinute + seclusion - birth >= budget)
                return ReadResult<BreakthroughOutcome>.Refused(new Refusal("lifespan_insufficient", "lifespan_insufficient"));
        }
        var attempted = _engine.AttemptBreakthrough(actorId, TrackId);
        if (attempted.Ok && seclusion > 0)
        {
            AdvanceClockTo((int)CultivationMath.JsRound(_clockMinute + seclusion));
            HighestRealmOrder(actorId);
        }
        if (attempted.Ok) Persist(actorId);
        return attempted;
    }

    static ReadResult<CultivationProgress> Refused(Refusal refusal) =>
        ReadResult<CultivationProgress>.Refused(refusal);

    public ReadResult<CultivationProgress> LearnTechnique(string actorId, string techniqueId, StandingContext? standing = null)
    {
        EnsureLoaded(actorId);
        if (DeceasedRefusal(actorId) is { } deceased) return Refused(deceased);
        var learned = _engine.LearnTechnique(actorId, TrackId, techniqueId, ResolveStanding(standing));
        if (learned.Ok) Persist(actorId);
        return learned;
    }

    public ReadResult<CultivationProgress> EquipTechnique(string actorId, string techniqueId)
    {
        EnsureLoaded(actorId);
        if (DeceasedRefusal(actorId) is { } deceased) return Refused(deceased);
        var equipped = _engine.EquipTechnique(actorId, TrackId, techniqueId);
        if (equipped.Ok) Persist(actorId);
        return equipped;
    }

    public ReadResult<CultivationProgress> UnequipTechnique(string actorId, string techniqueId)
    {
        EnsureLoaded(actorId);
        if (DeceasedRefusal(actorId) is { } deceased) return Refused(deceased);
        var unequipped = _engine.UnequipTechnique(actorId, TrackId, techniqueId);
        if (unequipped.Ok) Persist(actorId);
        return unequipped;
    }

    /// <summary>Tán công: permanently erase a learned technique; it can never be learned again.</summary>
    public ReadResult<CultivationProgress> DissolveTechnique(string actorId, string techniqueId)
    {
        EnsureLoaded(actorId);
        if (DeceasedRefusal(actorId) is { } deceased) return Refused(deceased);
        var dissolved = _engine.DissolveTechnique(actorId, TrackId, techniqueId);
        if (dissolved.Ok) Persist(actorId);
        return dissolved;
    }

    public ReadResult<CultivationProgress> ClaimTechniqueDrop(
        string actorId, string seedText, double sourceQuality = 0, StandingContext? standing = null)
    {
        EnsureLoaded(actorId);
        if (DeceasedRefusal(actorId) is { } deceased) return Refused(deceased);
        var claimed = _engine.ClaimTechniqueDrop(actorId, TrackId, seedText, sourceQuality, ResolveStanding(standing));
        if (claimed.Ok) Persist(actorId);
        return claimed;
    }

    /// <summary>Resolve manual/item metadata from the technique catalog (shared by inventory/trade).</summary>
    public CultivationTechniqueInfo? TechniqueInfo(string techniqueId)
    {
        var def = _engine.Techniques.Get(techniqueId);
        if (def is null) return null;
        var cached = CultivationTechniqueNames.Get(techniqueId);
        return new CultivationTechniqueInfo(
            def.Id, def.LabelKey, cached?.Vi, cached?.En, def.MinRealmOrder, def.LearnCostLabour ?? 0);
    }

    public ProfileState Profile(string actorId)
    {
        EnsureLoaded(actorId);
        return _engine.Snapshot(actorId);
    }

    /// <summary>Realm/stage view DTO for the qi track (null when not adopted).</summary>
    public TrackView? TrackView(string actorId, StandingContext? standing = null)
    {
        EnsureLoaded(actorId);
        return CultivationTrackViewBuilder.Build(
            _engine, actorId, TrackId,
            lifespan: LifespanView(actorId),
            standing: standing is null ? null : ResolveStanding(standing));
    }

    public double? ZoneStock(string zoneId) =>
        _zoneState.Zones.TryGetValue(zoneId, out var record) ? record.Stock : null;

    // --------------------------------------------------------------- clock

    public HostResult<AdvanceClockResult> AdvanceClock(double toMinute) => AdvanceClockTo(toMinute);

    HostResult<AdvanceClockResult> AdvanceClockTo(double toMinute)
    {
        if (!double.IsFinite(toMinute) || toMinute != Math.Truncate(toMinute) || toMinute < _clockMinute)
        {
            return HostResult<AdvanceClockResult>.Refuse("clock_rewind",
                toMinute.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        var fromMinute = _clockMinute;
        var fromTurn = (int)Math.Floor(fromMinute);
        var toTurn = (int)Math.Floor(toMinute);

        // Sites prune on the same clock (expiry, host minute mapped 1:1 to the
        // provider's turn index) before zones refill.
        var siteSnapshot = Snapshot(SiteProviderId, _siteState.ToNode(), fromTurn, toTurn);
        var siteTicked = _siteProvider.Tick(Context(SiteProviderId, siteSnapshot, fromTurn, toTurn, null));
        if (!siteTicked.Ok)
            return HostResult<AdvanceClockResult>.Refuse(siteTicked.Refusal!.Code, siteTicked.Refusal.Message);
        var siteParsed = QiSiteProvider.ParseState(siteTicked.Value!.State);
        if (!siteParsed.Ok)
            return HostResult<AdvanceClockResult>.Refuse(siteParsed.Refusal!.Code, siteParsed.Refusal.Message);
        _siteState = siteParsed.Value!;

        var refilled = new List<string>();
        foreach (var group in _zonePresets.GroupBy(kv => _zoneScales.TryGetValue(kv.Key, out var scale) ? scale.MinutesPerDay : MapTimeScales.StandardMinutesPerDay))
        {
            var scaleMinutes = group.Key;
            var content = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
            foreach (var (zoneId, presetId) in group)
            {
                content[$"encounterZone:{zoneId}"] = new JsonObject
                {
                    ["zoneId"] = zoneId,
                    ["qiPreset"] = PresetWireName(presetId),
                    ["minutesPerDay"] = scaleMinutes,
                };
            }
            // The W3 provider indexes weeks on the turn clock (turn/7); one
            // local day = one turn gives floor(minute / (7 * minutesPerDay)).
            var localFromTurn = (int)Math.Floor(fromMinute / scaleMinutes);
            var localToTurn = (int)Math.Floor(toMinute / scaleMinutes);
            var snapshot = Snapshot(ZoneProviderId, _zoneState.ToNode(), localFromTurn, localToTurn);
            var ticked = _zoneProvider.Tick(Context(ZoneProviderId, snapshot, localFromTurn, localToTurn, content));
            if (!ticked.Ok)
                return HostResult<AdvanceClockResult>.Refuse(ticked.Refusal!.Code, ticked.Refusal.Message);
            var parsed = QiZoneProvider.ParseState(ticked.Value!.State);
            if (!parsed.Ok)
                return HostResult<AdvanceClockResult>.Refuse(parsed.Refusal!.Code, parsed.Refusal.Message);
            _zoneState = parsed.Value!;
            if (ticked.Value.Events is not null)
            {
                foreach (var evt in ticked.Value.Events)
                {
                    if (evt.Type != "qi.zone.refilled") continue;
                    if (evt.Payload?["zoneId"] is JsonValue value && value.TryGetValue<string>(out var zoneId))
                        refilled.Add(zoneId);
                }
            }
        }
        _clockMinute = toMinute;
        refilled.Sort(StringComparer.Ordinal);
        return HostResult<AdvanceClockResult>.Success(new AdvanceClockResult(fromMinute, toMinute, refilled));
    }

    static SimulationSnapshot Snapshot(string providerId, JsonNode state, int fromTurn, int toTurn) => new(
        1,
        "cultivation-host",
        toTurn,
        1,
        new Dictionary<string, string>(StringComparer.Ordinal) { [providerId] = "1" },
        new Dictionary<string, JsonNode?>(StringComparer.Ordinal) { [providerId] = state });

    static SimulationTickContext Context(
        string providerId, SimulationSnapshot snapshot, int fromTurn, int toTurn,
        IReadOnlyDictionary<string, JsonNode?>? content) => new(
        providerId, "cultivation-host", fromTurn, toTurn, "cultivation-host", snapshot, HostRng.Instance, content);
}
