namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PublicExceptionTests
{
    private readonly Assembly library = typeof(IPrompter).Assembly;

    // Files fail as the file functions of .NET do, a starter is written by the application, and a fake without a script fails the test that forgot it.
    private readonly Type[] excepted = [typeof(IStore), typeof(StoreExtensions), typeof(PromptAttachment), typeof(PromptAttachmentExtensions), typeof(IToolProcessStarter), typeof(FakePromptSession)];

    [Fact]
    public void TheLibraryHasOneException()
        => Assert.Equal([typeof(PromptException)], library.GetExportedTypes().Where(typeof(Exception).IsAssignableFrom));

    [Fact]
    public void TheDocumentationOfThePublicMembers_NamesNoOtherExceptionThanForArgumentsAndCancelling()
    {
        XDocument documentation = XDocument.Load(Path.ChangeExtension(library.Location, ".xml"));
        string[] allowed = [nameof(PromptException), nameof(ArgumentException), nameof(ArgumentNullException), nameof(ArgumentOutOfRangeException), nameof(OperationCanceledException)];
        (string Member, XElement Element)[] members = [.. documentation.Descendants("member").Select(member => (member.Attribute("name")!.Value, member)).Where(member => IsPublic(member.Value))];

        Assert.Contains(members, member => member.Member.StartsWith("M:Markwardt.LiveAi.IPromptSession.Request", StringComparison.Ordinal));
        Assert.Empty(members.SelectMany(member => member.Element.Descendants().Attributes("cref").Select(named => named.Value.Split('.')[^1]).Where(name => name.EndsWith("Exception", StringComparison.Ordinal) && !allowed.Contains(name)).Select(name => $"{member.Member}: {name}")));
    }

    private bool IsPublic(string member)
    {
        string name = member[2..].Split('(')[0];
        Type? type = null;

        // The type is the longest part of the name that is one; nested ones are written with a dot.
        for (string part = name; type is null && part.Contains('.'); part = part[..part.LastIndexOf('.')])
        {
            type = library.GetType(part) ?? (part.LastIndexOf('.') is int dot and > 0 ? library.GetType($"{part[..dot]}+{part[(dot + 1)..]}") : null);
        }

        // Extension members are in a nested type the compiler makes.
        return type is { IsVisible: true } && !excepted.Any(other => type == other || type.DeclaringType == other);
    }
}
