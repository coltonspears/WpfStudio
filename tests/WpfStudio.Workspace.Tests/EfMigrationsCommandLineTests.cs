using WpfStudio.Contracts;
using WpfStudio.Workspace.EfMigrations;

namespace WpfStudio.Workspace.Tests;

/// <summary>
/// The exact <c>dotnet ef</c> command lines of the migrations window, the name check of Add migration, and what the window
/// reads from the workspace and the tool manifest without running anything.
/// </summary>
public sealed class EfMigrationsCommandLineTests
{
    private const string Project = @"C:\Source\Shop Data\Shop.Data.csproj";
    private const string Startup = @"C:\Source\Shop App\Shop.App.csproj";

    [Fact]
    public void EveryCommandNamesBothProjectsAndLeavesColourOut()
    {
        var target = new EfMigrationsTarget(Project, Startup);

        Assert.Equal(["ef", "dbcontext", "list", "--json", "--project", Project, "--startup-project", Startup, "--no-color"], EfMigrationsCommandLine.ListContexts(target));
        Assert.Equal(["ef", "migrations", "list", "--json", "--project", Project, "--startup-project", Startup, "--no-color"], EfMigrationsCommandLine.ListMigrations(target));
    }

    [Fact]
    public void TheContextConfigurationFrameworkAndNoBuildFollowTheChoices()
    {
        var target = new EfMigrationsTarget(Project, Startup, "ShopContext", "Release", "net9.0-windows", NoBuild: true);

        Assert.Equal(["ef", "migrations", "list", "--json", "--project", Project, "--startup-project", Startup, "--context", "ShopContext", "--configuration", "Release",
            "--framework", "net9.0-windows", "--no-build", "--no-color"], EfMigrationsCommandLine.ListMigrations(target));
        // Listing contexts is how the window learns them, so it never names one.
        Assert.DoesNotContain("--context", EfMigrationsCommandLine.ListContexts(target));
    }

    [Fact]
    public void AddRemoveUpdateAndScriptHaveTheirOwnArguments()
    {
        var target = new EfMigrationsTarget(Project, Startup, "ShopContext");
        string[] tail = ["--project", Project, "--startup-project", Startup, "--context", "ShopContext", "--no-color"];

        Assert.Equal(["ef", "migrations", "add", "AddEmail", "--output-dir", @"Data\Migrations", "--json", .. tail], EfMigrationsCommandLine.AddMigration(target, " AddEmail ", @"Data\Migrations"));
        Assert.Equal(["ef", "migrations", "add", "AddEmail", "--json", .. tail], EfMigrationsCommandLine.AddMigration(target, "AddEmail", null));
        Assert.Equal(["ef", "migrations", "remove", .. tail], EfMigrationsCommandLine.RemoveMigration(target, force: false));
        Assert.Equal(["ef", "migrations", "remove", "--force", .. tail], EfMigrationsCommandLine.RemoveMigration(target, force: true));
        Assert.Equal(["ef", "database", "update", "20240101120000_Initial", .. tail], EfMigrationsCommandLine.UpdateDatabase(target, "20240101120000_Initial"));
        Assert.Equal(["ef", "database", "update", "0", .. tail], EfMigrationsCommandLine.UpdateDatabase(target, EfMigrationsCommandLine.EmptyDatabase));
        Assert.Equal(["ef", "migrations", "script", "0", "20240202120000_AddOrders", "--idempotent", "--output", @"C:\Temp\Shop script.sql", .. tail],
            EfMigrationsCommandLine.Script(target, "0", "20240202120000_AddOrders", @"C:\Temp\Shop script.sql"));
    }

    [Fact]
    public void TheToolsOwnCommandsAndTheDisplayedLine()
    {
        Assert.Equal(["ef", "--version"], EfMigrationsCommandLine.ToolVersion());
        Assert.Equal(["new", "tool-manifest"], EfMigrationsCommandLine.NewToolManifest());
        Assert.Equal(["tool", "install", "dotnet-ef", "--local", "--version", "9.*"], EfMigrationsCommandLine.InstallTool("9.*"));
        Assert.Equal(["tool", "install", "dotnet-ef", "--local"], EfMigrationsCommandLine.InstallTool(null));
        Assert.Equal(["tool", "restore"], EfMigrationsCommandLine.RestoreTools());
        var update = EfMigrationsCommandLine.UpdateDatabase(new EfMigrationsTarget(Project, Startup, NoBuild: true), "Initial");
        Assert.Equal("dotnet ef database update Initial --project \"C:\\Source\\Shop Data\\Shop.Data.csproj\" --startup-project \"C:\\Source\\Shop App\\Shop.App.csproj\" --no-build --no-color",
            EfMigrationsCommandLine.Display(update));
    }

