using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Localization;
using Nuvio.Domain.Settings;

namespace Nuvio.Desktop.Settings;

public sealed partial class PlayerCustomizationPanel : UserControl
{
    private readonly PlayerCustomizationPreview preview = new();
    private readonly StackPanel sections = new() { Spacing = 8 };
    private readonly List<(Expander Section, Func<StackPanel> Build)> groups = [];
    private PlayerCustomization draft = new();
    public event Action? Changed;

    public PlayerCustomization Value
    {
        get => draft;
        set
        {
            if (value == draft) return;
            draft = value;
            preview.Value = value;
            foreach (var (section, build) in groups) section.Content = section.IsExpanded ? build() : null;
        }
    }

    public PlayerCustomizationPanel()
    {
        Content = sections;
        IsTabStop = false;
        sections.Children.Add(preview);
        AddSection("Player controls", Controls);
        AddSection("Playback and next episode", Playback);
        AddSection("Timeline and previews", Timeline);
        AddSection("Keyboard shortcuts", Shortcuts);
        AddSection("Subtitle presets", Captions);
    }

    private void AddSection(string title, Func<StackPanel> build)
    {
        var section = new Expander
        {
            Header = title, HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        AutomationProperties.SetName(section, title);
        section.Expanding += (_, _) => section.Content ??= build();
        groups.Add((section, build));
        sections.Children.Add(section);
    }

    private void Update(PlayerCustomization value)
    {
        if (draft == value || !value.IsValid()) return;
        draft = value;
        preview.Value = value;
        Changed?.Invoke();
    }

    private static TextBlock Hint(string text) =>
        new() { Text = text, Style = DesignMetrics.Style("CaptionText"), TextWrapping = TextWrapping.Wrap };

    private static ComboBox Choice<T>(string title, IEnumerable<T> options, T current, Action<T> change,
        Func<T, string>? format = null)
    {
        var values = options.ToArray();
        var box = new ComboBox
        {
            Header = title, Style = DesignMetrics.Style("DialogChoice"), HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = values.Select(v => format != null ? format(v) : v!.ToString()!).ToArray(),
            MaxDropDownHeight = 280, SelectedIndex = Array.IndexOf(values, current)
        };
        AutomationProperties.SetName(box, title);
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedIndex >= 0) change(values[box.SelectedIndex]);
        };
        return box;
    }

    private static CheckBox Check(string title, bool current, Action<bool> change)
    {
        var box = new CheckBox { Content = title, IsChecked = current };
        box.Click += (_, _) => change(box.IsChecked == true);
        return box;
    }

    private static Button ActionButton(string title, Action action)
    {
        var button = new Button { Style = DesignMetrics.Style("DialogAction"), Content = title };
        button.Click += (_, _) => action();
        return button;
    }

    private StackPanel Controls()
    {
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(Choice("Control layout", Enum.GetValues<PlayerControlLayout>(), draft.Layout,
            v => Update(draft with { Layout = v }), v => v switch
            {
                PlayerControlLayout.Floating => "Floating groups",
                PlayerControlLayout.Unified => "Unified toolbar",
                _ => "Minimal"
            }));
        panel.Children.Add(Choice("Hide controls after", new[] { 0, 1000, 2000, 3000, 3500, 4000, 5000, 6000, 7000, 8000, 9000, 10000 },
            draft.AutoHideMilliseconds, v => Update(draft with { AutoHideMilliseconds = v }),
            v => v == 0 ? "Always visible" : $"{v / 1000d:0.#} s"));
        panel.Children.Add(Hint("Choose shortcuts for the toolbar. Move your favourites up to keep them visible in smaller windows. Minimal keeps just play, settings and optional fullscreen."));
        var tools = new StackPanel { Spacing = 4 };
        panel.Children.Add(tools);
        FillTools(tools);
        panel.Children.Add(Hint("Other controls"));
        foreach (var tool in new[] { PlayerTool.Volume, PlayerTool.Rewind, PlayerTool.Forward, PlayerTool.PictureInPicture, PlayerTool.External })
            panel.Children.Add(VisibilityChoice(tool));
        panel.Children.Add(ActionButton("Restore button order and visibility", () =>
        {
            Update(draft with { ToolOrder = PlayerCustomization.DefaultOrder, Hidden = PlayerTool.None });
            var section = groups[0].Section;
            section.Content = Controls();
        }));
        return panel;
    }

    private CheckBox VisibilityChoice(PlayerTool tool)
    {
        var label = tool switch
        {
            PlayerTool.Next => "Next episode", PlayerTool.Resize => "Fit / fill", PlayerTool.Sources => "Sources",
            PlayerTool.PictureInPicture => "Picture in picture", PlayerTool.External => "External player",
            _ => tool.ToString()
        };
        return Check(label, draft.IsVisible(tool), visible => Update(draft with
        {
            Hidden = visible ? draft.Hidden & ~tool : draft.Hidden | tool
        }));
    }

    private void FillTools(StackPanel list)
    {
        list.Children.Clear();
        var order = draft.Tools();
        for (int i = 0; i < order.Length; i++)
        {
            int index = i;
            var row = new Grid { ColumnSpacing = 4 };
            row.ColumnDefinitions.Add(new());
            row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            var toggle = VisibilityChoice(order[i]);
            row.Children.Add(toggle);
            MoveButton(-1, 1, "up", "\uE70E");
            MoveButton(1, 2, "down", "\uE70D");
            list.Children.Add(row);

            void MoveButton(int offset, int column, string direction, string glyph)
            {
                int destination = index + offset;
                var button = ActionButton("", () =>
                {
                    (order[index], order[destination]) = (order[destination], order[index]);
                    Update(draft with { ToolOrder = string.Join(',', order) });
                    FillTools(list);
                    var next = (Grid)list.Children[destination];
                    ((Control)next.Children[0]).Focus(FocusState.Keyboard);
                });
                button.Width = button.MinWidth = 36;
                button.Padding = new(0);
                button.IsEnabled = destination >= 0 && destination < order.Length;
                button.Content = new FontIcon { Glyph = glyph, FontSize = 14 };
                var name = $"Move {toggle.Content} {direction}";
                AutomationProperties.SetName(button, name);
                ToolTipService.SetToolTip(button, name);
                Grid.SetColumn(button, column);
                row.Children.Add(button);
            }
        }
    }

    private StackPanel Playback()
    {
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(Choice("Jump back", Enumerable.Range(1, 90), draft.BackSeconds,
            v => Update(draft with { BackSeconds = v }), v => $"{v} s"));
        panel.Children.Add(Choice("Jump forward", Enumerable.Range(1, 90), draft.ForwardSeconds,
            v => Update(draft with { ForwardSeconds = v }), v => $"{v} s"));
        panel.Children.Add(Choice("Hold to speed up", new[] { 1.5, 2, 2.5, 3 }, draft.HoldSpeed,
            v => Update(draft with { HoldSpeed = v }), v => $"{v:0.#}×"));
        var countdown = Choice("Countdown", Enumerable.Range(1, 30), draft.CountdownSeconds,
            v => Update(draft with { CountdownSeconds = v }), v => $"{v} s");
        countdown.Visibility = draft.NextEpisode == NextEpisodeMode.Countdown ? Visibility.Visible : Visibility.Collapsed;
        panel.Children.Add(Choice("Next episode", Enum.GetValues<NextEpisodeMode>(), draft.NextEpisode, v =>
        {
            Update(draft with { NextEpisode = v });
            countdown.Visibility = v == NextEpisodeMode.Countdown ? Visibility.Visible : Visibility.Collapsed;
        }));
        panel.Children.Add(countdown);
        panel.Children.Add(Choice("Skip marked intros", Enum.GetValues<IntroMode>(), draft.Intro,
            v => Update(draft with { Intro = v }), v => v == IntroMode.Button ? "Show button" : v.ToString()));
        panel.Children.Add(Hint("Automatic playback uses ranked sources. Watch parties keep manual control. Set a sleep timer in the player’s Video settings."));
        return panel;
    }

    private StackPanel Timeline()
    {
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(Choice("Thickness", new[] { 2, 4, 6, 8 }, draft.TimelineThickness,
            v => Update(draft with { TimelineThickness = v }), v => $"{v} px"));
        panel.Children.Add(Choice("Colour", Enum.GetValues<TimelineColor>(), draft.TimelineColor,
            v => Update(draft with { TimelineColor = v })));
        panel.Children.Add(Check("Chapter markers", draft.ChapterMarkers, v => Update(draft with { ChapterMarkers = v })));
        panel.Children.Add(Choice("Thumbnail size for local videos", new[] { 0, 112, 160, 240 }, draft.PreviewWidth,
            v => Update(draft with { PreviewWidth = v }), v => v == 0 ? "Time only" : $"{v} × {v * 9 / 16}"));
        return panel;
    }

    private StackPanel Shortcuts()
    {
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(Hint("Choosing a letter already in use swaps the two actions. Space, F11, arrows, numbers and controller buttons stay available."));
        string[] names = ["Play / pause", "Jump back", "Jump forward", "Mute", "Fullscreen",
            "Picture in picture", "Audio", "Subtitles", "Playback information"];
        var boxes = new List<ComboBox>();
        bool updating = false;
        for (int i = 0; i < names.Length; i++)
        {
            int index = i;
            var choice = Choice(names[i], "ABCDEFGHIJKLMNOPQRSTUVWXYZ", draft.Shortcuts.Letters()[i], letter =>
            {
                if (!updating) Bind(draft.Shortcuts.Assign(index, letter));
            });
            boxes.Add(choice);
            panel.Children.Add(choice);
        }
        panel.Children.Add(ActionButton("Restore default shortcuts", () => Bind(new())));
        return panel;

        void Bind(PlayerShortcuts keys)
        {
            updating = true;
            Update(draft with { Shortcuts = keys });
            var letters = keys.Letters();
            for (int i = 0; i < boxes.Count; i++) boxes[i].SelectedIndex = letters[i] - 'A';
            updating = false;
        }
    }

    private StackPanel Captions()
    {
        var panel = new StackPanel { Spacing = 10 };
        var editor = new StackPanel { Spacing = 10 };
        panel.Children.Add(Hint("Choose a slot to create or edit your default subtitle style. Switch between saved styles in Video settings during playback."));
        var select = new ComboBox
        {
            Header = "Active preset", Style = DesignMetrics.Style("DialogChoice"),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        AutomationProperties.SetName(select, "Active preset");
        select.Items.Add(new ComboBoxItem { Content = "Default" });
        for (int slot = 1; slot <= 3; slot++)
            select.Items.Add(new ComboBoxItem { Content = draft.Caption(slot)?.Name ?? $"New preset {slot}" });
        select.SelectedIndex = draft.SelectedCaption;
        select.SelectionChanged += (_, _) =>
        {
            int slot = select.SelectedIndex;
            if (slot < 0) return;
            var preset = draft.Caption(slot) ?? new CaptionPreset($"Preset {slot}");
            var edited = slot == 0 ? draft : draft.SetCaption(slot, preset);
            Update(edited with { SelectedCaption = slot });
            Edit(slot);
        };
        panel.Children.Add(select);
        panel.Children.Add(editor);
        Edit(draft.SelectedCaption);
        return panel;

        void Edit(int slot)
        {
            editor.Children.Clear();
            if (draft.Caption(slot) is not { } preset) return;
            var item = (ComboBoxItem)select.Items[slot];
            item.Content = preset.Name;
            var name = new TextBox
            {
                Header = "Preset name", Style = DesignMetrics.Style("DialogTextBox"), Text = preset.Name, MaxLength = 32
            };
            name.TextChanging += (_, _) =>
            {
                if (!string.IsNullOrWhiteSpace(name.Text)) Save(preset with { Name = name.Text.Trim() });
            };
            name.LostFocus += (_, _) => name.Text = preset.Name;
            editor.Children.Add(name);
            editor.Children.Add(Choice(UiStrings.Current[LabelKey.SubtitleFont], Enum.GetValues<CaptionTypeface>(), preset.Typeface,
                v => Save(preset with { Typeface = v }), v => v == CaptionTypeface.SegoeUI ? "Segoe UI" : v.ToString()));
            editor.Children.Add(Choice("Text size", Enumerable.Range(6, 13).Select(v => v * 10), preset.ScalePercent,
                v => Save(preset with { ScalePercent = v }), v => $"{v}%"));
            editor.Children.Add(Choice("Primary colour", Enum.GetValues<CaptionColor>(), preset.Primary,
                v => Save(preset with { Primary = v })));
            editor.Children.Add(Choice("Secondary colour", Enum.GetValues<CaptionColor>(), preset.Secondary,
                v => Save(preset with { Secondary = v })));
            editor.Children.Add(Check("Dark background", preset.Shade, v => Save(preset with { Shade = v })));
            editor.Children.Add(Check("Place at top", preset.Top, v => Save(preset with { Top = v })));
            editor.Children.Add(ActionButton("Delete preset", () =>
            {
                Update(draft.SetCaption(slot, null));
                select.SelectedIndex = 0;
                item.Content = $"New preset {slot}";
            }));

            void Save(CaptionPreset changed)
            {
                if (changed == preset || !changed.IsValid()) return;
                preset = changed;
                item.Content = preset.Name;
                Update(draft.SetCaption(slot, changed));
            }
        }
    }
}
