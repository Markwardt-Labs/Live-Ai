namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PromptEngineFailureTests
{
    private readonly ClaudeEngine claude = new("claude", "/state");

    private readonly CodexEngine codex = new("codex", TestWorkspaces.Of(Guid.Empty));

    private readonly OpenCodeEngine openCode = new("opencode", [], null, null, new PromptCapabilityContexts());

    private JsonElement Json(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    [Theory]
    [InlineData("""{"api_error_status":401}""", PromptFailureKind.Authentication)]
    [InlineData("""{"api_error_status":429}""", PromptFailureKind.RateLimit)]
    [InlineData("""{"api_error_status":529}""", PromptFailureKind.Overloaded)]
    [InlineData("""{"api_error_status":503}""", PromptFailureKind.Overloaded)]
    [InlineData("""{"terminal_reason":"prompt_too_long","api_error_status":400}""", PromptFailureKind.ContextFull)]
    [InlineData("""{"stop_reason":"refusal"}""", PromptFailureKind.Refused)]
    [InlineData("""{"api_error_status":400}""", PromptFailureKind.InvalidRequest)]
    [InlineData("""{"api_error_status":500}""", PromptFailureKind.Unknown)]
    public void Claude_MapsTheStructuredFieldsOfAFailedResult(string fields, PromptFailureKind kind)
    {
        string line = """{"type":"result","is_error":true,"result":"API Error: rate limit, sign in",""" + fields[1..];

        PromptFailure failure = Assert.Single(claude.Parse(line), output => output.Kind == PromptEngineEventKind.Failed).Cause;

        Assert.Equal((kind, "API Error: rate limit, sign in"), (failure.Kind, failure.Message));
    }

    [Theory]
    [InlineData("429", PromptFailureKind.RateLimit, true)]
    [InlineData("401", PromptFailureKind.Authentication, false)]
    [InlineData("529", PromptFailureKind.Overloaded, true)]
    [InlineData("503", PromptFailureKind.Overloaded, true)]
    [InlineData("null", PromptFailureKind.Connection, true)]
    public void Claude_ReportsARetry(string status, PromptFailureKind kind, bool retryable)
    {
        PromptEngineEvent output = Assert.Single(claude.Parse($$"""{"type":"system","subtype":"api_retry","attempt":2,"max_retries":10,"retry_delay_ms":1500,"error_status":{{status}},"error":"some"}"""));

        PromptRetryEvent retry = Assert.IsType<PromptRetryEvent>(output.Event);
        Assert.Equal((2, 10, TimeSpan.FromSeconds(1.5), kind, retryable), (retry.Attempt, retry.MostAttempts, retry.Delay, retry.Failure.Kind, retry.Failure.IsRetryable));
    }

    [Fact]
    public void Claude_ReportsThatAnotherModelAnswers()
    {
        PromptEngineEvent refusal = Assert.Single(claude.Parse("""{"type":"system","subtype":"model_refusal_fallback","original_model":"a","fallback_model":"b","scope":"session"}"""));
        PromptEngineEvent restriction = Assert.Single(claude.Parse("""{"type":"system","subtype":"informational","model_restriction":{"requested_model":"a","effective_model":"c"}}"""));

        Assert.Equal(new PromptModelChangedEvent { From = "a", To = "b", Reason = "refusal" }, refusal.Event);
        Assert.Equal(new PromptModelChangedEvent { From = "a", To = "c", Reason = "restriction" }, restriction.Event);
        Assert.Empty(claude.Parse("""{"type":"system","subtype":"model_refusal_fallback","original_model":"a","fallback_model":"b","scope":"local"}"""));
    }

    [Theory]
    [InlineData("""{"type":"assistant","is_api_error_message":true,"message":{"content":[{"type":"text","text":"API Error"}]}}""")]
    [InlineData("""{"type":"assistant","local_command_source":"<local-command-stderr>Error</local-command-stderr>","message":{"content":[{"type":"text","text":"Error"}]}}""")]
    public void Claude_LeavesOutAnErrorWordedAsAMessage(string line)
        => Assert.DoesNotContain(claude.Parse(line), output => output.Kind == PromptEngineEventKind.Reply);

    [Theory]
    [InlineData("\"usageLimitExceeded\"", PromptFailureKind.UsageLimit)]
    [InlineData("\"rateLimitExceeded\"", PromptFailureKind.RateLimit)]
    [InlineData("\"serverOverloaded\"", PromptFailureKind.Overloaded)]
    [InlineData("\"contextWindowExceeded\"", PromptFailureKind.ContextFull)]
    [InlineData("\"unauthorized\"", PromptFailureKind.Authentication)]
    [InlineData("\"badRequest\"", PromptFailureKind.InvalidRequest)]
    [InlineData("\"cyberPolicy\"", PromptFailureKind.Refused)]
    [InlineData("\"other\"", PromptFailureKind.Unknown)]
    [InlineData("""{"httpConnectionFailed":{"httpStatusCode":null}}""", PromptFailureKind.Connection)]
    [InlineData("""{"responseStreamDisconnected":{"httpStatusCode":401}}""", PromptFailureKind.Authentication)]
    [InlineData("""{"responseStreamConnectionFailed":{"httpStatusCode":500}}""", PromptFailureKind.Unknown)]
    [InlineData("""{"responseTooManyFailedAttempts":{"httpStatusCode":429}}""", PromptFailureKind.RateLimit)]
    [InlineData("""{"responseTooManyFailedAttempts":{"httpStatusCode":null}}""", PromptFailureKind.Unknown)]
    public void Codex_MapsTheNameOfAnError(string info, PromptFailureKind kind)
    {
        PromptFailure failure = codex.Failure(Json("""{"error":{"message":"{\"error\":{\"message\":\"inner\"}}","codexErrorInfo":""" + info + "}}"));

        Assert.Equal((kind, "inner"), (failure.Kind, failure.Message));
    }

    [Fact]
    public void Codex_TellsWhenAUsageLimitResetsFromTheLatestLimits()
    {
        codex.Read("account/rateLimits/updated", Json("""{"rateLimits":{"primary":{"usedPercent":100,"windowDurationMins":300,"resetsAt":1795542194},"secondary":{"usedPercent":40,"windowDurationMins":10080,"resetsAt":1796000000}}}"""), null);

        PromptFailure failure = codex.Failure(Json("""{"error":{"message":"limit","codexErrorInfo":"usageLimitExceeded"}}"""));

        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1795542194), failure.ResetsAt);
    }

    [Fact]
    public void Codex_ReportsARetryAndThatAnotherModelAnswers()
    {
        PromptRetryEvent retry = Assert.IsType<PromptRetryEvent>(Assert.Single(codex.Read("error", Json("""{"turnId":"t","willRetry":true,"error":{"message":"Reconnecting... 1/5","codexErrorInfo":{"responseStreamDisconnected":{"httpStatusCode":null}},"additionalDetails":"connection reset"}}"""), "t")).Event);
        PromptEngineEvent rerouted = Assert.Single(codex.Read("model/rerouted", Json("""{"turnId":"t","fromModel":"a","toModel":"b","reason":"highRiskCyberActivity"}"""), "t"));

        Assert.Equal(("connection reset", PromptFailureKind.Connection), (retry.Failure.Message, retry.Failure.Kind));
        Assert.Equal(new PromptModelChangedEvent { From = "a", To = "b", Reason = "highRiskCyberActivity" }, rerouted.Event);
    }

    [Theory]
    [InlineData("provider.quota", 429, PromptFailureKind.UsageLimit)]
    [InlineData("provider.quota", 402, PromptFailureKind.Unknown)]
    [InlineData("provider.rate-limit", 429, PromptFailureKind.RateLimit)]
    [InlineData("provider.auth", 401, PromptFailureKind.Authentication)]
    [InlineData("provider.invalid-request", 400, PromptFailureKind.InvalidRequest)]
    [InlineData("provider.content-filter", 400, PromptFailureKind.Refused)]
    [InlineData("provider.transport", 0, PromptFailureKind.Connection)]
    [InlineData("provider.free-limit", 429, PromptFailureKind.Unknown)]
    [InlineData("provider.internal", 503, PromptFailureKind.Overloaded)]
    [InlineData("provider.internal", 500, PromptFailureKind.Unknown)]
    public void OpenCode_MapsTheTypeThenTheStatusOfAnError(string type, int status, PromptFailureKind kind)
        => Assert.Equal(kind, openCode.Failure(Json($$$$"""{"error":{"type":"{{{{type}}}}","message":"no","status":{{{{status}}}}}}""")).Kind);

    [Fact]
    public void OpenCode_TellsWhenAUsageLimitResetsFromTheResponse()
    {
        PromptFailure failure = openCode.Failure(Json("""{"error":{"type":"provider.quota","message":"no","status":429,"response":{"body":"{\"error\":{\"resets_at\":1795542194}}"}}}"""));

        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1795542194), failure.ResetsAt);
    }
}
