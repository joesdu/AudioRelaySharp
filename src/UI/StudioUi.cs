using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Style;

namespace Relay;

/// <summary>Captures the live <see cref="NodeId"/> produced when a <see cref="StudioNode"/> mounts.</summary>
public sealed class StudioNodeRef
{
    public NodeId Current { get; internal set; } = NodeId.None;
    public NodeArena? Arena { get; internal set; }

    public LayoutRect ContentBox
    {
        get
        {
            if (Arena is not { } arena || Current.IsNone || !arena.IsAlive(Current)) return default;
            return arena.GetBoxModel(Current).ContentBox;
        }
    }

    public LayoutRect BorderBox
    {
        get
        {
            if (Arena is not { } arena || Current.IsNone || !arena.IsAlive(Current)) return default;
            return arena.GetBoxModel(Current).BorderBox;
        }
    }
}

/// <summary>
/// Lightweight virtual node reconciled onto a live WowUI <see cref="NodeArena"/> while preserving
/// existing <see cref="NodeId"/> handles, scroll positions, focus, pointer captures, and CSS transitions.
/// </summary>
public sealed class StudioNode
{
    public ElementTag Tag { get; init; } = ElementTag.Div;
    public string? Class { get; set; }
    public string? Id { get; set; }
    public string? Key { get; set; }
    public string? Text { get; set; }
    public Func<string>? MetricReader { get; init; }
    public Action<Action<string>>? MetricRegister { get; init; }
    public SemanticsRole? Role { get; set; }
    public string? AriaLabel { get; set; }
    public bool? AriaChecked { get; set; }
    public string? Title { get; set; }
    public string? WindowRegion { get; set; }
    public bool Disabled { get; set; }
    public bool Inert { get; set; }
    public bool StopPointerBubble { get; set; }
    public int? TabIndex { get; set; }
    public StyleDeclaration? InlineStyle { get; set; }
    public ExtendedLayoutStyle? ExtendedLayout { get; set; }
    public float? MaxWidthPx { get; set; }
    public float? PaddingLeftPx { get; set; }
    public NodeVectorPathSpec? VectorSpec { get; init; }
    public Func<float, float, NodeVectorPathSpec?>? DynamicVectorPaint { get; init; }
    public bool IsDynamicCanvas { get; init; }
    public bool ResetScrollOnKeyChange { get; init; }
    public bool ClipOverflow { get; init; }
    public StudioNodeRef? Ref { get; set; }
    public Action<RoutedEvent>? OnClick { get; set; }
    public Action<RoutedEvent>? OnPointerDown { get; set; }
    public Action<RoutedEvent>? OnPointerMove { get; set; }
    public Action<RoutedEvent>? OnPointerUp { get; set; }
    public Action<RoutedEvent>? OnPointerCancel { get; set; }
    public Action<RoutedEvent>? OnKeyDown { get; set; }
    public Action<RoutedEvent>? OnTextInput { get; set; }
    public Action<RoutedEvent>? OnFocus { get; set; }
    public Action<RoutedEvent>? OnBlur { get; set; }
    public Action<RoutedEvent>? OnScroll { get; set; }
    public Action<NodeArena, NodeId>? ConfigureNode { get; set; }
    public List<StudioNode> Children { get; } = [];

    public void Add(StudioNode? child)
    {
        if (child != null) Children.Add(child);
    }

    public static StudioNode Div(string cls, params StudioNode?[] children)
    {
        var node = new StudioNode { Tag = ElementTag.Div, Class = cls };
        foreach (var child in children)
        {
            if (child != null) node.Children.Add(child);
        }
        return node;
    }

    public static StudioNode TextNode(string text, string cls = "")
        => new() { Tag = ElementTag.Text, Text = text, Class = cls.Length == 0 ? null : cls };

