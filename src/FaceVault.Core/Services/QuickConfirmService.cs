using FaceVault.Core.Data.Entities;
using FaceVault.Core.Data.Repositories;
using FaceVault.Core.Models;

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
public sealed class QuickConfirmService(PersonRepository persons, FaceRepository faces, FreeTierService? gate = null)
{
    public const int MaxFaces = 150;

    public async Task<IReadOnlyList<QuickConfirmGroup>> GetPendingAsync()
    {
        var taken = await persons.GetConfirmedPhotoPeopleAsync();
        var rows = new List<PendingMatchRow>();
        var unlocked = gate == null ? null : await gate.UnlockedPeopleAsync();
        foreach (var r in (await persons.GetPendingMatchesAsync()).Where(r => r.Name != null && (unlocked == null || unlocked.Contains(r.PersonId)) && !taken.Contains((r.PhotoId, r.PersonId))).OrderByDescending(r => r.Confidence))
        {
            if (await ConfirmIfCopyOfConfirmedAsync(r)) continue;
            rows.Add(r);
            if (rows.Count >= MaxFaces) break;
        }
        return rows.GroupBy(r => r.PersonId)
            .Select(g => new QuickConfirmGroup(g.Key, g.First().Name!, g.First().RepresentativeFaceId,
                g.OrderByDescending(r => r.Confidence).Select(r => new QuickConfirmFace(r.FaceId, r.PhotoId, r.Confidence)).ToList()))
            .OrderByDescending(g => g.Faces.Count(f => f.Percent >= 80)).ThenByDescending(g => g.Faces.Count).ToList();
    }

    /// <summary>
    /// A copy of a picture you have already named (same picture imported twice) is the same person by definition:
    /// confirm it quietly instead of asking again. Returns true when that happened.
    /// </summary>
    private async Task<bool> ConfirmIfCopyOfConfirmedAsync(PendingMatchRow r)
    {
        var face = await faces.GetAsync(r.FaceId);
        if (face?.Embedding == null) return false;
        foreach (var other in await faces.GetNearBoxAsync(face.X, face.Y, face.Width, face.PhotoId))
        {
            if (!DeepMatchService.IsSamePicture(face, other)) continue;
            var theirs = await persons.GetLinkAsync(r.PersonId, other.Id);
            if (theirs is not { IsConfirmed: true }) continue;
            var mine = await persons.GetLinkAsync(r.PersonId, r.FaceId);
            if (mine == null) return false;
            mine.IsConfirmed = true; mine.Confidence = 1f; mine.State = (int)FaceAssignmentState.UserConfirmed;
            await persons.SaveLinkAsync(mine);
            return true;
        }
        return false;
    }

    public async Task<int> CountAsync() => (await GetPendingAsync()).Sum(g => g.Faces.Count);
}
