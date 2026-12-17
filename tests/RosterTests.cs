using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
public class RosterTests {
 [Theory]
 [InlineData("{")]
 [InlineData("[]")]
 [InlineData("[null,null,null,null]")]
 [InlineData("{}")]
 public void Invalid(string raw)=>Assert.Null(Roster.Check(raw).rows);
 [Theory]
 [InlineData("Aya","Aya","Kai","Bo","超過")]
 [InlineData("Aya","Bo","Bo","Kai","請假")]
 [InlineData("Bo","Aya","Aya","Kai","休息")]
 [InlineData("Eva","Bo","Kai","Aya","名單")]
 public void Rules(string a,string b,string c,string d,string reason)=>
    Assert.Contains(Roster.Check(Roster.Sample(a,b,c,d)).errors,e=>e.Contains(reason));
 [Fact] public async Task Feedback(){
    var good=Roster.Sample("Aya","Bo","Kai","Aya");
    Assert.Null(Roster.Check(good.Replace("PM","AM")).rows);
    Assert.Null(Roster.Check(good.Replace("{","{\"extra\":1,")).rows);
    var res=await Roster.Review((_,errors)=>Task.FromResult(errors.Length==0?"{":good));
    Assert.NotNull(res.schedule);
    Assert.Equal(2,res.trace.Count);
    var stop=await Roster.Review((_,_)=>Task.FromResult("[]"));
    Assert.Null(stop.schedule);
    Assert.Equal(3,stop.trace.Count);
 }
 [Fact] public async Task HistoryIsPrivate(){
    await using var factory=new WebApplicationFactory<Program>();
    var c=factory.CreateClient();
    Assert.Equal(HttpStatusCode.Unauthorized,(await c.GetAsync("/api/reviews")).StatusCode);
    c.DefaultRequestHeaders.Authorization=new("Bearer",Guid.NewGuid().ToString());
    Assert.Equal(HttpStatusCode.BadRequest,(await c.PostAsJsonAsync("/api/reviews",new ReviewInput("invalid",""))).StatusCode);
    (await c.PostAsJsonAsync("/api/reviews",new ReviewInput("repair","[]"))).EnsureSuccessStatusCode();
    Assert.Contains("Aya",await c.GetStringAsync("/api/reviews"));
    c.DefaultRequestHeaders.Authorization=new("Bearer",Guid.NewGuid().ToString());
    Assert.Equal("[]",await c.GetStringAsync("/api/reviews"));
 }
}
