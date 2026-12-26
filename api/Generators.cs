using Microsoft.Extensions.AI;
using OpenAI.Chat;
using Microsoft.Agents.AI;
using OpenAI;
using System.Text.Json;

public static class AgentSpec
{
    public static readonly string Instructions = Load();
    private static string Load()
    {
        using var stream = typeof(AgentSpec).Assembly.GetManifestResourceStream("AI_SPEC.md")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public static string DemoPrompt(string[] feedback) =>
        "Full demo roster. Shift ids use day-shift. " +
        JsonSerializer.Serialize(new { plan = Roster.Demo, feedback });
}

public interface IRosterGenerator
{
    Task<string> ChooseAsync(string prompt, CancellationToken ct);
    Task<string> GenerateAsync(string[] feedback, CancellationToken ct);
}

public sealed class ModelGenerator(IConfiguration config) : IRosterGenerator
{
    private readonly ChatClientAgent agent = new(
        new OpenAIClient(config["OPENAI_API_KEY"]!)
            .GetChatClient(config["MODEL"] ?? "gpt-4.1-mini").AsIChatClient(),
        instructions: AgentSpec.Instructions);

    public Task<string> GenerateAsync(string[] feedback, CancellationToken ct) =>
        ChooseAsync(AgentSpec.DemoPrompt(feedback), ct);

    public async Task<string> ChooseAsync(string prompt, CancellationToken ct)
    {
        var answer = await agent.RunAsync(prompt, cancellationToken: ct);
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
