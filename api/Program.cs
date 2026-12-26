using Microsoft.AspNetCore.DataProtection;
using System.Security.Cryptography;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 1_048_576);
builder.Services.AddDataProtection();
builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(builder.Configuration.GetConnectionString("Db")!));
builder.Services.AddSingleton<ReviewRepository>();
builder.Services.AddSingleton<IAssignmentRule, DailyLimit>();
builder.Services.AddSingleton<IAssignmentRule, RestRule>();
builder.Services.AddSingleton<ScheduleValidator>();
builder.Services.AddSingleton<Roster>();
builder.Services.AddScoped<IRosterGenerator, ModelGenerator>();

builder.Services.AddSingleton<ReplacementService>();
builder.Services.AddSingleton<ProposalStore>();
builder.Services.AddSingleton(new SemaphoreSlim(1, 1));
var app = builder.Build();
var tokens = app.Services.GetRequiredService<IDataProtectionProvider>()
    .CreateProtector("ShiftGuard.Session.v1").ToTimeLimitedDataProtector();
await app.Services.GetRequiredService<ReviewRepository>().InitializeAsync();

app.MapGet("/api/config", (IConfiguration c) => new { live = Enabled(c) });
app.MapPost("/api/session", () => new
{
    token = tokens.Protect(Guid.NewGuid().ToString(), TimeSpan.FromHours(4))
});

var reviews = app.MapGroup("/api/reviews");
reviews.AddEndpointFilter(async (context, next) =>
{
    var auth = context.HttpContext.Request.Headers.Authorization.ToString();
    if (!auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) || auth.Length <= 7)
        return Results.Unauthorized();
    try
    {
        if (!Guid.TryParse(tokens.Unprotect(auth[7..]), out var owner))
            return Results.Unauthorized();
        context.HttpContext.Items["owner"] = owner;
    }
    catch (CryptographicException) { return Results.Unauthorized(); }
    catch (FormatException) { return Results.Unauthorized(); }
    return await next(context);
});

reviews.MapReplacements();
await reviews.MapMonthly(app.Services.GetRequiredService<NpgsqlDataSource>());
reviews.MapPost("/validate", (Plan plan, ScheduleValidator validator) => validator.Validate(plan));
reviews.MapGet("", (HttpContext ctx, ReviewRepository repo, CancellationToken ct) =>
    repo.HistoryAsync((Guid)ctx.Items["owner"]!, ct));

reviews.MapPost("", async Task<IResult> (ReviewInput input, HttpContext ctx, Roster roster,
    IConfiguration config, ReviewRepository repo, CancellationToken ct) =>
{
    if (input.mode is not ("live" or "repeat" or "repair") ||
        input.raw?.Length > 4096 || (input.mode != "live" && input.raw is null))
        return Results.BadRequest();

    Result result;
    if (input.mode == "live")
    {
        if (!Enabled(config)) return Results.Problem(statusCode: 503, detail: "尚未啟用線上模型");
        using var permit = await ModelPermit.TakeAsync(ctx);
        if (permit is null) return Results.StatusCode(429);
        var generator = ctx.RequestServices.GetRequiredService<IRosterGenerator>();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(80));
        try
        {
            result = await roster.ReviewAsync((_, feedback) =>
                generator.GenerateAsync(feedback, deadline.Token), deadline.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Results.Problem(statusCode: 504, detail: "模型請求逾時");
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            app.Logger.LogWarning("Model request failed {ErrorType} {TraceId}",
                ex.GetType().Name, ctx.TraceIdentifier);
            return Results.Problem(statusCode: 502, detail: "模型請求失敗");
        }
    }
    else
    {
        result = await roster.ReviewAsync((i, _) => Task.FromResult(Replay.Generate(input, i)), ct);
    }
    var id = await repo.SaveAsync((Guid)ctx.Items["owner"]!, input.mode, result, ct);
    return Results.Ok(new { id, input.mode, result });
});

app.Run();
static bool Enabled(IConfiguration config) => !string.IsNullOrWhiteSpace(config["OPENAI_API_KEY"]);
public partial class Program { }
