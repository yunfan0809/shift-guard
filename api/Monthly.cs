using System.Globalization;
using System.Text.Json;
using Npgsql;

public record MonthlyInput(string[][] Rows, int Version);
public static class Monthly
{
    static readonly string[] Staff = ["E1", "E2", "E3"];
    static readonly (string Code, int Hour)[] Hours = [("AM", 8), ("PM", 16)];

    public static Plan Parse(DateTime month, MonthlyInput input)
    {
        var days = DateTime.DaysInMonth(month.Year, month.Month);
        var rows = input.Rows;
        if (rows is null || rows.Length != Staff.Length + 1 ||
            rows.Any(row => row is null || row.Length != days + 1) ||
            rows[0][0] != $"SG1/{month:yyyy-MM}/V{input.Version}" ||
            !rows[0].Skip(1).SequenceEqual(Enumerable.Range(1, days).Select(i => i.ToString())) ||
            !rows.Skip(1).Select(row => row[0]).Order().SequenceEqual(Staff))
            throw new FormatException("範本、日期或員工編號不符，請重新下載");
        List<Shift> shifts = [];
        List<Assignment> assignments = [];
        for (int i = 1; i <= days; i++)
        {
            foreach (var (code, hour) in Hours)
            {
                var start = month.AddDays(i - 1).AddHours(hour);
                shifts.Add(new($"{i}-{code}", start, start.AddHours(8), 1,
                    [new(start.AddHours(4), start.AddHours(4.5))]));
            }
            foreach (var row in rows.Skip(1))
            {
                if (row[i] == "") continue;
                if (!Hours.Any(h => h.Code == row[i])) throw new FormatException($"第 {i} 日班別無效");
                assignments.Add(new($"{i}-{row[i]}", row[0]));
            }
        }
        return new(Staff, shifts.ToArray(), assignments.ToArray(), [], 660);
    }

    public static async Task MapMonthly(this RouteGroupBuilder group, NpgsqlDataSource db)
    {
        await using var init = db.CreateCommand("""
            CREATE TABLE IF NOT EXISTS monthly_versions(
                owner uuid, period text, version int, snapshot jsonb NOT NULL,
                recorded_at timestamptz DEFAULT now(), PRIMARY KEY(owner,period,version))
            """);
        await init.ExecuteNonQueryAsync();
        group.MapGet("/months/{period}", async (string period, HttpContext ctx, CancellationToken ct) =>
        {
            await using var cmd = db.CreateCommand("""
                SELECT version, snapshot::text FROM monthly_versions
                WHERE owner=$1 AND period=$2 ORDER BY version DESC LIMIT 1
                """);
            cmd.Parameters.AddWithValue((Guid)ctx.Items["owner"]!);
            cmd.Parameters.AddWithValue(period);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct)) return Results.Ok(new { version = 0 });
            return Results.Ok(new { version = reader.GetInt32(0),
                plan = JsonSerializer.Deserialize<Plan>(reader.GetString(1)) });
        });
        group.MapPost("/months/{period}", (string period, MonthlyInput input,
            ScheduleValidator validator, HttpContext ctx, CancellationToken ct) =>
            Save(db, period, input, validator, (Guid)ctx.Items["owner"]!, ct));
    }

    static async Task<IResult> Save(NpgsqlDataSource db, string period, MonthlyInput input,
        ScheduleValidator validator, Guid owner, CancellationToken ct)
    {
        if (!DateTime.TryParseExact(period + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var month) || month.Year is < 1900 or > 9998 ||
            input.Version is < 0 or int.MaxValue)
            return Results.BadRequest(new { message = "月份或版本無效" });
        Plan plan;
        try { plan = Parse(month, input); }
        catch (FormatException e) { return Results.BadRequest(new { message = e.Message }); }
        var result = validator.Validate(plan);
        if (!result.Valid) return Results.UnprocessableEntity(new {
            message = string.Join("、", result.Errors.Select(e => $"{e.ShiftId} {e.Message}")) });
        // One immutable snapshot per revision. The unique key arbitrates concurrent submissions.
        await using var cmd = db.CreateCommand("""
            INSERT INTO monthly_versions(owner,period,version,snapshot)
            SELECT $1::uuid,$2::text,$3::int + 1,$4::jsonb
            WHERE $3 = (SELECT COALESCE(MAX(version),0) FROM monthly_versions
                        WHERE owner=$1 AND period=$2)
            ON CONFLICT DO NOTHING
            """);
        cmd.Parameters.AddWithValue(owner);
        cmd.Parameters.AddWithValue(period);
        cmd.Parameters.AddWithValue(input.Version);
        cmd.Parameters.AddWithValue(JsonSerializer.Serialize(plan));
        if (await cmd.ExecuteNonQueryAsync(ct) == 0) return Results.Conflict();
        return Results.Ok(new { version = input.Version + 1, plan });
    }
}
