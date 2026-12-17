using Microsoft.Extensions.AI;
using OpenAI.Chat;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Agents.AI;
using OpenAI;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record Slot(int day, string shift, string staff);
public record ReviewInput(string mode, string? raw);
public record Step(int number, string raw, string[] errors);
public record Result(Slot[]? schedule, List<Step> trace);
public static class Roster
{
    public static string Sample(params string[] names) =>
        JsonSerializer.Serialize(names.Select((n,i)=>new Slot(i/2+1,i%2==0?"AM":"PM",n)));

    public static (Slot[]? rows,string[] errors) Check(string raw)
    {
        Slot[]? rows;
        try { rows = JsonSerializer.Deserialize<Slot[]>(raw); }
        catch (JsonException) { return (null,["JSON 格式錯誤或欄位不符"]); }
        if (rows is not {Length:4} || rows.Any(r=>r is null || r.day is not (1 or 2)
            || r.shift is not ("AM" or "PM") || r.staff is not ("Aya" or "Bo" or "Kai")))
            return (null,["需四筆有效班次，請檢查日期、班別和名單"]);
        List<string> errors=[];
        if(rows.DistinctBy(r=>(r.day,r.shift)).Count()!=4) errors.Add("班次重複或缺漏");
        if(rows.DistinctBy(r=>(r.day,r.staff)).Count()!=4) errors.Add("同一人一天超過一班");
        if(rows.Contains(new Slot(2,"AM","Bo"))) errors.Add("Bo 第二天早班請假");
        if(rows.Any(r=>r.day==1 && r.shift=="PM" && rows.Contains(new Slot(2,"AM",r.staff))))
            errors.Add("晚班後接早班，休息不足");
        return (errors.Count==0?rows:null,errors.ToArray());
    }

    public static async Task<Result> Review(Func<int,string[],Task<string>> generate)
    {
        List<Step> trace=[];
        string[] feedback=[];
        for(int i=1;i<=3;i++){
            var raw=await generate(i,feedback);
            var (rows,errors)=Check(raw);
            trace.Add(new Step(i,raw,errors));
            if(rows!=null) return new(rows,trace);
            feedback=errors;
        }
        return new(null,trace);
    }

    public static async Task<Result> Run(ReviewInput input, IConfiguration config, CancellationToken ct)
    {
        if(input.mode!="live")
            return await Review((i,_)=>Task.FromResult(i==1||input.mode=="repeat"?input.raw!:
                i==2?"{":Sample("Aya","Bo","Kai","Aya")));
        var client=new OpenAIClient(config["OPENAI_API_KEY"]!).GetChatClient(config["MODEL"]??"gpt-4.1-mini");
        var agent=new ChatClientAgent(client.AsIChatClient(),instructions:"Only output a raw JSON array of day (integer 1 or 2), shift (AM or PM), staff (Aya, Bo, Kai). Cover each day and shift once, one shift per person per day. No PM followed by AM. Bo unavailable day 2 AM.");
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(80));
        return await Review(async (i,errors)=>{
            var answer=await agent.RunAsync("Generate roster. Correct these violations: "+string.Join(", ",errors), cancellationToken:deadline.Token);
            return answer.Text;
        });
    }
}
