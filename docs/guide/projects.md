# Projects, packages and builds

[All chapters](README.md) · [Practice files](examples/README.md) · [Offline viewer](index.html#project)

[Watch the full demo](walkthroughs/projects.mp4) · 6 minutes · All 9 topics in one narrated video

**In this chapter**

- [Check project and launch settings](#check-project-and-launch-settings)
- [Define a startup set](#define-a-startup-set)
- [Trace a project dependency](#trace-a-project-dependency)
- [Search package sources](#search-package-sources)
- [Enable project user secrets](#enable-project-user-secrets)
- [Inspect dependency injection](#inspect-dependency-injection)
- [Check EF Core migration prerequisites](#check-ef-core-migration-prerequisites)
- [Find where build time went](#find-where-build-time-went)
- [Prepare a folder publish](#prepare-a-folder-publish)

## Check project and launch settings

[Watch the clip](clips/project.mp4) · 30 seconds · Walkthrough · Available in 0.1.19

Use a project’s Application page to confirm its output type and framework. A solution with several applications can build correctly while the toolbar starts a different project.

1. Open Project properties with Alt+Enter on a project.
2. Check the project, output type and target framework.
3. Open Debug to inspect launch profiles. Review edits before Apply.

Check Application for output type, framework, assembly name and default namespace. Build controls language and warning options. Inspect the project file when an imported value is unexpected.

On large solutions, right-click the solution and use **Choose projects to load**. Include projects needed for cross-project searches, preview and tests before relying on their results.

## Define a startup set

[Watch the clip](clips/startup.mp4) · 30 seconds · Setup tour · Available in 0.1.19

For a desktop client and an API, launch the API first. A set supports only one project marked Start for debugging. Use Start without debugging for the other programs. Check service readiness before connecting.

1. Open Choose startup projects from the palette.
2. Choose a launch action and profile for each runnable project.
3. Name the set and check its order before using it.

Ctrl+F5 starts the selected programs without debugging. F5 attaches to the one project marked Start. Choose a framework and launch profile for each row. None skips a project. Output prefixes lines with the project name.

A launch set controls startup order. A server may still be initializing when a client connects. Check each project independently if a multi-project launch fails.

## Trace a project dependency

[Watch the clip](clips/dependencies.mp4) · 28 seconds · Walkthrough · Available in 0.1.19

Check why a package exists before removing it. Follow a direct dependency down to the transitive package. A dependency loaded through reflection can look unused.

1. Find the installed package in NuGet packages.
2. Open Project dependencies and expand the project.
3. Select CommunityToolkit.Mvvm to see which project uses it.

Read the selected dependency’s explanation. Check direct references and the chain of packages that brought in a transitive version. References from imported files can require changes in that file.

Remove reference opens a review and triggers a restore after application. Test runtime-only paths, including plugin loading, before treating a reference as safe to remove.

## Search package sources

[Watch the clip](clips/packages.mp4) · 30 seconds · Setup tour · Additional options in 0.1.54

Use a local folder or a configured development feed for internal packages. If a package appears under All sources, check the source and version before installing.

1. Open NuGet packages and select a project.
2. Check Installed and Updates. Open Sources to review the feeds.
3. Choose a browse source. Inspect the version and mapping before Install.

Use **Sources** to inspect enabled feeds and the configuration file that supplies them. A failed source can yield partial results under All sources. Use Sign in and Try again for an authenticated feed.

Folder and authenticated searches can require SDK 8.0.200 or later. Check packageSourceMapping if the expected package is excluded. Legacy packages.config entries are read-only here.

## Enable project user secrets

[Watch the clip](clips/secrets.mp4) · 31 seconds · Setup tour · Requires a newer build than 0.1.19

Start in a development project. An ID in the project file identifies the store. The application still needs configuration support to load those values. The demo stops before enabling storage.

1. Choose Manage user secrets from the palette.
2. Check the selected project and whether it has a UserSecretsId.
3. Choose Enable user secrets and review the project edit.

The project ID may be committed. Secret values belong in the user store. Use names such as `Orders:BaseUrl` or `Items:0`. Keep values masked when recording a demo. Enabling storage does not install a configuration provider.

After moving a value out of appsettings, confirm that the application reads the development store. If a credential was ever committed, changing the file leaves the old value in history. Replace it at the issuer.

## Inspect dependency injection

[Watch the clip](clips/services.mp4) · 28 seconds · Walkthrough · Requires a newer build than 0.1.19

Find the implementation of OrderDesk. If you expect a single instance, verify the lifetime and check for registrations that occur later in startup.

1. Locate the AddSingleton and AddTransient registrations.
2. Open Service registrations and compare the lifetimes.
3. Filter by OrderDesk. Press Enter on its row to reach the registration.

Open a service to inspect its constructor tree and consumers. Check the Problems tab for cycles, missing services and long-lived objects capturing scoped dependencies. Refresh after editing registrations.

A later registration can change a single resolution while earlier ones remain in IEnumerable<T>. The report cannot fully interpret reflection, assembly scanning or other containers.

## Check EF Core migration prerequisites

[Watch the clip](clips/migrations.mp4) · 31 seconds · Setup tour · Requires a newer build than 0.1.19

Identify the project containing your context and the executable that supplies configuration. Verify the database target and inspect a migration script before applying changes. This example shows a project without EF Core.

1. Open EF Core migrations from Tools.
2. Check the project, startup project and configuration.
3. If the list is empty, check the EF Core references and dotnet ef.

Select the migrations project, startup project and context. Check the applied markers. Prefer generating and inspecting SQL before deciding whether to update a development database.

If discovery fails, verify tool availability, the design-time context and the selected configuration. Adding, removing or applying migrations can change project files or database state. Check the target before confirming.

## Find where build time went

[Watch the clip](clips/timing.mp4) · 63 seconds · Walkthrough · Available in 0.1.19

Use the same scope and configuration twice: compare a build with a build, or a rebuild with a rebuild. An up-to-date project makes a poor baseline for a full compile.

1. Choose Build › Rebuild with timing report: it rebuilds as usual, then reports.
2. Read the headline, then What stands out: any work that took an unusual share.
3. Projects shows each project's time, its share, and whether it was built.
4. Open Targets, then Tasks: what each step does, how long it took, and how often.
5. Open Compared with the previous run to see what got faster or slower.

A normal build does not create a timing report; Build with timing report times a build instead of a rebuild. Use Show last timing report or History to revisit one, and copy the table as text or save CSV. A project's time includes waiting on dependencies, so do not add project durations to infer elapsed time. A cancelled build may lack timings because MSBuild emits the summary at the end.

## Prepare a folder publish

[Watch the clip](clips/publish.mp4) · 33 seconds · Setup tour · Available in 0.1.19

Build the executable project first. Use an empty destination for a trial publish and check whether the target machine has the runtime. This example previews a Windows x64 package.

1. Open Publish and select the executable project and profile.
2. Choose Self-contained, Windows x64 and Produce a single file.
3. Read the generated command and output path before Publish.

Select an existing folder profile from Properties/PublishProfiles or set the options directly. Framework-dependent deployment needs the target runtime installed. Self-contained deployment includes it for the selected platform.

Verify output folder contents before enabling deletion. Build first if a framework is unavailable. After publishing, test the executable from the output directory on a representative machine.
