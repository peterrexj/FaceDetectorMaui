using FaceVault.Core.Data.Repositories;

namespace FaceVault.Core.Services;

/// <summary>One step in the guided naming flow: an unnamed group of faces (person) or a single face that isn't grouped yet.</summary>
public sealed record NamingItem(Guid? PersonId, Guid? FaceId, string? PhotoId);

public enum NamingOutcome { Named, MergedIntoExisting }

/// <summary>What happened when a name was applied, and who now has it (so the app can offer "N more faces look like them").</summary>
public sealed record NamingResult(NamingOutcome Outcome, Guid PersonId, Guid? FaceId);

/// <summary>
/// Builds the "who is this?" queue — unnamed people first (most photos first), then faces that weren't grouped with anyone —
/// and applies a typed name. A name that already belongs to someone merges into that person instead of creating a duplicate.
/// </summary>
public sealed class NamingService(PersonRepository persons, FaceRepository faces, PersonService personService, TaggingService tagging, FreeTierService? gate = null)
{
    public const int MaxUngrouped = 60;

    public async Task<List<NamingItem>> BuildQueueAsync()
    {
        var queue = new List<NamingItem>();
        var unlocked = gate == null ? null : await gate.UnlockedPeopleAsync();
        foreach (var s in (await persons.GetSummariesAsync()).Where(s => !s.IsNamed && s.FaceCount > 0 && (unlocked == null || unlocked.Contains(s.Id))).OrderByDescending(s => s.PhotoCount))
            queue.Add(new NamingItem(s.Id, null, null));
        if (gate == null || gate.IsPremium)
            foreach (var f in await faces.GetUnassignedAsync(MaxUngrouped))
                queue.Add(new NamingItem(null, f.Id, f.PhotoId));
        return queue;
    }

    public async Task<NamingResult> NameAsync(NamingItem item, string name)
    {
        name = name.Trim();
        if (name.Length == 0) throw new ArgumentException("Name is required.", nameof(name));
        if (item.PersonId is not { } pid)
        {
            var existed = await ExistingAsync(name, null) != null;
            var personId = await tagging.TagFaceAsync(item.FaceId!.Value, name);
            return new NamingResult(existed ? NamingOutcome.MergedIntoExisting : NamingOutcome.Named, personId, item.FaceId);
        }
        var same = await ExistingAsync(name, pid);
        if (same != null)
        {
            await personService.MergeAsync(same.Id, [pid]);
            return new NamingResult(NamingOutcome.MergedIntoExisting, same.Id, await RepresentativeAsync(same.Id));
        }
        await personService.RenameAsync(pid, name);
        return new NamingResult(NamingOutcome.Named, pid, await RepresentativeAsync(pid));
    }

    private async Task<Guid?> RepresentativeAsync(Guid personId)
        => (await persons.GetAsync(personId))?.RepresentativeFaceId ?? (await faces.GetForPersonAsync(personId)).FirstOrDefault()?.Id;

    private async Task<Data.Entities.PersonEntity?> ExistingAsync(string name, Guid? except)
        => (await persons.GetAllAsync()).FirstOrDefault(p => p.IsNamed && p.Id != except && string.Equals(p.DisplayName, name, StringComparison.OrdinalIgnoreCase));
}
