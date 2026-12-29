using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Style;

namespace Relay;

/// <summary>
/// Pixel-faithful WowUI implementations of the three interactive primitives used by AudioRelaySharp:
/// Slider (<c>.aw-slider</c>), TextBox (<c>.entry</c>), and ComboBox dropdown (<c>.field</c>).
/// </summary>
public static class StudioControls
{
    /// <summary>
    /// Exact visual replica of AwAUI's Slider styled by <c>StudioStyle.Css</c>:
    /// 4px rounded track, filled accent range, 16px circular thumb with accent border and hover/active halo.
    /// </summary>
    public static StudioNode Slider(
        double minimum,
        double maximum,
        double value,
        Action<double>? onChanged,
        bool disabled = false,
        string? valueText = null,
        double smallChange = 1)
    {
        double span = Math.Max(1e-9, maximum - minimum);
        double clamped = Math.Clamp(value, minimum, maximum);
        float ratio = (float)((clamped - minimum) / span);
        var trackRef = new StudioNodeRef();

        bool HasPointerCapture(RoutedEvent e)
        {
            return trackRef.Arena is { } arena
                && !e.CurrentTarget.IsNone
                && arena.GetPointerCapture(e.PointerId) == e.CurrentTarget;
        }

        void UpdateFromPointer(float pointerX)
        {
            if (disabled || onChanged == null) return;
            var rect = trackRef.BorderBox;
            if (rect.Width < 1f) return;
            double nextRatio = Math.Clamp((pointerX - rect.X) / rect.Width, 0.0, 1.0);
            double raw = minimum + nextRatio * span;
            if (smallChange > 0)
            {
                raw = minimum + Math.Round((raw - minimum) / smallChange) * smallChange;
            }
            double snapped = Math.Clamp(raw, minimum, maximum);
            if (Math.Abs(snapped - clamped) > 1e-6)
            {
                clamped = snapped;
                onChanged(snapped);
            }
        }

        var track = new StudioNode
        {
            Tag = ElementTag.Div,
            Class = "aw-slider-track",
            Ref = trackRef
        };
        var range = new StudioNode
        {
            Tag = ElementTag.Div,
            Class = "aw-slider-range",
            InlineStyle = new StyleDeclaration { WidthLength = CssLength.Percent(Math.Clamp(ratio * 100f, 0f, 100f)) }
        };
        float pct = Math.Clamp(ratio * 100f, 0f, 100f);
        var thumbExt = new ExtendedLayoutStyle
        {
            Position = PositionType.Absolute,
            InsetTop = LayoutLength.Px(4f),
            InsetLeft = LayoutLength.Percent(pct),
            HasFlexShrink = true,
            FlexShrink = 0f,
            HasZIndex = true,
            ZIndex = 2
        };
        var thumb = new StudioNode
        {
            Tag = ElementTag.Div,
            Class = "aw-slider-thumb aw-slider-thumb-abs",
            ExtendedLayout = thumbExt,
            InlineStyle = new StyleDeclaration
            {
                TranslateX = -9f
            }
        };
        track.Add(range);

        return new StudioNode
        {
            Tag = ElementTag.Div,
            Class = disabled ? "aw-slider disabled" : "aw-slider",
            Disabled = disabled,
            TabIndex = disabled ? null : 0,
            Role = SemanticsRole.None,
            AriaLabel = valueText ?? $"{Math.Round(clamped)}",
            StopPointerBubble = true,
            OnPointerDown = disabled ? null : e =>
            {
                if (trackRef.Arena is { } arena && !e.CurrentTarget.IsNone)
                    arena.SetPointerCapture(e.CurrentTarget, e.PointerId);
                UpdateFromPointer(e.PointerX);
                e.StopPropagation();
            },
            OnPointerMove = disabled ? null : e =>
            {
                if (!HasPointerCapture(e)) return;
                UpdateFromPointer(e.PointerX);
                e.StopPropagation();
            },
            OnPointerUp = disabled ? null : e =>
            {
                if (!HasPointerCapture(e)) return;
                if (trackRef.Arena is { } arena && !e.CurrentTarget.IsNone)
                    arena.ReleasePointerCapture(e.CurrentTarget, e.PointerId);
                e.StopPropagation();
            },
            OnPointerCancel = disabled ? null : e =>
            {
                if (trackRef.Arena is { } arena && !e.CurrentTarget.IsNone)
                    arena.ReleasePointerCapture(e.CurrentTarget, e.PointerId);
            },
            OnKeyDown = disabled || onChanged == null ? null : e =>
            {
                double step = smallChange > 0 ? smallChange : 1;
                var key = (VirtualKey)e.KeyCode;
                if (key is VirtualKey.Left or VirtualKey.Down) { onChanged(Math.Clamp(clamped - step, minimum, maximum)); e.PreventDefault(); }
                else if (key is VirtualKey.Right or VirtualKey.Up) { onChanged(Math.Clamp(clamped + step, minimum, maximum)); e.PreventDefault(); }
                else if (key == VirtualKey.Home) { onChanged(minimum); e.PreventDefault(); }
                else if (key == VirtualKey.End) { onChanged(maximum); e.PreventDefault(); }
            },
            Children = { track, thumb }
        };
    }

