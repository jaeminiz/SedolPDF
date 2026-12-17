using Avalonia.Controls;
using PdfEditor.App.Documents;
using PdfEditor.App.Resources;

namespace PdfEditor.App.Dialogs;

/// <summary>IImageExportDialogs의 실제 구현. 소유 창 위에 모달로 띄운다. (화면 동작은 검증 필요: 자동 테스트 없음)</summary>
public sealed class AvaloniaImageExportDialogs(Window owner) : IImageExportDialogs
{
    public async Task<ImageExportRequest?> AskAsync(string defaultFolder, int pageCount, int currentPage)
        => await new ExportImagesDialog(defaultFolder, pageCount, currentPage).ShowDialog<ImageExportRequest?>(owner);

    public async Task<bool> ConfirmOverwriteAsync(int existingCount)
    {
        var dlg = new MessageDialog(Strings.Dlg_ExportImagesTitle, string.Format(Strings.Msg_ExpOverwrite, existingCount),
            [Strings.Btn_Overwrite, Strings.Dlg_Cancel], 1);
        await dlg.ShowDialog(owner);
        return dlg.Result == 0;
    }
}
