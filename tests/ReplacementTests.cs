public class ReplacementTests
{
    private readonly ReplacementService service = new(
        new ScheduleValidator([new DailyLimit(), new RestRule()]));
    private static readonly DateTime Start = new(2027, 1, 1, 8, 0, 0);
    private static ReplacementRequest Request() => new(
        new Plan(["private-A", "private-B", "private-C", "private-D"],
            [new("S", Start, Start.AddHours(8), 1, []),
             new("T", Start.AddHours(8), Start.AddHours(16), 1, [])],
            [new("S", "private-A"), new("T", "private-B")],
            [new("S", "private-A")], 660),
        0, new() { ["private-D"] = 1 }, "offline");

    private sealed class Fake : IRosterGenerator
    {
        public int Calls;
        public Task<string> GenerateAsync(string[] feedback, CancellationToken ct) =>
            throw new InvalidOperationException();
        public Task<string> ChooseAsync(string prompt, CancellationToken ct)
        {
            Assert.DoesNotContain("private-", prompt);
            return Task.FromResult(++Calls == 1 ? "99" : "0");
        }
    }

    [Fact]
    public async Task CandidateSelectionAndHumanDecisionRemainSeparate()
    {
        var request = Request();
        var proposal = await service.RecommendAsync(request, null, "offline", default);
        Assert.Equal(2, proposal.Candidates.Length);
        Assert.Equal("private-D", proposal.Recommended);
        Assert.Throws<InvalidPlan>(() => service.Review(proposal, new("private-B", "test"), Guid.NewGuid()));
        var audit = service.Review(proposal, new("private-C", "coverage"), Guid.NewGuid());
        Assert.Equal(1, audit.Before);
        Assert.Equal(0, audit.After);
        Assert.Equal("private-A", proposal.Input.Plan.Assignments[0].EmployeeId);
    }

    [Fact]
    public async Task UnknownIndexRetriesWithOnlyNumericInputs()
    {
        var fake = new Fake();
        var result = await service.RecommendAsync(Request() with { Mode = "live" }, fake, "test", default);
        Assert.Equal(2, result.Attempts);
        Assert.Equal("private-C", result.Recommended);
        Assert.Contains("one shift", AgentSpec.Instructions);
        Assert.Contains("660", AgentSpec.DemoPrompt([]));
    }

    [Fact]
    public async Task ImpossibleReplacementSkipsModel()
    {
        var request = Request();
        var fake = new Fake();
        var plan = request.Plan with { Leave = [new("S", "private-C"), new("S", "private-D")] };
        await Assert.ThrowsAsync<InvalidPlan>(() => service.RecommendAsync(
            request with { Mode = "live", Plan = plan }, fake, "test", default));
        Assert.Equal(0, fake.Calls);
    }
}
