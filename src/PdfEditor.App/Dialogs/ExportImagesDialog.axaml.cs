using Avalonia.Controls;
using Avalonia.Platform.Storage;
using PdfEditor.App.Documents;
using PdfEditor.App.Resources;
using PdfEditor.Pages;

namespace PdfEditor.App.Dialogs;

/// <summary>이미지로 내보내기: 쪽 범위·형식(PNG/JPEG)·해상도·화질·저장 폴더를 묻는다. 취소하면 null.</summary>
public sealed partial class ExportImagesDialog : Window
{
    private static readonly int[] DpiChoices = [72, 96, 150, 200, 300, 600];

    public ExportImagesDialog() => InitializeComponent();

    public ExportImagesDialog(string defaultFolder, int pageCount, int currentPage) : this()
    {
        AllRadio.Content = string.Format(Strings.Dlg_ExpAll, pageCount);
        CurrentRadio.Content = string.Format(Strings.Dlg_ExpCurrent, currentPage);
        foreach (int d in DpiChoices) DpiBox.Items.Add(d.ToString());
        DpiBox.SelectedIndex = Array.IndexOf(DpiChoices, 150);
        FolderBox.Text = defaultFolder;

        RangeRadio.IsCheckedChanged += (_, _) =>
        {
            RangeBox.IsEnabled = RangeRadio.IsChecked == true;
            if (RangeBox.IsEnabled) RangeBox.Focus();
            ErrorText.IsVisible = false;
        };
        JpegRadio.IsCheckedChanged += (_, _) => QualityBox.IsEnabled = JpegRadio.IsChecked == true;
        RangeBox.TextChanged += (_, _) => ErrorText.IsVisible = false;
        BrowseButton.Click += async (_, _) =>
        {
            var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = Strings.Dlg_ExpFolderPick, AllowMultiple = false });
            if (picked.Count > 0 && picked[0].TryGetLocalPath() is { } p) FolderBox.Text = p;
        };
        OkButton.Click += (_, _) =>
        {
            int[] pages;
            if (RangeRadio.IsChecked == true)
            {
                if (!PageRangeParser.TryParse(RangeBox.Text ?? "", pageCount, out pages) || pages.Length == 0)
                {
                    Fail(Strings.Err_PageRangeInvalid);
                    return;
                }
            }
            else pages = CurrentRadio.IsChecked == true ? [currentPage - 1] : [.. Enumerable.Range(0, pageCount)];

            string folder = (FolderBox.Text ?? "").Trim();
            if (folder.Length == 0 || folder.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
            {
                Fail(Strings.Err_ExpFolder);
                return;
            }
            int quality = int.TryParse(QualityBox.Text, out int q) ? Math.Clamp(q, 1, 100) : 90;
            int dpi = DpiChoices[Math.Max(0, DpiBox.SelectedIndex)];
            Close(new ImageExportRequest(pages, JpegRadio.IsChecked == true ? ImageExportFormat.Jpeg : ImageExportFormat.Png, dpi, quality, folder));
        };
        CancelButton.Click += (_, _) => Close(null);
    }

    private void Fail(string message)
    {
        ErrorText.Text = message;
        ErrorText.IsVisible = true;
    }
}
