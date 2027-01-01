namespace Markwardt.LiveAi;

/// <summary>
/// Reads the arguments of the library's own tools.
/// </summary>
[JsonSerializable(typeof(EverydayTools.AskInput))]
[JsonSerializable(typeof(EverydayTools.TimeInput))]
[JsonSerializable(typeof(EverydayTools.ToolSearchInput))]
[JsonSerializable(typeof(FileTools.DirectoryInput))]
[JsonSerializable(typeof(FileTools.FindInput))]
[JsonSerializable(typeof(FileTools.SearchInput))]
[JsonSerializable(typeof(FileTools.ReadInput))]
[JsonSerializable(typeof(FileTools.WriteInput))]
[JsonSerializable(typeof(FileTools.EditInput))]
[JsonSerializable(typeof(FileTools.PathInput))]
[JsonSerializable(typeof(FileTools.MoveInput))]
[JsonSerializable(typeof(FileTools.DiffInput))]
[JsonSerializable(typeof(ImageTools.ImageInput))]
[JsonSerializable(typeof(PromptAnswers.RespondInput))]
[JsonSerializable(typeof(ShellTools.ShellInput))]
[JsonSerializable(typeof(TaskTools.DelegateInput))]
[JsonSerializable(typeof(TaskTools.TaskOutputInput))]
[JsonSerializable(typeof(TaskTools.TaskStopInput))]
[JsonSerializable(typeof(TaskTools.TaskWaitInput))]
[JsonSerializable(typeof(WebTools.DownloadInput))]
[JsonSerializable(typeof(WebTools.FetchInput))]
[JsonSerializable(typeof(WebTools.WebSearchInput))]
internal sealed partial class ToolJson : JsonSerializerContext;
