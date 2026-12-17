using System.Text.Json;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton(NpgsqlDataSource.Create(builder.Configuration.GetConnectionString("Db")!));
var app = builder.Build();
var db=app.Services.GetRequiredService<NpgsqlDataSource>();
await using(var init=db.CreateCommand("""
    CREATE TABLE IF NOT EXISTS reviews(
        id uuid PRIMARY KEY, owner uuid NOT NULL, created timestamptz DEFAULT now(),
        mode text NOT NULL, result jsonb NOT NULL
    );
    CREATE INDEX IF NOT EXISTS owner_history ON reviews(owner,created DESC)
    """)) await init.ExecuteNonQueryAsync();

app.MapGet("/api/config", (IConfiguration c)=>new {live=!string.IsNullOrWhiteSpace(c["OPENAI_API_KEY"])});
app.MapPost("/api/session",()=>new {token=Guid.NewGuid()});
var reviews=app.MapGroup("/api/reviews");
reviews.AddEndpointFilter(async (context,next)=>{
    var auth=context.HttpContext.Request.Headers.Authorization.ToString();
    if(!auth.StartsWith("Bearer ")||!Guid.TryParse(auth[7..],out var owner)||owner==Guid.Empty)
        return Results.Unauthorized();
    context.HttpContext.Items["owner"]=owner;
    return await next(context);
});
reviews.MapPost("",async (ReviewInput input,HttpContext ctx,IConfiguration config,CancellationToken ct)=>{
    if(input.mode is not ("live" or "repeat" or "repair") ||
        input.raw?.Length>4096 || (input.mode!="live" && input.raw==null)) return Results.BadRequest();
    if(input.mode=="live"&&string.IsNullOrWhiteSpace(config["OPENAI_API_KEY"]))
        return Results.Problem(statusCode:503,detail:"尚未啟用線上模型");
    Result result;
    try{ result=await Roster.Run(input,config,ct); }
    catch(Exception) when(input.mode=="live"&&!ct.IsCancellationRequested)
    { return Results.Problem(statusCode:502,detail:"模型請求失敗或逾時"); }
    var id=Guid.NewGuid();
    await using var cmd=db.CreateCommand("INSERT INTO reviews(id,owner,mode,result) VALUES ($1,$2,$3,$4::jsonb)");
    cmd.Parameters.AddWithValue(id);
    cmd.Parameters.AddWithValue(ctx.Items["owner"]!);
    cmd.Parameters.AddWithValue(input.mode);
    cmd.Parameters.AddWithValue(JsonSerializer.Serialize(result));
    await cmd.ExecuteNonQueryAsync(ct);
    return Results.Ok(new { id, input.mode, result });
});
reviews.MapGet("",async (HttpContext ctx)=>{
    await using var cmd=db.CreateCommand("SELECT id,mode,result FROM reviews WHERE owner=$1 ORDER BY created DESC LIMIT 10");
    cmd.Parameters.AddWithValue(ctx.Items["owner"]!);
    await using var rows=await cmd.ExecuteReaderAsync();
    var list=new List<object>();
    while(await rows.ReadAsync()) list.Add(new {id=rows.GetGuid(0),mode=rows.GetString(1),result=JsonSerializer.Deserialize<Result>(rows.GetString(2))});
    return list;
});
app.Run();
public partial class Program {}
