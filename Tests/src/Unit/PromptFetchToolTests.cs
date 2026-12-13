namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PromptFetchToolTests
{
    private Func<HttpRequestMessage, HttpResponseMessage> answer = _ => new HttpResponseMessage(HttpStatusCode.NotFound);

    private async Task<string> Run(string json)
    {
        PromptTool tool = new PromptLibraryTools(new Answering(request => answer(request))).CreateFetch();
        return await tool.Handler(JsonDocument.Parse(json).RootElement, CancellationToken.None);
    }

    private HttpResponseMessage Page(string type, string body)
        => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, type) };

    [Theory]
    [InlineData("http://127.0.0.1:1/")]
    [InlineData("http://localhost:1/")]
    [InlineData("http://[::1]:1/")]
    [InlineData("http://[::ffff:127.0.0.1]:1/")]
    [InlineData("http://192.168.1.1/")]
    [InlineData("http://2130706433/")]
    public async Task Run_OfAPublicOnlyTool_RefusesThisComputerAndItsNetwork(string url)
    {
        PromptTool tool = new PromptLibraryTools().CreatePublicFetch();

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => tool.Handler(JsonSerializer.SerializeToElement(new { url }), CancellationToken.None));

        Assert.Contains("may not reach", error.Message);
    }

    [Fact]
    public async Task Run_OfAPublicOnlyTool_RefusesARedirectToAnAddressItMayNotReach()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        Task serving = Task.Run(async () =>
        {
            using TcpClient client = await listener.AcceptTcpClientAsync();
            await using NetworkStream stream = client.GetStream();
            _ = await stream.ReadAsync(new byte[4096]);
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 302 Found\r\nLocation: http://127.0.0.2:{port}/\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"));
        });
        PromptTool tool = new PromptLibraryTools(network: new PublicNetwork(address => address.ToString() == "127.0.0.1")).CreatePublicFetch();

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => tool.Handler(JsonSerializer.SerializeToElement(new { url = $"http://127.0.0.1:{port}/" }), CancellationToken.None));

        await serving;
        Assert.Contains("'127.0.0.2'", error.Message);
    }

    [Theory]
    [InlineData("8.8.8.8", true)]
    [InlineData("2606:4700:4700::1111", true)]
    [InlineData("10.1.2.3", false)]
    [InlineData("172.31.0.1", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("100.64.0.1", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("fd00::1", false)]
    [InlineData("fe80::1", false)]
    [InlineData("64:ff9b::7f00:1", false)]
    [InlineData("2002:7f00:1::", false)]
    public void IsPublic_TellsTheInternetFromWhatIsReserved(string address, bool expected)
        => Assert.Equal(expected, new PublicNetwork().IsPublic(IPAddress.Parse(address)));

    [Fact]
    public async Task Run_ReturnsPlainTextAsItIsAndHtmlReducedToItsReadableText()
    {
        answer = request => request.RequestUri!.AbsolutePath == "/page"
            ? Page("text/html", "<html><head><title>T</title><style>p{}</style></head><body><script>var x=1;</script><h1>Hello</h1><p>a &amp; b</p><!-- c --></body></html>")
            : Page("application/json", """{"a":1}""");

        string html = await Run("""{"url":"https://example.com/page"}""");
        string json = await Run("""{"url":"https://example.com/data"}""");

        Assert.Equal("Hello\na & b", html.Replace("\r", string.Empty).Replace("\n\n", "\n"));
        Assert.Equal("""{"a":1}""", json);
    }

    [Fact]
    public async Task Run_WithRaw_ReturnsHtmlWithItsMarkup()
    {
        answer = _ => Page("text/html", "<h1>Hello</h1>");

        Assert.Equal("<h1>Hello</h1>", await Run("""{"url":"https://example.com/page","raw":true}"""));
        Assert.Equal("Hello", (await Run("""{"url":"https://example.com/page","raw":false}""")).Trim());
    }

    [Fact]
    public async Task Run_OfBinaryContent_PointsAtTheDownloadTool()
    {
        answer = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1]) { Headers = { ContentType = new MediaTypeHeaderValue("image/png") } } };

        InvalidOperationException failure = await Assert.ThrowsAsync<InvalidOperationException>(() => Run("""{"url":"https://example.com/a.png"}"""));

        Assert.Contains("download_url", failure.Message);
    }

    [Fact]
    public async Task Run_ReadsTextInTheCharsetTheServerNamesAndFallsBackToUtf8ForOneItDoesNotKnow()
    {
        answer = request => request.RequestUri!.AbsolutePath == "/latin"
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Encoding.Latin1.GetBytes("caf\u00e9")) { Headers = { ContentType = new MediaTypeHeaderValue("text/plain") { CharSet = "iso-8859-1" } } } }
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Encoding.UTF8.GetBytes("caf\u00e9")) { Headers = { ContentType = new MediaTypeHeaderValue("text/plain") { CharSet = "no-such-charset" } } } };

        Assert.Equal("caf\u00e9", await Run("""{"url":"https://example.com/latin"}"""));
        Assert.Equal("caf\u00e9", await Run("""{"url":"https://example.com/odd"}"""));
    }

    [Fact]
    public async Task Run_ReadsAtMostTwoMegabytesAndDoesNotEndOnABrokenCharacter()
    {
        answer = _ => Page("text/plain", new string('\u00e9', 1_500_000));

        string text = await Run("""{"url":"https://example.com/huge","max_chars":200000}""");

        Assert.DoesNotContain('\uFFFD', text);
        Assert.StartsWith("\u00e9\u00e9", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_ReadsAnyAddressWithoutRestrictionAndFollowsARedirectToOneOnThisMachine()
    {
        List<string> asked = [];
        answer = request =>
        {
            asked.Add(request.RequestUri!.ToString());
            return request.RequestUri.AbsolutePath == "/start"
                ? new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("http://127.0.0.1:8080/secret") } }
                : Page("text/plain", "reached");
        };

        string local = await Run("""{"url":"http://192.168.1.10/admin"}""");
        string redirected = await Run("""{"url":"https://example.com/start"}""");

        Assert.Equal(("reached", "reached"), (local, redirected));
        Assert.Equal(["http://192.168.1.10/admin", "https://example.com/start", "http://127.0.0.1:8080/secret"], asked);
    }

    [Fact]
    public async Task Run_FollowsRedirectsUpToAFewAndGivesUpOnALoopOrAnAddressThatIsNotHttp()
    {
        answer = request => request.RequestUri!.AbsolutePath switch
        {
            "/final" => Page("text/plain", "arrived"),
            "/one" => new HttpResponseMessage(HttpStatusCode.TemporaryRedirect) { Headers = { Location = new Uri("https://example.com/final") } },
            "/ftp" => new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("ftp://example.com/file") } },
            _ => new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("https://example.com/loop") } }
        };

        Assert.Equal("arrived", await Run("""{"url":"https://example.com/one"}"""));
        Assert.Contains("more than", (await Assert.ThrowsAsync<InvalidOperationException>(() => Run("""{"url":"https://example.com/loop"}"""))).Message, StringComparison.Ordinal);
        Assert.Contains("not an http", (await Assert.ThrowsAsync<InvalidOperationException>(() => Run("""{"url":"https://example.com/ftp"}"""))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_CutsLongTextAtTheLimitAndSaysSo()
    {
        answer = _ => Page("text/plain", new string('x', 500));

        string text = await Run("""{"url":"http://example.com/long","max_chars":100}""");

        Assert.StartsWith(new string('x', 100) + "\n[cut after 100 characters; use download_url", text);
    }

    [Theory]
    [InlineData("""{"url":"file:///etc/passwd"}""")]
    [InlineData("""{"url":"nonsense"}""")]
    public async Task Run_RefusesAnythingButAbsoluteWebAddresses(string json)
    {
        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(() => Run(json));

        Assert.Contains("absolute http or https", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_ReportsAnErrorStatusContentThatIsNotTextAndANetworkFailureAsErrorsTheAiCanRead()
    {
        answer = request => request.RequestUri!.AbsolutePath switch
        {
            "/bin" => Page("image/png", "x"),
            "/down" => throw new HttpRequestException("no route"),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound)
        };

        InvalidOperationException missing = await Assert.ThrowsAsync<InvalidOperationException>(() => Run("""{"url":"https://example.com/none"}"""));
        InvalidOperationException binary = await Assert.ThrowsAsync<InvalidOperationException>(() => Run("""{"url":"https://example.com/bin"}"""));
        InvalidOperationException down = await Assert.ThrowsAsync<InvalidOperationException>(() => Run("""{"url":"https://example.com/down"}"""));

        Assert.Contains("404", missing.Message, StringComparison.Ordinal);
        Assert.Contains("not text", binary.Message, StringComparison.Ordinal);
        Assert.Contains("no route", down.Message, StringComparison.Ordinal);
    }
}
