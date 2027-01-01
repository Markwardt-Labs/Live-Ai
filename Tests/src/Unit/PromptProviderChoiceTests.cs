namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PromptProviderChoiceTests
{
    private readonly PromptProviderChoice choice = new()
    {
        Provider = PromptProvider.Codex,
        Claude = new PromptProviderFields { Account = "/accounts/one", ApiKey = "sk-ant-secret", Model = PromptModelTarget.Named("opus", "5.6"), Effort = PromptEffortTarget.Named("xhigh") },
        Codex = new PromptProviderFields { ApiKey = "sk-secret", Address = new Uri("https://proxy.test/v1"), Model = PromptCapability.Strong, Effort = PromptEffort.Low },
        Copilot = new PromptProviderFields { ApiKey = "gho-secret" },
        Local = new PromptProviderFields { Address = new Uri("http://box:11434/v1"), Model = PromptModelTarget.Named("gemma4:26b") }
    };

    [Fact]
    public void ToSetup_IsThatOfTheChosenProviderWithItsOwnFields()
    {
        Assert.Equal(new ClaudeSetup { WorkspacePath = "/work", Account = "/accounts/one", ApiKey = "sk-ant-secret" }, (choice with { Provider = PromptProvider.Claude }).ToSetup("/work"));
        Assert.Equal(new CodexSetup { ApiKey = "sk-secret", BaseUrl = new Uri("https://proxy.test/v1") }, choice.ToSetup());
        Assert.Equal(new CopilotSetup { WorkspacePath = "/work", ApiKey = "gho-secret" }, (choice with { Provider = PromptProvider.Copilot }).ToSetup("/work"));
        Assert.Equal(new LocalSetup { Server = new Uri("http://box:11434/v1"), Model = "gemma4:26b" }, (choice with { Provider = PromptProvider.Local }).ToSetup());
    }

    [Fact]
    public void ToOptions_HasTheModelAndTheEffortButNotTheModelOfAServerWhichIsInItsSetup()
    {
        PromptSessionOptions options = choice.ToOptions();

        Assert.Equal((PromptModelTarget.Capable(PromptCapability.Strong), PromptEffortTarget.At(PromptEffort.Low)), (options.Model, options.Effort));
        Assert.Equal(new PromptSessionOptions(), (choice with { Provider = PromptProvider.Local }).ToOptions());
    }

    [Fact]
    public void ABlankField_CountsAsNotSet()
    {
        PromptProviderChoice blank = new PromptProviderChoice().With(PromptProvider.Claude, new PromptProviderFields { Account = " ", ApiKey = string.Empty });

        Assert.Equal(new ClaudeSetup(), blank.ToSetup());
    }

    [Fact]
    public void AnotherProvider_KeepsTheFieldsOfTheOneThatWasChosen()
    {
        PromptProviderChoice changed = (choice with { Provider = PromptProvider.Claude }).With(PromptProvider.Claude, new PromptProviderFields { ApiKey = "other" });

        Assert.Equal("other", changed.Current.ApiKey);
        Assert.Equal(choice.Current, (changed with { Provider = PromptProvider.Codex }).Current);
        Assert.Throws<ArgumentOutOfRangeException>(() => changed.For((PromptProvider)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => changed.With((PromptProvider)99, new PromptProviderFields()));
    }

    [Fact]
    public void ItComesBackFromJsonAsItWas()
    {
        string json = JsonSerializer.Serialize(choice);

        Assert.Equal(choice, JsonSerializer.Deserialize<PromptProviderChoice>(json));
        Assert.Contains("\"Provider\":\"Codex\"", json, StringComparison.Ordinal);
        Assert.Equal(new PromptProviderChoice(), JsonSerializer.Deserialize<PromptProviderChoice>("{}"));
    }

    [Fact]
    public void Printed_ItHidesTheKeysOfEveryProvider()
    {
        string printed = choice.ToString();

        Assert.DoesNotContain("secret", printed, StringComparison.Ordinal);
        Assert.Contains("ApiKey = ***", printed, StringComparison.Ordinal);
        Assert.Contains("gemma4:26b", printed, StringComparison.Ordinal);
    }
}
