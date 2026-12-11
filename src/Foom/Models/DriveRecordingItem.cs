using Foom.Mvvm;

namespace Foom.Models;

public sealed class DriveRecordingItem : ObservableObject
{
    private string _fileId;
    private string _name;
    private long _sizeBytes;
    private DateTime _createdAt;
    private string _webViewLink;
    private bool _isSharedAnyone;
    private bool _isRenaming;
    private string _editableName;
    private bool _isBusy;

    public DriveRecordingItem(
        string fileId,
        string name,
        long sizeBytes,
        DateTime createdAt,
        string webViewLink,
        bool isSharedAnyone)
    {
        _fileId = fileId;
        _name = name;
        _sizeBytes = sizeBytes;
        _createdAt = createdAt;
        _webViewLink = webViewLink;
        _isSharedAnyone = isSharedAnyone;
        _editableName = System.IO.Path.GetFileNameWithoutExtension(name);
    }

    public string FileId
    {
        get => _fileId;
        set => SetProperty(ref _fileId, value);
    }

    public string Name
    {
        get => _name;
        set
        {
            if (SetProperty(ref _name, value))
            {
                OnPropertyChanged(nameof(DisplayTitle));
            }
        }
    }

    public string DisplayTitle => System.IO.Path.GetFileNameWithoutExtension(_name);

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

    public string WebViewLink
    {
        get => _webViewLink;
        set
        {
            if (SetProperty(ref _webViewLink, value))
            {
                OnPropertyChanged(nameof(HasLink));
            }
        }
    }

    public bool HasLink => !string.IsNullOrWhiteSpace(_webViewLink);

    public bool IsSharedAnyone
    {
        get => _isSharedAnyone;
        set
        {
            if (SetProperty(ref _isSharedAnyone, value))
            {
                OnPropertyChanged(nameof(SharingBadgeText));
            }
        }
    }

    public string SharingBadgeText => _isSharedAnyone ? "Shared (Anyone with link)" : "Private";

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

    public bool IsBusy
    {
        get => _isBusy;
        set => SetProperty(ref _isBusy, value);
    }

    public string FormattedDate => _createdAt.ToLocalTime().ToString("MMM d, yyyy • h:mm tt");

    public string FormattedSize
    {
        get
        {
            if (_sizeBytes <= 0)
                return "—";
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
