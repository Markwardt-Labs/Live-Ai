#:package Markwardt.ScriptUtilities@0.2.0
#:property TreatWarningsAsErrors=true

// Publishes Scripts/Support/AheadCheck.cs ahead of time (native AOT, trimmed) and runs it, to check that the library
// needs no reflection. Run it by hand from the repository root after changing what the library reads or writes as JSON:
//
//   dotnet run Scripts/Ahead.cs
//
// It needs what .NET needs to compile natively (clang and zlib on Linux), sh and curl, and uses no tool or account.

using Markwardt.ScriptUtilities;

string output = Directory.CreateTempSubdirectory("liveai-ahead-").FullName;

try
{
    return (await Script.Run("dotnet", "publish", Path.Combine("Scripts", "Support", "AheadCheck.cs"), "--output", output)).IsFailure
        || (await Script.Run(Path.Combine(output, "AheadCheck"))).IsFailure ? 1 : 0;
}
finally
{
    Directory.Delete(output, true);
}
