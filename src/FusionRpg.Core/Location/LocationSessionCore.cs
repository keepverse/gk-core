using System.Text.Json.Nodes;

namespace FusionRpg.Core.Location;

public sealed class LocationPortException : Exception
{
    public string? Code { get; }
    public LocationPortException(string message, string? code = null) : base(message) { Code = code; }
}

public interface ILocationReadPort
{
    Task<JsonObject> ReadAsync(JsonObject reference);
}

public interface ILocationCommandPort
{
    Task<JsonObject> SubmitAsync(JsonObject reference, JsonObject command);
}

/// <summary>
/// W13 T13.2 canonical location session state machine ported from
/// location-map/src/session.ts: closed/loading/exploring/submitting/error,
/// stale revision refresh, cached/replayed request ids, owner interactive gate,
/// read/submit error handling and bounded outcome cache. Host read/submit ports
/// supply owner calls; newRequestId is host-injected for determinism.
/// </summary>
public sealed class LocationSessionCore
{
    const int MaxCachedOutcomes = 64;

    readonly ILocationReadPort _readPort;
    readonly ILocationCommandPort _commandPort;
    readonly Func<string>? _newRequestId;
    readonly Action<JsonObject>? _onSnapshot;
    readonly Dictionary<string, JsonObject> _cachedOutcomes = new(StringComparer.Ordinal);
    readonly List<string> _cacheOrder = new();
    readonly Dictionary<string, Task<JsonObject>> _inFlight = new(StringComparer.Ordinal);
    string _state = "closed";
    JsonObject? _ref;
    JsonObject? _view;
    JsonObject? _issue;
    JsonObject? _lastOutcome;
    bool _interactive = true;
    string? _inFlightRequestId;
    int _epoch;

    public LocationSessionCore(ILocationReadPort readPort, ILocationCommandPort commandPort,
        Func<string>? newRequestId = null, Action<JsonObject>? onSnapshot = null)
    {
        _readPort = readPort ?? throw new ArgumentNullException(nameof(readPort));
        _commandPort = commandPort ?? throw new ArgumentNullException(nameof(commandPort));
        _newRequestId = newRequestId;
        _onSnapshot = onSnapshot;
    }

    static JsonNode? Clone(JsonNode? n) => n is null ? null : JsonNode.Parse(n.ToJsonString());
    static string? Str(JsonNode? n)
    {
        if (n is not JsonValue v) return null;
        if (v.TryGetValue<string>(out var s)) return s;
        try { return System.Text.Json.JsonSerializer.Deserialize<string>(n.ToJsonString()); } catch { return null; }
    }

    public JsonObject GetSnapshot() => new()
    {
        ["state"] = _state,
        ["ref"] = _ref is null ? null : Clone(_ref),
        ["view"] = _view is null ? null : LocationContractCore.CloneView(_view),
        ["issue"] = _issue is null ? null : Clone(_issue),
        ["lastOutcome"] = _lastOutcome is null ? null : Clone(_lastOutcome),
        ["interactive"] = _interactive,
        ["inFlightRequestId"] = _inFlightRequestId,
    };

    void Notify()
    {
        try { _onSnapshot?.Invoke(GetSnapshot()); } catch { /* isolate callback errors */ }
    }

    void SetIssue(string? code, string messageKey = "location.refused")
    {
        _issue = code is null ? null : new JsonObject { ["code"] = code, ["messageKey"] = messageKey };
    }

    void CacheOutcome(JsonObject outcome)
    {
        var id = outcome["receipt"] is JsonObject receipt ? Str(receipt["requestId"]) : null;
        if (string.IsNullOrEmpty(id)) return;
        if (_cachedOutcomes.ContainsKey(id!))
        {
            _cachedOutcomes.Remove(id!);
            _cacheOrder.Remove(id!);
        }
        _cachedOutcomes[id!] = (JsonObject)Clone(outcome)!;
        _cacheOrder.Add(id!);
        while (_cachedOutcomes.Count > MaxCachedOutcomes && _cacheOrder.Count > 0)
        {
            var oldest = _cacheOrder[0];
            _cacheOrder.RemoveAt(0);
            _cachedOutcomes.Remove(oldest);
        }
    }

