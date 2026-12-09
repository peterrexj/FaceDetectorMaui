using FaceVault.Core.Data;
using FaceVault.Core.Data.Repositories;

namespace FaceVault.Core.Services;

/// <summary>Whether the user has bought the full version. Implemented by the app (store purchase kept in secure storage).</summary>
public interface IPremiumState
{
    bool IsPremium { get; }
    event Action? Changed;
}

/// <summary>Everyone is unlocked (used where purchases do not apply, and by tests).</summary>
public sealed class AlwaysPremium : IPremiumState
{
    public bool IsPremium => true;
    public event Action? Changed { add { } remove { } }
}

/// <summary>What the free version allows. Change the numbers here and nowhere else.</summary>
public sealed record FreeLimits
{
    /// <summary>Photos the scanner will analyse in total before it stops and offers the upgrade.</summary>
    public int MaxScannedPhotos { get; init; } = 100;
    /// <summary>People you can work with: the ones with the most photos. Everyone else is shown blurred and cannot be opened or changed.</summary>
    public int MaxPeople { get; init; } = 2;
}

/// <summary>A free-version limit was hit. The UI turns this into the "Unlock FaceVault" screen.</summary>
public sealed class PremiumRequiredException(string feature, string message) : Exception(message)
{
    public string Feature { get; } = feature;
}

/// <summary>
/// The free-version rules in one place. Free: scan up to <see cref="FreeLimits.MaxScannedPhotos"/> photos and work with the
/// <see cref="FreeLimits.MaxPeople"/> people who appear in the most photos; everyone else is locked (blurred, no actions).
/// Premium: no limits.
/// </summary>
public sealed class FreeTierService
{
    private readonly IPremiumState _premium;
    private readonly PersonRepository _persons;
    private readonly PhotoRepository _photos;
    private IReadOnlySet<Guid>? _cache; private DateTime _cacheAt; private int _locked;

    private readonly FaceDatabase _db;

    public FreeTierService(IPremiumState premium, PersonRepository persons, PhotoRepository photos, FaceDatabase db, FreeLimits? limits = null)
    {
        _premium = premium; _persons = persons; _photos = photos; _db = db; Limits = limits ?? new FreeLimits();
        ApplyCap();
        premium.Changed += () => { ApplyCap(); Invalidate(); Changed?.Invoke(); };
    }

    /// <summary>Free version shows only the first scanned photos everywhere (lists, counts, people).</summary>
    private void ApplyCap() => _db.PhotoCap = _premium.IsPremium ? null : Limits.MaxScannedPhotos;

    public FreeLimits Limits { get; }
    public bool IsPremium => _premium.IsPremium;
    public event Action? Changed;

    /// <summary>Call after anything that changes who is in the top group (scan finished, merge, naming, delete).</summary>
    public void Invalidate() => _cache = null;

    /// <summary>The people a free user can work with; null when nothing is locked (premium).</summary>
    public async Task<IReadOnlySet<Guid>?> UnlockedPeopleAsync()
    {
        if (IsPremium) return null;
        if (_cache != null && DateTime.UtcNow - _cacheAt < TimeSpan.FromSeconds(3)) return _cache;
        var all = (await _persons.GetSummariesAsync()).Where(s => s.FaceCount > 0).ToList();
        var top = all.OrderByDescending(s => s.PhotoCount).ThenByDescending(s => s.FaceCount).ThenBy(s => s.Id).Take(Limits.MaxPeople).Select(s => s.Id).ToHashSet();
        _locked = Math.Max(0, all.Count - top.Count);
        _cacheAt = DateTime.UtcNow;
        return _cache = top;
    }

    public async Task<bool> IsUnlockedAsync(Guid personId) => await UnlockedPeopleAsync() is not { } set || set.Contains(personId);

    /// <summary>How many people the free version is hiding right now.</summary>
    public async Task<int> LockedPeopleCountAsync() { await UnlockedPeopleAsync(); return IsPremium ? 0 : _locked; }

    /// <summary>Throws <see cref="PremiumRequiredException"/> when a free user tries to act on a locked person.</summary>
    public async Task RequirePersonAsync(Guid personId, string feature)
    {
        if (!await IsUnlockedAsync(personId))
            throw new PremiumRequiredException(feature, $"{feature} is part of the full version. The free version works with your {Limits.MaxPeople} most-photographed people.");
    }

    /// <summary>Creating a new person is allowed only while the free quota is not yet full.</summary>
    public async Task RequireRoomForNewPersonAsync(string feature)
    {
        if (IsPremium) return;
        Invalidate();
        var set = await UnlockedPeopleAsync();
        if (set != null && (set.Count >= Limits.MaxPeople || _locked > 0))
            throw new PremiumRequiredException(feature, $"The free version works with {Limits.MaxPeople} people. Unlock the full version to name more.");
    }

    /// <summary>Throws for actions that only make sense with the whole library (removing or hiding people, which would shift who is unlocked).</summary>
    public void RequirePremium(string feature)
    {
        if (!IsPremium) throw new PremiumRequiredException(feature, $"{feature} is part of the full version.");
    }

    /// <summary>Photos the scanner may still analyse (int.MaxValue for premium).</summary>
    public async Task<int> ScanAllowanceAsync()
    {
        if (IsPremium) return int.MaxValue;
        var done = await _photos.CountAsync(Models.PhotoScanStatus.Scanned);
        return Math.Max(0, Limits.MaxScannedPhotos - done);
    }
}
