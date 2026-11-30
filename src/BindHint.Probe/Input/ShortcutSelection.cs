using BindHint.Steam;

namespace BindHint.Input;

public enum ShortcutAction { Preview, Focus }

public sealed record ShortcutScope(long AppId, string Revision, string DevicePath);

public sealed record ShortcutBinding(ShortcutScope Scope, ShortcutAction Action, ControllerButtons Buttons);

public static class ShortcutSelection
{
    private const ControllerButtons Paddles = ControllerButtons.L4 | ControllerButtons.R4 |
        ControllerButtons.L5 | ControllerButtons.R5;

    public static ControllerButtons ResolvePreview(IEnumerable<ShortcutBinding> bindings, ShortcutScope? scope,
        SteamLayout? layout, ControllerButtons supported)
    {
        if (scope == null)
            return ControllerButtons.None;

        return bindings.FirstOrDefault(item => item.Action == ShortcutAction.Preview && item.Scope == scope &&
            ControllerChord.IsAssignable(item.Buttons) && (item.Buttons & supported) == item.Buttons &&
            ChordConflicts.Check(layout, item.Buttons).Availability != ChordAvailability.Occupied)
            ?.Buttons ?? ControllerButtons.None;
    }

    public static ControllerButtons SuggestPreview(SteamLayout? layout, ControllerButtons supported)
    {
        if (layout == null)
            return ControllerButtons.None;
        return ControllerChord.Members(supported & ControllerChord.Assignable)
            .OrderBy(button => (button & Paddles) == 0)
            .FirstOrDefault(button => ChordConflicts.Check(layout, button).Availability == ChordAvailability.FreeInLayout);
    }
}
