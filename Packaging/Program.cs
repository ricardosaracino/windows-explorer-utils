using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Win32;
using static System.IO.Path;

try {

    if (args is not [var dotnet, var config]) {
        throw new ArgumentException("Run Build-Store.ps1 with -Preview or a Store configuration.");
    }

    var manifest = XElement.Load("Package.appxmanifest");
    var identity = manifest.Element(manifest.Name.Namespace + "Identity")!;
    var visualElements = manifest.Descendants(manifest.GetNamespaceOfPrefix("uap")! + "VisualElements").Single();
    bool preview = config == "--preview";

    // Hiding the Start menu entry requires a headless app waiver from the Store.
    visualElements.SetAttributeValue("AppListEntry", "default");

    if (preview) {
        identity.SetAttributeValue("Name", "ExplorerUtils.StorePreview");
    } else {
        ConfigureSubmission(manifest, identity, config);
    }

    string version = identity.Attribute("Version")!.Value;
    string name = $"ExplorerUtils_{version}_x64" + (preview ? "_Preview" : "");
    string output = Combine("bin", "Store", preview ? "Preview" : "Submission");

    Console.WriteLine($"Building {name} for {identity.Attribute("Name")!.Value}");

    // Only package files published into this build's empty staging directory.
    var root = Directory.CreateDirectory("obj/Store");
    var work = root.CreateSubdirectory(Guid.NewGuid().ToString("N"));
    string stage = work.FullName;

    try {

        string package = Combine(stage, "Package");

        Run(dotnet, "publish", "windows-explorer-utils.csproj", "-c", "Release", "-r", "win-x64",
            "--self-contained", "true", "-o", package, "-p:StoreBuild=true", "-p:ContinuousIntegrationBuild=true",
            "-p:SatelliteResourceLanguages=en-US", $"-p:Version={version}");
        Run("powershell.exe", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", "ShellExtension/Build.ps1",
            "-OutputDirectory", package, "-SymbolsDirectory", stage);

        string pdb = Combine(stage, "ExplorerUtils.pdb");
        File.Move(Combine(package, GetFileName(pdb)), pdb);
        string symbols = Combine(stage, name + ".appxsym");
        Archive(symbols, CompressionLevel.Optimal, pdb);

        manifest.Save(Combine(package, "AppxManifest.xml"));
        GenerateLogos(Combine(package, "Assets"));

        string msix = Combine(stage, name + ".msix");
        Pack(stage, package, msix);
        string upload = Combine(stage, name + ".msixupload");
        Archive(upload, CompressionLevel.NoCompression, msix, symbols);

        ExportListing(Combine(output, "Listing"));

        // Native PDBs contain local object and library paths. Keep them outside the upload.
        string local = Directory.CreateDirectory(Combine("bin/Store/Symbols", name)).FullName;
        const string native = "ExplorerUtils.Shell.pdb";
        File.Copy(Combine(stage, native), Combine(local, native), true);

        string result = Combine(output, GetFileName(upload));
        File.Copy(upload, result, true);
        File.WriteAllText(result + ".sha256", $"{Hash(result)}  {GetFileName(result)}{Environment.NewLine}");
        Console.WriteLine($"Verified {GetFullPath(result)}");

        if (preview) {
            Console.WriteLine("This preview has a test identity. Do not submit it to the Store.");
        }

    } finally {

        if (work.Parent?.FullName == root.FullName && !work.Attributes.HasFlag(FileAttributes.ReparsePoint)) {
            work.Delete(recursive: true);
        }
    }

    return 0;

} catch (Exception error) {

    Console.Error.WriteLine(error.Message);

    return 1;
}

