using WpfStudio.Contracts;

namespace WpfStudio.Workspace;

/// <summary>The navigation bar's members of a type that other files declare.</summary>
public sealed partial class WorkspaceEngine
{
    public async Task<TypeMembersResult> GetTypeMembersAsync(DocumentPositionRequest request, CancellationToken cancellationToken)
    {
        await EnsurePageProjectionAsync(cancellationToken).ConfigureAwait(false);
        var document = GetDocument(request.Path, request.Version);
        var found = await TypeMembers.FindAsync(document, request.Position, cancellationToken).ConfigureAwait(false);
        var members = new List<TypeMemberEntry>(found.Count);
        foreach (var member in found)
            members.Add(new(member.Name, member.Kind, member.Type, member.Origin, member.Inherited, await ToLocationAsync(member.Location, member.Name, cancellationToken).ConfigureAwait(false)));
        return new(request.Version, members);
    }
}
