using FaceVault.Core.Data;
using FaceVault.Core.Data.Entities;
using FaceVault.Core.Data.Repositories;
using FaceVault.Core.Interfaces;
using FaceVault.Core.Models;

namespace FaceVault.Core.Services;

public sealed record TaggedFaceView(FaceEntity Face, Guid? PersonId, string? PersonName, bool IsConfirmed);
public sealed record AnalyzedPhoto(PhotoEntity Photo, ImageData Image, IReadOnlyList<TaggedFaceView> Faces);

/// <summary>
/// "Show me the faces in this photo and let me name them." Analyses one photo on demand (library or
/// picked), persists its faces, and records user-confirmed names that train later recognition.
/// </summary>
public sealed class TaggingService(
    PhotoRepository photos, FaceRepository faces, PersonRepository persons, FaceProcessingService processing,
    PersonService personService, IPhotoThumbnailStore thumbnails, IFaceEmbedder embedder, FreeTierService? gate = null)
{
    /// <param name="forceRedetect">"Look closer": detect again and merge in any faces not already known. Existing faces —
    /// and the names on them — are kept as they are.</param>
    public async Task<AnalyzedPhoto> AnalyzeAsync(DevicePhoto photo, ImageData image, bool forceRedetect = false, CancellationToken ct = default)
    {
        var entity = await photos.GetAsync(photo.Id) ?? new PhotoEntity
        {
            Id = photo.Id, FileName = photo.FileName, Width = photo.Width, Height = photo.Height,
            DateCreated = photo.DateCreated, DateModified = photo.DateModified, ScanStatus = (int)PhotoScanStatus.Pending
        };

        var existing = await faces.GetForPhotoAsync(photo.Id);
        var scanned = existing.Count > 0 && entity.ScanStatus == (int)PhotoScanStatus.Scanned;
        var modelCurrent = existing.All(f => f.Embedding == null || f.EmbeddingModelVersion == embedder.ModelVersion);
        if (scanned && modelCurrent && forceRedetect)
        {
            // Merge: keep what we have (it may carry names), add only faces that overlap nothing already known.
            var result = await processing.ProcessAsync(image, photo.Id, ct);
            var added = result.Faces.Where(f => !existing.Any(e => SameFace(e, f.Entity))).ToList();
            if (added.Count > 0)
            {
                await faces.AddAsync(added.Select(f => f.Entity));
                foreach (var f in added) if (f.Thumbnail != null) await thumbnails.SaveFaceThumbnailAsync(f.Entity.Id, f.Thumbnail);
                existing = existing.Concat(added.Select(f => f.Entity)).ToList();
                entity.FaceCount = existing.Count; entity.LastScanned = DateTime.UtcNow;
                await photos.UpsertAsync(entity);
                await personService.AssignToExistingAsync(added.Select(f => f.Entity).ToList());
            }
        }
        else if (!(scanned && modelCurrent))
        {
            var result = await processing.ProcessAsync(image, photo.Id, ct);
            var newFaces = result.Faces.Select(f => f.Entity).ToList();
            await faces.ReplaceForPhotoAsync(photo.Id, newFaces);
            foreach (var f in result.Faces) if (f.Thumbnail != null) await thumbnails.SaveFaceThumbnailAsync(f.Entity.Id, f.Thumbnail);
            entity.ScanStatus = (int)PhotoScanStatus.Scanned; entity.ScanVersion = PipelineVersions.ScanVersion;
            entity.LastScanned = DateTime.UtcNow; entity.FaceCount = newFaces.Count; entity.LastError = null;
            await photos.UpsertAsync(entity);
            existing = newFaces;
            await personService.AssignToExistingAsync(newFaces);   // suggest names for faces we already know
        }
        return new AnalyzedPhoto(entity, image, await BuildViewsAsync(existing));
    }

    /// <summary>Same physical face found twice (different passes / resolutions): heavy overlap relative to the smaller box.</summary>
    public static bool SameFace(FaceEntity a, FaceEntity b)
    {
        var ix = Math.Max(0, Math.Min(a.X + a.Width, b.X + b.Width) - Math.Max(a.X, b.X));
        var iy = Math.Max(0, Math.Min(a.Y + a.Height, b.Y + b.Height) - Math.Max(a.Y, b.Y));
        var inter = ix * iy;
        if (inter <= 0) return false;
        var areaA = a.Width * a.Height; var areaB = b.Width * b.Height;
        return inter / Math.Min(areaA, areaB) > 0.5f || inter / (areaA + areaB - inter) > 0.3f;
    }

    public async Task<IReadOnlyList<TaggedFaceView>> GetFacesAsync(string photoId)
        => await BuildViewsAsync(await faces.GetForPhotoAsync(photoId));

    private async Task<IReadOnlyList<TaggedFaceView>> BuildViewsAsync(IEnumerable<FaceEntity> list)
    {
        var people = (await persons.GetAllAsync()).ToDictionary(p => p.Id);
        var views = new List<TaggedFaceView>();
        foreach (var f in list.OrderBy(f => f.X))
        {
            var link = await persons.GetActiveLinkForFaceAsync(f.Id);
            people.TryGetValue(link?.PersonId ?? Guid.Empty, out var p);
            views.Add(new TaggedFaceView(f, p?.Id, p?.DisplayName, link?.IsConfirmed ?? false));
        }

        // One person can only appear once in a photo: a suggestion for someone already confirmed on another
        // face here is almost certainly wrong, so show that face as unnamed instead of pre-filling the name.
        var confirmedHere = views.Where(v => v.IsConfirmed && v.PersonId != null).Select(v => v.PersonId!.Value).ToHashSet();
        for (var i = 0; i < views.Count; i++)
            if (!views[i].IsConfirmed && views[i].PersonId is { } pid && confirmedHere.Contains(pid))
                views[i] = views[i] with { PersonId = null, PersonName = null };
        return views;
    }

    /// <summary>Tag a face with a name; creates the person if the name is new. Returns the person id.</summary>
    public async Task<Guid> TagFaceAsync(Guid faceId, string name)
    {
        name = name.Trim();
        if (name.Length == 0) throw new ArgumentException("Name is required.", nameof(name));
        var all = await persons.GetAllAsync();
        var person = all.FirstOrDefault(p => p.IsNamed && string.Equals(p.DisplayName, name, StringComparison.OrdinalIgnoreCase));
        if (person == null)
        {
            if (gate != null) await gate.RequireRoomForNewPersonAsync("Naming another person");
            var now = DateTime.UtcNow;
            person = new PersonEntity { Id = Guid.NewGuid(), DisplayName = name, IsNamed = true, CreatedAt = now, UpdatedAt = now };
            await persons.UpsertAsync(person);
        }
        await TagCoreAsync(faceId, person.Id, checkTarget: false);
        gate?.Invalidate();
        return person.Id;
    }

    public Task TagFaceAsync(Guid faceId, Guid personId) => TagCoreAsync(faceId, personId, checkTarget: true);

    private async Task TagCoreAsync(Guid faceId, Guid personId, bool checkTarget)
    {
        if (gate != null)
        {
            if (checkTarget) await gate.RequirePersonAsync(personId, "Tagging this person");
            var cur = await persons.GetActiveLinkForFaceAsync(faceId);
            if (cur != null) await gate.RequirePersonAsync(cur.PersonId, "Changing this person");
        }
        // Moving a face from another person: the old link goes (it was wrong or being corrected).
        var old = await persons.GetActiveLinkForFaceAsync(faceId);
        if (old != null && old.PersonId != personId)
        {
            await persons.DeleteLinkAsync(old.PersonId, faceId);
            await personService.RefreshRepresentativeAsync(old.PersonId);
            if ((await persons.GetLinksAsync(old.PersonId)).Count == 0) await persons.DeleteAsync(old.PersonId);
        }
        await persons.SaveLinkAsync(new PersonFaceEntity
        {
            Key = PersonFaceEntity.MakeKey(personId, faceId), PersonId = personId, FaceId = faceId,
            Confidence = 1f, IsConfirmed = true, State = (int)FaceAssignmentState.UserConfirmed
        });
        await PropagateToDuplicatesAsync(faceId, personId);
        await personService.RefreshRepresentativeAsync(personId);
        await personService.NotifyChangedAsync();
    }

    /// <summary>
    /// The same picture imported twice (two photo ids) is the same person by definition, so a name given to one copy is offered on the other copies
    /// straight away and already confirmed (no need to ask twice). Copies that already have a name are left alone.
    /// </summary>
    private async Task PropagateToDuplicatesAsync(Guid faceId, Guid personId)
    {
        var face = await faces.GetAsync(faceId);
        if (face?.Embedding == null) return;
        foreach (var other in await faces.GetNearBoxAsync(face.X, face.Y, face.Width, face.PhotoId))
        {
            if (!DeepMatchService.IsSamePicture(face, other)) continue;
            if (await persons.GetActiveLinkForFaceAsync(other.Id) != null) continue;
            await persons.SaveLinkAsync(new PersonFaceEntity
            {
                Key = PersonFaceEntity.MakeKey(personId, other.Id), PersonId = personId, FaceId = other.Id,
                Confidence = 1f, IsConfirmed = true, State = (int)FaceAssignmentState.UserConfirmed
            });
        }
    }

    /// <summary>Remove the tag from a face (keeps it unknown, no rejection recorded).</summary>
    public async Task UntagFaceAsync(Guid faceId)
    {
        var link = await persons.GetActiveLinkForFaceAsync(faceId);
        if (link == null) return;
        // Clearing a *suggested* name means "that's not them": remember it so the same suggestion doesn't come back.
        if (!link.IsConfirmed) { await personService.RejectFaceAsync(link.PersonId, faceId); return; }
        await persons.DeleteLinkAsync(link.PersonId, faceId);
        await personService.RefreshRepresentativeAsync(link.PersonId);
        await personService.NotifyChangedAsync();
    }

    /// <summary>After new names are taught, sweep existing unknown faces for strong matches.</summary>
    public Task<int> FindMoreAsync(CancellationToken ct = default) => personService.ReassignUnknownAsync(ct);
}
