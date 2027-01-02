# Markwardt.LiveAi.Files

A small program for applications that use [Markwardt.LiveAi](https://www.nuget.org/packages/Markwardt.LiveAi) with a workspace on another machine or in a container. It does what looks through or moves many files (find, search, recursive listing, copy, deleting folders), in the workspace and in a temporary folder the application chose, where the files are, so that only what the AI gets to see comes to the library. The library starts it; it is of no use by hand.

It needs the .NET runtime 10 or later there, and no network. **Its version has to be that of the library.**

## Getting it into a container

Let the build of the application fetch the package and copy the program out of it:

```xml
<ItemGroup>
  <PackageDownload Include="Markwardt.LiveAi.Files" Version="[4.0.0]" />
  <None Include="$(NuGetPackageRoot)/markwardt.liveai.files/4.0.0/tools/net10.0/any/**" LinkBase="liveai-files" CopyToOutputDirectory="PreserveNewest" />
</ItemGroup>
```

The folder `liveai-files` beside the application then holds the program. Copy it into the image (`COPY liveai-files /opt/liveai`) or mount it read-only, so that nothing is fetched in the container. A NuGet package is a zip file, so its folder `tools/net10.0/any` can be taken out by any other means as well.

Keep it where the AI cannot write. What it answers is treated as untrusted either way.

## Using it

```csharp
prompter.Reconfigure(prompter.Environment with
{
    ToolProcesses = new ContainerStarter(),
    FileToolCommand = "dotnet /opt/liveai/Markwardt.LiveAi.Files.dll"
});
```

The library starts the command through `ToolProcesses` in the workspace folder, as it does the commands of the AI. The starter has to pass on the input as well as the output (`docker exec -i`, for example), and nothing else may write to the output. As for any command, it sets `LIVEAI_TEMP` to where `PromptToolCommand.TempFolder` is there; the program needs it for a temporary folder given with `PromptSessionOptions.TempFolder`.
