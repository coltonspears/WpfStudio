<#
.SYNOPSIS
Reads the groups CI runs the test projects in (.github/test-groups.json), after checking that no test is left out or run twice.

.DESCRIPTION
With -Matrix, prints the groups as the JSON of a GitHub Actions job matrix. With -Group or -Project, prints the projects to
run, each with the filter for "dotnet test" that selects its share of the classes, which is empty for a whole project.
tools/Invoke-TestGroup.ps1 runs them.

.PARAMETER Group
The id of a group in .github/test-groups.json.

.PARAMETER Project
One test project in place of a group, such as tests/WpfStudio.App.Tests.

.PARAMETER Matrix
Print the job matrix: every group, or only the project named by -Project.

.PARAMETER SolutionFilter
Also write a solution filter (.slnf) at this path with what the group builds: its test projects and the solution's projects
in their folders, which are fixtures, some of which a test project copies by path rather than references.
#>
[CmdletBinding()]
param(
    [string] $Group,
    [string] $Project,
    [switch] $Matrix,
    [string] $SolutionFilter
)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$groups = (Get-Content (Join-Path $root '.github/test-groups.json') -Raw | ConvertFrom-Json).groups
$inSolution = @(Select-String -Path (Join-Path $root 'WpfStudio.sln') -Pattern '"([^"]+\.csproj)"' | ForEach-Object { $_.Matches[0].Groups[1].Value -replace '\\', '/' })

# The test projects are the solution's tests/X/X.csproj. A project left out of the solution, such as a measurement harness, is
# not built or run by CI.
$testProjects = @($inSolution | Where-Object { $_ -match '^tests/([^/]+)/\1\.csproj$' } | ForEach-Object { $_ -replace '/[^/]+$', '' })

$entries = @(foreach ($g in $groups) { foreach ($p in $g.projects) { [pscustomobject]@{ Group = $g.id; Path = $p.path; Classes = $p.classes } } })
$problems = @(
    $testProjects | Where-Object { $_ -notin $entries.Path } | ForEach-Object { "$_ is in no group" }
    $entries.Path | Sort-Object -Unique | Where-Object { $_ -notin $testProjects } | ForEach-Object { "$_ is not a test project of WpfStudio.sln" }
    $groups.id | Group-Object | Where-Object Count -gt 1 | ForEach-Object { "two groups have the id $($_.Name)" }
    foreach ($shared in $entries | Group-Object Path) {
        $rest = @($shared.Group | Where-Object { $_.Classes -is [string] -and $_.Classes -eq 'rest' })
        $named = @($shared.Group | Where-Object { $_.Classes -isnot [string] } | ForEach-Object { $_.Classes } | Where-Object { $_ })
        if ($shared.Count -eq 1) {
            if ($null -ne $shared.Group[0].Classes) { "$($shared.Name) is in one group, which has to run all of it: leave out its classes" }
            continue
        }
        if ($rest.Count -ne 1) { "$($shared.Name) is in $($shared.Count) groups, and $($rest.Count) of them take the rest of its classes instead of one" }
        if (@($shared.Group | Where-Object { -not $_.Classes }).Count) { "$($shared.Name) is in $($shared.Count) groups, and one of them does not say which classes it takes" }
        foreach ($name in $named) {
            if ($name -notmatch '^\w+$') { "$($shared.Name): '$name' is not the start of a class name" }
            if (@($named | Where-Object { $_.StartsWith($name, [StringComparison]::OrdinalIgnoreCase) }).Count -gt 1) { "$($shared.Name): classes starting with $name are taken twice" }
        }
    }
)
if ($problems) { throw ".github/test-groups.json: $($problems -join '; ')." }

if ($Project) {
    $folder = ($Project -replace '\\', '/' -replace '/[^/]+\.csproj$', '').TrimEnd('/')
    if ($folder -notin $testProjects) { throw "$Project is not a test project of WpfStudio.sln. They are: $($testProjects -join ', ')." }
    $groups = @([pscustomobject]@{ id = 'project'; name = $folder -replace '^tests/', ''; projects = @([pscustomobject]@{ path = $folder }) })
    $Group = 'project'
}
if ($Matrix) {
    ConvertTo-Json -Compress -Depth 4 @{ include = @($groups | ForEach-Object { [ordered]@{ group = $_.id; name = $_.name } }) }
    return
}

$chosen = $groups | Where-Object id -eq $Group
if (-not $chosen) { throw "No test group is called '$Group'. They are: $($groups.id -join ', ')." }
$run = @(foreach ($p in $chosen.projects) {
    $namespace = $p.path -replace '^.*/', ''
    $filter = if ($null -eq $p.classes) { '' }
        elseif ($p.classes -is [string]) {
            # The opposite of what the other groups select, so that together they run every test once.
            $others = $entries | Where-Object { $_.Path -eq $p.path -and $_.Classes -isnot [string] } | ForEach-Object { $_.Classes }
            ($others | ForEach-Object { "FullyQualifiedName!~$namespace.$_" }) -join '&'
        }
        else { ($p.classes | ForEach-Object { "FullyQualifiedName~$namespace.$_" }) -join '|' }
    [pscustomobject]@{ Path = $p.path; Filter = $filter }
})

if ($SolutionFilter) {
    $build = @(foreach ($r in $run) { $inSolution | Where-Object { $_.StartsWith("$($r.Path)/", [StringComparison]::OrdinalIgnoreCase) } }) | Sort-Object -Unique
    $file = [IO.Path]::GetFullPath($SolutionFilter, $PWD.Path)
    @{ solution = @{ path = [IO.Path]::GetRelativePath((Split-Path $file), (Join-Path $root 'WpfStudio.sln')); projects = @($build | ForEach-Object { $_ -replace '/', '\' }) } } |
        ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $file -Encoding utf8
}
$run
