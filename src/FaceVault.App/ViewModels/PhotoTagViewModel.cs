using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FaceVault.App.Controls;
using FaceVault.App.Services;
using FaceVault.Core.Data.Repositories;
using FaceVault.Core.Interfaces;
using FaceVault.Core.Models;
using FaceVault.Core.Services;

namespace FaceVault.App.ViewModels;

public sealed partial class FaceItem : ObservableObject
{
    public required Guid FaceId { get; init; }
    public required NormalizedRect Bounds { get; init; }
    public ImageSource? Thumbnail { get; init; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Title), nameof(Subtitle), nameof(IsTagged))] private string? name;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Subtitle), nameof(Badge))] private bool confirmed;
    [ObservableProperty] private bool isSelected;
    public int Index { get; init; }
    public bool IsLocked { get; init; }
    public string Title => Name ?? $"Face {Index}";
    public string Subtitle => IsLocked ? "Unlock FaceVault to open this person" : Name == null ? "Tap to name this face" : Confirmed ? "Tagged by you" : "Suggested match — tap to confirm";
    public bool IsTagged => Name != null;
    /// <summary>Shown on the thumbnail badge: the face number, or a tick once the user confirmed it.</summary>
    public string Badge => Confirmed ? "✓" : Index.ToString();
}

/// <summary>A person you've already named, offered as a one-tap choice when tagging.</summary>
public sealed record KnownPerson(string Name, ImageSource? Thumbnail, int Photos);

