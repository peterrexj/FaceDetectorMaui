using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FaceVault.Core.Data;
using FaceVault.Core.Data.Repositories;
using FaceVault.App.Services;
using FaceVault.Core.Interfaces;

namespace FaceVault.App.ViewModels;

public sealed partial class FolderItem(string id, string name, int count, bool selected) : ObservableObject
{
    public string Id { get; } = id;
    public string Name { get; } = name;
    public bool CanRemove { get; init; }
    public string CountText { get; } = count == 1 ? "1 photo" : $"{count:N0} photos";
    [ObservableProperty] private bool isSelected = selected;
}

/// <summary>"What to scan": every folder is listed and ticked at first; untick the ones to leave out, or flip them all on/off at once.</summary>
public sealed partial class FolderPickerViewModel(IPhotoLibrary library, SettingsRepository settings) : ObservableObject
{
    public ObservableCollection<FolderItem> Folders { get; } = [];
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private bool hasFolders;
    [ObservableProperty] private string? emptyNote;
    [ObservableProperty] private string saveText = "Save";
    [ObservableProperty] private bool canSave;
    [ObservableProperty] private string summary = "";
    [ObservableProperty] private bool allSelected;
    private bool _syncing;

    public bool IsWindows => DeviceInfo.Platform == DevicePlatform.WinUI;
    public bool IsPhone => !IsWindows;

    /// <summary>Windows: choose another folder on disk to scan.</summary>
    [RelayCommand]
    private async Task AddFolderAsync()
    {
#if WINDOWS
        var result = await CommunityToolkit.Maui.Storage.FolderPicker.Default.PickAsync();
        if (!result.IsSuccessful) return;
        PlatformPhotoLibrary.AddFolder(result.Folder.Path);
        await settings.SetAsync(SettingKeys.ScanFolders, "");   // new folder is scanned along with the rest
        await LoadAsync();
#else
        await Task.CompletedTask;
#endif
    }

    [RelayCommand]
    private async Task RemoveFolderAsync(FolderItem item)
    {
#if WINDOWS
        PlatformPhotoLibrary.RemoveFolder(item.Id);
        await LoadAsync();
#else
        await Task.CompletedTask;
#endif
    }

    [RelayCommand] private void AllowAllPhotos() => AppInfo.Current.ShowSettingsUI();

    /// <summary>The master switch: on = tick every folder, off = untick them all.</summary>
    partial void OnAllSelectedChanged(bool value)
    {
        if (_syncing) return;
        _syncing = true;
        foreach (var f in Folders) f.IsSelected = value;
        _syncing = false;
        Update();
    }

    public async Task LoadAsync()
    {
        IsBusy = true; Folders.Clear();
        try
        {
            var saved = (await settings.GetAsync(SettingKeys.ScanFolders) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
            var all = await library.GetFoldersAsync();
            foreach (var f in all)
            {
                var item = new FolderItem(f.Id, f.Name, f.Count, saved.Count == 0 || saved.Contains(f.Id)) { CanRemove = IsWindows && f.Id != Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) };   // nothing saved = everything
                item.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(FolderItem.IsSelected) && !_syncing) Update(); };
                Folders.Add(item);
            }
            HasFolders = all.Count > 0;
            EmptyNote = all.Count == 0 && IsWindows ? "No folders found. Add a folder that has your photos."
                : all.Count == 0
                ? "No folders are visible. If you chose \"Select photos\" when Android asked, FaceVault can only see those photos. Allow access to all photos to choose folders."
                : null;
        }
        finally { IsBusy = false; Update(); }
    }

    private void Update()
    {
        var n = Folders.Count(f => f.IsSelected);
        _syncing = true; AllSelected = Folders.Count > 0 && n == Folders.Count; _syncing = false;
        Summary = Folders.Count == 0 ? "" : n == Folders.Count ? $"All {n} folders" : n == 0 ? "No folders selected" : $"{n} of {Folders.Count} folders";
        CanSave = n > 0;
        SaveText = n == 0 ? "Tick at least one folder" : n == Folders.Count ? "Use all folders" : n == 1 ? "Use this folder" : $"Use these {n} folders";
    }

    [RelayCommand] private void Toggle(FolderItem item) => item.IsSelected = !item.IsSelected;

    [RelayCommand]
    private async Task SaveAsync()
    {
        var chosen = Folders.Where(f => f.IsSelected).Select(f => f.Id).ToList();
        if (chosen.Count == 0 && Folders.Count > 0) return;
        // everything ticked = "all photos": also covers folders created later
        var value = chosen.Count == Folders.Count ? "" : string.Join(',', chosen);
        await settings.SetAsync(SettingKeys.ScanFolders, value);
        await Shell.Current.GoToAsync("..");
    }
}
