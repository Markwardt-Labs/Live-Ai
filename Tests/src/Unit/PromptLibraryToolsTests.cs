namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PromptLibraryToolsTests
{
    private readonly Mock<IFileTools> files = new();

    private readonly Mock<IWebTools> web = new();

    private readonly Mock<IImageTools> images = new();

    private readonly Mock<IShellTools> shell = new();

    private readonly Mock<ITaskTools> following = new();

    private readonly Mock<IEverydayTools> everyday = new();

    private readonly PromptLibraryTools library;

    public PromptLibraryToolsTests()
        => library = new(files.Object, web.Object, images.Object, shell.Object, following.Object, everyday.Object);

    private PromptTool Tool(string name)
        => new() { Name = name, Description = "d", InputSchema = JsonDocument.Parse("""{"type":"object"}""").RootElement, Handler = (_, _) => Task.FromResult<PromptToolResult>("ok") };

    [Fact]
    public void Create_GivesTheToolsOfThePartTheyBelongTo()
    {
        IStore store = new MemoryStore();
        IPromptTasks tasks = new Mock<IPromptTasks>().Object;
        IPromptSearch service = new Mock<IPromptSearch>().Object;
        IPromptImageGenerator generator = new Mock<IPromptImageGenerator>().Object;
        PromptAsker ask = (_, _) => Task.FromResult(new PromptAnswer());
        Func<string, bool, string?, CancellationToken, Task<string>> run = (_, _, _, _) => Task.FromResult("ok");
        Func<IReadOnlyList<PromptTool>> served = () => [];
        Func<long> limit = () => 1;
        files.Setup(mock => mock.Create(store)).Returns([Tool("file")]);
        web.Setup(mock => mock.CreateFetch()).Returns(Tool("fetch"));
        web.Setup(mock => mock.CreatePublicFetch()).Returns(Tool("public fetch"));
        web.Setup(mock => mock.CreateDownload(store, limit)).Returns(Tool("download"));
        web.Setup(mock => mock.CreatePublicDownload(store, limit)).Returns(Tool("public download"));
        web.Setup(mock => mock.CreateSearch(service)).Returns(Tool("search"));
        images.Setup(mock => mock.CreateView(store)).Returns(Tool("view"));
        images.Setup(mock => mock.CreateGenerate(store, generator)).Returns(Tool("generate"));
        shell.Setup(mock => mock.Create("/work", tasks)).Returns(Tool("shell"));
        following.Setup(mock => mock.CreateDelegate(run, tasks, It.IsAny<IReadOnlyList<PromptHelper>>(), true)).Returns(Tool("delegate"));
        following.Setup(mock => mock.CreateFollowing(tasks)).Returns([Tool("follow")]);
        everyday.Setup(mock => mock.CreateAsk(ask)).Returns(Tool("ask"));
        everyday.Setup(mock => mock.CreateTime()).Returns(Tool("time"));
        everyday.Setup(mock => mock.CreateToolSearch(served)).Returns(Tool("tools"));

        PromptTool[] tools =
        [
            .. library.Create(store), library.CreateFetch(), library.CreatePublicFetch(), library.CreateDownload(store, limit), library.CreatePublicDownload(store, limit), library.CreateSearch(service),
            library.CreateImage(store), library.CreateGenerateImage(store, generator), library.CreateShell("/work", tasks), library.CreateDelegate(run, tasks, [], true), .. library.CreateTasks(tasks),
            library.CreateAsk(ask), library.CreateTime(), library.CreateToolSearch(served)
        ];

        Assert.Equal(["file", "fetch", "public fetch", "download", "public download", "search", "view", "generate", "shell", "delegate", "follow", "ask", "time", "tools"], tools.Select(tool => tool.Name));
    }

    [Fact]
    public void Names_AreThoseTheToolsAreBuiltWith()
    {
        PromptLibraryTools own = new();
        IStore store = new MemoryStore();
        IPromptTasks tasks = new PromptTasks();

        Assert.Equal(own.Names, own.Create(store).Select(tool => tool.Name));
        Assert.Equal(own.TaskNames, own.CreateTasks(tasks).Select(tool => tool.Name));
        Assert.Equal(own.ShellName, own.CreateShell("/", tasks).Name);
        Assert.Equal(own.AskName, own.CreateAsk((_, _) => Task.FromResult(new PromptAnswer())).Name);
        Assert.Equal(own.ImageName, own.CreateImage(store).Name);
        Assert.Equal(own.GenerateImageName, own.CreateGenerateImage(store, new Mock<IPromptImageGenerator>().Object).Name);
        Assert.Equal(own.FetchName, own.CreateFetch().Name);
        Assert.Equal(own.DownloadName, own.CreateDownload(store, () => 1).Name);
        Assert.Equal(own.SearchName, own.CreateSearch().Name);
        Assert.Equal(own.TimeName, own.CreateTime().Name);
        Assert.Equal(own.ToolSearchName, own.CreateToolSearch(() => []).Name);
        Assert.Equal(own.DelegateName, own.CreateDelegate((_, _, _, _) => Task.FromResult("ok"), tasks, [], false).Name);
    }
}
