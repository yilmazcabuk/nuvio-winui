using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace Nuvio.Desktop.Home;

public sealed partial class HomeView
{
    private const double SelectedPillWidth = 32;
    private CompositionPropertySet? artworkParameters;
    private Storyboard? pagerMotion, outgoingMotion, rotation;
    private bool rotationPaused;
    private float incomingOffset;
    private FeaturedCard? displayedFeature;
    private int pictureVersion;
    private bool palettePending;
    private bool ShowingHome => IsLoaded && !covered && !settingsOpen && active == HomeTab;

    private void RefreshMotion()
    {
        if (!IsLoaded) return;
        if (!DesktopMotion.EffectsEnabled)
        {
            StopPreview();
            StopHomeMotion();
        }
        if (hoveredPoster is { IsLoaded: true }) SetPosterHover(hoveredPoster, true);
        UpdateArtworkMotion();
        UpdateHero();
    }

    private void StopHomeMotion()
    {
        navigationLight.Reset();
        utilityLight.Reset();
        featureLight.Reset();
        pagerLight.Reset();
        StopSelectionMotion();
        SettleResume();
        StopRotation();
        outgoingMotion?.Stop();
        outgoingMotion = null;
        incomingOffset = 0;
        PreviousImage.Source = null;
        pagerMotion?.Stop();
        pagerMotion = null;
    }

    private void UpdateArtworkMotion()
    {
        if (feedMotion == null || Front.ActualHeight <= 0 || Hero.ActualHeight <= 0) return;
        if (artworkParameters == null)
        {
            // Keep the text and gradients attached to the feed. Only the image lags behind
            // the scroll, with no per-frame callbacks to the UI thread.
            ElementCompositionPreview.SetIsTranslationEnabled(BackdropLayer, true);
            var layer = ElementCompositionPreview.GetElementVisual(BackdropLayer);
            var compositor = layer.Compositor;
            ElementCompositionPreview.GetElementVisual(Artwork).Clip = compositor.CreateInsetClip();
            artworkParameters = compositor.CreatePropertySet();
            artworkParameters.InsertScalar("height", 0);
            artworkParameters.InsertScalar("strength", 0);
            const string distance = "Clamp(-feed.Translation.Y, 0.0, layout.height)";
            Follow("Translation.Y", $"Min(60.0, {distance} * 0.16) * layout.strength");
            var scale = $"(1.0 + Min(0.025, {distance} * 0.00006) * layout.strength)";
            Follow("Scale", $"Vector3({scale}, {scale}, 1.0)");

            void Follow(string property, string expression)
            {
                var animation = compositor.CreateExpressionAnimation(expression);
                animation.SetReferenceParameter("feed", feedMotion);
                animation.SetReferenceParameter("layout", artworkParameters);
                layer.StartAnimation(property, animation);
            }
        }
        ElementCompositionPreview.GetElementVisual(BackdropLayer).CenterPoint =
            new((float)Front.ActualWidth / 2, (float)Artwork.Height / 2, 0);
        var wide = Math.Clamp(Front.ActualWidth / Front.ActualHeight * 9 / 16 - 1, 0, 1);
        artworkParameters.InsertScalar("height", (float)Hero.ActualHeight);
        artworkParameters.InsertScalar("strength", DesktopMotion.EffectsEnabled ? (float)(1 - wide) : 0);
    }

    private void SelectFeatured(int index, bool automatic = false)
    {
        if (index == model.SelectedIndex || index >= Dots.Children.Count) return;
        var delta = index - model.SelectedIndex;
        // Choose the nearest copy in the circular pager. Auto-advance always goes forward.
        if (automatic) delta = 1;
        else if (2 * delta >= Dots.Children.Count) delta -= Dots.Children.Count;
        else if (-2 * delta > Dots.Children.Count) delta += Dots.Children.Count;
        // Keep the buttons still. A large monitor shouldn't make the copy slide
        // across half the screen, or expose a bare edge behind the incoming image.
        var direction = Math.Sign(delta) * (FlowDirection == FlowDirection.RightToLeft ? -1 : 1);
        var animate = ShowingHome && DesktopMotion.EffectsEnabled;
        incomingOffset = animate ? direction * Math.Min(28, (float)Front.ActualWidth * .025f) : 0;
        outgoingMotion?.Stop();
        outgoingMotion = null;
        PreviousImage.Source = null;
        if (animate && HeroImage.CopyPictureTo(PreviousImage))
        {
            var motion = outgoingMotion = new Storyboard { FillBehavior = FillBehavior.Stop };
            DesktopMotion.Tween(motion, PreviousImage, "Opacity", 1, 0, DesktopMotion.Slow);
            DesktopMotion.Tween(motion, PreviousOffset, "X", 0, -incomingOffset, DesktopMotion.Slow);
            motion.Completed += (_, _) =>
            {
                if (motion != outgoingMotion) return;
                PreviousImage.Source = null;
                outgoingMotion = null;
            };
            motion.Begin();
        }
        model.Select(index);
        if (animate) DesktopMotion.Reveal(FeatureCopy, DesktopMotion.Normal, offsetX: direction * 14, fadeMillis: DesktopMotion.Fast);
    }

