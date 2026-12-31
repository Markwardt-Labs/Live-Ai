namespace Markwardt.LiveAi;

/// <summary>
/// Groups the models a tool lists into the models a person picks between, each with its versions.
/// </summary>
internal static class PromptModelCatalog
{
    private static readonly Regex claudeId = new(@"^claude-(?<family>[a-z]+)-(?<major>\d+)(?:-(?<minor>\d{1,2}))?(?:-\d{8})?(?:\[.*\])?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex codexId = new(@"^gpt-(?<version>\d+(?:\.\d+)*)-(?<family>[a-z]+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex copilotVersion = new(@"-(?<number>\d+(?:\.\d+)*)(?=-|$)", RegexOptions.CultureInvariant);

    extension(IReadOnlyList<PromptModel> models)
    {
        /// <summary>
        /// Makes the list of models to pick between. Claude Code's aliases and the families of Codex's models take their versions together, a local server's models stay as they are, and the strongest comes first where the names say which that is.
        /// </summary>
        /// <param name="provider">The tool the models are of.</param>
        /// <returns>The models.</returns>
        public IReadOnlyList<PromptModelChoice> ToChoices(PromptProvider provider)
        {
            List<PromptModel> usable = [.. models.Where(model => model.CallsTools != false)];
            IEnumerable<PromptModelChoice> choices = provider switch
            {
                PromptProvider.Claude => Claude(usable),
                PromptProvider.Codex => Codex(usable),
                PromptProvider.Copilot => Copilot(usable),
                _ => usable.Select(Single)
            };

            return provider == PromptProvider.Local ? [.. choices] : [.. choices.OrderByDescending(choice => choice.Id.CapabilityOf() is { } tier ? (int)tier : -1)];
        }
    }

    extension(IReadOnlyList<PromptModelChoice> choices)
    {
        /// <summary>
        /// Finds the model that a name means: the model of that identifier or name, else the one with a version of that identifier, which then is the version meant.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <returns>The model and the version the name picks, or <see langword="null" /> for the version when it picks none, or <see langword="null" /> when no model has the name.</returns>
        public (PromptModelChoice Choice, PromptModelVersion? Version)? Named(string name)
        {
            if (choices.FirstOrDefault(choice => string.Equals(choice.Id, name, StringComparison.OrdinalIgnoreCase)) is { } named)
            {
                return (named, null);
            }

            // A local model may be named without the provider that serves it.
            if (choices.FirstOrDefault(choice => string.Equals(choice.Name, name, StringComparison.OrdinalIgnoreCase) || choice.Id.EndsWith("/" + name, StringComparison.OrdinalIgnoreCase)) is { } served)
            {
                return (served, null);
            }

            foreach (PromptModelChoice choice in choices)
            {
                if (choice.Versions.FirstOrDefault(version => string.Equals(version.ModelId, name, StringComparison.OrdinalIgnoreCase)) is { } version)
                {
                    return (choice, version);
                }

                if (string.Equals(choice.Latest.ModelId, name, StringComparison.OrdinalIgnoreCase))
                {
                    return (choice, null);
                }
            }

            return null;
        }
    }

    extension(string version)
    {
        /// <summary>
        /// Compares version numbers part by part, so that <c>5.10</c> is newer than <c>5.9</c> and <c>6</c> newer than <c>5.6</c>.
        /// </summary>
        /// <param name="other">The version number to compare with.</param>
        /// <returns>Positive when this one is newer, negative when it is older, zero when they are the same.</returns>
        public int CompareVersion(string other)
        {
            int[] left = Parts(version);
            int[] right = Parts(other);

            for (int index = 0; index < Math.Max(left.Length, right.Length); index++)
            {
                int difference = (index < left.Length ? left[index] : 0).CompareTo(index < right.Length ? right[index] : 0);

                if (difference != 0)
                {
                    return difference;
                }
            }

            return 0;
        }
    }

    private static int[] Parts(string version)
        => [.. version.Split('.').Select(part => int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : 0)];

    private static PromptModelVersion Version(PromptModel model, string? number, string? id = null)
    {
        PromptModelSetting? effort = model.EffortSetting();
        return new PromptModelVersion { ModelId = id ?? model.Id, Number = number, Efforts = effort?.Choices ?? [], DefaultEffort = effort?.Default };
    }

    private static PromptModelChoice Single(PromptModel model)
        => new() { Id = model.Id, Name = string.IsNullOrWhiteSpace(model.Name) ? model.Id : model.Name, Latest = Version(model, null) };

    private static IEnumerable<PromptModelChoice> Claude(IReadOnlyList<PromptModel> models)
    {
        List<PromptModel> aliases = [.. models.Where(model => !model.Id.StartsWith("claude-", StringComparison.OrdinalIgnoreCase))];
        List<(PromptModel Model, string Family, string Number)> pinned = [];
        List<PromptModel> others = [];

        foreach (PromptModel model in models.Except(aliases))
        {
            if (claudeId.Match(model.Id) is { Success: true } match)
            {
                pinned.Add((model, match.Groups["family"].Value.ToLowerInvariant(), Number(match)));
            }
            else
            {
                others.Add(model);
            }
        }

        foreach (PromptModel alias in aliases)
        {
            Match resolved = claudeId.Match(alias.ResolvedId ?? alias.Id);
            string? number = resolved.Success ? Number(resolved) : null;
            List<PromptModelVersion> versions = [.. pinned.Where(entry => string.Equals(entry.Family, alias.Id, StringComparison.OrdinalIgnoreCase) && entry.Number != number).Select(entry => Version(entry.Model, entry.Number))];

            if (number is not null)
            {
                versions.Add(Version(alias, number, alias.ResolvedId ?? alias.Id));
            }

            yield return new PromptModelChoice { Id = alias.Id, Name = PromptDescriptors.Capitalized(alias.Id), Latest = Version(alias, number), Versions = Newest(versions) };
        }

        foreach (IGrouping<string, (PromptModel Model, string Family, string Number)> family in pinned.Where(entry => !aliases.Any(alias => string.Equals(alias.Id, entry.Family, StringComparison.OrdinalIgnoreCase))).GroupBy(entry => entry.Family))
        {
            IReadOnlyList<PromptModelVersion> versions = Newest([.. family.Select(entry => Version(entry.Model, entry.Number))]);
            yield return new PromptModelChoice { Id = family.Key, Name = PromptDescriptors.Capitalized(family.Key), Latest = versions[0], Versions = versions };
        }

        foreach (PromptModel other in others)
        {
            yield return Single(other);
        }
    }

    private static IEnumerable<PromptModelChoice> Codex(IReadOnlyList<PromptModel> models)
    {
        (PromptModel Model, Match Match)[] matched = [.. models.Select(model => (Model: model, Match: codexId.Match(model.Id)))];

        foreach (IGrouping<string, (PromptModel Model, Match Match)> family in matched.Where(entry => entry.Match.Success).GroupBy(entry => entry.Match.Groups["family"].Value.ToLowerInvariant()))
        {
            IReadOnlyList<PromptModelVersion> versions = Newest([.. family.Select(entry => Version(entry.Model, entry.Match.Groups["version"].Value))]);
            yield return new PromptModelChoice { Id = family.Key, Name = PromptDescriptors.Capitalized(family.Key), Latest = versions[0], Versions = versions };
        }

        foreach ((PromptModel model, _) in matched.Where(entry => !entry.Match.Success))
        {
            yield return Single(model);
        }
    }

    // A kind of model is what its name says without the version: claude-sonnet-5.5 and claude-sonnet-5.6 are versions of claude-sonnet.
    private static IEnumerable<PromptModelChoice> Copilot(IReadOnlyList<PromptModel> models)
    {
        (PromptModel Model, Match Match)[] matched = [.. models.Select(model => (Model: model, Match: copilotVersion.Match(model.Id)))];

        foreach (IGrouping<string, (PromptModel Model, Match Match)> family in matched.Where(entry => entry.Match.Success).GroupBy(entry => entry.Model.Id.Remove(entry.Match.Index, entry.Match.Length).ToLowerInvariant()))
        {
            IReadOnlyList<PromptModelVersion> versions = Newest([.. family.Select(entry => Version(entry.Model, entry.Match.Groups["number"].Value))]);
            (PromptModel newest, Match match) = family.First(entry => entry.Model.Id == versions[0].ModelId);
            string name = newest.Name is { } given ? given.Replace($" {match.Groups["number"].Value}", string.Empty, StringComparison.Ordinal).Replace($"-{match.Groups["number"].Value}", string.Empty, StringComparison.Ordinal) : family.Key;
            yield return new PromptModelChoice { Id = family.Key, Name = name, Latest = versions[0], Versions = versions };
        }

        foreach ((PromptModel model, _) in matched.Where(entry => !entry.Match.Success))
        {
            yield return Single(model);
        }
    }

    private static string Number(Match match)
        => match.Groups["minor"].Success ? $"{match.Groups["major"].Value}.{match.Groups["minor"].Value}" : match.Groups["major"].Value;

    private static IReadOnlyList<PromptModelVersion> Newest(IReadOnlyList<PromptModelVersion> versions)
        => [.. versions.OrderByDescending(version => version.Number!, Comparer<string>.Create((left, right) => left.CompareVersion(right))).DistinctBy(version => version.Number)];
}
