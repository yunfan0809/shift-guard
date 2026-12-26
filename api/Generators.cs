using Microsoft.Extensions.AI;
using OpenAI.Chat;
using Microsoft.Agents.AI;
using OpenAI;
using System.Text.Json;

public interface IRosterGenerator
{
    Task<string> GenerateAsync(string[] feedback, CancellationToken ct);
}

public sealed class ModelGenerator(IConfiguration config) : IRosterGenerator
{
    private readonly ChatClientAgent agent = new(
        new OpenAIClient(config["OPENAI_API_KEY"]!)
            .GetChatClient(config["MODEL"] ?? "gpt-4.1-mini").AsIChatClient(),
        instructions: "Only output a raw JSON array of day (integer 1 or 2), shift (AM or PM), staff (Aya, Bo, Kai). Cover each day and shift once, one shift per person per day. No PM followed by AM. Bo unavailable day 2 AM.");

    public async Task<string> GenerateAsync(string[] feedback, CancellationToken ct)
    {
        var answer = await agent.RunAsync("Generate roster. Correct these violations: " +
            string.Join(", ", feedback), cancellationToken: ct);
        return answer.Text;
    }
}

public static class Replay
{
    public static string Sample(params string[] names) =>
        JsonSerializer.Serialize(names.Select((name, index) =>
            new Slot(index / 2 + 1, index % 2 == 0 ? "AM" : "PM", name)));

    public static string Generate(ReviewInput input, int attempt) => attempt switch
    {
        1 => input.raw!,
        _ when input.mode == "repeat" => input.raw!,
        2 => "{",
        _ => Sample("Aya", "Bo", "Kai", "Aya")
    };
}
