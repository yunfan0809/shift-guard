using System.Text.Json;
using Npgsql;

public record SavedProposal(Guid Id, Proposal Original, Intervention? Decision);
public sealed class ProposalStore(NpgsqlDataSource db)
{
    public async Task<SavedProposal> AddAsync(Guid owner, Proposal proposal, CancellationToken ct)
    {
        var id = Guid.NewGuid();
        await using var cmd = db.CreateCommand(
            "INSERT INTO proposals(id,owner,original) VALUES ($1,$2,$3::jsonb)");
        cmd.Parameters.AddWithValue(id);
        cmd.Parameters.AddWithValue(owner);
        cmd.Parameters.AddWithValue(JsonSerializer.Serialize(proposal));
        await cmd.ExecuteNonQueryAsync(ct);
        return new(id, proposal, null);
    }

    public async Task<List<SavedProposal>> ReadAsync(Guid owner, Guid? id, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand(
            "SELECT id,original,decision FROM proposals WHERE owner=$1 " +
            (id.HasValue ? "AND id=$2" : "ORDER BY created DESC LIMIT 10"));
        cmd.Parameters.AddWithValue(owner);
        if (id.HasValue) cmd.Parameters.AddWithValue(id.Value);
        await using var rows = await cmd.ExecuteReaderAsync(ct);
        List<SavedProposal> result = [];
        while (await rows.ReadAsync(ct))
            result.Add(new(rows.GetGuid(0), JsonSerializer.Deserialize<Proposal>(rows.GetString(1))!,
                rows.IsDBNull(2) ? null : JsonSerializer.Deserialize<Intervention>(rows.GetString(2))));
        return result;
    }

    public async Task<bool> DecideAsync(Guid owner, Guid id, Intervention decision, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand(
            "UPDATE proposals SET decision=$1::jsonb WHERE owner=$2 AND id=$3 AND decision IS NULL");
        cmd.Parameters.AddWithValue(JsonSerializer.Serialize(decision));
        cmd.Parameters.AddWithValue(owner);
        cmd.Parameters.AddWithValue(id);
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }
}
