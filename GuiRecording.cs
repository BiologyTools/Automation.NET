#nullable enable

using System.Text.Json;
using SharpHook.Data;

namespace Automation.NET
{
    public enum GuiInputKind { Move, MoveRelative, MouseDown, MouseUp, Wheel, KeyDown, KeyUp }

    public enum GuiElementBackend { WindowsUiAutomation, MacAccessibility, LinuxAtSpi }

    public sealed record GuiElementPathSegment(string Role, string Identifier, string Name, int Index);

    public sealed record GuiElementTarget(string ProcessName, string WindowName, string AutomationId,
        string Name, string ClassName, int ControlType, int Index, int OffsetX, int OffsetY,
        GuiElementBackend Backend = GuiElementBackend.WindowsUiAutomation,
        IReadOnlyList<GuiElementPathSegment>? AccessibilityPath = null)
    {
        internal const int MaximumPathLength = 64;

        internal bool IsValid =>
            !string.IsNullOrWhiteSpace(ProcessName) && WindowName != null &&
            AutomationId != null && Name != null && ClassName != null && Index >= 0 &&
            (Backend switch
            {
                GuiElementBackend.WindowsUiAutomation => ControlType > 0 && AccessibilityPath == null,
                GuiElementBackend.MacAccessibility => HasValidPath && (AccessibilityPath![0].Role is "AXWindow" or "AXMenuBar"),
                GuiElementBackend.LinuxAtSpi => HasValidPath,
                _ => false
            });

        private bool HasValidPath =>
            AccessibilityPath is { Count: > 0 and <= MaximumPathLength } &&
            AccessibilityPath.All(segment => segment != null && !string.IsNullOrWhiteSpace(segment.Role) &&
                segment.Identifier != null && segment.Name != null && segment.Index >= 0);
    }

    public sealed record GuiInput(GuiInputKind Kind, long Milliseconds, short X = 0, short Y = 0,
        ushort Key = 0, ushort Button = 0, short Scroll = 0, bool Horizontal = false,
        bool HasPointerPosition = true, bool PageScroll = false, GuiElementTarget? Target = null, ushort Clicks = 1);

    /// <summary>A sequence of recorded desktop input events, with times relative to the first recorded event.</summary>
    public sealed class GuiRecording
    {
        private sealed record FileFormat(int Version, IReadOnlyList<GuiInput> Events);

        public IReadOnlyList<GuiInput> Events { get; }

        /// <summary>Whether playback uses relative motion or pointer events without an absolute position.</summary>
        public bool NeedsPointerStart => Events.Any(input => input.Kind == GuiInputKind.MoveRelative ||
            ((input.Kind is GuiInputKind.MouseDown or GuiInputKind.MouseUp or GuiInputKind.Wheel) && !input.HasPointerPosition));

        public GuiRecording(IEnumerable<GuiInput> events)
        {
            ArgumentNullException.ThrowIfNull(events);
            var snapshot = events.ToArray();
            long previous = 0;
            for (int i = 0; i < snapshot.Length; i++)
            {
                var input = snapshot[i];
                if (input == null || !Enum.IsDefined(input.Kind) || input.Milliseconds < previous ||
                    input.Milliseconds > (long)TimeSpan.MaxValue.TotalMilliseconds ||
                    ((input.Kind is GuiInputKind.KeyDown or GuiInputKind.KeyUp) && input.Key == (ushort)KeyCode.VcF12) ||
                    (input.Target != null && !HasValidTarget(input)))
                    throw new InvalidDataException("The file contains an invalid GUI input event.");
                if (input.Target is { AccessibilityPath: { } path } target)
                    snapshot[i] = input with { Target = target with { AccessibilityPath = Array.AsReadOnly(path.ToArray()) } };
                previous = input.Milliseconds;
            }
            Events = Array.AsReadOnly(snapshot);
        }

        private static bool HasValidTarget(GuiInput input) => input.Target is { IsValid: true } &&
            ((input.Kind is GuiInputKind.MouseDown or GuiInputKind.MouseUp or GuiInputKind.Wheel) && input.HasPointerPosition ||
             input.Kind == GuiInputKind.KeyDown);

        /// <summary>Reduces dense pointer movements while retaining action times and movement endpoints.</summary>
        /// <remarks>Relative deltas are combined within a time window when they point in compatible directions and fit in a single event.</remarks>
        public GuiRecording CompactPointerMotion()
        {
            const int moveInterval = 80;
            const int dragInterval = 16;

            var compacted = new List<GuiInput>();
            var heldButtons = new HashSet<ushort>();
            GuiInputKind? movementKind = null;
            GuiInput? pending = null;

            foreach (var input in Events)
            {
                if (input.Kind is not (GuiInputKind.Move or GuiInputKind.MoveRelative))
                {
                    Flush();
                    movementKind = null;
                    compacted.Add(input);
                    if (input.Kind == GuiInputKind.MouseDown)
                        heldButtons.Add(input.Button);
                    else if (input.Kind == GuiInputKind.MouseUp)
                        heldButtons.Remove(input.Button);
                    continue;
                }

                if (movementKind != input.Kind)
                {
                    Flush();
                    movementKind = input.Kind;
                    compacted.Add(input);
                    continue;
                }

                int interval = heldButtons.Count > 0 ? dragInterval : moveInterval;
                if (pending is { } previous && input.Milliseconds / interval == previous.Milliseconds / interval)
                {
                    if (input.Kind == GuiInputKind.Move)
                    {
                        pending = input;
                        continue;
                    }

                    int x = previous.X + input.X;
                    int y = previous.Y + input.Y;
                    if (x is >= short.MinValue and <= short.MaxValue && y is >= short.MinValue and <= short.MaxValue &&
                        previous.X * input.X >= 0 && previous.Y * input.Y >= 0)
                    {
                        pending = input with { X = (short)x, Y = (short)y };
                        continue;
                    }
                }

                Flush();
                pending = input;
            }

            Flush();
            return compacted.Count == Events.Count ? this : new GuiRecording(compacted);

            void Flush()
            {
                if (pending == null)
                    return;
                compacted.Add(pending);
                pending = null;
            }
        }

        public static GuiRecording Load(string path)
        {
            using var stream = File.OpenRead(path);
            var file = JsonSerializer.Deserialize<FileFormat>(stream);
            if (file is not { Version: 1, Events: not null })
                throw new InvalidDataException("The file is not a supported GUI recording.");
            return new GuiRecording(file.Events);
        }

        public void Save(string path) => Save(path, overwrite: true);

        public void Save(string path, bool overwrite)
        {
            path = Path.GetFullPath(path);
            string temporary = Path.Combine(Path.GetDirectoryName(path)!, $".{Guid.NewGuid():N}.tmp");
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
                    JsonSerializer.Serialize(stream, new FileFormat(1, Events),
                        new JsonSerializerOptions { WriteIndented = true });
                File.Move(temporary, path, overwrite);
            }
            finally
            {
                File.Delete(temporary);
            }
        }
    }
}
