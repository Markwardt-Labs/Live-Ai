namespace Markwardt.LiveAi;

/// <summary>
/// The files of a folder that Copilot keeps its sign-in in: the accounts and which of them is used, and the tokens where they are not in the system's keychain.
/// </summary>
internal interface ICopilotSignInFile
{
    /// <summary>
    /// Has Copilot keep the tokens of a folder in the folder, rather than in the keychain that all folders share.
    /// </summary>
    /// <param name="home">The folder.</param>
    void KeepTokens(string home);

    /// <summary>
    /// Makes an account that was saved the one that is used.
    /// </summary>
    /// <param name="home">The folder.</param>
    /// <param name="login">The account, or <see langword="null" /> for the one that was saved last.</param>
    void Choose(string home, string? login);

    /// <summary>
    /// Removes the accounts and their tokens from a folder.
    /// </summary>
    /// <param name="home">The folder.</param>
    void Remove(string home);

    /// <summary>
    /// Brings the accounts of a folder, and where their tokens are kept, to another one.
    /// </summary>
    /// <param name="home">The folder they are in.</param>
    /// <param name="target">The folder that gets them, which loses the ones it had.</param>
    void Copy(string home, string target);
}

/// <inheritdoc />
internal sealed class CopilotSignInFile : ICopilotSignInFile
{
    private readonly string accounts = "config.json";

    private readonly string settings = "settings.json";

    private readonly string plain = "storeTokenPlaintext";

    /// <inheritdoc />
    public void KeepTokens(string home)
    {
        string path = Path.Combine(home, settings);
        JsonObject written = Read(path) ?? [];
        written[plain] = true;
        Write(path, written);
    }

    /// <inheritdoc />
    public void Choose(string home, string? login)
    {
        string path = Path.Combine(home, accounts);

        if (Read(path) is not { } written || written["loggedInUsers"] is not JsonArray { Count: > 0 } users)
        {
            return;
        }

        written["lastLoggedInUser"] = (users.OfType<JsonObject>().LastOrDefault(user => login is not null && user["login"] is JsonValue name && name.TryGetValue(out string? known) && known == login) ?? users[^1])?.DeepClone();
        Write(path, written);
    }

    /// <inheritdoc />
    public void Remove(string home)
    {
        string path = Path.Combine(home, accounts);

        if (Read(path) is not { } written)
        {
            return;
        }

        foreach (string key in written.Select(entry => entry.Key).Where(IsSignIn).ToArray())
        {
            written.Remove(key);
        }

        Write(path, written);
    }

    /// <inheritdoc />
    public void Copy(string home, string target)
    {
        CopyPlace(Path.Combine(home, settings), Path.Combine(target, settings));
        string source = Path.Combine(home, accounts);
        string path = Path.Combine(target, accounts);

        // No file means no sign in, but one that cannot be read, as while it is written, says nothing.
        if ((File.Exists(source) ? Read(source) : []) is not { } user)
        {
            return;
        }

        JsonObject own = Read(path) ?? [];
        string[] gone = [.. own.Select(entry => entry.Key).Where(key => IsSignIn(key) && !user.ContainsKey(key))];
        bool changed = gone.Length > 0;

        foreach (string key in gone)
        {
            own.Remove(key);
        }

        foreach ((string key, JsonNode? value) in user.Where(entry => IsSignIn(entry.Key)))
        {
            if (!JsonNode.DeepEquals(own[key], value))
            {
                own[key] = value?.DeepClone();
                changed = true;
            }
        }

        if (changed)
        {
            Write(path, own);
        }
    }

    // The only setting that comes along: without it Copilot looks for the tokens in the keychain.
    private void CopyPlace(string source, string target)
    {
        if (Read(source)?[plain] is not JsonValue kept || !kept.TryGetValue(out bool isPlain) || !isPlain)
        {
            File.Delete(target);
        }
        else if (!JsonNode.DeepEquals(Read(target), new JsonObject { [plain] = true }))
        {
            Write(target, new JsonObject { [plain] = true });
        }
    }

    private bool IsSignIn(string key)
        => key is "loggedInUsers" or "lastLoggedInUser" || key.Contains("token", StringComparison.OrdinalIgnoreCase);

    // The file begins with comment lines.
    private JsonObject? Read(string path)
    {
        try
        {
            return File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path), null, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject : null;
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void Write(string path, JsonObject content)
    {
        string made = $"{path}.{Guid.NewGuid():N}";
        FileStreamOptions options = new() { Mode = FileMode.CreateNew, Access = FileAccess.Write };

        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using (StreamWriter writer = new(made, options))
        {
            writer.Write(content.ToJsonString());
        }

        File.Move(made, path, true);
    }
}
