using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;

namespace NanoNeuroSchedule.Helpers;

/// <summary>
/// Centralized NanoNeuro「Calm」v2 motion helpers:
/// - Springs: gentle (dampingRatio 0.9, period 0.32s), responsive (0.8, 0.24s), soft (1.0, 0.44s)
/// - Easing: standard (0.2,0,0,1), decelerate (0,0,0,1), accelerate (0.3,0,1,1)
/// - Reduced motion: respects UISettings.AnimationsEnabled (<=120ms opacity only when disabled)
/// </summary>
public static class MotionHelper
{
    public const int FastMs = 120;
    public const int NormalMs = 200;
    public const int FadeThroughOutMs = 90;
    public const int FadeThroughInMs = 210;
    public const int ShakeMs = 360;
    public const int BreathingHalfCycleMs = 3000;
    public const float PressScale = 0.97f;
    public const float DragLiftScale = 1.03f;

    public static SpringVector3NaturalMotionAnimation CreateGentleSpring(Compositor compositor)
    {
        var spring = compositor.CreateSpringVector3Animation();
        spring.DampingRatio = 0.9f;
        spring.Period = TimeSpan.FromSeconds(0.32);
        return spring;
    }

    public static SpringVector3NaturalMotionAnimation CreateResponsiveSpring(Compositor compositor)
    {
        var spring = compositor.CreateSpringVector3Animation();
        spring.DampingRatio = 0.8f;
        spring.Period = TimeSpan.FromSeconds(0.24);
        return spring;
    }

    public static SpringVector3NaturalMotionAnimation CreateSoftSpring(Compositor compositor)
    {
        var spring = compositor.CreateSpringVector3Animation();
        spring.DampingRatio = 1.0f;
        spring.Period = TimeSpan.FromSeconds(0.44);
        return spring;
    }

    public static CubicBezierEasingFunction CreateStandardEase(Compositor compositor) =>
        compositor.CreateCubicBezierEasingFunction(new Vector2(0.2f, 0.0f), new Vector2(0.0f, 1.0f));

    public static CubicBezierEasingFunction CreateDecelerateEase(Compositor compositor) =>
        compositor.CreateCubicBezierEasingFunction(new Vector2(0.0f, 0.0f), new Vector2(0.0f, 1.0f));

    public static CubicBezierEasingFunction CreateAccelerateEase(Compositor compositor) =>
        compositor.CreateCubicBezierEasingFunction(new Vector2(0.3f, 0.0f), new Vector2(1.0f, 1.0f));

    /// <summary>
    /// Tab switch fade-through: 90ms fade out (accelerate) -> swap -> 210ms fade in (decelerate).
    /// Pure opacity, no translation. Reduced motion: <=120ms opacity only.
    /// </summary>
    public static void PlayFadeThrough(FrameworkElement element, Action swapContent)
    {
        var state = GetState(element);
        int token = ++state.SlideToken;
        state.SlideStoryboard?.Stop();
        state.SlideStoryboard = null;

        if (!Ui.AnimationsEnabled)
        {
            swapContent();
            element.Opacity = 0.0;
            var quickIn = new DoubleAnimation
            {
                From = 0.0,
                To = 1.0,
                Duration = TimeSpan.FromMilliseconds(100)
            };
            Storyboard.SetTarget(quickIn, element);
            Storyboard.SetTargetProperty(quickIn, "Opacity");
            var quickSb = new Storyboard();
            quickSb.Children.Add(quickIn);
            quickSb.Completed += (_, _) =>
            {
                if (token != state.SlideToken) return;
                element.Opacity = 1.0;
                state.SlideStoryboard = null;
            };
            state.SlideStoryboard = quickSb;
            quickSb.Begin();
            return;
        }

        var fadeOut = new DoubleAnimation
        {
            From = element.Opacity,
            To = 0.0,
            Duration = TimeSpan.FromMilliseconds(FadeThroughOutMs),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        Storyboard.SetTarget(fadeOut, element);
        Storyboard.SetTargetProperty(fadeOut, "Opacity");

        var outSb = new Storyboard();
        outSb.Children.Add(fadeOut);
        outSb.Completed += (_, _) =>
        {
            if (token != state.SlideToken) return;
            swapContent();
            element.Opacity = 0.0;

            var fadeIn = new DoubleAnimation
            {
                From = 0.0,
                To = 1.0,
                Duration = TimeSpan.FromMilliseconds(FadeThroughInMs),
                EasingFunction = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 4.0 }
            };
            Storyboard.SetTarget(fadeIn, element);
            Storyboard.SetTargetProperty(fadeIn, "Opacity");

            var inSb = new Storyboard();
            inSb.Children.Add(fadeIn);
            inSb.Completed += (_, _) =>
            {
                if (token != state.SlideToken) return;
                element.Opacity = 1.0;
                state.SlideStoryboard = null;
            };
            state.SlideStoryboard = inSb;
            inSb.Begin();
        };
        state.SlideStoryboard = outSb;
        outSb.Begin();
    }

    /// <summary>
    /// Soft spring entrance (440ms critically damped) for drawers, overlays, and unlock cards.
    /// Reduced motion: <=120ms opacity fade only.
    /// </summary>
    public static void PlaySoftSlideFadeIn(FrameworkElement element, double offsetX = 0, double offsetY = 0, Action? onCompleted = null)
    {
        if (!Ui.AnimationsEnabled)
        {
            PlayOpacityFadeIn(element, 110, onCompleted);
            return;
        }
        PlaySlideFadeIn(element, offsetX: offsetX, offsetY: offsetY, durationMs: 360, fromOpacity: 0.0, onCompleted: onCompleted);
    }

    /// <summary>
    /// Gentle spring entrance (320ms) for Toast, week paging, and layout transitions.
    /// Reduced motion: <=120ms opacity fade only.
    /// </summary>
    public static void PlayGentleSlideFadeIn(FrameworkElement element, double offsetX = 0, double offsetY = 0, Action? onCompleted = null)
    {
        if (!Ui.AnimationsEnabled)
        {
            PlayOpacityFadeIn(element, 110, onCompleted);
            return;
        }
        PlaySlideFadeIn(element, offsetX: offsetX, offsetY: offsetY, durationMs: 280, fromOpacity: 0.0, onCompleted: onCompleted);
    }

    public static void PlayOpacityFadeIn(FrameworkElement element, int durationMs = 110, Action? onCompleted = null)
    {
        var state = GetState(element);
        int token = ++state.SlideToken;
        state.SlideStoryboard?.Stop();
        state.SlideStoryboard = null;

        element.Opacity = 0.0;
        var anim = new DoubleAnimation
        {
            From = 0.0,
            To = 1.0,
            Duration = TimeSpan.FromMilliseconds(Math.Min(durationMs, FastMs))
        };
        Storyboard.SetTarget(anim, element);
        Storyboard.SetTargetProperty(anim, "Opacity");

        var sb = new Storyboard();
        sb.Children.Add(anim);
        sb.Completed += (_, _) =>
        {
            if (token != state.SlideToken) return;
            element.Opacity = 1.0;
            state.SlideStoryboard = null;
            onCompleted?.Invoke();
        };
        state.SlideStoryboard = sb;
        RunWhenReady(element, () => token == state.SlideToken, () => sb.Begin());
    }

