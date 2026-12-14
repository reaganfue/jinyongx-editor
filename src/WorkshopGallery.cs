using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace JinYongX;

internal sealed partial class Workshop
{
    private WorkshopIcon[] gallery = [];
    public bool ArtworkChanged { get; private set; }
    private readonly TextBox iconSearch = Named(new TextBox(), "搜尋圖示");
    private readonly ListBox iconKeys = Named(new ListBox { MinHeight = 135, BorderThickness = new Thickness(0) }, "圖示清單");
    private readonly Image sampleArt = new() { Height = 96, Width = 96, Margin = new Thickness(0, 5, 0, 8) };
    private readonly TextBlock imageInfo = Caption("");
    private readonly Button selectArt = MakeButton("使用此圖示", true);

    private void SetupIcons()
    {
        var lab = ModLab.FromScripts(scriptsDir);
        var panel = new Grid { Margin = new Thickness(14, 6, 14, 8) };
        iconsTab.Content = panel;
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(43, GridUnitType.Star) });
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(57, GridUnitType.Star) });
        var browser = new DockPanel { Margin = new Thickness(0, 0, 15, 0) };
        DockTop(browser, Caption("搜尋圖示名稱"));
        DockTop(browser, iconSearch);
        browser.Children.Add(iconKeys);
        panel.Children.Add(browser);
        var actions = new StackPanel { Margin = new Thickness(10, 3, 10, 0) };
        var scroll = new ScrollViewer { Content = actions, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetColumn(scroll, 1);
        panel.Children.Add(scroll);
        actions.Children.Add(Caption("圖示預覽", true));
        actions.Children.Add(sampleArt);
        actions.Children.Add(imageInfo);
        var buttons = new WrapPanel { Margin = new Thickness(0, 5, 0, 12) };
        actions.Children.Add(buttons);
        buttons.Children.Add(selectArt);
        selectArt.Click += (_, _) =>
        {
            if (picture == null || iconKeys.SelectedItem is not WorkshopIcon icon) return;
            picture.Text = icon.Key;
            message.Text = "已更新圖示引用。套用物品定義後，該物品才會使用新圖示。";
        };
        iconSearch.TextChanged += (_, _) => FilterIcons();
        iconKeys.SelectionChanged += (_, _) => PreviewSelectedIcon();
        if (lab != null && canApply)
        {
            var import = MakeButton("匯入 PNG");
            var restore = MakeButton("還原圖示");
            buttons.Children.Add(import);
            buttons.Children.Add(restore);
            import.Click += (_, _) => Perform(() => ImportArt(lab));
            restore.Click += (_, _) => Perform(() => RestoreArt(lab));
            actions.Children.Add(Caption("匯入會立即登記到目前副本，並在設計中選用。要撤回已套用的圖示，先還原引用它的物品定義。"));
            var repair = MakeButton("檢查並補登索引");
            var undo = MakeButton("還原補登");
            var maintenance = new WrapPanel { Margin = new Thickness(0, 8, 0, 8) };
            maintenance.Children.Add(repair);
            maintenance.Children.Add(undo);
            actions.Children.Add(maintenance);
            repair.Click += (_, _) => Perform(() =>
            {
                var plan = lab.PreviewMissingIcons();
                if (plan.Count == 0) { message.Text = plan.Summary; return; }
                if (!ConfirmIndex(plan.Summary)) return;
                string backup = lab.RegisterMissingIcons(plan);
                ReloadGallery();
                message.Text = $"已補登 {plan.Count} 筆圖示。收據　{backup}";
            });
            undo.Click += (_, _) => Perform(() =>
            {
                if (!Directory.Exists(lab.IconHistory)) throw new IOException("尚無索引備份。");
                var file = new OpenFileDialog { InitialDirectory = lab.IconHistory, Filter = "補登收據|*.index.json" };
                if (file.ShowDialog(this) != true || !ConfirmIndex($"還原至補登前的圖示索引？\n{file.FileName}")) return;
                lab.RestoreIconIndex(file.FileName);
                ReloadGallery();
                message.Text = "已還原補登前的索引。";
            });
        }
        else actions.Children.Add(Caption(lab == null
            ? "來源可選用現有圖示。若要匯入 PNG，先將設計套用至隔離副本，再從副本開啟工作室。"
            : "請先處理主畫面草稿，再重開工作室管理副本圖示。"));
        ReloadGallery();
    }

    private bool ConfirmIndex(string text) => MessageBox.Show(this, text + "\n\n只影響目前隔離副本的 index.xml。繼續嗎？",
        "確認圖示索引", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    private void ReloadGallery()
    {
        try
        {
            gallery = ModLab.Icons(scriptsDir);
            iconSearch.Clear();
            FilterIcons();
        }
        catch (Exception ex) when (GameXml.Expected(ex))
        {
            gallery = [];
            iconKeys.ItemsSource = gallery;
            imageInfo.Text = ex.Message;
            selectArt.IsEnabled = false;
        }
    }

    private void FilterIcons()
    {
        var items = gallery.Where(icon => GameXml.Matches(icon.Key, iconSearch.Text)).ToArray();
        iconKeys.ItemsSource = items;
        iconKeys.SelectedItem = items.FirstOrDefault(icon => icon.Key == picture?.Text) ?? items.FirstOrDefault();
        if (items.Length == 0) PreviewSelectedIcon();
    }

    private void PreviewSelectedIcon()
    {
        sampleArt.Source = null;
        selectArt.IsEnabled = false;
        if (iconKeys.SelectedItem is not WorkshopIcon icon)
        {
            imageInfo.Text = "沒有符合的圖示。";
            return;
        }
        try
        {
            sampleArt.Source = icon.Preview();
            imageInfo.Text = $"{icon.Key}\n{icon.Status}";
            selectArt.IsEnabled = picture != null;
        }
        catch (Exception ex) when (GameXml.Expected(ex)) { imageInfo.Text = ex.Message; }
    }

    private void UpdateArtwork(string? reference)
    {
        art.Source = null;
        glyph.Visibility = Visibility.Visible;
        var icon = gallery.FirstOrDefault(entry => entry.Key == reference);
        if (icon == null) return;
        if (iconSearch.Text.Length > 0) iconSearch.Clear();
        iconKeys.SelectedItem = icon;
        iconKeys.ScrollIntoView(icon);
        if (!selectArt.IsEnabled) PreviewSelectedIcon();
        art.Source = sampleArt.Source;
        glyph.Visibility = art.Source == null ? Visibility.Visible : Visibility.Collapsed;
    }

    private bool ConfirmImage(string summary) =>
        MessageBox.Show(this, summary + "\n\n只會更新目前副本的圖檔、資源表與索引。繼續嗎？",
            "確認副本圖示變更", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    private void ImportArt(ModLab lab)
    {
        if (picture == null || key == null) throw new InvalidOperationException("請先選擇有圖示欄位的道具。");
        var picker = new OpenFileDialog { Title = "選擇要匯入的 PNG", Filter = "PNG 圖片|*.png" };
        if (picker.ShowDialog(this) != true) return;
        var plan = lab.PreviewIconImport(picker.FileName, custom.IsChecked == true ? newKey.Text : key);
        if (!ConfirmImage(plan.Summary)) return;
        string receipt = lab.ImportIcon(plan);
        RefreshArtwork(plan.Key);
        message.Text = $"圖示已登記。備份收據　{receipt}";
    }

    private void RestoreArt(ModLab lab)
    {
        if (!Directory.Exists(lab.IconHistory)) throw new IOException("目前副本尚無圖示備份。");
        var picker = new OpenFileDialog { Title = "選擇副本圖示收據", Filter = "圖示收據|*.icon.json", InitialDirectory = lab.IconHistory };
        if (picker.ShowDialog(this) != true) return;
        var plan = lab.PreviewIconRestore(picker.FileName);
        if (!ConfirmImage(plan.Summary)) return;
        lab.RestoreIcon(plan);
        RefreshArtwork(picture?.Text == plan.Key ? fieldRows.Single(r => r.Id == "pic").Original : picture?.Text);
        message.Text = "已撤回副本圖示並還原資源表與索引。";
    }

    private void RefreshArtwork(string? reference)
    {
        ArtworkChanged = true;
        var fresh = new WorkshopTable(scriptsDir, WorkshopDefinition.Items);
        Rules.Check(fresh.SourceSha256 == table?.SourceSha256, "圖示操作已完成，但道具表已另有變動。請重開工作室核對。");
        tables[WorkshopDefinition.Items] = table = fresh;
        ReloadGallery();
        if (picture != null && reference != null) picture.Text = reference;
        UpdateArtwork(reference);
        InvalidatePreview();
    }
}
