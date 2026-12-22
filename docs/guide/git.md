# Git and collaboration

[All chapters](README.md) · [Practice files](examples/README.md) · [Offline viewer](index.html#changes)

[Watch the full demo](walkthroughs/git.mp4) · 5 minutes · All 9 topics in one narrated video

**In this chapter**

- [Review a Git diff before staging](#review-a-git-diff-before-staging)
- [Trace a line back to a commit](#trace-a-line-back-to-a-commit)
- [Check out a parallel worktree](#check-out-a-parallel-worktree)
- [Preview a squash](#preview-a-squash)
- [Find a lost commit](#find-a-lost-commit)
- [Compare versions without committing](#compare-versions-without-committing)
- [Recover an older file version](#recover-an-older-file-version)
- [Inspect a pull request](#inspect-a-pull-request)
- [Track work and diagnose a failed run](#track-work-and-diagnose-a-failed-run)

## Review a Git diff before staging

[Watch the clip](clips/changes.mp4) · 28 seconds · Setup tour · Available in 0.1.19

Open a working file and compare it with the index. Stage only the intended lines. Check the staged diff again before committing. Continue a merge only after resolving every conflict.

1. Open Git changes and select a working change.
2. Compare the index on the left with the working tree on the right.
3. Review the stage controls and confirm the staged list before commit.

A working diff compares with the index. A staged diff compares with the last commit. A file can appear in both lists. Review each side, then check the message and branch before committing.

If a pull or merge stops on a conflict, resolve each file, check the combined result, save and stage it. For unrelated local work, inspect stash options before switching branches.

## Trace a line back to a commit

[Watch the clip](clips/blame.mp4) · 26 seconds · Walkthrough · Available in 0.1.19

Use line blame to identify a change, then check the commit in context. Read the surrounding file changes before attributing a regression to one line.

1. Start with the code you want to investigate.
2. Run Show blame for every line and check the annotation gutter.
3. Open History to review the commit and its changed files.

Use the line annotation for a quick author check. Open the full history to inspect the commit graph, subject and file changes. Use a second line or an older revision to check whether the change was formatting alone.

Uncommitted or untracked lines may have no earlier author. Verify the repository and branch if history seems incomplete.

## Check out a parallel worktree

[Watch the clip](clips/worktrees.mp4) · 30 seconds · Setup tour · Requires a newer build than 0.1.19

Use a sibling folder to keep a bug fix separate from current edits. Check which branches are already checked out and whether any worktree has uncommitted changes.

1. Search for Git: worktrees in the command palette.
2. In Branches, inspect the worktrees and the current window marker.
3. Choose New worktree. Verify the branch and folder before Create.

Choose an unused local branch, a remote branch to track, or a new branch from a known start point. The suggested folder is beside the repository. Open in new window keeps this workspace available.

If Create is disabled, check whether another worktree already owns the branch and whether the folder is valid. Review uncommitted changes before removal. Prune missing is for stale registrations.

## Preview a squash

[Watch the clip](clips/rebase.mp4) · 29 seconds · Setup tour · Requires a newer build than 0.1.19

Start with local commits on a private branch. In this example, the CSV file and its guide belong together. Check the resulting messages before rewriting history.

1. Read the original commits and identify the pair to combine.
2. Choose Rebase commits and limit the plan to the last three.
3. Choose Squash into previous. Check the preview before Start.

Read the plan from its starting point. Pick keeps a commit, Reword changes its message, Squash combines messages, Fix up keeps the previous message and Drop omits the commit. Save a reference to the old tip first.

Ranges with merges are refused. If conflicts interrupt a rebase, inspect the files before Continue. Skip omits the current commit. Abort abandons the operation. Coordinate before rewriting a shared branch.

## Find a lost commit

[Watch the clip](clips/recover.mp4) · 28 seconds · Setup tour · Requires a newer build than 0.1.19

If a commit disappeared after a reset or rebase, identify it by its patch. Creating a named branch at that commit keeps the current branch in place.

1. Check the normal branch history for the missing work.
2. Open Recover lost work and select the relevant reflog.
3. Inspect the files and diff. Create a branch at the verified entry.

Select HEAD for recent checkouts and resets, or use a branch’s own history. Look for entries marked as outside all branches and inspect the actual patch. Confirm a recovery branch appears before changing working files.

Find dropped stashes can locate objects that Git has not yet cleaned up. Retrieval is time-sensitive. Reset and checkout have different effects from creating a branch. Read the destination and warnings before confirming.

## Compare versions without committing

[Watch the clip](clips/compare.mp4) · 28 seconds · Setup tour · Available in 0.1.19

Use a saved version to isolate your own unsaved edits. Use Two files when neither side is open. The Git and local history views use the same side-by-side reading pattern.

1. Choose the active document you want to check.
2. Search for Compare and choose the other source.
3. In a side-by-side comparison, check which version is current.

**File › Compare with** accepts another file, a clipboard snapshot or a saved version when there are unsaved changes. Use Two files to compare an arbitrary pair without requiring a Git repository.

For clipboard comparisons, verify what was copied. For a previous save, switch to Local history. The example shows how to read its two versions side by side.

## Recover an older file version

[Watch the clip](clips/local-history.mp4) · 28 seconds · Walkthrough · Available in 0.1.19

Look here for a change that never became a commit. Restore into the editor, inspect the result and save deliberately if automatic saving is off.

1. Open Local history for this file with Alt+Shift+H.
2. Choose a timestamp and compare it with the current text.
3. Choose Restore this version. Ctrl+Z undoes the editor change.

Select the earlier version by time and reason. Use Copy text to recover a single method. Restore replaces the editor contents as one undoable edit. Use workspace history if the file was deleted.

Rapid saves can coalesce. Files over 2 MB, binaries, common secret files and build directories are excluded. History is local and bounded, so keep important work under version control.

## Inspect a pull request

[Watch the clip](clips/reviews.mp4) · 29 seconds · Walkthrough · Available in 0.1.19

Check the Git remote and branch first. Open a request, review checks and changed files, then read unresolved discussion before deciding whether to submit a review.

1. Open DevOps and check the connected organization and repository.
2. On GitHub, inspect reviewers, checks and linked issues.
3. On Azure DevOps, use Files to review the diff and comments.

The remote determines the repository and available actions. Check the source and target branches, open changed files, inspect checks and read discussions. Use Refresh to pick up later activity.

If an action is unavailable, inspect Access and settings. A successful Git fetch does not establish review permissions. See the [DevOps workbench guide](../devops.md).

## Track work and diagnose a failed run

[Watch the clip](clips/work-items.mp4) · 27 seconds · Walkthrough · Available in 0.1.19

Open the work item for the failure. Follow the build associated with the relevant branch and find the first failing step before rerunning anything.

1. Open Issues for a GitHub repository and read the discussion.
2. In Azure DevOps, check Work items for state and assignment.
3. Open Pipelines and select a failed step to read its log.

Check the item’s project, assignee and current state. In the corresponding pipeline, expand the job tree, select the failing step and inspect the first error before the final failure summary.

GitHub labels these areas Issues and Actions. If the run is missing, check the remote and branch filters before refreshing. Review pending comments before submitting them.
