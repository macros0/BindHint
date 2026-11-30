namespace BindHint.Steam;

public enum DesktopLayerChange { None, HoldL4, ReleaseL4 }

public sealed record DesktopBindingFeedback(LayoutView View, DesktopLayerChange LayerChange, IReadOnlyCollection<ControllerHint> Hints);

public sealed class DesktopBindingHighlights
{
    private SteamLayout? layout;
    private LayoutView? matchedView;
    private IReadOnlyList<ControllerHint> baseHints = [], heldHints = [];
    private readonly HashSet<int> down = [];
    private readonly Dictionary<ControllerHint, long> highlights = [];

    public void Reset()
    {
        matchedView = null;
        down.Clear();
        highlights.Clear();
    }

    public void Observe(SteamLayout? profile, bool l4Held, int code, bool pressed, long now)
    {
        UseLayout(profile);
        if (code < DesktopBinding.MouseMove)
        {
            if (!pressed)
            {
                down.Remove(code);
                return;
            }
            if (!DesktopBinding.IsModifier(code) && !baseHints.Concat(heldHints).Any(hint => hint.DesktopInput?.Contains(code) == true))
                return;
            down.Add(code);
        }

        var current = profile?.View(l4Held);
        var other = profile?.View(!l4Held);
        if (current == null)
            return;

        var matches = Find(l4Held, code);
        if (matches.Length != 0)
            Remember(current, matches, now);
        else if (other != null && !ReferenceEquals(other, current))
            Remember(other, Find(!l4Held, code), now);
    }

    public DesktopBindingFeedback? Get(SteamLayout? profile, bool l4Held, long now)
    {
        UseLayout(profile);
        if (matchedView == null)
            return null;

        foreach (var (hint, until) in highlights)
            if (now >= until && !hint.DesktopInput!.IsHeld(down))
                highlights.Remove(hint);
        if (highlights.Count == 0)
            return null;

        var change = ReferenceEquals(matchedView, profile?.View(l4Held)) ? DesktopLayerChange.None :
            l4Held ? DesktopLayerChange.ReleaseL4 : DesktopLayerChange.HoldL4;
        return new(matchedView, change, highlights.Keys);
    }

    private ControllerHint[] Find(bool l4Held, int code) => (l4Held ? heldHints : baseHints)
        .Where(hint => hint.DesktopInput?.MatchesPress(code, down) == true).ToArray();

    private void Remember(LayoutView view, ControllerHint[] matches, long now)
    {
        if (matches.Length == 0)
            return;
        if (!ReferenceEquals(matchedView, view))
        {
            highlights.Clear();
            matchedView = view;
        }
        foreach (var hint in matches)
            highlights[hint] = now + 550;
    }

    private void UseLayout(SteamLayout? profile)
    {
        if (ReferenceEquals(profile, layout))
            return;
        Reset();
        layout = profile;
        var normal = profile?.View(false);
        var held = profile?.View(true);
        baseHints = normal == null ? [] : ControllerHints.Describe(normal);
        heldHints = ReferenceEquals(normal, held) ? baseHints : held == null ? [] : ControllerHints.Describe(held);
    }
}
