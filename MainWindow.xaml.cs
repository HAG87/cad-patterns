using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Forms = System.Windows.Forms;

namespace HatchPatternViewer;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<PatternEntry> _entries = [];
    private string? _folderPath;
    private PatternEntry? _selectedEntry;

    public MainWindow()
    {
        InitializeComponent();
        PatternCards.ItemsSource = _entries;
        ScaleSlider.ValueChanged += (_, args) => ScaleLabel.Text = $"{args.NewValue:0.#} px/u";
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

    private void RefreshLibrary()
    {
        if (string.IsNullOrWhiteSpace(_folderPath))
        {
            StatusLabel.Text = "Choose a folder to load .pat files.";
            return;
        }

        _entries.Clear();
        _selectedEntry = null;
        ClearSelection();
        FolderLabel.Text = _folderPath;

        try
        {
            var files = Directory.EnumerateFiles(_folderPath, "*", SearchOption.TopDirectoryOnly)
                .Where(path => string.Equals(Path.GetExtension(path), ".pat", StringComparison.OrdinalIgnoreCase))
                .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            foreach (var file in files)
            {
                var result = PatParser.ParseFile(file);
                var fileSelection = new FileSelection();
                if (result.Patterns.Count == 0)
                {
                    _entries.Add(new PatternEntry(
                        file,
                        Path.GetFileNameWithoutExtension(file),
                        null,
                        result.Error ?? "No pattern definitions found.",
                        result.Warnings.FirstOrDefault() ?? "",
                        fileSelection));
                    continue;
                }

                foreach (var pattern in result.Patterns)
                {
                    var warning = result.Warnings.FirstOrDefault(item =>
                        item.Contains($"'{pattern.Name}'", StringComparison.Ordinal));
                    var error = pattern.Lines.Count == 0 ? warning ?? "No usable hatch lines." : "";
                    if (pattern.Lines.Count > 0)
                    {
                        PatternPreview.Prerender(pattern, 172, 100, 8);
                    }
                    _entries.Add(new PatternEntry(file, pattern.Name,
                        pattern.Lines.Count == 0 ? null : pattern, error, warning ?? "", fileSelection));
                }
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

    private void PatternCard_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: PatternEntry entry })
        {
            return;
        }

        _selectedEntry = entry;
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
        TransferSelectedFile(move: true);
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        TransferSelectedFile(move: false);
    }

    private void TransferSelectedFile(bool move)
    {
        if (!TryGetSelectedFile(out var source))
        {
            return;
        }

        using var dialog = new Forms.FolderBrowserDialog
        {
            Description = move ? "Choose where to move the .pat file" : "Choose where to copy the .pat file",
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
            StatusLabel.Text = move ? "The file is already in that folder." : "Choose a different folder to copy this file.";
            return;
        }

        try
        {
            if (move)
            {
                File.Move(source, destination);
            }
            else
            {
                File.Copy(source, destination, overwrite: false);
            }

            RefreshLibrary();
            StatusLabel.Text = $"{(move ? "Moved" : "Copied")} {Path.GetFileName(source)}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            ShowActionError($"Could not {(move ? "move" : "copy")} the file: {ex.Message}");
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

        var fileList = string.Join(Environment.NewLine, filesToDelete.Select(Path.GetFileName));
        var answer = System.Windows.MessageBox.Show(this,
            $"Permanently delete {filesToDelete.Length} file{(filesToDelete.Length == 1 ? "" : "s")} and all pattern definitions in them?{Environment.NewLine}{Environment.NewLine}{fileList}",
            "Confirm delete", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        var deletedCount = 0;
        var failures = new List<string>();
        foreach (var file in filesToDelete)
        {
            try
            {
                File.Delete(file);
                deletedCount++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                failures.Add($"{Path.GetFileName(file)}: {ex.Message}");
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

    private sealed record PatternEntry(
        string FilePath,
        string Name,
        HatchPattern? Pattern,
        string Error,
        string Warning,
        FileSelection FileSelection)
    {
        public string FileName => Path.GetFileName(FilePath);
        public string ToolTip => string.IsNullOrWhiteSpace(Pattern?.Description)
            ? $"{Name}\n{FilePath}"
            : $"{Name}\n{Pattern.Description}\n{FilePath}";
    }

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
