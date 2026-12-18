using WpfStudio.Workspace.EfMigrations;

namespace WpfStudio.Workspace.Tests;

/// <summary>
/// What <c>dotnet ef</c> prints, read back: the JSON after the build's progress lines, migrations with and without their
/// applied state, the files <c>migrations add</c> wrote, the tool's version, and its errors as one sentence for the window.
/// The texts are the tool's own (EF Core 3 to 9), so no test needs the tool installed.
/// </summary>
public sealed class EfMigrationsOutputTests
{
    private const string Contexts = """
        Build started...
        Build succeeded.
        [
          {
            "fullName": "Shop.Data.ShopContext",
            "safeName": "ShopContext",
            "name": "ShopContext",
            "assemblyQualifiedName": "Shop.Data.ShopContext, Shop.Data, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null"
          },
          {
            "fullName": "Shop.Reporting.ShopContext",
            "safeName": "Shop.Reporting.ShopContext",
            "name": "ShopContext",
            "assemblyQualifiedName": "Shop.Reporting.ShopContext, Shop.Data, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null"
          }
        ]
        """;

    [Fact]
    public void ContextsAreReadAfterTheBuildLinesWithTheNameContextTakes()
    {
        var contexts = EfMigrationsOutput.ReadContexts(Contexts);

        Assert.NotNull(contexts);
        Assert.Equal(["ShopContext", "Shop.Reporting.ShopContext"], contexts.Select(context => context.SafeName));
        Assert.Equal(["Shop.Data.ShopContext", "Shop.Reporting.ShopContext"], contexts.Select(context => context.FullName));
        Assert.All(contexts, context => Assert.Equal("ShopContext", context.Name));
    }

    [Fact]
    public void AnOlderToolWithoutSafeNamesAndWindowsLineEndsIsReadToo()
    {
        var output = "Build started...\r\nBuild succeeded.\r\n[\r\n  {\r\n    \"fullName\": \"Shop.Data.ShopContext\"\r\n  }\r\n]\r\n";

        var context = Assert.Single(EfMigrationsOutput.ReadContexts(output)!);

        Assert.Equal(new EfMigrationsContext("ShopContext", "Shop.Data.ShopContext", "ShopContext"), context);
    }

    [Fact]
    public void MigrationsKeepTheirAppliedStateInTheToolsOrder()
    {
        const string output = """
            Build started...
            Build succeeded.
            [
              {
                "id": "20240101120000_Initial",
                "name": "Initial",
                "safeName": "Initial",
                "applied": true
              },
              {
                "id": "20240202120000_AddOrders",
                "name": "AddOrders",
                "safeName": "AddOrders",
                "applied": false
              }
            ]
            """;

        var migrations = EfMigrationsOutput.ReadMigrations(output);

        Assert.Equal([new EfMigrationsMigration("20240101120000_Initial", "Initial", true), new EfMigrationsMigration("20240202120000_AddOrders", "AddOrders", false)], migrations);
        Assert.Null(EfMigrationsOutput.ConnectionProblem(output));
    }

    [Fact]
    public void WithoutTheDatabaseTheAppliedStateIsUnknownAndTheReasonIsKept()
    {
        const string output = """
            An error occurred while accessing the database. Continuing without the information provided by the database. Error: A network-related or instance-specific error occurred while establishing a connection to SQL Server.
            [
              {
                "id": "20240101120000_Initial",
                "name": "Initial",
                "safeName": "Initial",
                "applied": null
              }
            ]
            """;

        var migration = Assert.Single(EfMigrationsOutput.ReadMigrations(output)!);

        Assert.Null(migration.Applied);
        Assert.Equal("A network-related or instance-specific error occurred while establishing a connection to SQL Server.", EfMigrationsOutput.ConnectionProblem(output));
    }

    [Fact]
    public void AToolThatDoesNotReportAppliedOrNamesStillListsTheMigrations()
    {
        const string output = """
            [
              { "id": "20200101000000_Initial" },
              { "id": "20200102000000_Add_Index", "name": "Add_Index" }
            ]
            """;

        var migrations = EfMigrationsOutput.ReadMigrations(output);

        Assert.Equal([new EfMigrationsMigration("20200101000000_Initial", "Initial", null), new EfMigrationsMigration("20200102000000_Add_Index", "Add_Index", null)], migrations);
    }

    [Fact]
    public void AnEmptyListIsNotAMissingList()
    {
        Assert.Empty(EfMigrationsOutput.ReadMigrations("Build started...\nBuild succeeded.\n[]\n")!);
        Assert.Null(EfMigrationsOutput.ReadMigrations("Build started...\nBuild failed. Use dotnet build to see the errors.\n"));
    }

    [Fact]
    public void LinesThatOnlyStartLikeJsonAndTextAfterTheJsonAreIgnored()
    {
        var output = "[1] restored\n[warn] not json\n\u001b[90m[\n  { \"id\": \"20240101120000_Initial\", \"name\": \"Initial\", \"applied\": false }\n]\u001b[39m\nDone. To undo this action, use 'ef migrations remove'\n";

        var migration = Assert.Single(EfMigrationsOutput.ReadMigrations(output)!);

        Assert.Equal("Initial", migration.Name);
        Assert.False(migration.Applied);
    }