    public static StudioNode Button(string cls, Action? onClick, params StudioNode?[] children)
    {
        var node = new StudioNode
        {
            Tag = ElementTag.Button,
            Class = cls,
            Role = SemanticsRole.Button,
            TabIndex = 0,
            OnClick = onClick is null ? null : _ => onClick()
        };
        foreach (var child in children)
        {
            if (child != null) node.Children.Add(child);
        }
        return node;
    }

    public static StudioNode Icon(NodeVectorPathSpec spec, string cls = "icon")
        => new() { Tag = ElementTag.Path, Class = cls, VectorSpec = spec };

    public static StudioNode Surface(string cls, Func<float, float, NodeVectorPathSpec?> paint, StudioNodeRef? nodeRef = null, bool dynamic = false)
        => new()
        {
            Tag = ElementTag.Div,
            Class = cls,
            DynamicVectorPaint = paint,
            IsDynamicCanvas = dynamic,
            Ref = nodeRef
        };
}

/// <summary>
/// Per-node reconciliation engine mapping <see cref="StudioNode"/> trees into a WowUI <see cref="NodeArena"/>.
/// Preserves node identity across state updates so hover/active states, scroll offsets, focus, and CSS transitions stay intact.
/// </summary>
public sealed class StudioReconciler(NodeArena arena, NodeId container)
{
    private readonly NodeArena _arena = arena;
    private readonly NodeId _container = container;
    private readonly Dictionary<int, LiveRecord> _records = [];
    private readonly List<CanvasRecord> _canvases = [];
    private readonly List<Action> _metricHooks = [];
    private readonly Dictionary<string, ushort> _classAtomCache = new(StringComparer.Ordinal);
    private LiveRecord? _rootRecord;
    private bool _disposed;

    internal sealed class LiveRecord
    {
        public NodeId Node;
        public ElementTag Tag;
        public string? Key;
        public string? AppliedClass;
        public string? AppliedWindowRegion;
        public string? AppliedTitle;
        public string? AppliedText;
        public bool AppliedInert;
        public bool AppliedDisabled;
        public NodeVectorPathSpec? AppliedStaticVector;
        public StyleDeclaration? AppliedInlineStyle;
        public ExtendedLayoutStyle? AppliedExtendedLayout;
        public bool HasSemanticOverride;
        public SemanticsOverride AppliedSemantics;
        public int? AppliedTabIndex;
        public StudioNode? Descriptor;
        public readonly List<LiveRecord> Children = [];
        public readonly Dictionary<EventKind, Action<RoutedEvent>> AttachedListeners = [];
        public float LastCanvasWidth = -1f;
        public float LastCanvasHeight = -1f;
        public bool HasPaintedCanvas;
        public string? LastMetricText;
    }

    private sealed class CanvasRecord(LiveRecord record, Func<float, float, NodeVectorPathSpec?> paint)
    {
        public readonly LiveRecord Record = record;
        public Func<float, float, NodeVectorPathSpec?> Paint = paint;
    }

    public NodeId RootNode => _rootRecord?.Node ?? NodeId.None;
    public int LiveCanvasCount => _canvases.Count;

    public void Commit(StudioNode root)
    {
        if (_disposed) return;
        _canvases.Clear();
        _metricHooks.Clear();
        _rootRecord = Reconcile(_container, _rootRecord, root, beforeNode: NodeId.None, inheritedInert: false);
        RepaintCanvasesIfResizedOrDirty(forceAll: false);
    }

    public void RefreshMetrics()
    {
        if (_disposed) return;
        for (var i = 0; i < _metricHooks.Count; i++)
        {
            _metricHooks[i]();
        }
    }