    public async Task<bool> OpenAsync(JsonNode? inputRef)
    {
        var parsed = LocationContractCore.ValidateLocationRef(inputRef);
        if (!(parsed["ok"] is JsonValue okv && okv.TryGetValue<bool>(out var ok) && ok))
        {
            SetIssue("invalid_ref", "location.error.read");
            _state = "error";
            Notify();
            return false;
        }
        _epoch++;
        var epoch = _epoch;
        _ref = (JsonObject)parsed["value"]!;
        _view = null;
        _lastOutcome = null;
        _issue = null;
        _cachedOutcomes.Clear();
        _cacheOrder.Clear();
        _inFlight.Clear();
        _inFlightRequestId = null;
        _state = "loading";
        Notify();
        try
        {
            var raw = await _readPort.ReadAsync(_ref).ConfigureAwait(false);
            if (epoch != _epoch) return false;
            var validated = LocationContractCore.ValidateLocationView(raw);
            if (!(validated["ok"] is JsonValue vok && vok.TryGetValue<bool>(out var vokb) && vokb)
                || Str(validated["value"]?["kind"]) != Str(_ref["kind"]))
            {
                _state = "error";
                SetIssue("invalid_view", "location.error.invalid");
                Notify();
                return false;
            }
            _view = (JsonObject)validated["value"]!;
            _ref = (JsonObject)Clone(_view["ref"])!;
            _state = "exploring";
            SetIssue(null);
            Notify();
            return true;
        }
        catch (Exception ex)
        {
            if (epoch != _epoch) return false;
            var code = ex is LocationPortException pe && pe.Code == "invalid_view" ? "invalid_view" : "read_failed";
            _state = "error";
            SetIssue(code, code == "invalid_view" ? "location.error.invalid" : "location.error.read");
            Notify();
            return false;
        }
    }

    public async Task<bool> RefreshAsync()
    {
        if (_ref is null) return false;
        var epoch = _epoch;
        var reference = (JsonObject)Clone(_ref)!;
        try
        {
            var raw = await _readPort.ReadAsync(reference).ConfigureAwait(false);
            if (epoch != _epoch) return false;
            var validated = LocationContractCore.ValidateLocationView(raw);
            if (!(validated["ok"] is JsonValue okv && okv.TryGetValue<bool>(out var ok) && ok)
                || Str(validated["value"]?["kind"]) != Str(reference["kind"]))
            {
                _state = _view is not null ? "exploring" : "error";
                SetIssue("invalid_view", "location.error.invalid");
                Notify();
                return false;
            }
            _view = (JsonObject)validated["value"]!;
            _ref = (JsonObject)Clone(_view["ref"])!;
            _state = _state == "submitting" ? "submitting" : "exploring";
            SetIssue(null);
            Notify();
            return true;
        }
        catch (Exception ex)
        {
            if (epoch != _epoch) return false;
            var invalid = ex is LocationPortException pe && pe.Code == "invalid_view";
            _state = _view is not null ? "exploring" : "error";
            SetIssue(invalid ? "invalid_view" : "transport_error", invalid ? "location.error.invalid" : "location.error.transport");
            Notify();
            return false;
        }
    }

    public void SetInteractive(bool value)
    {
        if (_interactive == value) return;
        _interactive = value;
        Notify();
    }

    public void Close()
    {
        _epoch++;
        _state = "closed";
        _ref = null;
        _view = null;
        _issue = null;
        _lastOutcome = null;
        _inFlightRequestId = null;
        _inFlight.Clear();
        _cachedOutcomes.Clear();
        _cacheOrder.Clear();
        Notify();
    }

    static bool IsOutcomeShape(JsonNode? value)
    {
        if (value is not JsonObject obj || obj["receipt"] is not JsonObject receipt) return false;
        if (!(receipt["accepted"] is JsonValue av && av.TryGetValue<bool>(out _))) return false;
        return Str(receipt["requestId"]) is not null;
    }

    public Task<JsonObject> SubmitAsync(JsonNode? commandNode)
    {
        var requestId = commandNode is JsonObject co ? Str(co["requestId"]) ?? "" : "";
        if (requestId.Length > 0 && _cachedOutcomes.TryGetValue(requestId, out var cached))
            return Task.FromResult((JsonObject)Clone(cached)!);
        if (_state == "submitting")
        {
            if (requestId.Length > 0 && _inFlight.TryGetValue(requestId, out var running)) return running;
            var busy = LocationContractCore.RefusalOutcome(requestId, "busy", "location.busy");
            _lastOutcome = busy;
            SetIssue("busy", "location.busy");
            Notify();
            return Task.FromResult((JsonObject)Clone(busy)!);
        }
        if (_state != "exploring" || _view is null || _ref is null)
            return Task.FromResult(LocationContractCore.RefusalOutcome(requestId, "not_open", "location.error.not_open"));
        if (!_interactive)
        {
            var busy = LocationContractCore.RefusalOutcome(requestId, "owner_busy", "location.busy");
            _lastOutcome = busy;
            SetIssue("owner_busy", "location.busy");
            Notify();
            return Task.FromResult((JsonObject)Clone(busy)!);
        }
        var envelope = LocationContractCore.ValidateCommandEnvelope(commandNode);
        if (!(envelope["ok"] is JsonValue eokv && eokv.TryGetValue<bool>(out var eok) && eok))
        {
            var code = Str(envelope["code"]) ?? "invalid_command";
            var refusal = LocationContractCore.RefusalOutcome(requestId, code, "location.bad_command");
            _lastOutcome = refusal;
            SetIssue(code, "location.bad_command");
            Notify();
            return Task.FromResult((JsonObject)Clone(refusal)!);
        }
        var currentView = _view;
        var normalized = (JsonObject)envelope["value"]!;
        if (Str(normalized["baseRevision"]) != Str(currentView["revision"]))
        {
            var stale = LocationContractCore.RefusalOutcome(Str(normalized["requestId"]) ?? "", "stale_revision", "location.refused.stale");
            _lastOutcome = stale;
            SetIssue("stale_revision", "location.refused.stale");
            Notify();
            return RefreshAsync().ContinueWith(_ => (JsonObject)Clone(stale)!, TaskScheduler.Default);
        }
        var allowed = LocationContractCore.ValidateCommandForView(currentView, normalized);
        if (!(allowed["ok"] is JsonValue aokv && aokv.TryGetValue<bool>(out var aok) && aok))
        {
            var code = Str(allowed["code"]) ?? "invalid_command";
            var refusal = LocationContractCore.RefusalOutcome(Str(normalized["requestId"]) ?? "", code, "location.bad_command");
            _lastOutcome = refusal;
            SetIssue(code, "location.bad_command");
            CacheOutcome(refusal);
            Notify();
            return Task.FromResult((JsonObject)Clone(refusal)!);
        }
        var reference = (JsonObject)Clone(_ref)!;
        var epoch = _epoch;
        _state = "submitting";
        _inFlightRequestId = Str(normalized["requestId"]) ?? requestId;
        _issue = null;
        Notify();
        var run = RunSubmitAsync(reference, normalized, currentView, epoch, _inFlightRequestId ?? "");
        _inFlight[_inFlightRequestId ?? ""] = run;
        return run;
    }

