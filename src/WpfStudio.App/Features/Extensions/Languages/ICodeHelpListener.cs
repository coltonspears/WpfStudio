using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Extensibility.Languages;
using WpfStudio.Extensibility.Languages.Lenses;
using WpfStudio.Extensibility.Languages.Regions;

namespace WpfStudio.App.Features.Extensions.Languages;

/// <summary>
/// Hears when extensions know something else about the files that are open.
/// </summary>
public interface ICodeHelpListener : IRecipient<RegionsChangedMessage>, IRecipient<FileTypesChangedMessage>, IRecipient<LensesChangedMessage>;
