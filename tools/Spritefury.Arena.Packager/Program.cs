using Spritefury.Arena.Game.Packs;

if (args.Any(x => x is "-h" or "--help"))
{
    WriteUsage();
    return 0;
}

var repositoryRoot = FindRepositoryRoot();
var sourceRoot = Path.GetFullPath(TryReadOption(args, "--source") ?? DefaultSource(repositoryRoot));
var outputPath = Path.GetFullPath(TryReadOption(args, "--output") ?? Path.Combine(repositoryRoot, "artifacts", "spritefury-official.fury"));

try
{
    var created = PackArchiveBuilder.Create(sourceRoot, outputPath);
    Console.WriteLine($"Created pack archive: {created.ArchivePath}");
    Console.WriteLine($"Source root: {created.SourceRoot}");
    Console.WriteLine($"Source packs: {string.Join(", ", created.SourcePackIds)}");

    // Folders with their own install manifest are expansions: one archive each, next to the base collection.
    var expansionsRoot = Path.Combine(Path.GetDirectoryName(outputPath)!, "expansions");
    if (Directory.Exists(expansionsRoot))
    {
        foreach (var stale in Directory.EnumerateFiles(expansionsRoot, "*.fury"))
        {
            File.Delete(stale);
        }
    }

    foreach (var product in PackDirectoryDiscovery.DiscoverNestedProducts(sourceRoot))
    {
        var expansion = PackArchiveBuilder.Create(
            product,
            Path.Combine(expansionsRoot, $"{Path.GetFileName(product)}.fury"),
            [sourceRoot]);
        Console.WriteLine($"Created expansion archive: {expansion.ArchivePath}");
    }

    return 0;
}
catch (Exception exception)
{
    Console.Error.WriteLine(exception.Message);
    return 1;
}

static string? TryReadOption(string[] args, string option)
{
    for (var index = 0; index < args.Length - 1; index++)
    {
        if (args[index] == option)
        {
            return args[index + 1];
        }
    }

    return null;
}

static string FindRepositoryRoot()
{
    for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
    {
        if (File.Exists(Path.Combine(directory.FullName, "Spritefury.Arena.slnx")))
        {
            return directory.FullName;
        }
    }

    return Directory.GetCurrentDirectory();
}

static string DefaultSource(string repositoryRoot)
{
    var collection = Path.Combine(repositoryRoot, "packs");
    return File.Exists(Path.Combine(collection, "arena.install.json"))
        ? collection
        : StageSamplePacks(repositoryRoot);
}

// The engine's sample packs carry no install manifest, so the archive is built from a copy that has one.
static string StageSamplePacks(string repositoryRoot)
{
    var samples = Path.Combine(repositoryRoot, "external", "SuppaBattle", "packs");
    var staged = Path.Combine(repositoryRoot, "artifacts", "sample-packs");
    if (Directory.Exists(staged))
    {
        Directory.Delete(staged, recursive: true);
    }

    foreach (var file in Directory.EnumerateFiles(samples, "*", SearchOption.AllDirectories))
    {
        var target = Path.Combine(staged, Path.GetRelativePath(samples, file));
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(file, target);
    }

    ArenaInstallManifest.Write(staged, ArenaInstallManifest.Create("spritefury-samples", "Spritefury Samples"));
    return staged;
}

static void WriteUsage()
{
    Console.WriteLine("Usage: Spritefury.Arena.Packager [--source <pack-root>] [--output <archive.fury>]");
    Console.WriteLine("Expansions (folders with their own arena.install.json) go to expansions/ next to the output.");
    Console.WriteLine("Default source: <repo>/packs when it has a pack collection, else the sample packs in <repo>/external/SuppaBattle/packs");
    Console.WriteLine("Default output: <repo>/artifacts/spritefury-official.fury");
}