static void ConfigureSubmission(XElement manifest, XElement identity, string path) {

    if (!File.Exists(path)) {
        throw new FileNotFoundException($"Copy Packaging/StoreConfig.example.json to {path} and enter the Partner Center identity, or use -Preview.");
    }

    using var config = JsonDocument.Parse(File.ReadAllText(path));

    string Required(string field) {

        if (!config.RootElement.TryGetProperty(field, out var value) || value.ValueKind != JsonValueKind.String ||
            value.GetString() is not { Length: > 0 } text || text.Trim() != text) {
            throw new InvalidDataException($"Store configuration needs a nonempty '{field}' with no surrounding whitespace.");
        }

        return text;
    }

    string name = Required("packageName"), publisher = Required("publisher"), version = Required("version");
    string display = Required("displayName");

    if (!Regex.IsMatch(name, @"^[a-zA-Z0-9.-]{3,50}$") || !Regex.IsMatch(publisher, "^CN=.+", RegexOptions.IgnoreCase)) {
        throw new InvalidDataException("Check the package name and full Publisher value from Partner Center.");
    }

    if (name.Equals("ExplorerUtils.StorePreview", StringComparison.OrdinalIgnoreCase) ||
        (name.Equals(identity.Attribute("Name")!.Value, StringComparison.OrdinalIgnoreCase) &&
         publisher.Equals(identity.Attribute("Publisher")!.Value, StringComparison.OrdinalIgnoreCase))) {
        throw new InvalidDataException("The development and preview identities cannot be used for a submission.");
    }

    if (!Version.TryParse(version, out var v) || v.ToString() != version || v.Revision != 0 ||
        v.Major is < 1 or > 65535 || v.Minor > 65535 || v.Build > 65535 || v < Version.Parse(identity.Attribute("Version")!.Value)) {
        throw new InvalidDataException("Use a four-part version at least as new as the development manifest, ending in zero.");
    }

    identity.SetAttributeValue("Name", name);
    identity.SetAttributeValue("Publisher", publisher);
    identity.SetAttributeValue("Version", version);

    XNamespace ns = manifest.Name.Namespace;
    var properties = manifest.Element(ns + "Properties")!;
    properties.SetElementValue(ns + "PublisherDisplayName", Required("publisherDisplayName"));
    properties.SetElementValue(ns + "DisplayName", display);
    manifest.Descendants(manifest.GetNamespaceOfPrefix("uap")! + "VisualElements").Single().SetAttributeValue("DisplayName", display);
}

static void Run(string tool, params string[] arguments) {

    // The SDK prints a line per file during packing and unpacking. Keep its log for failures.
    var start = new ProcessStartInfo(tool, arguments) {
        RedirectStandardOutput = GetFileName(tool) is "makeappx.exe" or "makepri.exe"
    };

    using var process = Process.Start(start)!;
    string log = start.RedirectStandardOutput ? process.StandardOutput.ReadToEnd() : "";
    process.WaitForExit();

    if (process.ExitCode != 0) {
        throw new InvalidOperationException($"{log}{GetFileName(tool)} failed with exit code {process.ExitCode}.");
    }
}

static void ExportListing(string listing) {

    const string source = "docs/store";
    const string tile = "AppTile.png", hero = "explorer-utils-hero-3840x2160.png";
    string[] images = [
        "01-folder-commands.png", "02-batch-rename.png", "03-duplicate-scan.png",
        "04-review-duplicates.png", "05-recycle-bin.png", tile, hero
    ];

    foreach (string file in images) {
        using var image = Image.FromFile(Combine(source, file));
        bool validSize = file switch {
            tile => image.Size == new Size(300, 300),
            hero => image.Size == new Size(3840, 2160),
            _ => image.Width is >= 1366 and <= 3840 && image.Height is >= 768 and <= 2160
        };

        if (!validSize || !image.RawFormat.Equals(ImageFormat.Png)) {
            throw new InvalidDataException($"Check the PNG format and dimensions of {source}/{file} ({image.Width} x {image.Height}).");
        }
    }

    Directory.CreateDirectory(listing);

    foreach (string file in images.Append("LISTING.md").Append("PRIVACY.md")) {
        var original = file == "PRIVACY.md" ? file : Combine(source, file);
        var copy = Combine(listing, file);
        File.Copy(original, copy, true);

        if (Hash(original) != Hash(copy)) {
            throw new InvalidDataException($"The listing copy of {file} differs from its source.");
        }
    }

    File.Delete(Combine(listing, "Desktop.png")); // Remove the previous build's single overview.
}

static void GenerateLogos(string assets) {

    using var artwork = Image.FromFile("Assets/ExplorerUtils.png");

    foreach (string file in Directory.EnumerateFiles(assets, "*Logo.png")) {
        using var logo = Image.FromFile(file);

        foreach (int scale in new[] { 125, 150, 200, 400 }) {
            int size = (logo.Width * scale + 50) / 100;
            using var icon = new Bitmap(size, size);
            using var graphics = Graphics.FromImage(icon);

            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            graphics.DrawImage(artwork, 0, 0, size, size);
            icon.Save(ChangeExtension(file, $"scale-{scale}.png"), ImageFormat.Png);
        }
    }
}

