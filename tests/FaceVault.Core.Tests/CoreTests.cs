using FaceVault.Core.Data;
using FaceVault.Core.Detection;
using FaceVault.Core.Interfaces;
using FaceVault.Core.Data.Repositories;
using FaceVault.Core.Data.Entities;
using FaceVault.Core.Models;
using FaceVault.Core.Services;

namespace FaceVault.Core.Tests;

public class VectorMathTests
{
    [Fact] public void Normalize_ProducesUnitLength()
    { var v = new float[] { 3, 4 }; VectorMath.Normalize(v); Assert.Equal(1f, MathF.Sqrt(v[0] * v[0] + v[1] * v[1]), 4); }
    [Fact] public void Normalize_ZeroVectorUnchanged()
    { var v = new float[3]; VectorMath.Normalize(v); Assert.All(v, x => Assert.Equal(0f, x)); }
    [Fact] public void Cosine_SameVectorIsOne() => Assert.Equal(1f, VectorMath.CosineSimilarity([1, 2, 3], [1, 2, 3]), 5);
    [Fact] public void Cosine_OrthogonalIsZero() => Assert.Equal(0f, VectorMath.CosineSimilarity([1, 0], [0, 1]), 5);
    [Fact] public void Cosine_LengthMismatchThrows() => Assert.Throws<ArgumentException>(() => VectorMath.CosineSimilarity([1], [1, 2]));
    [Fact] public void Bytes_RoundTrip() { var v = new[] { 0.5f, -1.25f, 9f }; Assert.Equal(v, VectorMath.FromBytes(VectorMath.ToBytes(v))); }
}

public class MatcherTests
{
    [Fact] public void StrongPossibleNone()
    {
        var o = new RecognitionOptions { StrongMatchThreshold = 0.8f, PossibleMatchThreshold = 0.5f };
        var m = new FaceMatcher(o);
        var pid = Guid.NewGuid();
        var people = new[] { new PersonPrototypes(pid, [new float[] { 1, 0 }], new HashSet<Guid>()) };
        Assert.Equal(MatchConfidence.Strong, m.FindBestMatch([1, 0], people)!.Confidence);
        Assert.Equal(MatchConfidence.Possible, m.FindBestMatch([0.6f, 0.8f], people)!.Confidence);
        Assert.Null(m.FindBestMatch([0, 1], people));
    }
    [Fact] public void RejectedFaceIsSkipped()
    {
        var m = new FaceMatcher(new RecognitionOptions());
        var face = Guid.NewGuid();
        var people = new[] { new PersonPrototypes(Guid.NewGuid(), [new float[] { 1, 0 }], new HashSet<Guid> { face }) };
        Assert.Null(m.FindBestMatch([1, 0], people, face));
        Assert.NotNull(m.FindBestMatch([1, 0], people, Guid.NewGuid()));
    }
}

public class ClustererTests
{
    [Fact] public void SeparatesGroupsAndLeavesNoise()
    {
        var c = new DbscanClusterer(new RecognitionOptions { ClusterThreshold = 0.9f, ClusterMinPoints = 2 });
        var vs = new List<float[]> { N(1, 0, 0), N(1, .05f, 0), N(0, 1, 0), N(0, 1, .05f), N(0, 0, 1) };
        var cl = c.Cluster(vs);
        Assert.Equal(2, cl.Count);
        Assert.DoesNotContain(4, cl.SelectMany(x => x));
    }
    static float[] N(params float[] v) { VectorMath.Normalize(v); return v; }
}

public class PipelineTests
{
    static string[] Photos() => ["p1_alice", "p2_alice", "p3_alice_bob", "p4_bob", "p5_bob", "p6_none", "p7_carol"];

    [Fact] public async Task Scan_GroupsPeopleAndFindsPhotos()
    {
        using var h = new Harness(Photos());
        await h.RunScanAsync();
        Assert.Equal(ScanState.Completed, h.Scanner.Progress.State);
        var people = await h.Persons.GetSummariesAsync();
        Assert.Equal(2, people.Count);                          // carol has a single face → stays unknown
        var alice = people.OrderByDescending(p => p.PhotoCount).First(p => p.PhotoCount == 3 || p.PhotoCount == 3);
        Assert.All(people, p => Assert.Equal(3, p.PhotoCount));
        var photos = await h.Photos.GetPhotosForPersonAsync(people[0].Id);
        Assert.Equal(3, photos.Count);
        Assert.Equal(1, await h.Faces.CountUnassignedAsync());
    }

    [Fact] public async Task Scan_IsIncrementalAndSkipsDone()
    {
        using var h = new Harness(Photos());
        await h.RunScanAsync();
        var faces = await h.Faces.CountAsync();
        h.Library.Ids.Add("p8_alice");
        await h.RunScanAsync();
        Assert.Equal(faces + 1, await h.Faces.CountAsync());
        Assert.Equal(2, await h.Persons.CountAsync());            // new Alice photo joined the existing person
        Assert.Equal(4, (await h.Persons.GetSummariesAsync()).Max(p => p.PhotoCount));
    }

    [Fact] public async Task Scan_BadPhotoDoesNotStopScan_AndCanBeRetried()
    {
        using var h = new Harness(Photos());
        h.Library.Broken.Add("p2_alice");
        await h.RunScanAsync();
        Assert.Equal(1, h.Scanner.Progress.PhotosFailed);
        Assert.Equal(1, await h.Photos.CountAsync(PhotoScanStatus.Failed));
        Assert.Equal(6, await h.Photos.CountAsync(PhotoScanStatus.Scanned));
        h.Library.Broken.Clear(); h.Scanner.RetryFailed = true;
        await h.RunScanAsync();
        Assert.Equal(0, await h.Photos.CountAsync(PhotoScanStatus.Failed));
    }

    [Fact] public async Task Scan_RetryThatKeepsFailing_TriesEachPhotoOnce_AndEnds()
    {
        using var h = new Harness(Photos());
        h.Library.Broken.Add("p2_alice"); h.Library.Broken.Add("p4_bob");
        await h.RunScanAsync();
        h.Scanner.RetryFailed = true;
        var run = h.RunScanAsync();
        Assert.Same(run, await Task.WhenAny(run, Task.Delay(10000)));   // used to loop forever on photos that fail again
        Assert.Equal(2, h.Scanner.Progress.PhotosProcessed);
        Assert.Equal(2, await h.Photos.CountAsync(PhotoScanStatus.Failed));
        var reasons = await h.Photos.GetFailureReasonsAsync();
        Assert.Equal(2, reasons.Sum(r => r.Count));
    }

    [Fact] public async Task Scan_WithFolderFilter_KeepsPhotosOutsideTheFilter()
    {
        using var h = new Harness(Photos());
        await h.RunScanAsync();
        h.Library.FolderFilter = ["only-this-folder"];   // the fake library ignores it, so simulate a narrowed listing
        h.Library.Ids.RemoveAll(i => i != "p1_alice");
        await h.RunScanAsync();
        Assert.Equal(7, await h.Photos.CountAsync());
    }

    [Fact] public async Task Scan_RemovedPhotosAreDropped()
    {
        using var h = new Harness(Photos());
        await h.RunScanAsync();
        h.Library.Ids.Remove("p7_carol");
        await h.RunScanAsync();
        Assert.Equal(6, await h.Photos.CountAsync());
    }

    [Fact] public async Task Scan_CancelThenResumeCompletes()
    {
        using var h = new Harness(Enumerable.Range(0, 60).Select(i => $"p{i}_{(i % 2 == 0 ? "alice" : "bob")}"));
        var t = h.Scanner.StartAsync();
        h.Scanner.Cancel();
        await t;
        await h.RunScanAsync();
        Assert.Equal(60, await h.Photos.CountAsync(PhotoScanStatus.Scanned));
    }

    [Fact] public async Task ModelChange_MarksStaleAndReprocesses()
    {
        using var h = new Harness(Photos());
        await h.RunScanAsync();
        h.Embedder.ModelVersion = "fake-2";
        await h.RunScanAsync();
        var f = (await h.Faces.GetForPhotoAsync("p1_alice")).Single();
        Assert.Equal("fake-2", f.EmbeddingModelVersion);
    }

    [Fact] public async Task NoModel_StoresFacesWithoutEmbeddings()
    {
        using var h = new Harness(Photos());
        h.Embedder.IsAvailable = false;
        await h.RunScanAsync();
        Assert.Equal(0, await h.Persons.CountAsync());
        Assert.True(await h.Faces.CountAsync() > 0);
    }
}

public class CorrectionTests
{
    static async Task<(Harness h, List<PersonSummary> people)> Setup()
    {
        var h = new Harness(["p1_alice", "p2_alice", "p3_alice", "p4_bob", "p5_bob"]);
        await h.RunScanAsync();
        return (h, await h.Persons.GetSummariesAsync());
    }

    [Fact] public async Task Rename_SetsNamed()
    {
        var (h, people) = await Setup(); using var _ = h;
        await h.People.RenameAsync(people[0].Id, "  Peter ");
        var p = await h.Persons.GetAsync(people[0].Id);
        Assert.True(p!.IsNamed); Assert.Equal("Peter", p.DisplayName);
        await h.People.RenameAsync(people[0].Id, "");
        Assert.False((await h.Persons.GetAsync(people[0].Id))!.IsNamed);
    }

    [Fact] public async Task Merge_MovesFacesAndDeletesSource()
    {
        var (h, people) = await Setup(); using var _ = h;
        await h.People.MergeAsync(people[0].Id, [people[1].Id]);
        var after = await h.Persons.GetSummariesAsync();
        Assert.Single(after);
        Assert.Equal(5, after[0].PhotoCount);
    }

    [Fact] public async Task Reject_IsPermanentAcrossReclustering()
    {
        var (h, people) = await Setup(); using var _ = h;
        var big = people.OrderByDescending(p => p.FaceCount).First();
        var face = (await h.Faces.GetForPersonAsync(big.Id)).First();
        await h.People.RejectFaceAsync(big.Id, face.Id);
        Assert.DoesNotContain(await h.Faces.GetForPersonAsync(big.Id), f => f.Id == face.Id);
        await h.People.ClusterUnassignedAsync();
        Assert.DoesNotContain(await h.Faces.GetForPersonAsync(big.Id), f => f.Id == face.Id);
    }

    [Fact] public async Task Reset_RemovesEverything()
    {
        var (h, _) = await Setup(); using var _h = h;
        await h.Db.ResetAsync();
        Assert.Equal(0, await h.Faces.CountAsync()); Assert.Equal(0, await h.Persons.CountAsync()); Assert.Equal(0, await h.Photos.CountAsync());
    }

    [Fact] public async Task MultiplePeopleInOnePhoto_AppearInBothGalleries()
    {
        using var h = new Harness(["p1_alice_bob", "p2_alice_bob", "p3_alice", "p4_bob"]);
        await h.RunScanAsync();
        var people = await h.Persons.GetSummariesAsync();
        Assert.Equal(2, people.Count);
        var both = await h.Photos.GetPhotosWithAllPeopleAsync(people.Select(p => p.Id).ToList());
        Assert.Equal(2, both.Count);
    }
}

