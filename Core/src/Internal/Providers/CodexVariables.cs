namespace Markwardt.LiveAi;

/// <summary>
/// What Codex does not take over: keys, sign ins that bill an API, and addresses. <c>CODEX_ACCESS_TOKEN</c> is kept, as it signs in to a ChatGPT plan.
/// </summary>
internal sealed class CodexVariables() : ToolVariables("CODEX_API_KEY", "OPENAI_API_KEY", "OPENAI_BASE_URL", "OPENAI_FEDERATION_RULE_ID", "OPENAI_IDENTITY_TOKEN_FILE", "OPENAI_IDENTITY_TOKEN_SOURCE");