    private void ShowHeroImage(bool ready)
    {
        pictureVersion++;
        palettePending = ready;
        if (!ready)
        {
            HeroGlow.SetArtwork(null);
            UpdateControlAccent();
            return;
        }
        // CoverImage rejects stale decodes. A slow or missing poster must never hold up the text.
        if (ShowingHome) DesktopMotion.Reveal(HeroImage,
            incomingOffset == 0 ? DesktopMotion.Normal : DesktopMotion.Slow, offsetX: incomingOffset);
        incomingOffset = 0;
        if (HeroGlow.Active) SampleHeroPalette();
    }

    private async void SampleHeroPalette()
    {
        if (!palettePending || !IsLoaded) return;
        palettePending = false;
        var version = pictureVersion;
        // Ignore GPU readbacks from an earlier selection, including rapid reversals.
        var palette = await HeroImage.SamplePaletteAsync();
        if (version != pictureVersion || !IsLoaded) return;
        HeroGlow.SetArtwork(palette);
        UpdateControlAccent();
    }

    private void StopRotation()
    {
        if (rotation == null) return;
        rotation.Stop();
        rotation = null;
        rotationPaused = false;
        CompactProgress.Visibility = Visibility.Collapsed;
    }

    private void UpdateRotation()
    {
        var settings = model.Settings.Current;
        if (!ShowingHome || Feed.VerticalOffset >= Hero.ActualHeight / 2 || !settings.CanRotate(DesktopMotion.EffectsEnabled) ||
            Dots.Children.Count < 2 || model.SelectedIndex >= Dots.Children.Count)
        {
            StopRotation();
            return;
        }

        var interval = TimeSpan.FromSeconds(settings.RotationSeconds);
        if (rotation != null && rotation.Duration.TimeSpan != interval) StopRotation();
        rotation ??= StartRotation(interval);
        var pause = reading || readingPager ||
            FocusManager.GetFocusedElement(XamlRoot) is Button { FocusState: FocusState.Keyboard };
        if (pause == rotationPaused) return;
        rotationPaused = pause;
        if (pause) rotation.Pause();
        else rotation.Resume();
    }

    private Storyboard StartRotation(TimeSpan interval)
    {
        // Both layouts share one clock. Slide the rounded fill inside its track so the
        // buttons never move, even when switching layouts partway through a slide.
        var pill = (Border)((ChoiceButton)Dots.Children[model.SelectedIndex]).Content;
        var clock = new Storyboard { Duration = interval };
        Fill((TranslateTransform)pill.Child.RenderTransform, SelectedPillWidth - pill.Height);
        Fill(CompactFillOffset, CompactProgress.Width - CompactProgress.Height);
        CompactProgress.Visibility = Visibility.Visible;
        clock.Completed += (_, _) =>
        {
            if (rotation != clock) return;
            if (rotationPaused || !model.Settings.Current.CanRotate(DesktopMotion.EffectsEnabled)) StopRotation();
            else SelectFeatured((model.SelectedIndex + 1) % Dots.Children.Count, automatic: true);
        };
        clock.Begin();
        return clock;

        void Fill(TranslateTransform offset, double distance)
        {
            var fill = new DoubleAnimation { From = -distance, To = 0, Duration = interval };
            Storyboard.SetTarget(fill, offset);
            Storyboard.SetTargetProperty(fill, "X");
            clock.Children.Add(fill);
        }
    }

    private void UpdatePager()
    {
        var featured = model.Featured;
        if (displayedFeature == null && featured != null && ShowingHome)
        {
            DesktopMotion.Reveal(HeroInfo);
            // A late hero must not fade out checkpoints that are already on screen.
            if (model.HasRecent != Visibility.Visible && model.HasUpcoming != Visibility.Visible)
                DesktopMotion.Reveal(Shelves);
        }
        if (displayedFeature != featured) StopRotation();
        displayedFeature = featured;
        var transition = new Storyboard { FillBehavior = FillBehavior.Stop };
        var contrast = Nuvio.Desktop.Settings.ProfileAppearance.Contrast.HighContrast;
        for (var index = 0; index < Dots.Children.Count; index++)
        {
            var dot = (ChoiceButton)Dots.Children[index];
            var pill = (Border)dot.Content;
            var selected = model.SelectedIndex == index;
            var width = selected ? SelectedPillWidth : 8;
            var opacity = selected || contrast ? 1 : .46;
            pill.Background = Brush(selected && !contrast ? "CinematicEdge" : "PrimaryText");
            ((Border)pill.Child).Background = selected && !contrast ? Brush("CinematicAccent") : null;
            if (ShowingHome && DesktopMotion.EffectsEnabled && pill.ActualWidth > 0 && pill.ActualWidth != width)
            {
                DesktopMotion.Tween(transition, pill, "Width", pill.ActualWidth, width, DesktopMotion.Normal, dependent: true);
                DesktopMotion.Tween(transition, pill, "Opacity", pill.Opacity, opacity, DesktopMotion.Fast);
            }
            pill.Width = width;
            pill.Opacity = opacity;
            dot.SetSelection(selected, model.Shelf[index].Name);
        }
        pagerMotion?.Stop();
        pagerMotion = null;
        if (transition.Children.Count == 0) return;
        pagerMotion = transition;
        transition.Begin();
    }
}