    /// <summary>
    /// Stateful text editor registry preserving <see cref="TextEditModel"/> caret, selection, undo stack,
    /// and IME state across UI rebuilds keyed by logical input ID.
    /// </summary>
    public sealed class TextBoxStore
    {
        private readonly Dictionary<string, TextEditModel> _models = new(StringComparer.Ordinal);

        public TextEditModel GetOrCreate(string id, string initialText)
        {
            if (!_models.TryGetValue(id, out var model))
            {
                model = new TextEditModel(initialText, isMultiline: false);
                _models[id] = model;
            }
            return model;
        }
    }

    /// <summary>
    /// Single-line editable text box matching <c>.app .entry</c> with placeholder, caret, selection,
    /// clipboard shortcuts, IME composition, and Enter submit.
    /// </summary>
    public static StudioNode TextBox(
        TextBoxStore store,
        IStudioPlatformServices platform,
        string id,
        string text,
        string placeholder,
        Action<string> onChanged,
        Action onSubmit,
        Action requestRedraw)
    {
        var model = store.GetOrCreate(id, text);
        var focused = false;
        var inputRef = new StudioNodeRef();

        // Sync external resets (e.g. clearing manual address after Connect) without disturbing active typing.
        if (!string.Equals(model.Text, text, StringComparison.Ordinal))
        {
            if (text.Length == 0 || !focused)
            {
                model.SetText(text);
            }
        }

        void SyncNode(NodeArena arena, NodeId node)
        {
            bool showPlaceholder = model.DisplayText.Length == 0 && !model.IsComposing;
            string rendered = showPlaceholder ? placeholder : model.DisplayText;
            arena.SetText(node, rendered);
            arena.ToggleClass(node, CssAtomRegistry.Intern("placeholder"), showPlaceholder);
            TextInputStateTable.For(arena).UpdateCaretAndSelection(
                arena,
                node,
                caretIndex: showPlaceholder ? 0 : model.DisplayCaretIndex,
                selectionStart: showPlaceholder ? 0 : model.SelectionStart,
                selectionEnd: showPlaceholder ? 0 : model.SelectionEnd,
                isShowingPlaceholder: showPlaceholder,
                isReadOnly: false,
                hideCaret: showPlaceholder && model.Text.Length == 0 && !focused);
            arena.MarkDirty(node, DirtyFlags.Paint);
        }

        return new StudioNode
        {
            Tag = ElementTag.Input,
            Id = id,
            Key = "entry-" + id,
            Class = model.DisplayText.Length == 0 ? "entry placeholder" : "entry",
            Role = SemanticsRole.TextBox,
            AriaLabel = placeholder,
            TabIndex = 0,
            Ref = inputRef,
            StopPointerBubble = true,
            ConfigureNode = SyncNode,
            OnPointerDown = e =>
            {
                focused = true;
                if (inputRef.Arena is { } arena && !e.CurrentTarget.IsNone)
                {
                    arena.SetStateFlag(e.CurrentTarget, ElementStateFlags.Focus, true);
                    if (platform.TextMeasurer != null)
                    {
                        var box = arena.GetBoxModel(e.CurrentTarget).ContentBox;
                        var relX = MathF.Max(0f, e.PointerX - box.X);
                        var fontSize = StyleResolver.GetComputedStyle(arena, e.CurrentTarget).FontSize;
                        if (fontSize <= 0f) fontSize = 14f;
                        model.MoveCaretToX(platform.TextMeasurer, relX, fontSize, (e.Modifiers & KeyModifiers.Shift) != 0);
                    }
                    SyncNode(arena, e.CurrentTarget);
                }
                e.StopPropagation();
            },
            OnFocus = e =>
            {
                focused = true;
                if (inputRef.Arena is { } arena && !e.CurrentTarget.IsNone)
                {
                    arena.SetStateFlag(e.CurrentTarget, ElementStateFlags.Focus, true);
                    SyncNode(arena, e.CurrentTarget);
                }
                requestRedraw();
            },
            OnBlur = e =>
            {
                focused = false;
                if (inputRef.Arena is { } arena && !e.CurrentTarget.IsNone)
                {
                    arena.SetStateFlag(e.CurrentTarget, ElementStateFlags.Focus, false);
                    SyncNode(arena, e.CurrentTarget);
                }
                requestRedraw();
            },
            OnTextInput = e =>
            {
                if (string.IsNullOrEmpty(e.Text)) return;
                if (e.IsIncrementalTextInput) model.InsertText(e.Text);
                else model.SetText(e.Text);
                onChanged(model.Text);
                if (inputRef.Arena is { } arena && !e.CurrentTarget.IsNone) SyncNode(arena, e.CurrentTarget);
                e.PreventDefault();
                e.StopPropagation();
            },
            OnKeyDown = e =>
            {
                var key = (VirtualKey)e.KeyCode;
                bool ctrl = (e.Modifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;
                bool shift = (e.Modifiers & KeyModifiers.Shift) != 0;
                bool changed = false;
                bool handled = true;

                if (key == VirtualKey.Enter)
                {
                    onSubmit();
                    e.PreventDefault();
                    e.StopPropagation();
                    return;
                }
                if (ctrl)
                {
                    switch (key)
                    {
                        case VirtualKey.A: model.SelectAll(); break;
                        case VirtualKey.C:
                            if (model.HasSelection) _ = platform.Clipboard.SetTextAsync(model.SelectedText);
                            break;
                        case VirtualKey.X:
                            if (model.HasSelection)
                            {
                                _ = platform.Clipboard.SetTextAsync(model.SelectedText);
                                changed = model.Backspace();
                            }
                            break;
                        case VirtualKey.V:
                            _ = PasteAsync(model, platform, () =>
                            {
                                onChanged(model.Text);
                                if (inputRef.Arena is { } a && !inputRef.Current.IsNone) SyncNode(a, inputRef.Current);
                                requestRedraw();
                            });
                            break;
                        case VirtualKey.Z: changed = shift ? model.Redo() : model.Undo(); break;
                        case VirtualKey.Y: changed = model.Redo(); break;
                        default: handled = false; break;
                    }
                }
                else
                {
                    switch (key)
                    {
                        case VirtualKey.Backspace: changed = model.Backspace(); break;
                        case VirtualKey.Delete: changed = model.Delete(); break;
                        case VirtualKey.Left: model.MoveLeft(shift); break;
                        case VirtualKey.Right: model.MoveRight(shift); break;
                        case VirtualKey.Home: model.MoveHome(shift); break;
                        case VirtualKey.End: model.MoveEnd(shift); break;
                        default: handled = false; break;
                    }
                }

                if (handled)
                {
                    if (changed) onChanged(model.Text);
                    if (inputRef.Arena is { } arena && !e.CurrentTarget.IsNone) SyncNode(arena, e.CurrentTarget);
                    e.PreventDefault();
                    e.StopPropagation();
                }
            }
        };
    }

    private static async Task PasteAsync(TextEditModel model, IStudioPlatformServices platform, Action done)
    {
        try
        {
            var clip = await platform.Clipboard.GetTextAsync().ConfigureAwait(false);
            if (!string.IsNullOrEmpty(clip))
            {
                platform.Post(() =>
                {
                    model.InsertText(clip);
                    done();
                });
            }
        }
        catch (Exception) { }
    }

    /// <summary>
    /// Audio device ComboBox trigger and inline dropdown menu matching <c>.field</c> aesthetics.
    /// </summary>
    public static StudioNode Select(
        string key,
        string[] items,
        int selectedIndex,
        bool isOpen,
        bool disabled,
        Action toggleOpen,
        Action<int> selectIndex)
    {
        string currentLabel = selectedIndex >= 0 && selectedIndex < items.Length ? items[selectedIndex] : "";
        var wrapper = new StudioNode
        {
            Tag = ElementTag.Div,
            Key = "select-" + key,
            Class = disabled ? "select-wrap dim" : "select-wrap"
        };

        var trigger = new StudioNode
        {
            Tag = ElementTag.Button,
            Class = isOpen ? "field open" : "field",
            Disabled = disabled,
            Role = SemanticsRole.Button,
            AriaLabel = currentLabel,
            TabIndex = disabled ? null : 0,
            OnClick = disabled ? null : e => { toggleOpen(); e.StopPropagation(); },
            Children =
            {
                StudioNode.TextNode(currentLabel, "field-label grow"),
                StudioNode.Div("field-chevron")
            }
        };
        wrapper.Add(trigger);

        if (isOpen && !disabled)
        {
            var menu = StudioNode.Div("select-menu");
            menu.StopPointerBubble = true;
            for (int i = 0; i < items.Length; i++)
            {
                int slot = i;
                bool active = i == selectedIndex;
                var opt = StudioNode.Button(
                    active ? "select-item active" : "select-item",
                    () => selectIndex(slot),
                    StudioNode.TextNode(items[i], "grow"));
                opt.Role = SemanticsRole.ListItem;
                opt.AriaChecked = active;
                menu.Add(opt);
            }
            wrapper.Add(menu);
        }

        return wrapper;
    }
}
