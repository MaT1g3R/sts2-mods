using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Debug;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using Sts2McpBridge.Actions;
using Sts2McpBridge.Config;
using Sts2McpBridge.Runtime;
using Sts2McpBridge.State;

namespace Sts2McpBridge.Verify;

public sealed record UiPositionDto(float X, float Y);

public sealed record UiInteractRequest(
    string Action,
    string? NodePath,
    UiPositionDto? Position,
    string? Text,
    bool? Submit,
    string? Key,
    IReadOnlyList<string>? Modifiers,
    int? DeltaY,
    IReadOnlyList<string>? FilePaths,
    bool WaitForIdle,
    int TimeoutMs,
    bool IncludeState);

public static class VerifySceneAndUiService
{
    public static object InspectSceneTree(
        string? rootPath,
        string? typeFilter,
        string? nameFilter,
        int? maxDepth,
        bool? includeRects,
        bool includeText,
        int? maxNodes,
        string? detail = null)
    {
        NGame game = NGame.Instance ?? throw new InvalidOperationException("NGame.Instance is unavailable.");
        Window rootWindow = game.GetTree()?.Root ?? throw new InvalidOperationException("SceneTree root is unavailable.");

        Node startNode = string.IsNullOrWhiteSpace(rootPath)
            ? rootWindow
            : rootWindow.GetNodeOrNull(rootPath) ?? throw new ArgumentException($"SceneTree node '{rootPath}' was not found.");

        string detailLevel = NormalizeSceneDetail(detail);
        bool effectiveRects = detailLevel switch
        {
            "paths" => false,
            "summary" => includeRects ?? false,
            _ => includeRects ?? true,
        };
        bool effectiveText = detailLevel != "paths" && includeText;

        string? tf = string.IsNullOrWhiteSpace(typeFilter) ? null : typeFilter.Trim();
        string? nf = string.IsNullOrWhiteSpace(nameFilter) ? null : nameFilter.Trim();
        bool filtered = tf != null || nf != null;
        int depthLimit = Math.Clamp(maxDepth ?? 12, 1, 64);
        int defaultLimit = filtered ? 5000 : 500;
        int nodeLimit = Math.Clamp(maxNodes ?? defaultLimit, 1, 15000);

        int visited = 0;
        bool truncated = false;

        if (filtered)
        {
            var matches = new List<SceneTreeNodeDto>();
            CollectFiltered(startNode, 0);
            return new
            {
                root_path = startNode.GetPath().ToString(),
                visited_count = visited,
                truncated,
                matches,
            };

            void CollectFiltered(Node node, int depth)
            {
                if (visited >= nodeLimit)
                {
                    truncated = true;
                    return;
                }
                visited++;

                Type t = node.GetType();
                string nodeName = node.Name.ToString();
                bool typeMatches = tf == null ||
                    t.Name.Contains(tf, StringComparison.OrdinalIgnoreCase) ||
                    (t.FullName?.Contains(tf, StringComparison.OrdinalIgnoreCase) ?? false);
                bool nameMatches = nf == null || nodeName.Contains(nf, StringComparison.OrdinalIgnoreCase);

                if (typeMatches && nameMatches)
                {
                    matches.Add(BuildNodeSummary(node, detailLevel, effectiveRects, effectiveText, children: null));
                }

                if (depth >= depthLimit)
                {
                    return;
                }

                foreach (Node child in node.GetChildren())
                {
                    if (visited >= nodeLimit)
                    {
                        truncated = true;
                        break;
                    }
                    CollectFiltered(child, depth + 1);
                }
            }
        }

        SceneTreeNodeDto tree = BuildTreeNode(startNode, 0);
        return new
        {
            root_path = startNode.GetPath().ToString(),
            visited_count = visited,
            truncated,
            tree,
        };

        SceneTreeNodeDto BuildTreeNode(Node node, int depth)
        {
            visited++;
            var children = new List<SceneTreeNodeDto>();
            if (depth < depthLimit)
            {
                foreach (Node child in node.GetChildren())
                {
                    if (visited >= nodeLimit)
                    {
                        truncated = true;
                        break;
                    }
                    children.Add(BuildTreeNode(child, depth + 1));
                }
            }

            return BuildNodeSummary(node, detailLevel, effectiveRects, effectiveText, children);
        }
    }