    /// <summary>
    /// Error shake: translateX [0, -8, 8, -6, 6, -3, 0] over 360ms.
    /// Disabled under reduced motion.
    /// </summary>
    public static void PlayErrorShake(FrameworkElement element)
    {
        if (!Ui.AnimationsEnabled) return;

        var state = GetState(element);
        int token = ++state.TranslateToken;
        state.TranslateStoryboard?.Stop();
        state.TranslateStoryboard = null;

        var anim = new DoubleAnimationUsingKeyFrames();
        double[] keyframes = [0, -8, 8, -6, 6, -3, 0];
        double stepMs = ShakeMs / (double)(keyframes.Length - 1);
        anim.KeyFrames.Add(new DiscreteDoubleKeyFrame { KeyTime = TimeSpan.Zero, Value = 0 });
        for (int i = 1; i < keyframes.Length; i++)
        {
            anim.KeyFrames.Add(new EasingDoubleKeyFrame
            {
                KeyTime = TimeSpan.FromMilliseconds(Math.Round(i * stepMs)),
                Value = keyframes[i],
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            });
        }

        if (element.RenderTransform is TranslateTransform existingTt)
        {
            existingTt.X = 0;
            Storyboard.SetTarget(anim, element);
            Storyboard.SetTargetProperty(anim, "(UIElement.RenderTransform).(TranslateTransform.X)");
        }
        else
        {
            var ct = EnsureCompositeTransform(element, new Point(0.5, 0.5));
            if (ct is null) return;
            ct.TranslateX = 0;
            Storyboard.SetTarget(anim, element);
            Storyboard.SetTargetProperty(anim, "(UIElement.RenderTransform).(CompositeTransform.TranslateX)");
        }

        var sb = new Storyboard();
        sb.Children.Add(anim);
        sb.Completed += (_, _) =>
        {
            if (token != state.TranslateToken) return;
            if (element.RenderTransform is TranslateTransform tt) tt.X = 0;
            else if (element.RenderTransform is CompositeTransform ct2) ct2.TranslateX = 0;
            state.TranslateStoryboard = null;
        };
        state.TranslateStoryboard = sb;
        sb.Begin();
    }

    /// <summary>
    /// Calm v2 Focus Breathing Ring: 6s sine cycle, opacity 0.85 <-> 1.0, scale 1.0 <-> 1.015.
    /// Disabled under reduced motion.
    /// </summary>
    public static Storyboard StartBreathingRing(FrameworkElement target)
    {
        if (!Ui.AnimationsEnabled)
        {
            target.Opacity = 1.0;
            if (target.RenderTransform is CompositeTransform resetCt)
            {
                resetCt.ScaleX = 1.0;
                resetCt.ScaleY = 1.0;
            }
            return new Storyboard();
        }

        var ct = EnsureCompositeTransform(target, new Point(0.5, 0.5));
        var halfCycle = TimeSpan.FromMilliseconds(BreathingHalfCycleMs);
        var sine = new SineEase { EasingMode = EasingMode.EaseInOut };

        var sb = new Storyboard();

        var opacityAnim = new DoubleAnimation
        {
            From = 1.0,
            To = 0.85,
            Duration = halfCycle,
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = sine
        };
        Storyboard.SetTarget(opacityAnim, target);
        Storyboard.SetTargetProperty(opacityAnim, "Opacity");
        sb.Children.Add(opacityAnim);

        if (ct is not null)
        {
            var sx = new DoubleAnimation
            {
                From = 1.0,
                To = 1.015,
                Duration = halfCycle,
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = sine
            };
            Storyboard.SetTarget(sx, target);
            Storyboard.SetTargetProperty(sx, "(UIElement.RenderTransform).(CompositeTransform.ScaleX)");
            sb.Children.Add(sx);

            var sy = new DoubleAnimation
            {
                From = 1.0,
                To = 1.015,
                Duration = halfCycle,
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = sine
            };
            Storyboard.SetTarget(sy, target);
            Storyboard.SetTargetProperty(sy, "(UIElement.RenderTransform).(CompositeTransform.ScaleY)");
            sb.Children.Add(sy);
        }

        if (!target.IsLoaded)
        {
            void OnLoaded(object _, RoutedEventArgs __)
            {
                target.Loaded -= OnLoaded;
                if (target.IsLoaded) sb.Begin();
            }
            target.Loaded += OnLoaded;
        }
        else
        {
            sb.Begin();
        }

        return sb;
    }

    /// <summary>
    /// Stops a breathing ring storyboard and resets opacity/scale cleanly.
    /// </summary>
    public static void StopBreathingRing(FrameworkElement target, Storyboard? sb)
    {
        sb?.Stop();
        target.Opacity = 1.0;
        if (target.RenderTransform is CompositeTransform ct)
        {
            ct.ScaleX = 1.0;
            ct.ScaleY = 1.0;
        }
    }

    /// <summary>
    /// Collapses a completed task row smoothly before committing to DataService.
    /// </summary>
    public static void PlayRowCollapse(FrameworkElement element, Action? onCompleted = null)
    {
        if (!Ui.AnimationsEnabled)
        {
            onCompleted?.Invoke();
            return;
        }

        var ct = EnsureCompositeTransform(element, new Point(0.5, 0.0));
        var duration = TimeSpan.FromMilliseconds(220);
        var ease = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 3.5 };
        var sb = new Storyboard();

        var fade = new DoubleAnimation
        {
            From = element.Opacity,
            To = 0.0,
            Duration = duration,
            EasingFunction = ease
        };
        Storyboard.SetTarget(fade, element);
        Storyboard.SetTargetProperty(fade, "Opacity");
        sb.Children.Add(fade);

        if (ct is not null)
        {
            var sy = new DoubleAnimation
            {
                From = ct.ScaleY,
                To = 0.72,
                Duration = duration,
                EasingFunction = ease
            };
            Storyboard.SetTarget(sy, element);
            Storyboard.SetTargetProperty(sy, "(UIElement.RenderTransform).(CompositeTransform.ScaleY)");
            sb.Children.Add(sy);
        }

