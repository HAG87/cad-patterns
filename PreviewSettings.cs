using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace HatchPatternViewer;

public sealed class PreviewSettings : INotifyPropertyChanged
{
    private static readonly int[] ResolutionScales = [1, 2, 3, 4];
    private bool _useBitmapThumbnails = true;
    private int _bitmapResolutionIndex = 1;

    public IReadOnlyList<string> BitmapResolutionOptions { get; } = ["1x", "2x", "3x", "4x"];

    public bool UseBitmapThumbnails
    {
        get => _useBitmapThumbnails;
        set
        {
            if (_useBitmapThumbnails == value)
            {
                return;
            }

            _useBitmapThumbnails = value;
            OnPropertyChanged();
        }
    }

    public int BitmapResolutionIndex
    {
        get => _bitmapResolutionIndex;
        set
        {
            if (value < 0 || value >= ResolutionScales.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }
            if (_bitmapResolutionIndex == value)
            {
                return;
            }

            _bitmapResolutionIndex = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(BitmapResolution));
        }
    }

    public int BitmapResolution => ResolutionScales[BitmapResolutionIndex];

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
