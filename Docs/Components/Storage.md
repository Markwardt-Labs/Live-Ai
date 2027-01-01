# Storage

`StoragePool`, `TieredStore`, `SpoolStream`, `StoredFile`, `SessionTemp` and `SessionTempStore` give a session two places for data besides its workspace. They are named by `PromptStorageNames` and reached by the AI and by `IPromptSession.Workspace` with the same paths. The library creates nothing in a workspace a caller gives it.

| Place | Name | Where it lives | Lasts |
| --- | --- | --- | --- |
| Workspace | relative paths | disk, the folder of the session | until deleted |
| Session storage | `.liveai-session` | memory, spilling to files | the session object |
| Temporary folder | `.liveai-temp` | a real folder outside the workspace, the library's or the application's | the session object, and an entry goes after it was unused for the retention |

Both are mounted into the one path space the file tools see, so copying from one place to another is an operation on paths. The session storage is out of reach of commands, because it is not on disk as files the AI can name, so the AI is told to copy a file out of it before a command uses it. The temporary folder is within their reach.

## Folders the application chooses

`PromptSessionOptions.TempFolder` and `SessionStorageFolder` (and the same on `PromptForkOptions`) put either place in a folder of the application's, such as a mount of the machine the commands run on, outside a workspace that a repository would otherwise pick temporary files up from. They are taken when a session is opened, are not stored, and cannot change while it is open. The library removes what is in them, so `PromptFolderRules` refuses, before anything is made or changed, a folder that is not an existing folder given by a full path (or is a link), that is or holds the top of the file system, the home folder or the system's temporary folder, or that overlaps the workspace, the data folder or the other one, by where links lead; moving the session to a workspace that overlaps one is refused too.

A temporary folder is for one session at a time, since whichever closed first would empty it under the other: a session holds a lock for it until it is closed, and another is refused, in the same program or another of the same user (`ChosenFolderLocks`). The locked file is under the system's temporary folder, named by where the folder is. It is not in the folder, where copying the folder would have to read it, nor in the data folder, which differs between programs. A session storage folder is not guarded, since closing removes only the session's own files.

Removed files cannot be brought back, so the temporary folder also has to be empty, apart from `lost+found` at the top of a file system, unless it holds the mark `.liveai-chosen`. The library writes the mark when the session is opened, writes it again after a command removed it, and deletes it last when the folder was emptied, so a folder that a session left files in (a crash, a file that would not go) is taken again and any other folder with files in it is not. The mark is in the folder, not in the data folder, so it also holds for a program that loads the session with another data folder.

A chosen folder is never made, replaced or removed, since it can be a mount, and nothing is written beside it. A session that could not be opened leaves what is in it. When it is gone, there is no temporary folder (no fallback to the library's own, which commands elsewhere could not reach), or the session storage stays in memory, and that is logged once.

- **Temporary folder:** swept like the library's own, with entries deleted in place, and emptied when the session is closed (a link is removed, not what it leads to).
- **Session storage folder:** takes the files that do not fit in memory. Closing removes the files the library wrote and nothing else, so what a crashed session left there is the application's to remove.

A branch has the library's own folders unless it is given others, which have to be apart from those of the session it comes from. Helpers, and the branch a single request runs in, share the session's.

## Session storage: memory first, files behind it

The session storage is a `TieredStore` of one `StoragePool` per session. A file lives in memory as an immutable byte array or on disk as a file in the session's folder (`<data folder>/<session id>/session`, named by a new GUID). Nobody can tell which: a reader gets a snapshot (memory) or a stream (disk), and a write goes through a `SpoolStream`, which starts in memory and switches to a file when the file passes the memory limit, so one large write never sits in memory at all.

When memory in use passes `PromptStorageSettings.MemoryLimit`, a background worker moves the least recently used file to disk, one at a time, until it is under the limit again. A file that is read at least twice from disk, has been there for ten seconds and fits within three quarters of the budget moves back. The residency and the three quarters are what keep a file near the limit from moving back and forth. The move is an optimization with no effect on content: if the file changed meanwhile, the copy that was made is dropped. If the disk cannot be used (no folder, not writable, held by another session) files simply stay in memory, a failure to write backs the worker off for a minute, and the reason is logged once. The memory limit is therefore a target and not a ceiling.

There is no total limit, only `FileLimit` for one file, which a write over it refuses with an error that says to keep large data in the workspace and which leaves what was there: a file that is replaced keeps its content until the new one is complete, and a new file is gone again. The same goes for a write that is cancelled or fails. Zero for `MemoryLimit` keeps everything on disk; the maximum value never uses files.

One lock (the pool's gate) guards every file of a session, so swapping a file between memory and disk is atomic for every reader. It is held only for bookkeeping, never for I/O. The time of the session's clock (`TimeProvider`) decides every age, so tests control expiry.

## The session's folder on disk

The folder is made on first need, readable by its owner only, and holds a lock file for as long as the pool lives, opened exclusively. Whatever a previous run left in it (the lock is free then) is moved to `removed` beside it when the lock is taken and deleted from there in the background, and a pool that ends deletes it. The lock file goes last, while it is still held, and whoever opened it meanwhile notices that it is no longer the one in the folder and tries again. Sessions that ended without cleaning up (a crash) are found by the first session of a process that touches the data folder, which does not wait for it: it deletes the storage of every session folder whose lock is free, the temporary folder included, and nothing else, so a folder that is not named like a session, or anything in a session's folder that is not storage, is left alone. Deleting a session deletes its storage too. Every folder is deleted also when something in it is read-only (`FolderExtensions`), as module caches are.

## The temporary folder

`.liveai-temp` exists for data that commands produce and read, and for downloads. The library's own is `temp` in the session's folder, so the lock file lies beside it and a command that removes the folder cannot remove the lock. It is made lazily, by a file tool writing into it, the shell starting a command or a download; reading a missing one finds it empty. Every use checks that the folder is there, not that it once was, so one a command removed is made again, and a file or link put in its place is removed (a link is not followed).

When the data folder lies inside the workspace (links resolved), or the session's folder cannot be used (not writable, or held by another live object of the same session), the folder is made under `markwardt.liveai-<user>` in the temporary folder of the system, in a folder of its own with its own lock. That shared folder is only used when it is a real folder of this user. Folders that crashed sessions left there are removed on the same terms as those in the data folder.

The file tools see the folder through `SessionTempStore`, a sandbox on it even when system access is on, so a link in it cannot lead out. Commands get its path in the environment variable `LIVEAI_TEMP`; `TMPDIR` is left alone, since a long path breaks Unix sockets. `IToolProcessStarter` is given the folder, so that a container or virtual machine can mount it and set the variable itself.

Expiry is judged on the session's clock, from what the session observed: the file tools tell the folder which top level entry they use, and a timer (every quarter of the retention, between a second and a minute) looks at every top level entry's signature (count, size, latest write and file access time, to a bounded depth) and counts a change as a use. What a command reads cannot be seen, so while a command runs nothing is removed, and when it ends everything in the folder counts as used at that moment. Neither the look nor the deleting holds the lock of the folder, so a command does not wait for them: what is unused is moved to `removed` under the lock, which is quick, and deleted after. A helper that the AI starts shares the folder of the session that started it; a branch has its own.

## What the AI is told

The guidance gives the places and what each is for, the file limit and the retention, that commands reach the temporary folder as `$LIVEAI_TEMP` and the file tools as `.liveai-temp/`, and the `download_url` tool. These numbers are part of the identity of the tool endpoint, so a change restarts a process that was kept and kept the older text.
