# Microsoft Store release

Explorer Utils is an x64 Windows 11 desktop app packaged as MSIX. File Explorer loads its context menu through a COM surrogate. The release includes the .NET 10 Windows Desktop runtime.

Store and preview packages use [`AppListEntry="default"`](https://learn.microsoft.com/en-us/uwp/schemas/appxpackage/uapmanifestschema/element-uap-visualelements) so Explorer Utils appears in Start. Hiding the entry requires a headless app waiver from Microsoft. The development package keeps its Start entry hidden.

## Build

Use Windows PowerShell on Windows 11 x64 with the .NET 10 SDK, Visual Studio 2022 x64 C++ build tools, and a Windows SDK with MakeAppx and MakePri. Use a current .NET 10 servicing release when rebuilding to ship runtime fixes.

1. Copy `Packaging\StoreConfig.example.json` to `Packaging\StoreConfig.json` if the local file is missing. Git ignores the local file.
2. Open **Explorer Utils → Product management → Product identity** in Partner Center. Copy the three values exactly. Keep `displayName` set to the reserved name **Explorer Utils**.
3. For each new release, follow the [Store release version rules](../../AGENTS.md#store-release-versions). Increment only the build number (third part) of `version` once per release. For example, `1.0.1.0` becomes `1.0.2.0`, then `1.0.3.0`. Change the major or minor number only when the user specifies it. Keep the [fourth part](https://learn.microsoft.com/en-us/windows/apps/publish/publish-your-app/msix/app-package-requirements) at zero for the Store.
4. Reuse the version for retries of an unsubmitted draft. If you already uploaded a package and need to change its contents, assign the replacement a new version even if the first package failed certification. Keep both draft changelogs in sync and archive the previous submission and matching native symbols.

| Local setting          | Partner Center field                          |
| ---------------------- | --------------------------------------------- |
| `packageName`          | `Package/Identity/Name`                       |
| `publisher`            | `Package/Identity/Publisher`, including `CN=` |
| `publisherDisplayName` | `Package/Properties/PublisherDisplayName`     |

Before each release, review the [five screenshots, app tile and hero image](LISTING.md#listing-assets) in `docs/store`. Update these source files in place and preserve their names and order. Use sample files and check the menu labels, the checkbox beside **Name**, the 15-digit rename format, and the duplicate count and size in both themes. Wait for progress to reach 100% before capturing the final counts.

Both preview and submission builds validate the image formats and dimensions, refresh `Listing`, and compare the copied images, listing text and privacy policy with their sources. The README references the five source screenshots directly. Changes made inside `bin\Store` disappear on the next build.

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

| File                                          | Purpose                                                                                                                                                                         |
|-----------------------------------------------|---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------|
| `ExplorerUtils_<version>_x64.msixupload`      | [Partner Center → Packages](https://learn.microsoft.com/en-us/windows/apps/publish/publish-your-app/msix/upload-app-packages). Contains the MSIX and a separate symbol archive. |
| `*.msixupload.sha256`                         | Local integrity check for the upload                                                                                                                                            |
| `Listing\01-*.png` through `Listing\05-*.png` | Five desktop screenshots in display order                                                                                                                                       |
| `Listing\AppTile.png`                         | 300 × 300 transparent app tile                                                                                                                                                  |
| `Listing\explorer-utils-hero-3840x2160.png`   | 3840 × 2160 hero image                                                                                                                                                          |
| `Listing\LISTING.md`                          | [English listing copy](LISTING.md)                                                                                                                                              |
| `Listing\PRIVACY.md`                          | [Privacy policy](../../PRIVACY.md) for a public URL                                                                                                                             |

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
- Upload the verified `.msixupload` to the reserved product and check the identity, version, language and processor architecture shown by Partner Center. For a corrected submission, remove the rejected package from the draft. If Partner Center reports a [duplicate package full name](https://learn.microsoft.com/en-us/windows/apps/publish/fix-submission-failures), increment the build number in the local configuration and rebuild.
- Replace the [desktop screenshots](https://learn.microsoft.com/en-us/windows/apps/publish/publish-your-app/msix/screenshots-and-images) in numbered order, then add the app tile and hero image from `Listing`. Review the listing copy, support and privacy URLs, category, markets, pricing, age ratings, availability and release timing.
- Confirm that **runFullTrust** is the only restricted capability. Clear any previous request for **unvirtualizedResources**. Supply the explanation and testing notes below. Leave **What's new** blank for the first submission.

## Restricted capability

The build checks the unpacked MSIX for a single capability and [default MSIX virtualization](https://learn.microsoft.com/en-us/windows/msix/desktop/flexible-virtualization). Use the following explanation in Partner Center.

### runFullTrust

Explorer Utils uses a native desktop File Explorer command and a Windows Forms executable. The executable uses Windows Shell file operations to rename or move selected files, record undo information, and show progress. Duplicate removal compares file contents locally. Free up space previews files by type, size and date. Both commands send files to the Recycle Bin only after confirmation. Folder cleanup removes empty directories only. The app works with the current user's permissions and requests no elevation.

## Notes for certification

No sign-in, network connection, separate .NET installation, or administrator rights are needed to use the app. Open **Explorer Utils** from Start and verify that it shows directions for using the right-click menu. Close the message and open a new File Explorer window.

1. Create a disposable folder in Documents with two subfolders. Put one nonempty text file in each subfolder, with different contents.
2. Right-click one file and choose **Explorer Utils → Rename · Creation timestamp**. Verify the 15-digit format `yyMMddHHmmssfff`, including the two-digit year, three millisecond digits and unchanged file extension. Choose **Undo last operation**. Repeat with **Rename · First word + creation time** and check that the same timestamp follows the first word.
3. Right-click the folder background. Choose **Move files to current folder** and check that both files move up. **Dismiss** hides the progress window while work continues.
4. Choose **Remove empty subdirectories**. Verify that the two empty folders disappear.
5. Use **Undo last operation** twice to recreate the folders and return the files to their original locations.
6. Right-click the top folder background. Verify that **Old** precedes **New** for both creation and modified time. Choose **Remove · New duplicates by creation time**. Verify that both nested files are checked, with **0 duplicates found**, and choose **Close**.
7. Copy the first file into the other subfolder with a different name. Select both subfolders and run the same command. Check that **Finding duplicates** stays open at 100% with **3 of 3 files checked · 1 duplicate found** followed by the duplicate’s size. Press **Esc** and verify all three files remain.
8. Run the command again, choose **Delete** and verify that the older file remains and the newer copy is in the Recycle Bin. Use **Undo last operation** to restore the copy. If creation times match, the first filename alphabetically stays, with ties broken by full path.
9. Give each file different contents and scan again. Check for **0 duplicates found**. Right-click a ZIP file and confirm that rename and undo are available while folder-only actions are hidden.
10. Try renaming a disposable file under `%LOCALAPPDATA%` or `%APPDATA%`. Verify that the app explains the restriction and leaves the file unchanged.
11. In a separate sample folder, create `Notes.TXT` and two copies of a JPEG named `Photo.jpg` and `Photo.JPEG`. Choose **Normalize file extensions** on the folder. Verify that it contains `Notes.txt`, `Photo.jpg`, and `Photo (1).jpg`. Choose **Undo last operation** and check the exact original spelling of all three names.
12. Select the two sample subfolders and choose **Free up space**. Verify that **Move files to current folder** and **Remove empty subdirectories** are hidden. Check the progress and file counts above the list. Filter by type and size, uncheck a file, sort and verify that the selection persists. Choose **Cancel** and verify nothing changed.
13. Reopen **Free up space**. Double-click a sample text file and a folder to verify that they open. Close them. Use the checkbox beside **Name** to clear the selection, check one file, and choose **Delete**. Verify that the file disappears from the preview while the other files and filters remain available. Select another file and repeat. Use **Undo last operation** twice and check each original location.
14. Uninstall via **Settings → Apps → Installed apps** and check the menu in a new window. Windows normally removes the Store app's private undo history.
