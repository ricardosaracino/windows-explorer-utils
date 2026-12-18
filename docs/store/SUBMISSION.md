# Microsoft Store release

Explorer Utils is an x64 Windows 11 desktop app packaged as MSIX. File Explorer loads its context menu through a COM surrogate. There is no Start menu shortcut. The release includes the .NET 10 Windows Desktop runtime.

## Build

Use Windows PowerShell on Windows 11 x64 with the .NET 10 SDK, Visual Studio 2022 x64 C++ build tools, and a Windows SDK with MakeAppx and MakePri. Use a current .NET 10 servicing release when rebuilding to ship runtime fixes.

1. Copy `Packaging\StoreConfig.example.json` to `Packaging\StoreConfig.json` if the local file is missing. Git ignores the local file.
2. Open **Explorer Utils → Product management → Product identity** in Partner Center. Copy the three values exactly. Keep `displayName` set to the reserved name **Explorer Utils**.
3. For each update increase `version`, keeping the [fourth part zero](https://learn.microsoft.com/en-us/windows/apps/publish/publish-your-app/msix/app-package-requirements). The initial version is `1.0.0.0`. Before rebuilding the same version, save the previous submission folder and its matching native symbols if you need to keep them.

| Local setting          | Partner Center field                          |
| ---------------------- | --------------------------------------------- |
| `packageName`          | `Package/Identity/Name`                       |
| `publisher`            | `Package/Identity/Publisher`, including `CN=` |
| `publisherDisplayName` | `Package/Properties/PublisherDisplayName`     |

Review the [desktop overview](../windows-explorer-utils.png) before packaging. It shows the folder commands, the 15-digit rename format and a completed duplicate scan using sample filenames. For a UI change, capture the updated dialogs in both themes and verify that the bar reaches 100% before capturing the final counts. Check [scanning](../finding-duplicates.png), [matches](../duplicates.png), [no matches](../no-duplicates.png) and [completed recycling](../recycled.png). The build copies the overview into the listing as `Desktop.png`.

From the repository root, use the same .NET 10 SDK for the tests and packaging. On a local drive with recycling enabled, append `-- --recycle-bin` to the test command to check recycling, partial restore and retry with disposable files.

```powershell
$sdk = if (Test-Path .\bin\Toolchain\dotnet\dotnet.exe) { '.\bin\Toolchain\dotnet\dotnet.exe' } else { 'dotnet' }
& $sdk run --project .\tests\windows-explorer-utils.Tests.csproj -c Release -p:StoreBuild=true
if ($LASTEXITCODE) { throw 'Store checks failed' }
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Build-Store.ps1 -DotNet $sdk
if ($LASTEXITCODE) { throw 'Store build failed' }
```

The script accepts `-DotNet` for an explicit .NET 10 `dotnet.exe` path. Otherwise it checks `bin\Toolchain\dotnet\dotnet.exe` first and then uses the SDK on your path. Use `-ConfigPath` for an alternate configuration. To exercise the packaging process without a reservation, use `-Preview`. Preview archives go to `bin\Store\Preview` with a test identity and cannot be submitted for Explorer Utils.

`Build-Store.ps1` launches the [C# packaging tool](../../Packaging/Program.cs) with the selected SDK. The tool stages a fresh build, generates the resource index and scaled icons, and uses the Windows SDK to pack and unpack the MSIX. It verifies the two ZIP archives and compares every staged payload file with its unpacked copy using SHA-256. It leaves the development manifest and registered packages untouched.

## Submission files

Find the results in `bin\Store\Submission`.

| File                                            | Purpose                                                                                                                                                                         |
| ----------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `ExplorerUtils_<version>_x64.msixupload`        | [Partner Center → Packages](https://learn.microsoft.com/en-us/windows/apps/publish/publish-your-app/msix/upload-app-packages). Contains the MSIX and a separate symbol archive. |
| `*.msixupload.sha256`                           | Local integrity check for the upload                                                                                                                                            |
| `Listing\Desktop.png` and `Listing\AppTile.png` | Desktop screenshot and 300 × 300 app tile                                                                                                                                       |
| `Listing\LISTING.md`                            | [English listing copy](LISTING.md)                                                                                                                                              |
| `Listing\PRIVACY.md`                            | [Privacy policy](../../PRIVACY.md) for a public URL                                                                                                                             |

The symbol archive contains the managed app's portable PDB. Keep the corresponding `bin\Store\Symbols\<build name>\ExplorerUtils.Shell.pdb` for native crash debugging. MSVC embeds local object and library paths in that file, so it stays outside the upload. Rebuilding the same version replaces the local copy.

Check the upload against its SHA-256 sidecar before transferring it. The following commands use the version from the default configuration.

```powershell
$version = (Get-Content -LiteralPath .\Packaging\StoreConfig.json -Raw | ConvertFrom-Json).version
$upload = Get-Item -LiteralPath ".\bin\Store\Submission\ExplorerUtils_${version}_x64.msixupload" -ErrorAction Stop
$expected = (Get-Content -LiteralPath "$($upload.FullName).sha256" -Raw -ErrorAction Stop).Trim()
$hash = (Get-FileHash -LiteralPath $upload.FullName -Algorithm SHA256 -ErrorAction Stop).Hash
if ($expected -ne "$hash  $($upload.Name)") { throw 'Store upload checksum mismatch' }
```

This archive is for Microsoft Store submission. [Microsoft signs the distributed package](https://learn.microsoft.com/en-us/windows/msix/package/packaging-uwp-apps). For sideload testing, sign a separate copy of the extracted MSIX with a trusted test certificate matching the publisher. Keep the upload unchanged.

## Before submission

- On a clean Windows 11 x64 test machine, install the signed test copy. Avoid installing the developer and Store versions together because both register the same Explorer command. Run the [Windows App Certification Kit](https://learn.microsoft.com/en-us/windows/uwp/debug-test-perf/windows-app-certification-kit) and complete the manual checks below.
- Publish the privacy policy and check that both URLs in the listing open without signing in.
- Upload the verified `.msixupload` to the reserved product and check the identity, version, language and processor architecture shown by Partner Center.
- Add the [desktop screenshot](https://learn.microsoft.com/en-us/windows/apps/publish/publish-your-app/msix/screenshots-and-images), tile, listing copy, support and privacy URLs. Review category, markets, pricing, age ratings, availability and release timing.
- Supply the capability explanations and testing notes below. Review validation results before submitting for certification.

## Restricted capability explanations

### runFullTrust

Explorer Utils uses a native desktop File Explorer command and a Windows Forms executable. The executable uses Windows Shell file operations to rename or move selected files, record undo information, and show progress. Duplicate removal compares file contents locally and sends extra copies to the Recycle Bin after confirmation. Folder cleanup removes empty directories only. The app works with the current user's permissions and requests no elevation.

### unvirtualizedResources

A user can select files and folders within AppData in File Explorer. The operation and subsequent undo must affect the paths Explorer displays. Disabling file system write virtualization prevents changes from going into a private package copy. The local undo records are also stored at a stable path. Registry virtualization remains enabled.

## Notes for certification

No sign-in, network connection, separate .NET installation, or administrator rights are needed to use the app. Open a new File Explorer window after installation. Launching the executable without a selection shows directions.

1. Create a disposable folder with two subfolders containing sample text files.
2. Right-click one file and choose **Explorer Utils → Rename · Creation timestamp**. Verify the 15-digit format `yyMMddHHmmssfff`, including the two-digit year, three millisecond digits and unchanged file extension. Choose **Undo last operation**. Repeat with **Rename · First word + creation time** and check that the same timestamp follows the first word.
3. Right-click the folder background. Choose **Move files to current folder** and check that both files move up. **Dismiss** hides the progress window while work continues.
4. Choose **Remove empty subdirectories**. Verify that the two empty folders disappear.
5. Use **Undo last operation** twice to recreate the folders and return the files to their original locations.
6. Right-click the top folder background. Verify that **Old** precedes **New** for both creation and modified time. Choose **Remove · New duplicates by creation time**. The files in the subfolders should be excluded. Check for **0 duplicates found** below the progress bar and choose **Close**.
7. Create a nonempty text file in the top folder, then make a copy with a different name. Run the same command. Check that **Finding duplicates** stays open at 100% with **2 of 2 files checked · 1 duplicate found** below the bar. Press **Esc** and verify both files remain.
8. Run the command again, choose **Delete** and verify that the older file remains in the folder and the newer copy is in the Recycle Bin. Use **Undo last operation** to restore the copy. If creation times match, the first filename alphabetically stays in the folder.
9. Add a character to one of the two files and scan again. Check for **0 duplicates found**. Right-click a ZIP file and confirm that rename and undo are available while folder-only actions are hidden.
10. Uninstall via **Settings → Apps → Installed apps** and check the menu in a new window. Undo records can remain as described in the privacy policy.
