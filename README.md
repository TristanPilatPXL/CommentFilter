# CommentFilter

A Visual Studio extension that lets you hide numbered "path" comments per path, with a checkbox panel. Your files are never modified: only the editor view changes.

Useful when several code paths (for example `LOGIN-01..23`, `REG-01..26`) run through the same files and their step-by-step comments get in each other's way.

## What it hides

C#:

```csharp
//! ===== REG-10: RegistreerAsync: send first name, e-mail and password to the API =====
//?     <- comes from:  link:LoginViewModel.cs:REG-09
//?     -> goes to:     link:ApiAuthService.cs#L233
```

XAML:

```xml
<!-- ! ===== REG-04: the first name field is now visible ===== -->
<!-- ?     <- comes from:  link:LoginViewModel.cs:REG-03 -->
```

- A **header block** is a `//! ===== NAME-nn:` line plus all directly following `//?` lines (XAML: `<!-- ! =====` and `<!-- ?`).
- A **loose line** like `//?  signing in (LOGIN-17): link:...` belongs to the path named in the line.
- The path name is the capital letters before `-number`. Paths are detected automatically.

## Usage

1. Open **View > Other Windows > CommentFilter**.
2. Untick a path to hide its comments in every open editor. Tick it again to show them.
3. **Show all** ticks everything again.
4. Click the arrow next to a path to see its **steps in order** (`LOGIN-01`, `LOGIN-02`, ...). **Double-click** a step to jump to it in the code. If that path was hidden, it is shown again.

Your choices are remembered per solution (or per folder when you open a folder).

Use it together with the **Comment Links** extension: pick one path, read its steps in the panel, and Ctrl+click the `link:` in a step to follow the flow from file to file.

## Privacy and security

- No network access. No processes are started. No reflection or registry access.
- It **reads** `.cs` and `.xaml` files below the open solution folder (skipping `bin`, `obj`, `.git`, `.vs`, `node_modules`, `packages`) to find the path names.
- It **writes** one small text file per solution to `%LOCALAPPDATA%\CommentFilter`, containing the solution path and the unticked path names. Nothing is written to your project or to git.
- Because it only uses editor outlining, it does not change line numbers, so `link:File.cs#L123` links keep working.

## Build

Requires the **Visual Studio extension development** workload.

```
msbuild CommentFilter\CommentFilter.csproj -restore /p:Configuration=Release
```

The package ends up in `CommentFilter\bin\Release\net472\CommentFilter.vsix`. The release build is deterministic and contains no local paths.

## License

MIT
