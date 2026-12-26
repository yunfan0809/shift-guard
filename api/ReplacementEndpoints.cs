public sealed class ModelPermit : IDisposable
{
    private readonly SemaphoreSlim gate;
    private ModelPermit(SemaphoreSlim gate) => this.gate = gate;
    public static async Task<ModelPermit?> TakeAsync(HttpContext ctx)
    {
        var gate = ctx.RequestServices.GetRequiredService<SemaphoreSlim>();
        return await gate.WaitAsync(0, ctx.RequestAborted) ? new ModelPermit(gate) : null;
    }
    public void Dispose() => gate.Release();
}

public static class ReplacementEndpoints
{
    private static Guid Owner(HttpContext ctx) => (Guid)ctx.Items["owner"]!;

    public static void MapReplacements(this RouteGroupBuilder reviews)
    {
        var routes = reviews.MapGroup("/proposals");
        routes.MapGet("", (HttpContext ctx, ProposalStore store, CancellationToken ct) =>
            store.ReadAsync(Owner(ctx), null, ct));
        routes.MapPost("", Create);
        routes.MapPost("/{id:guid}/decision", Decide);
    }

    private static async Task<IResult> Create(ReplacementRequest request, HttpContext ctx,
        ReplacementService service, ProposalStore store, IConfiguration config, CancellationToken ct)
    {
        var live = request.Mode == "live";
        if (live && string.IsNullOrWhiteSpace(config["OPENAI_API_KEY"]))
            return Results.Problem(statusCode: 503, detail: "尚未啟用線上模型");
        using var permit = live ? await ModelPermit.TakeAsync(ctx) : null;
        if (live && permit is null) return Results.StatusCode(429);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(80));
        Proposal proposal;
        try
        {
            proposal = await service.RecommendAsync(request,
                live ? ctx.RequestServices.GetRequiredService<IRosterGenerator>() : null,
                live ? config["MODEL"] ?? "gpt-4.1-mini" : "offline", deadline.Token);
        }
        catch (InvalidPlan e) { return Results.Problem(statusCode: 422, detail: e.Message); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Results.Problem(statusCode: 504, detail: "執行逾時");
        }
        catch (Exception ex) when (live && !ct.IsCancellationRequested)
        {
            ctx.RequestServices.GetRequiredService<ILogger<ReplacementService>>()
                .LogWarning("Recommendation failed {Type} {Trace}", ex.GetType().Name, ctx.TraceIdentifier);
            return Results.Problem(statusCode: 502, detail: "模型請求失敗");
        }
        return Results.Ok(await store.AddAsync(Owner(ctx), proposal, ct));
    }

    private static async Task<IResult> Decide(Guid id, Decision decision, HttpContext ctx,
        ReplacementService service, ProposalStore store, CancellationToken ct)
    {
        var owner = Owner(ctx);
        var saved = (await store.ReadAsync(owner, id, ct)).SingleOrDefault();
        if (saved is null) return Results.NotFound();
        if (saved.Decision != null) return Results.Conflict();
        try
        {
            var audit = service.Review(saved.Original, decision, owner);
            if (!await store.DecideAsync(owner, id, audit, ct)) return Results.Conflict();
            return Results.Ok(saved with { Decision = audit });
        }
        catch (InvalidPlan e) { return Results.Problem(statusCode: 422, detail: e.Message); }
    }
}
