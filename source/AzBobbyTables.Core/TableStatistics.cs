using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Azure.Core;
using Azure.Core.Pipeline;
using Azure.Data.Tables;

namespace PipeHow.AzBobbyTables.Core;

/// <summary>
/// One table's request counts for one HTTP method, as taken by <see cref="TableStatistics.Snapshot"/>.
/// </summary>
public sealed class TableStatistic(string table, string method, long requests, long bytesSent, long bytesReceived, long errors, long throttled, IReadOnlyDictionary<string, long> errorCodes)
{
    public string Table { get; } = table;
    public string Method { get; } = method;
    public long Requests { get; } = requests;
    public long BytesSent { get; } = bytesSent;
    public long BytesReceived { get; } = bytesReceived;
    public long Errors { get; } = errors;
    public long Throttled { get; } = throttled;
    /// <summary>Errors by status code: the common codes on their own, the rest as 4xx or 5xx, and none for no response.</summary>
    public IReadOnlyDictionary<string, long> ErrorCodes { get; } = errorCodes;
}

/// <summary>
/// Process-wide request counters per table and HTTP method, kept by every client the module creates. Off unless the
/// AZBOBBYTABLES_STATISTICS environment variable is 1 or true when the module loads; while off nothing is counted or
/// held. Each table gets a fixed block of counters the first time a client is created for it, so recording a request
/// is a few atomic adds and never allocates. Transactions are counted as BATCH, or BATCH-DELETE when they only delete.
/// Deletes count no bytes sent, so bytes sent are what was written. Retries count as separate requests.
/// </summary>
public static class TableStatistics
{
    /// <summary>Whether requests are counted, read once from AZBOBBYTABLES_STATISTICS.</summary>
    public static readonly bool Enabled = Environment.GetEnvironmentVariable("AZBOBBYTABLES_STATISTICS") is "1" or "true" or "True" or "TRUE";

    /// <summary>Requests that are not against one table, such as creating or listing tables from a service client.</summary>
    public const string AccountTable = "(account)";

    internal static readonly string[] Methods = ["GET", "POST", "PUT", "MERGE", "PATCH", "DELETE", "BATCH", "BATCH-DELETE", "OTHER"];
    internal static readonly string[] ErrorCodes = ["400", "401", "403", "404", "408", "409", "412", "413", "429", "500", "502", "503", "504", "4xx", "5xx", "none"];
    private const int Counts = 5;
    internal static readonly int Fields = Counts + ErrorCodes.Length;
    private const int Delete = 5;
    private const int Batch = 6;
    private const int BatchDelete = 7;
    private const string DeletesOnlyProperty = "AzBobbyTables.DeletesOnly";

    private static readonly ConcurrentDictionary<string, long[]> _tables = new(StringComparer.OrdinalIgnoreCase);

    internal static long[]? For(string? table) => !Enabled ? null : _tables.GetOrAdd(string.IsNullOrEmpty(table) ? AccountTable : table!, _ => new long[Methods.Length * Fields]);

    /// <summary>
    /// The counters of every table and method that saw a request, optionally zeroing them as they are read so the next
    /// snapshot holds only what happened since.
    /// </summary>
    public static IReadOnlyList<TableStatistic> Snapshot(bool reset)
    {
        var result = new List<TableStatistic>();
        foreach (var table in _tables)
        {
            var counters = table.Value;
            for (int m = 0; m < Methods.Length; m++)
            {
                int i = m * Fields;
                long Read(int field) => reset ? Interlocked.Exchange(ref counters[i + field], 0) : Interlocked.Read(ref counters[i + field]);
                var codes = new Dictionary<string, long>(StringComparer.Ordinal);
                for (int c = 0; c < ErrorCodes.Length; c++)
                {
                    long count = Read(Counts + c);
                    if (count != 0) codes[ErrorCodes[c]] = count;
                }
                var stat = new TableStatistic(table.Key, Methods[m], Read(0), Read(1), Read(2), Read(3), Read(4), codes);
                if (stat.Requests != 0 || stat.Errors != 0) result.Add(stat);
            }
        }
        return result;
    }

