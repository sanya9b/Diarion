using System;
using System.Collections.Generic;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace Diarion.Behaviors;

/// <summary>
/// Reordering the tiles of a row by a long press and a drag: the tile under the finger leaves its
/// place and the neighbours move aside to show where it would land.
/// </summary>
/// <remarks>
/// What travels under the finger is drawn by the system, not by this class, and each system takes its
/// picture of the tile at a moment of its own. Android draws it while the drag starts, so the tile may
/// leave its place a moment later. UIKit shows the lifted tile live for as long as the finger rests:
/// a tile hidden at that point left nothing to show but the white backing the system puts behind a
/// lifted view, and that white square was what the owner dragged (2026-12-12). There the tile stays
/// until the drag is on its way and carries a picture of itself (the Apple half of this class).
/// </remarks>
public partial class DragAndDropReorderBehavior : Behavior<HorizontalStackLayout>
{
#if IOS || MACCATALYST
    /// <summary>
    /// How long after the drag has set off the tile still stays in its place: the time UIKit takes to
    /// pass from the lifted, live view to the picture that travels. Not a motion token: nothing is
    /// animated by it, it waits for the system.
    /// </summary>
    private const int HandedOverMs = 250;

    private bool _leavingAsked;
#else
    /// <summary>The system has drawn its picture of the tile by then. Not a motion token: a wait, not a movement.</summary>
    private const int PictureTakenMs = 50;
#endif

    private HorizontalStackLayout? _menuContainer;
    private VisualElement? _draggedView;
    private VisualElement? _hoveredView;
    private int _draggedIndex = -1;
    private bool _draggedLeftItsPlace;

    /// <summary>Counts drags, so that a delayed step of a drag that has ended does nothing to the next one.</summary>
    private int _drag;

    private readonly Dictionary<VisualElement, double> _targetTranslations = new();

    public static readonly BindableProperty ShiftDistanceProperty = BindableProperty.Create(
        nameof(ShiftDistance), typeof(double), typeof(DragAndDropReorderBehavior), 66.0);

    public double ShiftDistance
    {
        get => (double)GetValue(ShiftDistanceProperty);
        set => SetValue(ShiftDistanceProperty, value);
    }

    protected override void OnAttachedTo(HorizontalStackLayout bindable)
    {
        base.OnAttachedTo(bindable);
        _menuContainer = bindable;
        _menuContainer.ChildAdded += OnChildAdded;
        _menuContainer.ChildRemoved += OnChildRemoved;
        foreach (var child in _menuContainer.Children)
        {
            AttachGestures(child as VisualElement);
        }
    }

    protected override void OnDetachingFrom(HorizontalStackLayout bindable)
    {
        base.OnDetachingFrom(bindable);
        if (_menuContainer != null)
        {
            _menuContainer.ChildAdded -= OnChildAdded;
            _menuContainer.ChildRemoved -= OnChildRemoved;
            foreach (var child in _menuContainer.Children)
            {
                DetachGestures(child as VisualElement);
            }
            _menuContainer = null;
        }
    }

    private void OnChildAdded(object? sender, ElementEventArgs e)
    {
        AttachGestures(e.Element as VisualElement);
    }

    private void OnChildRemoved(object? sender, ElementEventArgs e)
    {
        DetachGestures(e.Element as VisualElement);
    }

    private void AttachGestures(VisualElement? element)
    {
        if (element is not View view) return;

        foreach (var gesture in view.GestureRecognizers)
        {
            if (gesture is DragGestureRecognizer dragRecognizer)
            {
                dragRecognizer.DragStarting += OnDragStarting;
                dragRecognizer.DropCompleted += OnDropCompleted;
            }
            else if (gesture is DropGestureRecognizer dropRecognizer)
            {
                dropRecognizer.DragOver += OnDragOver;
                dropRecognizer.Drop += OnDrop;
            }
        }
    }

    private void DetachGestures(VisualElement? element)
    {
        if (element is not View view) return;

        foreach (var gesture in view.GestureRecognizers)
        {
            if (gesture is DragGestureRecognizer dragRecognizer)
            {
                dragRecognizer.DragStarting -= OnDragStarting;
                dragRecognizer.DropCompleted -= OnDropCompleted;
            }
            else if (gesture is DropGestureRecognizer dropRecognizer)
            {
                dropRecognizer.DragOver -= OnDragOver;
                dropRecognizer.Drop -= OnDrop;
            }
        }
    }

