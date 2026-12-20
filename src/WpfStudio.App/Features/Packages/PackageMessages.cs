namespace WpfStudio.App.Features.Packages;

/// <summary>Sent when the Package sources view should clear its PasswordBox (after adding a source or switching projects).</summary>
public sealed record PackageFeedPasswordClearedMessage(PackageFeedsViewModel Source);

/// <summary>Sent when background package work has a status-bar message for the shell.</summary>
public sealed record PackageStatusReportedMessage(
    PackagesViewModel Source,
    string Status);