    [Theory]
    [InlineData("AddCustomerEmail", "")]
    [InlineData("_Fix2", "")]
    [InlineData("Größe", "")]
    [InlineData("", "Type a name for the migration, such as AddCustomerEmail.")]
    [InlineData("1Bad", "A migration name cannot start with a digit: it becomes a C# class name.")]
    [InlineData("Add Email", "Use only letters, digits and underscores: the name becomes a C# class name.")]
    [InlineData("Add-Email", "Use only letters, digits and underscores: the name becomes a C# class name.")]
    [InlineData("class", "\"class\" is a C# keyword: choose another name.")]
    [InlineData("migration", "\"Migration\" is the class every migration derives from: choose another name.")]
    [InlineData("addorders", "A migration named addorders exists already: choose another name.")]
    public void TheNameMustBeANewCSharpIdentifier(string name, string reason) => Assert.Equal(reason, EfMigrationsNames.Check(name, ["Initial", "AddOrders"]));

    [Fact]
    public void ProjectsThatUseEfCoreAreFoundFromTheirPackages()
    {
        static WorkspaceProject With(params ProjectDependency[] dependencies) => new("id", "P", @"C:\P\P.csproj", "net9.0", null, false, [], Dependencies: dependencies);

        Assert.True(EfMigrationsTool.ReferencesEfCore(With(new ProjectDependency("Package", "Microsoft.EntityFrameworkCore.SqlServer", "9.0.1"))));
        Assert.True(EfMigrationsTool.ReferencesEfCore(With(new ProjectDependency("Package", "Npgsql.EntityFrameworkCore.PostgreSQL", "8.0.4"))));
        Assert.False(EfMigrationsTool.ReferencesEfCore(With(new ProjectDependency("Package", "Microsoft.EntityFrameworkCore.Design", "9.0.1"))));
        Assert.False(EfMigrationsTool.ReferencesEfCore(With(new ProjectDependency("Package", "CommunityToolkit.Mvvm", "8.4.0"), new ProjectDependency("Project", "Microsoft.EntityFrameworkCore"))));
        Assert.False(EfMigrationsTool.ReferencesEfCore(new("id", "P", @"C:\P\P.csproj", "net9.0", null, false, [])));

        Assert.Equal(9, EfMigrationsTool.EfCoreMajor(With(new ProjectDependency("Package", "Npgsql.EntityFrameworkCore.PostgreSQL", "8.0.4"), new ProjectDependency("Package", "Microsoft.EntityFrameworkCore", "9.0.1"))));
        Assert.Equal(8, EfMigrationsTool.EfCoreMajor(With(new ProjectDependency("Package", "Microsoft.EntityFrameworkCore.Sqlite", "[8.0.0, 9.0.0)"))));
        Assert.Null(EfMigrationsTool.EfCoreMajor(With(new ProjectDependency("Package", "Microsoft.EntityFrameworkCore", null))));
        Assert.Equal(["9.*", null], EfMigrationsTool.InstallChoices(9, "Shop.Data").Select(choice => choice.Version));
        Assert.Equal("9.* (matches EF Core 9 in Shop.Data)", EfMigrationsTool.InstallChoices(9, "Shop.Data")[0].Text);
        Assert.Equal([null], EfMigrationsTool.InstallChoices(null).Select(choice => choice.Version));
    }

    [Fact]
    public void TheNearestToolManifestAndTheVersionItLists()
    {
        var root = Directory.CreateTempSubdirectory("WpfStudio-EfMigrations-").FullName;
        try
        {
            var solution = Directory.CreateDirectory(Path.Combine(root, "src", "Shop")).FullName;
            Assert.False(EfMigrationsTool.FindManifest(solution)?.StartsWith(root, StringComparison.Ordinal) ?? false);

            var manifest = Path.Combine(Directory.CreateDirectory(Path.Combine(root, ".config")).FullName, "dotnet-tools.json");
            File.WriteAllText(manifest, """{ "version": 1, "isRoot": true, "tools": { "dotnet-ef": { "version": "9.0.1", "commands": [ "dotnet-ef" ] } } }""");
            Assert.Equal(manifest, EfMigrationsTool.FindManifest(solution));
            Assert.Equal("9.0.1", EfMigrationsTool.LocalVersion(manifest));

            File.WriteAllText(manifest, """{ "version": 1, "isRoot": true, "tools": { "dotnet-format": { "version": "5.1.0", "commands": [ "dotnet-format" ] } } }""");
            Assert.Null(EfMigrationsTool.LocalVersion(manifest));
            File.WriteAllText(manifest, "{ not json");
            Assert.Null(EfMigrationsTool.LocalVersion(manifest));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
