# Request for Live AI: file tools for a workspace on another machine, and read-only sessions

A request from an application that uses Live AI (Dev, a module of Portal, currently on 2.3.2), to be worked into the refactor in `Plans/Plan.md`. The goals matter more than the suggested designs: if the restructuring allows a better way to reach them, take it.

What is said about current behaviour was read from Live AI's working tree in the middle of that refactor, so check it against the code as it is now.

## How Dev uses Live AI

- The AI's files are not on the machine that runs Live AI. They are in a virtual machine, in a container for each change, so that code nobody has read cannot touch the user's computer.
- Commands already run there: Dev implements `IToolProcessStarter`, returns `true` from `Confines` and leaves `IsSystemAccessAllowed` off.
- The file tools run on the host, so Dev mounts the workspace there with `sshfs` (no directory or attribute cache, since the shell changes the same files). It is served from a container that holds only that folder and has no network, so a link the AI makes cannot lead outside.
- Products can be many GB, with many large binary files.

## Goal

**What moves from the workspace to the host is what the AI actually gets to see**, never file contents that a tool only had to look through or pass along. Disk, network and time should follow the size of the answer and of the change, not the size of the workspace.

## Need 1: tools that look through or move many files

Today, over a mount:

- **`search_files`** walks the whole tree and reads every file in full before testing it. A binary file is only recognised by a `\0` after it has been read, and a file over 10 MB has 10 MB read before it is given up. One search of a large product therefore transfers close to the whole product, and the AI searches often.
- **`copy_file`** goes through `IStore.Copy`, so copying a file or folder within the workspace brings it to the host and sends it back. Where the files are, it could be a copy-on-write copy that writes almost nothing.
- **`find_files`** and recursive listing cost one round trip for each folder. No content moves, so this matters less, but it is slow on large trees.

`read_file`, `write_file`, `edit_file`, `view_image` and `diff_files` move only the files the AI asked for, which is fine.

Possible ways, in no order:

1. **The file tools run where the commands run.** Live AI brings a small file tool server that is started through the application's starter and spoken to over its input and output, so no mount is needed at all. This would be the cleanest for Dev, which could drop `sshfs`. It has to work in a container with no network (Dev's image has the .NET SDK), and today a workspace must be a folder that exists on the host (`PromptSessionOpener` checks it, and the engines start in it), which would need an answer.
2. **The application can take over the costly operations** of a workspace (search, find, copy) through an optional interface, while names, descriptions, arguments, limits and output stay the library's. A natural place is the split of `PromptLibraryTools` and its one folder walker (step 30).
3. **The library runs them as its own commands through the starter** for a confined workspace. Least new API, but the regex and glob behaviour has to stay the same as now, and arguments must never be able to become shell syntax.

Step 41 (`IToolProcessStarter.Start` takes a record) and step 55 (the new tool handler with a context) touch the same places, so this is cheapest to do together with them.

## Need 2: read-only sessions

Dev is adding "side chats": questions to the AI about a change that must not alter anything. They read one copy of the files that all side chats on that state share, several sessions at once, so a write would change what another is reading.

Wanted: a session setting, beside `IsShellAllowed` and the like, under which **no tool can change the workspace**: not `write_file`, `edit_file`, `delete_file`, `move_file`, `copy_file` or `download_url` into it, not a generated image, and no built-in tool of a provider. Preferably such tools are not offered at all, so the AI does not try them.

- It holds for helpers and delegated tasks of the session too.
- Session and temporary storage stay writable, and the application's own tools are unaffected.
- It is a setting chosen in advance, not approval of single calls, so it fits the scope rule in `AGENTS.md`.
- With the shell off, this has to leave nothing that can write to the workspace.

Dev can also mount the folder read-only, but then the AI is offered tools that only fail.

## To keep

- The AI's file access cannot leave the workspace, including through links made by commands in it.
- The same tools and behaviour on every provider.
- Cancellation and time limits, also for work done elsewhere.
- Applications whose workspace is an ordinary local folder notice no difference and have nothing new to implement.

## Done when

- Searching a workspace that is elsewhere brings only the matching lines to the host.
- Copying within it moves no file content to the host.
- A read-only session cannot change its workspace with any tool, on any provider.
- Results read the same as they do for a local folder.
