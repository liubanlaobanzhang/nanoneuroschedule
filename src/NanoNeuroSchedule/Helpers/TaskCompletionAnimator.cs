using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace NanoNeuroSchedule.Helpers;

public static class TaskCompletionAnimator
{
    private static readonly Dictionary<Guid, CancellationTokenSource> Pending = new();

    public static async void HandleToggle(
        Guid taskId,
        bool isChecked,
        CheckBox? checkBox,
        TextBlock? titleText,
        string normalTitleStyleKey,
        string doneTitleStyleKey,
        UIElement? rowContainer = null)
    {
        var data = App.CurrentApp.DataService;

        if (!isChecked)
        {
            if (Pending.Remove(taskId, out var existing))
            {
                existing.Cancel();
                existing.Dispose();
                App.CurrentApp.SoundService.StopPlayback();
                if (titleText is not null)
                {
                    titleText.Style = Ui.S(normalTitleStyleKey);
                }
                if (rowContainer is not null)
                {
                    rowContainer.Opacity = 1.0;
                }
                return;
            }

            data.ToggleTaskCompleted(taskId, forceValue: false);
            return;
        }

        var task = data.GetTaskById(taskId);
        if (task is null || task.IsCompleted) return;

        if (Pending.Remove(taskId, out var prior))
        {
            prior.Cancel();
            prior.Dispose();
        }

        App.CurrentApp.SoundService.PlayTaskCompleted();

        if (!Ui.AnimationsEnabled)
        {
            data.ToggleTaskCompleted(taskId, forceValue: true, suppressCompletionSound: true);
            return;
        }

        var cts = new CancellationTokenSource();
        Pending[taskId] = cts;

        if (checkBox is not null)
        {
            PlayCheckPopAnimation(checkBox);
        }
        if (titleText is not null)
        {
            titleText.Style = Ui.S(doneTitleStyleKey);
        }
        if (rowContainer is not null)
        {
            PlayFadeAnimation(rowContainer, 1.0, 0.62, 220);
        }

        try
        {
            await Task.Delay(250, cts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (!Pending.TryGetValue(taskId, out var current) || !ReferenceEquals(current, cts) || cts.IsCancellationRequested)
        {
            return;
        }

        Pending.Remove(taskId);
        cts.Dispose();

        data.ToggleTaskCompleted(taskId, forceValue: true, suppressCompletionSound: true);
    }

    private static void PlayCheckPopAnimation(UIElement target)
    {
        if (target.RenderTransform is not CompositeTransform transform)
        {
            transform = new CompositeTransform();
            target.RenderTransform = transform;
            target.RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5);
        }

        var sb = new Storyboard();

        foreach (var prop in new[] { "ScaleX", "ScaleY" })
        {
            var anim = new DoubleAnimationUsingKeyFrames();
            anim.KeyFrames.Add(new DiscreteDoubleKeyFrame { KeyTime = TimeSpan.Zero, Value = 0.84 });
            anim.KeyFrames.Add(new EasingDoubleKeyFrame
            {
                KeyTime = TimeSpan.FromMilliseconds(110),
                Value = 1.16,
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            });
            anim.KeyFrames.Add(new EasingDoubleKeyFrame
            {
                KeyTime = TimeSpan.FromMilliseconds(240),
                Value = 1.0,
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseInOut }
            });

            Storyboard.SetTarget(anim, target);
            Storyboard.SetTargetProperty(anim, $"(UIElement.RenderTransform).(CompositeTransform.{prop})");
            sb.Children.Add(anim);
        }

        sb.Begin();
    }

    private static void PlayFadeAnimation(UIElement target, double from, double to, int durationMs)
    {
        var anim = new DoubleAnimation
        {
            From = from,
            To = to,
            Duration = new Duration(TimeSpan.FromMilliseconds(durationMs)),
            EnableDependentAnimation = false
        };
        Storyboard.SetTarget(anim, target);
        Storyboard.SetTargetProperty(anim, "Opacity");

        var sb = new Storyboard();
        sb.Children.Add(anim);
        sb.Begin();
    }
}