public class PersonTrashAndHistoryTests
{
    static async Task<(Harness h, List<PersonSummary> people)> Setup()
    {
        var h = new Harness(["p1_alice", "p2_alice", "p3_alice", "p4_bob", "p5_bob"]);
        await h.RunScanAsync();
        return (h, await h.Persons.GetSummariesAsync());
    }

    [Fact] public async Task DeletePerson_IsReversible_HidesFromListsAndMatchingUntilRestored()
    {
        var (h, people) = await Setup(); using var _ = h;
        var alice = people.First(p => p.FaceCount == 3);
        await h.People.DeletePersonAsync(alice.Id);

        Assert.DoesNotContain(await h.Persons.GetSummariesAsync(), p => p.Id == alice.Id);
        Assert.DoesNotContain(await h.Persons.GetSummariesAsync(ignored: true), p => p.Id == alice.Id);
        var trashed = await h.Persons.GetDeletedSummariesAsync();
        Assert.Contains(trashed, p => p.Id == alice.Id);
        Assert.NotNull(trashed.First(p => p.Id == alice.Id).DeletedAt);
        Assert.Equal(3, (await h.Faces.GetForPersonAsync(alice.Id)).Count);   // links untouched, ready to restore

        await h.People.RestorePersonAsync(alice.Id);
        Assert.Contains(await h.Persons.GetSummariesAsync(), p => p.Id == alice.Id);
        Assert.Empty(await h.Persons.GetDeletedSummariesAsync());
        Assert.False((await h.Persons.GetAsync(alice.Id))!.IsIgnored);
    }

    [Fact] public async Task PurgeOldDeleted_OnlyRemovesThosePastRetention_AndIsUnrecoverable()
    {
        var (h, people) = await Setup(); using var _ = h;
        var alice = people.First(p => p.FaceCount == 3);
        var bob = people.First(p => p.FaceCount == 2);
        await h.People.DeletePersonAsync(alice.Id);
        await h.People.DeletePersonAsync(bob.Id);

        // Backdate bob's removal past the retention window; alice stays fresh.
        var bobEntity = await h.Persons.GetAsync(bob.Id);
        bobEntity!.DeletedAt = DateTime.UtcNow.AddDays(-(PersonService.TrashRetentionDays + 1));
        await h.Persons.UpsertAsync(bobEntity);

        var purged = await h.People.PurgeOldDeletedAsync();
        Assert.Equal(1, purged);
        Assert.Null(await h.Persons.GetAsync(bob.Id));
        Assert.NotNull(await h.Persons.GetAsync(alice.Id));
        Assert.Contains(await h.Persons.GetDeletedSummariesAsync(), p => p.Id == alice.Id);
    }

    [Fact] public async Task Merge_WritesHistoryEntry_WithNamesCapturedAtTheTime()
    {
        var (h, people) = await Setup(); using var _ = h;
        var target = people.First(p => p.FaceCount == 3);
        var source = people.First(p => p.FaceCount == 2);
        await h.People.RenameAsync(target.Id, "Ann");
        await h.People.RenameAsync(source.Id, "Bob");

        await h.People.MergeAsync(target.Id, [source.Id]);

        var entry = Assert.Single(await h.MergeHistory.GetRecentAsync());
        Assert.Equal("Ann", entry.TargetName);
        Assert.Equal("Bob", entry.SourceNames);
        Assert.Equal(2, entry.FaceCount);

        // Renaming the survivor afterwards doesn't rewrite history — it's a snapshot.
        await h.People.RenameAsync(target.Id, "Annabelle");
        Assert.Equal("Ann", (await h.MergeHistory.GetRecentAsync()).Single().TargetName);
    }

    [Fact] public async Task Merge_NoActualSourcesMerged_WritesNoHistoryEntry()
    {
        var (h, people) = await Setup(); using var _ = h;
        var target = people[0];
        await h.People.MergeAsync(target.Id, [target.Id]);   // merging into itself: nothing moves
        Assert.Empty(await h.MergeHistory.GetRecentAsync());
    }
}

public class MergeUndoTests
{
    static float[] Unit(params float[] v) { var a = new float[FakeEmbedder.Dim]; for (var i = 0; i < v.Length; i++) a[i] = v[i]; VectorMath.Normalize(a); return a; }

