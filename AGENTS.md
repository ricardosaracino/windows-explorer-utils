# Agent instructions for Explorer Utils

## Start here

[README](README.md) · [Privacy policy](PRIVACY.md) · [License](LICENSE) · [Changelog](CHANGES.md) · [Handoffs](handoffs/README.md)

Run `git status --short` and review the relevant diff before editing. Preserve unrelated changes.

| Task            | Where to start                                                                                                                                                                                                                 |
| --------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| Explorer menu   | Match [native commands](ShellExtension/ExplorerCommand.cpp) to [argument handling](Program.cs) and [batch selection](ShellBatch.cs). Check single and multiple selections.                                                     |
| File operations | Follow [planning](FilePlan.cs), [execution](FileOperations.cs) and [undo](UndoHistory.cs). For cleanup, compare [folder scans](FolderScan.cs), [duplicate detection](DuplicateFinder.cs) and [space preview](SpacePreview.cs). |
| Verification    | Use [build and test](#build-and-test) with a disposable folder tree. Check nested selections, name conflicts, excluded rows and cancellation before testing undo.                                                              |

## Git permissions

- Leave edits unstaged for review by default. A request to commit authorizes staging and committing the requested work. A request to push also authorizes the necessary commit and a normal push to the requested branch, including `main` when specified.
- Apply permission only to the repositories and changes in the current request. For a multi-project request, check each repository separately. Preserve unrelated staged, unstaged and untracked work.
- Review the diff, run applicable checks and verify the destination before pushing. If the remote advances, inspect the new commits and revalidate the combined result. Verify the remote commit and report CI failures or pending checks.
- Get separate explicit authorization for history rewrites, force pushes, tags, releases, signing, store submissions and deployments. A Git push alone grants none of these permissions.

## Handoff lifecycle

Use the [handoff index](handoffs/README.md) as the source of status. Read the relevant brief and check the current branch before resuming work. Keep one row per brief and update it in the same change as the work.

- **Planned** records a proposal. **In progress** means work has started. **Blocked** names the dependency and what would unblock it.
- **Partial** separates working behaviour from outstanding scope. **Implemented** requires a link to the implementation or delivered document and verification evidence. Record release status separately.
- **Archived** retains the history of a retired or superseded item. Link its replacement or explain why it ended. Reopen the existing item if work resumes.

For a new brief, use `handoffs/<topic>.md`. Record the goal, owning component, current behaviour, remaining work, relevant files, checks and results, and the next concrete action. Keep secrets and personal data out of examples. Use the existing guide directly when it already covers the topic.

## Continuous integration

[CI](.github/workflows/ci.yml) runs on pull requests targeting `main`, pushes to `main` and manual dispatch. Run `python .github/check_docs.py` from the repository root with Python 3.10 or newer to check local file links, JSON examples and handoff coverage.

Use Windows and .NET 9 for both solution builds, the offline console tests and the native extension build in [Build and test](#build-and-test). Installation and Recycle Bin tests remain separate.

## Project scope

Run the applicable checks below after every edit. Work from the repository root in PowerShell. Limit formatting to files you changed.

## Before editing

- Read the applicable `.editorconfig` and `.gitattributes` rules. Check `.prettierrc`, `.prettierignore`, and `ShellExtension/.clang-format` for the file types they cover.
- Keep generated files, build output, and the checksummed files in `releases/latest/download/` out of formatting passes.
- The Windows Forms app uses SDK source discovery in `windows-explorer-utils.csproj`. Keep the `tests` and `Packaging` exclusions intact. Check project entries when adding or moving content or native assets.

## Format and lint changed files

Replace example paths with the files you edited. Run a formatter only when its file list is nonempty.

- **C#** — Run `dotnet format whitespace . --folder --include .\FilePlan.cs`, then repeat with `--verify-no-changes`. For root C# files and `Packaging/*.cs`, use braces on control statements, keep opening braces on the same line, and preserve the configured Rider blank lines. Keep the tests' own spacing.
- **C# lint** — Run Rider or ReSharper inspections on changed app files when available. Check compiler diagnostics in the Windows build below. Run `dotnet format .\windows-explorer-utils.sln --verify-no-changes --include .\FilePlan.cs` for the app and tests. For packaging changes, use the .NET 10 SDK with `dotnet format .\Packaging\Store.csproj --verify-no-changes --include .\Packaging\Program.cs`.
- **Explorer C++** — Run `clang-format -style=file -i ShellExtension/ExplorerCommand.cpp` and verify with `clang-format -style=file --dry-run --Werror ShellExtension/ExplorerCommand.cpp`. Keep the native build's `/W4 /WX` checks enabled.
- **JSON and Markdown** — Use the installed Prettier CLI. Run `prettier --write` and then `prettier --check` with the quoted, non-ignored paths. Preserve intentional Markdown hard breaks.
- **Manifests and MSBuild XML** — Match nearby layout, parse each edited file as XML, then build to validate project references. Keep namespaces and significant whitespace intact.
- **PowerShell** — Check syntax with `[System.Management.Automation.Language.Parser]::ParseFile` without executing the script. If PSScriptAnalyzer is installed, run `Invoke-ScriptAnalyzer -Path .\ShellExtension\Build.ps1` with each edited script's path.

## Verify EditorConfig

Run `editorconfig-checker` on the changed paths if installed. Otherwise use a local script to check the effective rules per file. Verify UTF-8 without a BOM, LF endings, a final newline, space indentation, and no trailing whitespace where required.

- Use four spaces for C#, C++, PowerShell, solution, and DEF files.
- Use two spaces for JSON, project files, app manifests, and runtime directives.
- Honour file-specific overrides, including Markdown trailing spaces. Review Rider-specific rules separately.

## Build and test

For app, packaging, or Explorer changes, use Windows PowerShell with the .NET 9 SDK, the Windows Desktop runtime, Visual Studio 2022 MSVC x64 build tools and a Windows SDK. The solution builds the app and console checks. `Build.ps1` also compiles the native Explorer command and prepares the local package without installing it.

```powershell
dotnet build .\windows-explorer-utils.sln -c Debug -warnaserror
dotnet build .\windows-explorer-utils.sln -c Release -warnaserror
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Build.ps1
```

For code or packaging changes, run the offline console tests with the .NET 9 SDK.

```powershell
dotnet run --project .\tests\windows-explorer-utils.Tests.csproj -c Release --no-build
```

For Explorer changes, check menu order and visibility for files, ZIP archives, folders and folder backgrounds. On a drive with recycling enabled, append `-- --recycle-bin` to the console command to exercise real recycling and restore with disposable files.

When adding, removing, or renaming Explorer commands, recheck the rendered width of the widest label. Lengthen or shorten `divider` in `ShellExtension/ExplorerCommand.cpp` as needed so the lines span the full text area with equal side margins. Verify both file and folder menus.

For Store changes, run the console checks with the .NET 10 SDK and `-p:StoreBuild=true`, omitting `--no-build`. Follow the [Store guide](docs/store/SUBMISSION.md) for package validation. Keep deployment, live uploads, signing, and release builds separate from routine checks.

When regenerating a release, review the [Store images](docs/store/LISTING.md#listing-assets) in `docs/store/` against the current app. Replace outdated screenshots, app tile or hero artwork there before building. Keep the filenames and screenshot order. Verify that the release's `Listing` folder contains byte-for-byte copies of all seven PNGs and no obsolete `Desktop.png`.

Fix issues introduced by the change, rerun affected checks, and review the diff. Never weaken rules to get a passing result. Report passes, failures, and skipped checks with reasons. If Windows tools are unavailable, complete the independent checks and identify what remains unverified.

## Documentation and handoff

- Keep the README introduction and navigation above the detailed sections. Preserve section anchors, examples and third-party notices.
- Check relative links, heading targets and the final diff. Keep policy wording and licensing terms intact during layout changes.
- Summarize the change, checks run, remaining risks and next step if work is unfinished. Record the selection type, file count and whether recycling and undo were exercised.

## Commit messages

- For uncommitted work, suggest one commit message.
- Start with a concise, descriptive title summarizing the overall changes.
- Separate the title from the bullet points with a blank line.
- Format supporting details as bullet points using `-`.
- Use concise, imperative language (Add, Fix, Update, Remove, Refactor).
- Use one bullet point per logical change.
- Group related changes together.
- Avoid unnecessary implementation details.
- Include only changes made during the current task.
- Do not include conventional commit prefixes, emojis, trailing periods, or AI attribution.
- Provide the entire commit message in a single code block for easy copying.

### Example

```text
Improve application functionality and simplify the build process

- Add automated build and validation steps
- Update configuration for development and production environments
- Simplify existing functionality and remove duplicate logic
- Update documentation and related instructions
```

## Changelog and release notes

Maintain two changelog files in the project root.

- `CHANGES.md` — Complete GitHub release history without store restrictions.
- `CHANGES_STORE.md` — Concise, user-facing release history formatted for the applicable store.

### During development

- Automatically update both files whenever relevant changes are made.
- Create missing files with `# Changelog` and `## Unreleased`.
- Record pending changes under `## Unreleased`.
- Consolidate related changes and avoid duplicate entries.
- Update existing entries when refining the same feature.
- Remove pending entries for reverted changes.
- Preserve unrelated entries and previously published release history.
- Keep version numbers consistent across both files.
- Never require a separate request to update either changelog.

### GitHub release notes (CHANGES.md)

- Maintain a comprehensive history without character limits.
- Include features, improvements, bug fixes, performance optimizations, security updates, breaking changes, dependency updates, and technical improvements.
- Include relevant architectural, infrastructure, and build changes.
- Document required migration or upgrade steps.
- Use descriptive Markdown bullet points.
- Group changes under the following headings, omitting empty sections.
  - `### Added`
  - `### Improved`
  - `### Fixed`
  - `### Removed`
  - `### Security`
  - `### Breaking Changes`
  - `### Technical Changes`
- Format entries for direct use in GitHub Releases.

### Store release notes (CHANGES_STORE.md)

- Maintain a concise summary of user-facing changes.
- Use short, plain-language bullet points.
- Describe changes from the user's perspective.
- Prioritize significant features, improvements, and bug fixes.
- Exclude internal implementation details, refactoring, tests, formatting, and maintenance unless they directly affect users.
- Avoid technical jargon, promotional language, and unnecessary detail.
- Apply the applicable store's character limits to each version independently.
- Consolidate or shorten entries as necessary without removing details from `CHANGES.md`.
- Keep release notes ready to copy and paste into the applicable store.

### Store-specific requirements

- **Google Play**
  - Maximum 500 Unicode characters per language.
  - Include the appropriate Play Console locale tags on separate lines.
  - Avoid promotional language.

- **Chrome Web Store**
  - Provide a short version heading and concise bullet points.
  - Preserve the existing store listing description.

- **Microsoft Store**
  - Maximum 1,500 characters for the What's New section.
  - Leave the section blank for the first submission.

### Store release versions

- Use `major.minor.build.revision` in `Packaging/StoreConfig.json`. Change the major or minor number only when the user explicitly specifies it. Keep the revision at zero.
- For each new release, start from the latest prepared or submitted Store version and automatically increment only the build number (third part) once. For example, `1.0.1.0` becomes `1.0.2.0`, then `1.0.3.0`. If the user supplies a complete version, use it without incrementing it again.
- Treat a changed package that replaces one already uploaded to Partner Center as a new release for numbering, even if the previous package failed certification. Rename the existing unpublished draft in both changelogs.
- Reuse the chosen version for retries of the same unsubmitted draft. Leave release versions unchanged for routine checks, previews and local deployments. Keep the developer version in `Package.appxmanifest` independent.

### When preparing a release

1. Apply the Store release version rules and verify the target against the release configuration.
2. If the version is unclear, leave entries under `Unreleased` and report the discrepancy.
3. Compare changes against the last published version when available.
4. Move applicable entries in both files under `## [VERSION] - Draft`.
5. Reuse existing drafts and prevent duplicate version headings.
6. Leave future changes under `## Unreleased`.
7. Verify that both changelogs accurately describe the same release. Check that their version matches the Store configuration, the `.msixupload` filename and the identity in the packaged `AppxManifest.xml`.
8. Validate store character limits, including spaces and line breaks.
9. When publication is confirmed, replace `Draft` with the actual release date in `YYYY-MM-DD` format.
10. Keep releases in reverse chronological order.

### Release restrictions

- Never invent changes, version numbers, or release dates.
- Never apply store restrictions to `CHANGES.md`.
- Never modify previously published release history unless explicitly requested.
- Follow [Git permissions](#git-permissions) for commits, pushes and releases.
