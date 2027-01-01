namespace Markwardt.LiveAi.Tests.Integration;

[Collection("Processes")]
public sealed class ProcessExtensionsTests
{
    [Fact]
    public async Task CloseInput_WhileAWriteIsStuck_DoesNotThrow()
    {
        using Process process = Process.Start(new ProcessStartInfo("sleep", ["60"]) { RedirectStandardInput = true })!;
        Task stuck = process.StandardInput.WriteAsync(new string('x', 1024 * 1024));

        try
        {
            Assert.False(stuck.IsCompleted);
            process.CloseInput();
        }
        finally
        {
            process.Kill(true);
        }

        await Assert.ThrowsAnyAsync<Exception>(() => stuck);
    }

    [Fact]
    public void CloseInput_WithoutAnInput_DoesNotThrow()
    {
        using Process process = Process.Start("true");

        process.CloseInput();
    }
}