    public void OnDragStarting(object? sender, DragStartingEventArgs e)
    {
        VisualElement? element = sender as VisualElement ?? (sender as Element)?.Parent as VisualElement;

        if (element != null && _menuContainer != null)
        {
            // A long press let go before it became a drag ends with no event at all on iOS: whatever
            // such a press left behind is cleared before the next one.
            ResetDragState();

            _draggedView = element;
            _draggedIndex = _menuContainer.Children.IndexOf(_draggedView);

            if ((_draggedView as ContentView)?.Content is View tile)
            {
                CarryTheTile(e, tile);
#if !(IOS || MACCATALYST)
                LeaveThePlaceAfter(PictureTakenMs);
#endif
            }
        }
    }

    public void OnDropCompleted(object? sender, DropCompletedEventArgs e)
    {
        ResetDragState();
    }

    public void OnDragOver(object? sender, DragEventArgs e)
    {
        VisualElement? hoveredView = sender as VisualElement ?? (sender as Element)?.Parent as VisualElement;

        if (hoveredView == null || _menuContainer == null || _draggedView == null) return;

        ProposeMove(e);
        _hoveredView = hoveredView;

#if IOS || MACCATALYST
        // The first sign that the drag has set off: until then the lifted tile is the tile itself.
        if (!_leavingAsked)
        {
            _leavingAsked = true;
            LeaveThePlaceAfter(HandedOverMs);
        }
#endif

        // Nobody moves into the place of a tile that is still standing in it.
        if (_draggedLeftItsPlace)
        {
            MakeRoomAt(hoveredView);
        }
    }

    public void OnDrop(object? sender, DropEventArgs e)
    {
        if (_menuContainer != null)
        {
            foreach (var child in _menuContainer.Children)
            {
                if (child is ContentView cv && cv.Content != null)
                {
                    cv.Content.CancelAnimations();
                    cv.Content.TranslationX = 0;
                }
            }
        }
        ResetDragState();
    }

    /// <summary>The platform's own way to carry a picture of the tile under the finger, where the default is not the tile.</summary>
    partial void CarryTheTile(DragStartingEventArgs e, View tile);

    /// <summary>The platform's own way to say that the tile moves and is not copied, where the default marks a copy.</summary>
    partial void ProposeMove(DragEventArgs e);

    private void LeaveThePlaceAfter(int milliseconds)
    {
        if (_menuContainer == null) return;

        var drag = _drag;
        _menuContainer.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(milliseconds), () =>
        {
            if (drag == _drag)
            {
                LeaveThePlace();
            }
        });
    }

    private void LeaveThePlace()
    {
        if (_draggedLeftItsPlace || _draggedView == null) return;

        _draggedLeftItsPlace = true;

        var visualContent = (_draggedView as ContentView)?.Content;
        if (visualContent != null)
        {
            visualContent.Opacity = 0.01;
        }

        // The finger may have come to rest over a neighbour while the tile was still in its place.
        if (_hoveredView != null)
        {
            MakeRoomAt(_hoveredView);
        }
    }

    private void MakeRoomAt(VisualElement hoveredView)
    {
        if (_menuContainer == null || _draggedView == null) return;

        int hoveredIndex = _menuContainer.Children.IndexOf(hoveredView);
        if (hoveredIndex == -1 || _draggedIndex == -1) return;

        for (int i = 0; i < _menuContainer.Children.Count; i++)
        {
            var child = _menuContainer.Children[i] as VisualElement;
            if (child == null || child == _draggedView) continue;

            double targetTranslationX = 0;

            if (hoveredIndex > _draggedIndex)
            {
                if (i > _draggedIndex && i <= hoveredIndex)
                {
                    targetTranslationX = -ShiftDistance;
                }
            }
            else if (hoveredIndex < _draggedIndex)
            {
                if (i >= hoveredIndex && i < _draggedIndex)
                {
                    targetTranslationX = ShiftDistance;
                }
            }

            var visualContent = (child as ContentView)?.Content ?? child;

            if (!_targetTranslations.TryGetValue(child, out double currentTarget) || currentTarget != targetTranslationX)
            {
                _targetTranslations[child] = targetTranslationX;
                _ = visualContent.TranslateToAsync(targetTranslationX, 0, 250, Easing.CubicOut);
            }
        }
    }

    private void ResetDragState()
    {
        if (_draggedView != null)
        {
            var visualContent = (_draggedView as ContentView)?.Content ?? _draggedView;
            visualContent.CancelAnimations();
            visualContent.Opacity = 1.0;
            visualContent.Scale = 1.0;
            visualContent.TranslationX = 0;
        }

        if (_menuContainer != null)
        {
            foreach (var child in _menuContainer.Children)
            {
                if (child is ContentView cv && cv.Content != null)
                {
                    cv.Content.CancelAnimations();
                    cv.Content.TranslationX = 0;
                }
            }
        }

        _draggedView = null;
        _hoveredView = null;
        _draggedIndex = -1;
        _draggedLeftItsPlace = false;
#if IOS || MACCATALYST
        _leavingAsked = false;
#endif
        _drag++;
        _targetTranslations.Clear();
    }
}
