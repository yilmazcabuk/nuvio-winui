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
        if (!preferences.AnimationsEnabled)
        {
            ResumeOffset.Y = 0;
            if (!show) ResumePanel.Visibility = Visibility.Collapsed;
            return;
        }

        var transition = motion = new Storyboard();
        var duration = new Duration(TimeSpan.FromMilliseconds(show ? 400 : 300));
        Add(ResumeOffset, "Y", show ? 160 : offset, show ? 0 : 160);
        Add(ResumePanel, "Opacity", show ? 0 : 1, show ? 1 : 0);
        if (!show) transition.Completed += (_, _) => ResumePanel.Visibility = Visibility.Collapsed;
        transition.Begin();

        void Add(DependencyObject target, string property, double from, double to)
        {
            var animation = new DoubleAnimation
            {
                From = from, To = to, Duration = duration,
                EasingFunction = new CubicEase { EasingMode = show ? EasingMode.EaseOut : EasingMode.EaseIn }
            };
            Storyboard.SetTarget(animation, target);
            Storyboard.SetTargetProperty(animation, property);
            transition.Children.Add(animation);
        }
    }

    private void DragResume(object sender, ManipulationDeltaRoutedEventArgs args)
    {
        motion?.Stop();
        ResumeOffset.Y = Math.Max(0, args.Cumulative.Translation.Y);
        args.Handled = true;
    }

    private void ReleaseResume(object sender, ManipulationCompletedRoutedEventArgs args)
    {
        if (ResumeOffset.Y > 80) DismissResume(animate: true);
        else ResumeOffset.Y = 0;
        args.Handled = true;
    }
}
