using Azure.Core;
using Azure.Core.Pipeline;
using System;
using System.Threading.Tasks;

namespace PipeHow.AzBobbyTables.Core;

/// <summary>
/// Counts every attempt into <see cref="TableStatistics"/>. Added to a client only when statistics are enabled, so a
/// client without it pays nothing.
/// </summary>
internal sealed class TableStatisticsPolicy(long[] counters) : HttpPipelinePolicy
{
    public override void Process(HttpMessage message, ReadOnlyMemory<HttpPipelinePolicy> pipeline)
    {
        long sent = TableStatistics.RequestLength(message.Request);
        try
        {
            ProcessNext(message, pipeline);
        }
        finally
        {
            TableStatistics.Record(counters, message, sent);
        }
    }

    public override async ValueTask ProcessAsync(HttpMessage message, ReadOnlyMemory<HttpPipelinePolicy> pipeline)
    {
        long sent = TableStatistics.RequestLength(message.Request);
        try
        {
            await ProcessNextAsync(message, pipeline).ConfigureAwait(false);
        }
        finally
        {
            TableStatistics.Record(counters, message, sent);
        }
    }
}