public sealed partial class PhotoTagViewModel(
    TaggingService tagging, PhotoRepository photos, PersonRepository persons, IPhotoLibrary library,
    IPhotoThumbnailStore thumbs, ScanCoordinator scanner, DeepMatchService deep, FreeTierService gate) : ObservableObject
{
    public ObservableCollection<FaceItem> Faces { get; } = [];
    public ObservableCollection<string> KnownNames { get; } = [];
    /// <summary>One-tap names for the selected face: people you've named before, minus anyone already confirmed on another face in this photo.</summary>
    public ObservableCollection<KnownPerson> Suggestions { get; } = [];
    private List<KnownPerson> _known = [];

    [ObservableProperty] private ImageSource? photoSource;
    [ObservableProperty] private double aspect = 1;
    [ObservableProperty] private bool isBusy = true;
    [ObservableProperty] private string? status;
    [ObservableProperty] private FaceItem? selected;
    [ObservableProperty] private string nameText = "";
    [ObservableProperty] private bool hasFaces;
    [ObservableProperty] private bool modelMissing;
    [ObservableProperty] private bool canFindMore;
    [ObservableProperty] private string progressText = "";
    [ObservableProperty] private string promptText = "";
    [ObservableProperty] private string saveText = "Save name";
    [ObservableProperty] private bool allDone;
    [ObservableProperty] private bool hasKnownNames;
    /// <summary>The name box + picks. Hidden once every face is resolved, until the user taps a face to change it.</summary>
    [ObservableProperty] private bool showEditor;
    [ObservableProperty] private bool showDone;
    private bool _editRequested;
    /// <summary>Face tagging (boxes, strip, name editor). Off when you only want to look at a photo; the switch turns it on.</summary>
    [ObservableProperty] private bool tagMode = true;
    [ObservableProperty] private bool showTagging = true;
    partial void OnTagModeChanged(bool value) { UpdateDerived(); Push(); }
    /// <summary>Hide faces that already have a name, so only the ones still to do remain (the selected face always stays).</summary>
    [ObservableProperty] private bool hideTagged;
    partial void OnHideTaggedChanged(bool value) { UpdateDerived(); Push(); }
    public ObservableCollection<FaceItem> StripFaces { get; } = [];
    private bool Visible(FaceItem f) => !HideTagged || !f.Confirmed || f == Selected;
    private void RefreshStrip()
    {
        var want = Faces.Where(Visible).ToList();
        if (want.SequenceEqual(StripFaces)) return;
        StripFaces.Clear(); foreach (var f in want) StripFaces.Add(f);
    }
    /// <summary>"N more faces look like X · Review" shown after a name is given.</summary>
    [ObservableProperty] private bool hasMoreLike;
    [ObservableProperty] private string moreLikeText = "";
    private (Guid FaceId, Guid PersonId)? _more;
    private int _moreVersion;
    public string? PhotoId { get; private set; }
    /// <summary>Select this face when the photo opens, instead of the first one needing a name.</summary>
    public Guid? FocusFaceId { get; set; }

    /// <summary>Faces the user still has to name or confirm (unnamed, or only auto-suggested).</summary>
    private bool NeedsAttention(FaceItem f) => !f.Confirmed;

    private FaceItem? NextNeedingAttention(FaceItem? after)
    {
        if (Faces.Count == 0) return null;
        var start = after == null ? -1 : Faces.IndexOf(after);
        for (var step = 1; step <= Faces.Count; step++)
        {
            var f = Faces[(start + step) % Faces.Count];
            if (f != after && NeedsAttention(f)) return f;
        }
        return null;
    }

    private void UpdateDerived()
    {
        var done = Faces.Count(f => f.Confirmed);
        AllDone = Faces.Count > 0 && done == Faces.Count;
        ProgressText = Faces.Count switch
        {
            0 => "",
            1 => done == 1 ? "Named ✓" : "1 face · tap to name",
            _ when done == Faces.Count => $"All {Faces.Count} named ✓",
            _ => $"{done} of {Faces.Count} named"
        };
        var s = Selected;
        PromptText = s == null ? "" :
            s.Name != null && !s.Confirmed ? $"Is this {s.Name}? Confirm or type another name." :
            s.Confirmed ? $"{s.Title} — edit the name or clear it." :
            $"Who is face {s.Index}?";
        var othersLeft = Faces.Any(f => f != s && NeedsAttention(f));
        SaveText = s != null && s.Name != null && !s.Confirmed && NameText == s.Name ? (othersLeft ? "Yes, confirm & next" : "Yes, confirm")
                 : othersLeft ? "Save & next" : "Save name";

        // Offer the people you've already named: all of them while the box is empty, narrowing as you type.
        // Skips anyone already confirmed on another face in this photo (a person appears once) and an exact match of the typed text.
        var takenHere = Faces.Where(f => f != s && f.Confirmed && f.Name != null).Select(f => f.Name!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var q = (NameText ?? "").Trim();
        var wanted = _known
            .Where(n => !takenHere.Contains(n.Name) && !n.Name.Equals(q, StringComparison.OrdinalIgnoreCase)
                        && (q.Length == 0 || n.Name.Contains(q, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(n => q.Length > 0 && n.Name.StartsWith(q, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(n => n.Photos).ThenBy(n => n.Name).Take(30).ToList();
        if (!wanted.SequenceEqual(Suggestions)) { Suggestions.Clear(); foreach (var n in wanted) Suggestions.Add(n); }
        HasKnownNames = Suggestions.Count > 0;
        ShowEditor = TagMode && Selected != null && (!AllDone || _editRequested);
        ShowDone = TagMode && AllDone && !ShowEditor;
        ShowTagging = TagMode && HasFaces;
        RefreshStrip();
    }

    partial void OnNameTextChanged(string value) => UpdateDerived();

    public event Action<IReadOnlyList<OverlayFace>, double, Guid?>? OverlayChanged;

    /// <summary>Detect again at full detail (overlapping tiles) and add any faces that were missed. Names already given are kept.</summary>
    [RelayCommand]
    private async Task LookCloserAsync()
    {
        if (PhotoId == null || IsBusy) return;
        var before = Faces.Count;
        await LoadAsync(PhotoId, force: true);
        var found = Faces.Count - before;
        Status = found > 0 ? $"Found {found} more face{(found == 1 ? "" : "s")}." : "No more faces found.";
    }

    public async Task LoadAsync(string photoId, bool force = false)
    {
        PhotoId = photoId; IsBusy = true; Status = force ? "Looking closer…" : "Looking for faces…";
        try
        {
            var image = await library.OpenPhotoAsync(photoId, 2800);   // larger than scans use: small faces in group shots need the pixels
            if (image == null) { Status = "This photo is no longer available."; return; }
            PhotoSource = ImageSource.FromStream(() => new MemoryStream(image.Jpeg));
            Aspect = image.Height == 0 ? 1 : (double)image.Width / image.Height;

            var entity = await photos.GetAsync(photoId);
            var dev = new DevicePhoto
            {
                Id = photoId, FileName = entity?.FileName, Width = image.Width, Height = image.Height,
                DateCreated = entity?.DateCreated ?? DateTime.UtcNow, DateModified = entity?.DateModified ?? DateTime.UtcNow
            };
            var analyzed = await tagging.AnalyzeAsync(dev, image, force);

            // Cache a small grid thumbnail for the Photos tab.
            var thumbPath = FileThumbnailStore.PhotoThumbPath(photoId);
            if (!File.Exists(thumbPath)) { try { var t = await library.OpenPhotoAsync(photoId, 360); if (t != null) await File.WriteAllBytesAsync(thumbPath, t.Jpeg); } catch { } }

            ModelMissing = !analyzed.Faces.Any(f => f.Face.Embedding != null) && analyzed.Faces.Count > 0;
            await ShowAsync(analyzed.Faces);
            Status = Faces.Count == 0 ? "No faces found in this photo." : null;
            await RefreshNamesAsync();
        }
        catch (Exception ex) { Status = "Couldn't analyse this photo. " + ex.Message; }
        finally { IsBusy = false; }
    }

    private async Task ShowAsync(IReadOnlyList<TaggedFaceView> views)
    {
        Faces.Clear();
        var i = 0;
        var unlocked = await gate.UnlockedPeopleAsync();
        foreach (var v in views)
        {
            i++;
            // Free version: a face that belongs to a locked person is shown blurred and unnamed.
            var locked = unlocked != null && v.PersonId is { } pid && !unlocked.Contains(pid);
            var tp = thumbs.GetFaceThumbnailPath(v.Face.Id);
            if (locked) tp = FaceBlur.Get(tp);
            Faces.Add(new FaceItem
            {
                FaceId = v.Face.Id, Index = i, Bounds = new NormalizedRect(v.Face.X, v.Face.Y, v.Face.Width, v.Face.Height),
                Thumbnail = tp == null ? null : ImageSource.FromFile(tp), Name = locked ? "🔒 Locked" : v.PersonName, Confirmed = v.IsConfirmed, IsLocked = locked
            });
        }
        HasFaces = Faces.Count > 0;
        var focus = FocusFaceId is { } fid ? Faces.FirstOrDefault(f => f.FaceId == fid) : null;
        FocusFaceId = null;
        if (focus != null) { _editRequested = true; SelectCore(focus); }
        else if (Selected != null) Selected = Faces.FirstOrDefault(f => f.FaceId == Selected.FaceId);
        else if (Faces.Count > 0) SelectCore(Faces.FirstOrDefault(NeedsAttention) ?? Faces[0]);   // start on the first face that needs a name
        UpdateDerived();
        Push();
        await Task.CompletedTask;
    }

    private async Task RefreshNamesAsync()
    {
        KnownNames.Clear();
        var named = (await persons.GetSummariesAsync()).Where(p => p.IsNamed && p.DisplayName != null && p.FaceCount > 0).ToList();
        foreach (var p in named.OrderBy(p => p.DisplayName)) KnownNames.Add(p.DisplayName!);
        _known = named.Select(p =>
        {
            var tp = p.RepresentativeFaceId is { } fid ? thumbs.GetFaceThumbnailPath(fid) : null;
            return new KnownPerson(p.DisplayName!, tp == null ? null : ImageSource.FromFile(tp), p.PhotoCount);
        }).ToList();
        UpdateDerived();
    }

    public void Push()
        => OverlayChanged?.Invoke(!TagMode ? [] : Faces.Where(Visible).Select(f => new OverlayFace(f.FaceId, f.Bounds, f.Name, f.Confirmed)).ToList(), Aspect, Selected?.FaceId);

    public void SelectById(Guid id) { var f = Faces.FirstOrDefault(x => x.FaceId == id); if (f != null) Select(f); }

    /// <summary>User tapped a face: show the editor for it (even when everything is already named).</summary>
    [RelayCommand]
    private void Select(FaceItem? face) { _editRequested = face != null; SelectCore(face); }

    private void SelectCore(FaceItem? face)
    {
        foreach (var f in Faces) f.IsSelected = f == face;
        Selected = face;
        NameText = face?.Name ?? "";
        UpdateDerived();
        Push();
    }

    /// <summary>Tapping a known name tags the selected face straight away (and moves on) — one tap per person.</summary>
    [RelayCommand]
    private async Task PickNameAsync(KnownPerson? person)
    {
        if (person == null) return;
        NameText = person.Name;
        await SaveTagAsync();
    }

    /// <summary>Leave this face for now (a stranger in the background, say) and move to the next one.</summary>
    [RelayCommand]
    private void Skip()
    {
        var next = NextNeedingAttention(Selected);
        if (next != null) SelectCore(next);
    }

    [RelayCommand]
    private async Task SaveTagAsync()
    {
        if (Selected == null || string.IsNullOrWhiteSpace(NameText)) return;
        var id = Selected.FaceId;
        var typed = NameText.Trim();
        try
        {
            await tagging.TagFaceAsync(id, NameText);
            await ReloadAsync(id);
            _ = ShowMoreLikeAsync(id, typed);
            CanFindMore = true;
        }
        catch (FaceVault.Core.Services.PremiumRequiredException pre) { await FaceVault.App.Services.Paywall.OpenAsync(pre.Feature); }
        // Jump straight to the next face that still needs a name, so a group shot is a quick run of taps.
        var next = NextNeedingAttention(Selected);
        if (next != null) SelectCore(next);
        _editRequested = false;   // done with this face: if nothing is left to resolve, the editor goes away
        UpdateDerived();
    }

    private async Task ShowMoreLikeAsync(Guid faceId, string name)
    {
        var version = ++_moreVersion;
        HasMoreLike = false; _more = null;
        try
        {
            var pid = (await persons.GetActiveLinkForFaceAsync(faceId))?.PersonId;
            if (pid is not { } person) return;
            var n = await deep.CountMoreAsync(faceId, person);
            if (version != _moreVersion || n <= 0) return;
            _more = (faceId, person);
            MoreLikeText = $"{n} more face{(n == 1 ? "" : "s")} look like {name} · Review";
            HasMoreLike = true;
        }
        catch { /* the banner is a nicety */ }
    }

    [RelayCommand]
    private async Task ReviewMoreAsync()
    {
        if (PhotoId == null || _more is not { } m) return;
        HasMoreLike = false;
        await Shell.Current.GoToAsync("deepmatch", new Dictionary<string, object> { ["photoId"] = PhotoId, ["faceId"] = m.FaceId.ToString(), ["personId"] = m.PersonId.ToString() });
    }

    /// <summary>The ✕ on a face tile: clear that face's name/tag. The face itself stays.</summary>
    [RelayCommand]
    private async Task ClearFaceTagAsync(FaceItem? face)
    {
        if (face == null) return;
        Select(face);
        await RemoveTagAsync();
    }

    [RelayCommand]
    private async Task RemoveTagAsync()
    {
        if (Selected == null) return;
        var id = Selected.FaceId;
        await tagging.UntagFaceAsync(id);
        await ReloadAsync(id);
    }

    private async Task ReloadAsync(Guid keepSelected)
    {
        await ShowAsync(await tagging.GetFacesAsync(PhotoId!));
        SelectCore(Faces.FirstOrDefault(f => f.FaceId == keepSelected));
        await RefreshNamesAsync();
    }

    /// <summary>Open the deep-match page for the selected face: who is it, and which other photos have them.</summary>
    [RelayCommand]
    private async Task DeepMatchAsync()
    {
        if (PhotoId == null || Selected == null) return;
        await Shell.Current.GoToAsync("deepmatch", new Dictionary<string, object> { ["photoId"] = PhotoId, ["faceId"] = Selected.FaceId.ToString() });
    }

    /// <summary>Reload names from the database (after coming back from the deep-match page).</summary>
    public async Task RefreshAsync()
    {
        if (PhotoId == null) return;
        await ShowAsync(await tagging.GetFacesAsync(PhotoId));
        await RefreshNamesAsync();
    }

    [RelayCommand]
    private async Task FindMoreAsync()
    {
        IsBusy = true; Status = "Searching your library for the people you named…";
        try
        {
            var n = await tagging.FindMoreAsync();
            Status = n > 0 ? $"Matched {n} more face{(n == 1 ? "" : "s")} already scanned. Run a scan to search the rest of your library." : "Run a scan to search the rest of your library for these people.";
            CanFindMore = false;
        }
        finally { IsBusy = false; }
        await Shell.Current.GoToAsync("//Scan");
    }
}