static void Pack(string stage, string package, string msix) {

    var sdk = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows Kits\Installed Roots", "KitsRoot10", null) as string;
    string? tools = sdk == null ? null : Directory.EnumerateDirectories(Combine(sdk, "bin"))
        .Where(dir => Version.TryParse(GetFileName(dir), out _))
        .OrderByDescending(dir => Version.Parse(GetFileName(dir)))
        .Select(dir => Combine(dir, "x64"))
        .FirstOrDefault(dir => File.Exists(Combine(dir, "makeappx.exe")) && File.Exists(Combine(dir, "makepri.exe")));

    if (tools == null) {
        throw new FileNotFoundException("Install the Windows SDK with the x64 packaging tools.");
    }

    string makePri = Combine(tools, "makepri.exe"), makeAppx = Combine(tools, "makeappx.exe");
    string config = Combine(stage, "priconfig.xml"), index = Combine(stage, "resources.pri");

    Run(makePri, "createconfig", "/cf", config, "/dq", "en-US", "/o");
    var resources = XElement.Load(config);
    resources.Element("packaging")!.Remove(); // Keep every scale in the desktop package.
    resources.Save(config);

    Run(makePri, "new", "/pr", package, "/cf", config, "/mn", Combine(package, "AppxManifest.xml"), "/of", index, "/o");
    File.Move(index, Combine(package, "resources.pri"));

    Run(makeAppx, "pack", "/d", package, "/p", msix, "/h", "SHA256", "/o");
    string unpacked = Combine(stage, "Unpacked");
    Run(makeAppx, "unpack", "/p", msix, "/d", unpacked, "/o");
    VerifyPackage(package, unpacked);
}

static void VerifyPackage(string package, string unpacked) {

    string[] required = [
        "AppxManifest.xml", "AppxBlockMap.xml", "resources.pri", "ExplorerUtils.exe", "ExplorerUtils.dll",
        "ExplorerUtils.Shell.dll", "coreclr.dll", "System.Windows.Forms.dll", "LICENSE.txt",
        "Licenses/Microsoft.NETCore.App/LICENSE.TXT", "Licenses/Microsoft.NETCore.App/THIRD-PARTY-NOTICES.TXT",
        "Licenses/Microsoft.WindowsDesktop.App/LICENSE"
    ];

    foreach (string file in required) {
        if (!File.Exists(Combine(unpacked, file))) {
            throw new InvalidDataException($"Package is missing {file}.");
        }
    }

    // Check the manifest Windows receives, including any changes made during packaging.
    var manifest = XElement.Load(Combine(unpacked, "AppxManifest.xml"));
    XNamespace restricted = "http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities";
    var capabilities = manifest.Elements(manifest.Name.Namespace + "Capabilities").Elements().ToArray();

    if (capabilities is not [var capability] || capability.Name != restricted + "Capability" ||
        (string?)capability.Attribute("Name") != "runFullTrust" ||
        manifest.Descendants().Any(element => element.Name.LocalName is "FileSystemWriteVirtualization" or "RegistryWriteVirtualization")) {
        throw new InvalidDataException("Store packages must request only runFullTrust and use default MSIX virtualization.");
    }

    using var runtime = JsonDocument.Parse(File.ReadAllText(Combine(unpacked, "ExplorerUtils.runtimeconfig.json")));
    var options = runtime.RootElement.GetProperty("runtimeOptions");

    if (options.GetProperty("tfm").GetString() != "net10.0" || !options.GetProperty("includedFrameworks")
        .EnumerateArray().Any(f => f.GetProperty("name").GetString() == "Microsoft.WindowsDesktop.App")) {
        throw new InvalidDataException("The package must include the .NET 10 Windows Desktop runtime.");
    }

    foreach (string file in Directory.EnumerateFiles(package, "*", SearchOption.AllDirectories)) {
        string relative = GetRelativePath(package, file);

        if (Regex.IsMatch(relative, @"\.(pdb|pfx|key|ps1|cs|cpp)$|StoreConfig.*\.json$", RegexOptions.IgnoreCase)) {
            throw new InvalidDataException($"Unexpected file in package: {relative}");
        }

        if (Hash(file) != Hash(Combine(unpacked, relative))) {
            throw new InvalidDataException($"The packaged copy of {relative} differs from the build.");
        }
    }
}

static string Hash(string file) {

    using var stream = File.OpenRead(file);

    return StreamHash(stream);
}

static string StreamHash(Stream stream) => Convert.ToHexString(SHA256.HashData(stream));

static void Archive(string path, CompressionLevel compression, params string[] files) {

    using (var archive = ZipFile.Open(path, ZipArchiveMode.Create)) {
        foreach (string file in files) {
            archive.CreateEntryFromFile(file, GetFileName(file), compression);
        }
    }

    using var zip = ZipFile.OpenRead(path);

    if (zip.Entries.Count != files.Length) {
        throw new InvalidDataException($"Unexpected entries in {path}.");
    }

    foreach (string file in files) {
        var entry = zip.GetEntry(GetFileName(file));

        if (entry is not { Length: > 0 }) {
            throw new InvalidDataException($"Missing or empty {file} in {path}.");
        }

        using var stream = entry.Open();

        if (StreamHash(stream) != Hash(file)) {
            throw new InvalidDataException($"Corrupt {file} in {path}.");
        }
    }
}
