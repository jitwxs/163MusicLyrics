using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using TKCode.Arc;

namespace MusicLyricApp.Views;

/// <summary>
/// Keeps toasts off a page's bottom action bar (issue #348). Arc's stack sits at the bottom right, exactly where
/// the save buttons are, so pages mark that bar with <c>views:ToastInset.Avoid="True"</c> and the window's
/// <see cref="ToastStack"/> is lifted above the marked bar of the visible page.
/// </summary>
public static class ToastInset
{
    public static readonly AttachedProperty<bool> AvoidProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("Avoid", typeof(ToastInset));

    private const double PageEdgeAlignment = 8;

    public static bool GetAvoid(Control control) => control.GetValue(AvoidProperty);

    public static void SetAvoid(Control control, bool value) => control.SetValue(AvoidProperty, value);

    /// <summary>Lifts <paramref name="stack"/>, which fills <paramref name="host"/>, above the visible marked bar.</summary>
    public static void Attach(Control host, ToastStack stack)
    {
        var bars = host.GetLogicalDescendants().OfType<Control>().Where(GetAvoid).ToList();

        void Update()
        {
            var inset = 0.0;
            var bar = bars.FirstOrDefault(b => b.IsEffectivelyVisible && b.Bounds.Height > 0);
            if (bar?.TranslatePoint(default, host) is { } top)
                inset = Math.Clamp(host.Bounds.Height - top.Y, 0, host.Bounds.Height);
            // Pages keep 24 px from the edge and the contained stack keeps 16, so 8 more lines the toast up
            // with the page's cards.
            var margin = new Thickness(0, 0, PageEdgeAlignment, inset);
            if (stack.Margin != margin) stack.Margin = margin;
        }

        // A page switch hides or shows a bar's ancestor rather than the bar, so watch the whole chain up to the
        // host. Visibility changes are applied after layout, when the bar's position is known.
        var watched = new HashSet<Control>();
        foreach (var bar in bars)
        {
            for (var control = bar; control != null && control != host; control = control.Parent as Control)
            {
                if (!watched.Add(control)) continue;
                var isBar = control == bar;
                control.PropertyChanged += (_, e) =>
                {
                    if (e.Property == Visual.IsVisibleProperty)
                        Dispatcher.UIThread.Post(Update, DispatcherPriority.Loaded);
                    else if (isBar && e.Property == Visual.BoundsProperty)
                        Update();
                };
            }
        }

        host.PropertyChanged += (_, e) =>
        {
            if (e.Property == Visual.BoundsProperty) Update();
        };
    }
}
