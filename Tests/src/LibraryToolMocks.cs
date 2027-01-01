namespace Markwardt.LiveAi.Tests;

/// <summary>
/// Sets up a mocked <see cref="IPromptLibraryTools" /> with the tools every session is offered.
/// </summary>
internal static class LibraryToolMocks
{
    extension(Mock<IPromptLibraryTools> tools)
    {
        /// <summary>
        /// Names and builds the tools that are offered in every session: the time, the search of tools and the delegation, besides those of the web and for images, and names the places of the session's storage.
        /// </summary>
        public void OfferTheEverydayTools()
        {
            tools.SetupGet(mock => mock.SessionName).Returns(".liveai-session");
            tools.SetupGet(mock => mock.TempName).Returns(".liveai-temp");
            tools.SetupGet(mock => mock.DownloadName).Returns("download_url");
            tools.SetupGet(mock => mock.SearchName).Returns("search_web");
            tools.SetupGet(mock => mock.GenerateImageName).Returns("generate_image");
            tools.SetupGet(mock => mock.TimeName).Returns("current_time");
            tools.SetupGet(mock => mock.ToolSearchName).Returns("tool_search");
            tools.SetupGet(mock => mock.DelegateName).Returns("delegate");
            tools.SetupGet(mock => mock.TaskNames).Returns(["task_wait", "task_output", "task_stop"]);
            tools.Setup(mock => mock.CreateDownload(It.IsAny<IStore>(), It.IsAny<Func<long>>())).Returns(() => Named("download_url"));
            tools.Setup(mock => mock.CreatePublicDownload(It.IsAny<IStore>(), It.IsAny<Func<long>>())).Returns(() => Named("download_url"));
            tools.Setup(mock => mock.CreateFetch()).Returns(() => Named("fetch_url"));
            tools.Setup(mock => mock.CreatePublicFetch()).Returns(() => Named("fetch_url"));
            tools.Setup(mock => mock.CreateImage(It.IsAny<IStore>())).Returns(() => Named("view_image"));
            tools.Setup(mock => mock.CreateSearch(It.IsAny<IPromptSearch?>())).Returns(() => Named("search_web"));
            tools.Setup(mock => mock.CreateTime()).Returns(() => Named("current_time"));
            tools.Setup(mock => mock.CreateToolSearch(It.IsAny<Func<IReadOnlyList<PromptTool>>>())).Returns(() => Named("tool_search"));
            tools.Setup(mock => mock.CreateDelegate(It.IsAny<Func<string, bool, string?, CancellationToken, Task<string>>>(), It.IsAny<IPromptTasks>(), It.IsAny<IReadOnlyList<PromptHelper>>(), It.IsAny<bool>())).Returns(() => Named("delegate"));
        }
    }

    private static PromptTool Named(string name)
        => new() { Name = name, Description = "d", InputSchema = JsonDocument.Parse("""{"type":"object"}""").RootElement, Handler = (_, _) => Task.FromResult<PromptToolResult>("ok") };
}
