using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FaceVault.Core.Data.Repositories;
using FaceVault.Core.Interfaces;
using FaceVault.Core.Services;

namespace FaceVault.App.ViewModels;

/// <summary>A named person who might be the face being checked.</summary>
public sealed partial class DeepCandidateItem : ObservableObject
{
    public required Guid PersonId { get; init; }
    public required string Name { get; init; }
    public ImageSource? Thumbnail { get; init; }
    public required int Percent { get; init; }
    public string PercentText => $"{Percent}%";
    [ObservableProperty] private bool isSelected;
}

/// <summary>
/// Deep match for ONE face. 1) who is it (ranked named people); 2) "from your list": faces already grouped with that person;
/// 3) an on-demand scan of every unmarked face for more look-alikes. Strong matches come pre-ticked, so a whole batch is one tap.
/// </summary>
public sealed partial class DeepMatchViewModel(
    DeepMatchService deep, TaggingService tagging, FaceRepository faces, PersonRepository persons, IPhotoThumbnailStore thumbs) : ObservableObject
{
    private const int PreselectPercent = 80;   // "strong" on the display scale

    public ObservableCollection<DeepCandidateItem> Candidates { get; } = [];
    public ObservableCollection<LookalikeItem> ListMatches { get; } = [];
    public ObservableCollection<LookalikeItem> ScanMatches { get; } = [];

    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private bool isLoadingList;
    [ObservableProperty] private string title = "";
    [ObservableProperty] private string headline = "";
    [ObservableProperty] private string listTitle = "";
    [ObservableProperty] private string listEmptyText = "";
    [ObservableProperty] private bool hasList;
    [ObservableProperty] private bool isScanning;
    [ObservableProperty] private double scanProgress;
    [ObservableProperty] private string scanStatus = "";
    [ObservableProperty] private string scanEmptyText = "";
    [ObservableProperty] private bool canScan;
    [ObservableProperty] private string confirmText = "";
    [ObservableProperty] private bool canConfirm;
    [ObservableProperty] private bool hasCandidates;
    [ObservableProperty] private double primaryPercent;
    [ObservableProperty] private ImageSource? primaryThumbnail;
    [ObservableProperty] private string nameText = "";

    private Guid _faceId;
    private DeepCandidateItem? _selected;
    private int _version;
    private bool _nameLock;

    public async Task LoadAsync(string photoId, Guid faceId, Guid? preselectPerson = null)
    {
        _faceId = faceId; _selected = null;
        IsBusy = true; Candidates.Clear(); ListMatches.Clear(); ScanMatches.Clear(); NameText = ""; PrimaryPercent = 0; HasList = false; CanScan = false; ScanEmptyText = "";
        Headline = "Comparing with everyone you've named…";
        try
        {
            var number = (await faces.GetForPhotoAsync(photoId)).OrderBy(f => f.X).Select((f, i) => (f.Id, n: i + 1)).FirstOrDefault(x => x.Id == faceId).n;
            Title = number > 0 ? $"Face {number}" : "This face";
            var tp = thumbs.GetFaceThumbnailPath(faceId);
            PrimaryThumbnail = tp == null ? null : ImageSource.FromFile(tp);

            foreach (var c in await deep.WhoIsThisAsync(faceId))
                Candidates.Add(new DeepCandidateItem { PersonId = c.PersonId, Name = c.Name, Percent = c.Percent, Thumbnail = Thumb(c.RepresentativeFaceId) });

            // Arrived from "N more faces look like X": X is already known, even if the model has little else of them to compare yet.
            if (preselectPerson is { } pid && Candidates.All(c => c.PersonId != pid)
                && (await persons.GetAsync(pid)) is { IsNamed: true, DisplayName: { } nm } p)
                Candidates.Insert(0, new DeepCandidateItem { PersonId = pid, Name = nm, Percent = 100, Thumbnail = Thumb(p.RepresentativeFaceId) });
            HasCandidates = Candidates.Count > 0;
        }
        catch (Exception ex) { Headline = "Couldn't compare this face. " + ex.Message; IsBusy = false; return; }
        IsBusy = false;

        var pick = preselectPerson is { } want ? Candidates.FirstOrDefault(c => c.PersonId == want)
                 : Candidates.FirstOrDefault() is { Percent: >= 50 } best ? best : null;
        if (pick != null) await SelectAsync(pick);
        else
        {
            Headline = HasCandidates ? "No strong match - pick who it is, or type a name." : "No close match among the people you've named. Type a name below.";
            await LoadListAsync();
        }
    }

    private ImageSource? Thumb(Guid? faceId) => faceId is { } f && thumbs.GetFaceThumbnailPath(f) is { } path ? ImageSource.FromFile(path) : null;

    [RelayCommand]
    private async Task SelectAsync(DeepCandidateItem? c)
    {
        if (c == null) return;
        foreach (var x in Candidates) x.IsSelected = x == c;
        _selected = c; PrimaryPercent = c.Percent;
        if (NameText.Length > 0) { _nameLock = true; NameText = ""; _nameLock = false; }
        Headline = $"{c.Percent}% match to {c.Name}";
        await LoadListAsync();
    }

    partial void OnNameTextChanged(string value)
    {
        if (_nameLock) return;
        if (!string.IsNullOrWhiteSpace(value) && _selected != null)
        {
            foreach (var x in Candidates) x.IsSelected = false;
            _selected = null; PrimaryPercent = 0;
            Headline = "Typing a new name";
            _ = LoadListAsync();
        }
        UpdateConfirm();
    }

    /// <summary>"From your list": faces the app already grouped with this person / this face. Cheap, so it runs on every pick.</summary>
    private async Task LoadListAsync()
    {
        var version = ++_version;
        IsLoadingList = true; ListMatches.Clear(); ScanMatches.Clear(); HasList = false; CanScan = false; ScanStatus = ""; ScanEmptyText = "";
        ListTitle = _selected != null ? $"FROM YOUR LIST - GROUPED AS {_selected.Name.ToUpperInvariant()}" : "FROM YOUR LIST";
        ListEmptyText = "Looking through your list…";
        UpdateConfirm();
        try
        {
            var found = await deep.GetListFacesAsync(_faceId, _selected?.PersonId);
            if (version != _version) return;   // the user changed their pick meanwhile
            foreach (var m in found) ListMatches.Add(Make(m.FaceId, m.PhotoId, m.Percent));
            HasList = ListMatches.Count > 0;
            ListEmptyText = "Nobody else is grouped with them yet - try scanning the unmarked faces below.";
        }
        catch (Exception ex) { ListEmptyText = "Couldn't read your list. " + ex.Message; }
        finally { if (version == _version) { IsLoadingList = false; CanScan = true; UpdateConfirm(); } }
    }

    private LookalikeItem Make(Guid faceId, string photoId, int percent)
    {
        var tp = thumbs.GetFaceThumbnailPath(faceId);
        return new LookalikeItem(Toggle) { FaceId = faceId, PhotoId = photoId, Percent = percent, IsSelected = percent >= PreselectPercent, Thumbnail = tp == null ? null : ImageSource.FromFile(tp) };
    }

    /// <summary>On demand: search every face that has no name yet for more look-alikes.</summary>
    [RelayCommand]
    private async Task ScanAsync()
    {
        if (IsScanning) return;
        var version = _version;
        IsScanning = true; CanScan = false; ScanProgress = 0; ScanStatus = "Scanning the faces that have no name yet…"; ScanEmptyText = ""; ScanMatches.Clear();
        try
        {
            var shown = ListMatches.Select(m => m.FaceId).ToHashSet();
            var progress = new Progress<(int Done, int Total)>(p => ScanProgress = p.Total == 0 ? 1 : (double)p.Done / p.Total);
            var found = await deep.ScanUnmarkedAsync(_faceId, _selected?.PersonId, shown, progress);
            if (version != _version) return;
            foreach (var m in found) ScanMatches.Add(Make(m.FaceId, m.PhotoId, m.Percent));
            ScanStatus = ScanMatches.Count == 0 ? "" : $"Found {ScanMatches.Count} more that might be them - strong matches are ticked.";
            ScanEmptyText = "No other unmarked face looks like them.";
        }
        catch (Exception ex) { ScanStatus = "Couldn't scan. " + ex.Message; }
        finally { if (version == _version) { IsScanning = false; UpdateConfirm(); } }
    }

    private void UpdateConfirm()
    {
        var name = _selected?.Name ?? NameText.Trim();
        var n = ListMatches.Concat(ScanMatches).Count(m => m.IsSelected);
        CanConfirm = name.Length > 0 && !IsBusy;
        ConfirmText = name.Length == 0 ? "Pick who it is, or type a name"
            : _selected != null ? (n > 0 ? $"Yes, it's {name} · tag {n} more face{(n == 1 ? "" : "s")}" : $"Yes, it's {name}")
            : (n > 0 ? $"Name them {name} · tag {n} more face{(n == 1 ? "" : "s")}" : $"Name them {name}");
    }

    private void Toggle(LookalikeItem m) { m.IsSelected = !m.IsSelected; UpdateConfirm(); }

    [RelayCommand]
    private async Task ConfirmAsync()
    {
        var name = _selected?.Name ?? NameText.Trim();
        if (name.Length == 0) return;
        IsBusy = true;
        try
        {
            var personId = _selected?.PersonId ?? await tagging.TagFaceAsync(_faceId, name);
            if (_selected != null) await tagging.TagFaceAsync(_faceId, personId);
            foreach (var m in ListMatches.Concat(ScanMatches).Where(m => m.IsSelected).ToList()) await tagging.TagFaceAsync(m.FaceId, personId);
            await Shell.Current.GoToAsync("..");
        }
        catch (FaceVault.Core.Services.PremiumRequiredException pre) { await FaceVault.App.Services.Paywall.OpenAsync(pre.Feature); }
        finally { IsBusy = false; }
    }
}
