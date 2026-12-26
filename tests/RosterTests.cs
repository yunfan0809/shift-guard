using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
public class RosterTests {
 private readonly Roster reviewer = new(new ScheduleValidator([new DailyLimit(), new RestRule()]));
 private static async Task<string> Session(HttpClient client)
 {
     var response = await client.PostAsync("/api/session", null);
     return (await response.Content.ReadFromJsonAsync<Dictionary<string,string>>())!["token"];
 }
 [Theory]
 [InlineData("{")]
 [InlineData("[]")]
 [InlineData("[null,null,null,null]")]
 [InlineData("{}")]
 public void Invalid(string raw)=>Assert.Null(reviewer.Check(raw).rows);
 [Theory]
 [InlineData("Aya","Aya","Kai","Bo","超過")]
 [InlineData("Aya","Bo","Bo","Kai","請假")]
 [InlineData("Bo","Aya","Aya","Kai","休息")]
 [InlineData("Eva","Bo","Kai","Aya","名單")]
 public void Rules(string a,string b,string c,string d,string reason)=>
    Assert.Contains(reviewer.Check(Replay.Sample(a,b,c,d)).errors,e=>e.Message.Contains(reason));
 [Fact] public async Task Feedback(){
    var good=Replay.Sample("Aya","Bo","Kai","Aya");
    Assert.Null(reviewer.Check(good.Replace("PM","AM")).rows);
    Assert.Null(reviewer.Check(good.Replace("{","{\"extra\":1,")).rows);
    var res=await reviewer.ReviewAsync((_,errors)=>Task.FromResult(errors.Length==0?"{":good));
    Assert.NotNull(res.schedule);
    Assert.Equal(2,res.trace.Count);
    var stop=await reviewer.ReviewAsync((_,_)=>Task.FromResult("[]"));
    Assert.Null(stop.schedule);
    Assert.Equal(3,stop.trace.Count);
 }
 [Fact] public async Task HistoryIsPrivate(){
    await using var factory=new WebApplicationFactory<Program>();
    var c=factory.CreateClient();
    Assert.Equal(HttpStatusCode.Unauthorized,(await c.GetAsync("/api/reviews")).StatusCode);
    c.DefaultRequestHeaders.Authorization = new("Bearer", Guid.NewGuid().ToString());
    Assert.Equal(HttpStatusCode.Unauthorized,(await c.GetAsync("/api/reviews")).StatusCode);
    c.DefaultRequestHeaders.Authorization=new("Bearer",await Session(c));
    Assert.Equal(HttpStatusCode.BadRequest,(await c.PostAsJsonAsync("/api/reviews",new ReviewInput("invalid",""))).StatusCode);
    (await c.PostAsJsonAsync("/api/reviews",new ReviewInput("repair","[]"))).EnsureSuccessStatusCode();
    Assert.Contains("Aya",await c.GetStringAsync("/api/reviews"));
    c.DefaultRequestHeaders.Authorization=new("Bearer",await Session(c));
    Assert.Equal("[]",await c.GetStringAsync("/api/reviews"));
 }
}
