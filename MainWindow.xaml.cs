using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using Forms = System.Windows.Forms;

namespace HatchPatternViewer;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<PatternEntry> _entries = [];
    private readonly ICollectionView _entriesView;
    private readonly Dictionary<string, CachedPatFile> _parsedFiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly PreviewSettings _previewSettings = new();
    private string? _folderPath;
    private PatternEntry? _selectedEntry;
    private bool _showOnlyDuplicates;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _previewSettings;
        _entriesView = CollectionViewSource.GetDefaultView(_entries);
        _entriesView.Filter = item => !_showOnlyDuplicates || item is PatternEntry { IsDuplicate: true };
        PatternCards.ItemsSource = _entriesView;
        ScaleSlider.ValueChanged += (_, args) => ScaleLabel.Text = $"{args.NewValue:0.#} px/u";
        LargePreview.RenderedScaleChanged += effectiveScale =>
        {
            ScaleSlider.Value = effectiveScale;
            ScaleLabel.Text = $"{effectiveScale:0.#} px/u";
        };
#if DEBUG
        var samplesDirectory = Path.Combine(AppContext.BaseDirectory, "samples");
        if (Directory.Exists(samplesDirectory))
        {
            _folderPath = samplesDirectory;
            RefreshLibrary();
        }
#endif
    }

    private void ChooseFolder_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new Forms.FolderBrowserDialog
        {
            Description = "Choose a folder containing AutoCAD .pat files",
            UseDescriptionForTitle = true,
            SelectedPath = _folderPath ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
        };

        if (dialog.ShowDialog() == Forms.DialogResult.OK)
        {
            _folderPath = dialog.SelectedPath;
            RefreshLibrary();
        }
    }

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        RefreshLibrary();
    }

    private void FileSelection_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.CheckBox)
        {
            var selectedCount = _entries
                .Where(item => item.FileSelection.IsSelected)
                .Select(item => item.FilePath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count();
            StatusLabel.Text = selectedCount == 0
                ? "No files selected for deletion."
                : $"Selected {selectedCount} file{(selectedCount == 1 ? "" : "s")} for deletion.";
        }

        e.Handled = true;
    }

    private void FileSelection_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
    }

    private void UnselectAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var selection in _entries.Select(entry => entry.FileSelection).Distinct())
        {
            selection.IsSelected = false;
        }

        StatusLabel.Text = "All file selections cleared.";
    }

    private void FindDuplicates_Click(object sender, RoutedEventArgs e)
    {
        ClearDuplicateHighlights();
        var duplicateGroups = PatternDuplicateDetector.FindDuplicateGroups(
            _entries, entry => entry.Pattern);

        if (duplicateGroups.Count == 0)
        {
            StatusLabel.Text = "No duplicate patterns found.";
            return;
        }

        foreach (var group in duplicateGroups)
        {
            foreach (var entry in group)
            {
                var matchingEntries = group
                    .Where(other => !ReferenceEquals(other, entry))
                    .ToArray();
                var matchingFiles = matchingEntries
                    .Select(other => other.RelativePath)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Order(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                entry.SetDuplicateMatches(
                    matchingEntries.Select(other => other.FileSelection).Distinct().ToArray(),
                    $"Duplicate in: {string.Join(", ", matchingFiles)}");
            }
        }

        DuplicateFilterButton.IsEnabled = true;
        _entriesView.Refresh();
        StatusLabel.Text = $"Highlighted {duplicateGroups.Count} duplicate group{(duplicateGroups.Count == 1 ? "" : "s")}.";
    }

    private void DuplicateFilter_Click(object sender, RoutedEventArgs e)
    {
        _showOnlyDuplicates = !_showOnlyDuplicates;
        DuplicateFilterButton.ToolTip = _showOnlyDuplicates ? "Show all patterns" : "Show duplicates only";
        _entriesView.Refresh();
        StatusLabel.Text = _showOnlyDuplicates
            ? $"Showing {_entries.Count(entry => entry.IsDuplicate)} duplicate pattern cards."
            : $"Showing all {_entries.Count} pattern cards.";
    }

    private void DuplicateLabel_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: PatternEntry entry })
        {
            foreach (var fileSelection in entry.DuplicateFileSelections)
            {
                fileSelection.IsSelected = true;
            }

            var selectedCount = _entries
                .Where(item => item.FileSelection.IsSelected)
                .Select(item => item.FilePath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count();
            StatusLabel.Text = $"Selected {selectedCount} file{(selectedCount == 1 ? "" : "s")} for deletion from duplicate matches.";
        }

        e.Handled = true;
    }

    private void RefreshLibrary()
    {
        if (string.IsNullOrWhiteSpace(_folderPath))
        {
            StatusLabel.Text = "Choose a folder to load .pat files.";
            return;
        }

        ClearDuplicateHighlights();

        if (_selectedEntry is not null)
        {
            _selectedEntry.IsCurrentSelected = false;
            _selectedEntry = null;
        }

        ClearSelection();
        FolderLabel.Text = _folderPath;

        try
        {
            var files = Directory.EnumerateFiles(_folderPath, "*", SearchOption.AllDirectories)
                .Where(path => string.Equals(Path.GetExtension(path), ".pat", StringComparison.OrdinalIgnoreCase))
                .OrderBy(path => Path.GetRelativePath(_folderPath, path), StringComparer.OrdinalIgnoreCase)
                .ToArray();

            var refreshedFiles = new Dictionary<string, CachedPatFile>(StringComparer.OrdinalIgnoreCase);
            var refreshedEntries = new List<PatternEntry>();
            foreach (var file in files)
            {
                var fileInfo = new FileInfo(file);
                var fileLength = fileInfo.Length;
                var lastWriteUtc = fileInfo.LastWriteTimeUtc;

                if (!_parsedFiles.TryGetValue(file, out var cachedFile)
                    || cachedFile.Length != fileLength
                    || cachedFile.LastWriteUtc != lastWriteUtc)
                {
                    cachedFile = ParsePatFile(file, fileLength, lastWriteUtc);
                }

                refreshedFiles.Add(file, cachedFile);
                refreshedEntries.AddRange(cachedFile.Entries);
            }

            foreach (var entry in refreshedEntries)
            {
                entry.SetRelativePath(_folderPath);
            }

            SynchronizeEntries(refreshedEntries);
            _parsedFiles.Clear();
            foreach (var (path, cachedFile) in refreshedFiles)
            {
                _parsedFiles.Add(path, cachedFile);
            }

            CountLabel.Text = $"{_entries.Count} pattern{(_entries.Count == 1 ? "" : "s")} · {files.Length} file{(files.Length == 1 ? "" : "s")}";
            StatusLabel.Text = files.Length == 0
                ? "No .pat files found in this folder."
                : $"Loaded {files.Length} file{(files.Length == 1 ? "" : "s")} and {_entries.Count} pattern definition{(_entries.Count == 1 ? "" : "s")}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CountLabel.Text = "Library unavailable";
            StatusLabel.Text = $"Could not read the selected folder: {ex.Message}";
            System.Windows.MessageBox.Show(this, ex.Message, "Folder read failed",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private CachedPatFile ParsePatFile(string file, long fileLength, DateTime lastWriteUtc)
    {
        var result = PatParser.ParseFile(file);
        var entries = new List<PatternEntry>();
        var fileSelection = new FileSelection();
        if (result.Patterns.Count == 0)
        {
            entries.Add(new PatternEntry(
                file,
                Path.GetFileNameWithoutExtension(file),
                null,
                result.Error ?? "No pattern definitions found.",
                result.Warnings.FirstOrDefault() ?? "",
                fileSelection));
            return new CachedPatFile(fileLength, lastWriteUtc, entries);
        }

        foreach (var pattern in result.Patterns)
        {
            var warning = result.Warnings.FirstOrDefault(item =>
                item.Contains($"'{pattern.Name}'", StringComparison.Ordinal));
            var error = pattern.Lines.Count == 0 ? warning ?? "No usable hatch lines." : "";
            if (pattern.Lines.Count > 0)
            {
                var entry = new PatternEntry(file, pattern.Name, pattern, error, warning ?? "", fileSelection);
                entries.Add(entry);
                PatternPreview.Prerender(pattern, 172, 100, 8, result =>
                    Dispatcher.BeginInvoke(new Action(() => entry.SetPerformance(result))));
                if (_previewSettings.UseBitmapThumbnails)
                {
                    PatternThumbnail.Prerender(pattern, 172, 100, _previewSettings.BitmapResolution);
                }
                continue;
            }

            entries.Add(new PatternEntry(file, pattern.Name,
                pattern.Lines.Count == 0 ? null : pattern, error, warning ?? "", fileSelection));
        }

        return new CachedPatFile(fileLength, lastWriteUtc, entries);
    }

    private void SynchronizeEntries(IReadOnlyList<PatternEntry> refreshedEntries)
    {
        var retainedEntries = new HashSet<PatternEntry>(refreshedEntries, ReferenceEqualityComparer.Instance);
        for (var index = _entries.Count - 1; index >= 0; index--)
        {
            if (!retainedEntries.Contains(_entries[index]))
            {
                _entries.RemoveAt(index);
            }
        }

        for (var targetIndex = 0; targetIndex < refreshedEntries.Count; targetIndex++)
        {
            var targetEntry = refreshedEntries[targetIndex];
            if (targetIndex < _entries.Count && ReferenceEquals(_entries[targetIndex], targetEntry))
            {
                continue;
            }

            var existingIndex = -1;
            for (var index = targetIndex + 1; index < _entries.Count; index++)
            {
                if (ReferenceEquals(_entries[index], targetEntry))
                {
                    existingIndex = index;
                    break;
                }
            }

            if (existingIndex >= 0)
            {
                _entries.Move(existingIndex, targetIndex);
            }
            else
            {
                _entries.Insert(targetIndex, targetEntry);
            }
        }

        while (_entries.Count > refreshedEntries.Count)
        {
            _entries.RemoveAt(_entries.Count - 1);
        }
    }

    private void PatternCard_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: PatternEntry entry })
        {
            return;
        }

        if (_selectedEntry is not null)
        {
            _selectedEntry.IsCurrentSelected = false;
        }

        _selectedEntry = entry;
        entry.IsCurrentSelected = true;
        LargePreview.Pattern = entry.Pattern;
        LargePreview.FallbackText = entry.Error;
        SelectedName.Text = entry.Name;
        SelectedDescription.Text = entry.Pattern?.Description ?? entry.Error;
        SelectedFile.Text = entry.FilePath;
        RenameBox.Text = Path.GetFileNameWithoutExtension(entry.FilePath);
        StatusLabel.Text = entry.Warning.Length > 0
            ? $"{Path.GetFileName(entry.FilePath)}: {entry.Warning}"
            : $"Selected {entry.Name}.";
        e.Handled = true;
    }

    private void Rename_Click(object sender, RoutedEventArgs e)
    {
        if (!TryGetSelectedFile(out var source))
        {
            return;
        }

        var newName = RenameBox.Text.Trim();
        if (newName.EndsWith(".pat", StringComparison.OrdinalIgnoreCase))
        {
            newName = newName[..^4];
        }

        if (newName.Length == 0 || newName is "." or ".."
            || newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || newName.Contains(Path.DirectorySeparatorChar)
            || newName.Contains(Path.AltDirectorySeparatorChar))
        {
            ShowActionError("Enter a valid file name without a folder path.");
            return;
        }

        var destination = Path.Combine(Path.GetDirectoryName(source)!, $"{newName}.pat");
        if (PathEquals(source, destination))
        {
            StatusLabel.Text = "The file name is unchanged.";
            return;
        }

        try
        {
            File.Move(source, destination);
            RefreshLibrary();
            StatusLabel.Text = $"Renamed to {Path.GetFileName(destination)}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            ShowActionError($"Could not rename the file: {ex.Message}");
        }
    }

    private void Move_Click(object sender, RoutedEventArgs e)
    {
        MoveSelectedFile();
    }

    private void MoveSelectedFile()
    {
        if (!TryGetSelectedFile(out var source))
        {
            return;
        }

        using var dialog = new Forms.FolderBrowserDialog
        {
            Description = "Choose where to move the .pat file",
            UseDescriptionForTitle = true,
            SelectedPath = _folderPath ?? Path.GetDirectoryName(source)!
        };

        if (dialog.ShowDialog() != Forms.DialogResult.OK)
        {
            return;
        }

        var destination = Path.Combine(dialog.SelectedPath, Path.GetFileName(source));
        if (PathEquals(source, destination))
        {
            StatusLabel.Text = "The file is already in that folder.";
            return;
        }

        try
        {
            File.Move(source, destination);
            RefreshLibrary();
            StatusLabel.Text = $"Moved {Path.GetFileName(source)}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            ShowActionError($"Could not move the file: {ex.Message}");
        }
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        var filesToDelete = _entries
            .Where(entry => entry.FileSelection.IsSelected)
            .Select(entry => entry.FilePath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (filesToDelete.Length == 0)
        {
            if (!TryGetSelectedFile(out var selectedFile))
            {
                return;
            }

            filesToDelete = [selectedFile];
        }

        if (!ConfirmDeleteFiles(filesToDelete))
        {
            return;
        }

        var deletedCount = 0;
        var failures = new List<string>();
        foreach (var file in filesToDelete)
        {
            try
            {
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(
                    file,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                deletedCount++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                failures.Add($"{GetRelativePath(file)}: {ex.Message}");
            }
        }

        RefreshLibrary();
        if (failures.Count > 0)
        {
            var result = $"Deleted {deletedCount} of {filesToDelete.Length} files.";
            ShowActionError($"{result}{Environment.NewLine}{string.Join(Environment.NewLine, failures)}");
            return;
        }

        StatusLabel.Text = $"Deleted {deletedCount} file{(deletedCount == 1 ? "" : "s")}.";
    }

    private bool ConfirmDeleteFiles(IReadOnlyList<string> files)
    {
        var workArea = SystemParameters.WorkArea;
        var width = Math.Min(560, workArea.Width * 0.9);
        var height = Math.Min(460, workArea.Height * 0.9);
        var dialog = new Window
        {
            Title = "Confirm delete",
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.CanResize,
            ShowInTaskbar = false,
            Width = width,
            Height = height,
            MinWidth = Math.Min(400, width),
            MinHeight = Math.Min(300, height),
            MaxWidth = workArea.Width * 0.9,
            MaxHeight = workArea.Height * 0.9
        };

        var content = new Grid { Margin = new Thickness(16) };
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.Children.Add(new TextBlock
        {
            Text = $"Permanently delete {files.Count} file{(files.Count == 1 ? "" : "s")} and all pattern definitions in them?",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12)
        });

        var fileList = new System.Windows.Controls.ListBox
        {
            ItemsSource = files.Select(GetRelativePath).ToArray(),
            Padding = new Thickness(4),
            HorizontalContentAlignment = System.Windows.HorizontalAlignment.Stretch
        };
        ScrollViewer.SetVerticalScrollBarVisibility(fileList, ScrollBarVisibility.Auto);
        ScrollViewer.SetHorizontalScrollBarVisibility(fileList, ScrollBarVisibility.Auto);
        ScrollViewer.SetCanContentScroll(fileList, true);
        VirtualizingPanel.SetIsVirtualizing(fileList, true);
        VirtualizingPanel.SetVirtualizationMode(fileList, VirtualizationMode.Recycling);
        Grid.SetRow(fileList, 1);
        content.Children.Add(fileList);

        var buttons = new System.Windows.Controls.StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0)
        };
        var cancelButton = new System.Windows.Controls.Button
        {
            Content = "Cancel",
            MinWidth = 84,
            Margin = new Thickness(0, 0, 8, 0),
            IsDefault = true,
            IsCancel = true
        };
        var deleteButton = new System.Windows.Controls.Button
        {
            Content = "Delete",
            MinWidth = 84
        };
        deleteButton.Click += (_, _) => dialog.DialogResult = true;
        buttons.Children.Add(cancelButton);
        buttons.Children.Add(deleteButton);
        Grid.SetRow(buttons, 2);
        content.Children.Add(buttons);
        dialog.Content = content;

        return dialog.ShowDialog() == true;
    }

    private bool TryGetSelectedFile(out string filePath)
    {
        filePath = _selectedEntry?.FilePath ?? "";
        if (_selectedEntry is null)
        {
            StatusLabel.Text = "Select a pattern before managing its file.";
            return false;
        }

        if (!File.Exists(filePath))
        {
            ShowActionError("The selected file no longer exists. Refresh the library and try again.");
            return false;
        }

        return true;
    }

    private void ClearSelection()
    {
        LargePreview.Pattern = null;
        LargePreview.FallbackText = "Select a pattern to preview";
        SelectedName.Text = "Preview";
        SelectedDescription.Text = "";
        SelectedFile.Text = "";
        RenameBox.Text = "";
    }

    private void ClearDuplicateHighlights()
    {
        foreach (var entry in _entries)
        {
            entry.SetDuplicateMatches([], "");
        }

        _showOnlyDuplicates = false;
        DuplicateFilterButton.ToolTip = "Show duplicates only";
        DuplicateFilterButton.IsEnabled = false;
        _entriesView.Refresh();
    }

    private void ShowActionError(string message)
    {
        StatusLabel.Text = message;
        System.Windows.MessageBox.Show(this, message, "File operation failed",
            MessageBoxButton.OK, MessageBoxImage.Error);
    }

    private static bool PathEquals(string first, string second)
    {
        return string.Equals(Path.GetFullPath(first), Path.GetFullPath(second),
            StringComparison.OrdinalIgnoreCase);
    }

    private string GetRelativePath(string path)
    {
        return _folderPath is null ? Path.GetFileName(path) : Path.GetRelativePath(_folderPath, path);
    }

    private sealed class PatternEntry : INotifyPropertyChanged
    {
        private bool _isCurrentSelected;
        private string _duplicateLabel = "";
        private IReadOnlyList<FileSelection> _duplicateFileSelections = [];
        private string _performanceLabel = "Evaluating…";
        private string _performanceToolTip = "Measuring the standard card preview.";

        public PatternEntry(
            string filePath,
            string name,
            HatchPattern? pattern,
            string error,
            string warning,
            FileSelection fileSelection)
        {
            FilePath = filePath;
            Name = name;
            Pattern = pattern;
            Error = error;
            Warning = warning;
            FileSelection = fileSelection;
            RelativePath = Path.GetFileName(filePath);
            if (pattern is null)
            {
                _performanceLabel = "— · Not rated";
                _performanceToolTip = "A performance rating requires valid hatch lines.";
            }
        }

        public string FilePath { get; }
        public string Name { get; }
        public HatchPattern? Pattern { get; }
        public string Error { get; }
        public string Warning { get; }
        public FileSelection FileSelection { get; }
        public string RelativePath { get; private set; }
        public string PerformanceLabel => _performanceLabel;
        public string PerformanceToolTip => _performanceToolTip;
        public IReadOnlyList<FileSelection> DuplicateFileSelections => _duplicateFileSelections;
        public string DuplicateToolTip => $"{DuplicateLabel}{Environment.NewLine}Click to select these duplicate file(s) for deletion.";
        public string ToolTip => string.IsNullOrWhiteSpace(Pattern?.Description)
            ? $"{Name}\n{FilePath}"
            : $"{Name}\n{Pattern.Description}\n{FilePath}";

        public void SetPerformance(PatternPreviewResult result)
        {
            _performanceLabel = PatternPerformanceRating.GetLabel(result);
            _performanceToolTip = PatternPerformanceRating.GetToolTip(result);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PerformanceLabel)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PerformanceToolTip)));
        }

        public void SetRelativePath(string folderPath)
        {
            var relativePath = Path.GetRelativePath(folderPath, FilePath);
            if (RelativePath == relativePath)
            {
                return;
            }

            RelativePath = relativePath;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RelativePath)));
        }

        public bool IsCurrentSelected
        {
            get => _isCurrentSelected;
            set
            {
                if (_isCurrentSelected == value)
                {
                    return;
                }

                _isCurrentSelected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsCurrentSelected)));
            }
        }

        public string DuplicateLabel
        {
            get => _duplicateLabel;
        }

        public void SetDuplicateMatches(IReadOnlyList<FileSelection> fileSelections, string label)
        {
            _duplicateFileSelections = fileSelections;
            if (_duplicateLabel == label)
            {
                return;
            }

            _duplicateLabel = label;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DuplicateLabel)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DuplicateToolTip)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsDuplicate)));
        }

        public bool IsDuplicate => _duplicateLabel.Length > 0;

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private sealed record CachedPatFile(long Length, DateTime LastWriteUtc, IReadOnlyList<PatternEntry> Entries);

    private sealed class FileSelection : INotifyPropertyChanged
    {
        private bool _isSelected;

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value)
                {
                    return;
                }

                _isSelected = value;
                OnPropertyChanged();
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