    internal static string NormalizeSceneDetail(string? rawDetail)
    {
        if (string.IsNullOrWhiteSpace(rawDetail))
        {
            return "full";
        }
        return rawDetail.Trim().ToLowerInvariant() switch
        {
            "paths" => "paths",
            "summary" => "summary",
            "full" => "full",
            _ => throw new ArgumentException($"Unsupported inspect_scene_tree detail level '{rawDetail}'. Expected paths, summary, or full.", nameof(rawDetail)),
        };
    }

    public static object ReadNodeProperty(string nodePath, IReadOnlyList<string> memberNames)
    {
        if (string.IsNullOrWhiteSpace(nodePath))
        {
            throw new ArgumentException("Parameter 'node_path' is required.", nameof(nodePath));
        }
        if (memberNames == null || memberNames.Count == 0)
        {
            throw new ArgumentException("Parameter 'member_names' must contain at least one member name.", nameof(memberNames));
        }

        NGame game = NGame.Instance ?? throw new InvalidOperationException("NGame.Instance is unavailable.");
        Node node = game.GetTree()?.Root?.GetNodeOrNull(nodePath)
            ?? throw new ArgumentException($"SceneTree node '{nodePath}' was not found.");

        Type nodeType = node.GetType();
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);

        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy;

        foreach (string rawMember in memberNames)
        {
            if (string.IsNullOrWhiteSpace(rawMember))
            {
                continue;
            }
            string member = rawMember.Trim();
            try
            {
                PropertyInfo? prop = nodeType.GetProperty(member, flags);
                if (prop != null && prop.GetIndexParameters().Length == 0)
                {
                    values[member] = SafeSerializeValue(prop.GetValue(node));
                    continue;
                }

                FieldInfo? field = nodeType.GetField(member, flags);
                if (field != null)
                {
                    values[member] = SafeSerializeValue(field.GetValue(node));
                    continue;
                }

                Variant godotVal = node.Get(member);
                if (godotVal.VariantType != Variant.Type.Nil)
                {
                    values[member] = SafeSerializeValue(godotVal.Obj);
                    continue;
                }

                errors[member] = $"Member '{member}' not found on {nodeType.Name}.";
            }
            catch (Exception ex)
            {
                errors[member] = ex.Message;
            }
        }