    static async Task<(Guid person, List<Guid> faces)> Add(Harness h, string? name, params (string photo, float[] emb, bool confirmed, FaceAssignmentState state)[] items)
    {
        var pid = Guid.NewGuid();
        await h.Persons.UpsertAsync(new PersonEntity { Id = pid, DisplayName = name, IsNamed = name != null, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
        var ids = new List<Guid>();
        foreach (var (photo, emb, confirmed, state) in items)
        {
            var f = new FaceEntity { Id = Guid.NewGuid(), PhotoId = photo, Width = .2f, Height = .2f, QualityScore = 1, Embedding = VectorMath.ToBytes(emb), EmbeddingModelVersion = h.Embedder.ModelVersion, CreatedAt = DateTime.UtcNow };
            await h.Faces.AddAsync([f]);
            await h.Persons.SaveLinkAsync(new PersonFaceEntity { Key = PersonFaceEntity.MakeKey(pid, f.Id), PersonId = pid, FaceId = f.Id, IsConfirmed = confirmed, State = (int)state });
            ids.Add(f.Id);
        }
        return (pid, ids);
    }

    [Fact] public async Task Merge_ThenUndo_RestoresSourcePersonAndItsLinksExactly()
    {
        using var h = new Harness([]);
        var (target, _) = await Add(h, "Ann", ("a1", Unit(1), true, FaceAssignmentState.UserConfirmed));
        var (source, sourceFaces) = await Add(h, null, ("b1", Unit(0, 1), false, FaceAssignmentState.AutomaticMatch), ("b2", Unit(0, 1, 1), true, FaceAssignmentState.UserConfirmed));

        var receipt = await h.People.MergeAsync(target, [source]);
        Assert.Null(await h.Persons.GetAsync(source));
        Assert.Equal(3, (await h.Persons.GetLinksAsync(target)).Count);

        await h.People.UndoMergeAsync(receipt);
        var restored = await h.Persons.GetAsync(source);
        Assert.NotNull(restored);
        Assert.False(restored!.IsNamed);
        var restoredLinks = await h.Persons.GetLinksAsync(source);
        Assert.Equal(2, restoredLinks.Count);
        Assert.Contains(restoredLinks, l => l.FaceId == sourceFaces[0] && !l.IsConfirmed);
        Assert.Contains(restoredLinks, l => l.FaceId == sourceFaces[1] && l.IsConfirmed);
        Assert.Single(await h.Persons.GetLinksAsync(target));   // target is back to just its own original face
    }

    [Fact] public async Task Merge_BorrowsSourceName_Undo_RevertsTargetToUnnamed()
    {
        using var h = new Harness([]);
        var (target, _) = await Add(h, null, ("a1", Unit(1), false, FaceAssignmentState.AutomaticMatch));
        var (source, _) = await Add(h, "Bob", ("b1", Unit(0, 1), true, FaceAssignmentState.UserConfirmed));

        var receipt = await h.People.MergeAsync(target, [source]);
        var merged = await h.Persons.GetAsync(target);
        Assert.True(merged!.IsNamed); Assert.Equal("Bob", merged.DisplayName);

        await h.People.UndoMergeAsync(receipt);
        var reverted = await h.Persons.GetAsync(target);
        Assert.False(reverted!.IsNamed); Assert.Null(reverted.DisplayName);
    }

    [Fact] public async Task Merge_OverwritesUnconfirmedTargetLink_Undo_RestoresOriginalTargetLink()
    {
        using var h = new Harness([]);
        // target already has an unconfirmed (automatic) link to a face in photo "shared"
        var (target, targetFaces) = await Add(h, "Ann", ("shared", Unit(1), false, FaceAssignmentState.AutomaticMatch));
        // source has its OWN face (different row) that happens to live in the same photo "shared", confirmed
        var (source, _) = await Add(h, null, ("shared", Unit(1, 0.01f), true, FaceAssignmentState.UserConfirmed));
        var targetFaceId = targetFaces[0];

        // force a genuine overwrite: give source a link to the SAME face id the target already links
        await h.Persons.SaveLinkAsync(new PersonFaceEntity { Key = PersonFaceEntity.MakeKey(source, targetFaceId), PersonId = source, FaceId = targetFaceId, IsConfirmed = true, State = (int)FaceAssignmentState.UserConfirmed });

        var receipt = await h.People.MergeAsync(target, [source]);
        var afterMerge = await h.Persons.GetLinkAsync(target, targetFaceId);
        Assert.True(afterMerge!.IsConfirmed);   // source's confirmed version won

        await h.People.UndoMergeAsync(receipt);
        var afterUndo = await h.Persons.GetLinkAsync(target, targetFaceId);
        Assert.NotNull(afterUndo);
        Assert.False(afterUndo!.IsConfirmed);   // target's original (unconfirmed) link is back
        Assert.Equal((int)FaceAssignmentState.AutomaticMatch, afterUndo.State);
    }

    [Fact] public async Task Merge_SkipsAlreadyConfirmedTargetFace_UndoLeavesItUntouched()
    {
        using var h = new Harness([]);
        var (target, targetFaces) = await Add(h, "Ann", ("p1", Unit(1), true, FaceAssignmentState.UserConfirmed));
        var (source, _) = await Add(h, null, ("p2", Unit(0, 1), false, FaceAssignmentState.AutomaticMatch));
        var targetFaceId = targetFaces[0];
        // source also (incorrectly) claims the target's already-confirmed face
        await h.Persons.SaveLinkAsync(new PersonFaceEntity { Key = PersonFaceEntity.MakeKey(source, targetFaceId), PersonId = source, FaceId = targetFaceId, IsConfirmed = false, State = (int)FaceAssignmentState.AutomaticMatch });

        var receipt = await h.People.MergeAsync(target, [source]);
        var afterMerge = await h.Persons.GetLinkAsync(target, targetFaceId);
        Assert.True(afterMerge!.IsConfirmed);   // target's confirmed link wins, untouched by the merge

        await h.People.UndoMergeAsync(receipt);
        var afterUndo = await h.Persons.GetLinkAsync(target, targetFaceId);
        Assert.True(afterUndo!.IsConfirmed);    // still untouched
    }
}

public class SplitUndoTests
{
    static float[] Unit(params float[] v) { var a = new float[FakeEmbedder.Dim]; for (var i = 0; i < v.Length; i++) a[i] = v[i]; VectorMath.Normalize(a); return a; }

    static async Task<(Guid person, List<Guid> faces)> Add(Harness h, string? name, params (string photo, float[] emb, bool confirmed, FaceAssignmentState state)[] items)
    {
        var pid = Guid.NewGuid();
        await h.Persons.UpsertAsync(new PersonEntity { Id = pid, DisplayName = name, IsNamed = name != null, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
        var ids = new List<Guid>();
        foreach (var (photo, emb, confirmed, state) in items)
        {
            var f = new FaceEntity { Id = Guid.NewGuid(), PhotoId = photo, Width = .2f, Height = .2f, QualityScore = 1, Embedding = VectorMath.ToBytes(emb), EmbeddingModelVersion = h.Embedder.ModelVersion, CreatedAt = DateTime.UtcNow };
            await h.Faces.AddAsync([f]);
            await h.Persons.SaveLinkAsync(new PersonFaceEntity { Key = PersonFaceEntity.MakeKey(pid, f.Id), PersonId = pid, FaceId = f.Id, IsConfirmed = confirmed, State = (int)state });
            ids.Add(f.Id);
        }
        return (pid, ids);
    }

    [Fact] public async Task SplitIntoNewPerson_MovesOnlySelectedFaces_SourceKeptWhenNamedOrNotEmpty()
    {
        using var h = new Harness([]);
        var (ann, annFaces) = await Add(h, "Ann",
            ("a1", Unit(1), true, FaceAssignmentState.UserConfirmed),
            ("a2", Unit(0, 1), true, FaceAssignmentState.UserConfirmed));   // actually a mistakenly-merged stranger

        var receipt = await h.People.SplitFacesAsync(ann, [annFaces[1]]);
        Assert.True(receipt.TargetWasCreated);
        Assert.False(receipt.SourceWasDeleted);

        var annLinks = await h.Persons.GetLinksAsync(ann);
        Assert.Single(annLinks); Assert.Equal(annFaces[0], annLinks[0].FaceId);
        var newPersonLinks = await h.Persons.GetLinksAsync(receipt.TargetId);
        Assert.Single(newPersonLinks); Assert.Equal(annFaces[1], newPersonLinks[0].FaceId);
        var newPerson = await h.Persons.GetAsync(receipt.TargetId);
        Assert.False(newPerson!.IsNamed);
    }

    [Fact] public async Task SplitIntoNewPerson_WithName_NamesTheNewPerson()
    {
        using var h = new Harness([]);
        var (ann, annFaces) = await Add(h, "Ann", ("a1", Unit(1), true, FaceAssignmentState.UserConfirmed), ("a2", Unit(0, 1), true, FaceAssignmentState.UserConfirmed));
        var receipt = await h.People.SplitFacesAsync(ann, [annFaces[1]], newName: "Bob");
        var newPerson = await h.Persons.GetAsync(receipt.TargetId);
        Assert.True(newPerson!.IsNamed); Assert.Equal("Bob", newPerson.DisplayName);
    }

    [Fact] public async Task SplitLastFace_UnnamedSource_DeletesEmptiedSource()
    {
        using var h = new Harness([]);
        var (unnamed, faces) = await Add(h, null, ("u1", Unit(1), true, FaceAssignmentState.UserConfirmed));
        var receipt = await h.People.SplitFacesAsync(unnamed, [faces[0]]);
        Assert.True(receipt.SourceWasDeleted);
        Assert.Null(await h.Persons.GetAsync(unnamed));
    }

    [Fact] public async Task Split_ThenUndo_RestoresSourceExactlyAndDeletesTheNewPerson()
    {
        using var h = new Harness([]);
        var (ann, annFaces) = await Add(h, "Ann", ("a1", Unit(1), true, FaceAssignmentState.UserConfirmed), ("a2", Unit(0, 1), false, FaceAssignmentState.AutomaticMatch));
        var receipt = await h.People.SplitFacesAsync(ann, [annFaces[1]]);

        await h.People.UndoSplitAsync(receipt);
        Assert.Null(await h.Persons.GetAsync(receipt.TargetId));     // the new person never existed before
        var links = await h.Persons.GetLinksAsync(ann);
        Assert.Equal(2, links.Count);
        Assert.Contains(links, l => l.FaceId == annFaces[1] && !l.IsConfirmed && l.State == (int)FaceAssignmentState.AutomaticMatch);
    }

    [Fact] public async Task Split_ThenUndo_RestoresAnEmptiedAndDeletedSourcePerson()
    {
        using var h = new Harness([]);
        var (unnamed, faces) = await Add(h, null, ("u1", Unit(1), true, FaceAssignmentState.UserConfirmed));
        var receipt = await h.People.SplitFacesAsync(unnamed, [faces[0]]);
        Assert.Null(await h.Persons.GetAsync(unnamed));

        await h.People.UndoSplitAsync(receipt);
        var restored = await h.Persons.GetAsync(unnamed);
        Assert.NotNull(restored);
        Assert.Single(await h.Persons.GetLinksAsync(unnamed));
    }

    [Fact] public async Task SplitIntoExistingPerson_OverwritesUnconfirmedLink_UndoRestoresIt()
    {
        using var h = new Harness([]);
        var (ann, annFaces) = await Add(h, "Ann", ("a1", Unit(1), true, FaceAssignmentState.UserConfirmed), ("a2", Unit(0, 1), true, FaceAssignmentState.UserConfirmed));
        var (bob, _) = await Add(h, "Bob", ("b1", Unit(0, 0, 1), false, FaceAssignmentState.AutomaticMatch));
        var faceId = annFaces[1];
        // Bob already (automatically) links the exact face being split, unconfirmed
        await h.Persons.SaveLinkAsync(new PersonFaceEntity { Key = PersonFaceEntity.MakeKey(bob, faceId), PersonId = bob, FaceId = faceId, IsConfirmed = false, State = (int)FaceAssignmentState.AutomaticMatch });

        var receipt = await h.People.SplitFacesAsync(ann, [faceId], intoPersonId: bob);
        Assert.False(receipt.TargetWasCreated);
        var moved = await h.Persons.GetLinkAsync(bob, faceId);
        Assert.True(moved!.IsConfirmed);   // Ann's confirmed version won

        await h.People.UndoSplitAsync(receipt);
        var reverted = await h.Persons.GetLinkAsync(bob, faceId);
        Assert.NotNull(reverted);
        Assert.False(reverted!.IsConfirmed);   // Bob's original link is back
        Assert.NotNull(await h.Persons.GetLinkAsync(ann, faceId));   // and Ann has it back too
    }

    [Fact] public async Task SplitIntoExistingPerson_SkipsAlreadyConfirmedTargetFace()
    {
        using var h = new Harness([]);
        var (ann, annFaces) = await Add(h, "Ann", ("a1", Unit(1), true, FaceAssignmentState.UserConfirmed));
        var (bob, _) = await Add(h, "Bob", ("b1", Unit(0, 1), true, FaceAssignmentState.UserConfirmed));
        var faceId = annFaces[0];
        await h.Persons.SaveLinkAsync(new PersonFaceEntity { Key = PersonFaceEntity.MakeKey(bob, faceId), PersonId = bob, FaceId = faceId, IsConfirmed = true, State = (int)FaceAssignmentState.UserConfirmed });

        await h.People.SplitFacesAsync(ann, [faceId], intoPersonId: bob);
        Assert.NotNull(await h.Persons.GetLinkAsync(ann, faceId));   // untouched: Bob's confirmed link wins, nothing moved
    }
}

public class TaggingTests
{
    static async Task<(Harness h, TaggingService t)> Setup(params string[] ids)
    {
        var h = new Harness(ids);
        var proc = new FaceProcessingService(new FakeDetector(), new FakePreprocessor(), h.Embedder, h.Options);
        var t = new TaggingService(h.Photos, h.Faces, h.Persons, proc, h.People, h.Thumbs, h.Embedder);
        await Task.CompletedTask;
        return (h, t);
    }

    static ImageData Img(string id) => new() { Jpeg = System.Text.Encoding.UTF8.GetBytes(id), Width = 1000, Height = 800 };
    static DevicePhoto Dev(string id) => new() { Id = id, Width = 1000, Height = 800, DateCreated = DateTime.UtcNow, DateModified = DateTime.UtcNow };

    [Fact] public async Task GroupPhoto_ShowsEveryFace_AndTagsThemByName()
    {
        var (h, t) = await Setup(); using var _ = h;
        var a = await t.AnalyzeAsync(Dev("g1_alice_bob_carol"), Img("g1_alice_bob_carol"));
        Assert.Equal(3, a.Faces.Count);
        Assert.All(a.Faces, f => Assert.Null(f.PersonName));
        await t.TagFaceAsync(a.Faces[0].Face.Id, "Alice");
        await t.TagFaceAsync(a.Faces[1].Face.Id, "alice ");          // same person, case/space-insensitive
        var views = await t.GetFacesAsync("g1_alice_bob_carol");
        Assert.Equal("Alice", views[0].PersonName);
        Assert.True(views[0].IsConfirmed);
        Assert.Equal(views[0].PersonId, views[1].PersonId);
        Assert.Equal(2, await h.Persons.CountAsync() + 1);           // one person created; two faces share it
    }

    [Fact] public async Task TaggedFace_TeachesRecognition_ForOtherPhotos()
    {
        var (h, t) = await Setup(); using var _ = h;
        var a = await t.AnalyzeAsync(Dev("g1_alice"), Img("g1_alice"));
        await t.TagFaceAsync(a.Faces[0].Face.Id, "Alice");
        // Later, a different photo of Alice is analysed: the existing name is suggested automatically.
        var b = await t.AnalyzeAsync(Dev("g2_alice"), Img("g2_alice"));
        Assert.Equal("Alice", b.Faces[0].PersonName);
        Assert.False(b.Faces[0].IsConfirmed);                          // suggestion, not a user confirmation
    }

    [Fact] public async Task Retag_MovesFace_AndRemovesEmptiedPerson()
    {
        var (h, t) = await Setup(); using var _ = h;
        var a = await t.AnalyzeAsync(Dev("g1_alice"), Img("g1_alice"));
        await t.TagFaceAsync(a.Faces[0].Face.Id, "Alicia");
        await t.TagFaceAsync(a.Faces[0].Face.Id, "Alice");
        var people = await h.Persons.GetAllAsync();
        Assert.Single(people);
        Assert.Equal("Alice", people[0].DisplayName);
    }

    [Fact] public async Task Untag_ClearsName()
    {
        var (h, t) = await Setup(); using var _ = h;
        var a = await t.AnalyzeAsync(Dev("g1_alice"), Img("g1_alice"));
        await t.TagFaceAsync(a.Faces[0].Face.Id, "Alice");
        await t.UntagFaceAsync(a.Faces[0].Face.Id);
        Assert.Null((await t.GetFacesAsync("g1_alice"))[0].PersonName);
    }

    [Fact] public async Task EmptyName_Throws()
    {
        var (h, t) = await Setup(); using var _ = h;
        var a = await t.AnalyzeAsync(Dev("g1_alice"), Img("g1_alice"));
        await Assert.ThrowsAsync<ArgumentException>(() => t.TagFaceAsync(a.Faces[0].Face.Id, "  "));
    }

    [Fact] public async Task ClearingASuggestion_MeansNotThem_AndItDoesNotComeBack()
    {
        var (h, t) = await Setup(); using var _ = h;
        var a = await t.AnalyzeAsync(Dev("g1_alice"), Img("g1_alice"));
        await t.TagFaceAsync(a.Faces[0].Face.Id, "Alice");
        var b = await t.AnalyzeAsync(Dev("g2_alice"), Img("g2_alice"));
        Assert.Equal("Alice", b.Faces[0].PersonName);                                  // suggested
        await t.UntagFaceAsync(b.Faces[0].Face.Id);                                    // user says no
        Assert.Null((await t.GetFacesAsync("g2_alice"))[0].PersonName);
        await h.People.ReassignUnknownAsync();                                         // a later "find more" sweep
        Assert.Null((await t.GetFacesAsync("g2_alice"))[0].PersonName);
    }

    [Fact] public async Task SamePersonIsNotSuggestedTwiceInOnePhoto()
    {
        var (h, t) = await Setup(); using var _ = h;
        var a = await t.AnalyzeAsync(Dev("g1_alice"), Img("g1_alice"));
        await t.TagFaceAsync(a.Faces[0].Face.Id, "Alice");
        // Two look-alikes of Alice in one photo: only the confirmed one may carry the name; the other stays unnamed.
        var b = await t.AnalyzeAsync(Dev("g2_alice_alice"), Img("g2_alice_alice"));
        await t.TagFaceAsync(b.Faces[0].Face.Id, "Alice");
        var views = await t.GetFacesAsync("g2_alice_alice");
        Assert.Equal(1, views.Count(v => v.PersonName == "Alice"));
    }

    [Fact] public async Task LookCloser_KeepsExistingNames_AndDoesNotDuplicateFaces()
    {
        var (h, t) = await Setup(); using var _ = h;
        var a = await t.AnalyzeAsync(Dev("g1_alice_bob"), Img("g1_alice_bob"));
        await t.TagFaceAsync(a.Faces[0].Face.Id, "Alice");
        var again = await t.AnalyzeAsync(Dev("g1_alice_bob"), Img("g1_alice_bob"), forceRedetect: true);
        Assert.Equal(2, again.Faces.Count);                                            // nothing new found → nothing added
        Assert.Equal("Alice", again.Faces.Single(f => f.Face.Id == a.Faces[0].Face.Id).PersonName);
        Assert.True(again.Faces.Single(f => f.Face.Id == a.Faces[0].Face.Id).IsConfirmed);
    }
}


public class MergeSuggestionTests
{
    static float[] Unit(params float[] v) { var a = new float[FakeEmbedder.Dim]; for (var i = 0; i < v.Length; i++) a[i] = v[i]; VectorMath.Normalize(a); return a; }

    /// <summary>Adds a person with one face per (photo, embedding).</summary>
    static async Task<Guid> AddPerson(Harness h, string? name, params (string photo, float[] emb)[] faces)
    {
        var pid = Guid.NewGuid();
        await h.Persons.UpsertAsync(new PersonEntity { Id = pid, DisplayName = name, IsNamed = name != null, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
        foreach (var (photo, emb) in faces)
        {
            var f = new FaceEntity { Id = Guid.NewGuid(), PhotoId = photo, Width = .2f, Height = .2f, QualityScore = 1, Embedding = VectorMath.ToBytes(emb), EmbeddingModelVersion = h.Embedder.ModelVersion, CreatedAt = DateTime.UtcNow };
            await h.Faces.AddAsync([f]);
            await h.Persons.SaveLinkAsync(new PersonFaceEntity { Key = PersonFaceEntity.MakeKey(pid, f.Id), PersonId = pid, FaceId = f.Id, State = (int)FaceAssignmentState.AutomaticMatch });
        }
        return pid;
    }

    static MergeSuggestionService Svc(Harness h) => new(h.Persons, h.Faces, h.Settings, h.Embedder, h.Options);

    [Fact] public async Task SimilarPeopleInDifferentPhotos_AreSuggested_AndReportProgress()
    {
        using var h = new Harness([]);
        var a = await AddPerson(h, null, ("p1", Unit(1, 0.2f)));
        var b = await AddPerson(h, null, ("p2", Unit(1, 0.3f)));            // very similar to a
        await AddPerson(h, null, ("p3", Unit(0, 0, 1)));                    // unrelated
        var reports = new List<(int, int)>();
        var found = await Svc(h).FindAsync(new SyncProgress(reports));
        Assert.Single(found);
        Assert.Equal(new HashSet<Guid> { a, b }, new HashSet<Guid> { found[0].AId, found[0].BId });
        Assert.Equal((3, 3), reports.Last());                               // "3 of 3 people"
    }

    [Fact] public async Task PeopleTogetherInAPhoto_AreNeverSuggested()
    {
        using var h = new Harness([]);
        await AddPerson(h, null, ("same-photo", Unit(1, 0.2f)));
        await AddPerson(h, null, ("same-photo", Unit(1, 0.3f)));            // look alike, but in one photo → two people
        Assert.Empty(await Svc(h).FindAsync());
    }

    [Fact] public async Task TwoDifferentlyNamedPeople_AreNeverSuggested_ButNamedPlusUnnamedIs()
    {
        using var h = new Harness([]);
        await AddPerson(h, "Dan", ("p1", Unit(1, 0.2f)));
        await AddPerson(h, "Daniel", ("p2", Unit(1, 0.3f)));
        Assert.Empty(await Svc(h).FindAsync());
        await AddPerson(h, null, ("p3", Unit(1, 0.25f)));
        Assert.Equal(2, (await Svc(h).FindAsync()).Count);                  // the unnamed one pairs with each named one
    }

    [Fact] public async Task DismissedPair_DoesNotComeBack()
    {
        using var h = new Harness([]);
        var a = await AddPerson(h, null, ("p1", Unit(1, 0.2f)));
        var b = await AddPerson(h, null, ("p2", Unit(1, 0.3f)));
        var svc = Svc(h);
        Assert.Single(await svc.FindAsync());
        await svc.DismissAsync(b, a);                                       // order must not matter
        Assert.Empty(await svc.FindAsync());
        Assert.Empty(svc.Latest);
    }

    sealed class SyncProgress(List<(int, int)> sink) : IProgress<(int Done, int Total)> { public void Report((int Done, int Total) v) => sink.Add(v); }
}

public class NamingServiceTests
{
    static async Task<(Guid person, Guid face)> Add(Harness h, string photo, string? name, bool linked)
    {
        var pid = Guid.NewGuid();
        var f = new FaceEntity { Id = Guid.NewGuid(), PhotoId = photo, Width = .2f, Height = .2f, QualityScore = 1, CreatedAt = DateTime.UtcNow };
        await h.Faces.AddAsync([f]);
        if (linked)
        {
            await h.Persons.UpsertAsync(new PersonEntity { Id = pid, DisplayName = name, IsNamed = name != null, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
            await h.Persons.SaveLinkAsync(new PersonFaceEntity { Key = PersonFaceEntity.MakeKey(pid, f.Id), PersonId = pid, FaceId = f.Id, State = (int)FaceAssignmentState.AutomaticMatch });
        }
        return (pid, f.Id);
    }

    static NamingService Svc(Harness h) => new(h.Persons, h.Faces, h.People, new TaggingService(h.Photos, h.Faces, h.Persons, new FaceProcessingService(new FakeDetector(), new FakePreprocessor(), h.Embedder, h.Options), h.People, h.Thumbs, h.Embedder));

    [Fact] public async Task Queue_HasUnnamedPeopleFirst_ThenUngroupedFaces_AndSkipsNamed()
    {
        using var h = new Harness([]);
        var (named, _) = await Add(h, "p1", "Ann", true);
        var (unnamed, _) = await Add(h, "p2", null, true);
        var (_, loose) = await Add(h, "p3", null, false);
        var q = await Svc(h).BuildQueueAsync();
        Assert.Equal(2, q.Count);
        Assert.Equal(unnamed, q[0].PersonId);
        Assert.Equal(loose, q[1].FaceId);
        Assert.DoesNotContain(q, i => i.PersonId == named);
    }

    [Fact] public async Task NamingAPerson_WithAnExistingName_MergesInsteadOfDuplicating()
    {
        using var h = new Harness([]);
        var (ann, _) = await Add(h, "p1", "Ann", true);
        var (other, _) = await Add(h, "p2", null, true);
        var outcome = (await Svc(h).NameAsync(new NamingItem(other, null, null), "ann")).Outcome;
        Assert.Equal(NamingOutcome.MergedIntoExisting, outcome);
        var all = await h.Persons.GetAllAsync();
        Assert.Single(all);
        Assert.Equal(ann, all[0].Id);
        Assert.Equal(2, (await h.Faces.GetForPersonAsync(ann)).Count);
    }

    [Fact] public async Task NamingAnUngroupedFace_CreatesAPerson_ThenLeavesTheQueue()
    {
        using var h = new Harness([]);
        var (_, loose) = await Add(h, "p1", null, false);
        var svc = Svc(h);
        Assert.Equal(NamingOutcome.Named, (await svc.NameAsync(new NamingItem(null, loose, "p1"), "Bo")).Outcome);
        Assert.Empty(await svc.BuildQueueAsync());
        Assert.Contains(await h.Persons.GetAllAsync(), p => p.DisplayName == "Bo" && p.IsNamed);
    }
}

public class ScrfdDecoderTests
{
    [Fact]
    public void Decodes_one_anchor_into_a_normalised_face_and_ignores_low_scores()
    {
        // 640 input, stride 8 → 80x80 cells x 2 anchors. Put one confident anchor in cell (10, 5) = anchor index (5*80+10)*2.
        float[][] Empty(int per) => ScrfdDecoder.Strides.Select(s => new float[(640 / s) * (640 / s) * ScrfdDecoder.AnchorsPerCell * per]).ToArray();
        var scores = Empty(1); var boxes = Empty(4); var kps = Empty(10);
        var i = (5 * 80 + 10) * 2;
        scores[0][i] = 0.9f; scores[0][i + 1] = 0.2f;                      // second anchor is below threshold
        boxes[0][i * 4] = 2; boxes[0][i * 4 + 1] = 2; boxes[0][i * 4 + 2] = 2; boxes[0][i * 4 + 3] = 2;   // ±2 strides = ±16px around (80,40)
        for (var p = 0; p < 5; p++) { kps[0][i * 10 + p * 2] = p - 2; kps[0][i * 10 + p * 2 + 1] = 0; }   // landmarks in a row, left→right

        var faces = ScrfdDecoder.Decode(scores, boxes, kps, 640, scale: 0.5f, originalWidth: 1280, originalHeight: 1280);

        var f = Assert.Single(faces);
        Assert.Equal(0.9f, f.Confidence, 3);
        // centre (80,40) in model px = (160,80) in the original; half-size 16px → 32px original = 0.025 of 1280.
        Assert.Equal((160 - 32) / 1280f, f.Bounds.X, 3);
        Assert.Equal((80 - 32) / 1280f, f.Bounds.Y, 3);
        Assert.Equal(64 / 1280f, f.Bounds.Width, 3);
        Assert.True(f.Landmarks!.LeftEye.X < f.Landmarks.RightEye.X);
        Assert.True(f.Landmarks.MouthLeft.X < f.Landmarks.MouthRight.X);
    }

    [Fact]
    public void Overlapping_detections_collapse_to_the_best_one()
    {
        float[][] Empty(int per) => ScrfdDecoder.Strides.Select(s => new float[(640 / s) * (640 / s) * ScrfdDecoder.AnchorsPerCell * per]).ToArray();
        var scores = Empty(1); var boxes = Empty(4); var kps = Empty(10);
        foreach (var (idx, sc) in new[] { (0, 0.95f), (1, 0.7f) })   // two anchors in the same cell → identical boxes
        {
            scores[0][idx] = sc;
            for (var d = 0; d < 4; d++) boxes[0][idx * 4 + d] = 3;
        }
        var faces = ScrfdDecoder.Decode(scores, boxes, kps, 640, 1f, 640, 640);
        Assert.Single(faces);
        Assert.Equal(0.95f, faces[0].Confidence, 3);
    }
}

public class DeepMatchTests
{
    static float[] Unit(params float[] v) { var a = new float[FakeEmbedder.Dim]; for (var i = 0; i < v.Length; i++) a[i] = v[i]; VectorMath.Normalize(a); return a; }
    static int _slot;

    /// <summary>Each face gets its own box (like real, different photos) unless <paramref name="x"/> is given.</summary>
    static async Task<Guid> AddFace(Harness h, string photo, float[] emb, Guid? person, bool confirmed, float? x = null)
    {
        var f = new FaceEntity { Id = Guid.NewGuid(), PhotoId = photo, X = x ?? (Interlocked.Increment(ref _slot) % 13) * 0.07f, Y = 0.3f, Width = .2f, Height = .2f, QualityScore = 1, CreatedAt = DateTime.UtcNow,
            Embedding = VectorMath.ToBytes(emb), EmbeddingModelVersion = h.Embedder.ModelVersion };
        await h.Faces.AddAsync([f]);
        if (person is { } pid)
            await h.Persons.SaveLinkAsync(new PersonFaceEntity { Key = PersonFaceEntity.MakeKey(pid, f.Id), PersonId = pid, FaceId = f.Id, IsConfirmed = confirmed, Confidence = 0.6f,
                State = (int)(confirmed ? FaceAssignmentState.UserConfirmed : FaceAssignmentState.AutomaticMatch) });
        return f.Id;
    }

    static async Task<Guid> Person(Harness h, string? name)
    {
        var id = Guid.NewGuid();
        await h.Persons.UpsertAsync(new PersonEntity { Id = id, DisplayName = name, IsNamed = name != null, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
        return id;
    }

    [Fact]
    public async Task Naming_OneCopyOfAPicture_SuggestsTheNameOnTheOtherCopy()
    {
        var h = new Harness(["copy1", "copy2", "elsewhere"]);
        var proc = new FaceProcessingService(new FakeDetector(), new FakePreprocessor(), h.Embedder, h.Options);
        var tagging = new TaggingService(h.Photos, h.Faces, h.Persons, proc, h.People, h.Thumbs, h.Embedder);
        var a = await AddFace(h, "copy1", Unit(1, 0.2f), null, false, x: 0.4f);
        var b = await AddFace(h, "copy2", Unit(1, 0.2f), null, false, x: 0.4f);
        var other = await AddFace(h, "elsewhere", Unit(1, 0.2f), null, false, x: 0.1f);
        await tagging.TagFaceAsync(a, "TJ");
        var link = await h.Persons.GetActiveLinkForFaceAsync(b);
        Assert.NotNull(link);
        Assert.True(link!.IsConfirmed);   // a copy of the same picture needs no second confirmation
        Assert.Null(await h.Persons.GetActiveLinkForFaceAsync(other));   // a different photo is not offered automatically
    }

    [Fact]
    public async Task PrimaryFace_IsKept_UntilThatFaceLeavesThePerson()
    {
        var h = new Harness(["a", "b"]);
        var p = await Person(h, "Ann");
        var f1 = await AddFace(h, "a", Unit(1, 0.1f), p, true);
        var f2 = await AddFace(h, "b", Unit(1, 0.2f), p, true);
        await h.People.SetPrimaryFaceAsync(p, f2);
        await h.People.RefreshRepresentativeAsync(p);
        Assert.Equal(f2, (await h.Persons.GetAsync(p))!.RepresentativeFaceId);
        await h.Persons.DeleteLinkAsync(p, f2);
        await h.People.RefreshRepresentativeAsync(p);
        var after = await h.Persons.GetAsync(p);
        Assert.Equal(f1, after!.RepresentativeFaceId);
        Assert.Null(after.PrimaryFaceId);
    }

    static DeepMatchService Svc(Harness h) => new(h.Persons, h.Faces, h.Embedder, h.Options);

    [Fact] public async Task WhoIsThis_RanksNamedPeopleByCloseness_AndLeavesOutFarOnes()
    {
        using var h = new Harness([]);
        var ann = await Person(h, "Ann"); var bob = await Person(h, "Bob"); var cat = await Person(h, "Cat");
        await AddFace(h, "old1", Unit(1, 0.1f), ann, true);
        await AddFace(h, "old2", Unit(1, 0.7f), bob, true);
        await AddFace(h, "old3", Unit(0, 0, 0, 1), cat, true);
        var q = await AddFace(h, "new", Unit(1, 0), null, false);

        var c = await Svc(h).WhoIsThisAsync(q);
        Assert.Equal("Ann", c[0].Name);
        Assert.Equal("Bob", c[1].Name);
        Assert.DoesNotContain(c, x => x.Name == "Cat");
        Assert.True(c[0].Score > c[1].Score);
    }

    [Fact] public async Task WhoIsThis_LeavesOutPeopleAlreadyConfirmedInThisPhoto()
    {
        using var h = new Harness([]);
        var ann = await Person(h, "Ann"); var bob = await Person(h, "Bob");
        await AddFace(h, "old1", Unit(1, 0.05f), ann, true);
        await AddFace(h, "old2", Unit(1, 0.1f), bob, true);
        await AddFace(h, "new", Unit(1, 0.02f), ann, true);
        var open = await AddFace(h, "new", Unit(1, 0), null, false);
        Assert.Equal(["Bob"], (await Svc(h).WhoIsThisAsync(open)).Select(c => c.Name).ToArray());
    }

    [Fact] public async Task Scan_FindsUnmarkedLookalikesInOtherPhotos_BestFirst()
    {
        using var h = new Harness([]);
        var ann = await Person(h, "Ann");
        await AddFace(h, "known", Unit(1, 0.05f), ann, true);
        var q = await AddFace(h, "new", Unit(1, 0), null, false);
        var near = await AddFace(h, "other1", Unit(1, 0.1f), null, false);
        var nearer = await AddFace(h, "other2", Unit(1, 0.03f), null, false);
        await AddFace(h, "other3", Unit(0, 0, 1), null, false);                      // unrelated
        await AddFace(h, "other4", Unit(1, 0.02f), ann, true);                       // confirmed as Ann: settled
        await AddFace(h, "new", Unit(1, 0.01f), null, false);                        // same photo: can't be the same person

        var m = await Svc(h).ScanUnmarkedAsync(q, ann);
        Assert.Equal([nearer, near], m.Select(x => x.FaceId).ToArray());
    }

    [Fact] public async Task Scan_SkipsFacesAlreadyNamedAsSomeoneElse_AndFacesTheUserRejected()
    {
        using var h = new Harness([]);
        var ann = await Person(h, "Ann"); var bob = await Person(h, "Bob");
        await AddFace(h, "known", Unit(1, 0.05f), ann, true);
        var q = await AddFace(h, "new", Unit(1, 0), null, false);
        await AddFace(h, "o1", Unit(1, 0.02f), bob, false);                          // suggested as Bob: not "unmarked"
        var rejected = await AddFace(h, "o2", Unit(1, 0.02f), null, false);
        await h.Persons.SaveLinkAsync(new PersonFaceEntity { Key = PersonFaceEntity.MakeKey(ann, rejected), PersonId = ann, FaceId = rejected, State = (int)FaceAssignmentState.UserRejected });
        var ok = await AddFace(h, "o3", Unit(1, 0.04f), null, false);
        Assert.Equal([ok], (await Svc(h).ScanUnmarkedAsync(q, ann)).Select(x => x.FaceId).ToArray());
    }

    [Fact] public async Task CopiesOfTheSamePicture_AreNotOfferedAsLookalikes()
    {
        using var h = new Harness([]);
        var ann = await Person(h, "Ann");
        await AddFace(h, "known", Unit(1, 0.05f), ann, true);
        var q = await AddFace(h, "new", Unit(1, 0), null, false, x: 0.5f);
        await AddFace(h, "new-copy", Unit(1, 0), null, false, x: 0.5f);              // same picture imported twice (same box, same face)
        await AddFace(h, "new-copy", Unit(1, 0.9f), null, false, x: 0.1f);           // ...and the other faces in that copy go too
        var real = await AddFace(h, "elsewhere", Unit(1, 0.05f), null, false, x: 0.2f);
        Assert.Equal([real], (await Svc(h).ScanUnmarkedAsync(q, ann)).Select(x => x.FaceId).ToArray());
    }

    [Fact] public async Task ListFaces_AreTheOnesAlreadyGroupedWithThePerson_NotConfirmed()
    {
        using var h = new Harness([]);
        var ann = await Person(h, "Ann");
        await AddFace(h, "known", Unit(1, 0.05f), ann, true);
        var q = await AddFace(h, "new", Unit(1, 0), null, false);
        var pending = await AddFace(h, "p1", Unit(1, 0.2f), ann, false);             // auto-matched to Ann, not confirmed
        await AddFace(h, "p2", Unit(1, 0.1f), ann, true);                            // confirmed: settled
        await AddFace(h, "p3", Unit(1, 0.1f), null, false);                          // unmarked: belongs to the scan, not the list
        var list = await Svc(h).GetListFacesAsync(q, ann);
        Assert.Equal([pending], list.Select(x => x.FaceId).ToArray());
    }

    [Fact] public async Task ListFaces_IncludeTheFacesOwnGroup_WhenNoPersonIsPicked()
    {
        using var h = new Harness([]);
        var cluster = await Person(h, null);                                         // an unnamed group this face belongs to
        var q = await AddFace(h, "new", Unit(1, 0), cluster, false);
        var mate = await AddFace(h, "p1", Unit(1, 0.1f), cluster, false);
        Assert.Equal([mate], (await Svc(h).GetListFacesAsync(q, null)).Select(x => x.FaceId).ToArray());
    }

    [Fact] public async Task CountMore_AddsListAndScan()
    {
        using var h = new Harness([]);
        var ann = await Person(h, "Ann");
        var q = await AddFace(h, "new", Unit(1, 0), ann, true);
        await AddFace(h, "p1", Unit(1, 0.05f), ann, false);
        await AddFace(h, "p2", Unit(1, 0.08f), null, false);
        await AddFace(h, "p3", Unit(0, 0, 1), null, false);
        Assert.Equal(2, await Svc(h).CountMoreAsync(q, ann));
    }

    [Fact] public async Task QuickConfirm_GroupsPendingMatchesByPerson_SkipsOnesWhereThePersonIsAlreadyInThatPhoto()
    {
        using var h = new Harness([]);
        var ann = await Person(h, "Ann"); var bob = await Person(h, "Bob");
        await AddFace(h, "a", Unit(1), ann, true);                                   // Ann confirmed in photo a
        await AddFace(h, "a", Unit(0, 1), ann, false);                               // a second "Ann" in the same photo: can't be
        var ok1 = await AddFace(h, "b", Unit(1, 0.1f), ann, false);
        var ok2 = await AddFace(h, "c", Unit(1, 0.2f), ann, false);
        var bobFace = await AddFace(h, "d", Unit(0, 0, 1), bob, false);
        var groups = await new QuickConfirmService(h.Persons, h.Faces).GetPendingAsync();
        Assert.Equal(2, groups.Count);
        Assert.Equal([ok1, ok2], groups.Single(g => g.Name == "Ann").Faces.Select(f => f.FaceId).OrderBy(x => x == ok1 ? 0 : 1).ToArray());
        Assert.Equal([bobFace], groups.Single(g => g.Name == "Bob").Faces.Select(f => f.FaceId).ToArray());
        Assert.Equal(3, await new QuickConfirmService(h.Persons, h.Faces).CountAsync());
    }

    [Fact] public async Task PhotoResolution_CountsConfirmedFacesOnly()
    {
        using var h = new Harness([]);
        var ann = await Person(h, "Ann");
        await AddFace(h, "p", Unit(1), ann, true);
        await AddFace(h, "p", Unit(0, 1), ann, false);
        await AddFace(h, "p", Unit(0, 0, 1), null, false);
        var r = (await h.Photos.GetResolutionAsync())["p"];
        Assert.Equal(3, r.Total);
        Assert.Equal(1, r.Resolved);
    }

    [Fact] public void MatchScale_IsMonotonic_AndAnchoredOnTheThresholds()
    {
        Assert.Equal(0, MatchScale.ToPercent(0.1f));
        Assert.Equal(50, MatchScale.ToPercent(0.42f));
        Assert.Equal(80, MatchScale.ToPercent(0.55f));
        Assert.Equal(100, MatchScale.ToPercent(0.9f));
        var last = -1;
        for (var c = 0f; c <= 1f; c += 0.01f) { var p = MatchScale.ToPercent(c); Assert.True(p >= last); last = p; }
    }
}

public class PersonMatchTests
{
    static float[] Unit(params float[] v) { var a = new float[FakeEmbedder.Dim]; for (var i = 0; i < v.Length; i++) a[i] = v[i]; VectorMath.Normalize(a); return a; }

    static async Task<(Guid person, List<Guid> faces)> Add(Harness h, string? name, bool confirmed, params (string photo, float[] emb)[] items)
    {
        var pid = Guid.NewGuid();
        await h.Persons.UpsertAsync(new PersonEntity { Id = pid, DisplayName = name, IsNamed = name != null, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
        var ids = new List<Guid>();
        foreach (var (photo, emb) in items)
        {
            var f = new FaceEntity { Id = Guid.NewGuid(), PhotoId = photo, Width = .2f, Height = .2f, QualityScore = 1, Embedding = VectorMath.ToBytes(emb), EmbeddingModelVersion = h.Embedder.ModelVersion, CreatedAt = DateTime.UtcNow };
            await h.Faces.AddAsync([f]);
            await h.Persons.SaveLinkAsync(new PersonFaceEntity { Key = PersonFaceEntity.MakeKey(pid, f.Id), PersonId = pid, FaceId = f.Id, IsConfirmed = confirmed, State = (int)(confirmed ? FaceAssignmentState.UserConfirmed : FaceAssignmentState.AutomaticMatch) });
            ids.Add(f.Id);
        }
        return (pid, ids);
    }

    static PersonMatchService Svc(Harness h) => new(h.Faces, h.Persons, h.People, h.Embedder, h.Options);

    [Fact] public async Task FindsLookAlikesAcrossGroups_OnePerPhoto_SkipsOthersAndRejected()
    {
        using var h = new Harness([]);
        var (ann, _) = await Add(h, "Ann", true, ("a1", Unit(1)));
        var (g2, g2f) = await Add(h, null, false, ("b1", Unit(1, 0.05f)), ("b1", Unit(1, 0.06f)));   // same photo twice: only the best is offered
        var (_, other) = await Add(h, null, false, ("c1", Unit(0, 0, 1)));                         // someone else entirely
        var (_, rej) = await Add(h, null, false, ("d1", Unit(1, 0.04f)));
        await h.People.RejectFaceAsync(ann, rej[0]);
        var found = await Svc(h).FindAsync(ann);
        var m = Assert.Single(found);
        Assert.Equal(g2, m.FromPersonId);
        Assert.Equal("b1", m.PhotoId);
        Assert.True(m.Percent >= PersonMatchService.StrongPercent);
    }

    [Fact] public async Task Accept_MovesFacesAsConfirmed_DropsEmptyUnnamedGroups_AndUndoRestores()
    {
        using var h = new Harness([]);
        var (ann, _) = await Add(h, "Ann", true, ("a1", Unit(1)));
        var (g2, g2f) = await Add(h, null, false, ("b1", Unit(1, 0.05f)));
        var (g3, _) = await Add(h, null, false, ("c1", Unit(1, 0.07f)), ("c2", Unit(0, 0, 1)));   // keeps a face the user did not accept
        var svc = Svc(h);
        var found = await svc.FindAsync(ann);
        Assert.Equal(2, found.Count);
        var receipt = await svc.AcceptAsync(ann, found);

        Assert.Null(await h.Persons.GetAsync(g2));                 // emptied + unnamed → gone
        Assert.NotNull(await h.Persons.GetAsync(g3));              // still has a face → stays
        Assert.All(await h.Persons.GetLinksAsync(ann), l => Assert.True(l.IsConfirmed));
        Assert.Equal(3, (await h.Persons.GetLinksAsync(ann)).Count);
        Assert.Empty(await svc.FindAsync(ann));                    // nothing left to offer

        await svc.UndoAsync(receipt);
        Assert.NotNull(await h.Persons.GetAsync(g2));
        Assert.Single(await h.Persons.GetLinksAsync(ann));
        Assert.Equal(g2, (await h.Persons.GetActiveLinkForFaceAsync(g2f[0]))!.PersonId);
        Assert.Equal(2, (await svc.FindAsync(ann)).Count);
    }

    [Fact] public async Task OwnUnconfirmedGroupFaces_AreOffered_ConfirmedOnAccept_AndUndoRestoresThem()
    {
        using var h = new Harness([]);
        var (ann, faces) = await Add(h, "Ann", false, ("a1", Unit(1)), ("a2", Unit(1, 0.05f)), ("a3", Unit(1, 0.08f)));
        var svc = Svc(h);
        var found = await svc.FindAsync(ann);
        Assert.Equal(3, found.Count);
        Assert.All(found, m => Assert.Equal(ann, m.FromPersonId));
        var receipt = await svc.AcceptAsync(ann, found);
        Assert.All(await h.Persons.GetLinksAsync(ann), l => Assert.True(l.IsConfirmed));
        Assert.Empty(await svc.FindAsync(ann));
        await svc.UndoAsync(receipt);
        var links = await h.Persons.GetLinksAsync(ann);
        Assert.Equal(3, links.Count);
        Assert.All(links, l => Assert.False(l.IsConfirmed));
    }

    [Fact] public async Task Reject_HidesFacesFromFutureSearches()
    {
        using var h = new Harness([]);
        var (ann, _) = await Add(h, "Ann", true, ("a1", Unit(1)));
        await Add(h, null, false, ("b1", Unit(1, 0.05f)));
        var svc = Svc(h);
        var found = await svc.FindAsync(ann);
        await svc.RejectAsync(ann, found.Select(f => f.FaceId));
        Assert.Empty(await svc.FindAsync(ann));
    }

    [Fact] public void MatchScale_ToCosine_InvertsToPercent()
    {
        foreach (var p in new[] { 50, 65, 80, 90 }) Assert.Equal(p, MatchScale.ToPercent(MatchScale.ToCosine(p)));
    }
}

public class PersonMatchUndoAndIgnoreTests
{
    static float[] Unit(params float[] v) { var a = new float[FakeEmbedder.Dim]; for (var i = 0; i < v.Length; i++) a[i] = v[i]; VectorMath.Normalize(a); return a; }
    static async Task<(Guid person, List<Guid> faces)> Add(Harness h, string? name, bool confirmed, params (string photo, float[] emb)[] items)
    {
        var pid = Guid.NewGuid();
        await h.Persons.UpsertAsync(new PersonEntity { Id = pid, DisplayName = name, IsNamed = name != null, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
        var ids = new List<Guid>();
        foreach (var (photo, emb) in items)
        {
            var f = new FaceEntity { Id = Guid.NewGuid(), PhotoId = photo, Width = .2f, Height = .2f, QualityScore = 1, Embedding = VectorMath.ToBytes(emb), EmbeddingModelVersion = h.Embedder.ModelVersion, CreatedAt = DateTime.UtcNow };
            await h.Faces.AddAsync([f]);
            await h.Persons.SaveLinkAsync(new PersonFaceEntity { Key = PersonFaceEntity.MakeKey(pid, f.Id), PersonId = pid, FaceId = f.Id, IsConfirmed = confirmed, State = (int)(confirmed ? FaceAssignmentState.UserConfirmed : FaceAssignmentState.AutomaticMatch) });
            ids.Add(f.Id);
        }
        return (pid, ids);
    }
    static PersonMatchService Svc(Harness h) => new(h.Faces, h.Persons, h.People, h.Embedder, h.Options);

    [Fact] public async Task Reject_CanBeUndone_AndRestoredLaterFromTheRejectedList()
    {
        using var h = new Harness([]);
        var (ann, faces) = await Add(h, "Ann", false, ("a1", Unit(1)), ("a2", Unit(1, 0.05f)));
        var svc = Svc(h);
        var r = await svc.RejectAsync(ann, [faces[1]]);
        Assert.Single(await svc.GetRejectedAsync(ann));
        Assert.Single(await h.Persons.GetLinksAsync(ann), l => l.State != (int)FaceAssignmentState.UserRejected);
        await svc.UndoRejectAsync(r);
        Assert.Empty(await svc.GetRejectedAsync(ann));
        Assert.Equal(2, (await h.Persons.GetLinksAsync(ann)).Count(l => l.State == (int)FaceAssignmentState.AutomaticMatch));

        await svc.RejectAsync(ann, [faces[1]]);                       // a wrong click made days ago...
        await svc.RestoreRejectedAsync(ann, [faces[1]]);              // ...is put right from the "Not them" list
        Assert.Empty(await svc.GetRejectedAsync(ann));
        Assert.Contains(await svc.FindAsync(ann), m => m.FaceId == faces[1] || m.FaceId == faces[0]);
    }

    [Fact] public async Task AddByHand_ConfirmsUnassignedFaces_AndUndoes()
    {
        using var h = new Harness([]);
        var (ann, _) = await Add(h, "Ann", true, ("a1", Unit(1)));
        var (lone, loneFaces) = await Add(h, null, false, ("u1", Unit(0, 0, 1)));      // looks nothing like Ann (e.g. upside down)
        await h.Persons.DeleteAsync(lone);                                              // unassigned
        var svc = Svc(h);
        var receipt = await svc.AddByHandAsync(ann, [(loneFaces[0], "u1")]);
        Assert.True((await h.Persons.GetLinkAsync(ann, loneFaces[0]))!.IsConfirmed);
        await svc.UndoAsync(receipt);
        Assert.Null(await h.Persons.GetLinkAsync(ann, loneFaces[0]));
    }

    [Fact] public async Task IgnoredPeople_AreHiddenFromSummariesAndNeverOffered_ButCanBeRestored()
    {
        using var h = new Harness([]);
        var (ann, _) = await Add(h, "Ann", true, ("a1", Unit(1)));
        var (bob, _) = await Add(h, "Bob", false, ("b1", Unit(1, 0.05f)));
        Assert.Equal(2, (await h.Persons.GetSummariesAsync()).Count);
        await h.People.SetIgnoredAsync([bob], true);
        Assert.Single(await h.Persons.GetSummariesAsync());
        Assert.Single(await h.Persons.GetSummariesAsync(ignored: true));
        Assert.Empty(await Svc(h).FindAsync(ann));                                      // Bob's look-alike face is not offered to Ann
        Assert.Empty(await h.Persons.GetPendingMatchesAsync());
        await h.People.SetIgnoredAsync([bob], false);
        Assert.Equal(2, (await h.Persons.GetSummariesAsync()).Count);
    }
}

public class PersonMatchSelfMatchTests
{
    static float[] Unit(params float[] v) { var a = new float[FakeEmbedder.Dim]; for (var i = 0; i < v.Length; i++) a[i] = v[i]; VectorMath.Normalize(a); return a; }
    static PersonMatchService Svc(Harness h) => new(h.Faces, h.Persons, h.People, h.Embedder, h.Options);

    static async Task<Guid> AddPerson(Harness h, string? name, params (string photo, float[] emb, bool confirmed)[] items)
    {
        var pid = Guid.NewGuid();
        await h.Persons.UpsertAsync(new PersonEntity { Id = pid, DisplayName = name, IsNamed = name != null, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
        foreach (var (photo, emb, confirmed) in items)
        {
            var f = new FaceEntity { Id = Guid.NewGuid(), PhotoId = photo, Width = .2f, Height = .2f, QualityScore = 1, Embedding = VectorMath.ToBytes(emb), EmbeddingModelVersion = h.Embedder.ModelVersion, CreatedAt = DateTime.UtcNow };
            await h.Faces.AddAsync([f]);
            await h.Persons.SaveLinkAsync(new PersonFaceEntity { Key = PersonFaceEntity.MakeKey(pid, f.Id), PersonId = pid, FaceId = f.Id, IsConfirmed = confirmed, State = (int)(confirmed ? FaceAssignmentState.UserConfirmed : FaceAssignmentState.AutomaticMatch) });
        }
        return pid;
    }

    [Fact] public async Task UnrelatedUnconfirmedFace_InOwnGroup_NeverSelfMatchesAt100Percent()
    {
        using var h = new Harness([]);
        // Ann's real, confirmed face, plus a face wrongly merged in unconfirmed that looks nothing like her.
        var ann = await AddPerson(h, "Ann", ("a1", Unit(1), true), ("a2", Unit(0, 0, 1), false));
        var found = await Svc(h).FindAsync(ann);
        // Before the fix, "a2" matched ITSELF at 100% (it was its own prototype). With self-comparison excluded,
        // it's only scored against Ann's real face — genuinely dissimilar, so it must not appear at all.
        Assert.DoesNotContain(found, m => m.PhotoId == "a2");
    }

    [Fact] public async Task GenuineStrongMatch_StillScoresHigh_NotSuppressedBySelfExclusion()
    {
        using var h = new Harness([]);
        var ann = await AddPerson(h, "Ann", ("a1", Unit(1), true));
        await AddPerson(h, null, ("b1", Unit(1, 0.02f), false));
        var found = await Svc(h).FindAsync(ann);
        var m = Assert.Single(found);
        Assert.True(m.Percent >= PersonMatchService.StrongPercent);
    }

    [Fact] public async Task TwoUnconfirmedFacesInOwnGroup_StillMatchEachOtherNormally()
    {
        using var h = new Harness([]);
        // Both unconfirmed and genuinely similar: each should still be a candidate from the OTHER's perspective,
        // not rely on (and not be blocked by excluding) self-comparison.
        var ann = await AddPerson(h, "Ann", ("a1", Unit(1), true), ("a2", Unit(1, 0.03f), false), ("a3", Unit(1, 0.05f), false));
        var found = await Svc(h).FindAsync(ann);
        Assert.Equal(2, found.Count);
        Assert.All(found, m => Assert.True(m.Percent >= PersonMatchService.StrongPercent));
    }
}

public class StorageSizeTests
{
    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(1023, "1023 B")]
    [InlineData(1024, "1 KB")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(1024 * 1024, "1 MB")]
    [InlineData(5 * 1024 * 1024, "5 MB")]
    [InlineData(1024L * 1024 * 1024, "1 GB")]
    [InlineData(2_500_000_000L, "2.33 GB")]
    public void FormatBytes_RendersHumanReadableSizes(long bytes, string expected) =>
        Assert.Equal(expected, StorageSize.FormatBytes(bytes));

    [Fact] public void DirSize_MissingDirectory_ReturnsZero() =>
        Assert.Equal(0, StorageSize.DirSize(Path.Combine(Path.GetTempPath(), "facevault-missing-" + Guid.NewGuid())));

    [Fact] public void DirSize_SumsFilesRecursively()
    {
        var root = Path.Combine(Path.GetTempPath(), "facevault-size-" + Guid.NewGuid());
        var nested = Path.Combine(root, "nested");
        Directory.CreateDirectory(nested);
        try
        {
            File.WriteAllBytes(Path.Combine(root, "a.bin"), new byte[100]);
            File.WriteAllBytes(Path.Combine(nested, "b.bin"), new byte[50]);
            Assert.Equal(150, StorageSize.DirSize(root));
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}

public class TileSizeScaleTests
{
    [Theory]
    [InlineData(TileSize.Small, 0.78)]
    [InlineData(TileSize.Medium, 1.0)]
    [InlineData(TileSize.Large, 1.3)]
    [InlineData(TileSize.XLarge, 1.65)]
    public void Multiplier_IsStrictlyIncreasingBySize(TileSize size, double expected) =>
        Assert.Equal(expected, TileSizeScale.Multiplier(size));

    [Fact] public void Labels_HasOneEntryPerTileSize() =>
        Assert.Equal(Enum.GetValues<TileSize>().Length, TileSizeScale.Labels.Length);

    [Fact] public void Multiplier_IsMonotonicAcrossAllSizes()
    {
        var ordered = Enum.GetValues<TileSize>().Select(TileSizeScale.Multiplier).ToList();
        Assert.Equal(ordered.OrderBy(m => m), ordered);
    }
}

public class AdaptiveGridTests
{
    [Theory]
    [InlineData(1000, 8, 150, 2, 8, 6)]   // (1000+8)/(150+8) = 6.37 -> 6
    [InlineData(300, 8, 150, 2, 8, 2)]    // narrow phone: clamps up to MinSpan
    [InlineData(5000, 8, 150, 2, 8, 8)]   // very wide: clamps down to MaxSpan
    public void ComputeSpan_FitsColumnsAndClamps(double width, double gap, double minItemWidth, int minSpan, int maxSpan, int expected) =>
        Assert.Equal(expected, AdaptiveGrid.ComputeSpan(width, gap, minItemWidth, minSpan, maxSpan));

    [Fact] public void ComputeSpan_LargerSizeMultiplier_GivesFewerOrEqualColumns()
    {
        const double width = 1000, gap = 8, minItemWidth = 150;
        var small = AdaptiveGrid.ComputeSpan(width, gap, minItemWidth, 2, 12, TileSizeScale.Multiplier(TileSize.Small));
        var medium = AdaptiveGrid.ComputeSpan(width, gap, minItemWidth, 2, 12, TileSizeScale.Multiplier(TileSize.Medium));
        var large = AdaptiveGrid.ComputeSpan(width, gap, minItemWidth, 2, 12, TileSizeScale.Multiplier(TileSize.Large));
        var xlarge = AdaptiveGrid.ComputeSpan(width, gap, minItemWidth, 2, 12, TileSizeScale.Multiplier(TileSize.XLarge));
        Assert.True(small >= medium);
        Assert.True(medium >= large);
        Assert.True(large >= xlarge);
    }

    [Fact] public void ComputeSpan_NeverBelowOne_EvenWithTinyWidth() =>
        Assert.True(AdaptiveGrid.ComputeSpan(0, 8, 150, 0, 8) >= 1);
}

public class ResponsiveLayoutTests
{
    [Theory]
    [InlineData(699, 700, false)]
    [InlineData(700, 700, true)]
    [InlineData(1200, 700, true)]
    public void IsWide_ComparesAgainstBreakpoint(double width, double breakpoint, bool expected) =>
        Assert.Equal(expected, ResponsiveLayout.IsWide(width, breakpoint));
}

public class PhotoDateTreeTests
{
    [Fact] public void Build_GroupsByYearMonthDay_NewestFirst_SkippingEmptyPeriods()
    {
        var dates = new[]
        {
            new DateTime(2026, 3, 1), new DateTime(2026, 3, 1), new DateTime(2026, 3, 2),
            new DateTime(2026, 1, 15),
            new DateTime(2025, 12, 31),
        };
        var years = PhotoDateTree.Build(dates);
        Assert.Equal([2026, 2025], years.Select(y => y.Year));
        Assert.Equal(4, years[0].Count);

        var marchThenJan = years[0].Months;
        Assert.Equal([3, 1], marchThenJan.Select(m => m.Month));
        Assert.Equal(3, marchThenJan[0].Count);

        var marchDays = marchThenJan[0].Days;
        Assert.Equal([new DateTime(2026, 3, 2), new DateTime(2026, 3, 1)], marchDays.Select(d => d.Date));
        Assert.Equal(2, marchDays[1].Count);     // two photos on March 1st

        Assert.Single(years[1].Months);
        Assert.Single(years[1].Months[0].Days);
    }

    [Fact] public void Build_EmptyInput_ReturnsNoYears() => Assert.Empty(PhotoDateTree.Build([]));

    [Fact] public void BuildContinuous_DayGranularity_GroupsConsecutivePhotosBySameDay()
    {
        var photos = new[]
        {
            ("p1", new DateTime(2026, 3, 2, 9, 0, 0)),
            ("p2", new DateTime(2026, 3, 1, 20, 0, 0)),
            ("p3", new DateTime(2026, 3, 1, 8, 0, 0)),
            ("p4", new DateTime(2026, 1, 15, 0, 0, 0)),
        };
        var groups = PhotoDateTree.BuildContinuous(photos, DateGranularity.Day);
        Assert.Equal(3, groups.Count);
        Assert.Equal("March 2, 2026", groups[0].Header); Assert.Equal(["p1"], groups[0].PhotoIds);
        Assert.Equal("March 1, 2026", groups[1].Header); Assert.Equal(["p2", "p3"], groups[1].PhotoIds);
        Assert.Equal("January 15, 2026", groups[2].Header); Assert.Equal(["p4"], groups[2].PhotoIds);
    }

    [Fact] public void BuildContinuous_MonthGranularity_MergesWholeMonthIntoOneGroup()
    {
        var photos = new[]
        {
            ("p1", new DateTime(2026, 3, 2)),
            ("p2", new DateTime(2026, 3, 1)),
            ("p3", new DateTime(2026, 1, 15)),
        };
        var groups = PhotoDateTree.BuildContinuous(photos, DateGranularity.Month);
        Assert.Equal(2, groups.Count);
        Assert.Equal("March 2026", groups[0].Header); Assert.Equal(["p1", "p2"], groups[0].PhotoIds);
        Assert.Equal("January 2026", groups[1].Header); Assert.Equal(["p3"], groups[1].PhotoIds);
    }

    [Fact] public void BuildContinuous_NonConsecutiveSameDay_StaysSeparateGroups()
    {
        // Out-of-order input (not newest-first) must NOT merge with an earlier, non-adjacent group sharing the same key.
        var photos = new[]
        {
            ("p1", new DateTime(2026, 3, 1)),
            ("p2", new DateTime(2026, 3, 2)),
            ("p3", new DateTime(2026, 3, 1)),
        };
        var groups = PhotoDateTree.BuildContinuous(photos, DateGranularity.Day);
        Assert.Equal(3, groups.Count);
    }

    [Fact] public void BuildContinuous_EmptyInput_ReturnsNoGroups() => Assert.Empty(PhotoDateTree.BuildContinuous([], DateGranularity.Day));
}

public class PhotoDateRepositoryTests
{
    [Fact] public async Task GetFaceDatesAsync_OnlyReturnsPhotosWithFaces_AndGetPhotosByDay_FiltersToThatDay()
    {
        using var h = new Harness([]);
        var withFaces = new PhotoEntity { Id = "p1", DateCreated = new DateTime(2026, 3, 1, 9, 0, 0), FaceCount = 2 };
        var sameDayLater = new PhotoEntity { Id = "p2", DateCreated = new DateTime(2026, 3, 1, 18, 0, 0), FaceCount = 1 };
        var otherDay = new PhotoEntity { Id = "p3", DateCreated = new DateTime(2026, 3, 2), FaceCount = 1 };
        var noFaces = new PhotoEntity { Id = "p4", DateCreated = new DateTime(2026, 3, 1), FaceCount = 0 };
        await h.Photos.UpsertManyAsync([withFaces, sameDayLater, otherDay, noFaces]);

        var dates = await h.Photos.GetFaceDatesAsync();
        Assert.Equal(3, dates.Count);     // p4 excluded (no faces)

        var day = await h.Photos.GetPhotosByDayAsync(new DateTime(2026, 3, 1), limit: 50, offset: 0);
        Assert.Equal(["p2", "p1"], day.Select(p => p.Id));     // newest first, p3/p4 excluded
    }
}

public class PhotoTagFilterTests
{
    static async Task<Harness> SetupAsync()
    {
        var h = new Harness([]);
        // p1: fully tagged (its one face confirmed). p2: needs tagging (one confirmed, one not). p3: no faces at all.
        var tagged = new PhotoEntity { Id = "p1", DateCreated = DateTime.UtcNow, FaceCount = 1 };
        var needsTagging = new PhotoEntity { Id = "p2", DateCreated = DateTime.UtcNow, FaceCount = 2 };
        var noFaces = new PhotoEntity { Id = "p3", DateCreated = DateTime.UtcNow, FaceCount = 0 };
        await h.Photos.UpsertManyAsync([tagged, needsTagging, noFaces]);

        var f1 = new FaceEntity { Id = Guid.NewGuid(), PhotoId = "p1", Width = .2f, Height = .2f, QualityScore = 1, CreatedAt = DateTime.UtcNow };
        var f2 = new FaceEntity { Id = Guid.NewGuid(), PhotoId = "p2", Width = .2f, Height = .2f, QualityScore = 1, CreatedAt = DateTime.UtcNow };
        var f3 = new FaceEntity { Id = Guid.NewGuid(), PhotoId = "p2", Width = .2f, Height = .2f, QualityScore = 1, CreatedAt = DateTime.UtcNow };
        await h.Faces.AddAsync([f1, f2, f3]);

        var pid = Guid.NewGuid();
        await h.Persons.UpsertAsync(new PersonEntity { Id = pid, DisplayName = "Ann", IsNamed = true, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
        await h.Persons.SaveLinksAsync([
            new PersonFaceEntity { Key = PersonFaceEntity.MakeKey(pid, f1.Id), PersonId = pid, FaceId = f1.Id, IsConfirmed = true, State = (int)FaceAssignmentState.UserConfirmed },
            new PersonFaceEntity { Key = PersonFaceEntity.MakeKey(pid, f2.Id), PersonId = pid, FaceId = f2.Id, IsConfirmed = true, State = (int)FaceAssignmentState.UserConfirmed }
            // f3 (in p2) is left unlinked: p2 still "needs tagging"
        ]);
        return h;
    }

    [Fact] public async Task All_ReturnsEveryPhotoWithAtLeastOneFace()
    {
        using var h = await SetupAsync();
        var list = await h.Photos.GetPhotosWithFacesAsync(50, 0, PhotoTagFilter.All);
        Assert.Equal(["p1", "p2"], list.Select(p => p.Id).OrderBy(x => x));
    }

    [Fact] public async Task NeedsTagging_OnlyPhotosWithAnUnconfirmedFace()
    {
        using var h = await SetupAsync();
        var list = await h.Photos.GetPhotosWithFacesAsync(50, 0, PhotoTagFilter.NeedsTagging);
        Assert.Equal(["p2"], list.Select(p => p.Id));
    }

    [Fact] public async Task Tagged_OnlyPhotosWhereEveryFaceIsConfirmed()
    {
        using var h = await SetupAsync();
        var list = await h.Photos.GetPhotosWithFacesAsync(50, 0, PhotoTagFilter.Tagged);
        Assert.Equal(["p1"], list.Select(p => p.Id));
    }
}

public class DashboardTests
{
    static async Task<(Harness h, List<PersonSummary> people)> Setup()
    {
        var h = new Harness(["p1_alice", "p2_alice", "p3_alice", "p4_bob", "p5_bob", "p6_carol"]);
        await h.RunScanAsync();
        return (h, await h.Persons.GetSummariesAsync());
    }

    [Fact] public async Task Snapshot_CountsPhotosPeopleFacesAndNamed()
    {
        var (h, people) = await Setup(); using var _ = h;
        var alice = people.First(p => p.FaceCount == 3);
        await h.People.RenameAsync(alice.Id, "Alice");
        var snap = await new DashboardService(h.Photos, h.Faces, h.Persons).GetAsync();

        Assert.Equal(6, snap.PhotosWithFaces);
        Assert.Equal(people.Count, snap.People);
        Assert.Equal(1, snap.NamedPeople);
        Assert.Equal(people.Count - 1, snap.UnnamedPeople);
        Assert.Equal(await h.Faces.CountAsync(), snap.Faces);
        Assert.Equal(1.0 / people.Count, snap.NamedShare, 3);
        Assert.Equal(6, snap.RecentPhotoIds.Count);
        Assert.Equal("Alice", snap.TopPeople.First().Title);          // most photographed first
        Assert.True(snap.TopPeople.Count <= DashboardService.TopPeopleCount);
    }

    [Fact] public async Task Favorite_ShowsOnHome_SortsFirstOnPeople_AndCanBeRemoved()
    {
        var (h, people) = await Setup(); using var _ = h;
        var bob = people.First(p => p.FaceCount == 2);
        await h.People.SetFavoriteAsync(bob.Id, true);

        var snap = await new DashboardService(h.Photos, h.Faces, h.Persons).GetAsync();
        Assert.Equal(bob.Id, Assert.Single(snap.Favorites).Id);
        Assert.Equal(bob.Id, (await h.Persons.GetSummariesAsync()).First().Id);   // first on People even though alice has more photos

        await h.People.SetFavoriteAsync(bob.Id, false);
        Assert.Empty((await new DashboardService(h.Photos, h.Faces, h.Persons).GetAsync()).Favorites);
    }

    [Fact] public async Task Favorite_RaisesPeopleChanged_OnlyWhenItChanges()
    {
        var (h, people) = await Setup(); using var _ = h;
        var n = 0; h.People.PeopleChanged += () => n++;
        await h.People.SetFavoriteAsync(people[0].Id, true);
        await h.People.SetFavoriteAsync(people[0].Id, true);   // no change
        Assert.Equal(1, n);
    }

    [Fact] public async Task Favorite_SurvivesRemoveAndRestore_AndIgnoredPeopleLeaveHome()
    {
        var (h, people) = await Setup(); using var _ = h;
        var bob = people.First(p => p.FaceCount == 2);
        await h.People.SetFavoriteAsync(bob.Id, true);
        await h.People.DeletePersonAsync(bob.Id);
        Assert.Empty((await new DashboardService(h.Photos, h.Faces, h.Persons).GetAsync()).Favorites);
        await h.People.RestorePersonAsync(bob.Id);
        Assert.Single((await new DashboardService(h.Photos, h.Faces, h.Persons).GetAsync()).Favorites);
        await h.People.SetIgnoredAsync([bob.Id], true);
        Assert.Empty((await new DashboardService(h.Photos, h.Faces, h.Persons).GetAsync()).Favorites);
    }

    [Fact] public async Task EmptyLibrary_GivesAnEmptySnapshotWithoutErrors()
    {
        using var h = new Harness([]);
        var snap = await new DashboardService(h.Photos, h.Faces, h.Persons).GetAsync();
        Assert.Equal(0, snap.People); Assert.Equal(0.0, snap.NamedShare);
        Assert.Empty(snap.Favorites); Assert.Empty(snap.TopPeople); Assert.Empty(snap.RecentPhotoIds);
    }

    [Fact] public async Task GetAsync_StopsWhenCancelled()
    {
        var (h, _) = await Setup(); using var _h = h;
        var cts = new CancellationTokenSource(); cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new DashboardService(h.Photos, h.Faces, h.Persons).GetAsync(cts.Token));
    }
}

public class SchemaUpgradeTests
{
    [Fact] public async Task V4Database_UpgradesToV5_KeepingPeopleAndDefaultingFavoriteOff()
    {
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"fv-{Guid.NewGuid():N}.db");
        try
        {
            using (var h = new Harness(["p1_a", "p2_a"]))
            {
                await h.RunScanAsync();
                // pretend this database was written by the previous version
                var c = await h.Db.GetAsync();
                await c.ExecuteAsync("UPDATE Settings SET Value = '4' WHERE Key = ?", SettingKeys.SchemaVersion);
                await c.ExecuteScalarAsync<int>("PRAGMA wal_checkpoint(TRUNCATE)");
                File.Copy(h.Path, path, true);
            }
            var db = new FaceDatabase(path);
            var people = await new PersonRepository(db).GetSummariesAsync();
            Assert.NotEmpty(people);
            Assert.All(people, p => Assert.False(p.IsFavorite));
            var v = await new SettingsRepository(db).GetAsync(SettingKeys.SchemaVersion);
            Assert.Equal(FaceDatabase.CurrentSchemaVersion.ToString(), v);
        }
        finally { foreach (var f in Directory.GetFiles(System.IO.Path.GetTempPath(), System.IO.Path.GetFileName(path) + "*")) try { File.Delete(f); } catch { } }
    }
}
