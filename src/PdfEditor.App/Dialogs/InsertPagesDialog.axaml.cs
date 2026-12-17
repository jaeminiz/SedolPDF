using Avalonia.Controls;
using PdfEditor.App.Documents;
using PdfEditor.App.Resources;
using PdfEditor.Pages;

namespace PdfEditor.App.Dialogs;

/// <summary>파일에서 쪽 삽입: 위치와 쪽 범위를 묻는다. 범위가 틀리면 이 창 안에서 알리고 닫지 않는다. 취소하면 null.</summary>
public sealed partial class InsertPagesDialog : Window
{
    public InsertPagesDialog() => InitializeComponent();

    /// <summary>sourcePageCount가 0이면 그림 파일이다: 한 쪽으로 넣으므로 쪽 범위를 묻지 않고 위치만 고른다.</summary>
    public InsertPagesDialog(string fileName, int sourcePageCount) : this()
    {
        bool image = sourcePageCount == 0;
        SourceText.Text = image ? string.Format(Strings.Dlg_InsertImage, fileName) : string.Format(Strings.Dlg_InsertSource, fileName, sourcePageCount);
        RangeLabel.IsVisible = RangeBox.IsVisible = !image;
        RangeBox.TextChanged += (_, _) => ErrorText.IsVisible = false;
        OkButton.Click += (_, _) =>
        {
            string text = image ? "1" : RangeBox.Text ?? "";
            if (!image && !PageRangeParser.TryParse(text, sourcePageCount, out _))
            {
                ErrorText.IsVisible = true;
                return;
            }
            var pos = FirstRadio.IsChecked == true ? InsertPosition.First
                : LastRadio.IsChecked == true ? InsertPosition.Last
                : InsertPosition.AfterCurrent;
            Close(new InsertPagesRequest(pos, text));
        };
        CancelButton.Click += (_, _) => Close(null);
        Opened += (_, _) => { if (!image) RangeBox.Focus(); };
    }
}