        sb.Completed += (_, _) => onCompleted?.Invoke();
        sb.Begin();
    }
    private sealed class ElementMotionState
    {
        public bool PressAttached;
        public bool IsPressed;
        public int ScaleToken;
        public int RotationToken;
        public int SlideToken;
        public int TranslateToken;
        public int ValueToken;
        public Storyboard? ScaleStoryboard;
        public Storyboard? RotationStoryboard;
        public Storyboard? SlideStoryboard;
        public Storyboard? TranslateStoryboard;
        public Storyboard? ValueStoryboard;
    }

    private static readonly ConditionalWeakTable<UIElement, ElementMotionState> _states = new();

    private static ElementMotionState GetState(UIElement element) =>
        _states.GetOrCreateValue(element);

    public static void StopAnimations(UIElement element)
    {
        if (!_states.TryGetValue(element, out var state)) return;
        state.ScaleToken++;
        state.RotationToken++;
        state.SlideToken++;
        state.TranslateToken++;
        state.ValueToken++;
        state.ScaleStoryboard?.Stop();
        state.ScaleStoryboard = null;
        state.RotationStoryboard?.Stop();
        state.RotationStoryboard = null;
        state.SlideStoryboard?.Stop();
        state.SlideStoryboard = null;
        state.TranslateStoryboard?.Stop();
        state.TranslateStoryboard = null;
        state.ValueStoryboard?.Stop();
        state.ValueStoryboard = null;
    }

    public static BrushTransition? CreateBrushTransition(int ms = 120) =>
        Ui.AnimationsEnabled ? new BrushTransition { Duration = TimeSpan.FromMilliseconds(ms) } : null;

    public static ScalarTransition? CreateOpacityTransition(int ms = 140) =>
        Ui.AnimationsEnabled ? new ScalarTransition { Duration = TimeSpan.FromMilliseconds(ms) } : null;

    /// <summary>
    /// Attaches tactile press scale feedback to buttons, cards, and navigation items.
    /// Uses handledEventsToo: true so controls like Button/ToggleButton/NavigationViewItem
    /// that mark pointer events Handled still animate reliably.
    /// </summary>
    public static void AttachPressFeedback(FrameworkElement element, float pressedScale = 0.97f)
    {
        var state = GetState(element);
        if (state.PressAttached) return;
        state.PressAttached = true;

        void AnimatePressScale(double targetScale, int durationMs)
        {
            if (Math.Abs(targetScale - 1.0) < 0.0001 && element.RenderTransform is null)
            {
                state.ScaleToken++;
                state.ScaleStoryboard?.Stop();
                state.ScaleStoryboard = null;
                return;
            }

            if (!Ui.AnimationsEnabled)
            {
                state.ScaleToken++;
                state.ScaleStoryboard?.Stop();
                state.ScaleStoryboard = null;
                if (element.RenderTransform is CompositeTransform resetCt)
                {
                    resetCt.ScaleX = 1.0;
                    resetCt.ScaleY = 1.0;
                }
                return;
            }

            AnimateScaleInternal(element, state, targetScale, durationMs);
        }

        void OnPressed(object _, PointerRoutedEventArgs e)
        {
            if (!element.IsHitTestVisible) return;
            if (element is Control ctrl && !ctrl.IsEnabled) return;
            if (element is not ButtonBase &&
                element is not NavigationViewItem &&
                TaskRowFactory.IsInsideButtonBase(e.OriginalSource as DependencyObject, element))
            {
                return;
            }
            var pt = e.GetCurrentPoint(element);
            if (!pt.Properties.IsLeftButtonPressed) return;
            state.IsPressed = true;
            AnimatePressScale(pressedScale, 80);
        }

        void OnReleased(object _, PointerRoutedEventArgs __)
        {
            if (!state.IsPressed) return;
            state.IsPressed = false;
            AnimatePressScale(1.0, 160);
        }

        element.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnPressed), handledEventsToo: true);
        element.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(OnReleased), handledEventsToo: true);
        element.AddHandler(UIElement.PointerExitedEvent, new PointerEventHandler(OnReleased), handledEventsToo: true);
        element.AddHandler(UIElement.PointerCanceledEvent, new PointerEventHandler(OnReleased), handledEventsToo: true);
        element.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler(OnReleased), handledEventsToo: true);

        AttachHoverTransition(element);
    }

    /// <summary>
    /// Ensures the element's hover surface (template ContentPresenter / HoverLayer / LayoutRoot)
    /// carries a 120ms <see cref="BrushTransition"/> so background changes cross-fade instead of
    /// snapping. Deferred until the control template has been applied, which is why dynamically
    /// created buttons previously missed the transition.
    /// </summary>
    public static void AttachHoverTransition(FrameworkElement element)
    {
        void Apply()
        {
            if (CreateBrushTransition(120) is not null)
            {
                ApplyHoverBackgroundTransitionToControl(element);
            }
        }

        if (element.IsLoaded)
        {
            Apply();
            return;
        }

        void OnLoaded(object _, RoutedEventArgs __)
        {
            element.Loaded -= OnLoaded;
            Apply();
        }

        element.Loaded += OnLoaded;
    }

    /// <summary>
    /// Walks the visual tree under <paramref name="root"/> and attaches press feedback
    /// and 120ms hover background transitions to standard buttons and NavigationViewItems.
    /// </summary>
    public static void AttachButtonPressFeedbackToTree(DependencyObject root, bool forceRefreshTransitions = false)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if ((child is ButtonBase btn && btn is not CheckBox and not RadioButton and not RepeatButton)
                || child is NavigationViewItem)
            {
                var fe = (FrameworkElement)child;
                var state = GetState(fe);
                bool wasAttached = state.PressAttached;
                if (!wasAttached)
                {
                    AttachPressFeedback(fe, 0.97f);
                }
                if (forceRefreshTransitions)
                {
                    ApplyHoverBackgroundTransitionToControl(fe, forceReplace: true);
                }
            }
            AttachButtonPressFeedbackToTree(child, forceRefreshTransitions);
        }
    }

    private static void ApplyHoverBackgroundTransitionToControl(FrameworkElement control, bool forceReplace = false)
    {
        var transition = CreateBrushTransition(120);
        int count = VisualTreeHelper.GetChildrenCount(control);
        for (int i = 0; i < count; i++)
        {
            var sub = VisualTreeHelper.GetChild(control, i);
            if (sub is ContentPresenter cp)
            {
                if (forceReplace || transition is null || cp.BackgroundTransition is null)
                {
                    cp.BackgroundTransition = transition;
                }
            }
            else if (sub is Border border && border.Name is "HoverLayer" or "RootBorder" or "LayoutRoot")
            {
                if (forceReplace || transition is null || border.BackgroundTransition is null)
                {
                    border.BackgroundTransition = transition;
                }
            }
            else if (sub is Panel panel && panel.Name is "RootGrid" or "LayoutRoot")
            {
                if (forceReplace || transition is null || panel.BackgroundTransition is null)
                {
                    panel.BackgroundTransition = transition;
                }
                int grandCount = VisualTreeHelper.GetChildrenCount(panel);
                for (int j = 0; j < grandCount; j++)
                {
                    var grand = VisualTreeHelper.GetChild(panel, j);
                    if (grand is Border grandBorder && grandBorder.Name == "HoverLayer")
                    {
                        if (forceReplace || transition is null || grandBorder.BackgroundTransition is null)
                        {
                            grandBorder.BackgroundTransition = transition;
                        }
                    }
                    else if (grand is ContentPresenter grandCp)
                    {
                        if (forceReplace || transition is null || grandCp.BackgroundTransition is null)
                        {
                            grandCp.BackgroundTransition = transition;
                        }
                    }
                }
            }
        }
    }

    public static void AnimateScale(FrameworkElement element, float targetScale, int durationMs = 140)
    {
        var state = GetState(element);
        if (!Ui.AnimationsEnabled || durationMs <= 0)
        {
            state.ScaleToken++;
            state.ScaleStoryboard?.Stop();
            state.ScaleStoryboard = null;
            if (Math.Abs(targetScale - 1.0f) < 0.0001f && element.RenderTransform is null) return;
            var ct = EnsureCompositeTransform(element, new Point(0.5, 0.5));
            if (ct is null) return;
            ct.ScaleX = targetScale;
            ct.ScaleY = targetScale;
            return;
        }

        AnimateScaleInternal(element, state, targetScale, durationMs);
    }

    /// <summary>
    /// Animates only the horizontal scale so a time axis can visibly compress / expand.
    /// The origin defaults to the left edge because that is where the timeline starts, which
    /// makes the motion read as "the axis stretches from its beginning" instead of a generic
    /// centre zoom of the whole panel.
    /// </summary>
    public static void PlayScaleX(
        FrameworkElement element,
        float fromScaleX,
        int durationMs = 240,
        Point? origin = null,
        Action? onCompleted = null)
    {
        var state = GetState(element);
        int token = ++state.ScaleToken;
        state.ScaleStoryboard?.Stop();
        state.ScaleStoryboard = null;

        var ct = EnsureCompositeTransform(element, origin ?? new Point(0.0, 0.5));
        if (ct is null)
        {
            onCompleted?.Invoke();
            return;
        }

        if (!Ui.AnimationsEnabled || durationMs <= 0)
        {
            ct.ScaleX = 1.0;
            onCompleted?.Invoke();
            return;
        }

        ct.ScaleX = fromScaleX;

        var anim = new DoubleAnimation
        {
            From = fromScaleX,
            To = 1.0,
            Duration = TimeSpan.FromMilliseconds(durationMs),
            EasingFunction = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 4.5 }
        };
        Storyboard.SetTarget(anim, element);
        Storyboard.SetTargetProperty(anim, "(UIElement.RenderTransform).(CompositeTransform.ScaleX)");

        var sb = new Storyboard();
        sb.Children.Add(anim);
        sb.Completed += (_, _) =>
        {
            if (token != state.ScaleToken) return;
            ct.ScaleX = 1.0;
            state.ScaleStoryboard = null;
            onCompleted?.Invoke();
        };
        state.ScaleStoryboard = sb;
        RunWhenReady(element, () => token == state.ScaleToken, () => sb.Begin());
    }

    /// <summary>
    /// Animates the element's translate offset without touching its scale/rotation, so hover
    /// lifts and press feedback can coexist on the same <see cref="CompositeTransform"/>.
    /// </summary>
    public static void AnimateTranslate(FrameworkElement element, double x, double y, int durationMs = 140)
    {
        var state = GetState(element);
        var ct = EnsureCompositeTransform(element, new Point(0.5, 0.5));
        if (ct is null) return;

        int token = ++state.TranslateToken;
        state.TranslateStoryboard?.Stop();
        state.TranslateStoryboard = null;

        if (!Ui.AnimationsEnabled || durationMs <= 0)
        {
            ct.TranslateX = x;
            ct.TranslateY = y;
            return;
        }

        double startX = ct.TranslateX;
        double startY = ct.TranslateY;
        ct.TranslateX = startX;
        ct.TranslateY = startY;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(durationMs);
        var sb = new Storyboard();

        if (Math.Abs(startX - x) > 0.01)
        {
            var animX = new DoubleAnimation { From = startX, To = x, Duration = duration, EasingFunction = ease };
            Storyboard.SetTarget(animX, element);
            Storyboard.SetTargetProperty(animX, "(UIElement.RenderTransform).(CompositeTransform.TranslateX)");
            sb.Children.Add(animX);
        }

        if (Math.Abs(startY - y) > 0.01)
        {
            var animY = new DoubleAnimation { From = startY, To = y, Duration = duration, EasingFunction = ease };
            Storyboard.SetTarget(animY, element);
            Storyboard.SetTargetProperty(animY, "(UIElement.RenderTransform).(CompositeTransform.TranslateY)");
            sb.Children.Add(animY);
        }

        if (sb.Children.Count == 0)
        {
            ct.TranslateX = x;
            ct.TranslateY = y;
            return;
        }

        sb.Completed += (_, _) =>
        {
            if (token != state.TranslateToken) return;
            ct.TranslateX = x;
            ct.TranslateY = y;
            state.TranslateStoryboard = null;
        };
        state.TranslateStoryboard = sb;
        sb.Begin();
    }

    public static void SetRotation(FrameworkElement element, double angleDeg)
    {
        var state = GetState(element);
        state.RotationToken++;
        state.RotationStoryboard?.Stop();
        state.RotationStoryboard = null;

        var ct = EnsureCompositeTransform(element, new Point(0.5, 0.5));
        if (ct is null) return;
        ct.Rotation = angleDeg;
    }

    public static void AnimateRotation(FrameworkElement element, double targetAngleDeg, int durationMs = 160)
    {
        if (!Ui.AnimationsEnabled || durationMs <= 0)
        {
            SetRotation(element, targetAngleDeg);
            return;
        }

        var ct = EnsureCompositeTransform(element, new Point(0.5, 0.5));
        if (ct is null) return;

        var state = GetState(element);
        int token = ++state.RotationToken;
        double currentAngle = ct.Rotation;
        state.RotationStoryboard?.Stop();
        state.RotationStoryboard = null;
        ct.Rotation = currentAngle;

        var anim = new DoubleAnimation
        {
            From = currentAngle,
            To = targetAngleDeg,
            Duration = TimeSpan.FromMilliseconds(durationMs),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(anim, element);
        Storyboard.SetTargetProperty(anim, "(UIElement.RenderTransform).(CompositeTransform.Rotation)");

        var sb = new Storyboard();
        sb.Children.Add(anim);
        sb.Completed += (_, _) =>
        {
            if (token != state.RotationToken) return;
            ct.Rotation = targetAngleDeg;
            state.RotationStoryboard = null;
        };
        state.RotationStoryboard = sb;
        sb.Begin();
    }

    public static void PlayPopIn(
        FrameworkElement element,
        float overshoot = 1.25f,
        int durationMs = 280,
        float fromScale = 0.55f)
    {
        var state = GetState(element);
        int token = ++state.ScaleToken;
        state.ScaleStoryboard?.Stop();
        state.ScaleStoryboard = null;

        if (!Ui.AnimationsEnabled || durationMs <= 0)
        {
            if (element.RenderTransform is CompositeTransform resetCt)
            {
                resetCt.ScaleX = 1.0;
                resetCt.ScaleY = 1.0;
            }
            element.Opacity = 1.0;
            return;
        }

        var ct = EnsureCompositeTransform(element, new Point(0.5, 0.5));
        if (ct is null)
        {
            element.Opacity = 1.0;
            return;
        }

        // Keep the pre-animation rasterization scale at 1.0 so WinUI 3 caches vector/glyph
        // surfaces (FontIcon, TextBlock) at native crispness instead of upscaling a tiny bitmap.
        double initialScale = Math.Clamp(fromScale, 0.45, 0.95);
        ct.ScaleX = 1.0;
        ct.ScaleY = 1.0;
        element.Opacity = 0.0;

        int midMs = Math.Max(40, (int)(durationMs * 0.55));
        var easeOut = new CubicEase { EasingMode = EasingMode.EaseOut };
        var easeInOut = new CubicEase { EasingMode = EasingMode.EaseInOut };

        DoubleAnimationUsingKeyFrames BuildScaleKeyFrames()
        {
            var kf = new DoubleAnimationUsingKeyFrames();
            kf.KeyFrames.Add(new DiscreteDoubleKeyFrame { KeyTime = TimeSpan.Zero, Value = initialScale });
            kf.KeyFrames.Add(new EasingDoubleKeyFrame
            {
                KeyTime = TimeSpan.FromMilliseconds(midMs),
                Value = overshoot,
                EasingFunction = easeOut
            });
            kf.KeyFrames.Add(new EasingDoubleKeyFrame
            {
                KeyTime = TimeSpan.FromMilliseconds(durationMs),
                Value = 1.0,
                EasingFunction = easeInOut
            });
            return kf;
        }

        var keyX = BuildScaleKeyFrames();
        Storyboard.SetTarget(keyX, element);
        Storyboard.SetTargetProperty(keyX, "(UIElement.RenderTransform).(CompositeTransform.ScaleX)");

        var keyY = BuildScaleKeyFrames();
        Storyboard.SetTarget(keyY, element);
        Storyboard.SetTargetProperty(keyY, "(UIElement.RenderTransform).(CompositeTransform.ScaleY)");

        var fade = new DoubleAnimation
        {
            From = 0.0,
            To = 1.0,
            Duration = TimeSpan.FromMilliseconds(Math.Max(70, (int)(durationMs * 0.45))),
            EasingFunction = easeOut
        };
        Storyboard.SetTarget(fade, element);
        Storyboard.SetTargetProperty(fade, "Opacity");

        var sb = new Storyboard();
        sb.Children.Add(keyX);
        sb.Children.Add(keyY);
        sb.Children.Add(fade);
        sb.Completed += (_, _) =>
        {
            if (token != state.ScaleToken) return;
            ct.ScaleX = 1.0;
            ct.ScaleY = 1.0;
            element.Opacity = 1.0;
            state.ScaleStoryboard = null;
        };
        state.ScaleStoryboard = sb;

        RunWhenLoaded(element, () => token == state.ScaleToken, () => sb.Begin());
    }

    public static void PlayIconSwap(FrameworkElement icon, int durationMs = 180) =>
        PlayPopIn(icon, overshoot: 1.08f, durationMs: durationMs, fromScale: 0.78f);

    public static void PlaySpinOnce(FrameworkElement element, double deltaDegrees = 360.0, int durationMs = 320)
    {
        var state = GetState(element);
        int token = ++state.RotationToken;
        state.RotationStoryboard?.Stop();
        state.RotationStoryboard = null;

        var ct = EnsureCompositeTransform(element, new Point(0.5, 0.5));
        if (ct is null) return;

        if (!Ui.AnimationsEnabled || durationMs <= 0)
        {
            ct.Rotation = 0;
            return;
        }

        ct.Rotation = 0;
        var anim = new DoubleAnimation
        {
            From = 0,
            To = deltaDegrees,
            Duration = TimeSpan.FromMilliseconds(durationMs),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(anim, element);
        Storyboard.SetTargetProperty(anim, "(UIElement.RenderTransform).(CompositeTransform.Rotation)");

        var sb = new Storyboard();
        sb.Children.Add(anim);
        sb.Completed += (_, _) =>
        {
            if (token != state.RotationToken) return;
            ct.Rotation = 0;
            state.RotationStoryboard = null;
        };
        state.RotationStoryboard = sb;
        RunWhenLoaded(element, () => token == state.RotationToken, () => sb.Begin());
    }

    public static void AnimateProgressRingValue(ProgressRing ring, double targetValue, int durationMs = 220)
    {
        var state = GetState(ring);
        int token = ++state.ValueToken;
        state.ValueStoryboard?.Stop();
        state.ValueStoryboard = null;

        double clampedTarget = Math.Clamp(targetValue, ring.Minimum, ring.Maximum);
        if (!Ui.AnimationsEnabled || durationMs <= 0 || Math.Abs(ring.Value - clampedTarget) < 0.25)
        {
            ring.Value = clampedTarget;
            return;
        }

        var anim = new DoubleAnimation
        {
            From = ring.Value,
            To = clampedTarget,
            Duration = TimeSpan.FromMilliseconds(durationMs),
            EnableDependentAnimation = true,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(anim, ring);
        Storyboard.SetTargetProperty(anim, "Value");

        var sb = new Storyboard();
        sb.Children.Add(anim);
        sb.Completed += (_, _) =>
        {
            if (token != state.ValueToken) return;
            ring.Value = clampedTarget;
            state.ValueStoryboard = null;
        };
        state.ValueStoryboard = sb;
        RunWhenLoaded(ring, () => token == state.ValueToken, () => sb.Begin());
    }

    public static void PlayBarRevealX(FrameworkElement element, int delayMs = 0, int durationMs = 220, Action? onCompleted = null)
    {
        var state = GetState(element);
        int token = ++state.ScaleToken;
        state.ScaleStoryboard?.Stop();
        state.ScaleStoryboard = null;

        if (!Ui.AnimationsEnabled || durationMs <= 0)
        {
            if (element.RenderTransform is CompositeTransform resetCt)
            {
                resetCt.ScaleX = 1.0;
            }
            element.Opacity = 1.0;
            onCompleted?.Invoke();
            return;
        }

        var ct = EnsureCompositeTransform(element, new Point(0.0, 0.5));
        if (ct is null)
        {
            element.Opacity = 1.0;
            onCompleted?.Invoke();
            return;
        }

        const double initialScaleX = 0.04;
        ct.ScaleX = initialScaleX;
        element.Opacity = 0.0;

        int clampedDelay = Math.Max(0, delayMs);
        int totalScaleMs = clampedDelay + durationMs;
        int totalFadeMs = clampedDelay + Math.Max(80, (int)(durationMs * 0.75));

        var scaleKf = new DoubleAnimationUsingKeyFrames();
        scaleKf.KeyFrames.Add(new DiscreteDoubleKeyFrame { KeyTime = TimeSpan.Zero, Value = initialScaleX });
        if (clampedDelay > 0)
        {
            scaleKf.KeyFrames.Add(new DiscreteDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(clampedDelay), Value = initialScaleX });
        }
        scaleKf.KeyFrames.Add(new EasingDoubleKeyFrame
        {
            KeyTime = TimeSpan.FromMilliseconds(totalScaleMs),
            Value = 1.0,
            EasingFunction = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 4.5 }
        });
        Storyboard.SetTarget(scaleKf, element);
        Storyboard.SetTargetProperty(scaleKf, "(UIElement.RenderTransform).(CompositeTransform.ScaleX)");

        var fadeKf = new DoubleAnimationUsingKeyFrames();
        fadeKf.KeyFrames.Add(new DiscreteDoubleKeyFrame { KeyTime = TimeSpan.Zero, Value = 0.0 });
        if (clampedDelay > 0)
        {
            fadeKf.KeyFrames.Add(new DiscreteDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(clampedDelay), Value = 0.0 });
        }
        fadeKf.KeyFrames.Add(new EasingDoubleKeyFrame
        {
            KeyTime = TimeSpan.FromMilliseconds(totalFadeMs),
            Value = 1.0,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
        Storyboard.SetTarget(fadeKf, element);
        Storyboard.SetTargetProperty(fadeKf, "Opacity");

        var sb = new Storyboard();
        sb.Children.Add(scaleKf);
        sb.Children.Add(fadeKf);
        sb.Completed += (_, _) =>
        {
            if (token != state.ScaleToken) return;
            ct.ScaleX = 1.0;
            element.Opacity = 1.0;
            state.ScaleStoryboard = null;
            onCompleted?.Invoke();
        };
        state.ScaleStoryboard = sb;

        RunWhenReady(element, () => token == state.ScaleToken, () => sb.Begin());
    }

    public static void PlaySlideFadeIn(
        FrameworkElement element,
        double offsetX = 0,
        double offsetY = 0,
        int durationMs = 180,
        double fromOpacity = 0.0,
        float fromScale = 1.0f,
        Action? onCompleted = null)
    {
        var state = GetState(element);
        int token = ++state.SlideToken;
        state.SlideStoryboard?.Stop();
        state.SlideStoryboard = null;

        bool hasScale = Math.Abs(fromScale - 1.0f) > 0.0001f;

        if (!Ui.AnimationsEnabled || durationMs <= 0)
        {
            if (element.RenderTransform is TranslateTransform ttReset)
            {
                ttReset.X = 0;
                ttReset.Y = 0;
            }
            else if (element.RenderTransform is CompositeTransform ctReset)
            {
                ctReset.TranslateX = 0;
                ctReset.TranslateY = 0;
                if (hasScale)
                {
                    ctReset.ScaleX = 1.0;
                    ctReset.ScaleY = 1.0;
                }
            }
            element.Opacity = 1.0;
            onCompleted?.Invoke();
            return;
        }

        var motionEase = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 4.5 };
        var fadeEase = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(durationMs);
        var sb = new Storyboard();

        TranslateTransform? targetTt = null;
        CompositeTransform? targetCt = null;

        if (!hasScale && element.RenderTransform is TranslateTransform existingTt)
        {
            targetTt = existingTt;
            existingTt.X = offsetX;
            existingTt.Y = offsetY;

            if (Math.Abs(offsetX) > 0.01)
            {
                var ax = new DoubleAnimation { From = offsetX, To = 0, Duration = duration, EasingFunction = motionEase };
                Storyboard.SetTarget(ax, element);
                Storyboard.SetTargetProperty(ax, "(UIElement.RenderTransform).(TranslateTransform.X)");
                sb.Children.Add(ax);
            }

            if (Math.Abs(offsetY) > 0.01)
            {
                var ay = new DoubleAnimation { From = offsetY, To = 0, Duration = duration, EasingFunction = motionEase };
                Storyboard.SetTarget(ay, element);
                Storyboard.SetTargetProperty(ay, "(UIElement.RenderTransform).(TranslateTransform.Y)");
                sb.Children.Add(ay);
            }
        }
        else
        {
            var ct = EnsureCompositeTransform(element, new Point(0.5, 0.5));
            targetCt = ct;
            if (ct is not null)
            {
                if (Math.Abs(offsetX) > 0.01)
                {
                    ct.TranslateX = offsetX;
                    var ax = new DoubleAnimation { From = offsetX, To = 0, Duration = duration, EasingFunction = motionEase };
                    Storyboard.SetTarget(ax, element);
                    Storyboard.SetTargetProperty(ax, "(UIElement.RenderTransform).(CompositeTransform.TranslateX)");
                    sb.Children.Add(ax);
                }
                else
                {
                    ct.TranslateX = 0;
                }

                if (Math.Abs(offsetY) > 0.01)
                {
                    ct.TranslateY = offsetY;
                    var ay = new DoubleAnimation { From = offsetY, To = 0, Duration = duration, EasingFunction = motionEase };
                    Storyboard.SetTarget(ay, element);
                    Storyboard.SetTargetProperty(ay, "(UIElement.RenderTransform).(CompositeTransform.TranslateY)");
                    sb.Children.Add(ay);
                }
                else
                {
                    ct.TranslateY = 0;
                }

                if (hasScale)
                {
                    state.ScaleToken++;
                    state.ScaleStoryboard?.Stop();
                    state.ScaleStoryboard = null;
                    ct.ScaleX = fromScale;
                    ct.ScaleY = fromScale;

                    var sx = new DoubleAnimation { From = fromScale, To = 1.0, Duration = duration, EasingFunction = motionEase };
                    Storyboard.SetTarget(sx, element);
                    Storyboard.SetTargetProperty(sx, "(UIElement.RenderTransform).(CompositeTransform.ScaleX)");
                    sb.Children.Add(sx);

                    var sy = new DoubleAnimation { From = fromScale, To = 1.0, Duration = duration, EasingFunction = motionEase };
                    Storyboard.SetTarget(sy, element);
                    Storyboard.SetTargetProperty(sy, "(UIElement.RenderTransform).(CompositeTransform.ScaleY)");
                    sb.Children.Add(sy);
                }
            }
        }

        if (fromOpacity < 0.999)
        {
            element.Opacity = fromOpacity;
            var fade = new DoubleAnimation
            {
                From = fromOpacity,
                To = 1.0,
                Duration = TimeSpan.FromMilliseconds(Math.Max(80, (int)(durationMs * 0.85))),
                EasingFunction = fadeEase
            };
            Storyboard.SetTarget(fade, element);
            Storyboard.SetTargetProperty(fade, "Opacity");
            sb.Children.Add(fade);
        }
        else
        {
            element.Opacity = 1.0;
        }

        if (sb.Children.Count > 0)
        {
            sb.Completed += (_, _) =>
            {
                if (token != state.SlideToken) return;
                if (targetTt is not null)
                {
                    targetTt.X = 0;
                    targetTt.Y = 0;
                }
                if (targetCt is not null)
                {
                    targetCt.TranslateX = 0;
                    targetCt.TranslateY = 0;
                    if (hasScale)
                    {
                        targetCt.ScaleX = 1.0;
                        targetCt.ScaleY = 1.0;
                    }
                }
                element.Opacity = 1.0;
                state.SlideStoryboard = null;
                onCompleted?.Invoke();
            };
            state.SlideStoryboard = sb;
            RunWhenReady(element, () => token == state.SlideToken, () => sb.Begin());
        }
        else
        {
            onCompleted?.Invoke();
        }
    }

    public static void PlaySlideFadeOut(
        FrameworkElement element,
        double offsetX = 0,
        double offsetY = 0,
        int durationMs = 150,
        float toScale = 1.0f,
        Action? onCompleted = null)
    {
        var state = GetState(element);
        int token = ++state.SlideToken;
        state.SlideStoryboard?.Stop();
        state.SlideStoryboard = null;

        bool hasScale = Math.Abs(toScale - 1.0f) > 0.0001f;

        if (!Ui.AnimationsEnabled || durationMs <= 0)
        {
            if (element.RenderTransform is TranslateTransform ttReset)
            {
                ttReset.X = 0;
                ttReset.Y = 0;
            }
            else if (element.RenderTransform is CompositeTransform ctReset)
            {
                ctReset.TranslateX = 0;
                ctReset.TranslateY = 0;
                if (hasScale)
                {
                    ctReset.ScaleX = 1.0;
                    ctReset.ScaleY = 1.0;
                }
            }
            element.Opacity = 1.0;
            onCompleted?.Invoke();
            return;
        }

        var motionEase = new CubicEase { EasingMode = EasingMode.EaseIn };
        var fadeEase = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(durationMs);
        var sb = new Storyboard();

        TranslateTransform? targetTt = null;
        CompositeTransform? targetCt = null;

        if (!hasScale && element.RenderTransform is TranslateTransform existingTt)
        {
            targetTt = existingTt;
            if (Math.Abs(offsetX) > 0.01)
            {
                var ax = new DoubleAnimation { From = existingTt.X, To = offsetX, Duration = duration, EasingFunction = motionEase };
                Storyboard.SetTarget(ax, element);
                Storyboard.SetTargetProperty(ax, "(UIElement.RenderTransform).(TranslateTransform.X)");
                sb.Children.Add(ax);
            }
            if (Math.Abs(offsetY) > 0.01)
            {
                var ay = new DoubleAnimation { From = existingTt.Y, To = offsetY, Duration = duration, EasingFunction = motionEase };
                Storyboard.SetTarget(ay, element);
                Storyboard.SetTargetProperty(ay, "(UIElement.RenderTransform).(TranslateTransform.Y)");
                sb.Children.Add(ay);
            }
        }
        else
        {
            var ct = EnsureCompositeTransform(element, new Point(0.5, 0.5));
            targetCt = ct;
            if (ct is not null)
            {
                if (Math.Abs(offsetX) > 0.01)
                {
                    var ax = new DoubleAnimation { From = ct.TranslateX, To = offsetX, Duration = duration, EasingFunction = motionEase };
                    Storyboard.SetTarget(ax, element);
                    Storyboard.SetTargetProperty(ax, "(UIElement.RenderTransform).(CompositeTransform.TranslateX)");
                    sb.Children.Add(ax);
                }
                if (Math.Abs(offsetY) > 0.01)
                {
                    var ay = new DoubleAnimation { From = ct.TranslateY, To = offsetY, Duration = duration, EasingFunction = motionEase };
                    Storyboard.SetTarget(ay, element);
                    Storyboard.SetTargetProperty(ay, "(UIElement.RenderTransform).(CompositeTransform.TranslateY)");
                    sb.Children.Add(ay);
                }
                if (hasScale)
                {
                    state.ScaleToken++;
                    state.ScaleStoryboard?.Stop();
                    state.ScaleStoryboard = null;
                    var sx = new DoubleAnimation { From = ct.ScaleX, To = toScale, Duration = duration, EasingFunction = motionEase };
                    Storyboard.SetTarget(sx, element);
                    Storyboard.SetTargetProperty(sx, "(UIElement.RenderTransform).(CompositeTransform.ScaleX)");
                    sb.Children.Add(sx);

                    var sy = new DoubleAnimation { From = ct.ScaleY, To = toScale, Duration = duration, EasingFunction = motionEase };
                    Storyboard.SetTarget(sy, element);
                    Storyboard.SetTargetProperty(sy, "(UIElement.RenderTransform).(CompositeTransform.ScaleY)");
                    sb.Children.Add(sy);
                }
            }
        }

        var fade = new DoubleAnimation
        {
            From = element.Opacity,
            To = 0.0,
            Duration = TimeSpan.FromMilliseconds(Math.Max(70, (int)(durationMs * 0.9))),
            EasingFunction = fadeEase
        };
        Storyboard.SetTarget(fade, element);
        Storyboard.SetTargetProperty(fade, "Opacity");
        sb.Children.Add(fade);

        sb.Completed += (_, _) =>
        {
            if (token != state.SlideToken) return;
            state.SlideStoryboard = null;
            onCompleted?.Invoke();
            if (targetTt is not null)
            {
                targetTt.X = 0;
                targetTt.Y = 0;
            }
            if (targetCt is not null)
            {
                targetCt.TranslateX = 0;
                targetCt.TranslateY = 0;
                if (hasScale)
                {
                    targetCt.ScaleX = 1.0;
                    targetCt.ScaleY = 1.0;
                }
            }
            element.Opacity = 1.0;
        };
        state.SlideStoryboard = sb;
        sb.Begin();
    }

    public static Storyboard StartBreathingOpacity(UIElement target, double minOpacity = 0.42, int halfCycleMs = 950)
    {
        if (!Ui.AnimationsEnabled)
        {
            target.Opacity = 1.0;
            return new Storyboard();
        }

        var anim = new DoubleAnimation
        {
            From = 1.0,
            To = minOpacity,
            Duration = TimeSpan.FromMilliseconds(halfCycleMs),
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        Storyboard.SetTarget(anim, target);
        Storyboard.SetTargetProperty(anim, "Opacity");

        var sb = new Storyboard();
        sb.Children.Add(anim);

        if (target is FrameworkElement fe && !fe.IsLoaded)
        {
            void OnLoaded(object _, RoutedEventArgs __)
            {
                fe.Loaded -= OnLoaded;
                if (fe.IsLoaded)
                {
                    sb.Begin();
                }
            }
            fe.Loaded += OnLoaded;
        }
        else
        {
            sb.Begin();
        }

        return sb;
    }

    private static void AnimateScaleInternal(FrameworkElement element, ElementMotionState state, double targetScale, int durationMs)
    {
        var ct = EnsureCompositeTransform(element, new Point(0.5, 0.5));
        if (ct is null) return;

        int token = ++state.ScaleToken;
        if (durationMs <= 0)
        {
            state.ScaleStoryboard?.Stop();
            state.ScaleStoryboard = null;
            ct.ScaleX = targetScale;
            ct.ScaleY = targetScale;
            return;
        }

        double startX = ct.ScaleX;
        double startY = ct.ScaleY;
        state.ScaleStoryboard?.Stop();
        state.ScaleStoryboard = null;
        ct.ScaleX = startX;
        ct.ScaleY = startY;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(durationMs);

        var animX = new DoubleAnimation { From = startX, To = targetScale, Duration = duration, EasingFunction = ease };
        Storyboard.SetTarget(animX, element);
        Storyboard.SetTargetProperty(animX, "(UIElement.RenderTransform).(CompositeTransform.ScaleX)");

        var animY = new DoubleAnimation { From = startY, To = targetScale, Duration = duration, EasingFunction = ease };
        Storyboard.SetTarget(animY, element);
        Storyboard.SetTargetProperty(animY, "(UIElement.RenderTransform).(CompositeTransform.ScaleY)");

        var sb = new Storyboard();
        sb.Children.Add(animX);
        sb.Children.Add(animY);
        sb.Completed += (_, _) =>
        {
            if (token != state.ScaleToken) return;
            ct.ScaleX = targetScale;
            ct.ScaleY = targetScale;
            state.ScaleStoryboard = null;
        };
        state.ScaleStoryboard = sb;
        sb.Begin();
    }

    /// <summary>
    /// Defers animation start until after synchronous tree construction / page load so WinUI 3
    /// starts the Storyboard on a realized visual tree without skipping frames.
    /// </summary>
    private static void RunWhenReady(FrameworkElement element, Func<bool> isCurrentToken, Action start)
    {
        void EnqueueStart()
        {
            if (element.DispatcherQueue is { } dq)
            {
                dq.TryEnqueue(() =>
                {
                    if (!isCurrentToken()) return;
                    start();
                });
                return;
            }

            if (isCurrentToken()) start();
        }

        if (!element.IsLoaded)
        {
            bool done = false;
            Microsoft.UI.Dispatching.DispatcherQueueTimer? fallbackTimer = null;

            void OnLoaded(object _, RoutedEventArgs __)
            {
                element.Loaded -= OnLoaded;
                element.Unloaded -= OnUnloaded;
                fallbackTimer?.Stop();
                fallbackTimer = null;
                if (done || !isCurrentToken()) return;
                done = true;
                EnqueueStart();
            }

            void OnUnloaded(object _, RoutedEventArgs __)
            {
                element.Loaded -= OnLoaded;
                element.Unloaded -= OnUnloaded;
                fallbackTimer?.Stop();
                fallbackTimer = null;
                done = true;
            }

            element.Loaded += OnLoaded;
            element.Unloaded += OnUnloaded;

            // Safety net: an element that never raises Loaded must not stay stuck at the
            // animation's "from" opacity/offset. Force the final state shortly after.
            if (element.DispatcherQueue is { } fallbackQueue)
            {
                fallbackTimer = fallbackQueue.CreateTimer();
                fallbackTimer.Interval = TimeSpan.FromMilliseconds(900);
                fallbackTimer.IsRepeating = false;
                fallbackTimer.Tick += (_, _) =>
                {
                    fallbackTimer?.Stop();
                    fallbackTimer = null;
                    if (done || !isCurrentToken() || element.IsLoaded) return;
                    element.Loaded -= OnLoaded;
                    element.Unloaded -= OnUnloaded;
                    done = true;
                    start();
                };
                fallbackTimer.Start();
            }
            return;
        }

        EnqueueStart();
    }

    /// <summary>
    /// Defers pop-in start only when an element is not yet loaded; once loaded, plays immediately
    /// to keep live clicks (e.g. Start/Pause icon swap) snappy.
    /// </summary>
    private static void RunWhenLoaded(FrameworkElement element, Func<bool> isCurrentToken, Action start)
    {
        if (!element.IsLoaded)
        {
            void OnLoaded(object _, RoutedEventArgs __)
            {
                element.Loaded -= OnLoaded;
                if (!isCurrentToken()) return;
                start();
            }
            element.Loaded += OnLoaded;
            return;
        }

        if (isCurrentToken()) start();
    }

    /// <summary>
    /// Returns a <see cref="CompositeTransform"/> that the motion layer can drive.
    /// WinUI 3 always exposes a non-null <see cref="UIElement.RenderTransform"/> (a default
    /// identity <see cref="MatrixTransform"/>), so a plain null check would silently disable
    /// every Storyboard that targets RenderTransform sub-properties. Only the default identity
    /// matrix is replaced; caller-authored transforms (TranslateTransform on indicators, etc.)
    /// are preserved so callers can keep animating them directly.
    /// </summary>
    private static CompositeTransform? EnsureCompositeTransform(UIElement element, Point origin)
    {
        if (element.RenderTransform is CompositeTransform existing)
        {
            element.RenderTransformOrigin = origin;
            return existing;
        }

        if (element.RenderTransform is not null && !IsDefaultTransform(element.RenderTransform))
        {
            // Do not overwrite custom transforms (e.g., TranslateTransform on selection indicators).
            return null;
        }

        var ct = new CompositeTransform();
        element.RenderTransformOrigin = origin;
        if (TrySetRenderTransform(element, ct)) return ct;

        // Some controls carry an implicit ScaleTransition; it has to be released before the
        // RenderTransform API accepts a new value, otherwise WinUI throws UnauthorizedAccessException.
        element.ScaleTransition = null;
        element.TranslationTransition = null;
        element.RotationTransition = null;
        return TrySetRenderTransform(element, ct) ? ct : null;
    }

    private static bool TrySetRenderTransform(UIElement element, Transform transform)
    {
        try
        {
            element.RenderTransform = transform;
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool IsDefaultTransform(Transform transform) =>
        transform is MatrixTransform matrix && matrix.Matrix.IsIdentity;
}
