[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release',
    [switch]$SelfContained,
    [switch]$SkipTests,
    [switch]$SkipDebuggerDownload,
    [switch]$Zip,
    # Where Help > Check for updates looks for newer releases of this package, as owner/name on GitHub.
    # Not -Repository: PowerShell names are case-insensitive, and $repository below is the source folder.
    [ValidatePattern('^[A-Za-z0-9-]+/[A-Za-z0-9._-]+$')][string]$ReleaseRepository = 'coltonspears/WpfStudio'
)
$ErrorActionPreference = 'Stop'
$repository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$artifacts = [IO.Path]::GetFullPath((Join-Path $repository 'artifacts'))
$destination = [IO.Path]::GetFullPath((Join-Path $artifacts 'WpfStudio'))
$staging = [IO.Path]::GetFullPath((Join-Path $artifacts ('publish-' + [Guid]::NewGuid().ToString('N'))))
# Where .github/workflows/pages.yml publishes docs/guide, with its videos.
$guideSite = 'https://coltonspears.github.io/WpfStudio/guide/'

function Assert-ArtifactPath([string]$Path) {
    $absolute = [IO.Path]::GetFullPath($Path)
    $allowedPrefix = $artifacts.TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
    if (-not $absolute.StartsWith($allowedPrefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to change a path outside the repository artifacts directory: $absolute"
    }
}

# The copy lists below are hand-written, so check that every relative link in the
# packaged Markdown opens a file inside the portable folder.
function Assert-PackageLinks([string[]]$Documents) {
    $packageRoot = $staging.TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
    $broken = foreach ($document in $Documents) {
        foreach ($match in [regex]::Matches([IO.File]::ReadAllText($document), '\]\(<?([^)\s>]+)')) {
            $link = $match.Groups[1].Value
            if ($link -match '^(#|[a-z][a-z0-9+.-]*:)') { continue }
            $relative = [Uri]::UnescapeDataString(($link -split '[#?]', 2)[0])
            $target = [IO.Path]::GetFullPath((Join-Path (Split-Path $document -Parent) $relative))
            if (-not $target.StartsWith($packageRoot, [StringComparison]::OrdinalIgnoreCase) -or -not (Test-Path -LiteralPath $target)) {
                "$([IO.Path]::GetRelativePath($staging, $document)) -> $link"
            }
        }
    }
    if ($broken) { throw "Published package has links to files it does not contain. Copy them in tools/Publish.ps1:`n$($broken -join "`n")" }
}

# Copies docs without the user guide's videos: they are about 500 MB, and a checkout without Git LFS, such as the release
# runner's, has only pointers to them. The packaged guide's links to them, which its player follows too, lead to the
# published guide instead.
function Copy-PackageDocumentation([string]$Folder) {
    $source = Join-Path $repository 'docs'
    $guide = (Join-Path $source 'guide') + [IO.Path]::DirectorySeparatorChar
    foreach ($file in Get-ChildItem -LiteralPath $source -Recurse -File -Force) {
        if ($file.Extension -eq '.mp4' -and $file.FullName.StartsWith($guide, [StringComparison]::OrdinalIgnoreCase)) { continue }
        $target = Join-Path $Folder ([IO.Path]::GetRelativePath($source, $file.FullName))
        New-Item -ItemType Directory -Path (Split-Path $target -Parent) -Force | Out-Null
        Copy-Item -LiteralPath $file.FullName -Destination $target -Force
        if ($file.Extension -notin '.md', '.html') { continue }
        $text = [IO.File]::ReadAllText($file.FullName)
        $online = [regex]::Replace($text, '(?<=\]\(<?|\bhref=")[^")>\s#?:]+\.mp4(?=[")>])', {
            param($match)
            $video = [IO.Path]::GetFullPath((Join-Path $file.DirectoryName ([Uri]::UnescapeDataString($match.Value))))
            if (-not $video.StartsWith($guide, [StringComparison]::OrdinalIgnoreCase)) { return $match.Value }
            if (-not (Test-Path -LiteralPath $video -PathType Leaf)) { throw "$($file.FullName) links to $($match.Value), which does not exist." }
            $guideSite + ([IO.Path]::GetRelativePath($guide, $video) -replace '\\', '/')
        })
        if ($online -cne $text) { [IO.File]::WriteAllText($target, $online, [Text.UTF8Encoding]::new($false)) }
    }
}

# A checkout without Git LFS has a small text file, a pointer, in place of each file LFS stores. In the package it would
# be a file that does not open.
function Assert-NoLfsPointers {
    $pointers = @(foreach ($file in Get-ChildItem -LiteralPath $staging -Recurse -File -Force | Where-Object Length -lt 1024) {
        if ([IO.File]::ReadAllText($file.FullName).StartsWith('version https://git-lfs.github.com/spec/', [StringComparison]::Ordinal)) {
            [IO.Path]::GetRelativePath($staging, $file.FullName)
        }
    })
    if ($pointers) { throw "Published package has $($pointers.Count) Git LFS pointers in place of files. Leave them out in tools/Publish.ps1, or run git lfs pull first:`n$($pointers -join "`n")" }
}

function Invoke-DotNet([string[]]$Arguments) {
    & dotnet @Arguments '-m:2'
    if ($LASTEXITCODE -ne 0) { throw "dotnet $($Arguments -join ' ') failed with exit code $LASTEXITCODE" }
}

function Export-PackageNotices {
    $noticeDirectory = Join-Path $staging 'licenses'
    New-Item -ItemType Directory -Path $noticeDirectory -Force | Out-Null
    foreach ($license in @(
        'AvalonEdit-LICENSE.txt',
        'Community.VisualStudio.VSCT-LICENSE.txt',
        'dotnet-wpf-LICENSE.txt',
        'MaterialDesignInXamlToolkit-LICENSE.txt',
        'Roslyn-Apache-2.0-LICENSE.txt',
        'theme-converter-for-vs-LICENSE.txt',
        'VS-Theme-Editor-LICENSE.txt'
    )) {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot "licenses/$license") -Destination $noticeDirectory
    }
    Copy-Item -LiteralPath (Join-Path $repository 'third_party/vs-editor-api/LICENSE') -Destination (Join-Path $noticeDirectory 'vs-editor-api-LICENSE.txt')
    $inventory = [Collections.Generic.Dictionary[string, object]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($project in @(
        'WpfStudio.App',
        'WpfStudio.WorkspaceHost',
        'WpfStudio.PreviewHost',
        'WpfStudio.PreviewHost.Framework',
        'WpfStudio.PreviewHost.Framework32',
        'WpfStudio.ProfilingHost',
        'WpfStudio.Inspection.StartupHook',
        'WpfStudio.Inspection.Agent'
    )) {
        $assetsPath = Join-Path $repository "src/$project/obj/project.assets.json"
        $assets = Get-Content -LiteralPath $assetsPath -Raw | ConvertFrom-Json
        foreach ($library in $assets.libraries.PSObject.Properties) {
            if ($library.Value.type -ne 'package' -or $inventory.ContainsKey($library.Name)) { continue }
            $packageDirectory = $null
            foreach ($folder in $assets.packageFolders.PSObject.Properties.Name) {
                $candidate = Join-Path $folder $library.Value.path
                if (Test-Path -LiteralPath $candidate) { $packageDirectory = $candidate; break }
            }
            if (-not $packageDirectory) { throw "Package cache directory missing for $($library.Name)" }
            $nuspecFile = Get-ChildItem -LiteralPath $packageDirectory -Filter '*.nuspec' | Select-Object -First 1
            [xml]$nuspec = Get-Content -LiteralPath $nuspecFile.FullName -Raw
            $metadata = $nuspec.SelectSingleNode("/*[local-name()='package']/*[local-name()='metadata']")
            $license = $metadata.SelectSingleNode("*[local-name()='license']")
            $licenseUrl = $metadata.SelectSingleNode("*[local-name()='licenseUrl']")
            $projectUrl = $metadata.SelectSingleNode("*[local-name()='projectUrl']")
            $safeName = $library.Name.Replace('/', '-')
            $packageNotices = Join-Path $noticeDirectory $safeName
            New-Item -ItemType Directory -Path $packageNotices -Force | Out-Null
            Copy-Item -LiteralPath $nuspecFile.FullName -Destination $packageNotices
            $licenseFiles = @(Get-ChildItem -LiteralPath $packageDirectory -File | Where-Object { $_.Name -match '^(LICENSE|LICENCE|NOTICE|THIRD[-.]?PARTY)' })
            if ($license -and $license.type -eq 'file') {
                $declaredFile = Join-Path $packageDirectory $license.InnerText
                if (Test-Path -LiteralPath $declaredFile) { $licenseFiles += Get-Item -LiteralPath $declaredFile }
            }
            if ($licenseFiles.Count -gt 0) {
                $licenseFiles | Sort-Object FullName -Unique | Copy-Item -Destination $packageNotices -Force
            }
            $inventory.Add($library.Name, [ordered]@{
                package = $library.Name
                licenseType = if ($license) { $license.type } else { $null }
                license = if ($license) { $license.InnerText } else { $null }
                licenseUrl = if ($licenseUrl) { $licenseUrl.InnerText } else { $null }
                projectUrl = if ($projectUrl) { $projectUrl.InnerText } else { $null }
            })
        }
    }
    $packagesJson = @($inventory.Values | Sort-Object { $_.package }) | ConvertTo-Json -Depth 5
    [IO.File]::WriteAllText((Join-Path $staging 'THIRD-PARTY-PACKAGES.json'), $packagesJson, [Text.UTF8Encoding]::new($false))
}

Push-Location $repository
try {
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'Install the .NET 10 SDK before packaging WpfStudio.' }
    if (-not ((& dotnet --list-sdks) -match '^10\.')) { throw 'The .NET 10 SDK is required.' }
    $debugger = Join-Path $PSScriptRoot 'netcoredbg/netcoredbg.exe'
    if (-not (Test-Path -LiteralPath $debugger)) {
        if ($SkipDebuggerDownload) { throw 'Pinned debugger is missing. Run tools/Get-Debugger.ps1 or omit -SkipDebuggerDownload.' }
        & (Join-Path $PSScriptRoot 'Get-Debugger.ps1')
    }
    if (-not $SkipTests) { Invoke-DotNet @('test', (Join-Path $repository 'WpfStudio.sln'), '-c', $Configuration, '--verbosity', 'minimal') }
    New-Item -ItemType Directory -Path $staging -Force | Out-Null
    $selfContainedValue = if ($SelfContained) { 'true' } else { 'false' }
    # The application and its .NET hosts are compiled ahead of time (ReadyToRun), so a start does not compile them again.
    # The application project takes the request by a name of its own and says why; it leaves Roslyn as it is.
    Invoke-DotNet @('publish', 'src/WpfStudio.App/WpfStudio.App.csproj', '-c', $Configuration, '-r', 'win-x64', '--self-contained', $selfContainedValue, '-p:PublishSingleFile=false', '-p:AppReadyToRun=true', '-o', $staging)
    # Preserve the entire worker publication, including Roslyn BuildHost-netcore and its dependency files.
    # ReadyToRun about doubles its size. Roslyn's packages are IL only, so without it every worker start compiles them again.
    Invoke-DotNet @('publish', 'src/WpfStudio.WorkspaceHost/WpfStudio.WorkspaceHost.csproj', '-c', $Configuration, '-r', 'win-x64', '--self-contained', $selfContainedValue, '-p:PublishSingleFile=false', '-p:PublishReadyToRun=true', '-o', (Join-Path $staging 'WorkspaceHost'))
    Invoke-DotNet @('publish', 'src/WpfStudio.PreviewHost/WpfStudio.PreviewHost.csproj', '-c', $Configuration, '-f', 'net10.0-windows', '-r', 'win-x64', '--self-contained', $selfContainedValue, '-p:PublishSingleFile=false', '-p:PublishReadyToRun=true', '-o', (Join-Path $staging 'PreviewHost'))
    # .NET Framework projects preview on the runtime Windows includes, in the bitness they run in. Both executables share their AnyCPU libraries.
    Invoke-DotNet @('publish', 'src/WpfStudio.PreviewHost.Framework/WpfStudio.PreviewHost.Framework.csproj', '-c', $Configuration, '-o', (Join-Path $staging 'PreviewHost.Framework'))
    Invoke-DotNet @('publish', 'src/WpfStudio.PreviewHost.Framework32/WpfStudio.PreviewHost.Framework32.csproj', '-c', $Configuration, '-o', (Join-Path $staging 'PreviewHost.Framework'))
    Invoke-DotNet @('publish', 'src/WpfStudio.ProfilingHost/WpfStudio.ProfilingHost.csproj', '-c', $Configuration, '-r', 'win-x64', '--self-contained', $selfContainedValue, '-p:PublishSingleFile=false', '-p:PublishReadyToRun=true', '-o', (Join-Path $staging 'ProfilingHost'))
    # A self-contained x86 worker supports legacy 32-bit Framework dumps even when
    # the machine has only the x64 .NET runtime installed.
    Invoke-DotNet @('publish', 'src/WpfStudio.ProfilingHost/WpfStudio.ProfilingHost.csproj', '-c', $Configuration, '-r', 'win-x86', '--self-contained', 'true', '-p:PublishSingleFile=false', '-o', (Join-Path $staging 'ProfilingHost/x86'))
    $inspectionDirectory = Join-Path $staging 'Inspection'
    New-Item -ItemType Directory -Path $inspectionDirectory -Force | Out-Null
    # Injected libraries run on the target's .NET/WPF runtime. Publish them
    # independently so the IDE's RID/self-contained settings cannot leak in.
    Invoke-DotNet @('publish', 'src/WpfStudio.Inspection.StartupHook/WpfStudio.Inspection.StartupHook.csproj', '-c', $Configuration, '--self-contained', 'false', '-o', $inspectionDirectory)
    Invoke-DotNet @('publish', 'src/WpfStudio.Inspection.Agent/WpfStudio.Inspection.Agent.csproj', '-c', $Configuration, '--self-contained', 'false', '-o', $inspectionDirectory)

    $required = @(
        'WpfStudio.exe',
        'WpfStudio.Mcp.dll',
        'WpfStudio.Bridge.dll',
        'WpfStudio.Extensibility.dll',
        'WpfStudio.Extensions.dll',
        'WpfStudio.Extensions.Host.dll',
        'WpfStudio.LanguageServers.dll',
        'WpfStudio.VisualStudio.Compat.dll',
        'WpfStudio.VisualStudio.Editor.dll',
        'ModelContextProtocol.AspNetCore.dll',
        'WorkspaceHost/WpfStudio.WorkspaceHost.dll',
        'PreviewHost/WpfStudio.PreviewHost.exe',
        'PreviewHost/WpfStudio.PreviewHost.dll',
        'PreviewHost/WpfStudio.PreviewHost.deps.json',
        'ProfilingHost/WpfStudio.ProfilingHost.dll',
        'ProfilingHost/Microsoft.Diagnostics.Tracing.TraceEvent.dll',
        'ProfilingHost/x86/WpfStudio.ProfilingHost.exe',
        'PreviewHost/WpfStudio.PreviewHost.runtimeconfig.json',
        'PreviewHost/WpfStudio.Wpf.PropertyEditing.dll',
        'PreviewHost/WpfStudio.Wpf.Diagnostics.dll',
        'PreviewHost/WpfStudio.Inspection.Protocol.dll',
        'PreviewHost.Framework/WpfStudio.PreviewHost.Framework.exe',
        'PreviewHost.Framework/WpfStudio.PreviewHost.Framework.exe.config',
        'PreviewHost.Framework/WpfStudio.PreviewHost.Framework32.exe',
        'PreviewHost.Framework/WpfStudio.PreviewHost.Framework32.exe.config',
        'PreviewHost.Framework/WpfStudio.PreviewHost.dll',
        'PreviewHost.Framework/WpfStudio.Contracts.dll',
        'PreviewHost.Framework/WpfStudio.Inspection.Protocol.dll',
        'PreviewHost.Framework/WpfStudio.Wpf.PropertyEditing.dll',
        'PreviewHost.Framework/WpfStudio.Wpf.Diagnostics.dll',
        'PreviewHost.Framework/StreamJsonRpc.dll',
        'PreviewHost.Framework/Newtonsoft.Json.dll',
        'Inspection/WpfStudio.Inspection.StartupHook.dll',
        'Inspection/WpfStudio.Inspection.Agent.dll',
        'Inspection/WpfStudio.Inspection.Protocol.dll',
        'Inspection/WpfStudio.Wpf.PropertyEditing.dll',
        'Inspection/WpfStudio.Wpf.Diagnostics.dll',
        'WorkspaceHost/BuildHost-netcore/Microsoft.CodeAnalysis.Workspaces.MSBuild.BuildHost.dll',
        'Assets/Terminal/index.html',
        'Assets/Terminal/xterm.js',
        'debugger/netcoredbg.exe',
        'onnxruntime.dll',
        'CodeAssist/Models/members/2.0.0/manifest.json',
        'CodeAssist/Models/members/2.0.0/model.onnx',
        'CodeAssist/Models/lines/3.0.0/manifest.json',
        'CodeAssist/Models/lines/3.0.0/model.onnx',
        'CodeAssist/Models/lines/3.0.0/tokenizer.json',
        'CodeAssist/Models/lines/4.0.0/manifest.json',
        'CodeAssist/Models/lines/4.0.0/model.onnx',
        'CodeAssist/Models/lines/4.0.0/tokenizer.json'
    )
    foreach ($relative in $required) {
        if (-not (Test-Path -LiteralPath (Join-Path $staging $relative))) { throw "Published package is incomplete: $relative is missing." }
    }
    Copy-Item -LiteralPath (Join-Path $repository 'LICENSE'), (Join-Path $repository 'README.md'), (Join-Path $repository 'VALIDATION.md'), (Join-Path $repository 'THIRD-PARTY-NOTICES.md'), (Join-Path $PSScriptRoot 'DEBUGGER-NOTICES.md') -Destination $staging
    # Repository notice links must resolve inside the portable folder too.
    $packageNoticesText = [IO.File]::ReadAllText((Join-Path $staging 'THIRD-PARTY-NOTICES.md')).Replace(
        '(tools/DEBUGGER-NOTICES.md)', '(DEBUGGER-NOTICES.md)').Replace(
        '(src/WpfStudio.Runtime/Assets/Terminal/THIRD-PARTY-NOTICES.md)', '(Assets/Terminal/THIRD-PARTY-NOTICES.md)')
    [IO.File]::WriteAllText((Join-Path $staging 'THIRD-PARTY-NOTICES.md'), $packageNoticesText)
    $documentationDirectory = Join-Path $staging 'docs'
    Copy-PackageDocumentation $documentationDirectory
    $benchmarkDocumentation = Join-Path $staging 'tools/XamlLanguageBench'
    New-Item -ItemType Directory -Path $benchmarkDocumentation -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $repository 'tools/XamlLanguageBench/README.md') -Destination $benchmarkDocumentation
    $packageDocuments = @('README.md', 'VALIDATION.md', 'THIRD-PARTY-NOTICES.md', 'DEBUGGER-NOTICES.md', 'tools/XamlLanguageBench/README.md' | ForEach-Object { Join-Path $staging $_ })
    $packageDocuments += @(Get-ChildItem -LiteralPath $documentationDirectory -Filter '*.md' -File -Recurse | ForEach-Object FullName)
    Assert-PackageLinks $packageDocuments
    $sampleRoot = Join-Path $repository 'samples/CounterApp'
    foreach ($sampleFile in Get-ChildItem -LiteralPath $sampleRoot -Recurse -File | Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' }) {
        $sampleTarget = Join-Path $staging ('samples/CounterApp/' + [IO.Path]::GetRelativePath($sampleRoot, $sampleFile.FullName))
        New-Item -ItemType Directory -Path (Split-Path $sampleTarget -Parent) -Force | Out-Null
        Copy-Item -LiteralPath $sampleFile.FullName -Destination $sampleTarget
    }
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Check-Prerequisites.ps1') -Destination $staging
    $measurements = Join-Path $artifacts 'performance'
    if (Test-Path -LiteralPath $measurements) {
        $validationDirectory = Join-Path $staging 'validation'
        New-Item -ItemType Directory -Path $validationDirectory -Force | Out-Null
        Get-ChildItem -LiteralPath $measurements -Filter '*.json' -File | Copy-Item -Destination $validationDirectory
    }
    Export-PackageNotices
    # Marks a published package, which Help > Check for updates may replace in place, and names the release asset that
    # matches it. A build from source has no marker: the IDE then only links to the release.
    $package = [ordered]@{
        schema = 1
        package = if ($SelfContained) { 'win-x64-self-contained' } else { 'win-x64' }
        repository = $ReleaseRepository
    }
    # Without a byte order mark whichever PowerShell runs this: Windows PowerShell's -Encoding utf8 writes one.
    [IO.File]::WriteAllText((Join-Path $staging 'WpfStudio.package.json'), ($package | ConvertTo-Json), [Text.UTF8Encoding]::new($false))
    Assert-NoLfsPointers
    Assert-ArtifactPath $destination
    Assert-ArtifactPath $staging
    if (Test-Path -LiteralPath $destination) { Remove-Item -LiteralPath $destination -Recurse -Force }
    Move-Item -LiteralPath $staging -Destination $destination
    if ($Zip) {
        $zipPath = Join-Path $artifacts 'WpfStudio-win-x64.zip'
        Assert-ArtifactPath $zipPath
        Compress-Archive -LiteralPath $destination -DestinationPath $zipPath -Force
        Write-Output "Archive: $zipPath"
    }
    Write-Output "Portable build: $destination"
    Write-Output "Launch: $(Join-Path $destination 'WpfStudio.exe')"
} finally {
    Pop-Location
    Assert-ArtifactPath $staging
    if (Test-Path -LiteralPath $staging) { Remove-Item -LiteralPath $staging -Recurse -Force }
}
