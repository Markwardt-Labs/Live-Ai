namespace Markwardt.LiveAi.Tests;

/// <summary>
/// Makes the tool services the tests work with, over an engine of their own choosing.
/// </summary>
internal static class TestServices
{
    extension(IPromptToolService service)
    {
        /// <summary>
        /// Chooses by capability and effort alone.
        /// </summary>
        /// <param name="capability">How capable the model should be.</param>
        /// <param name="effort">How much effort it should put in.</param>
        /// <param name="apiKey">The API key, or <see langword="null" />.</param>
        /// <returns>The model and its settings.</returns>
        public async Task<(PromptModel Model, IReadOnlyDictionary<string, string> Settings)> Select(PromptCapability capability, PromptEffort effort, string? apiKey = null)
        {
            PromptModelSelection selection = await service.Select(new PromptModelRequest { Model = capability, Effort = effort }, apiKey);
            return (selection.Model, selection.Settings);
        }
    }

    /// <summary>
    /// Makes a tool service over an engine, with stored sessions in a folder.
    /// </summary>
    /// <param name="engine">The tool the service drives.</param>
    /// <param name="dataFolder">The folder that holds the stored sessions, or <see langword="null" /> for the usual one.</param>
    /// <param name="logger">The logger the sessions report to, or <see langword="null" /> for none.</param>
    /// <param name="time">The clock the sessions run on, or <see langword="null" /> for the system's.</param>
    /// <returns>The tool service.</returns>
    public static PromptToolService Make(IPromptEngine engine, string? dataFolder = null, ILogger? logger = null, TimeProvider? time = null)
    {
        TimeProvider clock = time ?? TimeProvider.System;
        IPromptSessionStore store = new PromptSessionStore(dataFolder);
        ITurnRunner runner = new TurnRunner();
        IPromptSessionOpener opener = new PromptSessionOpener(store, runner, new PromptToolHost(), new PromptLibraryTools(null, clock), logger, clock);
        return new PromptToolService(engine, store, opener, runner, clock);
    }

    /// <summary>
    /// Makes a prompter that runs every kind of options on one engine, with stored sessions in a folder.
    /// </summary>
    /// <param name="engine">The tool every session runs on.</param>
    /// <param name="dataFolder">The folder that holds the stored sessions.</param>
    /// <returns>The prompter.</returns>
    public static Prompter MakePrompter(IPromptEngine engine, string dataFolder)
        => MakePrompter(_ => engine, dataFolder);

    /// <summary>
    /// Makes a prompter that runs each kind of options on an engine of its own, with stored sessions in a folder.
    /// </summary>
    /// <param name="engines">Makes the engine for options.</param>
    /// <param name="dataFolder">The folder that holds the stored sessions.</param>
    /// <param name="toolHost">Starts the tool servers, or <see langword="null" /> for the usual one.</param>
    /// <param name="time">The clock the sessions run on, or <see langword="null" /> for the system's.</param>
    /// <param name="logger">Gets what the sessions log, or <see langword="null" /> for nobody.</param>
    /// <returns>The prompter.</returns>
    public static Prompter MakePrompter(Func<PromptSetup, IPromptEngine> engines, string dataFolder, IPromptToolHost? toolHost = null, TimeProvider? time = null, ILogger? logger = null)
    {
        TimeProvider clock = time ?? TimeProvider.System;
        IPromptSessionStore store = new PromptSessionStore(dataFolder);
        ITurnRunner runner = new TurnRunner();
        IPromptSessionOpener opener = new PromptSessionOpener(store, runner, toolHost ?? new PromptToolHost(), new PromptLibraryTools(null, clock), logger, clock);
        return new Prompter(store, opener, runner, clock, engines);
    }
}