    [Fact]
    public void AddReportsTheFilesItWrote()
    {
        const string output = """
            Build started...
            Build succeeded.
            {
              "migrationFile": "C:\\Source\\Shop Data\\Migrations\\20240303120000_AddEmail.cs",
              "metadataFile": "C:\\Source\\Shop Data\\Migrations\\20240303120000_AddEmail.Designer.cs",
              "snapshotFile": "C:\\Source\\Shop Data\\Migrations\\ShopContextModelSnapshot.cs"
            }
            """;

        var files = EfMigrationsOutput.ReadAddedFiles(output);

        Assert.Equal(@"C:\Source\Shop Data\Migrations\20240303120000_AddEmail.cs", files?.MigrationFile);
        Assert.Equal(@"C:\Source\Shop Data\Migrations\ShopContextModelSnapshot.cs", files?.SnapshotFile);
    }

    [Fact]
    public void TheToolsVersionIsTheLineUnderItsTitle()
    {
        Assert.Equal("9.0.1", EfMigrationsOutput.ReadToolVersion("Entity Framework Core .NET Command-line Tools\n9.0.1\n"));
        Assert.Equal("10.0.0-rc.2.25502.107", EfMigrationsOutput.ReadToolVersion("Entity Framework Core .NET Command-line Tools\r\n10.0.0-rc.2.25502.107\r\n"));
        Assert.Null(EfMigrationsOutput.ReadToolVersion("Could not execute because the specified command or file was not found."));
        Assert.Equal(9, EfMigrationsOutput.MajorVersion("9.0.1"));
        Assert.Equal(10, EfMigrationsOutput.MajorVersion("10.0.0-rc.2"));
        Assert.Null(EfMigrationsOutput.MajorVersion("latest"));
    }

    [Fact]
    public void AMissingToolAndAnUnrestoredOneAreTold()
    {
        const string missing = """
            Could not execute because the specified command or file was not found.
            Possible reasons for this include:
              * You misspelled a built-in dotnet command.
              * You intended to execute a .NET program, but dotnet-ef does not exist.
              * You intended to run a global tool, but a dotnet-prefixed executable with this name could not be found on the PATH.
            """;
        const string unrestored = "Run \"dotnet tool restore\" to make the \"dotnet-ef\" command available.";

        Assert.True(EfMigrationsOutput.IsToolMissing(missing));
        Assert.False(EfMigrationsOutput.NeedsToolRestore(missing));
        Assert.True(EfMigrationsOutput.NeedsToolRestore(unrestored));
        Assert.False(EfMigrationsOutput.IsToolMissing(unrestored));
        Assert.Equal("The dotnet ef tool is not installed for this solution: install it as a local tool.", EfMigrationsOutput.Explain(missing, 1));
    }

    [Theory]
    [InlineData("Build started...\nBuild failed. Use dotnet build to see the errors.", "The build failed: fix its errors and try again.")]
    [InlineData("Build started...\nBuild succeeded.\nYour startup project 'ShopApp' doesn't reference Microsoft.EntityFrameworkCore.Design. This package is required for the Entity Framework Core Tools to work. Ensure your startup project is correct, install the package, and try again.",
        "The startup project does not reference Microsoft.EntityFrameworkCore.Design: add that package to it, or choose another startup project.")]
    [InlineData("More than one DbContext was found. Specify which one to use. Use the '-Context' parameter for PowerShell commands and the '--context' parameter for dotnet commands.",
        "The project has more than one context: choose one under Context.")]
    [InlineData("The migration '20240202120000_AddOrders' has already been applied to the database. Revert it and try again. If the migration has been applied to other databases, consider reverting its changes using a new migration instead.",
        "The last migration is applied to the database: update the database to the one before it first, or tick \"Also revert it in the database\".")]
    [InlineData("The name 'AddOrders' is used by an existing migration.", "A migration with that name exists already: choose another name.")]
    [InlineData("Unable to create a 'DbContext' of type ''. The exception 'Unable to resolve service for type 'Microsoft.EntityFrameworkCore.DbContextOptions`1[Shop.Data.ShopContext]' while attempting to activate 'Shop.Data.ShopContext'.' was thrown while attempting to create an instance.",
        "The tool could not create the context: register it with AddDbContext in the startup project, or add an IDesignTimeDbContextFactory.")]
    public void KnownErrorsBecomeAdvice(string output, string expected) => Assert.Equal(expected, EfMigrationsOutput.Explain(output, 1));

    [Fact]
    public void AnyOtherErrorGivesTheToolsFirstSentenceNotItsStackTrace()
    {
        const string output = """
            Build started...
            Build succeeded.
            System.InvalidOperationException: The connection string 'Shop' was not found. Add it to appsettings.json.
               at Microsoft.EntityFrameworkCore.Design.Internal.MigrationsOperations.UpdateDatabase(String targetMigration)
               at Microsoft.EntityFrameworkCore.Design.OperationExecutor.UpdateDatabaseImpl(String targetMigration)
            The connection string 'Shop' was not found. Add it to appsettings.json.
            """;

        Assert.Equal("The connection string 'Shop' was not found.", EfMigrationsOutput.Explain(output, 1));
        Assert.Equal("The tool stopped without saying why (exit code 3).", EfMigrationsOutput.Explain("Build started...\n\n", 3));
    }
}
