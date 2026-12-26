using Npgsql;
using System.Text.Json;

public sealed class ReviewRepository(NpgsqlDataSource db)
{
    public async Task InitializeAsync()
    {
        await using var cmd = db.CreateCommand("""
            CREATE TABLE IF NOT EXISTS proposals(
                id uuid PRIMARY KEY, owner uuid NOT NULL, created timestamptz DEFAULT now(),
                original jsonb NOT NULL, decision jsonb
            );
            CREATE INDEX IF NOT EXISTS proposal_owner ON proposals(owner,created DESC);
            CREATE TABLE IF NOT EXISTS reviews(
                id uuid PRIMARY KEY, owner uuid NOT NULL, created timestamptz DEFAULT now(),
                mode text NOT NULL, result jsonb NOT NULL
            );
            CREATE INDEX IF NOT EXISTS owner_history ON reviews(owner,created DESC)
            """);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<Guid> SaveAsync(Guid owner, string mode, Result result, CancellationToken ct)
    {
        var id = Guid.NewGuid();
        await using var cmd = db.CreateCommand(
            "INSERT INTO reviews(id,owner,mode,result) VALUES ($1,$2,$3,$4::jsonb)");
        cmd.Parameters.AddWithValue(id);
        cmd.Parameters.AddWithValue(owner);
        cmd.Parameters.AddWithValue(mode);
        cmd.Parameters.AddWithValue(JsonSerializer.Serialize(result));
        await cmd.ExecuteNonQueryAsync(ct);
        return id;
    }

    public async Task<List<object>> HistoryAsync(Guid owner, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand(
            "SELECT id,mode,result FROM reviews WHERE owner=$1 ORDER BY created DESC LIMIT 10");
        cmd.Parameters.AddWithValue(owner);
        await using var rows = await cmd.ExecuteReaderAsync(ct);
        var list = new List<object>();
        while (await rows.ReadAsync(ct))
            list.Add(new { id = rows.GetGuid(0), mode = rows.GetString(1),
                result = JsonSerializer.Deserialize<Result>(rows.GetString(2)) });
        return list;
    }
}
