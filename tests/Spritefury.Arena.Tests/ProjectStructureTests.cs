using System.Xml.Linq;

namespace Spritefury.Arena.Tests;

public sealed class ProjectStructureTests
{
    private static readonly string RepositoryRoot = FindRepositoryRoot();

    [Fact]
    public void Solution_ContainsGameGodotTestsAndPackagerProjects()
    {
        var solution = File.ReadAllText(Path.Combine(RepositoryRoot, "Spritefury.Arena.slnx"));

        Assert.Contains("src/Spritefury.Arena.Game/Spritefury.Arena.Game.csproj", solution);
        Assert.Contains("src/Spritefury.Arena.Godot/Spritefury.Arena.Godot.csproj", solution);
        Assert.Contains("tests/Spritefury.Arena.Tests/Spritefury.Arena.Tests.csproj", solution);
        Assert.Contains("tools/Spritefury.Arena.Packager/Spritefury.Arena.Packager.csproj", solution);
        Assert.DoesNotContain("Spritefury.Arena.App", solution);
        Assert.DoesNotContain("Spritefury.Arena.Effects", solution);
    }

    [Fact]
    public void GodotHost_ReferencesArenaGameWithNoExternalImageDependencies()
    {
        var godot = LoadProject("src/Spritefury.Arena.Godot/Spritefury.Arena.Godot.csproj");

        Assert.Contains(
            godot.Descendants("ProjectReference"),
            x => ((string?)x.Attribute("Include"))?.EndsWith("Spritefury.Arena.Game.csproj", StringComparison.Ordinal) == true);
        Assert.DoesNotContain(
            godot.Descendants("PackageReference"),
            x => string.Equals((string?)x.Attribute("Include"), "SixLabors.ImageSharp", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void GodotAndroidExport_SupportsArmPhonesAndArm32TvsWithLeanback()
    {
        var presets = File.ReadAllText(Path.Combine(RepositoryRoot, "src/Spritefury.Arena.Godot/export_presets.cfg"));
        var exportScript = File.ReadAllText(Path.Combine(RepositoryRoot, "src/Spritefury.Arena.Godot/export-android.sh"));

        Assert.Contains("gradle_build/use_gradle_build=true", presets);
        Assert.Contains("architectures/armeabi-v7a=true", presets);
        Assert.Contains("architectures/arm64-v8a=true", presets);
        Assert.Contains("package/unique_name=\"com.superjmn.suppabattle.arena\"", presets);
        Assert.Contains("package/show_in_app_library=true", presets);
        Assert.Contains("package/show_in_android_tv=true", presets);
        Assert.Contains("UseMonoRuntime=true", exportScript);
        Assert.Contains("android.hardware.touchscreen", exportScript);
        Assert.Contains("android.hardware.faketouch", exportScript);
        Assert.Contains("android.software.leanback", exportScript);
    }

    [Fact]
    public void GodotProject_KeepsScreenOnAndUsesGlCompatibility()
    {
        var project = File.ReadAllText(Path.Combine(RepositoryRoot, "src/Spritefury.Arena.Godot/project.godot"));

        Assert.Contains("window/energy_saving/keep_screen_on=true", project);
        Assert.Contains("renderer/rendering_method=\"gl_compatibility\"", project);
        Assert.Contains("renderer/rendering_method.mobile=\"gl_compatibility\"", project);
    }

    [Fact]
    public void Rename_KeepsTheInstalledAppAndItsUserData()
    {
        var project = File.ReadAllText(Path.Combine(RepositoryRoot, "src/Spritefury.Arena.Godot/project.godot"));
        var presets = File.ReadAllText(Path.Combine(RepositoryRoot, "src/Spritefury.Arena.Godot/export_presets.cfg"));

        Assert.Contains("config/name=\"Spritefury\"", project);
        Assert.Contains("config/use_custom_user_dir=true", project);
        Assert.Contains("config/custom_user_dir_name=\"godot/app_userdata/SuppaBattle Arena\"", project);
        Assert.Contains("package/unique_name=\"com.superjmn.suppabattle.arena\"", presets);
    }

    [Fact]
    public void EngineProjects_AreReferencedThroughSubmodule()
    {
        var gitmodules = File.ReadAllText(Path.Combine(RepositoryRoot, ".gitmodules"));
        var game = LoadProject("src/Spritefury.Arena.Game/Spritefury.Arena.Game.csproj");
        var tests = LoadProject("tests/Spritefury.Arena.Tests/Spritefury.Arena.Tests.csproj");

        Assert.Contains("path = external/SuppaBattle", gitmodules);
        Assert.Contains("url = ../SuppaBattle.git", gitmodules);

        var references = game
            .Descendants("ProjectReference")
            .Concat(tests.Descendants("ProjectReference"))
            .Select(x => (string?)x.Attribute("Include"))
            .Where(x => x is not null)
            .Cast<string>()
            .ToArray();

        Assert.Contains(references, x => x.Contains(@"external\SuppaBattle\src\SuppaBattle.Core", StringComparison.Ordinal));
        Assert.DoesNotContain(references, x => x.Contains(@"..\..\..\Spritefury\", StringComparison.Ordinal));
    }

    [Fact]
    public void Packs_AreReferencedThroughThePublicSubmodule()
    {
        var gitmodules = File.ReadAllText(Path.Combine(RepositoryRoot, ".gitmodules"));

        Assert.Contains("path = packs", gitmodules);
        Assert.Contains("url = ../Spritefury.Packs.git", gitmodules);
    }

    [Fact]
    public void Packs_LoadAsAPlayableCollectionOfTheirOwn()
    {
        var session = new PackLoadService().Load(Path.Combine(RepositoryRoot, "packs"));

        Assert.True(session.IsPlayable);
        Assert.Equal(8, session.Combatants.Count);
    }

    [Fact]
    public void ArenaPackager_IsRepositoryLocalToolForPackArchives()
    {
        var solution = File.ReadAllText(Path.Combine(RepositoryRoot, "Spritefury.Arena.slnx"));
        var project = LoadProject("tools/Spritefury.Arena.Packager/Spritefury.Arena.Packager.csproj");
        var program = File.ReadAllText(Path.Combine(RepositoryRoot, "tools", "Spritefury.Arena.Packager", "Program.cs"));

        Assert.Contains("tools/Spritefury.Arena.Packager/Spritefury.Arena.Packager.csproj", solution);
        Assert.Contains(project.Descendants("ProjectReference"), x => ((string?)x.Attribute("Include"))?.EndsWith("Spritefury.Arena.Game.csproj", StringComparison.Ordinal) == true);
        Assert.Contains("spritefury-official.fury", program);
    }

    [Fact]
    public void Arena_DoesNotOwnPackReleaseWorkflow()
    {
        var workflowPath = Path.Combine(RepositoryRoot, ".github", "workflows", "pack-mix.yml");

        Assert.False(File.Exists(workflowPath), "Pack releases are built in the repository of each pack.");
    }

    [Fact]
    public void GameProject_GroupsCodeByDomainFolders()
    {
        var gameRoot = Path.Combine(RepositoryRoot, "src", "Spritefury.Arena.Game");

        Assert.True(Directory.Exists(Path.Combine(gameRoot, "Battle")));
        Assert.True(Directory.Exists(Path.Combine(gameRoot, "Packs")));
        Assert.True(Directory.Exists(Path.Combine(gameRoot, "Tower")));

        var gameRootFiles = Directory
            .EnumerateFiles(gameRoot, "*.cs", SearchOption.TopDirectoryOnly)
            .Where(path => !string.Equals(Path.GetFileName(path), "GlobalUsings.cs", StringComparison.Ordinal))
            .Select(path => Path.GetRelativePath(RepositoryRoot, path))
            .ToArray();

        Assert.Empty(gameRootFiles);
    }

    private static XDocument LoadProject(string relativePath)
    {
        return XDocument.Load(Path.Combine(RepositoryRoot, relativePath));
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Spritefury.Arena.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not find Spritefury.Arena.slnx.");
    }
}
