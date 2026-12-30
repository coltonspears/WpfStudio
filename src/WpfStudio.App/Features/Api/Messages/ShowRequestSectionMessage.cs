namespace WpfStudio.App.Features.Api;

/// <summary>
/// A part of a request asks its tab to show one of the request's sections.
/// </summary>
public sealed record ShowRequestSectionMessage(string Section);