        return new
        {
            node_path = node.GetPath().ToString(),
            type = nodeType.FullName ?? nodeType.Name,
            values,
            errors,
        };
    }

    public static Task<ActionOutcome> UiInteractAsync(
        MainThreadPump pump,
        UiInteractRequest req,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Action))
        {
            throw new ArgumentException("Parameter 'action' is required.", nameof(req.Action));
        }

        string verb = req.Action.Trim().ToLowerInvariant();
        return ActionExecutionHelper.ExecuteSyncAsync(pump, BridgeMode.Verify, $"ui_interact:{verb}", req.WaitForIdle, req.TimeoutMs, req.IncludeState, () =>
        {
            NGame game = NGame.Instance ?? throw new InvalidOperationException("NGame.Instance is unavailable.");
            Viewport viewport = game.GetViewport() ?? throw new InvalidOperationException("Game viewport is unavailable.");
            Window root = game.GetTree()?.Root ?? throw new InvalidOperationException("SceneTree root is unavailable.");

            switch (verb)
            {
                case "click":
                    return ExecuteClick(root, viewport, req.NodePath, req.Position);

                case "right_click":
                    return ExecuteMouseButton(root, viewport, req.NodePath, req.Position, MouseButton.Right, "right_click");

                case "hover":
                {
                    Vector2 pos = ResolveTargetPosition(root, req.NodePath, req.Position);
                    PushMouseMotionEvent(viewport, pos);
                    return $"Dispatched hover at ({pos.X:0.#}, {pos.Y:0.#}).";
                }

                case "type_text":
                    return ExecuteTypeText(root, viewport, req.NodePath, req.Text ?? string.Empty, req.Submit ?? false);

                case "press_key":
                    return ExecutePressKey(viewport, req.Key, req.Modifiers);

                case "scroll":
                {
                    Vector2 pos = ResolveTargetPosition(root, req.NodePath, req.Position);
                    int delta = req.DeltaY ?? -1;
                    MouseButton btn = delta > 0 ? MouseButton.WheelUp : MouseButton.WheelDown;
                    int steps = Math.Clamp(Math.Abs(delta), 1, 20);
                    for (int i = 0; i < steps; i++)
                    {
                        PushMouseButtonEvent(viewport, pos, btn, pressed: true);
                        PushMouseButtonEvent(viewport, pos, btn, pressed: false);
                    }
                    return $"Dispatched scroll ({btn} x{steps}) at ({pos.X:0.#}, {pos.Y:0.#}).";
                }

                case "drop_files":
                {
                    if (req.FilePaths == null || req.FilePaths.Count == 0)
                    {
                        throw new ArgumentException("Parameter 'file_paths' is required for action 'drop_files'.");
                    }
                    FileDropHandler.OnFilesDropped(req.FilePaths.ToArray());
                    return $"Invoked FileDropHandler.OnFilesDropped with {req.FilePaths.Count} file(s).";
                }

                default:
                    throw new ArgumentException($"Unsupported ui_interact action '{req.Action}'.");
            }
        }, ct);
    }

    private static string ExecuteClick(Window root, Viewport viewport, string? nodePath, UiPositionDto? position)
    {
        if (!string.IsNullOrWhiteSpace(nodePath) && position == null)
        {
            Node target = root.GetNodeOrNull(nodePath)
                ?? throw new InvalidActionException($"Node '{nodePath}' was not found.");

            if (target is NClickableControl clickable)
            {
                if (!clickable.IsEnabled)
                {
                    throw new InvalidActionException($"Control '{nodePath}' is disabled.");
                }
                clickable.ForceClick();
                return $"ForceClick invoked on '{nodePath}'.";
            }

            if (target is BaseButton baseBtn)
            {
                if (baseBtn.Disabled)
                {
                    throw new InvalidActionException($"Button '{nodePath}' is disabled.");
                }
                if (baseBtn.ToggleMode)
                {
                    baseBtn.ButtonPressed = !baseBtn.ButtonPressed;
                }
                baseBtn.EmitSignal(BaseButton.SignalName.Pressed);
                return $"Emitted Pressed on BaseButton '{nodePath}'.";
            }
        }

        return ExecuteMouseButton(root, viewport, nodePath, position, MouseButton.Left, "click");
    }

    private static string ExecuteMouseButton(
        Window root,
        Viewport viewport,
        string? nodePath,
        UiPositionDto? position,
        MouseButton button,
        string label)
    {
        Vector2 pos = ResolveTargetPosition(root, nodePath, position);
        PushMouseMotionEvent(viewport, pos);
        PushMouseButtonEvent(viewport, pos, button, pressed: true);
        PushMouseButtonEvent(viewport, pos, button, pressed: false);
        return $"Dispatched {label} at ({pos.X:0.#}, {pos.Y:0.#}).";
    }

    private static void PushMouseMotionEvent(Viewport viewport, Vector2 pos)
    {
        var motion = new InputEventMouseMotion
        {
            Position = pos,
            GlobalPosition = pos,
        };
        viewport.PushInput(motion, inLocalCoords: true);
    }

    private static void PushMouseButtonEvent(Viewport viewport, Vector2 pos, MouseButton button, bool pressed)
    {
        var ev = new InputEventMouseButton
        {
            ButtonIndex = button,
            Pressed = pressed,
            Position = pos,
            GlobalPosition = pos,
            ButtonMask = pressed ? (MouseButtonMask)(1 << ((int)button - 1)) : 0,
        };
        viewport.PushInput(ev, inLocalCoords: true);
    }

    private static string ExecuteTypeText(Window root, Viewport viewport, string? nodePath, string text, bool submit)
    {
        Control? target = null;
        if (!string.IsNullOrWhiteSpace(nodePath))
        {
            target = root.GetNodeOrNull(nodePath) as Control
                ?? throw new InvalidActionException($"Control '{nodePath}' was not found.");
            target.GrabFocus();
        }
        else
        {
            target = viewport.GuiGetFocusOwner();
        }

        if (target is LineEdit lineEdit)
        {
            bool hasNewline = text.EndsWith('\n');
            string clean = text.TrimEnd('\r', '\n');
            lineEdit.Text = clean;
            lineEdit.CaretColumn = clean.Length;
            lineEdit.EmitSignal(LineEdit.SignalName.TextChanged, clean);
            if (submit || hasNewline)
            {
                lineEdit.EmitSignal(LineEdit.SignalName.TextSubmitted, clean);
            }
            return $"Typed {clean.Length} chars into LineEdit '{lineEdit.GetPath()}'.";
        }

        if (target is TextEdit textEdit)
        {
            textEdit.Text = text;
            textEdit.EmitSignal(TextEdit.SignalName.TextChanged);
            return $"Typed {text.Length} chars into TextEdit '{textEdit.GetPath()}'.";
        }

        foreach (char ch in text)
        {
            Key key = CharToKey(ch);
            var down = new InputEventKey
            {
                Pressed = true,
                Keycode = key,
                Unicode = ch,
                ShiftPressed = char.IsUpper(ch),
            };
            var up = new InputEventKey
            {
                Pressed = false,
                Keycode = key,
                Unicode = ch,
                ShiftPressed = char.IsUpper(ch),
            };
            viewport.PushInput(down);
            viewport.PushInput(up);
        }

        if (submit)
        {
            ExecutePressKey(viewport, "Enter", null);
        }

        return $"Synthesised {text.Length} key event(s).";
    }

    private static string ExecutePressKey(Viewport viewport, string? keyName, IReadOnlyList<string>? modifiers)
    {
        if (string.IsNullOrWhiteSpace(keyName))
        {
            throw new ArgumentException("Parameter 'key' is required for action 'press_key'.");
        }

        Key key = ParseKeyCode(keyName);
        bool ctrl = false;
        bool shift = false;
        bool alt = false;
        bool meta = false;

        if (modifiers != null)
        {
            foreach (string mod in modifiers)
            {
                switch (mod.Trim().ToLowerInvariant())
                {
                    case "ctrl":
                    case "control":
                        ctrl = true;
                        break;
                    case "shift":
                        shift = true;
                        break;
                    case "alt":
                        alt = true;
                        break;
                    case "meta":
                    case "super":
                    case "cmd":
                        meta = true;
                        break;
                }
            }
        }

        var down = new InputEventKey
        {
            Pressed = true,
            Keycode = key,
            PhysicalKeycode = key,
            CtrlPressed = ctrl,
            ShiftPressed = shift,
            AltPressed = alt,
            MetaPressed = meta,
        };
        var up = new InputEventKey
        {
            Pressed = false,
            Keycode = key,
            PhysicalKeycode = key,
            CtrlPressed = ctrl,
            ShiftPressed = shift,
            AltPressed = alt,
            MetaPressed = meta,
        };
        viewport.PushInput(down);
        viewport.PushInput(up);
        return $"Pressed key '{key}'.";
    }

    private static Vector2 ResolveTargetPosition(Window root, string? nodePath, UiPositionDto? position)
    {
        if (position != null)
        {
            return new Vector2(position.X, position.Y);
        }

        if (string.IsNullOrWhiteSpace(nodePath))
        {
            throw new ArgumentException("Either 'node_path' or 'position' must be supplied.");
        }

        Node node = root.GetNodeOrNull(nodePath)
            ?? throw new InvalidActionException($"Node '{nodePath}' was not found.");
        if (node is not Control control)
        {
            throw new ArgumentException($"Node '{nodePath}' is a '{node.GetType().Name}', not a Control.");
        }

        return control.GetGlobalTransformWithCanvas() * (control.Size * 0.5f);
    }

    private sealed record SceneTreeNodeDto
    {
        [JsonPropertyName("path")]
        public string Path { get; init; } = string.Empty;

        [JsonPropertyName("name")]
        public string Name { get; init; } = string.Empty;

        [JsonPropertyName("type")]
        public string Type { get; init; } = string.Empty;

        [JsonPropertyName("full_type")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? FullType { get; init; }

        [JsonPropertyName("visible")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? Visible { get; init; }

        [JsonPropertyName("visible_in_tree")]
        public bool VisibleInTree { get; init; }

        [JsonPropertyName("is_enabled")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? IsEnabled { get; init; }

        [JsonPropertyName("global_rect")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public object? GlobalRect { get; init; }

        [JsonPropertyName("text")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Text { get; init; }

        [JsonPropertyName("children")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public IReadOnlyList<SceneTreeNodeDto>? Children { get; init; }
    }

    private static SceneTreeNodeDto BuildNodeSummary(
        Node node,
        string detailLevel,
        bool includeRects,
        bool includeText,
        IReadOnlyList<SceneTreeNodeDto>? children)
    {
        bool isPaths = detailLevel == "paths";
        return new SceneTreeNodeDto
        {
            Path = node.GetPath().ToString(),
            Name = node.Name.ToString(),
            Type = node.GetType().Name,
            FullType = detailLevel == "full" ? node.GetType().FullName : null,
            Visible = isPaths ? null : ((node as CanvasItem)?.Visible ?? true),
            VisibleInTree = (node as CanvasItem)?.IsVisibleInTree() ?? true,
            IsEnabled = isPaths ? null : ReadIsEnabled(node),
            GlobalRect = includeRects ? ReadRectDto(node) : null,
            Text = includeText ? ReadNodeText(node) : null,
            Children = children,
        };
    }

    private static bool? ReadIsEnabled(Node node)
    {
        if (node is NClickableControl clickable)
        {
            return clickable.IsEnabled;
        }
        if (node is BaseButton btn)
        {
            return !btn.Disabled;
        }
        return null;
    }

    private static object? ReadRectDto(Node node)
    {
        if (node is not Control ctrl)
        {
            return null;
        }
        Rect2 r = ctrl.GetGlobalRect();
        return new { x = r.Position.X, y = r.Position.Y, width = r.Size.X, height = r.Size.Y };
    }

    private static string? ReadNodeText(Node node)
    {
        return node switch
        {
            MegaLabel ml => ml.Text,
            MegaRichTextLabel mrtl => mrtl.Text,
            Label l => l.Text,
            RichTextLabel rtl => rtl.Text,
            LineEdit le => le.Text,
            TextEdit te => te.Text,
            Button b => b.Text,
            _ => null,
        };
    }

    internal static object? SafeSerializeValue(object? value, int depth = 0, HashSet<object>? visited = null)
    {
        if (value == null)
        {
            return null;
        }

        if (value is string or bool or byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal)
        {
            return value;
        }

        if (value is Enum or Guid or DateTime or DateTimeOffset or TimeSpan)
        {
            return value.ToString();
        }

        if (value is Vector2 v2) return new { x = v2.X, y = v2.Y };
        if (value is Vector2I v2i) return new { x = v2i.X, y = v2i.Y };
        if (value is Rect2 rect) return new { x = rect.Position.X, y = rect.Position.Y, width = rect.Size.X, height = rect.Size.Y };
        if (value is Color c) return new { r = c.R, g = c.G, b = c.B, a = c.A };
        if (value is NodePath np) return np.ToString();
        if (value is StringName sn) return sn.ToString();
        if (value is ModelId mid) return mid.ToString();
        if (value is LocString ls) return ls.GetFormattedText();

        if (depth >= 4)
        {
            return value.ToString();
        }

        visited ??= new HashSet<object>(ReferenceEqualityComparer.Instance);
        if (!value.GetType().IsValueType && !visited.Add(value))
        {
            return $"<cycle:{value.GetType().Name}>";
        }

        try
        {
            if (value is IDictionary dict)
            {
                var result = new Dictionary<string, object?>(StringComparer.Ordinal);
                int count = 0;
                foreach (DictionaryEntry entry in dict)
                {
                    if (count++ >= 64)
                    {
                        break;
                    }
                    string k = entry.Key?.ToString() ?? "<null>";
                    result[k] = SafeSerializeValue(entry.Value, depth + 1, visited);
                }
                return result;
            }

            if (value is IEnumerable enumerable)
            {
                var items = new List<object?>();
                int count = 0;
                foreach (object? item in enumerable)
                {
                    if (count++ >= 64)
                    {
                        break;
                    }
                    items.Add(SafeSerializeValue(item, depth + 1, visited));
                }
                return items;
            }

            return new
            {
                type = value.GetType().FullName ?? value.GetType().Name,
                to_string = value.ToString(),
            };
        }
        finally
        {
            if (!value.GetType().IsValueType)
            {
                visited.Remove(value);
            }
        }
    }

    internal static Key ParseKeyCode(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            throw new ArgumentException("Key string cannot be empty.");
        }

        string trimmed = raw.Trim();
        switch (trimmed.ToLowerInvariant())
        {
            case "enter":
            case "return":
                return Key.Enter;
            case "esc":
            case "escape":
                return Key.Escape;
            case "tab":
                return Key.Tab;
            case "space":
            case " ":
                return Key.Space;
            case "backspace":
                return Key.Backspace;
            case "delete":
            case "del":
                return Key.Delete;
            case "up":
                return Key.Up;
            case "down":
                return Key.Down;
            case "left":
                return Key.Left;
            case "right":
                return Key.Right;
            case "+":
            case "plus":
            case "equal":
                return Key.Equal;
            case "-":
            case "minus":
                return Key.Minus;
            case "*":
            case "asterisk":
                return Key.Asterisk;
            case "/":
            case "slash":
                return Key.Slash;
        }

        if (trimmed.Length == 1)
        {
            char ch = trimmed[0];
            if (ch is >= '0' and <= '9')
            {
                return Key.Key0 + (ch - '0');
            }
            if (char.IsLetter(ch))
            {
                char upper = char.ToUpperInvariant(ch);
                return Key.A + (upper - 'A');
            }
        }

        if (Enum.TryParse(trimmed, ignoreCase: true, out Key parsed))
        {
            return parsed;
        }

        throw new ArgumentException($"Unknown key '{raw}'.");
    }

    private static Key CharToKey(char ch)
    {
        if (ch is >= '0' and <= '9') return Key.Key0 + (ch - '0');
        if (char.IsLetter(ch)) return Key.A + (char.ToUpperInvariant(ch) - 'A');
        return ch switch
        {
            ' ' => Key.Space,
            '\n' or '\r' => Key.Enter,
            '+' => Key.Plus,
            '-' => Key.Minus,
            '*' => Key.Asterisk,
            '/' => Key.Slash,
            '.' => Key.Period,
            ',' => Key.Comma,
            '(' => Key.Parenleft,
            ')' => Key.Parenright,
            _ => Key.None,
        };
    }
}
