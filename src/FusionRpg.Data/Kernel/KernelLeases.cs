using Microsoft.Data.Sqlite;

namespace FusionRpg.Data.Kernel;

/// <summary>
/// Lease compare-and-set operations, ported 1:1 from blueprint `leases.ts`:
/// fencing token (UUID) + expiry on the injected clock + revision counter.
/// Runs on the kernel connection inside BEGIN IMMEDIATE transactions.
/// </summary>
internal static class KernelLeases
{
    sealed record LeaseRow(string Name, string Holder, string Token, long ExpiresAt, long Revision, string UpdatedAt);

    static LeaseRow? SelectRow(SqliteConnection db, string name)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT name, holder, token, expires_at, revision, updated_at FROM leases WHERE name = $name";
        cmd.Parameters.AddWithValue("$name", name);
        using var reader = cmd.ExecuteReader();
        if (!reader.Read()) return null;
        return new LeaseRow(
            reader.GetString(0), reader.GetString(1), reader.GetString(2),
            reader.GetInt64(3), reader.GetInt64(4), reader.GetString(5));
    }

    static Lease ToLease(LeaseRow row) => new(row.Name, row.Holder, row.Token, row.ExpiresAt, row.Revision, row.UpdatedAt);

    static LeaseRefusalInfo Refusal(string code, string message, LeaseRow? existing = null) =>
        new(code, message, existing is null ? null : new LeaseCurrent(existing.Holder, existing.ExpiresAt, existing.Revision));

    static LeaseRefusalInfo? ValidateArgs(string? name, string? holder, long ttlMs, string? token = null)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(holder) || ttlMs <= 0 ||
            (token is not null && string.IsNullOrWhiteSpace(token)))
        {
            return Refusal(LeaseRefusalCodes.InvalidLease,
                "Lease requires non-empty name/holder/token and positive integer ttlMs");
        }
        return null;
    }

    public static Lease? GetLease(SqliteConnection db, string name) =>
        SelectRow(db, name) is { } row ? ToLease(row) : null;

    public static LeaseAcquireResult Acquire(
        SqliteConnection db, KernelClock clock, Action rollback, string name, string holder, long ttlMs)
    {
        if (ValidateArgs(name, holder, ttlMs) is { } invalid)
            return new LeaseAcquireResult.Refused(invalid);

        KernelSql.Exec(db, "BEGIN IMMEDIATE");
        try
        {
            var existing = SelectRow(db, name);
            var now = clock();
            if (existing is not null && existing.ExpiresAt > now)
            {
                KernelSql.Exec(db, "ROLLBACK");
                return new LeaseAcquireResult.Refused(Refusal(LeaseRefusalCodes.LeaseHeld,
                    $"Lease \"{name}\" is held by \"{existing.Holder}\" until {existing.ExpiresAt}", existing));
            }

            var token = Guid.NewGuid().ToString();
            var revision = existing is not null ? existing.Revision + 1 : 1;
            var expiresAt = now + ttlMs;
            var updatedAt = KernelTime.Iso(now);

            using (var cmd = db.CreateCommand())
            {
                if (existing is not null)
                {
                    cmd.CommandText = "UPDATE leases SET holder = $holder, token = $token, expires_at = $expires, revision = $rev, updated_at = $updated WHERE name = $name";
                }
                else
                {
                    cmd.CommandText = "INSERT INTO leases (name, holder, token, expires_at, revision, updated_at) VALUES ($name, $holder, $token, $expires, $rev, $updated)";
                }
                cmd.Parameters.AddWithValue("$name", name);
                cmd.Parameters.AddWithValue("$holder", holder);
                cmd.Parameters.AddWithValue("$token", token);
                cmd.Parameters.AddWithValue("$expires", expiresAt);
                cmd.Parameters.AddWithValue("$rev", revision);
                cmd.Parameters.AddWithValue("$updated", updatedAt);
                cmd.ExecuteNonQuery();
            }
            KernelSql.Exec(db, "COMMIT");
            return new LeaseAcquireResult.Acquired(new Lease(name, holder, token, expiresAt, revision, updatedAt));
        }
        catch
        {
            rollback();
            throw;
        }
    }

    public static LeaseRenewResult Renew(
        SqliteConnection db, KernelClock clock, Action rollback, string name, string holder, string token, long ttlMs)
    {
        if (ValidateArgs(name, holder, ttlMs, token) is { } invalid)
            return new LeaseRenewResult.Refused(invalid);

        KernelSql.Exec(db, "BEGIN IMMEDIATE");
        try
        {
            var existing = SelectRow(db, name);
            var now = clock();
            if (existing is null || existing.Holder != holder || existing.Token != token)
            {
                KernelSql.Exec(db, "ROLLBACK");
                return new LeaseRenewResult.Refused(Refusal(LeaseRefusalCodes.LeaseLost,
                    $"Lease \"{name}\" is not held by this token", existing));
            }
            if (existing.ExpiresAt <= now)
            {
                KernelSql.Exec(db, "ROLLBACK");
                return new LeaseRenewResult.Refused(Refusal(LeaseRefusalCodes.LeaseExpired,
                    $"Lease \"{name}\" has expired", existing));
            }

            var expiresAt = now + ttlMs;
            var revision = existing.Revision + 1;
            var updatedAt = KernelTime.Iso(now);
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = "UPDATE leases SET expires_at = $expires, revision = $rev, updated_at = $updated WHERE name = $name";
                cmd.Parameters.AddWithValue("$expires", expiresAt);
                cmd.Parameters.AddWithValue("$rev", revision);
                cmd.Parameters.AddWithValue("$updated", updatedAt);
                cmd.Parameters.AddWithValue("$name", name);
                cmd.ExecuteNonQuery();
            }
            KernelSql.Exec(db, "COMMIT");
            return new LeaseRenewResult.Renewed(new Lease(name, holder, token, expiresAt, revision, updatedAt));
        }
        catch
        {
            rollback();
            throw;
        }
    }

    public static LeaseReleaseResult Release(
        SqliteConnection db, Action rollback, string name, string holder, string token)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(holder) || string.IsNullOrWhiteSpace(token))
        {
            return new LeaseReleaseResult.Refused(Refusal(LeaseRefusalCodes.InvalidLease,
                "name, holder, and token must be non-empty strings"));
        }

        KernelSql.Exec(db, "BEGIN IMMEDIATE");
        try
        {
            var existing = SelectRow(db, name);
            if (existing is null || existing.Holder != holder || existing.Token != token)
            {
                KernelSql.Exec(db, "ROLLBACK");
                return new LeaseReleaseResult.Refused(Refusal(LeaseRefusalCodes.LeaseLost,
                    $"Lease \"{name}\" is not held by this token", existing));
            }
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = "DELETE FROM leases WHERE name = $name";
                cmd.Parameters.AddWithValue("$name", name);
                cmd.ExecuteNonQuery();
            }
            KernelSql.Exec(db, "COMMIT");
            return new LeaseReleaseResult.Released(ToLease(existing));
        }
        catch
        {
            rollback();
            throw;
        }
    }
}

/// <summary>Millisecond-epoch → ISO-8601 UTC with millisecond precision (JS `toISOString` shape).</summary>
internal static class KernelTime
{
    public static string Iso(long nowMs) =>
        DateTimeOffset.FromUnixTimeMilliseconds(nowMs).ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture);
}
