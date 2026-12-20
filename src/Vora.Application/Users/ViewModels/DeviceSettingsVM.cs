using Vora.Domain.Enums;

namespace Vora.Application.Users.ViewModels;

public class DeviceSettingsVM
{
    public int Bitrate { get; set; }
    public int MaxResolution { get; set; }
    public int SkipBackSeconds { get; set; } = 10;
    public int SkipForwardSeconds { get; set; } = 30;
    public int VolumeStepPercent { get; set; }
    public bool SoundOnClick { get; set; }
    public bool SoundOnNavOpen { get; set; }
    public bool SoundOnMove { get; set; }

    // On unless a request says otherwise, so a save from a form that predates
    // the field leaves the device asking before Back closes the app.
    public bool ConfirmExit { get; set; } = true;
    public bool AutoPlayTrailers { get; set; } = true;
    public ContinueWatchingTiles ContinueWatchingTiles { get; set; } = ContinueWatchingTiles.Posters;
    public bool TitleLogos { get; set; } = true;
}
