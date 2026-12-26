using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record ReplacementRequest(Plan Plan, int Row, Dictionary<string, int> Preferences, string Mode);
public record Candidate(string EmployeeId, int Preference, double AssignedMinutes);
public record Proposal(ReplacementRequest Input, Candidate[] Candidates, string Recommended,
    string Model, string Spec, int Attempts, long ElapsedMs);
public record Decision(string EmployeeId, string Reason);
public record Intervention(string EmployeeId, string Reason, int Before, int After,
    DateTimeOffset At, Guid Actor);
public sealed class InvalidPlan(string message) : Exception(message);

public sealed class ReplacementService(ScheduleValidator validator)
{
    public static Plan Replace(ReplacementRequest request, string employee)
    {
        var rows = request.Plan.Assignments.ToArray();
        rows[request.Row] = rows[request.Row] with { EmployeeId = employee };
        return request.Plan with { Assignments = rows };
    }

    public Candidate[] Candidates(ReplacementRequest request, CancellationToken ct)
    {
        var p = request.Plan;
        if (p is null || p.Employees is not { Length: > 0 and <= 100 }
            || p.Shifts is not { Length: > 0 and <= 100 }
            || p.Assignments is not { Length: > 0 and <= 2000 }
            || p.Leave is not { Length: <= 2000 } || request.Preferences is null
            || request.Row < 0 || request.Row >= p.Assignments.Length
            || request.Mode is not ("offline" or "live"))
            throw new InvalidPlan("請檢查排班規模、目標列及執行模式");

        var initial = validator.Validate(p);
        if (initial.Errors.Any(e => e.Source == "configuration" || e.Code == "UNKNOWN")
            || request.Preferences.Any(kv => !p.Employees.Contains(kv.Key) || kv.Value is < -1 or > 1))
            throw new InvalidPlan("請先修正設定、員工代碼或偏好");

        var target = p.Assignments[request.Row];
        List<Candidate> options = [];
        foreach (var id in p.Employees)
        {
            ct.ThrowIfCancellationRequested();
            if (id == target.EmployeeId || !validator.Validate(Replace(request, id)).Valid) continue;
            var minutes = p.Assignments.Where(a => a.EmployeeId == id)
                .Sum(a => initial.WorkMinutes[a.ShiftId]);
            options.Add(new(id, request.Preferences.GetValueOrDefault(id), minutes));
        }
        if (options.Count == 0) throw new InvalidPlan("沒有可通過整份驗證的單筆替換，請人工覆核");
        return options.ToArray();
    }

    public static string Prompt(Candidate[] candidates) =>
        "Replacement. Return one integer index only. " +
        JsonSerializer.Serialize(candidates.Select((c, index) =>
            new { index, c.Preference, c.AssignedMinutes }));

    public async Task<Proposal> RecommendAsync(ReplacementRequest request,
        IRosterGenerator? generator, string model, CancellationToken ct)
    {
        var timer = Stopwatch.StartNew();
        var candidates = Candidates(request, ct);
        int attempts = 0;
        Candidate selected;
        if (request.Mode == "offline")
        {
            selected = candidates.OrderByDescending(c => c.Preference)
                .ThenBy(c => c.AssignedMinutes).First();
        }
        else
        {
            var prompt = Prompt(candidates);
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                attempts++;
                var raw = await generator!.ChooseAsync(prompt, ct);
                if (int.TryParse(raw, out var index) && index >= 0 && index < candidates.Length)
                {
                    selected = candidates[index];
                    break;
                }
                if (attempts == 3) throw new InvalidPlan("三次均未取得有效候選編號，請人工覆核");
                prompt = Prompt(candidates) + " Previous answer invalid. Use an index in the list.";
            }
        }
        ct.ThrowIfCancellationRequested();
        return new(request, candidates, selected.EmployeeId, model, "v2", attempts, timer.ElapsedMilliseconds);
    }

    public Intervention Review(Proposal proposal, Decision decision, Guid actor)
    {
        if (string.IsNullOrWhiteSpace(decision.Reason) || decision.Reason.Length > 200 ||
            !proposal.Candidates.Any(c => c.EmployeeId == decision.EmployeeId)
            || !validator.Validate(Replace(proposal.Input, decision.EmployeeId)).Valid)
            throw new InvalidPlan("請選擇合格人選並填寫 1 至 200 字的審查原因");
        int Score(string id) => proposal.Input.Preferences.GetValueOrDefault(id);
        return new(decision.EmployeeId, decision.Reason.Trim(), Score(proposal.Recommended),
            Score(decision.EmployeeId), DateTimeOffset.UtcNow, actor);
    }
}
