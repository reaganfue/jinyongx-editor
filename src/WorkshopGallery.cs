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
    private readonly Button openArt = MakeButton("開啟原圖");
    private Button? replaceArt;
    private readonly StackPanel iconManagement = new();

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
        buttons.Children.Add(openArt);
        actions.Children.Add(iconManagement);
        selectArt.Click += (_, _) =>
        {
            if (picture == null || iconKeys.SelectedItem is not WorkshopIcon icon) return;
            picture.Text = icon.Key;
            message.Text = installed == null ? "已更新圖示引用。套用物品定義後，該物品才會使用新圖示。"
                : "已選用圖示。按右上角「直接儲存」後，遊戲才會使用此圖示。";
        };
        openArt.Click += (_, _) => Perform(OpenOriginalArt);
        iconSearch.TextChanged += (_, _) => FilterIcons();
        iconKeys.SelectionChanged += (_, _) => PreviewSelectedIcon();
        if (lab != null && canApply)
            EnableIconManagement(lab);
        else iconManagement.Children.Add(Caption(lab == null
            ? "來源可供查閱並選用圖示。從主畫面開啟可寫入的 SSWS V19 槽，或建立並開啟隔離副本後，可管理圖示。"
            : "請先處理主畫面草稿，再重開工作室管理副本圖示。"));
        ReloadGallery();
    }

    internal void EnableInstalledIcons(ModLab lab) => EnableIconManagement(lab);

    private void EnableIconManagement(ModLab lab)
    {
        iconManagement.Children.Clear();
        var buttons = new WrapPanel { Margin = new Thickness(0, 5, 0, 8) };
        var import = MakeButton("匯入圖示");
        var restore = MakeButton("還原圖示");
        buttons.Children.Add(import);
        replaceArt = MakeButton("替換此圖示的映射");
        buttons.Children.Add(replaceArt);
        buttons.Children.Add(restore);
        iconManagement.Children.Add(buttons);
        import.Click += (_, _) => Perform(() => ImportArt(lab, null));
        replaceArt.Click += (_, _) => Perform(() =>
        {
            if (iconKeys.SelectedItem is WorkshopIcon icon) ImportArt(lab, icon.Key);
        });
        restore.Click += (_, _) => Perform(() => RestoreArt(lab));
        iconManagement.Children.Add(Caption(lab.IsInstalled
            ? "原遊戲各槽共用圖示資源。請先關閉遊戲，確認後立即寫入，重新啟動後讀取。"
            : "圖示操作立即寫入目前隔離副本。新匯入的圖示可從設計中選用。"));
        var repair = MakeButton("檢查並補登索引");
        var undo = MakeButton("還原補登");
        var maintenance = new WrapPanel { Margin = new Thickness(0, 8, 0, 8) };
        maintenance.Children.Add(repair);
        maintenance.Children.Add(undo);
        iconManagement.Children.Add(maintenance);
        repair.Click += (_, _) => Perform(() =>
        {
            var plan = lab.PreviewMissingIcons();
            if (plan.Count == 0) { message.Text = plan.Summary; return; }
            if (!ConfirmArt(lab, "確認圖示索引", plan.Summary)) return;
            directCatalog?.VerifySources();
            string backup = lab.RegisterMissingIcons(plan);
            RefreshArtwork(picture?.Text);
            message.Text = $"已補登 {plan.Count} 筆圖示。收據　{backup}";
        });
        undo.Click += (_, _) => Perform(() =>
        {
            if (!Directory.Exists(lab.IconHistory)) throw new IOException("尚無索引備份。");
            var file = new OpenFileDialog { InitialDirectory = lab.IconHistory, Filter = "補登收據|*.index.json" };
            if (file.ShowDialog(this) != true || !ConfirmArt(lab, "確認還原補登",
                $"還原補登前的 index.xml，影響{lab.IconScope}。\n{file.FileName}")) return;
            directCatalog?.VerifySources();
            lab.RestoreIconIndex(file.FileName);
            RefreshArtwork(picture?.Text);
            message.Text = "已還原補登前的索引。";
        });
        PreviewSelectedIcon();
    }

    private bool ConfirmArt(ModLab lab, string title, string summary)
    {
        if (lab.IsInstalled) summary += $"\n\n原遊戲位置　{lab.Root}\n請先關閉遊戲，寫入後重啟。";
        return MessageBox.Show(this, summary, title, MessageBoxButton.YesNo,
            MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
    }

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
            openArt.IsEnabled = false;
            if (replaceArt != null) replaceArt.IsEnabled = false;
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
        openArt.IsEnabled = false;
        if (replaceArt != null) replaceArt.IsEnabled = false;
        if (iconKeys.SelectedItem is not WorkshopIcon icon)
        {
            imageInfo.Text = "沒有符合的圖示。";
            return;
        }
        if (replaceArt != null) replaceArt.IsEnabled = true;
        try
        {
            sampleArt.Source = icon.Preview();
            imageInfo.Text = $"{icon.Key}\n{icon.Status}";
            selectArt.IsEnabled = picture != null;
            openArt.IsEnabled = sampleArt.Source != null;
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

    private void OpenOriginalArt()
    {
        if (iconKeys.SelectedItem is not WorkshopIcon icon || icon.Preview() is not { } image) return;
        var preview = new Window
        {
            Owner = this, Title = icon.Key, Width = 560, Height = 460,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = new Image { Source = image, Width = image.PixelWidth, Height = image.PixelHeight }
            }
        };
        preview.ShowDialog();
    }

    private void ImportArt(ModLab lab, string? replacedKey)
    {
        if (replacedKey == null && (picture == null || key == null))
            throw new InvalidOperationException("請先選擇有圖示欄位的道具。");
        var picker = new OpenFileDialog { Title = "選擇要匯入的圖片", Filter = "支援的圖片|*.png;*.jpg;*.jpeg;*.gif;*.webp" };
        if (picker.ShowDialog(this) != true) return;
        var plan = replacedKey == null ? lab.PreviewIconImport(picker.FileName, custom.IsChecked == true ? newKey.Text : key!)
            : lab.PreviewIconReplacement(picker.FileName, replacedKey);
        if (!ConfirmArt(lab, "確認匯入圖示", plan.Summary)) return;
        directCatalog?.VerifySources();
        string receipt = lab.ImportIcon(plan);
        RefreshArtwork(replacedKey == null ? plan.Key : picture?.Text);
        if (replacedKey != null && gallery.FirstOrDefault(icon => icon.Key == replacedKey) is { } replaced)
        {
            iconKeys.SelectedItem = replaced;
            iconKeys.ScrollIntoView(replaced);
        }
        message.Text = $"圖示已登記。備份收據　{receipt}";
    }

    private void RestoreArt(ModLab lab)
    {
        if (!Directory.Exists(lab.IconHistory)) throw new IOException("目前來源尚無圖示備份。");
        var picker = new OpenFileDialog { Title = "選擇圖示收據", Filter = "圖示收據|*.icon.json", InitialDirectory = lab.IconHistory };
        if (picker.ShowDialog(this) != true) return;
        var plan = lab.PreviewIconRestore(picker.FileName);
        if (!ConfirmArt(lab, "確認還原圖示", plan.Summary)) return;
        directCatalog?.VerifySources();
        lab.RestoreIcon(plan);
        RefreshArtwork(plan.Receipt.Replaces == null && picture?.Text == plan.Key
            ? fieldRows.FirstOrDefault(r => r.Id == "pic")?.Original : picture?.Text);
        message.Text = "已撤回圖示並還原資源表與索引。";
    }

    private void RefreshArtwork(string? reference)
    {
        ArtworkChanged = true;
        var fresh = new WorkshopTable(scriptsDir, WorkshopDefinition.Items);
        if (tables.TryGetValue(WorkshopDefinition.Items, out var previous))
            Rules.Check(fresh.SourceSha256 == previous.SourceSha256, "圖示操作已完成，但道具表已另有變動。請重開工作室核對。");
        RefreshDirectCatalog();
        tables[WorkshopDefinition.Items] = fresh;
        if (table?.Definition == WorkshopDefinition.Items) table = fresh;
        ReloadGallery();
        if (picture != null && reference != null) picture.Text = reference;
        UpdateArtwork(reference);
        InvalidatePreview();
    }
}
