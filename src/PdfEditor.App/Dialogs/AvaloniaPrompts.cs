using Avalonia.Controls;
using Avalonia.Platform.Storage;
using PdfEditor.App.Documents;
using PdfEditor.App.Resources;

namespace PdfEditor.App.Dialogs;

/// <summary>시작 시 복구 질문의 실제 구현. (화면 동작은 검증 필요: 자동 테스트 없음)</summary>
public sealed class AvaloniaRecoveryUi(Func<Window> owner) : IRecoveryUi
{
    public AvaloniaRecoveryUi(Window owner) : this(() => owner) { }

    public async Task<IReadOnlySet<Guid>?> ChooseAsync(IReadOnlyList<PdfEditor.Document.Recovery.RecoveryEntry> entries)
        => await new RecoveryDialog(entries).ShowDialog<HashSet<Guid>?>(owner());
}

/// <summary>
/// IUserPrompts의 실제 구현. 대화상자는 소유 창 위에 모달로 띄운다. 소유 창은 띄우는 순간 owner()로 정한다
/// (여러 창에서 작업을 시작한 창을 따르도록). (화면 동작은 검증 필요: 자동 테스트 없음)
/// </summary>
public sealed class AvaloniaPrompts(Func<Window> owner) : IUserPrompts
{
    public AvaloniaPrompts(Window owner) : this(() => owner) { }

    private static readonly FilePickerFileType PdfType = new(Strings.Dlg_PdfFiles) { Patterns = ["*.pdf"], MimeTypes = ["application/pdf"] };

    public async Task<string?> AskPasswordAsync(string fileName, bool retry)
        => await new PasswordDialog(fileName, retry).ShowDialog<string?>(owner());

    public async Task<UnsavedChoice> AskSaveChangesAsync(string displayName, bool offerAll = false)
    {
        // 저장(Y) / [모두 저장(E)] / 저장 안 함(N) / [모두 저장 안 함(L)] / 취소(C). Esc는 취소.
        var labels = new List<string> { Strings.Dlg_SaveKey };
        var keys = new List<Avalonia.Input.Key> { Avalonia.Input.Key.Y };
        var choices = new List<UnsavedChoice> { UnsavedChoice.Save };
        if (offerAll) { labels.Add(Strings.Dlg_SaveAllKey); keys.Add(Avalonia.Input.Key.E); choices.Add(UnsavedChoice.SaveAll); }
        labels.Add(Strings.Dlg_DiscardKey); keys.Add(Avalonia.Input.Key.N); choices.Add(UnsavedChoice.Discard);
        if (offerAll) { labels.Add(Strings.Dlg_DiscardAllKey); keys.Add(Avalonia.Input.Key.L); choices.Add(UnsavedChoice.DiscardAll); }
        labels.Add(Strings.Dlg_CancelKey); keys.Add(Avalonia.Input.Key.C); choices.Add(UnsavedChoice.Cancel);
        var dlg = new MessageDialog(Strings.Dlg_UnsavedTitle, string.Format(Strings.Dlg_UnsavedMessage, displayName), labels, 0, keys);
        await dlg.ShowDialog(owner());
        return dlg.Result >= 0 && dlg.Result < choices.Count ? choices[dlg.Result] : UnsavedChoice.Cancel;
    }

