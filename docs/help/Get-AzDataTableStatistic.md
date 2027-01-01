---
external help file: AzBobbyTables.PS.dll-Help.xml
Module Name: AzBobbyTables
online version:
schema: 2.0.0
---

# Get-AzDataTableStatistic

## SYNOPSIS

Gets the request counts per table and HTTP method that this process has sent through the module.

## SYNTAX

```
Get-AzDataTableStatistic [-Reset] [<CommonParameters>]
```

## DESCRIPTION

The cmdlet returns, per table and HTTP method, the requests the module's table clients sent across all runspaces of the process: requests, bytes sent and received, errors with a count per status code (ErrorCodes), and throttled responses. A transaction the service rejects inside its 202 response counts as an error of that BATCH, with the failed operation's status. Transactions are counted under BATCH, or BATCH-DELETE when they only delete, and retries as separate requests. Deletes count no bytes sent, so bytes sent are what was written.

Counting is off, and the cmdlet returns nothing, unless the `AZBOBBYTABLES_STATISTICS` environment variable is `1` or `true` when the module loads.

## EXAMPLES

### Example 1
```powershell
PS C:\> Get-AzDataTableStatistic -Reset
```

Gets the counts since the previous call with `-Reset` and starts counting again from zero.

## PARAMETERS

### -Reset

Zero the counters as they are read, so each call returns only what happened since the last one.

```yaml
Type: SwitchParameter
Parameter Sets: (All)
Aliases:

Required: False
Position: Named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### CommonParameters
This cmdlet supports the common parameters: -Debug, -ErrorAction, -ErrorVariable, -InformationAction, -InformationVariable, -OutBuffer, -OutVariable, -PipelineVariable, -ProgressAction, -Verbose, -WarningAction, and -WarningVariable. For more information, see [about_CommonParameters](http://go.microsoft.com/fwlink/?LinkID=113216).

## INPUTS

### None
## OUTPUTS

### System.Object
## NOTES

## RELATED LINKS
