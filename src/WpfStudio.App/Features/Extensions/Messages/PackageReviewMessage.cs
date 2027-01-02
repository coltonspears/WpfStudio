using WpfStudio.Extensions.Installed;

namespace WpfStudio.App.Features.Extensions.Messages;

/// <summary>
/// A package is ready for the user to decide about.
/// </summary>
public sealed record PackageReviewMessage(PackageReview Review);
