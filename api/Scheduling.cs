using System.Text.Json.Serialization;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record Interval(DateTime Start, DateTime End);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record Shift(string Id, DateTime Start, DateTime End, int Required, Interval[] Breaks);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record Assignment(string ShiftId, string EmployeeId);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record Plan(string[] Employees, Shift[] Shifts, Assignment[] Assignments,
    Assignment[] Leave, [property: JsonRequired] int MinimumRestMinutes);
public record Issue(string Code, string Source, string Message, string? ShiftId = null,
    string? EmployeeId = null);
public record Validation(Issue[] Errors, Dictionary<string, double> WorkMinutes)
{
    public bool Valid => Errors.Length == 0;
}

public interface IAssignmentRule
{
    IEnumerable<Issue> Check(string employee, IReadOnlyList<Shift> ordered, int minimumRest);
}

public sealed class DailyLimit : IAssignmentRule
{
    public IEnumerable<Issue> Check(string employee, IReadOnlyList<Shift> ordered, int minimumRest)
    {
        foreach (var day in ordered.GroupBy(x => x.Start.Date))
            if (day.Count() > 1)
                yield return new("DAILY_LIMIT", "assignment", "同一人一天超過一班", day.First().Id, employee);
    }
}

public sealed class RestRule : IAssignmentRule
{
    public IEnumerable<Issue> Check(string employee, IReadOnlyList<Shift> ordered, int minimumRest)
    {
        DateTime? latest = null;
        foreach (var shift in ordered)
        {
            if (latest is DateTime end)
            {
                var gap = (shift.Start - end).TotalMinutes;
                if (gap < 0)
                    yield return new("OVERLAP", "assignment", "工作時間重疊", shift.Id, employee);
                else if (gap < minimumRest)
                    yield return new("REST", "assignment", "休息不足", shift.Id, employee);
            }
            if (latest is null || shift.End > latest.Value) latest = shift.End;
        }
    }
}

public sealed class ScheduleValidator(IEnumerable<IAssignmentRule> rules)
{
    public Validation Validate(Plan plan)
    {
        List<Issue> errors = [];
        Dictionary<string, double> minutes = [];
        if (plan.Employees is not { Length: > 0 } || plan.Shifts is not { Length: > 0 }
            || plan.Leave is null || plan.Assignments is null || plan.MinimumRestMinutes < 0)
            return new([new("PLAN", "configuration", "請提供名單、班次、請假、排班及有效休息限制")], minutes);

        var employees = plan.Employees.ToHashSet();
        if (employees.Count != plan.Employees.Length || employees.Any(string.IsNullOrWhiteSpace))
            errors.Add(new("EMPLOYEES", "configuration", "員工名單空白或重複"));

        Dictionary<string, Shift> shifts = [];
        foreach (var shift in plan.Shifts)
        {
            if (shift is null || string.IsNullOrWhiteSpace(shift.Id) || !shifts.TryAdd(shift.Id, shift))
            {
                errors.Add(new("SHIFT_ID", "configuration", "班次識別碼空白或重複"));
                continue;
            }
            if (!ValidRange(shift.Start, shift.End) || shift.Required < 1 ||
                shift.Required > employees.Count || shift.Breaks is null)
            {
                errors.Add(new("SHIFT", "configuration", "班次時間、休息設定或人數無效", shift.Id));
                continue;
            }

            var before = errors.Count;
            var previousEnd = shift.Start;
            var duration = shift.End - shift.Start;
            foreach (var pause in shift.Breaks.OrderBy(x => x?.Start))
            {
                if (pause is null || !ValidRange(pause.Start, pause.End) ||
                    pause.Start < shift.Start || pause.End > shift.End)
                {
                    errors.Add(new("BREAK_RANGE", "configuration", "休息時段無效或超出班次", shift.Id));
                    continue;
                }
                if (pause.Start < previousEnd)
                    errors.Add(new("BREAK_OVERLAP", "configuration", "休息時段重疊", shift.Id));
                if (pause.End > previousEnd) previousEnd = pause.End;
                duration -= pause.End - pause.Start;
            }
            if (before != errors.Count) continue;
            if (duration <= TimeSpan.Zero)
                errors.Add(new("NO_WORK", "configuration", "班次沒有工作時間", shift.Id));
            else minutes[shift.Id] = duration.TotalMinutes;
        }

        bool Known(Assignment a) => a is not null && !string.IsNullOrWhiteSpace(a.ShiftId)
            && shifts.ContainsKey(a.ShiftId) && employees.Contains(a.EmployeeId);
        if (plan.Leave.Any(a => !Known(a)))
            errors.Add(new("LEAVE", "configuration", "請假資料無法對應班次或員工"));
        if (errors.Count > 0) return new(errors.ToArray(), []);

        var leave = plan.Leave.ToHashSet();
        var coverage = shifts.Keys.ToDictionary(id => id, _ => new HashSet<string>());
        Dictionary<string, List<Shift>> byEmployee = [];
        foreach (var a in plan.Assignments)
        {
            if (!Known(a))
            {
                errors.Add(new("UNKNOWN", "assignment", "班次或員工不在名單內", a?.ShiftId, a?.EmployeeId));
                continue;
            }
            if (!coverage[a.ShiftId].Add(a.EmployeeId))
            {
                errors.Add(new("DUPLICATE", "assignment", "同班重複排班", a.ShiftId, a.EmployeeId));
                continue;
            }
            if (leave.Contains(a))
                errors.Add(new("ON_LEAVE", "assignment", "員工請假", a.ShiftId, a.EmployeeId));
            if (!byEmployee.TryGetValue(a.EmployeeId, out var list))
                byEmployee[a.EmployeeId] = list = [];
            list.Add(shifts[a.ShiftId]);
        }
        foreach (var shift in shifts.Values)
            if (coverage[shift.Id].Count != shift.Required)
                errors.Add(new("COVERAGE", "assignment", "班次重複或缺漏，人數不符", shift.Id));
        foreach (var (employee, list) in byEmployee)
        {
            list.Sort((a, b) => a.Start.CompareTo(b.Start));
            foreach (var rule in rules)
                errors.AddRange(rule.Check(employee, list, plan.MinimumRestMinutes));
        }
        return new(errors.ToArray(), minutes);
    }

    private static bool ValidRange(DateTime start, DateTime end) =>
        start != default && start.Kind == DateTimeKind.Unspecified &&
        end.Kind == DateTimeKind.Unspecified && end > start;
}