    /// <summary>
    /// Repaints any canvas node whose layout size changed or has never painted yet, using live arena bounds.
    /// Zero DOM rebuild, zero relayout — only <see cref="DirtyFlags.Paint"/> is marked.
    /// </summary>
    public void RepaintCanvasesIfResizedOrDirty(bool forceAll)
    {
        if (_disposed || _canvases.Count == 0) return;
        var table = VectorPathTable.For(_arena);
        for (var i = 0; i < _canvases.Count; i++)
        {
            var canvas = _canvases[i];
            var rec = canvas.Record;
            if (!_arena.IsAlive(rec.Node)) continue;
            var box = _arena.GetBoxModel(rec.Node).ContentBox;
            float w = box.Width;
            float h = box.Height;
            if (w < 1f || h < 1f) continue;

            bool sizeChanged = MathF.Abs(w - rec.LastCanvasWidth) > 0.25f || MathF.Abs(h - rec.LastCanvasHeight) > 0.25f;
            if (!forceAll && rec.HasPaintedCanvas && !sizeChanged) continue;

            rec.LastCanvasWidth = w;
            rec.LastCanvasHeight = h;
            rec.HasPaintedCanvas = true;
            var spec = canvas.Paint(w, h);
            table.Set(_arena, rec.Node, spec);
        }
    }