    /// <summary>쪽 삽입용 파일 선택: PDF와 그림 파일(PNG·JPEG·BMP·GIF·WebP)을 함께 보여 준다.</summary>
    public async Task<string?> PickOpenFileAsync()
    {
        var imageType = new FilePickerFileType(Strings.Dlg_FilterImagesAll)
        {
            Patterns = [.. PdfEditor.Optimize.ImagePageBuilder.Extensions.Select(e => "*" + e)],
            MimeTypes = ["image/png", "image/jpeg", "image/bmp", "image/gif", "image/webp"],
        };
        var both = new FilePickerFileType(Strings.Dlg_FilterPdfAndImages)
        {
            Patterns = ["*.pdf", .. PdfEditor.Optimize.ImagePageBuilder.Extensions.Select(e => "*" + e)],
        };
        var files = await owner().StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Strings.Dlg_OpenTitle,
            AllowMultiple = false,
            FileTypeFilter = [both, PdfType, imageType],
        });
        return files.Select(f => f.TryGetLocalPath()).FirstOrDefault(p => p is not null);
    }

    public async Task<IReadOnlyList<string>> PickOpenFilesAsync() => await PickOpenFilesCoreAsync(true);

    private async Task<IReadOnlyList<string>> PickOpenFilesCoreAsync(bool multiple)
    {
        var files = await owner().StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Strings.Dlg_OpenTitle,
            AllowMultiple = multiple,
            FileTypeFilter = [PdfType],
        });
        return files.Select(f => f.TryGetLocalPath()).Where(p => p is not null).Select(p => p!).ToList();
    }

    public async Task<string?> PickSaveFileAsync(string suggestedName)
    {
        var file = await owner().StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Strings.Dlg_SaveTitle,
            SuggestedFileName = suggestedName,
            DefaultExtension = "pdf",
            FileTypeChoices = [PdfType],
            ShowOverwritePrompt = true,
        });
        return file?.TryGetLocalPath();
    }

    public async Task<string?> PickSaveXfdfAsync(string suggestedName)
    {
        var file = await owner().StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Strings.Dlg_ExportXfdfTitle,
            SuggestedFileName = suggestedName,
            DefaultExtension = "xfdf",
            FileTypeChoices = [new FilePickerFileType(Strings.Dlg_XfdfFiles) { Patterns = ["*.xfdf"], MimeTypes = ["application/vnd.adobe.xfdf"] }],
            ShowOverwritePrompt = true,
        });
        return file?.TryGetLocalPath();
    }

    public async Task<string?> PickSaveSummaryPdfAsync(string suggestedName)
    {
        var file = await owner().StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Strings.Dlg_SummaryTitle,
            SuggestedFileName = suggestedName,
            DefaultExtension = "pdf",
            FileTypeChoices = [PdfType],
            ShowOverwritePrompt = true,
        });
        return file?.TryGetLocalPath();
    }

    public async Task<bool> RunWithProgressAsync(string title, string progressFormat, int total, Func<IProgress<int>, CancellationToken, Task> work)
    {
        using var cts = new CancellationTokenSource();
        var dlg = new PdfEditor.App.Printing.PrintProgressDialog(total, cts, title, progressFormat);
        var progress = new Progress<int>(n => dlg.SetProgress(n));
        _ = dlg.ShowDialog(owner());
        try
        {
            await work(progress, cts.Token);
            return true;
        }
        catch (OperationCanceledException) { return false; }
        finally { dlg.Finish(); }
    }

    public async Task<string?> PickOpenXfdfAsync()
    {
        var files = await owner().StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Strings.Dlg_ImportXfdfTitle,
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(Strings.Dlg_XfdfFiles) { Patterns = ["*.xfdf"], MimeTypes = ["application/vnd.adobe.xfdf"] }],
        });
        return files.Select(f => f.TryGetLocalPath()).FirstOrDefault(p => p is not null);
    }

    public async Task ShowXfdfImportResultAsync(string message, IReadOnlyList<string> details)
    {
        if (details.Count == 0)
        {
            await ShowInfoAsync(message);
            return;
        }
        var dlg = new MessageDialog(Strings.Dlg_InfoTitle, message, [Strings.Dlg_Ok, Strings.Dlg_Details]);
        await dlg.ShowDialog(owner());
        if (dlg.Result != 1) return;
        const int MaxLines = 20;   // 대화상자는 스크롤이 없어 화면 안에 들어오는 만큼만
        string text = string.Join(Environment.NewLine, details.Take(MaxLines).Select(d => d.Length > 120 ? d[..120] + "..." : d));
        if (details.Count > MaxLines) text += Environment.NewLine + "... +" + (details.Count - MaxLines);
        await new MessageDialog(Strings.Dlg_XfdfDetailsTitle, text, [Strings.Dlg_Ok]).ShowDialog(owner());
    }

    public async Task<bool> AskReopenAfterRepairAsync(string pageList)
    {
        var dlg = new MessageDialog(Strings.Dlg_InfoTitle, string.Format(Strings.Msg_PagesRepaired, pageList), [Strings.Btn_Reopen, Strings.Dlg_Ok]);
        await dlg.ShowDialog(owner());
        return dlg.Result == 0;
    }

    public async Task<bool> AskSaveDespiteLookChangeAsync(string pageList, string? backupFile)
    {
        string note = backupFile is null ? "" : string.Format(Strings.Msg_SaveLookChangeBackup, backupFile);
        var dlg = new MessageDialog(Strings.Dlg_InfoTitle, string.Format(Strings.Msg_SaveLookChangeAsk, pageList, note), [Strings.Btn_SaveAnyway, Strings.Btn_DontSave]);
        await dlg.ShowDialog(owner());
        return dlg.Result == 0;
    }

    public Task ShowErrorAsync(string message)
        => new MessageDialog(Strings.Dlg_ErrorTitle, message, [Strings.Dlg_Ok]).ShowDialog(owner());

    public Task ShowInfoAsync(string message)
        => new MessageDialog(Strings.Dlg_InfoTitle, message, [Strings.Dlg_Ok]).ShowDialog(owner());

    public async Task<InsertPagesRequest?> AskInsertPagesAsync(string fileName, int sourcePageCount)
        => await new InsertPagesDialog(fileName, sourcePageCount).ShowDialog<InsertPagesRequest?>(owner());

    public async Task<MoveTarget?> AskMoveTargetAsync(int pageCount, int movingCount)
        => await new MovePagesDialog(pageCount, movingCount).ShowDialog<MoveTarget?>(owner());

    public async Task<IReadOnlyList<string>?> AskMergeFilesAsync(IReadOnlyList<string> paths)
        => await new MergeDialog(paths).ShowDialog<List<string>?>(owner());
}
