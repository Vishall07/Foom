using System.IO;
using Foom.Mvvm;

namespace Foom.Models;

public sealed class LocalRecordingItem : ObservableObject
{
    private string _filePath;
    private string _fileName;
    private long _sizeBytes;
    private DateTime _createdAt;
    private bool _isRenaming;
    private string _editableName;

    private bool _isUploading;
    private double _uploadProgressPercent;
    private string _uploadStatusText = string.Empty;
    private bool _hasUploadError;
    private bool _isUploaded;
    private string? _shareLink;
    private Uri? _resumableSessionUri;

    public LocalRecordingItem(string filePath, string fileName, long sizeBytes, DateTime createdAt)
    {
        _filePath = filePath;
        _fileName = fileName;
        _sizeBytes = sizeBytes;
        _createdAt = createdAt;
        _editableName = Path.GetFileNameWithoutExtension(fileName);
    }

    public string FilePath
    {
        get => _filePath;
        set => SetProperty(ref _filePath, value);
    }

    public string FileName
    {
        get => _fileName;
        set
        {
            if (SetProperty(ref _fileName, value))
            {
                OnPropertyChanged(nameof(DisplayTitle));
            }
        }
    }

    public string DisplayTitle => Path.GetFileNameWithoutExtension(_fileName);

    public long SizeBytes
    {
        get => _sizeBytes;
        set
        {
            if (SetProperty(ref _sizeBytes, value))
            {
                OnPropertyChanged(nameof(FormattedSize));
            }
        }
    }

    public DateTime CreatedAt
    {
        get => _createdAt;
        set
        {
            if (SetProperty(ref _createdAt, value))
            {
                OnPropertyChanged(nameof(FormattedDate));
            }
        }
    }

    public bool IsRenaming
    {
        get => _isRenaming;
        set => SetProperty(ref _isRenaming, value);
    }

    public string EditableName
    {
        get => _editableName;
        set => SetProperty(ref _editableName, value);
    }

    public bool IsUploading
    {
        get => _isUploading;
        set
        {
            if (SetProperty(ref _isUploading, value))
            {
                OnPropertyChanged(nameof(CanStartUpload));
                OnPropertyChanged(nameof(ShowRetryUpload));
            }
        }
    }

    public double UploadProgressPercent
    {
        get => _uploadProgressPercent;
        set => SetProperty(ref _uploadProgressPercent, value);
    }

    public string UploadStatusText
    {
        get => _uploadStatusText;
        set
        {
            if (SetProperty(ref _uploadStatusText, value))
            {
                OnPropertyChanged(nameof(HasUploadStatus));
            }
        }
    }

    public bool HasUploadStatus => !string.IsNullOrWhiteSpace(_uploadStatusText);

    public bool HasUploadError
    {
        get => _hasUploadError;
        set
        {
            if (SetProperty(ref _hasUploadError, value))
            {
                OnPropertyChanged(nameof(ShowRetryUpload));
                OnPropertyChanged(nameof(CanStartUpload));
            }
        }
    }

    public bool IsUploaded
    {
        get => _isUploaded;
        set
        {
            if (SetProperty(ref _isUploaded, value))
            {
                OnPropertyChanged(nameof(CanStartUpload));
                OnPropertyChanged(nameof(HasShareLink));
            }
        }
    }

    public string? ShareLink
    {
        get => _shareLink;
        set
        {
            if (SetProperty(ref _shareLink, value))
            {
                OnPropertyChanged(nameof(HasShareLink));
            }
        }
    }

    public Uri? ResumableSessionUri
    {
        get => _resumableSessionUri;
        set => SetProperty(ref _resumableSessionUri, value);
    }

    public bool HasShareLink => !string.IsNullOrWhiteSpace(_shareLink);
    public bool ShowRetryUpload => !_isUploading && _hasUploadError;
    public bool CanStartUpload => !_isUploading && !_hasUploadError && !_isUploaded;

    public string FormattedDate => _createdAt.ToString("MMM d, yyyy • h:mm tt");

    public string FormattedSize
    {
        get
        {
            if (_sizeBytes < 1024)
                return $"{_sizeBytes} B";
            double kb = _sizeBytes / 1024.0;
            if (kb < 1024)
                return $"{kb:F1} KB";
            double mb = kb / 1024.0;
            if (mb < 1024)
                return $"{mb:F1} MB";
            double gb = mb / 1024.0;
            return $"{gb:F2} GB";
        }
    }
}
