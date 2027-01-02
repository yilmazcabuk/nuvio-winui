using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;
using Nuvio.Application.Library;
using Nuvio.Application.Playback;

namespace Nuvio.Desktop.Home;

public sealed partial class HomeView
{
    private ResumeTarget? resumeTarget;
    private readonly DispatcherTimer resumeTimeout = new() { Interval = TimeSpan.FromSeconds(15) };
    private Storyboard? motion;
    private bool resumeLeaving;

    internal event Action<LibraryEntry>? ResumeRequested;

    internal void OfferResume(ResumeTarget? target)
    {
        if (target == null || covered || settingsOpen || !ReferenceEquals(active, HomeTab)) return;
        resumeTarget = target;
        resumeTimeout.Tick += ExpireResume;
        resumeTimeout.Start();
        model.ContinuationChanged += CheckResume;
        CheckResume(null);
    }

    private void CheckResume(string? id)
    {
        if (resumeTarget == null || id != null && id != resumeTarget.Identity.ContentId) return;
        var entry = model.ResumeEntry(resumeTarget);
        if (entry == null)
        {
            // A completed episode can acquire a released successor while the initial row loads.
            ResumePanel.Visibility = Visibility.Collapsed;
            return;
        }
        ResumePanel.DataContext = new TitleCard(entry);
        if (ResumePanel.Visibility == Visibility.Visible) return;
        ResumePanel.Visibility = Visibility.Visible;
        ResumePanel.IsHitTestVisible = true;
        AnimateResume(show: true);
    }

    private void ResumePlayback(object sender, RoutedEventArgs args)
    {
        var entry = resumeTarget == null ? null : model.ResumeEntry(resumeTarget);
        DismissResume();
        if (entry != null) ResumeRequested?.Invoke(entry);
    }

    private void DismissOutsideResume(object sender, PointerRoutedEventArgs args)
    {
        if (ResumePanel.Visibility != Visibility.Visible || resumeTarget == null) return;
        var point = args.GetCurrentPoint(ResumePanel).Position;
        if (point.X < 0 || point.Y < 0 || point.X >= ResumePanel.ActualWidth || point.Y >= ResumePanel.ActualHeight)
            DismissResume(animate: true);
    }

    private void ExpireResume(object? sender, object args) => DismissResume(animate: true);

    private void DismissResume(bool animate = false)
    {
        if (resumeTarget == null) return;
        resumeTarget = null;
        model.ContinuationChanged -= CheckResume;
        resumeTimeout.Stop();
        resumeTimeout.Tick -= ExpireResume;
        ResumePanel.IsHitTestVisible = false;
        if (animate && ResumePanel.Visibility == Visibility.Visible) AnimateResume(show: false);
        else
        {
            SettleResume();
            ResumePanel.Visibility = Visibility.Collapsed;
        }
    }

    private void SettleResume()
    {
        motion?.Stop();
        motion = null;
        ResumeOffset.Y = 0;
        if (resumeLeaving) ResumePanel.Visibility = Visibility.Collapsed;
        resumeLeaving = false;
    }

    private void AnimateResume(bool show)
    {
        var offset = ResumeOffset.Y;
        var opacity = ResumePanel.Opacity;
        resumeLeaving = !show;
        if (!DesktopMotion.EffectsEnabled) { SettleResume(); return; }

        motion?.Stop();
        var transition = motion = new Storyboard { FillBehavior = FillBehavior.Stop };
        var duration = show ? DesktopMotion.Normal : DesktopMotion.Fast;
        ResumeOffset.Y = 0;
        DesktopMotion.Tween(transition, ResumeOffset, "Y", show ? 16 : offset, show ? 0 : offset + 12, duration);
        DesktopMotion.Tween(transition, ResumePanel, "Opacity", show ? 0 : opacity, show ? 1 : 0, DesktopMotion.Fast);
        transition.Completed += (_, _) =>
        {
            if (motion != transition) return;
            SettleResume();
        };
        transition.Begin();
    }

    private void DragResume(object sender, ManipulationDeltaRoutedEventArgs args)
    {
        SettleResume();
        ResumeOffset.Y = Math.Max(0, args.Cumulative.Translation.Y);
        args.Handled = true;
    }

    private void ReleaseResume(object sender, ManipulationCompletedRoutedEventArgs args)
    {
        var offset = ResumeOffset.Y;
        if (offset > 80) DismissResume(animate: true);
        else
        {
            ResumeOffset.Y = 0;
            if (offset > 0 && DesktopMotion.EffectsEnabled)
            {
                var snap = motion = new Storyboard { FillBehavior = FillBehavior.Stop };
                DesktopMotion.Tween(snap, ResumeOffset, "Y", offset, 0, DesktopMotion.Fast, spline: DesktopMotion.FastOutSlowIn());
                snap.Completed += (_, _) => { if (motion == snap) motion = null; };
                snap.Begin();
            }
        }
        args.Handled = true;
    }
}
