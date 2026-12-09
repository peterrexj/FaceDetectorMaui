using FaceVault.Core.Data.Repositories;

namespace FaceVault.Core.Services;

/// <summary>A person as shown on Home.</summary>
public sealed record DashboardPerson(Guid Id, string Title, Guid? FaceId, int PhotoCount, bool IsNamed, bool IsFavorite);

/// <summary>Everything Home shows that can be read cheaply (no matching or embeddings involved).</summary>
public sealed record DashboardSnapshot(
    int PhotosWithFaces, int People, int NamedPeople, int Faces, int UngroupedFaces,
    IReadOnlyList<DashboardPerson> Favorites, IReadOnlyList<DashboardPerson> TopPeople, IReadOnlyList<string> RecentPhotoIds)
{
    public int UnnamedPeople => People - NamedPeople;
    /// <summary>Share of people that have a name, 0..1.</summary>
    public double NamedShare => People == 0 ? 0 : (double)NamedPeople / People;
}

/// <summary>Builds the Home summary from the database. Read-only and fast; the slow "likely matches to confirm" count is fetched separately.</summary>
public sealed class DashboardService(PhotoRepository photos, FaceRepository faces, PersonRepository persons)
{
    public const int TopPeopleCount = 4;
    public const int RecentPhotoCount = 10;

    public async Task<DashboardSnapshot> GetAsync(CancellationToken ct = default)
    {
        var people = (await persons.GetSummariesAsync()).Where(p => p.FaceCount > 0).ToList();
        ct.ThrowIfCancellationRequested();
        var photoCount = await photos.CountWithFacesAsync();
        var faceCount = await faces.CountAsync();
        var ungrouped = await faces.CountUnassignedAsync();
        ct.ThrowIfCancellationRequested();
        var recent = (await photos.GetPhotosWithFacesAsync(RecentPhotoCount, 0)).Select(p => p.Id).ToList();

        // "Person N" numbering matches the People page: position in its (favourites, named, most photos) order.
        var titled = people.Select((p, i) => new DashboardPerson(
            p.Id, p.IsNamed ? p.DisplayName! : $"Person {i + 1}", p.RepresentativeFaceId, p.PhotoCount, p.IsNamed, p.IsFavorite)).ToList();
        return new DashboardSnapshot(
            photoCount, people.Count, people.Count(p => p.IsNamed), faceCount, ungrouped,
            titled.Where(p => p.IsFavorite).ToList(),
            titled.OrderByDescending(p => p.PhotoCount).Take(TopPeopleCount).ToList(),
            recent);
    }
}
