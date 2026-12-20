namespace Rentier.Application.DTOs;

public enum UpdateState
{
    /// <summary>No update activity. Initial state on app launch.</summary>
    Idle,

    Checking,

    /// <summary>A newer version is available and the user has been notified.</summary>
    UpdateAvailable,

    Downloading,

    Downloaded,

    Error,

    /// <summary>The user dismissed the update notification for this session.</summary>
    Dismissed,
}
