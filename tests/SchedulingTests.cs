public class SchedulingTests
{
    private readonly ScheduleValidator validator = new([new DailyLimit(), new RestRule()]);
    private static readonly DateTime Day = new(2026, 12, 31);
    private static Shift Work(string id, int start, int end, params Interval[] breaks) =>
        new(id, Day.AddHours(start), Day.AddHours(end), 1, breaks);
    private static Plan For(params Shift[] shifts) => new(["E1"], shifts,
        shifts.Select(s => new Assignment(s.Id, "E1")).ToArray(), [], 660);

    [Theory]
    [InlineData(34, false)]
    [InlineData(35, true)]
    public void RestAcrossYearBoundary(int nextStart, bool valid)
    {
        var result = validator.Validate(For(Work("next", nextStart, 42), Work("first", 16, 24)));
        Assert.Equal(valid, result.Valid);
    }

    [Fact]
    public void NestedShiftCannotHideLaterEnd()
    {
        var result = validator.Validate(For(Work("A", 8, 20), Work("B", 10, 12), Work("C", 24, 32)));
        Assert.Contains(result.Errors, e => e.Code == "OVERLAP");
        Assert.Contains(result.Errors, e => e.Code == "REST" && e.ShiftId == "C");
        Assert.Contains(result.Errors, e => e.Code == "DAILY_LIMIT");
    }

    [Fact]
    public void OvernightBreaksAreSortedAndDeductedOnce()
    {
        var result = validator.Validate(For(Work("night", 16, 28,
            new Interval(Day.AddHours(24), Day.AddHours(25)),
            new Interval(Day.AddHours(20), Day.AddHours(21)))));
        Assert.True(result.Valid);
        Assert.Equal(600d, result.WorkMinutes["night"]);
    }

    [Fact]
    public void BadBreaksStopCalculations()
    {
        var result = validator.Validate(For(Work("A", 8, 17,
            new Interval(Day.AddHours(12), Day.AddHours(13)),
            new Interval(Day.AddHours(12.5), Day.AddHours(14)),
            new Interval(Day.AddHours(18), Day.AddHours(19)))));
        Assert.Empty(result.WorkMinutes);
        Assert.Contains(result.Errors, e => e.Code == "BREAK_OVERLAP");
        Assert.Contains(result.Errors, e => e.Code == "BREAK_RANGE");
    }

    [Fact]
    public void DuplicateCannotFillVacancy()
    {
        var plan = new Plan(["E1", "E2"], [Work("A", 8, 17) with { Required = 2 }],
            [new("A", "E1"), new("A", "E1")], [new("A", "E1")], 660);
        var codes = validator.Validate(plan).Errors.Select(e => e.Code).ToArray();
        Assert.Contains("ON_LEAVE", codes);
        Assert.Contains("DUPLICATE", codes);
        Assert.Contains("COVERAGE", codes);
        Assert.True(validator.Validate(plan with {
            Assignments = [new("A", "E1"), new("A", "E2")], Leave = []
        }).Valid);
    }

    [Fact]
    public async Task CancellationStopsRetry()
    {
        using var cancel = new CancellationTokenSource();
        var count = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new Roster(validator).ReviewAsync((_, _) =>
            {
                count++;
                cancel.Cancel();
                return Task.FromResult("[]");
            }, cancel.Token));
        Assert.Equal(1, count);
    }
}
