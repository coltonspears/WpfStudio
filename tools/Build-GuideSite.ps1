#Requires -Version 7.0
# Lays out the user guide in docs/guide as a GitHub Pages site in -Output, which must be empty or not exist yet.
# The guide goes under guide/, and every other file the page uses from docs/ goes to the same place relative to docs/,
# so the page's own relative links keep working. A link to a Markdown page outside the guide points to -SourceUrl
# instead, where GitHub renders it. The site's root forwards to guide/.
# The videos must be real files, not Git LFS pointers: run git lfs pull first.
# .github/workflows/pages.yml runs this; run it by hand to look at the site as Pages serves it.
param(
    [Parameter(Mandatory)] [string] $Output,
    # Where the repository's files are on GitHub, without a trailing slash, such as https://github.com/owner/repo/blob/main.
    [string] $SourceUrl = 'https://github.com/coltonspears/WpfStudio/blob/main'
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
$docs = Join-Path $repo 'docs'
$guide = Join-Path $docs 'guide'
$Output = [IO.Path]::GetFullPath($Output)
if ((Test-Path -LiteralPath $Output) -and (Get-ChildItem -LiteralPath $Output -Force | Select-Object -First 1)) {
    throw "$Output is not empty. Give a new or empty folder."
}
$site = Join-Path $Output 'guide'
$utf8 = [Text.UTF8Encoding]::new($false)
$within = { param($path, $folder) $path.StartsWith($folder + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) }
$relative = { param($folder, $path) [IO.Path]::GetRelativePath($folder, $path) -replace '\\', '/' }

# Everything in the guide except the chapter sources and the indexes the generator reads, which the page does not use.
foreach ($file in Get-ChildItem -LiteralPath $guide -Recurse -File) {
    if ($file.DirectoryName -eq $guide -and $file.Extension -in '.md', '.json') { continue }
    $target = Join-Path $site ([IO.Path]::GetRelativePath($guide, $file.FullName))
    New-Item -ItemType Directory -Force -Path (Split-Path $target) | Out-Null
    Copy-Item -LiteralPath $file.FullName -Destination $target
}

$html = [IO.File]::ReadAllText((Join-Path $guide 'index.html'))
$html = [regex]::Replace($html, '(?<attr>\b(?:href|src))="(?<url>[^"]*)"', {
    param($match)
    $url = $match.Groups['url'].Value
    # Fragments, absolute addresses and other schemes (https:, mailto:, data:) need nothing.
    if ($url -eq '' -or $url -match '^(#|/|[a-z][a-z0-9+.-]*:)') { return $match.Value }
    $cut = $url.IndexOfAny([char[]]'#?')
    $path = if ($cut -ge 0) { $url.Substring(0, $cut) } else { $url }
    $rest = if ($cut -ge 0) { $url.Substring($cut) } else { '' }
    $source = [IO.Path]::GetFullPath((Join-Path $guide ([Uri]::UnescapeDataString($path))))
    if (!(Test-Path -LiteralPath $source -PathType Leaf)) { throw "index.html links to $url, which does not exist." }
    if (& $within $source $guide) { return $match.Value }
    if ($source.EndsWith('.md', [StringComparison]::OrdinalIgnoreCase)) {
        if (!(& $within $source $repo)) { throw "index.html links to $url, outside the repository." }
        return "$($match.Groups['attr'].Value)=`"$SourceUrl/$(& $relative $repo $source)$rest`""
    }
    if (!(& $within $source $docs)) { throw "index.html uses $url, outside docs/, which the site cannot hold." }
    $target = Join-Path $Output ([IO.Path]::GetRelativePath($docs, $source))
    New-Item -ItemType Directory -Force -Path (Split-Path $target) | Out-Null
    Copy-Item -LiteralPath $source -Destination $target -Force
    $match.Value
})
[IO.File]::WriteAllText((Join-Path $site 'index.html'), $html, $utf8)

[IO.File]::WriteAllText((Join-Path $Output 'index.html'), @'
<!doctype html>
<html lang="en">
<meta charset="utf-8">
<title>WpfStudio user guide</title>
<meta http-equiv="refresh" content="0; url=guide/">
<script>location.replace('guide/' + location.hash)</script>
<p><a href="guide/">Open the WpfStudio user guide</a></p>
'@, $utf8)

# A video left as a Git LFS pointer would publish a page whose players all fail. Pointers are small text files.
$files = Get-ChildItem -LiteralPath $Output -Recurse -File
foreach ($file in $files | Where-Object Length -lt 1024) {
    if ([IO.File]::ReadAllText($file.FullName).StartsWith('version https://git-lfs.github.com/spec/')) {
        throw "$(& $relative $Output $file.FullName) is a Git LFS pointer. Run git lfs pull, then build the site again."
    }
}
$size = ($files | Measure-Object Length -Sum).Sum
if ($size -gt 1GB) { throw "The site is $([Math]::Round($size / 1GB, 2)) GB. GitHub Pages publishes at most 1 GB." }
"Wrote $($files.Count) files, $([Math]::Round($size / 1MB)) MB, to $Output."
