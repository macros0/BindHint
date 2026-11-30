using BindHint.Steam;

namespace BindHint.Probe;

internal static class ProfilePreview
{
    private static readonly string[] FaceButtons = ["A", "B", "X", "Y"];

    public static string DescribeProfile(SteamProfile profile) => profile.AppId == null
        ? profile.Status
        : $"Steam AppID {profile.AppId}: {profile.Status}";

    public static string DescribeBindings(LayoutView? view)
    {
        if (view == null)
            return "Active layer unknown for this layout.";

        var hints = from button in FaceButtons
                    let input = $"button_{char.ToLowerInvariant(button[0])}"
                    from hint in view.Bindings
                    where hint.Source == "button_diamond" && hint.Input == input
                    let activator = hint.Activator == "Full_Press" ? "" : $" [{hint.Activator}]"
                    select $"{button}{activator}: {hint.Text}";
        return string.Join(" | ", new[] { view.Name }.Concat(hints));
    }
}
