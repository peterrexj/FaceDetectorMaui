using FaceVault.Core.Data.Repositories;

namespace FaceVault.Core.Services;

public sealed record QuickConfirmFace(Guid FaceId, string PhotoId, float Score)
{
    public int Percent => MatchScale.ToPercent(Score);
}

/// <summary>Someone you've named, plus the faces the app matched to them on its own that you haven't confirmed yet.</summary>
public sealed record QuickConfirmGroup(Guid PersonId, string Name, Guid? RepresentativeFaceId, IReadOnlyList<QuickConfirmFace> Faces);

/// <summary>
/// "Confirm the obvious ones": after a scan the app attaches faces to people you've named, but only YOU can make that official.
/// This lists those pending matches grouped by person (strongest first) so a screenful can be confirmed with one tap.
/// A match is left out when that person is already confirmed on another face in the same photo (a person appears once per photo).
/// </summary>
public sealed class QuickConfirmService(PersonRepository persons)
{
    public const int MaxFaces = 150;

    public async Task<IReadOnlyList<QuickConfirmGroup>> GetPendingAsync()
    {
        var taken = await persons.GetConfirmedPhotoPeopleAsync();
        var rows = (await persons.GetPendingMatchesAsync())
            .Where(r => r.Name != null && !taken.Contains((r.PhotoId, r.PersonId)))
            .OrderByDescending(r => r.Confidence).Take(MaxFaces).ToList();
        return rows.GroupBy(r => r.PersonId)
            .Select(g => new QuickConfirmGroup(g.Key, g.First().Name!, g.First().RepresentativeFaceId,
                g.OrderByDescending(r => r.Confidence).Select(r => new QuickConfirmFace(r.FaceId, r.PhotoId, r.Confidence)).ToList()))
            .OrderByDescending(g => g.Faces.Count(f => f.Percent >= 80)).ThenByDescending(g => g.Faces.Count).ToList();
    }

    public async Task<int> CountAsync() => (await GetPendingAsync()).Sum(g => g.Faces.Count);
}
