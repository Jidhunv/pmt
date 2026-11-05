using System.Net;
using System.Text;
using System.Text.Json;
using DailyTracker.Api.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DailyTracker.Tests.Unit;

// The shared AI client: each provider's request and reply shapes, the cloud policy, and the address checks.
public class LlmClientTests
{
    private sealed class FakeModel(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public HttpRequestMessage? Request { get; private set; }
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Calls++;
            Request = request;
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancel);
            return answer(request);
        }
    }

    private static HttpResponseMessage Json(object body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"),
    };

    private static LlmClient Client(FakeModel fake) => new(new HttpClient(fake), NullLogger<LlmClient>.Instance);

    private static LlmConfig Cloud(string provider, bool allow, string model = "m-1", string key = "secret-key") => new(
        provider, allow, model,
        provider switch
        {
            LlmProviders.OpenAi => "https://api.openai.com",
            LlmProviders.Anthropic => "https://api.anthropic.com",
            LlmProviders.Gemini => "https://generativelanguage.googleapis.com",
            _ => "https://ifm.example.com",
        },
        key);

    [Theory]
    [InlineData("http://localhost:11434", false)]
    [InlineData("http://10.1.2.3:8080", false)]
    [InlineData("http://192.168.0.5", false)]
    [InlineData("https://api.openai.com", true)]
    [InlineData("https://api.anthropic.com", true)]
    [InlineData("https://example.com", true)]
    public void AddressesOnThisNetworkAreNotCloud(string url, bool cloud)
    {
        Assert.Equal(cloud, LlmPolicy.IsCloud(LlmProviders.Ifm, "m", url));
    }

    [Fact]
    public void AnOllamaCloudModelIsCloudEvenOnTheLocalAddress()
    {
        Assert.True(LlmPolicy.IsCloud(LlmProviders.Ollama, "gemma4:31b-cloud", "http://localhost:11434"));
        Assert.False(LlmPolicy.IsCloud(LlmProviders.Ollama, "gemma4:latest", "http://localhost:11434"));
    }

    [Fact]
    public async Task CloudServiceIsNotCalledUnlessAllowed()
    {
        var fake = new FakeModel(_ => Json(new { }));
        Assert.Null(await Client(fake).CompleteAsync(Cloud(LlmProviders.OpenAi, allow: false), "s", "u", 10, default));
        Assert.Equal(0, fake.Calls);
    }

    [Theory]
    [InlineData("http://api.openai.com")]
    [InlineData("ftp://example.com")]
    [InlineData("https://user:pw@example.com")]
    [InlineData("https://example.com/?x=1")]
    [InlineData("http://169.254.169.254")]
    [InlineData("not a url")]
    public void BadAddressesAreRefused(string url)
    {
        Assert.NotNull(LlmPolicy.ValidateBaseUrl(url));
    }

    [Theory]
    [InlineData("http://localhost:11434")]
    [InlineData("https://api.openai.com")]
    [InlineData("http://192.168.1.20:8000")]
    public void GoodAddressesPass(string url)
    {
        Assert.Null(LlmPolicy.ValidateBaseUrl(url));
    }

    [Fact]
    public async Task OpenAiSendsTheKeyAsABearerTokenAndReadsTheReply()
    {
        var fake = new FakeModel(_ => Json(new { choices = new[] { new { message = new { content = " OK " }, finish_reason = "stop" } } }));
        var reply = await Client(fake).CompleteAsync(Cloud(LlmProviders.OpenAi, allow: true, model: "gpt-x"), "system text", "user text", 50, default);

        Assert.Equal("OK", reply);
        Assert.Equal("https://api.openai.com/v1/chat/completions", fake.Request!.RequestUri!.ToString());
        Assert.Equal("Bearer", fake.Request.Headers.Authorization!.Scheme);
        Assert.Equal("secret-key", fake.Request.Headers.Authorization.Parameter);
        var sent = JsonDocument.Parse(fake.Body!).RootElement;
        Assert.Equal("gpt-x", sent.GetProperty("model").GetString());
        Assert.Equal("user text", sent.GetProperty("messages")[1].GetProperty("content").GetString());
    }

    [Fact]
    public async Task OpenAiAnswerCutOffByLengthIsRefused()
    {
        var fake = new FakeModel(_ => Json(new { choices = new[] { new { message = new { content = "half" }, finish_reason = "length" } } }));
        Assert.Null(await Client(fake).CompleteAsync(Cloud(LlmProviders.OpenAi, allow: true), "s", "u", 5, default));
    }

    [Fact]
    public async Task AnthropicSendsItsOwnHeadersAndReadsTextBlocks()
    {
        var fake = new FakeModel(_ => Json(new
        {
            content = new object[] { new { type = "text", text = "Hello " }, new { type = "text", text = "there" } },
            stop_reason = "end_turn",
        }));
        var reply = await Client(fake).CompleteAsync(Cloud(LlmProviders.Anthropic, allow: true, model: "claude-haiku-5-5"), "sys", "usr", 30, default);

        Assert.Equal("Hello there", reply);
        Assert.Equal("https://api.anthropic.com/v1/messages", fake.Request!.RequestUri!.ToString());
        Assert.Equal("secret-key", fake.Request.Headers.GetValues("x-api-key").Single());
        Assert.Equal("2023-06-01", fake.Request.Headers.GetValues("anthropic-version").Single());
        var sent = JsonDocument.Parse(fake.Body!).RootElement;
        Assert.Equal("sys", sent.GetProperty("system").GetString());
    }

    [Fact]
    public async Task AnthropicStoppedAtTheLimitIsRefused()
    {
        var fake = new FakeModel(_ => Json(new { content = new object[] { new { type = "text", text = "cut" } }, stop_reason = "max_tokens" }));
        Assert.Null(await Client(fake).CompleteAsync(Cloud(LlmProviders.Anthropic, allow: true), "s", "u", 5, default));
    }

    [Fact]
    public async Task GeminiSendsTheKeyInAHeaderAndReadsTheParts()
    {
        var fake = new FakeModel(_ => Json(new
        {
            candidates = new object[] { new { content = new { parts = new object[] { new { text = "Done" } } }, finishReason = "STOP" } },
        }));
        var reply = await Client(fake).CompleteAsync(Cloud(LlmProviders.Gemini, allow: true, model: "gemini-x"), "s", "u", 30, default);

        Assert.Equal("Done", reply);
        Assert.Contains("/v1beta/models/gemini-x:generateContent", fake.Request!.RequestUri!.ToString());
        Assert.Equal("secret-key", fake.Request.Headers.GetValues("x-goog-api-key").Single());
        Assert.DoesNotContain("secret-key", fake.Request.RequestUri!.ToString());
    }

    [Fact]
    public async Task IfmSendsNoKeyWhenNoneIsSaved()
    {
        var fake = new FakeModel(_ => Json(new { choices = new[] { new { message = new { content = "OK" }, finish_reason = "stop" } } }));
        var local = new LlmConfig(LlmProviders.Ifm, false, "ifm-model", "http://192.168.1.50:9000", "");
        Assert.Equal("OK", await Client(fake).CompleteAsync(local, "s", "u", 5, default));
        Assert.Null(fake.Request!.Headers.Authorization);
    }

    [Fact]
    public async Task FailuresGiveNullAndNeverThrow()
    {
        Assert.Null(await Client(new FakeModel(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized)))
            .CompleteAsync(Cloud(LlmProviders.OpenAi, allow: true), "s", "u", 5, default));
        Assert.Null(await Client(new FakeModel(_ => throw new HttpRequestException("refused")))
            .CompleteAsync(Cloud(LlmProviders.Anthropic, allow: true), "s", "u", 5, default));
        Assert.Null(await Client(new FakeModel(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") }))
            .CompleteAsync(Cloud(LlmProviders.Gemini, allow: true), "s", "u", 5, default));
    }
}
