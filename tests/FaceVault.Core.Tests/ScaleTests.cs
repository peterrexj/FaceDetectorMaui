using System.Diagnostics;
using FaceVault.Core.Data.Entities;
using FaceVault.Core.Data.Repositories;
using FaceVault.Core.Models;
using FaceVault.Core.Services;
using Xunit.Abstractions;

namespace FaceVault.Core.Tests;

/// <summary>
/// Library-sized timings with REAL embedding width (512): a family album (few people, nearly every photo has the same faces).
/// Prints how long each page's queries take; asserts only generous ceilings so a regression is caught, not machine speed.
/// </summary>
public class ScaleTests(ITestOutputHelper output)
{
    const int Photos = 5000, Dim = 512, Family = 5;

    static float[] Vec(Random r, float[] centre, float noise)
    {
        var v = new float[Dim];
        for (var i = 0; i < Dim; i++) v[i] = centre[i] + (float)(r.NextDouble() - .5) * noise;
        VectorMath.Normalize(v); return v;
    }

    [Fact]
    public async Task FamilyLibrary_PagesStayFast()
    {
        var h = new Harness(["x"]);
        var rnd = new Random(7);
        var centres = Enumerable.Range(0, Family).Select(_ => Vec(rnd, new float[Dim].Select(_ => (float)rnd.NextDouble() - .5f).ToArray(), 0)).ToArray();
        var people = new List<Guid>();
        for (var i = 0; i < Family; i++)
        {
            var id = Guid.NewGuid(); people.Add(id);
            await h.Persons.UpsertAsync(new PersonEntity { Id = id, DisplayName = $"P{i}", IsNamed = true, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
        }
        var c = await h.Db.GetAsync();
        var faces = new List<FaceEntity>(); var links = new List<PersonFaceEntity>(); var photos = new List<PhotoEntity>();
        for (var p = 0; p < Photos; p++)
        {
            var pid = $"photo-{p}";
            photos.Add(new PhotoEntity { Id = pid, FaceCount = 4, DateCreated = DateTime.UtcNow.AddMinutes(-p), DateModified = DateTime.UtcNow, ScanStatus = 2 });
            for (var k = 0; k < 4; k++)
            {
                var who = (p + k) % Family;
                var f = new FaceEntity { Id = Guid.NewGuid(), PhotoId = pid, X = k * .2f, Y = .3f, Width = .1f, Height = .1f, QualityScore = 1, CreatedAt = DateTime.UtcNow,
                    Embedding = VectorMath.ToBytes(Vec(rnd, centres[who], .5f)), EmbeddingModelVersion = h.Embedder.ModelVersion };
                faces.Add(f);
                // 60% already linked (a third of those confirmed), the rest left for the scan to find
                var roll = rnd.NextDouble();
                if (roll < .6)
                    links.Add(new PersonFaceEntity { Key = PersonFaceEntity.MakeKey(people[who], f.Id), PersonId = people[who], FaceId = f.Id,
                        IsConfirmed = roll < .2, Confidence = .7f, State = (int)(roll < .2 ? FaceAssignmentState.UserConfirmed : FaceAssignmentState.AutomaticMatch) });
            }
        }
        await c.RunInTransactionAsync(t => { foreach (var x in photos) t.Insert(x); foreach (var x in faces) t.Insert(x); foreach (var x in links) t.Insert(x); });
        output.WriteLine($"library: {Photos} photos, {faces.Count} faces, {links.Count} linked, {Family} people");

        long T(string name, Func<Task> a) { var sw = Stopwatch.StartNew(); a().GetAwaiter().GetResult(); output.WriteLine($"{name,-34} {sw.ElapsedMilliseconds,6} ms"); return sw.ElapsedMilliseconds; }
        var deep = new DeepMatchService(h.Persons, h.Faces, h.Embedder, h.Options);
        var quick = new QuickConfirmService(h.Persons, h.Faces);
        var merges = new MergeSuggestionService(h.Persons, h.Faces, h.Settings, h.Embedder, h.Options);
        var someFace = faces.First(f => links.All(l => l.FaceId != f.Id));
        var linkedFace = links.First(l => !l.IsConfirmed);

        var worst = 0L;
        worst = Math.Max(worst, T("Photos page: resolution + page", async () => { await h.Photos.GetResolutionAsync(); await h.Photos.GetPhotosWithFacesAsync(120, 0); }));
        worst = Math.Max(worst, T("People page: summaries", () => h.Persons.GetSummariesAsync()));
        worst = Math.Max(worst, T("Person page: photos + faces", async () => { await h.Photos.GetPhotosForPersonAsync(people[0]); await h.Faces.GetForPersonAsync(people[0]); }));
        worst = Math.Max(worst, T("Quick confirm: pending", () => quick.GetPendingAsync()));
        worst = Math.Max(worst, T("Quick confirm: count (Scan page)", () => quick.CountAsync()));
        worst = Math.Max(worst, T("Deep match: who is this", () => deep.WhoIsThisAsync(someFace.Id)));
        worst = Math.Max(worst, T("Deep match: from your list", () => deep.GetListFacesAsync(linkedFace.FaceId, linkedFace.PersonId)));
        worst = Math.Max(worst, T("Deep match: scan unmarked", () => deep.ScanUnmarkedAsync(someFace.Id, people[0])));
        worst = Math.Max(worst, T("Banner: count more", () => deep.CountMoreAsync(someFace.Id, people[0])));
        worst = Math.Max(worst, T("Merge suggestions", () => merges.FindAsync()));
        worst = Math.Max(worst, T("Photos page: only needing tags", async () => { var l = await h.Photos.GetPhotosWithFacesAsync(90, 0, PhotoTagFilter.NeedsTagging); Assert.NotEmpty(l); }));
        output.WriteLine("-- again (face data cached) --");
        T("Deep match: who is this", () => deep.WhoIsThisAsync(someFace.Id));
        T("Deep match: from your list", () => deep.GetListFacesAsync(linkedFace.FaceId, linkedFace.PersonId));
        T("Deep match: scan unmarked", () => deep.ScanUnmarkedAsync(someFace.Id, people[0]));
        T("Banner: count more", () => deep.CountMoreAsync(someFace.Id, people[0]));
        Assert.True(worst < 15000, $"slowest operation took {worst} ms");
    }
}
