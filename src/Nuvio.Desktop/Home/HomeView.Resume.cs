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
            motion?.Stop();
            ResumePanel.Visibility = Visibility.Collapsed;
        }
    }

    private void AnimateResume(bool show)
    {
        var offset = ResumeOffset.Y;
        motion?.Stop();
        if (!DesktopMotion.Enabled)
        {
            ResumeOffset.Y = 0;
            if (!show) ResumePanel.Visibility = Visibility.Collapsed;
            return;
        }

        var transition = motion = new Storyboard { FillBehavior = FillBehavior.Stop };
        var duration = show ? DesktopMotion.Slow : offset > 0 ? DesktopMotion.Normal : 300;
        var distance = Math.Max(160, ResumePanel.ActualHeight + 24);
        ResumeOffset.Y = 0;
        DesktopMotion.Tween(transition, ResumeOffset, "Y", show ? distance : offset,
            show ? 0 : Math.Max(offset, distance), duration, spline: DesktopMotion.FastOutSlowIn());
        DesktopMotion.Tween(transition, ResumePanel, "Opacity", show ? 0 : 1, show ? 1 : 0,
            duration, spline: DesktopMotion.FastOutSlowIn());
        transition.Completed += (_, _) =>
        {
            if (motion != transition) return;
            motion = null;
            if (!show) ResumePanel.Visibility = Visibility.Collapsed;
        };
        transition.Begin();
    }

    private void DragResume(object sender, ManipulationDeltaRoutedEventArgs args)
    {
        motion?.Stop();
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
            if (offset > 0 && DesktopMotion.Enabled)
            {
                motion = new Storyboard { FillBehavior = FillBehavior.Stop };
                DesktopMotion.Tween(motion, ResumeOffset, "Y", offset, 0, DesktopMotion.Fast, spline: DesktopMotion.FastOutSlowIn());
                motion.Begin();
            }
        }
        args.Handled = true;
    }
}
