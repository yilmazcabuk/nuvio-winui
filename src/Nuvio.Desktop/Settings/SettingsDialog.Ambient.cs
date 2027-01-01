using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Domain.Settings;

namespace Nuvio.Desktop.Settings;

public sealed partial class SettingsDialog
{
    private void InitializeAmbient()
    {
        // Use the same bundled artwork and palette as Guest Home. No network request or
        // global appearance change is needed to audition the unsaved profile draft.
        AmbientPreview.Active = false;
        AmbientPreview.UseDusk();
        AmbientFrame.EffectiveViewportChanged += (_, args) =>
        {
            var viewport = args.EffectiveViewport;
            AmbientPreview.Active = viewport.Height > 0 && viewport.Y + viewport.Height > 0 &&
                viewport.Y < AmbientFrame.ActualHeight;
        };
        AmbientEnabled.Toggled += (_, _) => UpdateAmbientPreview();
        AmbientMotion.Toggled += (_, _) => UpdateAmbientPreview();
        AmbientIntensity.ValueChanged += (_, _) => UpdateAmbientPreview();
        UpdateAmbientPreview();
    }

    private void PopulateAmbient(AmbientSettings value)
    {
        AmbientEnabled.IsOn = value.Enabled;
        AmbientIntensity.Value = value.Intensity;
        AmbientMotion.IsOn = value.Motion;
        AmbientPlayer.IsOn = value.Player;
        AmbientHome.IsOn = value.Home;
        AmbientDetails.IsOn = value.Details;
        AmbientStreams.IsOn = value.Streams;
        AmbientBrowse.IsOn = value.Browse;
        AmbientOther.IsOn = value.Other;
    }

    private AmbientSettings AmbientDraft() => new(
        Enabled: AmbientEnabled.IsOn,
        Intensity: (int)Math.Round(AmbientIntensity.Value),
        Motion: AmbientMotion.IsOn,
        Player: AmbientPlayer.IsOn,
        Home: AmbientHome.IsOn,
        Details: AmbientDetails.IsOn,
        Streams: AmbientStreams.IsOn,
        Browse: AmbientBrowse.IsOn,
        Other: AmbientOther.IsOn);

    private void UpdateAmbientPreview()
    {
        var draft = AmbientDraft();
        AmbientPreview.Preview = draft;
        IntensityValue.Text = (draft.Intensity / 100d).ToString("P0");
        AmbientIntensity.IsEnabled = AmbientMotion.IsEnabled = draft.Enabled;
        AmbientPlayer.IsEnabled = AmbientHome.IsEnabled = AmbientDetails.IsEnabled =
            AmbientStreams.IsEnabled = AmbientBrowse.IsEnabled = AmbientOther.IsEnabled = draft.Enabled;
    }

    private void ArrangeAmbient(double width)
    {
        var scale = DesktopMotion.SystemSettings.TextScaleFactor;
        var wide = width / scale >= 570;
        ArrangeGrid(AmbientLayout, wide);
        ArrangeGrid(AmbientSections, wide);
        AmbientFrame.MinHeight = wide ? 144 : 116;
        var controlsWidth = wide ? (width - 48) / 2 : width - 30;
        var below = controlsWidth / scale < 310;
        Grid.SetRow(AmbientIntensity, below ? 1 : 0);
        Grid.SetColumn(AmbientIntensity, below ? 0 : 2);
        Grid.SetColumnSpan(AmbientIntensity, below ? 3 : 1);
        AmbientIntensity.Width = below ? double.NaN : Math.Clamp(controlsWidth * .4, 112, 184);
    }
}
