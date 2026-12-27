using Nuvio.Domain.Downloads;

namespace Nuvio.Application.Downloads;

public sealed partial class DownloadQueue
{
    // Called only by the writer. There is never a second file writer while a cancellation drains.
    private void Schedule()
    {
        if (stopped || active != null) return;
        var index = Array.FindIndex(rows!, row => row.Item.Status == DownloadStatus.Queued);
        if (index < 0) return;
        var row = rows![index] = Status(rows[index], DownloadStatus.Downloading);
        var run = active = new Run(row.Item.Id);
        run.Work = Task.Run(() => RunAsync(run, row));
    }

    private async Task CheckpointAsync(Run run, DownloadCheckpoint update)
    {
        await writer.WaitAsync().ConfigureAwait(false);
        try
        {
            if (active != run) return;
            var row = Find(run.Id);
            if (row.Item.Status is not (DownloadStatus.Downloading or DownloadStatus.Paused)) return;
            await ReplaceAsync(row with
            {
                Item = row.Item with { Bytes = update.Bytes, Total = update.Total },
                Validator = update.Validator
            }).ConfigureAwait(false);
        }
        finally { writer.Release(); }
    }

    private async Task RunAsync(Run run, DownloadRecord initial)
    {
        string? failure = null;
        long length = 0;
        try
        {
            length = await Engine(initial.Item.Kind).TransferAsync(initial,
                update => CheckpointAsync(run, update), run.Cancellation.Token).ConfigureAwait(false);
            if (length <= 0) throw new DownloadException("No video was received.");
        }
        catch (OperationCanceledException) when (run.Cancellation.IsCancellationRequested) { }
        catch (DownloadException error) { failure = error.Message; }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            failure = "The transfer stopped. Check the source and available space, then retry.";
        }

        await writer.WaitAsync().ConfigureAwait(false);
        try
        {
            var row = Find(run.Id);
            if (row.Item.Status == DownloadStatus.Downloading)
            {
                var final = run.Cancellation.IsCancellationRequested ? Status(row, DownloadStatus.Paused) :
                    failure != null ? Status(row, DownloadStatus.Failed, failure) :
                    row with { Item = row.Item with { Status = DownloadStatus.Completed, Bytes = length, Total = length } };
                try { await ReplaceAsync(final).ConfigureAwait(false); }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    // The previous checkpoint is still usable. Never advertise an uncommitted completion.
                    rows![Array.IndexOf(rows, row)] = Status(row, DownloadStatus.Failed, "Could not save download progress.");
                }
            }
        }
        finally
        {
            active = null;
            run.Cancellation.Dispose();
            Schedule();
            writer.Release();
        }
    }
}
