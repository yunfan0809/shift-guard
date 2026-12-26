using System.Text.Json;
using System.Text.Json.Serialization;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record Slot(int day, string shift, string staff);
public record ReviewInput(string mode, string? raw);
public record Step(int number, string raw, string[] errors, Issue[]? issues = null);
public record Result(Slot[]? schedule, List<Step> trace);

public sealed class Roster(ScheduleValidator validator)
{
    // The browser demo uses day numbers. Translate them at the boundary only.
    private static Shift DemoShift(int day, string name, int hour)
    {
        var start = new DateTime(2026, 1, day, hour, 0, 0);
        return new($"{day}-{name}", start, start.AddHours(8), 1, []);
    }

    internal static readonly Plan Demo = new(["Aya", "Bo", "Kai"],
        [DemoShift(1, "AM", 8), DemoShift(1, "PM", 16),
         DemoShift(2, "AM", 8), DemoShift(2, "PM", 16)],
        [], [new("2-AM", "Bo")], 660);

    public (Slot[]? rows, Issue[] errors) Check(string raw)
    {
        Slot[]? rows;
        try
        {
            rows = JsonSerializer.Deserialize<Slot[]>(raw,
                new JsonSerializerOptions { AllowDuplicateProperties = false });
        }
        catch (JsonException)
        {
            return (null, [new("INVALID_JSON", "output", "JSON 格式錯誤或欄位不符")]);
        }
        if (rows is null || rows.Any(r => r is null))
            return (null, [new("INVALID_ROWS", "output", "需有效班次陣列")]);

        var assignments = rows.Select(r => new Assignment($"{r.day}-{r.shift}", r.staff)).ToArray();
        var result = validator.Validate(Demo with { Assignments = assignments });
        return (result.Valid ? rows : null, result.Errors);
    }

    public async Task<Result> ReviewAsync(Func<int, string[], Task<string>> generate,
        CancellationToken ct = default)
    {
        List<Step> trace = [];
        string[] feedback = [];
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            var raw = await generate(attempt, feedback);
            ct.ThrowIfCancellationRequested();
            var (rows, issues) = Check(raw);
            feedback = issues.Select(e => e.Code == "UNKNOWN" ? e.Message : string.Join(" ", new[] { e.ShiftId, e.EmployeeId, e.Message }
                .Where(s => s != null))).ToArray();
            trace.Add(new(attempt, raw, feedback, issues));
            if (rows != null) return new(rows, trace);
            if (issues.Any(e => e.Source == "configuration")) break;
        }
        return new(null, trace);
    }
}