    /// <summary>Repaints one specific canvas node (used by <see cref="StudioMotion"/> at frame cadence).</summary>
    public void RepaintCanvas(NodeId node, Func<float, float, NodeVectorPathSpec?> paint)
    {
        if (_disposed || node.IsNone || !_arena.IsAlive(node)) return;
        var box = _arena.GetBoxModel(node).ContentBox;
        if (box.Width < 1f || box.Height < 1f) return;
        var spec = paint(box.Width, box.Height);
        VectorPathTable.For(_arena).Set(_arena, node, spec);
        if (_records.TryGetValue(node.Index, out var rec))
        {
            rec.LastCanvasWidth = box.Width;
            rec.LastCanvasHeight = box.Height;
            rec.HasPaintedCanvas = true;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _canvases.Clear();
        _metricHooks.Clear();
        if (_rootRecord != null && _arena.IsAlive(_rootRecord.Node))
        {
            _arena.DestroySubtree(_rootRecord.Node);
        }
        _records.Clear();
        _rootRecord = null;
    }

    private LiveRecord Reconcile(NodeId parent, LiveRecord? existing, StudioNode next, NodeId beforeNode, bool inheritedInert)
    {
        bool canReuse = existing != null
            && _arena.IsAlive(existing.Node)
            && existing.Tag == next.Tag
            && string.Equals(existing.Key, next.Key, StringComparison.Ordinal);

        LiveRecord rec;
        if (canReuse)
        {
            rec = existing!;
        }
        else
        {
            if (existing != null)
            {
                DestroyRecord(existing);
            }
            var node = _arena.CreateNode(next.Tag, next.Id ?? next.Class ?? next.Tag.ToString());
            if (beforeNode.IsNone) _arena.AppendChild(parent, node);
            else _arena.InsertBefore(parent, node, beforeNode);
            rec = new LiveRecord { Node = node, Tag = next.Tag, Key = next.Key };
            _records[node.Index] = rec;
            if (next.ResetScrollOnKeyChange)
            {
                LayoutStyleTable.SetScrollOffset(_arena, node, 0f, 0f);
            }
        }

        rec.Descriptor = next;
        if (next.Ref != null)
        {
            next.Ref.Current = rec.Node;
            next.Ref.Arena = _arena;
        }

        bool isInert = inheritedInert || next.Inert;
        bool isDisabled = next.Disabled || isInert;

        // Sync CSS classes (only toggle changed atoms so transitions remain smooth).
        SyncClasses(rec, next.Class);

        // Sync data attributes for window chrome regions / debugging.
        if (!string.Equals(rec.AppliedWindowRegion, next.WindowRegion, StringComparison.Ordinal))
        {
            if (string.IsNullOrEmpty(next.WindowRegion))
                StyleResolver.RemoveDataAttribute(_arena, rec.Node, "data-window-region");
            else
                StyleResolver.SetDataAttribute(_arena, rec.Node, "data-window-region", next.WindowRegion);
            rec.AppliedWindowRegion = next.WindowRegion;
        }

        if (!string.Equals(rec.AppliedTitle, next.Title, StringComparison.Ordinal))
        {
            if (string.IsNullOrEmpty(next.Title))
                StyleResolver.RemoveDataAttribute(_arena, rec.Node, "data-title");
            else
                StyleResolver.SetDataAttribute(_arena, rec.Node, "data-title", next.Title);
            rec.AppliedTitle = next.Title;
        }

        if (rec.AppliedInert != isInert)
        {
            rec.AppliedInert = isInert;
            if (isInert) StyleResolver.SetDataAttribute(_arena, rec.Node, "data-inert", "true");
            else StyleResolver.RemoveDataAttribute(_arena, rec.Node, "data-inert");
        }

        // Sync ElementStateFlags.Disabled and TabIndex.
        if (rec.AppliedDisabled != next.Disabled)
        {
            rec.AppliedDisabled = next.Disabled;
            _arena.SetStateFlag(rec.Node, ElementStateFlags.Disabled, next.Disabled);
        }

        int? effectiveTab = isInert || next.Disabled ? null : next.TabIndex;
        if (rec.AppliedTabIndex != effectiveTab)
        {
            rec.AppliedTabIndex = effectiveTab;
            _arena.SetTabIndex(rec.Node, effectiveTab);
        }

        // Sync boundaries (IgnoreHitTest for inert overlays).
        var boundaries = NodeBoundaryFlags.None;
        if (isInert) boundaries |= NodeBoundaryFlags.IgnoreHitTest;
        if (next.IsDynamicCanvas) boundaries |= NodeBoundaryFlags.RepaintBoundary;
        if (_arena.GetBoundaries(rec.Node) != boundaries)
        {
            _arena.SetBoundaries(rec.Node, boundaries);
        }

        // Sync text / metric content.
        if (next.MetricReader != null)
        {
            var initial = next.MetricReader();
            if (!string.Equals(rec.AppliedText, initial, StringComparison.Ordinal))
            {
                _arena.SetText(rec.Node, initial);
                rec.AppliedText = initial;
                rec.LastMetricText = initial;
            }
            var capturedRec = rec;
            var reader = next.MetricReader;
            _metricHooks.Add(() =>
            {
                if (_disposed || !_arena.IsAlive(capturedRec.Node)) return;
                var val = reader();
                if (!string.Equals(capturedRec.LastMetricText, val, StringComparison.Ordinal))
                {
                    capturedRec.LastMetricText = val;
                    capturedRec.AppliedText = val;
                    _arena.SetText(capturedRec.Node, val);
                }
            });
        }
        else if (next.Tag != ElementTag.Input && !string.Equals(rec.AppliedText, next.Text, StringComparison.Ordinal))
        {
            _arena.SetText(rec.Node, next.Text);
            rec.AppliedText = next.Text;
        }

        // Sync semantics override.
        SyncSemantics(rec, next, isDisabled, isInert);

        // Sync extended layout style (applied directly to LayoutStyleTable, independent of StyleResolver cascade).
        SyncExtendedLayout(rec, next);

        // Sync inline style overrides (dynamic padding-left for macOS traffic lights, max-width for Browser player).
        SyncInlineStyle(rec, next);

        // Sync static Lucide icon or custom vector spec.
        if (next.DynamicVectorPaint != null)
        {
            _canvases.Add(new CanvasRecord(rec, next.DynamicVectorPaint));
            if (canReuse && rec.HasPaintedCanvas)
            {
                // Repaint immediately on descriptor rebuild so theme/dark/data changes appear on this frame.
                rec.HasPaintedCanvas = false;
            }
        }
        else if (!ReferenceEquals(rec.AppliedStaticVector, next.VectorSpec))
        {
            rec.AppliedStaticVector = next.VectorSpec;
            if (next.VectorSpec is { Layers.Length: > 0 })
                VectorPathTable.For(_arena).Set(_arena, rec.Node, next.VectorSpec);
            else
                VectorPathTable.TryGetFor(_arena)?.Clear(_arena, rec.Node);
        }

        // Sync routed event listeners via stable forwarding delegates.
        SyncEvent(rec, EventKind.Click, next.OnClick != null && !isDisabled && !isInert, static d => d.OnClick);
        SyncEvent(rec, EventKind.PointerDown, next.OnPointerDown != null || next.StopPointerBubble, static d => d.StopPointerBubble && d.OnPointerDown == null ? StopBubble : d.OnPointerDown);
        SyncEvent(rec, EventKind.PointerMove, next.OnPointerMove != null, static d => d.OnPointerMove);
        SyncEvent(rec, EventKind.PointerUp, next.OnPointerUp != null, static d => d.OnPointerUp);
        SyncEvent(rec, EventKind.PointerCancel, next.OnPointerCancel != null, static d => d.OnPointerCancel);
        SyncEvent(rec, EventKind.KeyDown, next.OnKeyDown != null, static d => d.OnKeyDown);
        SyncEvent(rec, EventKind.TextInput, next.OnTextInput != null, static d => d.OnTextInput);
        SyncEvent(rec, EventKind.Focus, next.OnFocus != null, static d => d.OnFocus);
        SyncEvent(rec, EventKind.Blur, next.OnBlur != null, static d => d.OnBlur);
        SyncEvent(rec, EventKind.Scroll, next.OnScroll != null, static d => d.OnScroll);

        // Allow custom controls (TextBox, Slider, Select) to wire state/TextEditModel.
        next.ConfigureNode?.Invoke(_arena, rec.Node);

        // Reconcile children (keyed first when keys exist, otherwise positional with tag match).
        ReconcileChildren(rec, next.Children, isInert);

        return rec;
    }

    private static readonly Action<RoutedEvent> StopBubble = e => e.StopPropagation();

    private void SyncClasses(LiveRecord rec, string? nextClass)
    {
        if (string.Equals(rec.AppliedClass, nextClass, StringComparison.Ordinal)) return;

        var oldSet = SplitClasses(rec.AppliedClass);
        var newSet = SplitClasses(nextClass);

        for (var i = 0; i < oldSet.Count; i++)
        {
            var name = oldSet[i];
            if (!ContainsOrdinal(newSet, name))
            {
                _arena.ToggleClass(rec.Node, InternClass(name), false);
            }
        }
        for (var i = 0; i < newSet.Count; i++)
        {
            var name = newSet[i];
            if (!ContainsOrdinal(oldSet, name))
            {
                _arena.ToggleClass(rec.Node, InternClass(name), true);
            }
        }
        rec.AppliedClass = nextClass;
    }

    private ushort InternClass(string name)
    {
        if (_classAtomCache.TryGetValue(name, out var atom)) return atom;
        atom = CssAtomRegistry.Intern(name);
        _classAtomCache[name] = atom;
        return atom;
    }

    private static List<string> SplitClasses(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return s_emptyStrings;
        var list = new List<string>(6);
        var span = raw.AsSpan();
        int i = 0;
        while (i < span.Length)
        {
            while (i < span.Length && char.IsWhiteSpace(span[i])) i++;
            int start = i;
            while (i < span.Length && !char.IsWhiteSpace(span[i])) i++;
            if (i > start) list.Add(span[start..i].ToString());
        }
        return list;
    }

    private static readonly List<string> s_emptyStrings = [];

    private static bool ContainsOrdinal(List<string> list, string target)
    {
        for (var i = 0; i < list.Count; i++)
            if (string.Equals(list[i], target, StringComparison.Ordinal)) return true;
        return false;
    }

    private void SyncSemantics(LiveRecord rec, StudioNode next, bool isDisabled, bool isInert)
    {
        bool needs = next.Role.HasValue || next.AriaLabel != null || next.AriaChecked.HasValue || isDisabled || isInert;
        if (!needs)
        {
            if (rec.HasSemanticOverride)
            {
                SemanticsTree.ClearSemantics(_arena, rec.Node);
                rec.HasSemanticOverride = false;
                rec.AppliedSemantics = default;
            }
            return;
        }

        var sem = new SemanticsOverride(
            Role: next.Role,
            Name: next.AriaLabel,
            IsEnabled: !isDisabled,
            IsChecked: next.AriaChecked,
            IsHidden: isInert ? true : null);
        if (!rec.HasSemanticOverride || rec.AppliedSemantics != sem)
        {
            SemanticsTree.SetSemantics(_arena, rec.Node, in sem);
            rec.HasSemanticOverride = true;
            rec.AppliedSemantics = sem;
        }
    }

    private void SyncExtendedLayout(LiveRecord rec, StudioNode next)
    {
        // Compute class-driven ExtendedLayoutStyle from StudioStyle plus any explicit descriptor override.
        ExtendedLayoutStyle? desired = StudioStyle.ResolveExtendedLayout(next.Class, next.MaxWidthPx, next.ExtendedLayout);
        if (desired is { } ext)
        {
            bool changed = !rec.AppliedExtendedLayout.HasValue || !ExtendedLayoutEquals(rec.AppliedExtendedLayout.Value, ext);
            if (changed)
            {
                LayoutStyleTable.SetStyle(_arena, rec.Node, in ext);
                rec.AppliedExtendedLayout = ext;
            }
        }
        else if (rec.AppliedExtendedLayout.HasValue)
        {
            LayoutStyleTable.For(_arena).Clear(_arena, rec.Node);
            rec.AppliedExtendedLayout = null;
        }
    }

    private static bool ExtendedLayoutEquals(in ExtendedLayoutStyle a, in ExtendedLayoutStyle b)
        => a.Position == b.Position
           && a.InsetTop == b.InsetTop && a.InsetRight == b.InsetRight && a.InsetBottom == b.InsetBottom && a.InsetLeft == b.InsetLeft
           && a.MinWidth == b.MinWidth && a.MaxWidth == b.MaxWidth && a.MinHeight == b.MinHeight && a.MaxHeight == b.MaxHeight
           && a.HasFlexShrink == b.HasFlexShrink && a.FlexShrink == b.FlexShrink
           && a.FlexBasis == b.FlexBasis
           && a.FlexWrap == b.FlexWrap
           && a.OverflowX == b.OverflowX && a.OverflowY == b.OverflowY
           && a.Display == b.Display
           && a.AlignSelf == b.AlignSelf
           && a.HasZIndex == b.HasZIndex && a.ZIndex == b.ZIndex
           && a.HasFlexDirection == b.HasFlexDirection && a.FlexDirection == b.FlexDirection
           && a.HasJustifyContent == b.HasJustifyContent && a.JustifyContent == b.JustifyContent
           && a.HasAlignItems == b.HasAlignItems && a.AlignItems == b.AlignItems;

    private void SyncInlineStyle(LiveRecord rec, StudioNode next)
    {
        StyleDeclaration? decl = next.InlineStyle;
        if (next.PaddingLeftPx is { } padLeft)
        {
            decl ??= new StyleDeclaration();
            decl.PaddingLeft = padLeft;
        }
        if (decl is null)
        {
            if (rec.AppliedInlineStyle is not null)
            {
                StyleResolver.ClearInlineStyle(_arena, rec.Node);
                rec.AppliedInlineStyle = null;
            }
            return;
        }
        StyleResolver.SetInlineStyle(_arena, rec.Node, decl);
        rec.AppliedInlineStyle = decl;
    }

    private void SyncEvent(LiveRecord rec, EventKind kind, bool want, Func<StudioNode, Action<RoutedEvent>?> selector)
    {
        bool has = rec.AttachedListeners.ContainsKey(kind);
        if (want && !has)
        {
            var captured = rec;
            Action<RoutedEvent> handler = e =>
            {
                if (_disposed || captured.AppliedInert || captured.Descriptor is null) return;
                var cb = selector(captured.Descriptor);
                cb?.Invoke(e);
            };
            rec.AttachedListeners[kind] = handler;
            _arena.AddEventListener(rec.Node, kind, handler);
        }
        else if (!want && has)
        {
            var old = rec.AttachedListeners[kind];
            rec.AttachedListeners.Remove(kind);
            if (_arena.IsAlive(rec.Node))
                _arena.RemoveEventListener(rec.Node, kind, old);
        }
    }

    private void ReconcileChildren(LiveRecord parent, List<StudioNode> nextChildren, bool inheritedInert)
    {
        var oldChildren = parent.Children;
        if (nextChildren.Count == 0 && oldChildren.Count == 0) return;

        // Build lookup by Key for keyed reuse.
        Dictionary<string, LiveRecord>? keyed = null;
        for (var i = 0; i < oldChildren.Count; i++)
        {
            var old = oldChildren[i];
            if (!string.IsNullOrEmpty(old.Key))
            {
                keyed ??= new Dictionary<string, LiveRecord>(StringComparer.Ordinal);
                keyed[old.Key] = old;
            }
        }

        var used = new HashSet<LiveRecord>();
        var result = new List<LiveRecord>(nextChildren.Count);

        for (var i = 0; i < nextChildren.Count; i++)
        {
            var childDesc = nextChildren[i];
            LiveRecord? match = null;
            if (!string.IsNullOrEmpty(childDesc.Key) && keyed != null && keyed.TryGetValue(childDesc.Key, out var keyedRec) && !used.Contains(keyedRec))
            {
                match = keyedRec;
            }
            else if (i < oldChildren.Count && string.IsNullOrEmpty(childDesc.Key) && string.IsNullOrEmpty(oldChildren[i].Key) && oldChildren[i].Tag == childDesc.Tag && !used.Contains(oldChildren[i]))
            {
                match = oldChildren[i];
            }

            if (match != null) used.Add(match);
            var rec = Reconcile(parent.Node, match, childDesc, beforeNode: NodeId.None, inheritedInert);
            result.Add(rec);
        }

        // Remove unused old children.
        for (var i = 0; i < oldChildren.Count; i++)
        {
            if (!used.Contains(oldChildren[i]))
            {
                DestroyRecord(oldChildren[i]);
            }
        }

        // Reorder DOM children when needed so visual/tab order matches descriptor order.
        NodeId nextSibling = NodeId.None;
        for (var i = result.Count - 1; i >= 0; i--)
        {
            var node = result[i].Node;
            if (!_arena.IsAlive(node)) continue;
            var currentNext = _arena.GetTopology(node).NextSibling;
            if (currentNext != nextSibling)
            {
                _arena.MoveBefore(parent.Node, node, nextSibling);
            }
            nextSibling = node;
        }

        oldChildren.Clear();
        oldChildren.AddRange(result);
    }

    private void DestroyRecord(LiveRecord rec)
    {
        for (var i = 0; i < rec.Children.Count; i++)
        {
            DestroyRecord(rec.Children[i]);
        }
        rec.Children.Clear();
        rec.AttachedListeners.Clear();
        _records.Remove(rec.Node.Index);
        if (_arena.IsAlive(rec.Node))
        {
            VectorPathTable.TryGetFor(_arena)?.Clear(_arena, rec.Node);
            TextInputStateTable.TryGetFor(_arena)?.Clear(_arena, rec.Node);
            _arena.DestroySubtree(rec.Node);
        }
    }
}
