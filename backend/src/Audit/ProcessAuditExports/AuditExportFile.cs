using System.Text;
using ApiKeyManagement.Audit.Domain;

namespace ApiKeyManagement.Audit.ProcessAuditExports;

/// <summary>Writes an export's text as chunks small enough to stay off the large object heap.</summary>
internal sealed class AuditExportFile(IAuditExportJobRepository jobs, Guid fileId, Guid jobId)
{
    // 門檻是 85,000 bytes：在記憶體中每字元 2 bytes，寫成 UTF-8 最多 3 bytes。
    public const int MaxChunkLength = 24_000;

    private readonly StringBuilder _pending = new();

    public int ChunkCount { get; private set; }

    public async Task AppendAsync(string text, CancellationToken cancel)
    {
        _pending.Append(text);
        while (_pending.Length >= MaxChunkLength)
        {
            // 不拆開代理對：兩半分別編碼都會變成亂碼。
            var length = char.IsHighSurrogate(_pending[MaxChunkLength - 1]) ? MaxChunkLength - 1 : MaxChunkLength;
            await WriteAsync(length, cancel);
        }
    }

    public Task CompleteAsync(CancellationToken cancel)
        => _pending.Length == 0 ? Task.CompletedTask : WriteAsync(_pending.Length, cancel);

    private async Task WriteAsync(int length, CancellationToken cancel)
    {
        await jobs.AppendChunkAsync(
            new AuditExportChunk
            {
                FileId = fileId,
                JobId = jobId,
                Sequence = ChunkCount,
                Content = _pending.ToString(0, length),
            },
            cancel);
        ChunkCount++;
        _pending.Remove(0, length);
    }
}
