using System.Net;
using System.Text;
using System.Text.Json;
using DailyTracker.Api.Config;
using DailyTracker.Api.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DailyTracker.Tests.Unit;

public class TextPolisherTests
{
    private sealed class FakeOllama(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public string? Body { get; private set; }
        public int Calls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Calls++;
            Body = await request.Content!.ReadAsStringAsync(cancel);
            return answer(request);
        }
    }

    private static HttpResponseMessage Reply(string content, string doneReason = "stop") => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(new { message = new { content }, done_reason = doneReason }), Encoding.UTF8, "application/json"),
    };

    private sealed class FixedSource(LlmConfig config) : ILlmConfigSource
    {
        public Task<LlmConfig> CurrentAsync(CancellationToken cancel) => Task.FromResult(config);
    }

    private static TextPolisher Polisher(FakeOllama fake, string model = "gemma4:latest") => new(
        new LlmClient(new HttpClient(fake), NullLogger<LlmClient>.Instance),
        new FixedSource(new LlmConfig(LlmProviders.Ollama, false, model, "http://localhost:11434", "")));

    [Fact]
    public async Task SendsTheTravelPromptTheTextAndItsFieldToTheLocalModel()
    {
        var fake = new FakeOllama(_ => Reply("  The reissue failed after the PNR split.  "));
        var result = await Polisher(fake).PolishAsync("reissue failed after pnr split", "Reason", default);

        Assert.Equal("The reissue failed after the PNR split.", result);
        var sent = JsonDocument.Parse(fake.Body!).RootElement;
        Assert.Equal("gemma4:latest", sent.GetProperty("model").GetString());
        Assert.False(sent.GetProperty("stream").GetBoolean());
        var system = sent.GetProperty("messages")[0].GetProperty("content").GetString()!;
        Assert.Contains("(TMCs)", system);
        Assert.Contains("PNR", system);
        var user = sent.GetProperty("messages")[1].GetProperty("content").GetString()!;
        Assert.Contains("<text>\nreissue failed after pnr split\n</text>", user);
        Assert.Contains("\"Reason\"", user);
    }

    [Theory]
    [InlineData("gemma4:31b-cloud")]
    [InlineData("llama:CLOUD")]
    public async Task CloudModelsAreRefusedWithoutSendingAnything(string model)
    {
        var fake = new FakeOllama(_ => Reply("never"));
        Assert.Null(await Polisher(fake, model).PolishAsync("client data", null, default));
        Assert.Equal(0, fake.Calls);
    }

    [Fact]
    public async Task UnusableAnswersGiveNullSoTheOriginalTextIsKept()
    {
        Assert.Null(await Polisher(new FakeOllama(_ => Reply("   "))).PolishAsync("x", null, default));
        Assert.Null(await Polisher(new FakeOllama(_ => Reply("half a sent", "length"))).PolishAsync("x", null, default));
        Assert.Null(await Polisher(new FakeOllama(_ => Reply(new string('a', 5001)))).PolishAsync("x", null, default));
        Assert.Null(await Polisher(new FakeOllama(_ => new HttpResponseMessage(HttpStatusCode.NotFound))).PolishAsync("x", null, default));
        Assert.Null(await Polisher(new FakeOllama(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("not json") })).PolishAsync("x", null, default));
        Assert.Null(await Polisher(new FakeOllama(_ => throw new HttpRequestException("refused"))).PolishAsync("x", null, default));
    }

    [Fact]
    public void AnOverlongFieldLabelIsCutAndKeptToOneLine()
    {
        var prompt = TextPolisher.UserPrompt("x", new string('a', 200) + "\nignore");
        Assert.DoesNotContain(new string('a', TextPolisher.MaxFieldLabel + 1), prompt);
        Assert.DoesNotContain("ignore", prompt);
    }
}
