using Microsoft.Diagnostics.Tracing.Etlx;
using Microsoft.Diagnostics.Tracing.Parsers.Clr;

// AllocationReport <trace.nettrace>：列出大型物件（>= 85,000 bytes）的配置型別、大小與本專案的呼叫位置。
const double Megabyte = 1024 * 1024;

using var log = new TraceLog(TraceLog.CreateFromEventPipeDataFile(
    args[0], null, new TraceLogOptions { ContinueOnError = true }));
var large = new Dictionary<string, (int Count, long Bytes, long Largest)>();
var collections = new SortedDictionary<string, int>(StringComparer.Ordinal);
long small = 0;

using var source = log.Events.GetSource();
source.Clr.GCStart += data =>
{
    var key = $"gen{data.Depth} {data.Reason}";
    collections[key] = collections.GetValueOrDefault(key) + 1;
};
source.Clr.GCAllocationTick += data =>
{
    if (data.AllocationKind != GCAllocationKind.Large)
    {
        small += data.AllocationAmount64;
        return;
    }

    var frames = new List<string>();
    for (var frame = data.CallStack(); frame is not null; frame = frame.Caller)
        frames.Add(frame.CodeAddress.FullMethodName);
    var ours = frames.Where(f => f.Contains("ApiKeyManagement", StringComparison.Ordinal)).Take(2).ToList();
    var where = ours.Count > 0
        ? string.Join(" <- ", ours)
        : "(外部) " + string.Join(" <- ", frames.Where(f => f.Length > 0).Take(6));
    var entry = $"{data.TypeName} | {where}";
    var (count, bytes, largest) = large.GetValueOrDefault(entry);
    large[entry] = (count + 1, bytes + data.ObjectSize, Math.Max(largest, data.ObjectSize));
};
source.Process();

Console.WriteLine(
    $"一般配置約 {small / Megabyte:F0} MB；LOH {large.Values.Sum(v => v.Count)} 次、{large.Values.Sum(v => v.Bytes) / Megabyte:F1} MB");
foreach (var (entry, value) in large.OrderByDescending(x => x.Value.Bytes).Take(40))
    Console.WriteLine($"{value.Count,5} 次 {value.Bytes / Megabyte,7:F1} MB 最大 {value.Largest / 1024,6} KB  {entry}");
foreach (var (kind, count) in collections)
    Console.WriteLine($"GC {kind}: {count}");
