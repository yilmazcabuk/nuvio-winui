using Nuvio.Application.Localization;

namespace Nuvio.Application.Player.Controls;

/// <summary>Retain an open panel on progress ticks. Replace it on selection changes or deletions.</summary>
public sealed class PlaybackMenu<T>
{
    private int? selection;
    private IReadOnlyList<T> rows = [];

    public IReadOnlyList<T> Rows => rows;

    public MenuChange Update(IReadOnlyList<T>? snapshot, int? selected = null)
    {
        if (snapshot == null) return MenuChange.None;
        int retained = rows.Count;
        bool matches = selected == selection && retained <= snapshot.Count;
        for (int i = 0; matches && i < retained; i++)
            matches = EqualityComparer<T>.Default.Equals(rows[i], snapshot[i]);
        if (matches && retained == snapshot.Count) return MenuChange.None;
        selection = selected;
        rows = snapshot.ToArray();
        return matches && retained > 0 ? MenuChange.Append : MenuChange.Replace;
    }

}

public enum MenuChange { None, Replace, Append }

public readonly record struct PlayerLayout(int Side, int Inset, int Title, int Button, int Icon, bool Short)
{
    public static string? ExternalLabel(bool available, string playerName, UiStrings labels) =>
        !available ? null : string.IsNullOrWhiteSpace(playerName) ? labels[LabelKey.StreamsOpenExternalPlayer]
            : labels.Format(LabelKey.WindowsOpenInPlayer, playerName);

    public static PlayerLayout For(double width, double height)
    {
        var (side, inset, title, button, icon) = width switch
        {
            >= 1440 => (48, 34, 29, 48, 24),
            >= 1024 => (28, 24, 24, 48, 24),
            >= 768 => (24, 20, 22, 44, 22),
            _ => (16, 16, 18, 40, 22)
        };
        bool compact = height < 340;
        return compact ? new(8, 6, 16, 34, 18, true) : new(side, inset, title, button, icon, false);
    }
}
