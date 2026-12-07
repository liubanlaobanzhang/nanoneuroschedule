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
            MotionHelper.PlaySpringScalePop(checkBox, fromScale: 0.84f, dampingRatio: 0.58f, periodMs: 48);
        }
        if (titleText is not null)
        {
            titleText.Style = Ui.S(doneTitleStyleKey);
        }
        if (rowContainer is not null)
        {
            PlayFadeAnimation(rowContainer, 1.0, 0.65, 180);
        }

        try
        {
            await Task.Delay(180, cts.Token);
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
