#Requires -Version 7.0
# Run after editing a guide chapter. The generated HTML opens directly from disk.
# Each level-two heading starts a topic. Follow it with the clip link and metadata,
# an introduction, the numbered steps, then supporting notes. A clip rendered from captures has
# three steps; one recorded from the window has a step for each of its beats after the first.
# clips/clips.json gives each clip's length, the time each step starts and the narration captions. A chapter can also link a full
# demo, walkthroughs/<chapter>.mp4, after its navigation line; walkthroughs/walkthroughs.json
# gives its length, the time each topic starts and its captions. tools/guide-film/build.py
# writes both files. The MP4 filename supplies the topic's permanent fragment identifier.
[CmdletBinding()]
param([switch] $Check)

$ErrorActionPreference = 'Stop'
$guide = Join-Path $PSScriptRoot '../docs/guide'
$index = Join-Path $guide 'index.html'
$catalog = Get-Content -LiteralPath (Join-Path $guide 'README.md') -Raw
$chapters = [regex]::Matches($catalog, '(?m)^\| \[([^\]]+)\]\(([-a-z]+\.md)\) \| (\d+) \|')
if (!$chapters.Count) { throw 'The guide needs a chapter table.' }
$clips = Get-Content -LiteralPath (Join-Path $guide 'clips/clips.json') -Raw | ConvertFrom-Json -AsHashtable
# A chapter can open with a full demo: every clip of the chapter in one video, from walkthroughs/walkthroughs.json.
$demoIndex = Join-Path $guide 'walkthroughs/walkthroughs.json'
$demos = if (Test-Path -LiteralPath $demoIndex) { Get-Content -LiteralPath $demoIndex -Raw | ConvertFrom-Json -AsHashtable } else { @{} }
$demoLinked = @{}
$invariant = [Globalization.CultureInfo]::InvariantCulture
$topics = @{}
$pages = foreach ($chapter in $chapters) {
    $name = $chapter.Groups[1].Value
    $file = Join-Path $guide $chapter.Groups[2].Value
    # A checkout can have Windows line endings, whose carriage returns would end up inside the page's lines.
    $parts = (Get-Content -LiteralPath $file -Raw).Replace("`r`n","`n") -split '(?m)^## '
    if ($parts.Count - 1 -ne [int]$chapter.Groups[3].Value) { throw "Update the chapter count for $name." }
    # The version filter reads data-build: a topic is base (in 0.1.19) or later; a demo is later if any of its topics is.
    $newer = @{}
    foreach ($m in [regex]::Matches(($parts[1..($parts.Count - 1)] -join "`n"), '(?m)^\[Watch the clip\]\(clips/([a-z-]+)\.mp4\) · (.+)$')) {
        $newer[$m.Groups[1].Value] = $m.Groups[2].Value -match '(^| · )Requires a newer build'
    }
    $demoLine = [regex]::Match($parts[0], '(?m)^\[Watch the full demo\]\(walkthroughs/([a-z-]+)\.mp4\) · (.+)$')
    if ($demoLine.Success) {
        $stem = $demoLine.Groups[1].Value
        if ($stem -ne [IO.Path]::GetFileNameWithoutExtension($file)) { throw "The full demo of $name should be walkthroughs/$([IO.Path]::GetFileNameWithoutExtension($file)).mp4." }
        if (!(Test-Path -LiteralPath (Join-Path $guide "walkthroughs/$stem.mp4") -PathType Leaf)) { throw "Missing full demo $stem." }
        $demo = $demos[$stem]
        if (!$demo) { throw "Add the full demo of $name to walkthroughs/walkthroughs.json." }
        $ids = @([regex]::Matches(($parts[1..($parts.Count - 1)] -join "`n"), '(?m)^\[Watch the clip\]\(clips/([a-z-]+)\.mp4\)') | ForEach-Object { $_.Groups[1].Value })
        if ((@($demo.topics | ForEach-Object { $_.id }) -join ' ') -cne ($ids -join ' ')) { throw "The full demo of $name does not follow the chapter's topics. Rebuild it." }
        $minutes = [math]::Max(1, [int][math]::Round($demo.seconds / 60))
        $demoMeta = $demoLine.Groups[2].Value
        if ($demoMeta -notmatch "(^| · )$minutes minutes( · |$)") { throw "The full demo of $name lasts $minutes minutes. Update its length in $file." }
        $demoLinked[$stem] = $true
        $times = ($demo.topics | ForEach-Object { ([double]$_.start).ToString('0.##', $invariant) }) -join ' '
        $cues = [Net.WebUtility]::HtmlEncode((ConvertTo-Json -InputObject @($demo.cues) -Compress -Depth 3))
        $transcript = [Net.WebUtility]::HtmlEncode((@($demo.cues | ForEach-Object { $_.text }) -join ' '))
        $section = [Net.WebUtility]::HtmlEncode($name)
        $items = ($demo.topics | ForEach-Object {
            '<li>' + [Net.WebUtility]::HtmlEncode($_.title) + $(if ($newer[$_.id]) { ' <span class="newer">Newer build</span>' }) + '</li>'
        }) -join "`n"
        $later = @($demo.topics | Where-Object { $newer[$_.id] }).Count
        $build = if ($later) { 'later' } else { 'base' }
        $versions = if ($later) { " · $later of $($demo.topics.Count) topics require a newer build than 0.1.19" } else { ' · Available in 0.1.19' }
        @"
<article id="$stem-demo" data-section="$section" data-build="$build" class="demo">
<h1>${section}: full demo</h1>
<p>Every topic in this chapter in one narrated video, with a short spoken link between each. Choose a topic to jump to it in the video, or open its own page for the written steps.</p>
<div class="lesson">
<figure data-steps="$times" data-cues="$cues"><figcaption><a href="walkthroughs/$stem.mp4">Open MP4</a> · $demoMeta$versions</figcaption>
<details class="transcript"><summary>Narration transcript</summary><p>$transcript</p></details></figure>
<div class="notes">
<ol>
$items
</ol>
</div>
</div>
</article>
"@
    }
    foreach ($part in $parts[1..($parts.Count - 1)]) {
        $blocks = $part.Trim() -split '\r?\n\r?\n', 4
        if ($blocks.Count -ne 4 -or $blocks[1] -notmatch '^\[Watch the clip\]\(clips/([a-z-]+)\.mp4\) · (.+)$') {
            throw "Check the title and clip link in $file at $($blocks[0])."
        }
        $id = $Matches[1]
        $meta = $Matches[2]
        if ($topics.ContainsKey($id)) { throw "Duplicate topic $id." }
        $topics[$id] = $true
        if (!(Test-Path -LiteralPath (Join-Path $guide "clips/$id.mp4") -PathType Leaf)) { throw "Missing clip $id." }
        $clip = $clips[$id]
        if (!$clip -or $clip.steps.Count -lt 3) { throw "Add the length and step times of clip $id to clips/clips.json." }
        $seconds = [int][math]::Round($clip.seconds)
        if ($meta -notmatch "(^| · )$seconds seconds( · |$)") { throw "Clip $id lasts $seconds seconds. Update its length in $file." }
        $times = ($clip.steps | ForEach-Object { ([double]$_).ToString('0.##', $invariant) }) -join ' '
        $cues = [Net.WebUtility]::HtmlEncode((ConvertTo-Json -InputObject @($clip.cues) -Compress -Depth 3))
        $transcript = [Net.WebUtility]::HtmlEncode((@($clip.cues | ForEach-Object { $_.text }) -join ' '))
        $title = [Net.WebUtility]::HtmlEncode($blocks[0])
        $section = [Net.WebUtility]::HtmlEncode($name)
        $intro = (ConvertFrom-Markdown -InputObject $blocks[2]).Html.Trim().Replace('href="examples/README.md"', 'href="#exercises"')
        $body = (ConvertFrom-Markdown -InputObject $blocks[3]).Html.Trim()
        $listed = [regex]::Matches($body, '<li>').Count
        if ($listed -ne $clip.steps.Count) { throw "$id needs $($clip.steps.Count) timed instructions, one for each step of its clip; it has $listed." }
        $build = if ($newer[$id]) { 'later' } else { 'base' }
        @"
<article id="$id" data-section="$section" data-build="$build">
<h1>$title</h1>
$intro
<div class="lesson">
<figure data-steps="$times" data-cues="$cues"><figcaption><a href="clips/$id.mp4">Open MP4</a> · $meta</figcaption>
<details class="transcript"><summary>Narration transcript</summary><p>$transcript</p></details></figure>
<div class="notes">
$body
</div>
</div>
</article>
"@
    }
}
foreach ($clip in Get-ChildItem -LiteralPath (Join-Path $guide 'clips') -Filter '*.mp4') {
    if (!$topics.ContainsKey($clip.BaseName)) { throw "Unlinked clip $clip." }
}
foreach ($id in $clips.Keys) {
    if (!$topics.ContainsKey($id)) { throw "clips/clips.json describes $id, which no chapter links." }
}
if (Test-Path -LiteralPath (Join-Path $guide 'walkthroughs')) {
    foreach ($video in Get-ChildItem -LiteralPath (Join-Path $guide 'walkthroughs') -Filter '*.mp4') {
        if (!$demoLinked.ContainsKey($video.BaseName)) { throw "Unlinked full demo $video." }
    }
}
foreach ($stem in $demos.Keys) {
    if (!$demoLinked.ContainsKey($stem)) { throw "walkthroughs/walkthroughs.json describes $stem, which no chapter links." }
}
$exercises = Get-Content -LiteralPath (Join-Path $guide 'examples/README.md') -Raw
$exercises = $exercises -replace '(?m)^\[User guide\].*','' -replace '\]\(([^)]+)\)','](examples/$1)'
$practice = (ConvertFrom-Markdown -InputObject $exercises).Html.Trim()
$html = @"
<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>WpfStudio user guide</title>
<meta name="color-scheme" content="light dark">
<script>try { const theme = localStorage.getItem('wpfstudio-guide-theme'); if (theme) document.documentElement.dataset.theme = theme; } catch {}</script>
<link rel="stylesheet" href="guide.css">
<script defer src="guide.js"></script>
</head>
<body>
<header>
<a class="brand" href="#whats-new"><img width="34" height="34" src="../images/icon/WpfStudio-256.png" alt="">WpfStudio <span>User guide</span></a>
<a href="#exercises">Practice files</a>
<button id="theme" type="button" aria-label="Dark theme" aria-pressed="false" title="Dark theme" hidden><svg viewBox="0 0 24 24" aria-hidden="true"><circle cx="12" cy="12" r="8.5" fill="none" stroke="currentColor" stroke-width="2"/><path d="M12 3.5a8.5 8.5 0 0 1 0 17z" fill="currentColor"/></svg></button>
</header>
<div class="shell">
<aside>
<div class="filters">
<input id="search" type="search" placeholder="Search topics or shortcuts" aria-label="Search topics or shortcuts">
<select id="version" aria-label="Filter by build">
<option value="all">All topics through 0.1.68</option>
<option value="base">Available in 0.1.19</option>
<option value="later">Added after 0.1.19</option>
</select>
<button id="browse" aria-expanded="false" aria-controls="contents">Topics</button>
</div>
<nav id="contents" aria-label="Guide chapters"></nav>
</aside>
<main>
<noscript>Search and inline playback need JavaScript. Use Open MP4 to play each clip separately.</noscript>
<div id="location"></div>
$($pages -join "`n")
<article id="exercises">
$practice
</article>
<footer><a id="previous"></a><a id="next"></a></footer>
</main>
</div>
</body>
</html>
"@
$html = $html.Replace("`r`n","`n") + "`n"
if ($Check) {
    if ((Get-Content -LiteralPath $index -Raw).Replace("`r`n","`n") -cne $html) {
        throw 'Run tools/Build-UserGuide.ps1 to refresh docs/guide/index.html.'
    }
} else {
    Set-Content -LiteralPath $index -Value $html -Encoding utf8 -NoNewline
}
Write-Output "Verified $($topics.Count) topics in $($chapters.Count) chapters."