    /// <summary>
    /// Marks the transactions sent inside it as BATCH-DELETE when every action deletes. Null, and nothing to dispose,
    /// when counting is off or any action writes.
    /// </summary>
    internal static IDisposable? DeletesOnlyScope(IList<TableTransactionAction> actions)
    {
        if (!Enabled || actions.Count == 0) return null;
        foreach (var action in actions)
        {
            if (action.ActionType != TableTransactionActionType.Delete) return null;
        }
        return HttpPipeline.CreateHttpMessagePropertiesScope(new Dictionary<string, object?> { [DeletesOnlyProperty] = true });
    }

    /// <summary>
    /// The request body's length. It is stored as the Content-Length header, so the transport reuses it instead of
    /// measuring the body again: measuring a transaction body serialises every operation in it.
    /// </summary>
    internal static long RequestLength(Request request)
    {
        if (request.Content is not { } content) return 0;
        if (request.Headers.TryGetValue("Content-Length", out var header) && long.TryParse(header, out long length)) return length;
        if (!content.TryComputeLength(out length)) return 0;
        request.Headers.SetValue("Content-Length", length.ToString(CultureInfo.InvariantCulture));
        return length;
    }

    /// <summary>
    /// Counts one attempt: the bytes sent and received, an error for status 400 and above or no response, and
    /// throttling for 429 and 503. Deletes count no bytes sent. Runs after the response body is buffered, so its length is known.
    /// </summary>
    internal static void Record(long[] counters, HttpMessage message, long sent)
    {
        int method = MethodIndex(message);
        int i = method * Fields;
        Interlocked.Increment(ref counters[i]);
        if (sent > 0 && method is not (Delete or BatchDelete)) Interlocked.Add(ref counters[i + 1], sent);

        if (!message.HasResponse)
        {
            RecordError(counters, i, null);
            return;
        }

        var response = message.Response;
        if (response.ContentStream is { CanSeek: true } body) Interlocked.Add(ref counters[i + 2], body.Length);
        if (response.Status >= 400) RecordError(counters, i, response.Status);
    }

    /// <summary>
    /// Counts a transaction the service answered with 202 but rejected inside, with the failed operation's status, on
    /// the BATCH or BATCH-DELETE request already counted for it.
    /// </summary>
    internal static void RecordTransactionFailure(string? table, IEnumerable<TableTransactionAction> actions, int status)
    {
        if (For(table) is not { } counters) return;
        bool deletesOnly = true;
        foreach (var action in actions)
        {
            if (action.ActionType != TableTransactionActionType.Delete) { deletesOnly = false; break; }
        }
        RecordError(counters, (deletesOnly ? BatchDelete : Batch) * Fields, status);
    }

    private static void RecordError(long[] counters, int i, int? status)
    {
        Interlocked.Increment(ref counters[i + 3]);
        if (status is 429 or 503) Interlocked.Increment(ref counters[i + 4]);
        int code = status is not ({ } s and > 0) ? ErrorCodes.Length - 1 : Array.IndexOf(ErrorCodes, s.ToString(CultureInfo.InvariantCulture));
        if (code < 0) code = status < 500 ? ErrorCodes.Length - 3 : ErrorCodes.Length - 2;
        Interlocked.Increment(ref counters[i + Counts + code]);
    }

    private static int MethodIndex(HttpMessage message)
    {
        var request = message.Request;
        var method = request.Method;
        if (method == RequestMethod.Get) return 0;
        if (method == RequestMethod.Post)
        {
            if (!request.Headers.TryGetValue("Content-Type", out var type) || !type!.StartsWith("multipart/", StringComparison.OrdinalIgnoreCase)) return 1;
            return message.TryGetProperty(DeletesOnlyProperty, out _) ? BatchDelete : Batch;
        }
        if (method == RequestMethod.Put) return 2;
        if (method.Method == "MERGE") return 3;
        if (method == RequestMethod.Patch) return 4;
        if (method == RequestMethod.Delete) return Delete;
        return 8;
    }
}
