using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace NanoNeuroSchedule.Helpers;

/// <summary>
/// Implements the NanoNeuro「Calm」v2 task completion sequence:
/// 1. Circle fill (160ms) + responsive spring check pop
/// 2. Tick draw (200ms, 80ms delay) + complete.wav sound
/// 3. Strikethrough (240ms) + subtle dim
/// 4. 800ms dwell (double-click guard: unchecking during dwell cancels cleanly)
/// 5. Gentle collapse -> commit to DataService -> raise Undo Toast (5s)
/// Under reduced motion: immediate commit + sound + Undo Toast (no dwell/scale/collapse).
/// </summary>
public static class TaskCompletionAnimator
{
    private const int CompletionFillMs = 160;
    private const int CompletionTickDelayMs = 80;
    private const int CompletionStrikeMs = 240;
    private const int CompletionDwellMs = 800;

    private static readonly Dictionary<Guid, CancellationTokenSource> Pending = new();

    /// <summary>
    /// Fired when a task completion is committed so MainWindow can show the 5s Undo Toast.
    /// </summary>
    public static event Action<Guid, string>? TaskCompletedForUndo;

    public static bool IsPendingCompletion(Guid taskId) => Pending.ContainsKey(taskId);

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
                    titleText.Opacity = 1.0;
                }
                if (rowContainer is not null)
                {
                    rowContainer.Opacity = 1.0;
                    if (rowContainer.RenderTransform is CompositeTransform ct)
                    {
                        ct.ScaleY = 1.0;
                    }
                }
                return;
            }

            data.ToggleTaskCompleted(taskId, forceValue: false);
            return;
        }

        var task = data.GetTaskById(taskId);
        if (task is null || task.IsCompleted) return;

        // Double-click guard: if already dwelling, ignore duplicate check
        if (Pending.ContainsKey(taskId)) return;

        var taskTitle = task.Title;

        if (!Ui.AnimationsEnabled)
        {
            App.CurrentApp.SoundService.PlayComplete();
            data.ToggleTaskCompleted(taskId, forceValue: true, suppressCompletionSound: true);
            TaskCompletedForUndo?.Invoke(taskId, taskTitle);
            return;
        }

        var cts = new CancellationTokenSource();
        Pending[taskId] = cts;

        try
        {
            // Step 1: Circle fill (160ms) + responsive spring check pop
            if (checkBox is not null)
            {
                PlayResponsiveCheckPop(checkBox);
            }

            // Step 2: Tick draw (80ms delay) + complete sound
            await Task.Delay(CompletionTickDelayMs, cts.Token);
            App.CurrentApp.SoundService.PlayComplete();

            // Step 3: Strikethrough (after remaining fill time)
            await Task.Delay(CompletionFillMs - CompletionTickDelayMs, cts.Token);
            if (titleText is not null)
            {
                titleText.Style = Ui.S(doneTitleStyleKey);
                PlayOpacityStep(titleText, 1.0, 0.72, CompletionStrikeMs);
            }
            if (rowContainer is not null)
            {
                PlayOpacityStep(rowContainer, 1.0, 0.78, CompletionStrikeMs);
            }

            // Step 4: 800ms dwell so the user sees the completed state and can cancel on misclick
            await Task.Delay(CompletionDwellMs, cts.Token);

            if (!Pending.TryGetValue(taskId, out var current) || !ReferenceEquals(current, cts) || cts.IsCancellationRequested)
            {
                return;
            }

            // Step 5: Gentle collapse before committing DataService (which triggers rebuild)
            if (rowContainer is FrameworkElement fe)
            {
                var collapseTcs = new TaskCompletionSource<bool>();
                MotionHelper.PlayRowCollapse(fe, () => collapseTcs.TrySetResult(true));
                await Task.WhenAny(collapseTcs.Task, Task.Delay(260, cts.Token));
            }

            if (!Pending.TryGetValue(taskId, out current) || !ReferenceEquals(current, cts) || cts.IsCancellationRequested)
            {
                return;
            }

            Pending.Remove(taskId);
            cts.Dispose();

            data.ToggleTaskCompleted(taskId, forceValue: true, suppressCompletionSound: true);
            TaskCompletedForUndo?.Invoke(taskId, taskTitle);
        }
        catch (OperationCanceledException)
        {
            // Cancelled cleanly by unchecking during dwell
        }
    }

    private static void PlayResponsiveCheckPop(UIElement target)
    {
        if (target.RenderTransform is not CompositeTransform transform)
        {
            target.ScaleTransition = null;
            transform = new CompositeTransform();
            target.RenderTransform = transform;
            target.RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5);
        }

        var sb = new Storyboard();
        foreach (var prop in new[] { "ScaleX", "ScaleY" })
        {
            var anim = new DoubleAnimationUsingKeyFrames();
            anim.KeyFrames.Add(new DiscreteDoubleKeyFrame { KeyTime = TimeSpan.Zero, Value = 0.88 });
            anim.KeyFrames.Add(new EasingDoubleKeyFrame
            {
                KeyTime = TimeSpan.FromMilliseconds(100),
                Value = 1.12,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
            anim.KeyFrames.Add(new EasingDoubleKeyFrame
            {
                KeyTime = TimeSpan.FromMilliseconds(240),
                Value = 1.0,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
            });

            Storyboard.SetTarget(anim, target);
            Storyboard.SetTargetProperty(anim, $"(UIElement.RenderTransform).(CompositeTransform.{prop})");
            sb.Children.Add(anim);
        }
        sb.Begin();
    }

    private static void PlayOpacityStep(UIElement target, double from, double to, int durationMs)
    {
        var anim = new DoubleAnimation
        {
            From = from,
            To = to,
            Duration = new Duration(TimeSpan.FromMilliseconds(durationMs)),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(anim, target);
        Storyboard.SetTargetProperty(anim, "Opacity");

        var sb = new Storyboard();
        sb.Children.Add(anim);
        sb.Begin();
    }
}
