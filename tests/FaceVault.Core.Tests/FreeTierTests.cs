using FaceVault.Core.Models;
using FaceVault.Core.Services;
using Xunit;

namespace FaceVault.Core.Tests;

public class FreeTierTests
{
    static string[] Photos() => ["p1_alice", "p2_alice", "p3_alice_bob", "p4_bob", "p5_bob", "p6_alice_bob", "p7_carol", "p8_carol", "p9_dave"];

    [Fact] public async Task Scan_StopsAtPhotoLimit_AndSaysSo()
    {
        using var h = new Harness(Photos(), free: true, new FreeLimits { MaxScannedPhotos = 4 });
        await h.RunScanAsync();
        Assert.Equal(4, await h.Photos.CountAsync(PhotoScanStatus.Scanned));
        Assert.True(h.Scanner.Progress.LimitReached);
        h.Premium.IsPremium = true;
        await h.RunScanAsync();
        Assert.Equal(9, await h.Photos.CountAsync(PhotoScanStatus.Scanned));
        Assert.False(h.Scanner.Progress.LimitReached);
    }

    [Fact] public async Task Premium_HasNoLimits()
    {
        using var h = new Harness(Photos());
        await h.RunScanAsync();
        Assert.Null(await new FreeTierService(new TogglePremium(), h.Persons, h.Photos, h.Db).UnlockedPeopleAsync());
    }

    [Fact] public async Task OnlyTheTwoMostPhotographedPeopleAreUnlocked()
    {
        using var h = new Harness(Photos(), free: true, new FreeLimits { MaxScannedPhotos = 100 });
        await h.RunScanAsync();
        var sums = (await h.Persons.GetSummariesAsync()).OrderByDescending(s => s.PhotoCount).ToList();
        var unlocked = (await h.Gate!.UnlockedPeopleAsync())!;
        Assert.Equal(2, unlocked.Count);
        Assert.All(sums.Take(2), s => Assert.Contains(s.Id, unlocked));
        Assert.True(await h.Gate.LockedPeopleCountAsync() >= 1);
    }

    [Fact] public async Task LockedPerson_CannotBeRenamedOrMerged_ButUnlockedCan()
    {
        using var h = new Harness(Photos(), free: true);
        await h.RunScanAsync();
        var sums = (await h.Persons.GetSummariesAsync()).OrderByDescending(s => s.PhotoCount).ToList();
        var top = sums[0]; var locked = sums[^1];
        await h.People.RenameAsync(top.Id, "Alice");
        await Assert.ThrowsAsync<PremiumRequiredException>(() => h.People.RenameAsync(locked.Id, "Nope"));
        await Assert.ThrowsAsync<PremiumRequiredException>(() => h.People.MergeAsync(top.Id, [locked.Id]));
        h.Premium.IsPremium = true;
        await h.People.RenameAsync(locked.Id, "Now allowed");
    }
}

public class FreeTierRuleTests
{
    [Fact] public async Task FreeUser_CannotHidePeopleToShiftTheTopTwo()
    {
        using var h = new Harness(["p1_alice", "p2_alice", "p3_alice_bob", "p4_bob", "p5_bob", "p6_alice_bob", "p7_carol", "p8_carol", "p9_dave"], free: true);
        await h.RunScanAsync();
        var top = (await h.Gate!.UnlockedPeopleAsync())!.First();
        await Assert.ThrowsAsync<PremiumRequiredException>(() => h.People.SetIgnoredAsync([top], true));
        await Assert.ThrowsAsync<PremiumRequiredException>(() => h.People.DeletePersonAsync(top));
        await h.People.SetIgnoredAsync([top], false);   // putting someone back is always fine
    }

    [Fact] public async Task FreeUser_NamingAThirdPerson_NeedsFullVersion()
    {
        using var h = new Harness(["p1_alice", "p2_alice", "p3_alice_bob", "p4_bob", "p5_bob", "p6_alice_bob", "p7_carol", "p8_carol", "p9_dave"], free: true);
        await h.RunScanAsync();
        var unassigned = (await h.Faces.GetUnassignedAsync(5)).First();
        await Assert.ThrowsAsync<PremiumRequiredException>(() => new TaggingService(h.Photos, h.Faces, h.Persons,
            new FaceProcessingService(new FakeDetector(), new FakePreprocessor(), h.Embedder, h.Options), h.People, h.Thumbs, h.Embedder, h.Gate)
            .TagFaceAsync(unassigned.Id, "Zed"));
    }
}

public class FreeViewCapTests
{
    static string[] Photos() => ["p1_alice", "p2_alice", "p3_alice_bob", "p4_bob", "p5_bob", "p6_alice_bob", "p7_carol", "p8_carol", "p9_dave"];

    [Fact] public async Task FreeView_ShowsOnlyTheCappedPhotos_EvenIfMoreWereScannedBefore()
    {
        using var h = new Harness(Photos());                         // scanned while premium (or before the free tier existed)
        await h.RunScanAsync();
        Assert.Equal(9, await h.Photos.CountWithFacesAsync());
        var free = new FreeTierService(new TogglePremium { IsPremium = false }, h.Persons, h.Photos, h.Db, new FreeLimits { MaxScannedPhotos = 4 });
        Assert.Equal(4, await h.Photos.CountWithFacesAsync());
        Assert.Equal(4, (await h.Photos.GetPhotosWithFacesAsync(100, 0)).Count);
        Assert.True(await h.Faces.CountAsync() < 9 * 2);
        Assert.All(await h.Persons.GetSummariesAsync(), s => Assert.True(s.PhotoCount <= 4));
        h.Db.PhotoCap = null;                                        // what unlocking does
        Assert.Equal(9, await h.Photos.CountWithFacesAsync());
        GC.KeepAlive(free);
    }
}
