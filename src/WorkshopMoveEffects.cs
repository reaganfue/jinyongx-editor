using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace JinYongX;

internal sealed partial class Workshop
{
    private FrameworkElement MoveEffectsEditor(TextBox raw, string id)
    {
        var panel = new StackPanel();
        var rows = new StackPanel();
        panel.Children.Add(rows);

        var names = argumentOptions.GetValueOrDefault("AddBuff", []).Where(ValidName).ToArray();
        var nameTemplate = (DataTemplate)FindResource("ArgumentName");
        ComboBox Picker(string[] options, string? selected, string automationName) => Named(new ComboBox
        {
            ItemsSource = options, SelectedItem = selected, ItemTemplate = nameTemplate, MaxDropDownHeight = 300
        }, automationName);

        var addRow = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var add = Named(MakeButton("新增狀態"), $"{id} 新增狀態");
        var choice = Picker(names, null, $"{id} 新增狀態名稱");
        choice.IsEnabled = names.Length != 0;
        add.IsEnabled = false;
        choice.SelectionChanged += (_, _) => add.IsEnabled = choice.SelectedItem is string;
        DockPanel.SetDock(add, Dock.Right);
        addRow.Children.Add(add);
        addRow.Children.Add(choice);
        panel.Children.Add(addRow);
        if (names.Length == 0) panel.Children.Add(Caption("未載入可選狀態，請使用「原始狀態設定」。"));

        var advanced = Named(new Expander { Header = "原始狀態設定", Content = raw }, $"{id} 原始狀態設定");
        panel.Children.Add(advanced);
        var segments = new List<string>();
        bool writing = false;

        void Write(bool redraw)
        {
            string value = string.Join('#', segments);
            writing = true;
            try
            {
                if (raw.Text != value) raw.Text = value;
            }
            finally { writing = false; }
            if (redraw) Draw();
        }

        void Draw()
        {
            segments.Clear();
            if (raw.Text.Length > 0) segments.AddRange(raw.Text.Split('#'));
            rows.Children.Clear();
            if (segments.Count == 0) rows.Children.Add(Caption("尚未附加狀態"));
            for (int i = 0; i < segments.Count; i++) DrawRow(i);
        }

        void DrawRow(int index)
        {
            string segment = segments[index];
            string rowId = $"{id} 狀態 {index + 1}";
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 9) };
            var remove = Named(MakeButton("移除"), $"{rowId} 移除");
            remove.VerticalAlignment = VerticalAlignment.Bottom;
            DockPanel.SetDock(remove, Dock.Right);
            remove.Click += (_, _) =>
            {
                segments.RemoveAt(index);
                Write(redraw: true);
            };
            row.Children.Add(remove);
            rows.Children.Add(row);

            var fields = segment.Split('.');
            if (fields.Length > 4 || !ValidName(fields[0]) || !fields.Skip(1).All(IsWhole))
            {
                var original = segment.Length == 0 ? "（空白段）" : segment;
                row.Children.Add(Caption($"格式未辨識，請在「原始狀態設定」編輯。\n{original}"));
                return;
            }

            string[] parts = [fields[0], fields.ElementAtOrDefault(1) ?? "", fields.ElementAtOrDefault(2) ?? "",
                fields.ElementAtOrDefault(3) ?? ""];
            var content = new StackPanel();
            var columns = new Grid();
            var feedback = Caption("");
            feedback.Visibility = Visibility.Collapsed;
            content.Children.Add(columns);
            content.Children.Add(feedback);
            row.Children.Add(content);

            void Change(int part, string value)
            {
                parts[part] = value;
                int end = Array.FindLastIndex(parts, field => field.Length != 0);
                segments[index] = string.Join(".", parts, 0, end + 1);
                Write(redraw: false);
                feedback.Text = parts.Take(end + 1).Skip(1).All(IsWhole) ? "" : "請填整數。留空只能從最後一欄開始。";
                feedback.Visibility = feedback.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            }

            void AddColumn(string label, FrameworkElement input, GridLength width)
            {
                var group = new StackPanel { Margin = new Thickness(0, 0, 7, 0) };
                group.Children.Add(Caption(label));
                group.Children.Add(input);
                Grid.SetColumn(group, columns.ColumnDefinitions.Count);
                columns.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
                columns.Children.Add(group);
            }

            string name = parts[0];
            string[] options = names.Contains(name) ? names : [name, .. names];
            var picker = Picker(options, name, $"{rowId} 名稱");
            picker.SelectionChanged += (_, _) => { if (picker.SelectedItem is string selected) Change(0, selected); };
            AddColumn("狀態名稱", picker, new GridLength(1, GridUnitType.Star));
            string[] labels = ["強度", "回合", "機率（%）"];
            for (int part = 1; part < parts.Length; part++)
            {
                int field = part;
                string label = labels[part - 1];
                var input = Named(new TextBox { Text = parts[part], ToolTip = "可從最後一欄往前留空。" }, $"{rowId} {label}");
                input.TextChanged += (_, _) =>
                {
                    if (input.Text.IndexOfAny(['.', '#']) >= 0)
                    {
                        input.Text = parts[field];
                        input.CaretIndex = input.Text.Length;
                        feedback.Text = "請在各欄分別填寫整數。";
                        feedback.Visibility = Visibility.Visible;
                    }
                    else if (input.Text != parts[field]) Change(field, input.Text);
                };
                AddColumn(label, input, new GridLength(81));
            }
        }

        add.Click += (_, _) =>
        {
            if (choice.SelectedItem is not string selected) return;
            segments.Add(selected);
            Write(redraw: true);
        };
        raw.TextChanged += (_, _) => { if (!writing) Draw(); };
        Draw();
        return panel;

        static bool ValidName(string name) => !string.IsNullOrWhiteSpace(name) && name == name.Trim() &&
            !name.Any(char.IsControl) && name.IndexOfAny(['#', ',', '|', '.', ':', ';']) < 0;

        static bool IsWhole(string text) => int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _);
    }
}
