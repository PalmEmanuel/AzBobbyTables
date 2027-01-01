using PipeHow.AzBobbyTables.Core;
using System.Management.Automation;

namespace PipeHow.AzBobbyTables.Cmdlets;

/// <summary>
/// <para type="synopsis">Get the request counts per table and HTTP method that this process has sent through the module.</para>
/// <para type="description">Counts every request the module's table clients send, across all runspaces of the process: requests, bytes sent and received, errors with a count per status code, and throttled responses. A transaction the service rejects inside its 202 response counts as an error of that BATCH, with the failed operation's status. Counting is off, and this returns nothing, unless the AZBOBBYTABLES_STATISTICS environment variable is 1 or true when the module loads. Transactions are counted under BATCH, or BATCH-DELETE when they only delete, and retries as separate requests. Deletes count no bytes sent, so bytes sent are what was written. With -Reset the counters are zeroed as they are read, so each call returns only what happened since the last one.</para>
/// <example>
///     <code>Get-AzDataTableStatistic -Reset</code>
///     <para>Gets the counts since the previous call with -Reset and starts counting again from zero.</para>
/// </example>
/// </summary>
[Cmdlet(VerbsCommon.Get, "AzDataTableStatistic")]
public class GetAzDataTableStatistic : PSCmdlet
{
    /// <summary>
    /// <para type="description">Zero the counters as they are read.</para>
    /// </summary>
    [Parameter]
    public SwitchParameter Reset { get; set; }

    /// <summary>
    /// The process step of the pipeline.
    /// </summary>
    protected override void ProcessRecord()
    {
        foreach (var statistic in TableStatistics.Snapshot(Reset.IsPresent))
        {
            WriteObject(new PSObject(statistic));
        }
    }
}