    async Task<JsonObject> RunSubmitAsync(JsonObject reference, JsonObject normalized, JsonObject currentView, int epoch, string requestId)
    {
        try
        {
            JsonObject rawOutcome;
            try { rawOutcome = await _commandPort.SubmitAsync(reference, normalized).ConfigureAwait(false); }
            catch
            {
                if (epoch != _epoch)
                    return LocationContractCore.RefusalOutcome(requestId, "stale_revision", "location.refused.stale");
                _state = _view is not null ? "exploring" : "error";
                SetIssue("transport_error", "location.error.transport");
                var refusal = LocationContractCore.RefusalOutcome(requestId, "transport_error", "location.error.transport");
                _lastOutcome = refusal;
                Notify();
                return refusal;
            }
            if (epoch != _epoch)
                return LocationContractCore.RefusalOutcome(requestId, "stale_revision", "location.refused.stale");
            if (!IsOutcomeShape(rawOutcome))
            {
                _state = "exploring";
                SetIssue("invalid_outcome", "location.error.invalid");
                var refusal = LocationContractCore.RefusalOutcome(requestId, "invalid_outcome", "location.error.invalid");
                _lastOutcome = refusal;
                Notify();
                return refusal;
            }
            var receipt = (JsonObject)rawOutcome["receipt"]!;
            if (Str(receipt["requestId"]) != requestId)
            {
                _state = "exploring";
                SetIssue("invalid_outcome", "location.error.invalid");
                var refusal = LocationContractCore.RefusalOutcome(requestId, "invalid_outcome", "location.error.invalid");
                _lastOutcome = refusal;
                Notify();
                return refusal;
            }
            _lastOutcome = rawOutcome;
            if (receipt["accepted"] is JsonValue accv && accv.TryGetValue<bool>(out var accepted) && accepted)
            {
                if (rawOutcome["exited"] is JsonValue exitedVal && exitedVal.TryGetValue<bool>(out var exited) && exited
                    || rawOutcome["view"] is null)
                {
                    CacheOutcome(rawOutcome);
                    _state = "closed";
                    _ref = null;
                    _view = null;
                    _issue = null;
                    Notify();
                    return rawOutcome;
                }
                var validated = LocationContractCore.ValidateLocationView(rawOutcome["view"]);
                if (!(validated["ok"] is JsonValue vokv && vokv.TryGetValue<bool>(out var vok) && vok)
                    || Str(validated["value"]?["kind"]) != Str(currentView["kind"]))
                {
                    _state = "exploring";
                    SetIssue("invalid_view", "location.error.invalid");
                    var refusal = LocationContractCore.RefusalOutcome(requestId, "invalid_view", "location.error.invalid");
                    _lastOutcome = refusal;
                    Notify();
                    return refusal;
                }
                _view = (JsonObject)validated["value"]!;
                _ref = (JsonObject)Clone(_view["ref"])!;
                _state = "exploring";
                _issue = null;
                CacheOutcome(rawOutcome);
                Notify();
                return rawOutcome;
            }
            CacheOutcome(rawOutcome);
            _state = "exploring";
            var code = Str(receipt["code"]) ?? "refused";
            SetIssue(code, Str(receipt["messageKey"]) ?? "location.refused");
            Notify();
            if (code == "stale_revision") await RefreshAsync().ConfigureAwait(false);
            return rawOutcome;
        }
        finally
        {
            _inFlight.Remove(requestId);
            if (_inFlightRequestId == requestId) _inFlightRequestId = null;
            if (_state == "submitting")
            {
                _state = _view is not null ? "exploring" : "error";
                Notify();
            }
        }
    }
}
