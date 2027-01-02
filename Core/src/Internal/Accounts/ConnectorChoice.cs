namespace Markwardt.LiveAi;

/// <summary>
/// Picks the connectors a setup names out of those an account has.
/// </summary>
internal static class ConnectorChoice
{
    extension(IReadOnlyList<PromptConnector> listed)
    {
        /// <summary>
        /// Finds the connectors that are named.
        /// </summary>
        /// <param name="names">The identifiers or names, where the case of a name does not matter.</param>
        /// <returns>The connectors, each once.</returns>
        /// <exception cref="PromptException">One is not there or cannot be used.</exception>
        public IReadOnlyList<PromptConnector> Choose(IReadOnlyList<string> names)
            => [.. names.Select(name => (listed.FirstOrDefault(connector => connector.Id == name) ?? listed.FirstOrDefault(connector => string.Equals(connector.Name, name, StringComparison.OrdinalIgnoreCase))) switch
            {
                null => throw Missing($"The account has no connector named '{name}'."),
                { IsUsable: false } unusable => throw Missing($"The connector '{unusable.Name}' has to be connected again with the provider."),
                PromptConnector found => found
            }).Distinct()];
    }

    private static PromptException Missing(string message)
        => new(new PromptFailure { Kind = PromptFailureKind.InvalidRequest, Message = message, Code = "connector_missing", IsRetryable = false });
}
