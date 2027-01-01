namespace Markwardt.LiveAi.Tests;

public sealed class DocumentationExampleTests
{
    private static readonly string[] documents = ["README.md", "Docs/Usage.md", "Docs/Api.md"];

    // What the examples leave to the reader: the objects they talk about without making them, and the reader's own types.
    private static readonly string surroundings = """
        global using System;
        global using System.Collections.Generic;
        global using System.IO;
        global using System.Linq;
        global using System.Text.Json;
        global using System.Text.Json.Serialization;
        global using System.Text.Json.Serialization.Metadata;
        global using System.Threading;
        global using System.Threading.Tasks;
        global using Markwardt.LiveAi;
        global using Microsoft.Extensions.Logging;
        global using Xunit;

        public abstract class Surroundings
        {
            protected Prompter prompter = null!;
            protected IPromptSession session = null!;
            protected IPromptSession project = null!;
            protected Customers customers = null!;
            protected string apiKey = null!;
            protected Game game = null!;
            protected SynchronizationContext mainThread = null!;
        }

        public sealed class Game
        {
            public Task<byte[]> Capture(CancellationToken cancellation) => throw new NotSupportedException();
        }

        // What the source generator adds.
        internal sealed partial class AppJson() : JsonSerializerContext(null)
        {
            public static AppJson Default => throw new NotSupportedException();

            public JsonTypeInfo<ReviewRequest> ReviewRequest => throw new NotSupportedException();

            public JsonTypeInfo<Review> Review => throw new NotSupportedException();

            protected override JsonSerializerOptions? GeneratedSerializerOptions => null;

            public override JsonTypeInfo? GetTypeInfo(Type type) => null;
        }

        public sealed class Customers
        {
            public Task<Customer> Find(string name, CancellationToken cancellation) => throw new NotSupportedException();
        }

        public sealed class MySearch(string key) : IPromptSearch
        {
            public string Key => key;

            public Task<IReadOnlyList<PromptSearchResult>> Search(string query, CancellationToken cancellation = default) => throw new NotSupportedException();
        }

        public sealed class Reviewer(IPrompter prompter)
        {
            public Task<Review> Review(string code) => throw new NotSupportedException($"{prompter}{code}");
        }
        """;

    private static readonly CSharpParseOptions options = new(LanguageVersion.Latest);

    private static readonly Lazy<IReadOnlyList<MetadataReference>> references = new(() =>
        [.. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Append(typeof(IPrompter).Assembly.Location).Append(typeof(FactAttribute).Assembly.Location).Append(typeof(Assert).Assembly.Location).DistinctBy(Path.GetFileName).Select(path => MetadataReference.CreateFromFile(path))]);

    public static TheoryData<string, int> Examples
    {
        get
        {
            TheoryData<string, int> found = [];

            foreach (string document in documents)
            {
                foreach ((int line, _) in Read(document))
                {
                    found.Add(document, line);
                }
            }

            return found;
        }
    }

    [Theory]
    [MemberData(nameof(Examples))]
    public void Compiles(string document, int line)
    {
        IReadOnlyList<(int Line, string Code)> examples = Read(document);
        CompilationUnitSyntax example = Parse(document, examples.Single(candidate => candidate.Line == line));
        List<MemberDeclarationSyntax> types = [.. Types(example)];

        // A type that was shown once is used by the other examples.
        foreach (BaseTypeDeclarationSyntax shown in documents.SelectMany(file => Read(file).SelectMany(other => Types(Parse(file, other)))).Cast<BaseTypeDeclarationSyntax>())
        {
            if (types.Cast<BaseTypeDeclarationSyntax>().All(known => known.Identifier.Text != shown.Identifier.Text))
            {
                types.Add(shown);
            }
        }

        string usings = string.Join('\n', example.Usings.Select(directive => directive.ToFullString()));
        string statements = string.Concat(example.Members.Where(member => member is not (BaseTypeDeclarationSyntax or MethodDeclarationSyntax)).Select(Placed));
        string members = string.Concat(example.Members.OfType<MethodDeclarationSyntax>().Select(Placed));
        string source = $"{usings}\npublic sealed class Example : Surroundings\n{{\npublic async Task Run()\n{{\nawait Task.Yield();\n{statements}\n}}\n{members}\n}}\n{string.Concat(types.Select(Placed))}";

        CSharpCompilation compilation = CSharpCompilation.Create("Example", [CSharpSyntaxTree.ParseText(surroundings, options), CSharpSyntaxTree.ParseText(source, options)], references.Value, new(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        IEnumerable<string> problems = compilation.GetDiagnostics().Where(problem => problem.Severity == DiagnosticSeverity.Error).Select(problem => $"{problem.Location.GetMappedLineSpan().Path}:{problem.Location.GetMappedLineSpan().StartLinePosition.Line + 1}: {problem.GetMessage(CultureInfo.InvariantCulture)}");

        Assert.Empty(problems);
    }

    private static string Placed(MemberDeclarationSyntax member)
    {
        FileLinePositionSpan place = member.SyntaxTree.GetLineSpan(member.FullSpan);
        return $"\n#line {place.StartLinePosition.Line + 1} \"{place.Path}\"\n{member.ToFullString()}\n#line default\n";
    }

    private static IEnumerable<MemberDeclarationSyntax> Types(CompilationUnitSyntax example)
        => example.Members.OfType<BaseTypeDeclarationSyntax>();

    // The lines before the example are left empty, so that a position in the example is one in the document. Only a script may have a method with attributes, as a test is.
    private static CompilationUnitSyntax Parse(string document, (int Line, string Code) example)
        => (CompilationUnitSyntax)CSharpSyntaxTree.ParseText(new string('\n', example.Line) + example.Code, example.Code.Contains("[Fact]", StringComparison.Ordinal) ? options.WithKind(SourceCodeKind.Script) : options, document).GetRoot();

    private static IReadOnlyList<(int Line, string Code)> Read(string document)
    {
        List<(int Line, string Code)> found = [];
        StringBuilder? code = null;
        int start = 0;
        int number = 0;

        foreach (string line in File.ReadLines(Path.Combine(Root(), document)))
        {
            number++;

            if (code is null && line == "```csharp")
            {
                code = new StringBuilder();
                start = number;
            }
            else if (code is not null && line == "```")
            {
                found.Add((start, code.ToString()));
                code = null;
            }
            else
            {
                code?.AppendLine(line);
            }
        }

        return found;
    }

    private static string Root([CallerFilePath] string file = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", "..", ".."));
}
