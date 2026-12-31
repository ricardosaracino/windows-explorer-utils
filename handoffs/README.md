# Explorer Utils handoffs

[Lifecycle and status definitions](../AGENTS.md#handoff-lifecycle) · [CI checks](../AGENTS.md#continuous-integration)

Status describes the linked scope on `main`. Confirm deployment or store availability separately.

| Topic                                                   | Status      | Where to resume                                                                                                                               |
| ------------------------------------------------------- | ----------- | --------------------------------------------------------------------------------------------------------------------------------------------- |
| [Explorer commands](../README.md#choose-what-to-change) | Implemented | Compare [native commands](../ShellExtension/ExplorerCommand.cpp) and [argument handling](../Program.cs). Test single and multiple selections. |
| [Free up space](../README.md#free-up-space)             | Implemented | Check recursive scans, filters, sorting and unchecked rows on disposable folders.                                                             |
| [Duplicate removal](../README.md#remove-duplicates)     | Implemented | Verify overlapping source folders, preserved originals and the duplicate preview.                                                             |
| [Undo](../README.md#undo)                               | Implemented | Run the [console tests](../tests/Program.cs) and keep real recycling checks separate.                                                         |
